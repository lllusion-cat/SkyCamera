using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;

internal sealed record CameraProcessEntry(int ProcessId, GameProcessIdentity Identity, string WindowTitle, string Failure)
{
    internal static CameraProcessEntry Placeholder => new(0, null, "", "");
    public string Label => ProcessId == 0 ? "请选择游戏进程"
        : $"PID {ProcessId} · {(Identity == null ? "无法连接（权限不足或已退出）" : string.IsNullOrWhiteSpace(WindowTitle) ? "光遇" : WindowTitle)}";
}

internal static class CameraProcessCatalog
{
    internal static CameraProcessEntry[] Enumerate()
    {
        var entries = new List<CameraProcessEntry>();
        foreach (var process in Process.GetProcessesByName("Sky"))
        {
            using (process)
            {
                int pid = process.Id;
                try
                {
                    var identity = GameProcessIdentity.Capture(process);
                    entries.Add(new(pid, identity, identity.WindowTitle, ""));
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
                {
                    // Discovery remains visible even when identity validation cannot complete.
                    // A PID alone must never authorize reading game memory.
                    entries.Add(new(pid, null, "", ex.Message));
                }
            }
        }
        return entries.OrderBy(e => e.ProcessId).ToArray();
    }
    internal static CameraProcessEntry[] RetainSelection(IEnumerable<CameraProcessEntry> discovered, GameProcessIdentity selected)
    {
        var entries = discovered.ToList();
        if (selected == null) return entries.ToArray();
        int index = entries.FindIndex(e => e.Identity != null && e.Identity.ProcessId == selected.ProcessId
            && e.Identity.CreatedFileTime == selected.CreatedFileTime
            && string.Equals(e.Identity.ImagePath, selected.ImagePath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(e.Identity.ProcessName, selected.ProcessName, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) entries[index] = entries[index] with { Identity = selected };
        else entries.Add(new(selected.ProcessId, selected, "原会话（未确认在线）", ""));
        return entries.ToArray();
    }
}
