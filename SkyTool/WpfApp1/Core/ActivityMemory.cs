using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace InfiniteEnergy
{
    internal sealed class NearAllocationException(string message) : InvalidOperationException(message);

    internal sealed class ActivityMemory : IDisposable
    {
        // Scene shaders retain immutable configurations for the strength slider.
        // Keep this bounded while allowing the renderer's 32 MiB arena.
        internal const int MaxNearDataBytes = 32 * 1024 * 1024;
        private readonly SafeProcessHandle _handle;
        private readonly Process _process;
        private readonly GameProcessIdentity _target;
        public long ModuleBase { get; }
        public bool HasExited => _process.HasExited;
        public ActivityMemory(int processId, GameProcessIdentity target = null)
        {
            _process = Process.GetProcessById(processId);
            try
            {
                _target = target ?? TargetProcessSelection.Current ?? GameProcessIdentity.Capture(_process);
                _target.Require(_process);
                long created = _process.StartTime.ToUniversalTime().ToFileTimeUtc();
                _handle = OpenProcess(0x0438, false, processId);
                if (_handle.IsInvalid) throw Error("无法连接状态控制，请以管理员身份运行");
                TargetProcessSelection.RequireHandle(_handle.DangerousGetHandle(), created);
                ModuleBase = _process.MainModule.BaseAddress.ToInt64();
            }
            catch { _handle?.Dispose(); _process.Dispose(); throw; }
        }
        public byte[] Read(long address, int length)
        {
            Check(address, length);
            byte[] bytes = new byte[length];
            if (!ReadProcessMemory(_handle, new IntPtr(address), bytes, (UIntPtr)length, out var count)
                || count.ToUInt64() != (ulong)length) throw Error("状态读取失败，等待有效角色");
            return bytes;
        }
        public long Pointer(long address, string field = null)
        {
            long p;
            try { p = BitConverter.ToInt64(Read(address, 8), 0); }
            catch (Exception ex) when (field != null)
            { throw new InvalidDataException($"{field}读取失败（字段 0x{address:X}）：{ex.Message}", ex); }
            try { Check(p, 1); }
            catch (InvalidDataException ex) when (field != null)
            { throw new InvalidDataException($"{field}指针无效（字段 0x{address:X}，值 0x{p:X}），等待角色加载", ex); }
            return p;
        }
        public int Int32(long address) => BitConverter.ToInt32(Read(address, 4), 0);
        public float Float(long address) => BitConverter.ToSingle(Read(address, 4), 0);
        public byte Byte(long address) => Read(address, 1)[0];
        public long ResolveTickCount64()
            => ResolveSystemFunction("GetTickCount64");
        public long ResolvePerformanceCounter()
            => ResolveSystemFunction("QueryPerformanceCounter");
        internal long ResolveWindowFunction(string name) => ResolveSystemFunction(name, "user32.dll");
        private long ResolveSystemFunction(string name, string library = "kernel32.dll")
        {
            // Resolve the actual containing DLL: kernel32 exports may forward to KernelBase.
            IntPtr function = GetProcAddress(GetModuleHandle(library), name);
            if (function == IntPtr.Zero) throw Error("无法定位状态续期时钟");
            using var self = Process.GetCurrentProcess();
            long address = function.ToInt64();
            ProcessModule local = self.Modules.Cast<ProcessModule>().Single(m => address >= m.BaseAddress.ToInt64()
                && address < m.BaseAddress.ToInt64() + m.ModuleMemorySize);
            ProcessModule remote = _process.Modules.Cast<ProcessModule>().Single(m =>
                string.Equals(m.FileName, local.FileName, StringComparison.OrdinalIgnoreCase)
                && m.ModuleMemorySize == local.ModuleMemorySize);
            long target = checked(remote.BaseAddress.ToInt64() + address - local.BaseAddress.ToInt64());
            byte[] expected = new byte[24]; Marshal.Copy(function, expected, 0, expected.Length);
            if (!Read(target, expected.Length).SequenceEqual(expected))
                throw new InvalidDataException("状态续期时钟代码校验失败");
            return target;
        }
        public void Write(long address, byte[] bytes)
        {
            _target.Require(_process);
            Check(address, bytes.Length);
            if (!WriteProcessMemory(_handle, new IntPtr(address), bytes, (UIntPtr)bytes.Length, out var count)
                || count.ToUInt64() != (ulong)bytes.Length) throw Error("状态写入失败");
        }
        public long AllocateNear(long target, int dataBytes = 4096)
        {
            _target.Require(_process);
            if (dataBytes < 4096 || dataBytes > MaxNearDataBytes || dataBytes % 4096 != 0)
                throw new ArgumentOutOfRangeException(nameof(dataBytes));
            long aligned = target & ~0xFFFFL;
            for (long distance = 0x10000; distance < 0x70000000; distance += 0x10000)
                foreach (long address in new[] { aligned - distance, aligned + distance })
                {
                    if (address < 0x10000) continue;
                    // Code and its heartbeat data use separate pages/protections.
                    IntPtr value = VirtualAllocEx(_handle, new IntPtr(address), (UIntPtr)(4096 + dataBytes), 0x3000, 0x04);
                    if (value != IntPtr.Zero) return value.ToInt64();
                }
            throw new NearAllocationException("无法在蜡烛更新代码附近分配内存");
        }
        public void MakeExecutable(long address, int length)
        {
            _target.Require(_process);
            if (!VirtualProtectEx(_handle, new IntPtr(address), (UIntPtr)length, 0x20, out _))
                throw Error("无法设置蜡烛更新代码保护");
            if (!FlushInstructionCache(_handle, new IntPtr(address), (UIntPtr)length)) throw Error("无法刷新指令缓存");
        }
        public bool IsExecuting(long address, int length)
        {
            _target.Require(_process);
            Check(address, length);
            using var threads = new PausedThreads(_process.Id);
            return threads.InstructionPointers.Any(ip => ip >= address && ip < address + length);
        }
        public void FreeUninstalled(long address)
        {
            _target.Require(_process);
            if (address != 0 && !VirtualFreeEx(_handle, new IntPtr(address), UIntPtr.Zero, 0x8000))
                throw Error("无法释放尚未使用的蜡烛更新内存");
        }
        public void Patch(long site, byte[] expected, byte[] replacement)
        {
            _target.Require(_process);
            if (expected.Length != replacement.Length) throw new ArgumentException("Patch length mismatch");
            for (int attempt = 0; attempt < 40; attempt++)
            {
                using var threads = new PausedThreads(_process.Id);
                if (threads.InstructionPointers.Any(ip => ip >= site && ip < site + expected.Length))
                { threads.Dispose(); Thread.Sleep(5); continue; }
                if (!Read(site, expected.Length).SequenceEqual(expected))
                    throw new InvalidDataException("蜡烛更新代码与验证版本不一致，未覆盖现有修改");
                if (!VirtualProtectEx(_handle, new IntPtr(site), (UIntPtr)replacement.Length, 0x40, out uint old))
                    throw Error("无法修改蜡烛更新代码保护");
                try
                {
                    try
                    {
                        Write(site, replacement);
                        if (!Read(site, replacement.Length).SequenceEqual(replacement)) throw new IOException("蜡烛更新代码读回不一致");
                    }
                    catch
                    {
                        // Threads are still paused; undo a failed or partial instruction write.
                        Write(site, expected);
                        FlushInstructionCache(_handle, new IntPtr(site), (UIntPtr)expected.Length);
                        throw;
                    }
                }
                finally
                {
                    bool protectedAgain = VirtualProtectEx(_handle, new IntPtr(site), (UIntPtr)replacement.Length, old, out _);
                    bool flushed = FlushInstructionCache(_handle, new IntPtr(site), (UIntPtr)replacement.Length);
                    if (!protectedAgain || !flushed) throw Error("蜡烛更新代码已写入，但保护或缓存恢复失败");
                }
                return;
            }
            throw new InvalidOperationException("蜡烛更新代码正在执行，请关闭再开启此开关重试");
        }
        private static void Check(long address, int length)
        {
            if (address < 0x10000 || length < 1 || address > 0x00007FFFFFFFFFFF - length)
                throw new InvalidDataException("状态指针无效，等待地图加载完成");
        }
        private static Win32Exception Error(string message) => new Win32Exception(Marshal.GetLastWin32Error(), message);
        public void Dispose() { _handle.Dispose(); _process.Dispose(); }

        private sealed class PausedThreads : IDisposable
        {
            private readonly List<SafeWaitHandle> _threads = new List<SafeWaitHandle>();
            public readonly List<long> InstructionPointers = new List<long>();
            public PausedThreads(int pid)
            {
                IntPtr buffer = Marshal.AllocHGlobal(1248);
                IntPtr context = new IntPtr((buffer.ToInt64() + 15) & ~15L);
                try
                {
                    using var process = Process.GetProcessById(pid);
                    foreach (ProcessThread thread in process.Threads)
                    {
                        using (thread)
                        {
                            SafeWaitHandle handle = OpenThread(0x004A, false, (uint)thread.Id);
                            if (handle.IsInvalid) { handle.Dispose(); throw Error("无法暂停游戏线程，未安装蜡烛保持"); }
                            if (SuspendThread(handle) == uint.MaxValue) { handle.Dispose(); throw Error("无法暂停游戏线程"); }
                            _threads.Add(handle);
                            Marshal.Copy(new byte[1232], 0, context, 1232);
                            Marshal.WriteInt32(context, 48, 0x00100001); // AMD64 CONTEXT_CONTROL.
                            if (!GetThreadContext(handle, context)) throw Error("无法核对游戏线程指令位置");
                            InstructionPointers.Add(Marshal.ReadInt64(context, 248));
                        }
                    }
                    if (_threads.Count == 0) throw new InvalidOperationException("游戏线程已退出");
                }
                catch { Dispose(); throw; }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            public void Dispose()
            {
                for (int i = _threads.Count - 1; i >= 0; i--)
                { ResumeThread(_threads[i]); _threads[i].Dispose(); }
                _threads.Clear();
            }
        }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadProcessMemory(SafeProcessHandle handle, IntPtr address, [Out] byte[] bytes, UIntPtr size, out UIntPtr count);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteProcessMemory(SafeProcessHandle handle, IntPtr address, byte[] bytes, UIntPtr size, out UIntPtr count);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr VirtualAllocEx(SafeProcessHandle handle, IntPtr address, UIntPtr size, uint type, uint protection);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualFreeEx(SafeProcessHandle handle, IntPtr address, UIntPtr size, uint type);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualProtectEx(SafeProcessHandle handle, IntPtr address, UIntPtr size, uint protection, out uint old);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool FlushInstructionCache(SafeProcessHandle handle, IntPtr address, UIntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeWaitHandle OpenThread(uint access, bool inherit, uint id);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint SuspendThread(SafeWaitHandle thread);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint ResumeThread(SafeWaitHandle thread);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetThreadContext(SafeWaitHandle thread, IntPtr context);
    }
}
