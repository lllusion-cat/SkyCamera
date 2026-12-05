using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace InfiniteEnergy.Camera;

// Explicit short-lived experiment, not a production feature or application task.
internal sealed class CameraSubjectUniformObservation : IDisposable
{
    internal const int Site = 0x1FD6797, StateBytes = 223312, CountOffset = 49216, SamplesOffset = 49232, SampleBytes = 680;
    internal static readonly byte[] Original = Convert.FromHexString("E854DDFFFF");
    private readonly ActivityMemory memory;
    private long cave, context, player, renderer, backend;
    private string map;
    private byte[] patch;
    private bool attempted, installed, everInstalled, disposed;
    private long State => cave + CameraSubjectNativeCode.CodeBytes;
    private int requestedBatch;
    internal CameraSubjectUniformObservation(GameProcessIdentity target)
    {
        using var image = File.OpenRead(target.ImagePath);
        if (Convert.ToHexString(SHA256.HashData(image)) != CameraGameLayout.ImageSha256)
            throw new InvalidDataException("人物实例实验尚未支持此游戏版本。");
        memory = new(target.ProcessId, target);
    }
    internal static byte[] Thunk(long state, long entry)
    {
        var code = new List<byte>(Convert.FromHexString("4883EC68"));
        for (int n = 0; n < 6; n++) {
            code.AddRange(Convert.FromHexString("488B8424")); code.AddRange(BitConverter.GetBytes(0x90 + n * 8));
            code.AddRange(new byte[] { 0x48, 0x89, 0x44, 0x24, (byte)(0x20 + n * 8) });
        }
        code.AddRange(new byte[] { 0x48, 0xB8 }); code.AddRange(BitConverter.GetBytes(state));
        code.AddRange(Convert.FromHexString("488944245048B8")); code.AddRange(BitConverter.GetBytes(entry));
        code.AddRange(Convert.FromHexString("FFD04883C468C3")); return code.ToArray();
    }
    internal void Install(int[] programs)
    {
        if (attempted || disposed) throw new InvalidOperationException("人物实例实验不可重复安装。");
        attempted = true;
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        context = actor.Context; player = actor.Player;
        map = CameraShotProtocol.Map(memory.Read, memory.ModuleBase);
        renderer = memory.Pointer(context + 0x1C0); backend = memory.Pointer(renderer + 0x1840);
        if (memory.Pointer(backend) != memory.ModuleBase + 0x24D6560 || memory.Pointer(memory.ModuleBase + 0x4868340) != backend)
            throw new InvalidDataException("人物实例实验图形后端校验失败。");
        if (!memory.Read(memory.ModuleBase + Site, Original.Length).SequenceEqual(Original)
            || !memory.Read(memory.ModuleBase + 0x1FD678E, 9).SequenceEqual(Convert.FromHexString("4889DA4D89F1C5F877")))
            throw new InvalidDataException("人物资源组调用已占用或版本不匹配。");
        if (CameraSubjectNativeCode.Bytes.Length + 512 > CameraSubjectNativeCode.CodeBytes) throw new InvalidDataException("实验代码超过执行区。");
        cave = memory.AllocateNear(memory.ModuleBase + Site, (CameraSubjectNativeCode.CodeBytes + StateBytes + 4095) & ~4095);
        var data = new byte[StateBytes];
        foreach (var (offset, value) in new[] { (0, memory.ModuleBase), (8, context), (16, player), (24, renderer), (32, backend), (49224, memory.ModuleBase + 0x1FD44F0) })
            BitConverter.GetBytes(value).CopyTo(data, offset);
        memory.Read(renderer + 0x17C0, 4).CopyTo(data, 44);
        foreach (int program in programs.Distinct()) {
            if (program < 0 || program >= 4096) throw new InvalidDataException("人物程序超出实验范围。");
            BitConverter.GetBytes(0x5355424A).CopyTo(data, 32832 + program * 4);
        }
        memory.Write(State, data);
        memory.Write(cave + 512, CameraSubjectNativeCode.Bytes);
        memory.Write(cave, Thunk(State, cave + 512 + CameraSubjectNativeCode.Uniform)); memory.MakeExecutable(cave, CameraSubjectNativeCode.CodeBytes);
        var delta = checked((int)(cave - (memory.ModuleBase + Site + 5)));
        patch = new byte[5]; patch[0] = 0xE8; BitConverter.GetBytes(delta).CopyTo(patch, 1);
        installed = everInstalled = true; memory.Patch(memory.ModuleBase + Site, Original, patch);
        memory.Write(State + 40, BitConverter.GetBytes(1));
    }
    internal sealed record Sample(int Frame, int Program, long Group, string Signature, byte[] ResourceGroup, byte[] Constants);
    internal Sample[] Read()
    {
        if (!installed || disposed) throw new InvalidOperationException("人物实例观察未启动。");
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        if (actor.Context != context || actor.Player != player || memory.Pointer(context + 0x1C0) != renderer
            || memory.Pointer(renderer + 0x1840) != backend || CameraShotProtocol.Map(memory.Read, memory.ModuleBase) != map)
            throw new InvalidDataException("场景或人物已变化，结束本次实验。");
        if (!memory.Read(memory.ModuleBase + Site, patch.Length).SequenceEqual(patch)) throw new InvalidDataException("人物实验入口发生冲突。");
        memory.Write(State + 44, memory.Read(renderer + 0x17C0, 4));
        int batch = memory.Int32(State + CountOffset + 4);
        if (batch != requestedBatch) return Array.Empty<Sample>();
        int count = memory.Int32(State + CountOffset);
        if (count < 0 || count > 256) throw new InvalidDataException("人物实验样本数量异常。");
        byte[] bytes = count == 0 ? Array.Empty<byte>() : memory.Read(State + SamplesOffset, count * SampleBytes);
        if (memory.Int32(State + CountOffset + 4) != batch) return Array.Empty<Sample>();
        return Enumerable.Range(0, count).Select(n => {
            int at = n * SampleBytes;
            return new Sample(BitConverter.ToInt32(bytes, at), BitConverter.ToInt32(bytes, at + 4), BitConverter.ToInt64(bytes, at + 8),
                BitConverter.ToUInt64(bytes, at + 16).ToString("X16"), bytes.Skip(at + 24).Take(528).ToArray(),bytes.Skip(at+552).Take(128).ToArray());
        }).ToArray();
    }
    internal void NextBatch()
    {
        if (!installed || disposed) throw new InvalidOperationException("人物实例观察未启动。");
        if (memory.Int32(State + CountOffset + 4) != requestedBatch)
            throw new InvalidOperationException("上一批人物采样尚未确认。");
        memory.Write(State + 52, BitConverter.GetBytes(checked(++requestedBatch)));
    }
    public void Dispose()
    {
        if (disposed) return;
        if (cave != 0 && !memory.HasExited) {
            memory.Write(State + 40, BitConverter.GetBytes(0));
            if (installed) {
                if (!memory.Read(memory.ModuleBase + Site, Original.Length).SequenceEqual(Original))
                    memory.Patch(memory.ModuleBase + Site, patch, Original);
                installed = false;
            }
            if (!everInstalled) memory.FreeUninstalled(cave);
        }
        disposed = true; memory.Dispose();
    }
}
