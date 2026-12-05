using System.IO;
using System.Text.Json;

internal static class CameraSkatingDiagnosticChecks
{
    internal static void Run(Action<bool, string> check)
    {
        string folder = Path.Combine(Path.GetTempPath(), "SkyCamera-diagnostics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "progress.json");
        try {
            check(CameraSkatingDiagnosticFiles.TrySave(path, new { Frame = 1 }), "diagnostic snapshot publishes initial JSON");
            using (var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                check(!CameraSkatingDiagnosticFiles.TrySave(path, new { Frame = 2 }),
                    "Windows reader denying delete sharing skips optional progress without throwing");
                using var json = JsonDocument.Parse(reader);
                check(json.RootElement.GetProperty("Frame").GetInt32() == 1,
                    "blocked publication preserves the previous complete snapshot");
                check(!CameraSkatingDiagnosticFiles.TrySave(path, new { Frame = 3 }, attempts: 3),
                    "critical diagnostic retries remain bounded while the reader holds the file");
            }
            check(CameraSkatingDiagnosticFiles.TrySave(path, new { Frame = 4 }, attempts: 8),
                "diagnostic publication resumes after the reader closes");
            using var final = JsonDocument.Parse(File.ReadAllText(path));
            check(final.RootElement.GetProperty("Frame").GetInt32() == 4 && !File.Exists(path + ".tmp"),
                "successful replacement publishes fresh complete JSON and consumes the temporary file");
        } finally { Directory.Delete(folder, recursive: true); }
    }
}
