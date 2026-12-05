using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace InfiniteEnergy.Camera;

// Read-only calibration build: no memory-write API or code patching.
internal sealed class CameraCalibrationReader : IDisposable
{
    private readonly Process _process;
    private readonly SafeProcessHandle _handle;
    private readonly GameProcessIdentity _target;
    private readonly long _module;
    private readonly (int Offset, int Length)[] _sections;
    private readonly ActivityLayout _layout = CameraGameLayout.Create();
    private readonly string _hash;
    internal CameraCalibrationReader(GameProcessIdentity target)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _process = Process.GetProcessById(target.ProcessId);
        try
        {
            target.Require(_process);
            using var image = File.OpenRead(target.ImagePath);
            _hash = Convert.ToHexString(SHA256.HashData(image));
            if (!GameImageVersions.Matches(_hash, _layout.ImageSha256)) throw new InvalidDataException("游戏版本未通过本地角色定位校验，未读取校准数据");
            _hash = _layout.ImageSha256;
            image.Position = 0;
            _sections = Sections(image);
            _handle = OpenProcess(0x0410, false, target.ProcessId);
            if (_handle.IsInvalid) throw Error("无法只读连接游戏，请以管理员身份重新打开 SkyCamera");
            TargetProcessSelection.RequireHandle(_handle.DangerousGetHandle(), target.CreatedFileTime);
            target.Require(_process);
            _module = _process.MainModule.BaseAddress.ToInt64();
        }
        catch { _handle?.Dispose(); _process.Dispose(); throw; }
    }
    private (int, int)[] Sections(Stream image)
    {
        using var reader = new BinaryReader(image, Encoding.UTF8, true);
        image.Position = 0x3C; int pe = reader.ReadInt32();
        if (pe < 0x40 || pe > image.Length - 256) throw new InvalidDataException("游戏映像头无效");
        image.Position = pe;
        if (reader.ReadUInt32() != 0x4550 || reader.ReadUInt16() != 0x8664) throw new InvalidDataException("需要 x64 游戏映像");
        int count = reader.ReadUInt16(); image.Position = pe + 20;
        int optionalBytes = reader.ReadUInt16(); image.Position = pe + 24 + optionalBytes;
        var ranges = new List<(int, int)>(); int total = 0;
        if (count > 96) throw new InvalidDataException("映像节数量无效");
        for (int i = 0; i < count; i++)
        {
            byte[] section = reader.ReadBytes(40);
            if (section.Length != 40) throw new InvalidDataException("映像节不完整");
            uint flags = BitConverter.ToUInt32(section, 36);
            if ((flags & 0x80000000) == 0 || (flags & 0x20000000) != 0) continue;
            int size = BitConverter.ToInt32(section, 8), offset = BitConverter.ToInt32(section, 12);
            if (size < 0 || offset < 0 || (long)offset + size > _process.MainModule.ModuleMemorySize)
                throw new InvalidDataException("映像数据节范围无效");
            total = checked(total + size);
            if (total > 32 * 1024 * 1024) throw new InvalidDataException("校准数据节超出 32 MB 读取上限");
            ranges.Add((offset, size));
        }
        return ranges.ToArray();
    }
    private sealed record Owner(long Context, long Avatar, long Player, long Appearance, long Node, string Token);
    private Owner Resolve()
    {
        long context = Pointer(_module + _layout.ContextGlobal);
        if (Pointer(context) != _module + _layout.ContextVtable) throw new InvalidDataException("游戏对象校验失败");
        long avatar = Pointer(context + 0x330), player = checked(avatar + 0x30);
        if (Pointer(player) != _module + _layout.PlayerVtable || Read(player + 0xB930, 1)[0] != 1)
            throw new InvalidDataException("本地角色校验失败");
        long relative = player + 0x38, global = _module + _layout.PositionRelative;
        long position = checked(relative + BitConverter.ToInt64(Read(relative, 8)));
        if (position != checked(global + BitConverter.ToInt64(Read(global, 8)))) throw new InvalidDataException("角色位置引用不一致");
        byte[] xyz = Read(position, 12);
        for (int i = 0; i < 12; i += 4)
            if (!float.IsFinite(BitConverter.ToSingle(xyz, i))) throw new InvalidDataException("角色坐标无效");
        long node = Pointer(player + 0x78), appearance = Pointer(player + 0x98);
        if (Pointer(node) != player || Pointer(node + 0x658) != player) throw new InvalidDataException("场景角色归属不一致");
        byte[] token = new[] { context, avatar, player, appearance, node }.SelectMany(BitConverter.GetBytes)
            .Concat(Read(player + 0xB934, 16)).ToArray();
        if (Pointer(context + 0x330) != avatar || Pointer(_module + _layout.ContextGlobal) != context)
            throw new InvalidDataException("角色正在切换");
        return new(context, avatar, player, appearance, node, Convert.ToHexString(SHA256.HashData(token)));
    }
    internal CameraSample Capture(CameraPose pose, CancellationToken cancellation)
    {
        _target.Require(_process);
        string map = Map(); Owner owner = Resolve(); var fields = new List<CameraField>();
        void Scan(string area, long address, int offset, int length, bool floatsOnly)
        {
            for (int at = 0; at < length; at += 16384)
            {
                cancellation.ThrowIfCancellationRequested();
                byte[] bytes = Read(address + at, Math.Min(16384, length - at));
                for (int i = 0; i + 4 <= bytes.Length; i += 4)
                {
                    float f = BitConverter.ToSingle(bytes, i);
                    float? plausible = float.IsFinite(f) && f >= 0.15f && f <= 150f ? f : null;
                    if (floatsOnly && !plausible.HasValue) continue;
                    string fingerprint = Convert.ToHexString(SHA256.HashData(bytes.AsSpan(i, 4)))[..16];
                    fields.Add(new(area, checked(offset + at + i), fingerprint, plausible));
                    if (fields.Count > 200000) throw new InvalidDataException("校准候选过多，已停止本次采样");
                }
            }
        }
        Scan("Player", owner.Player, 0, 0xC000, false);
        Scan("Appearance", owner.Appearance, 0, 0x2400, false);
        // Discover candidate camera storage without assigning unverified meanings to pointers.
        // Scan bounded, committed private data owned by the verified context, one level deep.
        int contextBytes = ReadableBytes(owner.Context, 0x2000);
        if (contextBytes < 0x338) throw new InvalidDataException("游戏对象可读范围不足");
        Scan("Context", owner.Context, 0, contextBytes, false);
        var visited = new HashSet<long> { owner.Context, owner.Player, owner.Appearance, owner.Node };
        byte[] pointers = Read(owner.Context, Math.Min(contextBytes, 0x1000));
        int children = 0;
        for (int offset = 0; offset + 8 <= pointers.Length && children < 96; offset += 8)
        {
            cancellation.ThrowIfCancellationRequested();
            long candidate = BitConverter.ToInt64(pointers, offset);
            if (candidate < 0x10000 || candidate > 0x00007FFFFFFFFFFF || candidate % 8 != 0 || !visited.Add(candidate)) continue;
            int bytes = ReadableBytes(candidate, 0x1000);
            if (bytes < 16) continue;
            string token = Convert.ToHexString(SHA256.HashData(BitConverter.GetBytes(candidate)))[..16];
            Scan($"ContextRef+0x{offset:X}/{token}", candidate, 0, bytes, true);
            children++;
        }
        foreach (var section in _sections) Scan("Module", _module + section.Offset, section.Offset, section.Length, true);
        cancellation.ThrowIfCancellationRequested(); _target.Require(_process);
        if (owner != Resolve() || map != Map()) throw new InvalidDataException("采样期间角色或地图已变化，请重试");
        return new(pose, _target.ProcessId, _target.CreatedFileTime, _hash, owner.Token, map, DateTimeOffset.Now, fields.ToArray());
    }
    private int ReadableBytes(long address, int maximum)
    {
        if (VirtualQueryEx(_handle, (IntPtr)address, out var info, (nuint)Marshal.SizeOf<MemoryRegion>()) == 0
            || info.State != 0x1000 || info.Type != 0x20000 || (info.Protect & 0x100) != 0
            || (info.Protect & 0xFF) is not (0x02 or 0x04 or 0x08)) return 0;
        long available = checked(info.BaseAddress.ToInt64() + (long)info.RegionSize - address);
        return (int)Math.Min(maximum, Math.Max(0, available)) & ~3;
    }
    private string Map()
    {
        var bytes = new List<byte>();
        for (int i = 0; i < 128; i++)
        {
            byte b = Read(_module + 0x4867000 + i, 1)[0];
            if (b == 0 || b == 10)
            {
                string line = new UTF8Encoding(false, true).GetString(bytes.ToArray()).TrimEnd('\r');
                const string prefix = "CurrentLevel=";
                if (!line.StartsWith(prefix, StringComparison.Ordinal) || line.Length == prefix.Length) break;
                return line[prefix.Length..];
            }
            bytes.Add(b);
        }
        throw new InvalidDataException("地图记录未就绪");
    }
    private long Pointer(long address)
    {
        long pointer = BitConverter.ToInt64(Read(address, 8));
        if (pointer < 0x10000 || pointer > 0x00007FFFFFFFFFFF || pointer % 8 != 0) throw new InvalidDataException("对象指针无效");
        return pointer;
    }
    private byte[] Read(long address, int length)
    {
        if (address < 0x10000 || length <= 0 || checked(address + length) > 0x00007FFFFFFFFFFF) throw new InvalidDataException("读取范围无效");
        var bytes = new byte[length];
        if (!ReadProcessMemory(_handle, (IntPtr)address, bytes, (nuint)length, out nuint count) || count != (nuint)length)
            throw Error("校准读取失败，请确认角色已进入地图");
        return bytes;
    }
    private static Win32Exception Error(string message) => new(Marshal.GetLastWin32Error(), message);
    public void Dispose() { _handle.Dispose(); _process.Dispose(); }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint rights, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadProcessMemory(SafeProcessHandle handle, IntPtr at, [Out] byte[] data, nuint size, out nuint count);
    [StructLayout(LayoutKind.Sequential)] private struct MemoryRegion
    { public IntPtr BaseAddress, AllocationBase; public uint AllocationProtect; public nuint RegionSize; public uint State, Protect, Type; }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nuint VirtualQueryEx(SafeProcessHandle handle, IntPtr at, out MemoryRegion info, nuint size);
}
