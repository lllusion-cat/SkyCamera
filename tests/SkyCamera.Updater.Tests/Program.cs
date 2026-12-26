using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using SkyCamera.Update;
using SkyCamera.Updater;
using Sky.Camera.Application;
using Sky.Camera.Contracts;

internal static class Program
{
    private static int _checks;
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("PASS " + message); _checks++; }
    private static async Task Reject(Func<Task> operation, string message)
    { bool rejected = false; try { await operation(); } catch (Exception ex) when (ex is InvalidDataException or IOException or OperationCanceledException) { rejected = true; } Check(rejected, message); }
    private static string FixturePackage(string root, string id, string version = "0.8.7")
    {
        string source = Path.Combine(root, "source-" + id); Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "SkyCamera.exe"), "fixture application " + id);
        File.WriteAllText(Path.Combine(source, "Sky.Camera.Services.dll"), "fixture module " + id);
        var files = Directory.EnumerateFiles(source).Select(path => new PackageFile(Path.GetFileName(path), new FileInfo(path).Length, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))).ToArray();
        UpdateJson.WriteAtomic(Path.Combine(source, "release.json"), new ReleaseManifest(1, id, version, "SkyCamera.exe", files));
        string package = Path.Combine(root, id + ".zip"); ZipFile.CreateFromDirectory(source, package); return package;
    }
    public static async Task<int> Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--host-fixture")
        {
            using var session = HostUpdateSession.Register(args[1], Environment.ProcessPath!);
            File.WriteAllText(Path.Combine(args[1], "fixture-ready"), "ready");
            while (!session.IsShutdownRequested()) await Task.Delay(30);
            if (args.Length == 2) session.ConfirmReleased();
            return 0;
        }
        try
        {
            string fixtureBase = Environment.GetEnvironmentVariable("SKYCAMERA_TEST_ROOT")
                ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../Skycamera/.build-temp"));
            string root = Path.Combine(fixtureBase, "SkyCamera-update-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            string install = Path.Combine(root, "install"); Directory.CreateDirectory(install);
            var health = new FakeHealth(); var installer = new ExternalUpdateInstaller(new PackageVerifier(), health);
            string first = FixturePackage(root, "first");
            string installed = await installer.InstallAsync(first, install);
            Check(UpdateJson.Read<ActiveRelease>(Path.Combine(install, "active.json")).ReleaseId == "first", "first complete graph activates after candidate health check");
            Check(health.Calls == 1 && File.Exists(Path.Combine(installed, "Sky.Camera.Services.dll")), "candidate check receives complete module graph");
            string before = File.ReadAllText(Path.Combine(installed, "SkyCamera.exe"));
            string profileName = "onnxruntime_profile__2026-12-09_16-06-57.json";
            File.WriteAllText(Path.Combine(installed, profileName), "[{\"name\":\"session_initialization\"}]");
            await Reject(() => Task.Run(() => ReleaseVerifier.Verify(installed)), "ordinary verification still rejects unlisted runtime JSON");
            Check(ReleaseRuntimeArtifacts.QuarantineLegacyOnnxProfiles(installed, Path.Combine(root, "profile-quarantine")) == 1,
                "launcher migrates the exact legacy ONNX timestamp log before verification");
            Check(ReleaseVerifier.Verify(installed).ReleaseId == "first" && Directory.GetFiles(Path.Combine(root, "profile-quarantine"), profileName, SearchOption.AllDirectories).Length == 1,
                "profile migration preserves its bytes outside the immutable release and restores startup");
            File.WriteAllText(Path.Combine(installed, "unknown.json"), "{}");
            Check(ReleaseRuntimeArtifacts.QuarantineLegacyOnnxProfiles(installed, Path.Combine(root, "profile-quarantine")) == 0,
                "migration does not swallow arbitrary JSON");
            await Reject(() => Task.Run(() => ReleaseVerifier.Verify(installed)), "unknown JSON continues to fail strict verification");
            File.Delete(Path.Combine(installed, "unknown.json"));
            await Reject(() => installer.InstallAsync(first, install), "existing release directory cannot be overwritten");
            Check(File.ReadAllText(Path.Combine(installed, "SkyCamera.exe")) == before, "rejected reinstall leaves original executable intact");
            string second = FixturePackage(root, "second"); health.Fail = true;
            await Reject(() => installer.InstallAsync(second, install), "candidate health failure prevents activation");
            Check(UpdateJson.Read<ActiveRelease>(Path.Combine(install, "active.json")).ReleaseId == "first", "health failure preserves old active pointer");
            Check(Directory.Exists(Path.Combine(install, "releases/second")), "failed immutable candidate retained for diagnosis");
            health.Fail = false;
            string third = FixturePackage(root, "third", "0.8.8"); await installer.InstallAsync(third, install);
            Check(UpdateJson.Read<ActiveRelease>(Path.Combine(install, "active.json")).ReleaseId == "third" && File.ReadAllText(Path.Combine(installed, "SkyCamera.exe")) == before, "successful next release switches pointer without touching old files");
            await Reject(() => installer.InstallAsync(FixturePackage(root, "downgrade", "0.8.6"), install), "older application package cannot downgrade current installation");
            using (var cancelled = new CancellationTokenSource())
            { cancelled.Cancel(); await Reject(() => installer.InstallAsync(FixturePackage(root, "cancelled"), install, cancelled.Token), "cancelled transaction never activates candidate"); }
            Check(UpdateJson.Read<ActiveRelease>(Path.Combine(install, "active.json")).ReleaseId == "third", "cancellation leaves active release unchanged");
            foreach (string bad in new[] { "../escape", "folder/../../escape", "C:/escape", "//server/share", "folder\\escape", "NUL.txt", "folder/name.", "folder/name ", "folder//name", "folder/file:stream" })
            { bool rejected = false; try { SafePath.Under(install, bad); } catch (InvalidDataException) { rejected = true; } Check(rejected, "reject unsafe path " + bad); }
            string traversal = Path.Combine(root, "traversal.zip");
            using (var zip = ZipFile.Open(traversal, ZipArchiveMode.Create)) { using var stream = new StreamWriter(zip.CreateEntry("../escape.exe").Open()); stream.Write("escape"); }
            await Reject(() => installer.InstallAsync(traversal, install), "zip traversal rejected before any application shutdown");
            Check(!File.Exists(Path.Combine(root, "escape.exe")), "archive cannot create file outside transaction directory");
            string tampered = FixturePackage(root, "tampered");
            using (var zip = ZipFile.Open(tampered, ZipArchiveMode.Update)) { zip.GetEntry("SkyCamera.exe")!.Delete(); using var writer = new StreamWriter(zip.CreateEntry("SkyCamera.exe").Open()); writer.Write("tampered executable"); }
            await Reject(() => installer.InstallAsync(tampered, install), "tampered package content fails SHA256 verification");
            string extra = FixturePackage(root, "extra");
            using (var zip = ZipFile.Open(extra, ZipArchiveMode.Update)) { using var writer = new StreamWriter(zip.CreateEntry("unexpected.dll").Open()); writer.Write("extra"); }
            await Reject(() => installer.InstallAsync(extra, install), "unlisted executable payload is rejected");
            string future = FixturePackage(root, "future");
            using (var zip = ZipFile.Open(future, ZipArchiveMode.Update))
            { var entry = zip.GetEntry("release.json")!; ReleaseManifest manifest; using (var reader = new StreamReader(entry.Open())) manifest = System.Text.Json.JsonSerializer.Deserialize<ReleaseManifest>(reader.ReadToEnd())!; entry.Delete(); using var writer = new StreamWriter(zip.CreateEntry("release.json").Open()); writer.Write(System.Text.Json.JsonSerializer.Serialize(manifest with { Schema = 99 })); }
            await Reject(() => installer.InstallAsync(future, install), "newer package protocol requires newer installer");
            using (var gate = InstallationGate.Enter(install, TimeSpan.Zero))
                await Reject(() => Task.Run(() => { using var blocked = InstallationGate.Enter(install, TimeSpan.FromMilliseconds(150)); }), "installation gate excludes another installer or launcher");
            string linkRoot = Path.Combine(root, "links"); Directory.CreateDirectory(linkRoot);
            Directory.CreateSymbolicLink(Path.Combine(linkRoot, "redirect"), root);
            bool linkRejected = false; try { SafePath.Under(linkRoot, "redirect/payload"); } catch (InvalidDataException) { linkRejected = true; }
            Check(linkRejected, "reparse directory cannot redirect deployment outside installation");
            var failed = new Participant(false); var good = new Participant(true);
            var coordinator = new ShutdownCoordinator([failed, good]);
            var shutdown = await coordinator.StopAsync();
            Check(!shutdown.Released && good.Calls == 1 && failed.Calls == 1, "failed restoration does not skip independent participant cleanup");
            failed.Released = true; shutdown = await coordinator.StopAsync();
            Check(shutdown.Released && failed.Calls == 2, "failed restoration remains retryable before update receipt");
            using (var process = Process.GetCurrentProcess())
                Check(!InstallationGate.IsAlive(new(process.Id, process.StartTime.ToUniversalTime().Ticks + 1, Environment.ProcessPath!, "reused")), "same PID with different creation time is not the captured process");
            await HostFixture(root, installer);
            await HostFixture(root, installer, missingReceipt: true);
            string interrupted = Path.Combine(install, ".updates/interrupted/journal.json");
            UpdateJson.WriteAtomic(interrupted, new UpdateJournal("interrupted", "Committing", "first", "third"));
            using (var gate = InstallationGate.Enter(install, TimeSpan.Zero)) InstallationRecovery.Recover(install);
            Check(UpdateJson.Read<ActiveRelease>(Path.Combine(install, "active.json")).ReleaseId == "first", "interrupted pointer commit rolls back to verified old release");
            Check(UpdateJson.Read<UpdateJournal>(interrupted).Stage == "Recovered", "crash recovery records completed rollback");
            using (var gate = InstallationGate.Enter(install, TimeSpan.Zero)) InstallationRecovery.Recover(install);
            Check(UpdateJson.Read<ActiveRelease>(Path.Combine(install, "active.json")).ReleaseId == "first", "repeated startup recovery is idempotent");
            File.WriteAllText(Path.Combine(installed, "SkyCamera.exe"), "corrupt previous release");
            UpdateJson.WriteAtomic(Path.Combine(install, "active.json"), new ActiveRelease(1, "third", "0.8.8"));
            UpdateJson.WriteAtomic(interrupted, new UpdateJournal("interrupted", "Committing", "first", "third"));
            await Reject(() => { using var gate = InstallationGate.Enter(install, TimeSpan.Zero); InstallationRecovery.Recover(install); return Task.CompletedTask; }, "recovery never activates a corrupt previous release");
            Check(UpdateJson.Read<ActiveRelease>(Path.Combine(install, "active.json")).ReleaseId == "third", "failed rollback verification leaves pointer untouched");
            Architecture(root);
            Console.WriteLine($"{_checks} updater and architecture checks passed"); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static async Task HostFixture(string root, ExternalUpdateInstaller installer, bool missingReceipt = false)
    {
        string install = Path.Combine(root, missingReceipt ? "host-no-receipt" : "host-install"); string release = Path.Combine(install, "releases/fixture"); Directory.CreateDirectory(release);
        foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory)) File.Copy(file, Path.Combine(release, Path.GetFileName(file)));
        string exe = Path.Combine(release, "SkyCamera.exe"); File.Copy(Environment.ProcessPath!, exe, true);
        UpdateJson.WriteAtomic(Path.Combine(install, "active.json"), new ActiveRelease(1, "fixture", "0.8.7"));
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        start.ArgumentList.Add("--host-fixture"); start.ArgumentList.Add(install);
        if (missingReceipt) start.ArgumentList.Add("--without-receipt");
        using var child = Process.Start(start)!;
        var clock = Stopwatch.StartNew();
        while (!File.Exists(Path.Combine(install, "fixture-ready")))
        { if (child.HasExited || clock.Elapsed > TimeSpan.FromSeconds(10)) throw new Exception("fixture host failed: " + (child.HasExited ? await child.StandardError.ReadToEndAsync() : "timeout")); await Task.Delay(30); }
        try
        {
            Check(!child.HasExited, "registered host lease exists before deployment");
            string next = FixturePackage(root, missingReceipt ? "after-host-missing-receipt" : "after-host");
            if (missingReceipt)
            {
                await Reject(() => installer.InstallAsync(next, install), "host exit without a release receipt blocks activation");
                Check(UpdateJson.Read<ActiveRelease>(Path.Combine(install, "active.json")).ReleaseId == "fixture", "missing release receipt preserves original activation");
                Check(!Directory.GetFiles(Path.Combine(install, ".updates/requests"), "*.json").Any(), "failed transaction removes only its own shutdown request");
                return;
            }
            await installer.InstallAsync(next, install);
            await child.WaitForExitAsync();
            Check(child.ExitCode == 0 && UpdateJson.Read<ActiveRelease>(Path.Combine(install, "active.json")).ReleaseId == "after-host", "external installer waits for exact host release receipt and process exit");
            var receipt = Directory.GetFiles(Path.Combine(install, ".updates/receipts"), "*.json").Single();
            Check(UpdateJson.Read<ReleaseReceipt>(receipt).Released, "host writes release receipt only in requested transaction");
        }
        finally { if (!child.HasExited) { child.Kill(); await child.WaitForExitAsync(); } }
    }
    private static void Architecture(string root)
    {
        string workspace = Environment.GetEnvironmentVariable("SKYCAMERA_SOURCE_ROOT")
            ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        string ui = File.ReadAllText(Path.Combine(workspace, "Skycamera/UI/SkyCamera.UI.csproj"));
        string host = File.ReadAllText(Path.Combine(workspace, "Skycamera/WpfApp1/WpfApp1.csproj"));
        Check(host.Contains("ProjectReference Include=\"../UI/") && !host.Contains("Core/Camera/*.cs"), "host references UI module instead of recompiling controller sources");
        Check(ui.Contains("Sky.Camera.Services.csproj") && ui.Contains("Sky.Camera.Application.csproj"), "migration UI references explicit service and lifecycle modules");
        foreach (string module in new[] { "Sky.Camera.Core", "Sky.Camera.Application", "Sky.Camera.Contracts" })
        {
            string xml = File.ReadAllText(Path.Combine(workspace, "SkyTool/CameraModules", module, module + ".csproj"));
            Check(!xml.Contains("UseWPF") && !xml.Contains("Sky.Camera.Services"), module + " remains independent of WPF and native services");
        }
        Check(!File.ReadAllText(Path.Combine(workspace, "Skycamera/Updater/SkyCamera.Updater.csproj")).Contains("WpfApp1"), "independent updater never references running host or game controller");
    }
    private sealed class FakeHealth : ICandidateHealthCheck
    {
        internal bool Fail; internal int Calls;
        public Task CheckAsync(string folder, string root, string transaction, CancellationToken cancellation)
        { Calls++; if (Fail) throw new IOException("fixture health failure"); return Task.CompletedTask; }
    }
    private sealed class Participant(bool released) : IShutdownParticipant
    {
        public string Name => "fixture"; internal bool Released = released; internal int Calls;
        public Task<bool> StopAsync() { Calls++; return Task.FromResult(Released); }
    }
}
