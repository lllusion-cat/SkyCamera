using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace InfiniteEnergy.Camera;

// Compatibility discovery deliberately has no write/allocate/invoke methods.
internal sealed class CompatibilityMemory : IDisposable
{
    private readonly Process _process;
    private readonly SafeProcessHandle _handle;
    private readonly GameProcessIdentity _identity;
    internal long Module { get; }
    internal int Size { get; }
    internal string VersionHint { get; }
    internal CompatibilityMemory(GameProcessIdentity identity)
    {
        _identity = identity; _process = Process.GetProcessById(identity.ProcessId);
        try
        {
            identity.Require(_process);
            _handle = OpenProcess(0x410, false, identity.ProcessId); // QUERY_INFORMATION | VM_READ
            if (_handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法只读连接游戏进程。");
            TargetProcessSelection.RequireHandle(_handle.DangerousGetHandle(), identity.CreatedFileTime);
            var module = _process.MainModule ?? throw new IOException("无法读取游戏主模块。");
            Module = module.BaseAddress.ToInt64(); Size = module.ModuleMemorySize;
            try { VersionHint = module.FileVersionInfo.FileVersion ?? "未知"; } catch { VersionHint = "未知"; }
        }
        catch { _handle?.Dispose(); _process.Dispose(); throw; }
    }
    internal void RequireIdentity() => _identity.Require(_process);
    internal byte[] Read(long address, int length)
    {
        if (length is < 1 or > 1024 * 1024 || address < 65536 || address > 0x00007FFFFFFFFFFF - length)
            throw new InvalidDataException("接口读取范围无效。");
        var bytes = new byte[length];
        if (!ReadProcessMemory(_handle, (IntPtr)address, bytes, (nuint)length, out nuint read) || read != (nuint)length)
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"接口读取失败：0x{address:X}。");
        return bytes;
    }
    internal void RequireRange(long address, int length, bool executable)
    {
        long end = checked(address + length);
        if (address < Module || length <= 0 || end > checked(Module + Size)) throw new InvalidDataException("接口超出主模块范围。");
        while (address < end)
        {
            var info = Query(address);
            bool readable = (info.Protect & 0xFF) is 0x02 or 0x04 or 0x08 or 0x20 or 0x40 or 0x80;
            bool execute = (info.Protect & 0xFF) is 0x20 or 0x40 or 0x80;
            if (info.State != 0x1000 || (info.Protect & 0x100) != 0 || !readable || executable && !execute)
                throw new InvalidDataException($"接口内存未提交、不可读或不可执行：0x{address:X}。");
            address = Math.Min(end, checked(info.BaseAddress.ToInt64() + (long)info.RegionSize));
        }
    }
    internal InterfaceMemoryRange[] ExecutableRanges()
    {
        var ranges = new List<InterfaceMemoryRange>();
        for (long address = Module, end = checked(Module + Size); address < end;)
        {
            var info = Query(address);
            long next = Math.Min(end, checked(info.BaseAddress.ToInt64() + (long)info.RegionSize));
            if (info.State == 0x1000 && (info.Protect & 0x100) == 0 && (info.Protect & 0xFF) is 0x20 or 0x40 or 0x80)
                ranges.Add(new(address, checked((int)(next - address))));
            address = next;
        }
        return ranges.ToArray();
    }
    private MemoryInfo Query(long address)
    {
        if (VirtualQueryEx(_handle, (IntPtr)address, out var info, (nuint)Marshal.SizeOf<MemoryInfo>()) == 0
            || info.RegionSize == 0 || checked(info.BaseAddress.ToInt64() + (long)info.RegionSize) <= address)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法检查接口内存权限。");
        return info;
    }
    public void Dispose() { _handle.Dispose(); _process.Dispose(); }
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        internal IntPtr BaseAddress, AllocationBase;
        internal uint AllocationProtect;
        internal ushort PartitionId;
        internal nuint RegionSize;
        internal uint State, Protect, Type;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadProcessMemory(SafeProcessHandle process, IntPtr address, [Out] byte[] bytes, nuint size, out nuint count);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nuint VirtualQueryEx(SafeProcessHandle process, IntPtr address, out MemoryInfo info, nuint size);
}
