using System.IO;
using System.Text.Json;
using InfiniteEnergy.Camera;

internal static class CameraDebugLogChecks
{
    internal static async Task RunAsync(Action<bool, string> check, string output)
    {
        string root = Path.Combine(output, "debug-fixture-" + Guid.NewGuid().ToString("N"));
        var log = new CameraDebugLog(root, 2048);
        log.Record("startup", new { Stage = "before-enable" });
        check(!Directory.Exists(root) && !log.Enabled, "disabled debug buffers startup evidence without creating log files");
        check(log.Enable(new { OS = "fixture", Version = "0.8" }), "debug opens a distinct per-launch folder on explicit enable");
        var grading = CameraProfessional.Default with { Enabled = true, Contrast = 37, HueDegrees = 22 };
        log.Record("settings", new { Professional = grading, Rotation = new CameraRotation { Enabled = true, Strength = 87 } });
        log.Changed("account-a", "readback", new { PID = 10, Active = true });
        log.Changed("account-a", "readback", new { PID = 10, Active = true });
        log.Changed("account-b", "readback", new { PID = 20, Active = true });
        log.Changed("account-a", "readback", new { PID = 10, Active = false });
        await Task.WhenAll(Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 40; i++) log.Record("concurrent", new { Worker = worker, Sequence = i });
        })));
        var cycle = new List<object>(); cycle.Add(cycle);
        log.Record("unserializable", cycle);
        await log.DisableAsync();
        check(!log.Enabled && log.LastError.Length == 0, "debug drains background writes and tolerates an unserializable event without stopping callers");
        var files = Directory.GetFiles(log.Folder, "*.jsonl").Order().ToArray();
        var entries = files.SelectMany(File.ReadAllLines).Select(line => JsonDocument.Parse(line).RootElement.Clone()).ToArray();
        check(files.Length > 1 && entries.Any(e => e.GetProperty("Event").GetString() == "startup"),
            "debug rotates into readable segments and retains events captured before enabling");
        check(entries.Count(e => e.GetProperty("Event").GetString() == "concurrent") == 160,
            "concurrent producers retain every queued operation before shutdown completes");
        check(entries.Count(e => e.GetProperty("Event").GetString() == "readback") == 3,
            "unchanged readbacks are deduplicated independently for each pinned account");
        var settings = entries.Single(e => e.GetProperty("Event").GetString() == "settings").GetProperty("Data");
        check(settings.GetProperty("Professional").GetProperty("Contrast").GetInt32() == 37
            && settings.GetProperty("Professional").GetProperty("HueDegrees").GetInt32() == 22
            && settings.GetProperty("Professional").GetProperty("MasterCurve").GetProperty("Points").GetArrayLength() == 2
            && settings.GetProperty("Rotation").GetProperty("Strength").GetInt32() == 87,
            "debug serializes internal camera settings and curve points rather than empty objects or recursive computed properties");
        check(entries.All(e => e.TryGetProperty("Utc", out _) && e.TryGetProperty("ElapsedMs", out _) && e.TryGetProperty("Thread", out _)),
            "each debug record carries wall time, monotonic elapsed time and thread identity");
        long total = files.Sum(f => new FileInfo(f).Length);
        log.Record("after-disable"); await Task.Delay(20);
        check(Directory.GetFiles(log.Folder).Sum(f => new FileInfo(f).Length) == total, "disabling debug stops disk writes");
        check(log.Enable(new { Restart = true }), "debug can be enabled again without restarting the application");
        log.Record("resumed"); await log.DisableAsync();
        check(files.All(File.Exists) && Directory.GetFiles(log.Folder, "*.jsonl").Length > files.Length,
            "reenabling debug preserves earlier segments instead of truncating them");

        var history = new CameraDebugLog(root);
        for (int i = 0; i < CameraDebugLog.HistoryCapacity + 10; i++) history.Record("history", new { Index = i });
        check(history.Enable(null), "a separate debug session receives a unique folder");
        await history.DisableAsync();
        var historyEntries = Directory.GetFiles(history.Folder, "*.jsonl").SelectMany(File.ReadAllLines)
            .Select(line => JsonDocument.Parse(line).RootElement.Clone()).ToArray();
        check(historyEntries.First().GetProperty("Data").GetProperty("StartupEventsOmitted").GetInt64() == 10
            && historyEntries.Count(e => e.GetProperty("Event").GetString() == "history") == CameraDebugLog.HistoryCapacity,
            "startup history stays bounded and reports older omitted events explicitly");

        string blocked = Path.Combine(root, "blocked"); File.WriteAllText(blocked, "a file cannot be a log directory");
        var denied = new CameraDebugLog(blocked);
        check(!denied.Enable(null) && !denied.Enabled && denied.LastError.Length > 0,
            "an unwritable log directory returns a visible error without throwing into camera control");
        denied.Record("still-operational"); await denied.DisableAsync();
    }
}
