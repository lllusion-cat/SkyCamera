using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

// Explicit only: the default regression never opens or writes a game process.
internal static class CameraSecondaryPreviewLiveCheck
{
    private static void Save(string folder, string name, object value) => File.WriteAllText(Path.Combine(folder, name),
        JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
    private static (GameProcessIdentity Identity, string Map, CameraRigPose Pose, byte[] Native, long Renderer) ReadPose(int pid)
    {
        using var process = Process.GetProcessById(pid);
        var identity = CameraWindowMonitor.CaptureIdentity(pid);
        using var memory = new ActivityMemory(pid, identity);
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        long camera = memory.Pointer(memory.Pointer(actor.Context + 0x878) + 0x70);
        if (memory.Byte(camera + 0x38) != 4 || memory.Byte(camera + 0x64) != 1 || memory.Pointer(camera + 0x48) != actor.Player)
            throw new InvalidDataException("请进入无人机取景后再进行副机位实机验证");
        long node = memory.Pointer(memory.Pointer(camera + 0x88) + 0x10);
        float F(long at) => memory.Float(at);
        long manager = memory.Pointer(actor.Context + 0x350);
        var pose = new CameraRigPose(F(node + 0x130), F(node + 0x134), F(node + 0x138),
            F(node + 0x140), F(node + 0x144), F(node + 0x148), F(camera + 0x108), F(camera + 0x134),
            F(camera + 0x154), F(camera + 0x164), F(manager + 0x174));
        pose.Validate();
        return (identity, CameraShotProtocol.Map(memory.Read, memory.ModuleBase), pose, memory.Read(manager + 0x170, 80), memory.Pointer(actor.Context + 0x1C0));
    }
    internal static int PoseCheck(int pid, string folder)
    {
        Directory.CreateDirectory(folder);
        try
        {
            var state = ReadPose(pid);
            byte[] converted = CameraSecondaryPose.FromShot(state.Native, state.Pose);
            float error = Enumerable.Range(0, 16).Max(i => MathF.Abs(BitConverter.ToSingle(converted, 16 + i * 4) - BitConverter.ToSingle(state.Native, 16 + i * 4)));
            File.WriteAllBytes(Path.Combine(folder, "native-pose.raw"), state.Native);
            File.WriteAllBytes(Path.Combine(folder, "converted-pose.raw"), converted);
            Save(folder, "pose.json", new { state.Identity, state.Map, state.Pose, MaximumMatrixError = error, Passed = error < .02f, ReadOnly = true });
            return error < .02f ? 0 : 1;
        }
        catch (Exception ex) { Save(folder, "error.json", new { Error = ex.ToString() }); return 1; }
    }
    private sealed record Counts(long OffscreenEndFrames, long OffscreenAcquired, long OffscreenPresents, long TotalPresents);
    private sealed class ObservedPreview(GameProcessIdentity target, Action<long> publish, string folder) : ICameraSecondaryPreview
    {
        private CameraPresentationObservation presentation;
        private CameraSecondaryPreview preview;
        internal int Frames;
        internal CameraSecondaryImage Latest;
        internal bool Disposed;
        private readonly Stopwatch elapsed = Stopwatch.StartNew();
        internal readonly List<object> FrameTimings = new();
        public long ScopeAddress => preview?.ScopeAddress ?? 0;
        public CameraSecondaryUpdate Tick(CameraShot shot)
        {
            preview ??= new(target, scope =>
            {
                publish(scope);
                if (scope != 0) { presentation = new(target); presentation.Install(preview.ScopeAddress); }
            });
            var update = preview.Tick(shot);
            if (update.Image is { } frame)
            {
                Latest = frame; Frames++;
                FrameTimings.Add(new { Frame = Frames, Milliseconds = elapsed.Elapsed.TotalMilliseconds, frame.Shot.Id, update.Notice,
                    preview.LastCaptureCostMilliseconds, preview.QuietIntervalMilliseconds });
                File.WriteAllBytes(Path.Combine(folder, $"frame-{Frames:00}.raw"), frame.Rgba);
                Save(folder, "status.json", new { Frames, frame.Shot.Name, frame.Shot.Id, update.Notice, ScopeAddress });
            }
            return update;
        }
        internal Counts Presentation()
        {
            byte[][] slots = presentation?.Snapshot();
            if (slots == null || slots[0] == null || slots[1] == null) throw new InvalidDataException("没有完整的呈现计数");
            return new(BitConverter.ToInt64(slots[0], 16), BitConverter.ToInt64(slots[0], 32),
                BitConverter.ToInt64(slots[1], 16), BitConverter.ToInt64(slots[1], 8));
        }
        public void Dispose()
        {
            preview?.Dispose(); presentation?.Dispose(); Disposed = true;
        }
    }
    internal static int Run(int pid, string folder)
    {
        folder = Path.GetFullPath(folder); Directory.CreateDirectory(folder);
        var app = new App { TestMode = true }; app.InitializeComponent(); app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        bool success = false;
        app.Startup += async (_, _) =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            MainWindow window = null; CameraPage camera = null; ObservedPreview preview = null;
            try
            {
                var identity = CameraWindowMonitor.CaptureIdentity(pid);
                using var sessionMemory = new ActivityMemory(pid, identity);
                var actor = LocalActorResolver.Resolve(sessionMemory, CameraGameLayout.Create());
                var state = (Identity: identity, Map: CameraShotProtocol.Map(sessionMemory.Read, sessionMemory.ModuleBase),
                    Renderer: sessionMemory.Pointer(actor.Context + 0x1C0));
                using var memory = new ActivityMemory(pid, state.Identity);
                byte[] before = memory.Read(state.Renderer + 0x52640, 0x220);
                File.WriteAllBytes(Path.Combine(folder, "capture-before.raw"), before);
                var available = new CameraShotStore(state.Identity).Load().Where(s => s.Map == state.Map).ToArray();
                var shots = available.Length > 1 ? new[] { available[0], available[^1] } : available;
                if (shots.Length == 0) throw new InvalidDataException("当前地图没有已记录机位，未启动验证");
                if (shots.Length == 1) shots = new[] { shots[0], shots[0] with { Id = Guid.NewGuid(), Name = "临时验证机位", Pose = shots[0].Pose with { X = shots[0].Pose.X + 2, Roll = .2f } } };
                new CameraShotStore(state.Identity, Path.Combine(folder, "shots")).Save(shots);
                window = new MainWindow(preview: true) { Title = "SkyCamera 副机位预览验证", Width = 1080, Height = 860 };
                window.Closed += (_, _) =>
                {
                    Save(folder, "cleanup.json", new { Restored = true, PreviewDisposed = preview?.Disposed });
                    if (File.Exists(Path.Combine(folder, "recovery-required.json"))) File.Delete(Path.Combine(folder, "recovery-required.json"));
                    app.Shutdown();
                };
                window.Show(); await Task.Delay(200);
                T Child<T>(DependencyObject root) where T : DependencyObject
                {
                    if (root is T t) return t;
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) if (Child<T>(VisualTreeHelper.GetChild(root, i)) is T found) return found;
                    return null;
                }
                camera = Child<CameraPage>(window);
                camera.CreateShotStore = target => new(target, Path.Combine(folder, "shots"));
                camera.CreateSecondary = (target, scope) => preview = new(target, scope, folder);
                camera.Select(state.Identity); camera.SelectShot(shots[0].Id);
                ((FeatureStateButton)camera.FindName("InjectionSwitch")).IsChecked = true;
                async Task Wait(Func<bool> condition, int seconds = 45)
                {
                    var timer = Stopwatch.StartNew();
                    while (!condition())
                    {
                        if (timer.Elapsed.TotalSeconds > seconds || File.Exists(Path.Combine(folder, "stop"))) throw new TimeoutException("副机位界面验证未完成：" + camera.Secondary.Notice);
                        await Task.Delay(100);
                    }
                }
                await Wait(() => camera.GameFrameRate.CanEdit, 10);
                camera.EnableHiddenDrone();
                await Task.Delay(500);
                Save(folder, "drone-ready.json", new { state.Identity, DroneEntryEnabled = true, WaitingForDroneView = true, TimeoutSeconds = 300 });
                await Wait(() => camera.Secondary.CanStart, 300);
                var current = ReadPose(pid);
                var converted = CameraSecondaryPose.FromShot(current.Native, current.Pose);
                float matrixError = Enumerable.Range(0, 16).Max(i => MathF.Abs(BitConverter.ToSingle(converted, 16 + i * 4) - BitConverter.ToSingle(current.Native, 16 + i * 4)));
                File.WriteAllBytes(Path.Combine(folder, "native-pose.raw"), current.Native);
                File.WriteAllBytes(Path.Combine(folder, "converted-pose.raw"), converted);
                Save(folder, "pose.json", new { current.Pose, MaximumMatrixError = matrixError, Passed = matrixError < .02f });
                if (matrixError >= .02f) throw new InvalidDataException("原生方向到副机位矩阵映射尚未通过实机验证");
                camera.SetRotation(new() { Enabled = true });
                window.AllowExperimentalMonitor=true;((Wpf.Ui.Controls.NavigationView)window.FindName("Navigation")).Navigate(typeof(CameraMonitorPage));
                var page = Child<CameraMonitorPage>(window);
                ((ScrollViewer)page.Content).ScrollToTop();
                Save(folder, "ready.json", new { state.Identity, state.Map, Shots = shots.Select(s => new { s.Id, s.Name, s.Pose }), MaximumFrames = 7,
                    MinimumQuietMilliseconds = CameraSecondaryPreview.FastIntervalMilliseconds, Adaptive = true });
                camera.SetSecondaryEnabled(true); await Wait(() => preview?.Frames >= 3);
                camera.SelectShot(shots[1].Id); await Wait(() => preview.Frames >= 6 && preview.Latest.Shot.Id == shots[1].Id);
                long reusedScope = preview.ScopeAddress;
                camera.SetSecondaryEnabled(false); await Task.Delay(500);
                if (camera.Secondary.Image != null) throw new InvalidDataException("关闭后仍绑定旧帧");
                camera.SetSecondaryEnabled(true); await Wait(() => preview.Frames >= 7);
                if (preview.ScopeAddress != reusedScope) throw new InvalidDataException("重启预览重新分配了原生缓冲");
                var image = camera.Secondary.Image ?? throw new InvalidDataException("外部图像未绑定");
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
                using (var output = File.Create(Path.Combine(folder, "preview.png"))) png.Save(output);
                window.UpdateLayout();
                var rendered = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rendered.Render(window); png = new(); png.Frames.Add(BitmapFrame.Create(rendered));
                using (var output = File.Create(Path.Combine(folder, "page.png"))) png.Save(output);
                camera.SetSecondaryEnabled(false); await Task.Delay(500);
                var counts = preview.Presentation();
                if (counts.OffscreenPresents != 0 || counts.OffscreenAcquired != 0 || counts.OffscreenEndFrames < 7 * 16)
                    throw new InvalidDataException("副机位提交或主窗口隔离计数不符合预期");
                byte[] after = memory.Read(state.Renderer + 0x52640, 0x220);
                File.WriteAllBytes(Path.Combine(folder, "capture-after.raw"), after);
                if (!before.SequenceEqual(after)) throw new InvalidDataException("原生照片管理器发生变化");
                Save(folder, "result.json", new { Passed = true, preview.Frames, BufferReused = true, MainRigSwitchRequested = false,
                    NativePhotoManagerUnchanged = true, Width = image.PixelWidth, Height = image.PixelHeight, Presentation = counts, GPUZeroCopy = false,
                    preview.FrameTimings });
                success = true;
            }
            catch (Exception ex) { Save(folder, "error.json", new { Error = ex.ToString() }); }
            finally
            {
                bool restored = true;
                if (camera != null)
                {
                    restored = false;
                    for (int i = 0; i < 100 && !restored; i++) { restored = await camera.StopAsync(); if (!restored) await Task.Delay(100); }
                    Save(folder, "cleanup.json", new { Restored = restored, PreviewDisposed = preview?.Disposed });
                    if (!restored) { success = false; Save(folder, "recovery-required.json", new { Reason = "保留窗口与账号占用锁，请重试关闭" }); }
                }
                if (restored) { window?.Close(); app.Shutdown(); }
            }
        };
        app.Run(); return success ? 0 : 1;
    }
}
