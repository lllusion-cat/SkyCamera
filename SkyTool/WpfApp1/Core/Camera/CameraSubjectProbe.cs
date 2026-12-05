using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace InfiniteEnergy.Camera;

// Experimental read-only inventory. A loaded stencil program is NOT evidence
// of a per-player mask. This never patches native code or changes visibility.
internal sealed class CameraSubjectProbe : IDisposable
{
    private readonly ActivityMemory memory;
    private readonly GameProcessIdentity target;
    internal CameraSubjectProbe(GameProcessIdentity target)
    {
        using var image = File.OpenRead(target.ImagePath);
        if (!GameImageVersions.Matches(Convert.ToHexString(SHA256.HashData(image)), CameraGameLayout.ImageSha256))
            throw new InvalidDataException("人物遮罩实验尚未支持此游戏版本。");
        this.target = target; memory = new(target.ProcessId, target);
    }
    internal sealed record Shader(int Index, string Name, bool FragmentReady);
    internal sealed record Snapshot(int Frame, ScenePlayerEntry[] Players, Shader[] Programs,
        string Status = "只读观察；尚未建立指定人物像素遮罩，不改变游戏画面。");
    internal Snapshot Read(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        long renderer = memory.Pointer(actor.Context + 0x1C0), backend = memory.Pointer(renderer + 0x1840);
        if (memory.Pointer(memory.ModuleBase + 0x4868340) != backend
            || memory.Pointer(backend) != memory.ModuleBase + 0x24D6560)
            throw new InvalidDataException("人物遮罩实验图形后端校验失败。");
        int count = memory.Int32(backend + 0xF40);
        if (count is < 1 or > 4096) throw new InvalidDataException("原生程序列表大小无效。");
        long pool = memory.Pointer(backend + 0xF48);
        byte[] entries = memory.Read(pool, count * 0x1A8), bits = memory.Read(memory.Pointer(backend + 0xF50), (count + 31) / 32 * 4);
        var programs = new List<Shader>();
        for (int i = 0; i < count; i++) {
            token.ThrowIfCancellationRequested();
            if ((bits[i / 8] & (1 << (i % 8))) == 0) continue;
            long pointer = BitConverter.ToInt64(entries, i * 0x1A8);
            if (pointer < 65536) continue;
            byte[] bytes = memory.Read(pointer, 128); int end = Array.IndexOf(bytes, (byte)0);
            if (end is < 1 or > 127) continue;
            string name = Encoding.ASCII.GetString(bytes, 0, end);
            if (!Candidate(name)) continue;
            programs.Add(new(i, name, BitConverter.ToInt64(entries, i * 0x1A8 + 0x88) != 0));
        }
        string map = CameraShotProtocol.Map(memory.Read, memory.ModuleBase);
        var players = ScenePlayerDataReader.Read(memory.Read, memory.ModuleBase, CameraGameLayout.ImageSha256, map, map, target.ProcessId, token);
        if (actor != LocalActorResolver.Resolve(memory, CameraGameLayout.Create())
            || map != CameraShotProtocol.Map(memory.Read, memory.ModuleBase)
            || pool != memory.Pointer(backend + 0xF48) || count != memory.Int32(backend + 0xF40))
            throw new InvalidDataException("场景或渲染列表已变化，本次样本已丢弃。");
        return new(memory.Int32(renderer + 0x17C0), players.Players, programs.ToArray());
    }
    internal static bool Candidate(string name) => name.Contains("Avatar", StringComparison.OrdinalIgnoreCase)
        || name.Contains("SkyKid", StringComparison.OrdinalIgnoreCase) || name.Contains("Stencil", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Composite", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Tonemap_", StringComparison.Ordinal);

    internal sealed record ShaderInterface(string Asset, string Sha256, int Bytes, int[] Inputs, int[] Outputs, string[] Bindings, string[] Names);
    internal static ShaderInterface Inspect(string asset, byte[] bytes)
    {
        if (bytes.Length < 20 || bytes.Length % 4 != 0 || BitConverter.ToUInt32(bytes) != 0x07230203)
            throw new InvalidDataException("人物遮罩实验资源不是有效 SPIR-V。");
        var names = new Dictionary<uint, string>(); var storage = new Dictionary<uint, uint>();
        var locations = new Dictionary<uint, int>(); var bindings = new Dictionary<uint, int>(); var sets = new Dictionary<uint, int>();
        for (int offset = 20; offset < bytes.Length;) {
            uint word = BitConverter.ToUInt32(bytes, offset); int length = (int)(word >> 16), op = (int)(word & 65535);
            if (length < 1 || length > (bytes.Length - offset) / 4) throw new InvalidDataException("人物遮罩着色器指令损坏。");
            uint A(int n) => BitConverter.ToUInt32(bytes, offset + n * 4);
            if (op == 5 && length >= 3) names[A(1)] = Encoding.UTF8.GetString(bytes, offset + 8, (length - 2) * 4).TrimEnd('\0');
            if (op == 59 && length >= 4) storage[A(2)] = A(3);
            if (op == 71 && length >= 4) {
                if (A(2) == 30) locations[A(1)] = (int)A(3);
                if (A(2) == 33) bindings[A(1)] = (int)A(3);
                if (A(2) == 34) sets[A(1)] = (int)A(3);
            }
            offset += length * 4;
        }
        int[] Locations(uint kind) => locations.Where(p => storage.GetValueOrDefault(p.Key) == kind).Select(p => p.Value).Order().ToArray();
        return new(asset, Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length, Locations(1), Locations(3),
            bindings.Select(p => $"set={sets.GetValueOrDefault(p.Key, -1)}, binding={p.Value}, name={names.GetValueOrDefault(p.Key, "")}").ToArray(), names.Values.ToArray());
    }
    internal static ShaderInterface[] InspectAssets(string imagePath)
    {
        using var pak = ZipFile.OpenRead(Path.Combine(Path.GetDirectoryName(imagePath), "pak", "initial.pak"));
        var result = new List<ShaderInterface>();
        foreach (var file in pak.Entries.Where(e => e.FullName.StartsWith("Data/Shaders/Bin/", StringComparison.Ordinal)
            && (e.FullName.EndsWith("-12f.win.fs.spv", StringComparison.Ordinal) || e.FullName.EndsWith("-12f.win.vs.spv", StringComparison.Ordinal))
            && Candidate(Path.GetFileName(e.FullName)))) {
            if (file.Length > 1024 * 1024) throw new InvalidDataException("着色器超过实验读取预算。");
            using var input = file.Open(); using var data = new MemoryStream(); input.CopyTo(data);
            result.Add(Inspect(file.FullName, data.ToArray()));
        }
        return result.ToArray();
    }
    public void Dispose() => memory.Dispose();
}
