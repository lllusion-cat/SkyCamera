using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.Json;
using Sky.Camera.ReShade;

// 独立实机诊断：固定明显的低饱和参数，比较开关两侧的原生成片；退出必交回控制。
internal static class ReShadeCaptureLive
{
    public static int Run(int pid, string executable, string directory)
    {
        Directory.CreateDirectory(directory);
        if (Process.GetProcessesByName("SkyCamera").Length > 0)
            throw new InvalidOperationException("请先正常关闭 SkyCamera，不能抢占现有控制器。");
        using var process = Process.GetProcessById(pid);
        long created = process.StartTime.ToUniversalTime().ToFileTimeUtc();
        string path = Path.GetFullPath(executable);
        void Verify() {
            process.Refresh();
            if (process.HasExited || process.StartTime.ToUniversalTime().ToFileTimeUtc() != created
                || !string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase)
                || !process.ProcessName.Equals("Sky", StringComparison.OrdinalIgnoreCase))
                throw new IOException("游戏进程身份已变化。");
        }
        Verify();
        using var capture = new InfiniteEnergy.Camera.CameraReShadeCaptureSource(new(pid, created, "Sky", path, ""));
        using var feedbackMap = MemoryMappedFile.OpenExisting(ReShadePacket.Name(pid, created), MemoryMappedFileRights.Read);
        using var feedback = feedbackMap.CreateViewAccessor(0, ReShadePacket.ByteSize, MemoryMappedFileAccess.Read);
        using var ipc = new ReShadeSharedMemory(pid, created);
        using var stream = new FileStream(Path.Combine(directory, "samples.jsonl"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        bool success = false;
        try {
            uint sequence = 1;
            foreach (bool apply in new[] { true, false }) {
                var settings = ReShadeSettings.Preset(0, true) with { ApplyToCapture = apply, Saturation = -1, Sharpen = 0, Bloom = 0, Contrast = 0, FilmGrain = 0 };
                string label = apply ? "capture-on" : "capture-off";
                string next = Path.Combine(directory, "next.request");
                if (File.Exists(next)) File.Delete(next);
                var timer = Stopwatch.StartNew(); bool confirmed = false;
                do {
                    Verify();
                    if (File.Exists(Path.Combine(directory, "stop.request"))) throw new OperationCanceledException("Requested diagnostic stop");
                    var packet = ipc.Exchange(settings, ReShadeCommand.Preset, sequence, capture: capture.Read());
                    ulong now = (ulong)Environment.TickCount64;
                    confirmed = packet.Status == ReShadeStatus.Applied && packet.AppliedSequence == sequence
                        && packet.MissingMask == 0 && packet.ApiVersion == 20 && packet.AddonHeartbeat > 0
                        && now >= packet.AddonHeartbeat && now - packet.AddonHeartbeat < 3000 && packet.CaptureState != 0;
                    var row = new { Time = DateTimeOffset.Now, label, confirmed, settings, packet.Sequence, packet.AppliedSequence,
                        packet.Status, packet.ActualEnabled, packet.CaptureState, packet.CaptureError, packet.PhotoFrames, packet.VideoFrames };
                    writer.WriteLine(JsonSerializer.Serialize(row));
                    // 不让诊断状态文件读写争用终止控制；完整样本始终写入共享读取的 JSONL。
                    try { File.WriteAllText(Path.Combine(directory, "progress.json"), JsonSerializer.Serialize(row)); }
                    catch (IOException) { }
                    if (confirmed && timer.Elapsed.TotalSeconds >= 3 && File.Exists(next)) break;
                    Thread.Sleep(100);
                } while (timer.Elapsed.TotalMinutes < 6);
                if (!confirmed || !File.Exists(next)) throw new TimeoutException("Diagnostic stage incomplete: " + label);
                sequence++;
            }
            success = true;
            return 0;
        } finally {
            ipc.Dispose();
            var timer = Stopwatch.StartNew(); ReShadePacket packet;
            do { feedback.Read(0, out packet); if (packet.Status == ReShadeStatus.Released && packet.ControllerToken == 0) break; Thread.Sleep(100); }
            while (timer.Elapsed.TotalSeconds < 5);
            bool restored = packet.Status == ReShadeStatus.Released && packet.ControllerToken == 0;
            File.WriteAllText(Path.Combine(directory, "completed.json"), JsonSerializer.Serialize(new { success, restored, packet.ActualEnabled, packet.Status }));
            if (!restored) throw new IOException("Game did not confirm diagnostic release");
        }
    }
}
