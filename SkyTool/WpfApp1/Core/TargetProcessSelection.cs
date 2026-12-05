using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace InfiniteEnergy
{
    internal static class GameImageVersions
    {
        internal const string Canonical = "FA21A17D71C489F167F17D6077880AE720824EDBD4C4403969FC696744765C0C";
        internal const string Repack20261205 = "DDB43767F9921719AC78A08053B1B17E8F81FB679503CB8CCA44653A5D52FF75";
        // Full loaded .text and the normalized immutable .rdata prefix were
        // compared with the canonical build. Preserve its logical data version.
        // Only this explicit pair is equivalent; unrelated profiles stay exact.
        internal static bool Matches(string actual, string expected) =>
            string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)
            || (string.Equals(expected, Canonical, StringComparison.OrdinalIgnoreCase)
                && string.Equals(actual, Repack20261205, StringComparison.OrdinalIgnoreCase));
    }

    internal sealed record GameProcessIdentity(int ProcessId, long CreatedFileTime, string ProcessName,
        string ImagePath, string WindowTitle)
    {
        public static GameProcessIdentity Capture(Process process)
        {
            if (process.HasExited) throw new InvalidOperationException("该游戏进程已退出，请刷新列表");
            long created = process.StartTime.ToUniversalTime().ToFileTimeUtc();
            string path = Path.GetFullPath(process.MainModule?.FileName
                ?? throw new InvalidOperationException("无法读取游戏程序路径"));
            return new GameProcessIdentity(process.Id, created, process.ProcessName, path, process.MainWindowTitle);
        }

        public void Require(Process process)
        {
            if (process.HasExited || process.Id != ProcessId
                || process.StartTime.ToUniversalTime().ToFileTimeUtc() != CreatedFileTime
                || !string.Equals(process.ProcessName, ProcessName, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetFullPath(process.MainModule?.FileName ?? ""), ImagePath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("选中的游戏进程已退出或身份已变化；请刷新进程列表后重新选择");
        }
    }

    // Current selects the visible workspace. Readers/controllers capture their own
    // identity at construction and never follow subsequent workspace selections.
    internal static class TargetProcessSelection
    {
        private static GameProcessIdentity _current;
        public static GameProcessIdentity Current => Volatile.Read(ref _current);
        public static bool IsBound => Current != null;

        public static void Bind(GameProcessIdentity identity)
        {
            if (identity == null) throw new ArgumentNullException(nameof(identity));
            using var process = Process.GetProcessById(identity.ProcessId);
            identity.Require(process);
            if (Interlocked.CompareExchange(ref _current, identity, null) != null)
                throw new InvalidOperationException("已选择目标；请通过主窗口切换账号工作区");
        }

        internal static void SelectWorkspace(GameProcessIdentity expected, GameProcessIdentity next)
        {
            if (next != null)
            {
                using var process = Process.GetProcessById(next.ProcessId);
                next.Require(process);
            }
            RestoreSelection(expected, next);
        }

        // Rollback may restore an exited account as the visible selection. Every
        // actual connection still validates its captured identity independently.
        internal static void RestoreSelection(GameProcessIdentity expected, GameProcessIdentity next)
        {
            if (!ReferenceEquals(Interlocked.CompareExchange(ref _current, next, expected), expected))
                throw new InvalidOperationException("目标会话已变化，未切换游戏进程");
        }

        public static Process Open(string processName)
        {
            return Open(processName, Current);
        }

        internal static Process Open(string processName, GameProcessIdentity selected)
        {
            if (selected != null)
            {
                if (!string.Equals(processName, selected.ProcessName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("配置中的游戏进程与选中目标不一致");
                Process process;
                try { process = Process.GetProcessById(selected.ProcessId); }
                catch (ArgumentException)
                { throw new InvalidOperationException("选中的游戏进程已退出；请在下拉列表重新选择，不会自动连接其他账号"); }
                try { selected.Require(process); return process; }
                catch { process.Dispose(); throw; }
            }

            // Used by the isolated controller tests and legacy callers only. The
            // desktop session always binds explicitly before enabling its workspace.
            Process[] matches = Process.GetProcessesByName(processName);
            if (matches.Length == 1) return matches[0];
            foreach (Process match in matches) match.Dispose();
            throw new InvalidOperationException(matches.Length == 0 ? "未找到游戏，等待启动" : "发现多个游戏进程，请先选择目标");
        }

        public static void Require(Process process) => Current?.Require(process);

        // Validate the actual memory handle, not just a PID looked up earlier:
        // Windows can recycle a PID between the identity check and OpenProcess.
        public static void RequireHandle(IntPtr handle, long expectedCreatedFileTime)
        {
            if (!GetProcessTimes(handle, out long created, out _, out _, out _)
                || created != expectedCreatedFileTime)
                throw new InvalidOperationException("游戏进程句柄身份校验失败，未访问其他进程");
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit,
            out long kernel, out long user);
    }
}
