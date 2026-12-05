using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace InfiniteEnergy.Camera;

// Explicit diagnostic only. Records native screenshot stages, tail-calls each
// original function, and never requests rendering or changes camera state.
internal sealed class CameraSecondaryObservation : IDisposable
{
    internal const int HeaderBytes = 128, SlotBytes = 1152, StateBytes = 4096;
    internal static readonly int[] Sites = { 0x183FACF, 0x183FBB2, 0x183FFB3 };
    internal static readonly int[] Targets = { 0x19297A0, 0x183E150, 0x19297A0 };
    private readonly ActivityMemory memory;
    private readonly List<int> installed = new();
    private readonly byte[][] patches = new byte[3][];
    private long cave;
    private long ownerContext, ownerRenderer, ownerManager, ownerHistory, ownerView, ownerPlayer;
    private bool everInstalled, disposed;

    internal CameraSecondaryObservation(GameProcessIdentity target)
    {
        using var image = File.OpenRead(target.ImagePath);
        if (!GameImageVersions.Matches(Convert.ToHexString(SHA256.HashData(image)), CameraGameLayout.Create().ImageSha256))
            throw new InvalidDataException("副视角观察尚未支持此游戏版本");
        memory = new ActivityMemory(target.ProcessId, target);
    }

    internal void Install()
    {
        if (disposed || cave != 0) throw new InvalidOperationException("观察探针不可重复安装");
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        long renderer = memory.Pointer(actor.Context + 0x1C0), manager = memory.Pointer(actor.Context + 0x350),
            history = memory.Pointer(manager + 0x160), view = memory.Pointer(renderer + 0x1860);
        long backend = memory.Pointer(renderer + 0x1840);
        if (memory.Pointer(backend) != memory.ModuleBase + 0x24D6560)
            throw new InvalidDataException("副视角观察图形后端不匹配");
        for (int i = 0; i < Sites.Length; i++) Require(memory.ModuleBase + Sites[i], Call(memory.ModuleBase + Sites[i], memory.ModuleBase + Targets[i]));
        // Verify both sampled objects before exposing any trampoline to the game.
        memory.Read(history, 0x360); memory.Read(manager + 0x170, 80);
        ownerContext = actor.Context; ownerRenderer = renderer; ownerManager = manager;
        ownerHistory = history; ownerView = view; ownerPlayer = actor.Player;
        cave = memory.AllocateNear(memory.ModuleBase + Sites[0]);
        byte[] state = new byte[StateBytes];
        void Set(int offset, long value) => BitConverter.GetBytes(value).CopyTo(state, offset);
        Set(8, actor.Context); Set(16, renderer); Set(24, memory.ModuleBase + 0x4728460);
        Set(32, memory.ModuleBase + 0x2437900); Set(40, manager); Set(48, history); Set(56, view); Set(64, actor.Player);
        memory.Read(renderer + 0x17C0, 4).CopyTo(state, 4);
        memory.Write(cave + 4096, state);
        for (int i = 0; i < Sites.Length; i++)
        {
            byte[] code = Build(cave + 4096, i, memory.ModuleBase + Targets[i], memory.ModuleBase + 0x2495CC0);
            if (code.Length > 1024) throw new InvalidDataException("副视角观察代码过长");
            memory.Write(cave + i * 1024, code);
            patches[i] = Call(memory.ModuleBase + Sites[i], cave + i * 1024);
        }
        memory.MakeExecutable(cave, 4096);
        for (int i = 0; i < Sites.Length; i++)
        {
            installed.Add(i); everInstalled = true;
            memory.Patch(memory.ModuleBase + Sites[i], Call(memory.ModuleBase + Sites[i], memory.ModuleBase + Targets[i]), patches[i]);
        }
        memory.Write(cave + 4096, BitConverter.GetBytes(1));
    }

    internal static byte[] Call(long site, long target)
    {
        var code = new byte[5]; code[0] = 0xE8;
        BitConverter.GetBytes(checked((int)(target - site - 5))).CopyTo(code, 1); return code;
    }

