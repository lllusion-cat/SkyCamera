using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace InfiniteEnergy.Camera;

// Explicit diagnostic: observe native end-frame and vkQueuePresentKHR calls.
// Preserves original calls/arguments and never submits, acquires or renders.
internal sealed class CameraPresentationObservation : IDisposable
{
    internal const int StateBytes = 4096, HeaderBytes = 128, SlotBytes = 256;
    internal static readonly int[] Sites = { 0x183F3CA, 0x1FCB8D6, 0x1841F99, 0x1841F9E };
    internal static readonly byte[][] Originals = { Convert.FromHexString("FF9048010000"), Convert.FromHexString("FF15AC040B03"),
        Convert.FromHexString("E822D8FFFF"), Convert.FromHexString("66C786861000000000") };
    private readonly ActivityMemory memory;
    private readonly List<int> installed = new();
    private readonly byte[][] patches = new byte[4][];
    private long cave, context, renderer, backend, player, queue, present;
    private bool everInstalled, disposed;

    internal CameraPresentationObservation(GameProcessIdentity target)
    {
        using var image = File.OpenRead(target.ImagePath);
        if (Convert.ToHexString(SHA256.HashData(image)) != CameraGameLayout.Create().ImageSha256)
            throw new InvalidDataException("呈现观察尚未支持此游戏版本");
        memory = new ActivityMemory(target.ProcessId, target);
    }

    internal void Install(long externalScope = 0)
    {
        if (disposed || cave != 0) throw new InvalidOperationException("呈现观察不可重复安装");
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        context = actor.Context; player = actor.Player; renderer = memory.Pointer(context + 0x1C0);
        backend = memory.Pointer(renderer + 0x1840); queue = memory.Pointer(backend + 0x2058);
        if (memory.Pointer(backend) != memory.ModuleBase + 0x24D6560
            || memory.Pointer(memory.Pointer(backend) + 0x148) != memory.ModuleBase + 0x1FCB5A0)
            throw new InvalidDataException("呈现后端校验失败");
        present = memory.Pointer(memory.ModuleBase + 0x507BD88);
        for (int i = 0; i < Sites.Length; i++) Require(i, Originals[i]);
        cave = memory.AllocateNear(memory.ModuleBase + Sites[0]);
        byte[] state = new byte[StateBytes];
        void Q(int at, long v) => BitConverter.GetBytes(v).CopyTo(state, at);
        Q(8, context); Q(16, renderer); Q(24, memory.ModuleBase + 0x4728460);
        Q(32, memory.ModuleBase + 0x2437900); Q(40, player); Q(48, memory.ModuleBase + 0x2495CC0);
        Q(56, backend); Q(64, memory.ModuleBase + 0x24D6560); Q(72, queue);
        memory.Read(renderer + 0x17C0, 4).CopyTo(state, 4); memory.Write(cave + 4096, state);
        for (int i = 0; i < Sites.Length; i++)
        {
            long target = i switch { 0 => memory.ModuleBase + 0x1FCB5A0, 1 => present,
                2 => memory.ModuleBase + 0x183F7C0, _ => memory.ModuleBase + Sites[3] + Originals[3].Length };
            byte[] code = Build(cave + 4096, i, target, externalScope);
            if (code.Length > 1024) throw new InvalidDataException("呈现观察代码过长");
            memory.Write(cave + i * 1024, code);
            // Replace a six-byte indirect CALL with CALL rel32 + NOP. The
            // original callee returns to that NOP and resumes at the same next
            // instruction, with original arguments, flags and result intact.
            patches[i] = Enumerable.Repeat((byte)0x90, Originals[i].Length).ToArray();
            CameraSecondaryObservation.Call(memory.ModuleBase + Sites[i], cave + i * 1024).CopyTo(patches[i], 0);
            if (i == 3) patches[i][0] = 0xE9;
        }
        memory.MakeExecutable(cave, 4096);
        for (int i = 0; i < Sites.Length; i++)
        { installed.Add(i); everInstalled = true; memory.Patch(memory.ModuleBase + Sites[i], Originals[i], patches[i]); }
        memory.Write(cave + 4096, BitConverter.GetBytes(1));
    }

