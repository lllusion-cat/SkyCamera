using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Sky.Camera.ReShade;

// 实机诊断入口，使用生产协议；每阶段自动限时，异常/结束均释放接管。
internal static class ReShadeEffectsLive
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder text, ref uint length);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);
    public static int Run(int pid, string executable, string directory)
    {
        Directory.CreateDirectory(directory);
        using var game = Process.GetProcessById(pid);
        long created = game.StartTime.ToUniversalTime().ToFileTimeUtc();
        void VerifyIdentity()
        {
            game.Refresh();
            nint handle = OpenProcess(0x1000, false, pid);
            if (handle == 0) throw new IOException("Cannot query game identity");
            try {
                uint length = 32768; var path = new StringBuilder((int)length);
                if (game.HasExited || game.StartTime.ToUniversalTime().ToFileTimeUtc() != created
                    || !QueryFullProcessImageName(handle, 0, path, ref length)
                    || !Path.GetFullPath(path.ToString()).Equals(Path.GetFullPath(executable), StringComparison.OrdinalIgnoreCase)
                    || !game.ProcessName.Equals("sky", StringComparison.OrdinalIgnoreCase)) throw new IOException("Game identity changed");
            } finally { CloseHandle(handle); }
        }
        VerifyIdentity();
        if (Process.GetProcessesByName("SkyCamera").Length > 0) throw new InvalidOperationException("Close SkyCamera before live diagnostics");
        using var capture = new InfiniteEnergy.Camera.CameraReShadeCaptureSource(new(pid, created, "Sky", Path.GetFullPath(executable), ""));
        var phases = new[] {
            ("disabled", ReShadeSettings.Preset(0, false)),
            ("clear", ReShadeSettings.Preset(0, true)),
            ("dream", ReShadeSettings.Preset(1, true)),
            ("cinema", ReShadeSettings.Preset(2, true)),
            ("high-contrast", ReShadeSettings.Preset(3, true)),
            ("cyberpunk", ReShadeSettings.Preset(4, true)),
            ("competitive", ReShadeSettings.Preset(5, true)),
            ("monochrome", ReShadeSettings.Preset(6, true)),
            ("parameter", ReShadeSettings.Preset(0, true) with { Saturation = -.8f, Contrast = .35f }),
            ("disabled-again", ReShadeSettings.Preset(0, false)),
            ("reenabled", ReShadeSettings.Preset(0, true))
        };
        string name = ReShadePacket.Name(pid, created);
        using var feedbackMap = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
        using var feedback = feedbackMap.CreateViewAccessor(0, ReShadePacket.ByteSize, MemoryMappedFileAccess.Read);
        using var ipc = new ReShadeSharedMemory(pid, created);
        bool success = false;
        try {
            uint sequence = 1;
            foreach (var (label, settings) in phases) {
                VerifyIdentity();
                string next = Path.Combine(directory, "next.request");
                if (File.Exists(next)) File.Delete(next);
                var timer = Stopwatch.StartNew(); bool confirmed = false; ReShadePacket packet = default;
                do {
                    if (File.Exists(Path.Combine(directory, "stop.request"))) throw new OperationCanceledException("Live test stopped");
                    VerifyIdentity();
                    packet = ipc.Exchange(settings, ReShadeCommand.Preset, sequence, capture:settings.Enabled ? capture.Read() : default);
                    ulong now = (ulong)Environment.TickCount64;
                    confirmed = packet.Status == ReShadeStatus.Applied && packet.AppliedSequence == sequence && packet.MissingMask == 0
                        && packet.ApiVersion == 20 && packet.ActualEnabled == (settings.Enabled ? 1u : 0u)
                        && now >= packet.AddonHeartbeat && now - packet.AddonHeartbeat < 3000;
                    try {File.WriteAllText(Path.Combine(directory, "progress.json"), JsonSerializer.Serialize(new { label, confirmed, sequence, settings, packet.Status, packet.AppliedSequence, packet.ActualEnabled, packet.MissingMask }));}catch(IOException){}
                    if (confirmed && timer.Elapsed.TotalSeconds >= 4 && (File.Exists(next)||File.Exists(Path.Combine(directory,"auto.request")))) break;
                    Thread.Sleep(100);
                } while (timer.Elapsed.TotalSeconds < 20);
                if (!confirmed) throw new IOException("Game did not confirm stage: " + label);
                File.AppendAllText(Path.Combine(directory, "results.jsonl"), JsonSerializer.Serialize(new { label, confirmed, sequence, settings, packet.Status, packet.AppliedSequence, packet.ActualEnabled, packet.MissingMask }) + Environment.NewLine);
                sequence++;
            }
            success = true;
            return 0;
        } finally {
            ipc.Dispose();
            var wait = Stopwatch.StartNew(); ReShadePacket packet;
            do { feedback.Read(0, out packet); if (packet.Status == ReShadeStatus.Released && packet.ControllerToken == 0) break; Thread.Sleep(100); } while (wait.Elapsed.TotalSeconds < 5);
            bool restored = packet.Status == ReShadeStatus.Released && packet.ControllerToken == 0;
            File.WriteAllText(Path.Combine(directory, "completed.json"), JsonSerializer.Serialize(new { success, restored, packet.ActualEnabled, packet.Status }));
            if (!restored) throw new IOException("Game did not confirm release");
        }
    }
}
