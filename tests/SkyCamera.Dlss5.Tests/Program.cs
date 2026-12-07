using Sky.Camera.Dlss5;

static partial class Program
{
    private static int checks;
    static void Check(bool value, string name) { if (!value) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
    static void Throws<T>(Action action, string name) where T : Exception { try { action(); } catch (T) { Check(true, name); return; } throw new Exception("Expected rejection: " + name); }
    static async Task Reject(Func<Task> action, string name) { try { await action(); } catch (Exception) { Check(true, name); return; } throw new Exception("Expected rejection: " + name); }
    static string Fixture()
    {
        string root = Path.Combine(Path.GetTempPath(), "SkyCamera-Dlss5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "Sky.exe"), "fixture game identity");
        File.WriteAllText(Path.Combine(root, "ReShade.ini"), "[ADDON]\nAddonPath=addons\n[GENERAL]\nPresetPath=ReShadePreset.ini\n[INPUT]\nKeyOverlay=0,0,0,0\n[OVERLAY]\nTutorialProgress=4\n");
        File.WriteAllText(Path.Combine(root, "ReShadePreset.ini"), "Techniques=Old\n");
        Directory.CreateDirectory(Path.Combine(root, "addons"));
        File.WriteAllText(Path.Combine(root, "addons/SkyCamera.ReShade.addon64"), "original camera");
        return root;
    }
    static DeploymentService Service() => new() {
        GetGpuNames = () => ["NVIDIA GeForce RTX 5090"],
        RequireStopped = _ => { },
        RuntimeInstalled = _ => true,
        PrepareScript = (script, log) => script,
        Download = (url, destination, hash, token, progress) => { File.WriteAllText(destination, "fixture verified download"); return Task.CompletedTask; }
    };
    static string RuntimeFixture(string root)
    {
        string directory = Path.Combine(root, "local runtime space"); Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "nvngx_dlssnr.dll");
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(new byte[512]); writer.BaseStream.Position = 0; writer.Write((ushort)0x5A4D);
        writer.BaseStream.Position = 0x3C; writer.Write(0x80);
        writer.BaseStream.Position = 0x80; writer.Write(0x4550); writer.Write((ushort)0x8664);
        writer.BaseStream.Position = 0x80 + 22; writer.Write((ushort)0x2000); writer.Write((ushort)0x20B);
        return path;
    }
    static void InstallFixture(string root, string? runtime = null)
    {
        foreach (string relative in DeploymentService.Required) {
            string target = DeploymentService.SafePath(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.WriteAllText(target, "fixture " + relative);
        }
        File.Copy(runtime ?? RuntimeFixture(root), Path.Combine(root, "nvngx_dlssnr.dll"), true);
        if (runtime == null) {
            using var different = new FileStream(Path.Combine(root, "nvngx_dlssnr.dll"), FileMode.Open, FileAccess.Write);
            different.Position = 511; different.WriteByte(0x42);
        }
        File.WriteAllText(Path.Combine(root, "ReShade.ini"), "[ADDON]\nAddonPath=.\\\n[GENERAL]\nPresetPath=ReShadePreset.ini\n[INPUT]\nKeyOverlay=36,0,0,0\n");
        File.WriteAllText(Path.Combine(root, "ReShadePreset.ini"), "Techniques=DLSS5_Feed@DLSS5_Feed.fx\n[DLSS5_Feed.fx]\nPreprocessorDefinitions=DLSS5_MV_PROVIDER=5\n");
    }
    static async Task Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--check-recovery-copy") {
            CheckRecoveryCopy(Path.GetFullPath(args[1]), Path.GetFullPath(args[2])); return;
        }
        if (args.Length == 2 && args[0] == "--uninstall-managed") {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(await new DeploymentService().UninstallAsync(args[1])));
            return;
        }
        if (args.Length == 1 && args[0] == "--check-rollback") {
            CheckRollback(); Console.WriteLine($"{checks} rollback checks passed."); return;
        }
        if (args.Length == 1 && args[0] == "--check-swapper-source") {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(await new SwapperSourceService().CheckAsync())); return;
        }
        if (args.Length == 2 && args[0] == "--verify-live-runtime-slice") {
            string directory = Path.GetFullPath(args[1]); Directory.CreateDirectory(directory);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(10)); long last = 0;
            var progress = new InlineProgress(p => { if (Environment.TickCount64 - last > 5000) { last = Environment.TickCount64; Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(p)); } });
            var result = await new CompatibilityRuntimeService(directory).AcquireAsync(progress, cancellation.Token);
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { Completed = true, Result = result, RuntimeBytes = new FileInfo(result.Path).Length })); return;
        }
        if (args.Length == 2 && args[0] == "--cache-verified-community-archive") {
            Check(FileTransaction.Hash(args[1]) == CompatibilityRuntimeService.AssetHash, "cached ZIP fixed SHA-256 verified");
            var service = new CompatibilityRuntimeService {
                DownloadSlice = (_, _, _, _, _, _, _, _) => Task.FromResult(false),
                Download = (_, target, _, _, _, _, _) => { File.Copy(args[1], target); return Task.CompletedTask; }
            };
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(await service.AcquireAsync())); return;
        }
        if (args.Length == 2 && args[0] == "--verify-live-parallel-download") {
            string directory = Path.GetFullPath(args[1]); Directory.CreateDirectory(directory);
            string target = Path.Combine(directory, "community.zip");
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(12));
            long last = 0;
            var progress = new InlineProgress(p => { if (Environment.TickCount64 - last > 5000) { last = Environment.TickCount64; Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(p)); } });
            await new VerifiedAssetDownloader().DownloadAsync(CompatibilityRuntimeService.AssetUrl, target,
                CompatibilityRuntimeService.AssetHash, CompatibilityRuntimeService.DownloadBytes, CompatibilityRuntimeService.DownloadBytes, progress, cancellation.Token);
            string dll = await CompatibilityRuntimeService.ExtractAsync(target, directory, cancellation.Token);
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { Completed = true, ArchiveSha256 = FileTransaction.Hash(target), RuntimeSha256 = DeploymentService.ValidateNeuralRuntime(dll), RuntimeBytes = new FileInfo(dll).Length }));
            return;
        }
        if (args.Length == 3 && args[0] == "--verify-installer-template") {
            string path = DeploymentService.PrepareInstaller(args[1], args[2]);
            Check(File.ReadAllText(path).Contains("$e.Replace('/', '\\').TrimEnd"), "only cached verified installer receives separator fix");
            Console.WriteLine(path); return;
        }
        if (args.Length == 2 && args[0] == "--verify-community-archive") {
            Check(FileTransaction.Hash(args[1]) == CompatibilityRuntimeService.AssetHash, "community ZIP pinned SHA-256 verified");
            string directory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, "community-extraction-check");
            Directory.CreateDirectory(directory);
            string dll = await CompatibilityRuntimeService.ExtractAsync(args[1], directory, default);
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { dll, hash = DeploymentService.ValidateNeuralRuntime(dll) }));
            return;
        }
        await CheckAcquisition();
        if (args.Length == 2 && args[0] == "--inspect") {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(await new DeploymentService().InspectAsync(args[1])));
            return;
        }
        if (args.Length == 2 && args[0] == "--verify-official-downloads") {
            string directory = Path.GetFullPath(args[1]); Directory.CreateDirectory(directory);
            await DeploymentService.DownloadVerified(DeploymentService.OfficialReleases + "/download/v2.0.0/Install-DLSS5Feeder.ps1",
                Path.Combine(directory, "Install-DLSS5Feeder.ps1"), DeploymentService.ScriptHash, default);
            await DeploymentService.DownloadVerified(DeploymentService.OfficialReleases + "/download/v2.0.0/DLSS5-Feeder-2.0.0.zip",
                Path.Combine(directory, "DLSS5-Feeder-2.0.0.zip"), DeploymentService.ZipHash, default);
            Console.WriteLine("Official script and ZIP downloaded by production downloader, redirects and pinned SHA-256 verified; nothing executed.");
            return;
        }
        CheckRollback();
        Check(DeploymentService.IsSupportedGpu(["Intel UHD", "NVIDIA GeForce RTX 5070 Ti"]), "RTX 50 series accepted");
        Check(!DeploymentService.IsSupportedGpu(["NVIDIA GeForce RTX 3050 Ti Laptop GPU"]), "RTX 30 neural rendering rejected");
        Check(!DeploymentService.IsSupportedGpu(["NVIDIA GeForce RTX 4090"]), "RTX 40 neural rendering rejected");
        Check(!DeploymentService.IsSupportedGpu(["AMD 5090", "RTX 5090 fake"]), "vendor and generation both required");
        var start = DeploymentService.BuildStartInfo("C:/reviewed script.ps1", "D:/game space/Sky.exe", "C:/cache/feed.zip", "C:/cache");
        var arguments = start.ArgumentList.ToList();
        Check(arguments[arguments.IndexOf("-Api") + 1] == "Vulkan", "official script uses explicit Vulkan API");
        Check(arguments[arguments.IndexOf("-MvProvider") + 1] == "5", "built-in motion estimation selected");
        Check(arguments.Contains("-NoElevate") && !arguments.Contains("-Yes") && !arguments.Contains("-Force"), "installer does not grant blanket consent or overwrite shared runtime");
        Check(arguments.Contains("D:/game space/Sky.exe") && start.CreateNoWindow && !start.UseShellExecute, "paths passed as separate arguments and UI remains external");
        await Reject(() => DeploymentService.DownloadVerified("https://github.com/pretend/Feeder/releases/fake.ps1", "unused", "", default), "fake owner rejected before network");
        await Reject(() => DeploymentService.DownloadVerified("http://github.com/jlrouzies-fr/DLSS5-Feeder/releases/download/v2.0.0/fake", "unused", "", default), "non-HTTPS source rejected");

        var roots = new List<string>();
        try {
            string root = Fixture(); roots.Add(root);
            Throws<IOException>(() => DeploymentService.SafePath(root, "../escape"), "path traversal rejected");
            Throws<IOException>(() => DeploymentService.SafePath(root, "C:/outside"), "absolute manifest path rejected");
            string original = File.ReadAllText(Path.Combine(root, "ReShade.ini"));
            var transaction = FileTransaction.Begin(root, FileTransaction.Hash(Path.Combine(root, "Sky.exe")), "fixture.log");
            File.WriteAllText(Path.Combine(root, "ReShade.ini"), "installer changed");
            File.WriteAllText(Path.Combine(root, "dlss5-feed.addon64"), "new feeder");
            transaction.Seal("Installed");
            File.WriteAllText(Path.Combine(root, "later-user-file.txt"), "keep");
            transaction.Restore(() => { });
            Check(File.ReadAllText(Path.Combine(root, "ReShade.ini")) == original, "uninstall restores exact original bytes");
            Check(!File.Exists(Path.Combine(root, "dlss5-feed.addon64")), "uninstall removes only newly installed payload");
            Check(File.Exists(Path.Combine(root, "later-user-file.txt")), "uninstall preserves unrelated files created later");
            Check(!File.Exists(FileTransaction.ManifestPath(root)), "successful restore retires active manifest");
            Check(File.Exists(Path.Combine(root, "addons/SkyCamera.ReShade.addon64")), "existing camera addon remains intact");

            root = Fixture(); roots.Add(root);
            transaction = FileTransaction.Begin(root, "hash", "fixture.log");
            File.WriteAllText(Path.Combine(root, "ReShade.ini"), "new ini");
            File.WriteAllText(Path.Combine(root, "dlss5-feed.addon64"), "new feeder");
            transaction.Seal("Installed");
            File.WriteAllText(Path.Combine(root, "dlss5-feed.addon64"), "external edit");
            Throws<IOException>(() => transaction.Restore(() => { }), "external modifications prevent all rollback writes");
            Check(File.ReadAllText(Path.Combine(root, "ReShade.ini")) == "new ini", "conflict preflight does not partially restore config");

            root = Fixture(); roots.Add(root);
            transaction = FileTransaction.Begin(root, "hash", "fixture.log");
            File.WriteAllText(Path.Combine(root, "ReShade.ini"), "new ini");
            File.WriteAllText(Path.Combine(root, "ReShadePreset.ini"), "new preset");
            transaction.Seal("Installed");
            int writes = 0;
            Throws<IOException>(() => transaction.Restore(() => { if (++writes == 2) throw new IOException("game restarted"); }), "game restart interrupts remaining restoration safely");
            FileTransaction.Open(root).Restore(() => { });
            Check(File.ReadAllText(Path.Combine(root, "ReShadePreset.ini")) == "Techniques=Old\n", "interrupted restore retries already restored files");

            root = Fixture(); roots.Add(root);
            var service = Service();
            string exe = Path.Combine(root, "Sky.exe");
            service.GetGpuNames = () => ["NVIDIA GeForce RTX 3050 Ti Laptop GPU"];
            var missing = service.Inspect(exe);
            Check(!missing.SupportedGpu && missing.Message.Contains("允许部署和启动"), "RTX 30 missing report separates deployment permission from default neural compatibility");
            string customRuntime = RuntimeFixture(root);
            Check(DeploymentService.ValidateNeuralRuntime(customRuntime) == FileTransaction.Hash(customRuntime), "local x64 neural runtime is hashed without loading its code");
            File.WriteAllText(customRuntime, "not a DLL");
            int invocations = 0;
            service.RunInstaller = (_, _, _) => { invocations++; return Task.FromResult(0); };
            await Reject(() => service.DeployAsync(exe, neuralRuntimePath: customRuntime), "invalid local runtime rejected before installer");
            Check(invocations == 0 && !File.Exists(FileTransaction.ManifestPath(root)) && !File.Exists(Path.Combine(root, ".SkyCamera-DLSS5.lock")), "invalid local runtime leaves game files and transaction untouched");
            service.RequireStopped = _ => throw new IOException("game running");
            await Reject(() => service.DeployAsync(exe), "running game blocks deployment");
            Check(!File.Exists(FileTransaction.ManifestPath(root)), "running-game rejection occurs before backup transaction");

            service = Service();
            service.RunInstaller = (_, _, _) => {
                File.WriteAllText(Path.Combine(root, "ReShade.ini"), "half written");
                File.WriteAllText(Path.Combine(root, "dlss5-feed.addon64"), "partial");
                return Task.FromResult(1);
            };
            await Reject(() => service.DeployAsync(exe), "failed official script is reported");
            Check(!File.Exists(Path.Combine(root, "dlss5-feed.addon64")) && !File.Exists(FileTransaction.ManifestPath(root)), "partial installer writes rolled back");
            Check(File.ReadAllText(Path.Combine(root, "ReShade.ini")).Contains("TutorialProgress=4"), "failed script restores silent config");

            service.GetGpuNames = () => ["NVIDIA GeForce RTX 3050 Ti Laptop GPU"];
            int downloads = 0;
            service.Download = (_, destination, _, _, _) => { downloads++; File.WriteAllText(destination, "fixture verified download"); return Task.CompletedTask; };
            service.RunInstaller = (_, _, _) => {
                InstallFixture(root);
                return Task.FromResult(0);
            };
            var report = await service.DeployAsync(exe);
            Check(report is { Installed: true, Managed: true, Healthy: true }, "complete fixture deployment passes file verification");
            Check(downloads == 2 && !report.SupportedGpu && report.Message.Contains("默认神经运行库不支持"), "RTX 30 reaches both downloads and installer while retaining default runtime warning");
            Check(report.Message.Contains("尚未验收"), "deployment never claims real neural rendering success");
            Check(File.Exists(Path.Combine(root, "SkyCamera.ReShade.addon64")), "existing camera addon remains loadable under new addon path");
            Check(File.ReadAllText(Path.Combine(root, "ReShade.ini")).Contains("KeyOverlay=0,0,0,0"), "deployment preserves hidden overlay hotkey");
            var launch = service.CreateVulkanLaunch(exe);
            Check(launch.Environment["VK_LAYER_PATH"]!.StartsWith(Path.Combine(root, "layer")), "launch selects bundled Vulkan manifest directory");
            Check(launch.Environment["VK_INSTANCE_LAYERS"]!.Contains("VK_LAYER_feed_vk"), "launch explicitly enables bundled Vulkan layer");
            Check(!launch.UseShellExecute, "layer environment affects only launched process");
            File.WriteAllText(exe, "updated game");
            Check(!service.Inspect(exe).Healthy && service.Inspect(exe).Message.Contains("已改变"), "game update invalidates deployment compatibility");
            report = await service.UninstallAsync(exe);
            Check(!report.Installed && !report.Managed, "uninstall works after game update without modifying new game exe");
            Check(File.ReadAllText(exe) == "updated game", "rollback preserves updated executable");
            Check(File.ReadAllText(Path.Combine(root, "ReShadePreset.ini")) == "Techniques=Old\n", "uninstall restores pre-install preset and normal filters");

            customRuntime = RuntimeFixture(root);
            string customHash = FileTransaction.Hash(customRuntime);
            service.RunInstaller = (info, _, _) => {
                var args = info.ArgumentList.ToList(); int index = args.IndexOf("-DlssNrDll");
                Check(index >= 0, "custom runtime is passed through the official installer parameter");
                string staged = args[index + 1];
                Check(staged != customRuntime && FileTransaction.Hash(staged) == customHash, "installer reads an immutable staged copy instead of the original selected file");
                Check(info.ArgumentList.Contains(exe) && info.ArgumentList.Contains(staged), "runtime and game paths with spaces remain separate arguments");
                InstallFixture(root, staged); return Task.FromResult(0);
            };
            report = await service.DeployAsync(exe, neuralRuntimePath: customRuntime);
            Check(report.Healthy && !report.SupportedGpu && report.Message.Contains("自行选择") && report.Message.Contains("需自行确认"), "custom RTX 30 runtime deployment does not pretend rendering compatibility is proven");
            Check(FileTransaction.Load(root).CustomNeuralRuntimeHash == customHash && FileTransaction.Hash(Path.Combine(root, "nvngx_dlssnr.dll")) == customHash, "custom runtime identity is recorded and installed bytes verified");
            Check(service.CreateVulkanLaunch(exe).Environment["VK_INSTANCE_LAYERS"]!.Contains("VK_LAYER_feed_vk"), "RTX 30 with custom runtime can prepare Vulkan launch");
            await service.UninstallAsync(exe);
            Check(!File.Exists(Path.Combine(root, "nvngx_dlssnr.dll")) && FileTransaction.Hash(customRuntime) == customHash, "uninstall removes deployed custom runtime and preserves the selected source file");
            service.RunInstaller = (_, _, _) => { InstallFixture(root); return Task.FromResult(0); };
            await Reject(() => service.DeployAsync(exe, neuralRuntimePath: customRuntime), "installer ignoring custom runtime fails final hash verification");
            Check(!File.Exists(FileTransaction.ManifestPath(root)) && File.ReadAllText(Path.Combine(root, "ReShadePreset.ini")) == "Techniques=Old\n", "mismatched custom runtime rolls back all installer changes");
            using (var file = File.OpenWrite(customRuntime)) { file.Position = 0x84; file.Write(BitConverter.GetBytes((ushort)0x14C)); }
            Throws<IOException>(() => DeploymentService.ValidateNeuralRuntime(customRuntime), "x86 runtime rejected for x64 game");
            customRuntime = RuntimeFixture(root);
            using (var file = File.OpenWrite(customRuntime)) { file.Position = 0x3C; file.Write(BitConverter.GetBytes(int.MaxValue)); }
            Throws<IOException>(() => DeploymentService.ValidateNeuralRuntime(customRuntime), "out-of-range PE offset rejected without seeking outside file");
            using (FileTransaction.Lock(root)) Throws<IOException>(() => FileTransaction.Lock(root), "cross-instance directory lock prevents concurrent deployment");
            Console.WriteLine("Detected adapters (read only): " + string.Join(", ", DeploymentService.GpuNames()));
            Console.WriteLine($"{checks} DLSS5 deployment checks passed; fixtures do not validate neural rendering.");
        } finally {
            foreach (string root in roots) {
                if (Path.GetFileName(root).StartsWith("SkyCamera-Dlss5-", StringComparison.Ordinal) && Path.GetDirectoryName(root) == Path.TrimEndingDirectorySeparator(Path.GetTempPath()))
                    Directory.Delete(root, true);
            }
        }
    }
}
