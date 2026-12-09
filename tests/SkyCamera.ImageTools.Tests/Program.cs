using System.IO;
using System.Runtime.InteropServices;
using System.IO.MemoryMappedFiles;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sky.Camera.Imaging;
using Sky.Camera.ReShade;
using Microsoft.ML.OnnxRuntime;

internal static class Program
{
    private static int checks;
    static void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
    static void Throws<T>(Action action, string name) where T : Exception {
        try { action(); } catch (T) { Check(true, name); return; } throw new Exception(name + " did not throw");
    }
    [STAThread] static int Main(string[] args)
    {
        try {
            if (args.Length == 4 && args[0] == "--reshade-effects-live") return ReShadeEffectsLive.Run(int.Parse(args[1]), args[2], args[3]);
            if (args.Length == 4 && args[0] == "--reshade-capture-live") return ReShadeCaptureLive.Run(int.Parse(args[1]), args[2], args[3]);
            if (args.Length == 3 && args[0] == "--reshade-deploy-live") {
                if (Process.GetProcessesByName("Sky").Length > 0) throw new InvalidOperationException("正常退出游戏后再更新 Add-on 和教程配置。");
                Console.WriteLine(ReShadeDeployment.DeployAddon(args[1], args[2])); return 0;
            }
            if (args.Length > 0 && args[0] == "--reshade-installer-check") { InstallerChecks().GetAwaiter().GetResult(); Console.WriteLine($"{checks} installer checks passed"); return 0; }
            if (args.Length == 3 && args[0] == "--reshade-install-live") {
                var liveProgress = new InstallProgress(p => Console.WriteLine(p.Message));
                var liveResult = new ReShadeDependencyInstaller().InstallAsync(args[1], args[2], liveProgress).GetAwaiter().GetResult();
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { liveResult, Dependencies = ReShadeDeployment.Inspect(args[1]) })); return 0;
            }
            string output = Path.GetFullPath("diagnostics/image-reshade-20261206/tests"); Directory.CreateDirectory(output);
            byte[] pixels = new byte[77 * 51 * 4];
            for (int y = 0; y < 51; y++) for (int x = 0; x < 77; x++) {
                int p = (y * 77 + x) * 4; pixels[p] = (byte)(x * 3); pixels[p + 1] = (byte)(y * 4); pixels[p + 2] = 90; pixels[p + 3] = 255;
            }
            var image = BitmapSource.Create(77, 51, 96, 96, PixelFormats.Bgra32, null, pixels, 77 * 4); image.Freeze();
            using var upscaler = new ImageUpscaler();
            Check(File.Exists(ImageUpscaler.DefaultModelPath), "model deployed as local content");
            Check(File.Exists(Path.Combine(AppContext.BaseDirectory,"DirectML.dll")), "DirectML redistributable deployed with application instead of relying on system DLL");
            using (var metadata = new InferenceSession(ImageUpscaler.DefaultModelPath)) {
                Check(metadata.InputMetadata.Values.Single().ElementType == typeof(float), "FP16 model keeps FP32 RGB input");
                Check(metadata.OutputMetadata.Values.Single().ElementType == typeof(float), "FP16 model keeps FP32 RGB output");
            }
            var progress = new List<UpscaleProgress>();
            var basic = new UpscaleOptions { TileSize = 64, Overlap = 16, Strength = 1, PreferDirectML = false };
            var result = upscaler.Upscale(image, basic, new InlineProgress(p => progress.Add(p)));
            Check(result.Image.IsFrozen && result.Image.PixelWidth == 308 && result.Image.PixelHeight == 204, "real FP16 model runs with CPU and returns frozen 4x image");
            Check(progress.Any(p => p.Message.Contains("2/2")) && progress[^1].Fraction == 1, "real overlapping multi-tile inference completes");
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(result.Image));
            using (var file = File.Create(Path.Combine(output, "real-fp16-cpu.png"))) encoder.Save(file);
            byte[] full = new byte[308 * 204 * 4]; result.Image.CopyPixels(full, 308 * 4, 0);
            var protectedResult = upscaler.Upscale(image, basic with { UiRegions = new[] { new Int32Rect(5, 6, 13, 9), new Int32Rect(-4, -2, 7, 6) } });
            byte[] restored = new byte[full.Length]; protectedResult.Image.CopyPixels(restored, 308 * 4, 0);
            bool uiMatches = true;
            for (int y = 6 * 4; y < 15 * 4; y++) for (int x = 5 * 4; x < 18 * 4; x++)
                for (int c = 0; c < 4; c++) uiMatches &= restored[(y * 308 + x) * 4 + c] == pixels[((y / 4) * 77 + x / 4) * 4 + c];
            Check(uiMatches, "UI original pixels exactly restored by 4x replication");
            Check(restored.AsSpan(100 * 308 * 4, 308 * 4).SequenceEqual(full.AsSpan(100 * 308 * 4, 308 * 4)), "UI restoration leaves scene output unchanged");
            var zero = upscaler.Upscale(image, basic with { Strength = 0 });
            byte[] zeroBytes = new byte[full.Length]; zero.Image.CopyPixels(zeroBytes, 308 * 4, 0);
            Check(zeroBytes[2] == 90 && zeroBytes[0] == 0 && zeroBytes[^4] == 228, "strength zero preserves baseline channel order and edges");
            var mixed = upscaler.Upscale(image, basic with { Strength = .5 });
            byte[] mixedBytes = new byte[full.Length]; mixed.Image.CopyPixels(mixedBytes, 308 * 4, 0);
            Check(Enumerable.Range(0, full.Length).All(i => i % 4 == 3 || Math.Abs(mixedBytes[i] - (full[i] + zeroBytes[i]) / 2d) <= 1), "strength blend matches AI and original at every pixel");
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            Throws<OperationCanceledException>(() => upscaler.Upscale(image, basic, cancellation: cancel.Token), "cancellation before inference");
            Throws<ArgumentOutOfRangeException>(() => upscaler.Upscale(image, basic with { Strength = double.NaN }), "reject invalid strength");
            Throws<ArgumentOutOfRangeException>(() => upscaler.Upscale(image, basic with { Overlap = 2 }), "reject seam-prone overlap");
            Throws<InvalidOperationException>(() => upscaler.Upscale(image, basic with { MaxOutputPixels = 1 }), "output allocation guard");
            using var missing = new ImageUpscaler(Path.Combine(output, "missing.onnx"));
            Throws<FileNotFoundException>(() => missing.Upscale(image, basic), "missing local model reports actionable error");
            var fallback = upscaler.Upscale(image, basic with { PreferDirectML = true, DeviceId = int.MaxValue });
            Check(fallback.Provider == "CPU" && fallback.Notices.Count > 0, "unavailable DirectML device falls back to real CPU inference");
            var gpu = upscaler.Upscale(image, basic with { PreferDirectML = true });
            Check(gpu.Image.PixelWidth == 308, "default DirectML device or explicit CPU fallback completes real inference");
            Console.WriteLine("Device result: " + gpu.Provider + " " + string.Join("; ", gpu.Notices));
            byte[] squarePixels = new byte[77 * 79 * 4];
            for (int i = 0; i < squarePixels.Length; i++) squarePixels[i] = i % 4 == 3 ? (byte)255 : (byte)(i % 201);
            var square = BitmapSource.Create(77, 79, 96, 96, PixelFormats.Bgra32, null, squarePixels, 77 * 4); square.Freeze();
            progress.Clear();
            var tiled = upscaler.Upscale(square, basic, new InlineProgress(p => progress.Add(p)));
            var single = upscaler.Upscale(square, basic with { TileSize = 128 });
            byte[] tiledBytes = new byte[308 * 316 * 4], singleBytes = new byte[tiledBytes.Length];
            tiled.Image.CopyPixels(tiledBytes, 308 * 4, 0); single.Image.CopyPixels(singleBytes, 308 * 4, 0);
            double seamError = Enumerable.Range(0, tiledBytes.Length).Average(i => Math.Abs(tiledBytes[i] - singleBytes[i]));
            Check(progress.Any(p => p.Message.Contains("4/4")) && seamError < 8, "four tiles span both axes with blended output close to whole-image inference");
            Console.WriteLine($"Tiling mean byte error: {seamError:F4}");
            string fp32 = Path.GetFullPath("diagnostics/image-reshade-20261206/model-source/realesr-general-x4v3-fp32.onnx");
            if (File.Exists(fp32)) {
                using var reference = new ImageUpscaler(fp32);
                var referenceImage = reference.Upscale(image, basic).Image;
                byte[] referenceBytes = new byte[full.Length]; referenceImage.CopyPixels(referenceBytes, 308 * 4, 0);
                double error = Enumerable.Range(0, full.Length).Average(i => Math.Abs(full[i] - referenceBytes[i]));
                Check(error < 1, "bundled FP16 model agrees with FP32 source at mean error below one byte");
                Console.WriteLine($"FP16 mean byte error: {error:F4}");
            }
            upscaler.Dispose(); Throws<ObjectDisposedException>(() => upscaler.Upscale(image), "disposed module rejects use");
            Protocol();
            PresetCatalog();
            CaptureRenderer();
            AddonRegistration();
            Deployment();
            NativeProtocol();
            Console.WriteLine($"{checks} image tools checks passed"); return 0;
        } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    static void Protocol()
    {
        Check(Marshal.SizeOf<ReShadePacket>() == ReShadePacket.ByteSize && Marshal.OffsetOf<ReShadePacket>(nameof(ReShadePacket.ControllerHeartbeat)).ToInt32() == 72
            && Marshal.OffsetOf<ReShadePacket>(nameof(ReShadePacket.ControllerToken)).ToInt32() == 96, "C# packet size and offsets match native static_asserts");
        for (int i = 0; i < ReShadePresets.All.Count; i++) { var p = ReShadeSettings.Preset(i); p.Validate(); Check(!p.Enabled && p.PresetIndex == i, "preset starts disabled " + i); }
        Check(new ReShadeSettings().ApplyToCapture && !((new ReShadeSettings { ApplyToCapture=false }).SelectPreset(2)).ApplyToCapture, "capture enabled by default and preserved on preset change");
        Throws<ArgumentOutOfRangeException>(() => (new ReShadeSettings { Bloom = float.NaN }).Validate(), "reject non-finite ReShade uniform");
        int pid = Environment.ProcessId; long created = DateTime.UtcNow.ToFileTimeUtc(); string name = ReShadePacket.Name(pid, created);
        using var mutex = new Mutex(false, name + ".Lock");
        using var map = MemoryMappedFile.CreateNew(name, ReShadePacket.ByteSize);
        using var view = map.CreateViewAccessor();
        var packet = new ReShadePacket { Magic = ReShadePacket.ExpectedMagic, Version = ReShadePacket.ExpectedVersion, Size = ReShadePacket.ByteSize, ProcessId = (uint)pid, CreatedFileTime = created, AddonHeartbeat = (ulong)Environment.TickCount64 };
        view.Write(0, ref packet);
        using (var ipc = new ReShadeSharedMemory(pid, created)) {
            ipc.Exchange(ReShadeSettings.Preset(1, true) with { ApplyToCapture=false }, ReShadeCommand.Preset, 9, capture:new(1,2,3,4,5));
            view.Read(0, out packet);
            Check(packet.Enabled == 1 && packet.Sequence == 9 && packet.PresetIndex == 1 && packet.Bloom == ReShadeSettings.Preset(1).Bloom && packet.ControllerToken != 0, "shared memory publishes complete atomic preset snapshot");
            Check(packet.CapturePolicy==0 && packet.CaptureModule==1 && packet.CaptureContext==2 && packet.CapturePlayer==3 && packet.CaptureRenderer==4 && packet.CaptureHeartbeat==5, "capture preference and validated identity publish atomically");
            Throws<InvalidOperationException>(()=>ipc.Exchange(ReShadeSettings.Preset(6,true),ReShadeCommand.Preset,10),"new styles reject an old loaded addon before writing commands");
            view.Read(0,out packet);Check(packet.Sequence==9,"old addon capability rejection preserves the current command");
            packet.Capabilities=3;view.Write(0,ref packet);
            ipc.Exchange(ReShadeSettings.Preset(6,true) with {ApplyToCapture=false},ReShadeCommand.Preset,10);
            view.Read(0,out packet);Check(packet.PresetIndex==6 && packet.CapturePolicy==0,"capable addon receives the full new style and independent capture policy");
            using var duplicate = new ReShadeSharedMemory(pid, created);
            Throws<InvalidOperationException>(() => duplicate.Exchange(new(), ReShadeCommand.Enable, 1), "second controller cannot take active lease");
        }
        view.Read(0, out packet);
        Check(packet.Command == ReShadeCommand.Release && packet.ControllerHeartbeat == 0, "closing controller sends release without destroying addon map");
        packet.Version = 99; view.Write(0, ref packet);
        using var invalid = new ReShadeSharedMemory(pid, created);
        Throws<InvalidDataException>(() => invalid.Exchange(new(), ReShadeCommand.Enable, 1), "protocol mismatch blocks writes");
        invalid.Dispose(); invalid.Dispose();
        Throws<ObjectDisposedException>(() => invalid.Exchange(new(), ReShadeCommand.Enable, 1), "disposed IPC rejects writes and repeated disposal is safe");
    }
    static void CaptureRenderer()
    {
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"SkyCamera.ReShade.ProtocolFixture.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        start.ArgumentList.Add("--capture-checks"); using var p=Process.Start(start)!;
        string output=p.StandardOutput.ReadToEnd();
        Check(p.WaitForExit(10000)&&p.ExitCode==0&&output.Trim()=="capture-checks|94", "native capture renderer runs 94 pixel, variable effect chain, final-pass, native target identity, host-read, resource, runtime lifetime, foreign API/device, shortcut recording and viewfinder checks");
    }
    static void PresetCatalog()
    {
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"SkyCamera.ReShade.ProtocolFixture.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        start.ArgumentList.Add("--preset-catalog");using var p=Process.Start(start)!;var rows=p.StandardOutput.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        Check(p.WaitForExit(10000)&&p.ExitCode==0&&rows.Length==ReShadePresets.All.Count,"C# and production native preset catalogs have the same size");
        foreach(var preset in ReShadePresets.All) {
            var parts=rows[preset.Index].Split('|');var ini=File.ReadAllLines(Path.Combine(AppContext.BaseDirectory,"ReShade","Presets",preset.FileName));
            Check(parts[0]==preset.FileName && ini.Contains("Techniques="+parts[1]) && ini.Contains("TechniqueSorting="+parts[1]),"screen and capture preserve the actual INI effect order for "+preset.Name);
            var values=ini.Where(l=>l.Contains('=')).ToArray();
            Check(values.Contains("sharp_strength="+preset.Sharpen.ToString("0.##",CultureInfo.InvariantCulture)) || preset.Index<3,"new preset sharpness matches WPF default for "+preset.Name);
        }
        Throws<ArgumentOutOfRangeException>(()=>ReShadeSettings.Preset(7),"unknown preset index is rejected");
    }
    static void PreparePresetPayload(string payload)
    {
        foreach(string source in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"ReShade"),"*",SearchOption.AllDirectories)) {
            string target=Path.Combine(payload,Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory,"ReShade"),source));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target,true);
        }
    }
    static void NativeProtocol()
    {
        long created = DateTime.UtcNow.ToFileTimeUtc();
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "SkyCamera.ReShade.ProtocolFixture.exe")) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
        };
        start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture)); start.ArgumentList.Add(created.ToString(CultureInfo.InvariantCulture));
        using var native = Process.Start(start)!;
        string? Read() => native.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        try {
            Check(Read() == "ready", "real x64 native fixture publishes matching named mapping");
            using (var ipc = new ReShadeSharedMemory(Environment.ProcessId, created)) {
                var settings = ReShadeSettings.Preset(2, true) with { Sharpen = .625f };
                ipc.Exchange(settings, ReShadeCommand.Parameter, 42, ReShadeParameter.Sharpen, .625f);
                native.StandardInput.WriteLine("apply"); native.StandardInput.Flush();
                var fields = Read()!.Split('|');
                Check(fields[0] == "42" && fields[1] == "2" && fields[2] == "0" && fields[3] == "0.625" && ulong.Parse(fields[5]) != 0, "native C++ reads C# fields, float alignment and lease token");
                var feedback = ipc.Exchange(settings, ReShadeCommand.Parameter, 43);
                Check(feedback.AppliedSequence == 42 && feedback.Status == ReShadeStatus.Applied && feedback.ActualEnabled == 1 && feedback.Sequence == 43, "native feedback survives next C# command without overwriting newer sequence");
            }
        } finally {
            native.StandardInput.WriteLine("stop"); native.StandardInput.Flush();
            if (!native.WaitForExit(10000)) { native.Kill(); throw new Exception("Native test fixture failed to exit"); }
        }
        Check(native.ExitCode == 0, "native fixture releases all mapping handles on exit");
    }
    static void AddonRegistration()
    {
        foreach (int api in new[] { 20, 19 }) {
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "SkyCamera.ReShade.ProtocolFixture.exe")) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true };
            foreach (string argument in new[] { "--load-addon", Path.Combine(AppContext.BaseDirectory, "SkyCamera.ReShade.addon64"), api.ToString() }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            string result = process.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            Check(process.WaitForExit(10000) && process.ExitCode == 0 && result.Trim() == (api == 20 ? "loaded|20|24|1" : "rejected|20|0"), api == 20 ? "production addon loads on released API 20 and registers all twenty-four callbacks" : "production addon rejects unsupported API before registering callbacks");
        }
        var silent = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "SkyCamera.ReShade.ProtocolFixture.exe")) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true };
        silent.ArgumentList.Add("--silent-overlay"); silent.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "SkyCamera.ReShade.addon64"));
        using var notificationTest = Process.Start(silent)!;
        string output = notificationTest.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        Check(notificationTest.WaitForExit(10000) && notificationTest.ExitCode == 0 && output.Trim() == "silent-overlay-pass", "real production overlay callback suppresses startup and notification drawing while preserving unrelated draw data and repeated frames");
        string sessionRoot = Path.Combine(AppContext.BaseDirectory, "session-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(sessionRoot, "SkyCamera", "Presets"));
        try {
            string addon = Path.Combine(sessionRoot, "SkyCamera.ReShade.addon64");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "SkyCamera.ReShade.addon64"), addon);
            foreach (string preset in new[] { "Clear.ini", "Dream.ini", "Cinema.ini" }) File.WriteAllText(Path.Combine(sessionRoot, "SkyCamera", "Presets", preset), "fixture");
            foreach (int stack in new[] { 65536, 131072, 262144 }) {
                var lifetime = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "SkyCamera.ReShade.ProtocolFixture.exe")) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true };
                lifetime.ArgumentList.Add("--session-lifetime"); lifetime.ArgumentList.Add(addon); lifetime.ArgumentList.Add(stack.ToString());
                using var sessionTest = Process.Start(lifetime)!;
                string sessionOutput = sessionTest.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                Check(sessionTest.WaitForExit(10000) && sessionTest.ExitCode == 0 && sessionOutput.Trim() == "session-lifetime|36", $"production addon runs 36 startup, reconnect, release, timeout, relative-path and third-party-preset lifetime checks on {stack} byte thread stack");
            }
        } finally { Directory.Delete(sessionRoot, true); }
    }
    static void Deployment()
    {
        string root = Path.GetFullPath(Path.Combine("diagnostics/image-reshade-20261206/tests", "deployment-" + Guid.NewGuid().ToString("N")));
        string game = Path.Combine(root, "game"), payload = Path.Combine(root, "payload");
        Directory.CreateDirectory(game); Directory.CreateDirectory(Path.Combine(payload,"Presets"));
        string executable = Path.Combine(game, "Sky.exe"); File.WriteAllText(executable,"fixture");
        File.Copy(Path.Combine(AppContext.BaseDirectory,"SkyCamera.ReShade.addon64"),Path.Combine(payload,"SkyCamera.ReShade.addon64"));
        PreparePresetPayload(payload);
        Check(ReShadeDeployment.DescribeMissingDependencies(executable).Contains("ReShade 安装配置"), "uninstalled game reports missing runtime configuration instead of pretending effects are active");
        string config=Path.Combine(game,"ReShade.ini");
        File.WriteAllText(config,"; keep comment\n[ADDON]\nAddonPath = custom-addons\n[GENERAL]\nEffectSearchPaths = .\\custom-shaders\\**\nOtherSetting=retain\n[INPUT]\nKeyOverlay=36,0,0,0\n");
        string addons = Path.Combine(game,"custom-addons"); Directory.CreateDirectory(addons);
        File.WriteAllText(Path.Combine(addons,"SkyCamera.ReShade.addon"),"old duplicate");
        string message=ReShadeDeployment.DeployAddon(executable,payload);
        Check(File.Exists(Path.Combine(addons,"SkyCamera.ReShade.addon64")) && !File.Exists(Path.Combine(addons,"SkyCamera.ReShade.addon")) && message.Contains("不安装 ReShade 运行库"),"deployment respects custom addon path and backs up duplicate extension without claiming runtime installation");
        string merged=File.ReadAllText(config);
        Check(merged.Contains("OtherSetting=retain") && ReShadeDeployment.Ini.Load(config).Get("GENERAL","EffectSearchPaths")!.Split(',').Contains(@".\custom-shaders\**") && merged.Contains("KeyOverlay=0,0,0,0"),"deployment preserves unrelated config and shader paths while disabling overlay keys");
        Check(merged.Contains("TutorialProgress=4") && merged.Contains("ShowPresetTransitionMessage=0"), "external control completes first-run tutorial instead of leaving a permanent installation banner");
        Check(Directory.GetFiles(Path.Combine(game,"SkyCamera-ReShade-Backup"),"ReShade.ini",SearchOption.AllDirectories).Length==1 && File.Exists(Path.Combine(addons,"SkyCamera","Presets","Cinema.ini")),"deployment backs up configuration and supplies full preset directory layout");
        Check(!ReShadeDeployment.DescribeMissingDependencies(executable).Contains("SweetFX / qUINT") && !ReShadeDeployment.DescribeMissingDependencies(executable).Contains("七个滤镜预设"),"offline payload supplies all seven presets and complete author effects without downloading");
        Directory.CreateDirectory(Path.Combine(game,"custom-shaders","nested"));
        foreach(string name in new[]{"LumaSharpen.fx","Tonemap.fx","qUINT_bloom.fx","Curves.fx","FilmGrain.fx","ReShade.fxh","ReShadeUI.fxh","qUINT_common.fxh"}) File.WriteAllText(Path.Combine(game,"custom-shaders","nested",name),"fixture");
        Check(!ReShadeDeployment.Inspect(executable).Missing.Any(item=>item.Contains("效果库")) && !ReShadeDeployment.Inspect(executable).Ready,"deployment probe follows shader paths and never treats missing Vulkan layer as installed");
        File.WriteAllText(config,"[ADDON]\nAddonPath=..\\outside\n");
        Throws<IOException>(()=>ReShadeDeployment.DeployAddon(executable,payload),"deployment refuses writes outside selected game directory");
        Check(!Directory.Exists(Path.Combine(root,"outside")),"rejected deployment creates no external addon directory");
    }
    static async Task InstallerChecks()
    {
        string root = Path.GetFullPath(Path.Combine("diagnostics/reshade-auto-install-20261206/tests", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(root);
        string official = Path.GetFullPath("diagnostics/reshade-auto-install-20261206");
        using var http = new HttpClient(new DownloadFixture(official));
        var installer = new ReShadeDependencyInstaller(http, Path.Combine(root, "cache"));
        var messages = new List<string>(); var progress = new InstallProgress(p=>messages.Add(p.Message));
        var downloads = await installer.DownloadAsync(progress);
        Check(downloads.Count == 4 && messages.Count(message=>message.Contains("已通过 SHA-256")) == 4,"download pipeline verifies actual official installer and all three pinned author archives");
        string game = Path.Combine(root,"game"); Directory.CreateDirectory(game); string executable=Path.Combine(game,"Sky.exe"); File.WriteAllText(executable,"fixture");
        string payload=Path.Combine(root,"payload");Directory.CreateDirectory(Path.Combine(payload,"Presets"));
        File.Copy(Path.Combine(AppContext.BaseDirectory,"SkyCamera.ReShade.addon64"),Path.Combine(payload,"SkyCamera.ReShade.addon64"));
        PreparePresetPayload(payload);
        string config=Path.Combine(game,"ReShade.ini"); File.WriteAllText(config,"[GENERAL]\nEffectSearchPaths=.\\existing\\**\nKeepMe=42\n[INPUT]\nKeyOverlay=36,0,0,0\n");
        bool runtime=false;int calls=0;
        installer.RuntimeInstalled = _=>runtime;
        installer.RunInstaller=(_,_,_)=>{calls++;runtime=true;return Task.CompletedTask;};
        var installed = await installer.InstallAsync(executable,payload,progress);
        Check(calls==1 && File.Exists(Path.Combine(installed.BackupDirectory,"ReShade.ini")),"installation backs up existing configuration before running official runtime step");
        var report=ReShadeDeployment.Inspect(executable);
        Check(report.Missing.Length==1 && report.Missing[0].Contains("Vulkan 运行库"),"actual shader and header deployment passes file inspection without pretending a runtime test double registered a real layer");
        Check(Directory.GetFiles(Path.Combine(game,"reshade-shaders","SkyCamera","Shaders"),"*.fx",SearchOption.AllDirectories).Length==12,"installer deploys precisely twelve controlled effects with their full include dependencies");
        string merged=File.ReadAllText(config);
        Check(merged.Contains("KeepMe=42") && merged.Contains("existing") && merged.Contains("SkyCamera\\Shaders\\**") && merged.Contains("KeyOverlay=0,0,0,0"),"dependency install preserves user config and search paths and disables overlay keys");
        await installer.InstallAsync(executable,payload,progress);
        Check(calls==1,"repairing complete dependencies does not rerun shared runtime installer");
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        try {await installer.InstallAsync(executable,payload,progress,cancelled.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){Check(calls==1,"cancelled installation cannot launch official installer");}
        using var corruptHttp=new HttpClient(new DownloadFixture(official,corrupt:true));
        try {await new ReShadeDependencyInstaller(corruptHttp,Path.Combine(root,"bad-cache")).DownloadAsync();throw new Exception("Corrupt installer accepted");} catch(InvalidDataException){Check(true,"corrupt downloaded executable is rejected before installation");}
        Check(Directory.GetFiles(Path.Combine(root,"bad-cache"),"*.partial").Length==0,"failed downloads release streams and remove partial files");
        string attack=Path.Combine(root,"attack.zip");
        using(var zip=System.IO.Compression.ZipFile.Open(attack,System.IO.Compression.ZipArchiveMode.Create)){using var writer=new StreamWriter(zip.CreateEntry("repo/Shaders/../../escaped.fx").Open());writer.Write("bad");}
        Throws<InvalidDataException>(()=>ReShadeDependencyInstaller.ExtractEffects(attack,Path.Combine(root,"extract"),"attack.zip"),"archive traversal is rejected before extraction");
        Check(!File.Exists(Path.Combine(root,"escaped.fx")),"archive extraction creates no escaped target");
        installer.RuntimeInstalled=_=>false;installer.RunInstaller=(_,_,_)=>throw new IOException("fixture official install failed");
        try{await installer.InstallAsync(executable,payload);throw new Exception("Failure swallowed");}catch(IOException ex){Check(ex.Message.Contains("fixture"),"official installer failure is surfaced and can be retried");}
    }
    private sealed class InstallProgress(Action<ReShadeInstallProgress> report) : IProgress<ReShadeInstallProgress> { public void Report(ReShadeInstallProgress value)=>report(value); }
    private sealed class DownloadFixture(string source, bool corrupt=false) : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken) {
            string name=ReShadeDependencyInstaller.Downloads.Single(d=>d.Url==request.RequestUri!.AbsoluteUri).Name;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(corrupt?new byte[]{1,2,3}:File.ReadAllBytes(Path.Combine(source,name)))});
        }
    }
    private sealed class InlineProgress(Action<UpscaleProgress> report) : IProgress<UpscaleProgress> { public void Report(UpscaleProgress value) => report(value); }
}
