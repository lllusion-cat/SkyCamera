using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraRuntimeDiagnosticsChecks
{
    internal static void Run(Action<bool, string> check, string output)
    {
        var detector = new CameraHangDetector();
        check(!detector.Observe(0, false) && !detector.Observe(9000, false), "diagnostics do not dump transient window stalls");
        check(!detector.Observe(9500, true) && !detector.Observe(10000, false) && !detector.Observe(19999, false),
            "responsive interval resets the consecutive hang window");
        check(detector.Observe(20000, false) && !detector.Observe(40000, false)
            && !detector.Observe(41000, true) && !detector.Observe(60000, false),
            "diagnostics capture at most one sustained ten-second hang per injection session");
        string folder = Path.Combine(output, "runtime-diagnostics-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string log = Path.Combine(folder, "session.jsonl");
        using (var file = File.Create(log)) file.SetLength(CameraRuntimeDiagnostics.MaxLogBytes);
        CameraRuntimeDiagnostics.AppendBounded(folder, "{\"Event\":\"rotation\"}");
        check(new FileInfo(Path.Combine(folder, "session.previous.jsonl")).Length == CameraRuntimeDiagnostics.MaxLogBytes
            && File.ReadAllText(log).Contains("rotation"), "diagnostic log rotation bounds per-session history without growing a single file");

        using var child = new Process { StartInfo = new ProcessStartInfo(Environment.ProcessPath) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true } };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            child.StartInfo.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        child.StartInfo.ArgumentList.Add("--camera-diagnostic-fixture");
        child.Start();
        try
        {
            check(child.StandardOutput.ReadLine() == "ready", "sparse dump fixture is an owned child process, not a game");
            var identity = GameProcessIdentity.Capture(child);
            bool refused = false;
            try { CameraRuntimeDiagnostics.WriteDump(identity with { CreatedFileTime = identity.CreatedFileTime + 1 }, Path.Combine(folder, "wrong.dmp")); }
            catch (InvalidOperationException) { refused = true; }
            check(refused && !File.Exists(Path.Combine(folder, "wrong.dmp")), "dump capture rejects recycled or mismatched process identity before creating a file");
            string dump = Path.Combine(folder, "fixture.dmp");
            CameraRuntimeDiagnostics.WriteDump(identity, dump);
            byte[] bytes = File.ReadAllBytes(dump);
            uint streams = BitConverter.ToUInt32(bytes, 8), directory = BitConverter.ToUInt32(bytes, 12);
            var types = Enumerable.Range(0, checked((int)streams)).Select(i => BitConverter.ToUInt32(bytes, checked((int)directory + i * 12))).ToArray();
            check(BitConverter.ToUInt32(bytes) == 0x504D444D && types.Contains(3u) && types.Contains(4u) && types.Contains(17u)
                && !types.Contains(9u), "actual sparse minidump includes threads, modules and thread information without a full-memory stream");
            using var json = JsonDocument.Parse(File.ReadAllLines(log).Single());
            check(json.RootElement.GetProperty("Event").GetString() == "rotation", "bounded diagnostics preserve readable JSON lines");
        }
        finally
        {
            child.StandardInput.WriteLine();
            if (!child.WaitForExit(5000)) child.Kill();
        }
    }
}