    internal static byte[] Build(long state, int slot, long original, long externalScope = 0)
    {
        if (slot is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(slot));
        var bytes = new List<byte>(); var exits = new List<int>();
        void H(string v) => bytes.AddRange(Convert.FromHexString(v));
        void Q(long v) => bytes.AddRange(BitConverter.GetBytes(v));
        void D(int v) => bytes.AddRange(BitConverter.GetBytes(v));
        void Reject(string condition) { H(condition); exits.Add(bytes.Count); D(0); }
        H("9C505152415041514152415349BB"); Q(state);
        H("41833B01"); Reject("0F85");
        H("498B4318488B00493B4308"); Reject("0F85"); H("4885C0"); Reject("0F84");
        H("498B4B20483908"); Reject("0F85");
        H("488B88C0010000493B4B10"); Reject("0F85");
        H("8B91C0170000412B530481FA70170000"); Reject("0F87");
        H("488B9140180000493B5338"); Reject("0F85");
        H("498B4B4048390A"); Reject("0F85");
        H("488B8A58200000493B4B48"); Reject("0F85");
        if (slot == 3) H("493B7310");
        else { H("488B4C2428493B4B"); H(slot == 0 ? "38" : slot == 1 ? "48" : "10"); }
        Reject("0F85");
        H("488B88300300004883C130493B4B28"); Reject("0F85");
        H("498B5330483911"); Reject("0F85"); H("80B930B9000001"); Reject("0F85");
        if (slot >= 2)
        {
            H("41C74350"); D(slot == 2 ? 1 : 0);
            H(slot == 2 ? "F049FF4358" : "F049FF4360");
        }
        else
        {
        H("4D8D93"); D(HeaderBytes + slot * SlotBytes);
        H("F0490FBA2A00"); Reject("0F82"); // try once; never delay native submission
        H("F049FF4208"); // total native calls
        H("498B4B10498B53388B81C0170000418942308B812410000041894234");
        if (externalScope == 0) H("418B4350"); else { H("48B8"); Q(externalScope); H("8B00"); }
        H("418942380FB6829A2100004189423C");
        H("65488B04254800000049894240");
        H("488B4C242849894248488B4C242049894A50");
        // Count screenshot mode calls and independently observe present flag.
        H("498B4B1041837A3801"); H("0F85"); int noScreenshot = bytes.Count; D(0);
        H("F049FF42108B81C01700004189425841837A3C01"); H("0F85"); int notEligible = bytes.Count; D(0);
        H("F049FF4220"); int skipShot = bytes.Count;
        foreach (int at in new[] { noScreenshot, notEligible }) { byte[] v = BitConverter.GetBytes(skipShot - at - 4); for (int j = 0; j < 4; j++) bytes[at + j] = v[j]; }
        H("41837A3C01"); H("0F85"); int noPresent = bytes.Count; D(0);
        H("F049FF4218"); int skipPresent = bytes.Count;
        byte[] delta = BitConverter.GetBytes(skipPresent - noPresent - 4); for (int j = 0; j < 4; j++) bytes[noPresent + j] = delta[j];
        H("F049FF02");
        }
        int exit = bytes.Count;
        H("415B415A415941585A59589D");
        if (slot == 3) bytes.AddRange(Originals[3]);
        H("FF2500000000"); Q(original);
        foreach (int at in exits) { byte[] v = BitConverter.GetBytes(exit - at - 4); for (int j = 0; j < 4; j++) bytes[at + j] = v[j]; }
        return bytes.ToArray();
    }

    private void Require(int i, byte[] expected)
    { if (!memory.Read(memory.ModuleBase + Sites[i], expected.Length).SequenceEqual(expected)) throw new InvalidDataException("呈现观察指令变化，未覆盖现有修改"); }

    internal byte[][] Snapshot()
    {
        if (disposed || cave == 0) throw new InvalidOperationException("呈现观察尚未运行");
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        if (actor.Context != context || actor.Player != player || memory.Pointer(context + 0x1C0) != renderer
            || memory.Pointer(renderer + 0x1840) != backend || memory.Pointer(backend + 0x2058) != queue
            || memory.Pointer(memory.ModuleBase + 0x507BD88) != present)
            throw new InvalidDataException("呈现对象变化，结束观察");
        foreach (int i in installed) Require(i, patches[i]);
        memory.Write(cave + 4100, memory.Read(renderer + 0x17C0, 4));
        var slots = new byte[2][];
        for (int i = 0; i < slots.Length; i++)
        {
            long at = cave + 4096 + HeaderBytes + i * SlotBytes; byte[] record = memory.Read(at, SlotBytes);
            long sequence = BitConverter.ToInt64(record);
            if ((sequence & 1) == 0 && sequence == BitConverter.ToInt64(memory.Read(at, 8))) slots[i] = record;
        }
        return slots;
    }

    internal (int Active, long Entered, long Exited) Scope()
    {
        if (disposed || cave == 0) throw new InvalidOperationException("呈现观察尚未运行");
        byte[] value = memory.Read(cave + 4176, 24);
        return (BitConverter.ToInt32(value), BitConverter.ToInt64(value, 8), BitConverter.ToInt64(value, 16));
    }

    public void Dispose()
    {
        if (disposed) return;
        if (!memory.HasExited)
        {
            if (cave != 0) memory.Write(cave + 4096, BitConverter.GetBytes(0));
            foreach (int i in installed.ToArray().Reverse())
            { if (!memory.Read(memory.ModuleBase + Sites[i], Originals[i].Length).SequenceEqual(Originals[i])) memory.Patch(memory.ModuleBase + Sites[i], patches[i], Originals[i]); installed.Remove(i); }
            if (cave != 0 && !everInstalled) memory.FreeUninstalled(cave);
        }
        disposed = true; memory.Dispose(); // entered, inert code pages survive until process exit
    }
}
