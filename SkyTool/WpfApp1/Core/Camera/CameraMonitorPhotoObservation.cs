using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace InfiniteEnergy.Camera;

// Diagnostic prerequisite for scene monitoring: copy one completed native CPU
// frame before encoding. No GPU calls, extra render, shutter request or view write.
internal sealed class CameraMonitorPhotoObservation : IDisposable
{
    internal const int Site = 0xE34F6, HeaderBytes = 256, Capacity = 16 * 1024 * 1024;
    internal static readonly byte[] Original = Convert.FromHexString("4489B0A80000008998AC00000089B8B00000004C89B8A0000000");
    private readonly ActivityMemory memory;
    private long cave, context, renderer, player;
    private byte[] patch;
    private bool installed, everInstalled, disposed;

    internal CameraMonitorPhotoObservation(GameProcessIdentity target)
    {
        using var image = File.OpenRead(target.ImagePath);
        if (!GameImageVersions.Matches(Convert.ToHexString(SHA256.HashData(image)), CameraGameLayout.Create().ImageSha256))
            throw new InvalidDataException("场景读回观察尚未支持此游戏版本");
        memory = new ActivityMemory(target.ProcessId, target);
    }

    internal void Install()
    {
        if (disposed || cave != 0) throw new InvalidOperationException("场景读回观察不可重复安装");
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        context = actor.Context; player = actor.Player; renderer = memory.Pointer(context + 0x1C0);
        if (memory.Pointer(memory.Pointer(renderer + 0x1840)) != memory.ModuleBase + 0x24D6560)
            throw new InvalidDataException("场景读回后端不匹配");
        Require(Original);
        cave = memory.AllocateNear(memory.ModuleBase + Site, Capacity + 4096);
        var header = new byte[HeaderBytes];
        void Q(int at, long value) => BitConverter.GetBytes(value).CopyTo(header, at);
        Q(8, context); Q(16, renderer); Q(24, memory.ModuleBase + 0x4728460);
        Q(32, memory.ModuleBase + 0x2437900); Q(40, player); Q(48, memory.ModuleBase + 0x2495CC0);
        Q(56, cave + 4096 + HeaderBytes);
        BitConverter.GetBytes(Capacity).CopyTo(header, 80);
        memory.Read(renderer + 0x17C0, 4).CopyTo(header, 4);
        memory.Write(cave + 4096, header);
        byte[] code = Build(cave + 4096, memory.ModuleBase + Site + Original.Length);
        if (code.Length > 4096) throw new InvalidDataException("场景读回观察代码过长");
        memory.Write(cave, code); memory.MakeExecutable(cave, 4096);
        patch = CameraAspectHookCode.Jump(memory.ModuleBase + Site, cave, Original.Length);
        installed = everInstalled = true;
        memory.Patch(memory.ModuleBase + Site, Original, patch);
        memory.Write(cave + 4096, BitConverter.GetBytes(1));
    }

    internal static byte[] Build(long state, long continuation)
    {
        var bytes = new List<byte>(); var exits = new List<int>();
        void H(string s) => bytes.AddRange(Convert.FromHexString(s));
        void Q(long v) => bytes.AddRange(BitConverter.GetBytes(v));
        void D(int v) => bytes.AddRange(BitConverter.GetBytes(v));
        void Reject(string condition) { H(condition); exits.Add(bytes.Count); D(0); }
        // Preserve all used GPRs, flags and the original DF. No SIMD or calls.
        H("9C50515241504151415241535756"); H("49BB"); Q(state);
        H("41833B01"); Reject("0F85");
        H("498B4318488B00493B4308"); Reject("0F85");
        H("4885C0"); Reject("0F84");
        H("498B4B20483908"); Reject("0F85");
        H("488B88C0010000493B4B10"); Reject("0F85");
        H("4881C140260500483B0C24"); Reject("0F85"); // saved RSI == capture manager
        H("498B4B108B89C0170000412B4B0481F970170000"); Reject("0F87");
        H("488B88300300004883C130493B4B28"); Reject("0F85");
        H("498B5330483911"); Reject("0F85");
        H("80B930B9000001"); Reject("0F85");
        H("4981FF00000100"); Reject("0F82");
        H("4183FE08"); Reject("0F82"); H("4181FE00200000"); Reject("0F87");
        H("83FB08"); Reject("0F82"); H("81FB00200000"); Reject("0F87");
        H("83FF03"); Reject("0F82"); H("83FF04"); Reject("0F87");
        H("418BC6480FAFC3480FAFC7"); // validated dimensions, 64-bit byte count
        H("418B5350483BC2"); Reject("0F87"); // bounded owned capacity
        H("418BD4483BC2"); Reject("0F87"); // actual native source allocation length
        H("488BC833C041BA01000000F04D0FB15348"); Reject("0F85"); // single acquisition, never spin
        H("4589735441895B5841897B5C41894B60");
        H("65488B04254800000049894368");
        H("498B7B38498BF7FCF3A4"); // own destination, native source, bounded REP MOVSB
        H("F049FF4348"); // immutable completed publication: sequence 2
        int exit = bytes.Count;
        H("5E5F415B415A415941585A59589D");
        bytes.AddRange(Original); H("FF2500000000"); Q(continuation);
        foreach (int at in exits)
        {
            byte[] delta = BitConverter.GetBytes(exit - at - 4);
            for (int i = 0; i < 4; i++) bytes[at + i] = delta[i];
        }
        return bytes.ToArray();
    }

    private void Require(byte[] expected)
    {
        if (!memory.Read(memory.ModuleBase + Site, expected.Length).SequenceEqual(expected))
            throw new InvalidDataException("场景读回观察指令已变化");
    }

    internal (int Width, int Height, int Channels, byte[] Pixels)? Snapshot()
    {
        if (disposed || cave == 0) throw new InvalidOperationException("场景读回观察尚未运行");
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        if (actor.Context != context || actor.Player != player || memory.Pointer(context + 0x1C0) != renderer)
            throw new InvalidDataException("场景对象变化，丢弃本次读回");
        Require(patch);
        memory.Write(cave + 4100, memory.Read(renderer + 0x17C0, 4));
        byte[] header = memory.Read(cave + 4096, HeaderBytes);
        if (BitConverter.ToInt64(header, 72) != 2) return null;
        int width = BitConverter.ToInt32(header, 84), height = BitConverter.ToInt32(header, 88), channels = BitConverter.ToInt32(header, 92), count = BitConverter.ToInt32(header, 96);
        if (width is < 8 or > 8192 || height is < 8 or > 8192 || channels is < 3 or > 4
            || (long)width * height * channels != count || count > Capacity)
            throw new InvalidDataException("场景读回长度无效");
        return (width, height, channels, memory.Read(cave + 4096 + HeaderBytes, count));
    }

    public void Dispose()
    {
        if (disposed) return;
        if (!memory.HasExited)
        {
            if (cave != 0) memory.Write(cave + 4096, BitConverter.GetBytes(0));
            if (installed)
            {
                if (!memory.Read(memory.ModuleBase + Site, Original.Length).SequenceEqual(Original))
                    memory.Patch(memory.ModuleBase + Site, patch, Original);
                installed = false;
            }
            if (cave != 0 && !everInstalled) memory.FreeUninstalled(cave);
        }
        // An entered copy may finish after unhook. Its bounded, inert allocation
        // remains alive until the game exits; do not free from the polling thread.
        disposed = true; memory.Dispose();
    }
}