    internal static byte[] Build(long state, int slot, long original, long playerType)
    {
        if (slot is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(slot));
        var bytes = new List<byte>(); var exits = new List<int>();
        void Hex(string value) => bytes.AddRange(Convert.FromHexString(value));
        void Q(long value) => bytes.AddRange(BitConverter.GetBytes(value));
        void D(int value) => bytes.AddRange(BitConverter.GetBytes(value));
        void Reject(string condition) { Hex(condition); exits.Add(bytes.Count); D(0); }
        // All volatile GPRs and flags are restored; no SIMD instruction, function
        // call, stack realignment or mutation of an original input is introduced.
        Hex("9C505152415041514152415349BB"); Q(state);
        Hex("41833B01"); Reject("0F85");
        Hex("498B4318488B00493B4308"); Reject("0F85");
        Hex("4885C0"); Reject("0F84");
        Hex("498B4B20483908"); Reject("0F85");
        Hex("488B88C0010000493B4B10"); Reject("0F85");
        Hex("8B89C0170000412B4B0481F970170000"); Reject("0F87"); // expire after 6000 native frames without a reader
        // Exact original arguments differ at the render-execution stage.
        Hex(slot == 1 ? "488B4C2428493B4B10" : "488B4C2428493B4B28"); Reject("0F85");
        if (slot != 1) { Hex("488B4C2420493B4B10"); Reject("0F85"); }
        Hex("488B88A0000000493B4B38"); Reject("0F85");
        Hex("488B8850030000493B4B28"); Reject("0F85");
        Hex("488B8960010000493B4B30"); Reject("0F85");
        Hex("488B88300300004883C130493B4B40"); Reject("0F85");
        Hex("48BA"); Q(playerType); Hex("483911"); Reject("0F85");
        Hex("80B930B9000001"); Reject("0F85");
        Hex("4D8D93"); D(HeaderBytes + slot * SlotBytes);
        Hex("F0490FBA2A00"); Reject("0F82"); // atomic acquisition of the odd sequence bit
        Hex("F049FF4208");
        foreach (var (stack, destination) in new[] { (40, 16), (32, 24), (24, 32), (16, 40) })
            Hex($"488B4C24{stack:X2}49894A{destination:X2}");
        Hex("498B4B108B91C0170000418952308B9128100000418952348B912C100000418952388B91801000004189523C");
        Hex("65488B14254800000049895240"); // TEB thread identity, no system call
        Hex("498B533049895248498B533849895250");
        Hex("4C8B80500300004981C070010000");
        // rax still holds the context; use its camera manager's final transform.
        Hex("4D8D4A58B90A000000");
        int poseLoop = bytes.Count;
        Hex("498B104989114983C0084983C108FFC9"); Hex("0F85"); D(poseLoop - (bytes.Count + 4));
        Hex("4D8B43304D8D8AA8000000B96C000000"); // 0x360 / 8 matrix/history words
        int historyLoop = bytes.Count;
        Hex("498B104989114983C0084983C108FFC9"); Hex("0F85"); D(historyLoop - (bytes.Count + 4));
        Hex("F049FF02");
        int exit = bytes.Count;
        Hex("415B415A415941585A59589DFF2500000000"); Q(original);
        foreach (int at in exits)
        {
            byte[] displacement = BitConverter.GetBytes(exit - at - 4);
            for (int i = 0; i < 4; i++) bytes[at + i] = displacement[i];
        }
        return bytes.ToArray();
    }

    private void Require(long address, byte[] expected)
    {
        if (!memory.Read(address, expected.Length).SequenceEqual(expected))
            throw new InvalidDataException("原生截图观察指令校验失败");
    }

    internal byte[][] Snapshot()
    {
        if (cave == 0 || disposed) throw new InvalidOperationException("观察探针未运行");
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        if (actor.Context != ownerContext || actor.Player != ownerPlayer
            || memory.Pointer(ownerContext + 0x1C0) != ownerRenderer || memory.Pointer(ownerContext + 0x350) != ownerManager
            || memory.Pointer(ownerManager + 0x160) != ownerHistory || memory.Pointer(ownerContext + 0xA0) != ownerView
            || memory.Pointer(ownerRenderer + 0x1860) != ownerView)
            throw new InvalidDataException("原生相机对象已变化，结束本次观察");
        foreach (int i in installed) Require(memory.ModuleBase + Sites[i], patches[i]);
        memory.Write(cave + 4096 + 4, memory.Read(ownerRenderer + 0x17C0, 4));
        var slots = new byte[3][];
        for (int i = 0; i < slots.Length; i++)
        {
            long address = cave + 4096 + HeaderBytes + i * SlotBytes;
            byte[] value = memory.Read(address, SlotBytes);
            long first = BitConverter.ToInt64(value);
            if ((first & 1) == 0 && first == BitConverter.ToInt64(memory.Read(address, 8))) slots[i] = value;
        }
        return slots;
    }

    public void Dispose()
    {
        if (disposed) return;
        if (!memory.HasExited)
        {
            if (cave != 0) memory.Write(cave + 4096, BitConverter.GetBytes(0));
            foreach (int i in installed.ToArray().Reverse())
            {
                long site = memory.ModuleBase + Sites[i]; byte[] original = Call(site, memory.ModuleBase + Targets[i]);
                if (!memory.Read(site, 5).SequenceEqual(original)) memory.Patch(site, patches[i], original);
                installed.Remove(i);
            }
            if (cave != 0 && !everInstalled) memory.FreeUninstalled(cave);
        }
        // As with existing camera hooks, an entered trampoline can return after
        // removal. Its inert pages survive until the game process exits.
        disposed = true; memory.Dispose();
    }
}
