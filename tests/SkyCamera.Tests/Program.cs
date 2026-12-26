using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Threading;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static int _checks;
    private static readonly string Output = Path.GetFullPath(Environment.GetEnvironmentVariable("SKYCAMERA_DIAGNOSTICS_ROOT")
        ?? Path.Combine(AppContext.BaseDirectory, "../../../../../diagnostics/sky-camera"));
    private static void Check(bool value, string name)
    { if (!value) throw new Exception(name); _checks++; Console.WriteLine("PASS " + name); }
    private static void Reject(Action action, string name)
    { bool rejected = false; try { action(); } catch (Exception ex) when (ex is InvalidDataException or OperationCanceledException) { rejected = true; } Check(rejected, name); }
    [STAThread]
    private static int Main(string[] args)
    {
        if(args.Length==2&&args[0]=="--special-filter-preview")return CameraFilterChecks.Preview(args[1]);
        if(args.Length==3&&args[0]=="--cartoon-preview")return CameraFilterChecks.CartoonPreview(args[1],args[2]);
        if(args.Length==1&&args[0]=="--filter-check"){CameraFilterChecks.Run(Check);Console.WriteLine($"{_checks} filter checks passed");return 0;}
        if(args.Length==3&&args[0]=="--compatibility-live-check") return CameraCompatibilityChecks.VerifyProcess(int.Parse(args[1]),args[2]);
        if(args.Length==1&&args[0]=="--route-check") { CameraRouteChecks.Run(Check); CameraMotionChecks.Run(Check); CameraShotChecks.Run(Check); Console.WriteLine($"{_checks} route and native motion checks passed"); return 0; }
        if(args.Length==3&&args[0]=="--player-uid-observe") return CameraPlayerUidLiveCheck.Run(int.Parse(args[1]),args[2]);
        if(args.Length==1&&args[0]=="--player-uid-check") { CameraPlayerUidChecks.Run(Check); CameraActorChecks.Run(Check); Console.WriteLine($"{_checks} player UID checks passed"); return 0; }
        if(args.Length==3&&args[0]=="--skating-live") return CameraSkatingLiveCheck.Run(int.Parse(args[1]),args[2]);
        if(args.Length==3&&args[0]=="--skating-root-live") return CameraSkatingLiveCheck.Run(int.Parse(args[1]),args[2],observePlacement:true);
        if(args.Length==1&&args[0]=="--skating-check") { CameraSkatingChecks.Run(Check); Console.WriteLine($"{_checks} skating checks passed"); return 0; }
        if(args.Length==1&&args[0]=="--skating-diagnostics-check") { CameraSkatingDiagnosticChecks.Run(Check); Console.WriteLine($"{_checks} skating diagnostic checks passed"); return 0; }
        if(args.Length==3&&args[0]=="--action-cancellation-observe") return CameraActionCancellationLiveCheck.Run(int.Parse(args[1]),args[2]);
        if(args.Length==1&&args[0]=="--action-cancellation-check") { CameraActionCancellationChecks.Run(Check); Console.WriteLine($"{_checks} action cancellation checks passed"); return 0; }
        if(args.Length==2&&args[0]=="--compatibility-image-check") return CameraCompatibilityChecks.VerifyInstalledImage(args[1]);
        if(args.Length==1&&args[0]=="--subject-outline-check"){CameraSubjectOutlineChecks.Run(Check,Output,render:true);Console.WriteLine($"{_checks} subject outline checks passed");return 0;}
        if (args.Length == 1 && args[0] == "--icon-hide-check") { CameraIconHideChecks.Run(Check); Console.WriteLine($"{_checks} icon hide checks passed"); return 0; }
        if (args.Length == 1 && args[0] == "--drone-pose-check") { CameraDronePoseChecks.Run(Check); Console.WriteLine($"{_checks} drone pose checks passed"); return 0; }
        if (args.Length == 3 && args[0] == "--camera-subject-production") return CameraSubjectLiveCheck.Run(int.Parse(args[1]),args[2]);
        if (args.Length == 3 && args[0] == "--camera-subject-coverage-production") return CameraSubjectLiveCheck.Run(int.Parse(args[1]),args[2],coverage:true);
        if (args.Length == 3 && args[0] == "--camera-subject-observe") return CameraSubjectProbeCheck.Run(int.Parse(args[1]), args[2]);
        if (args.Length == 3 && args[0] == "--camera-subject-bind-observe") return CameraSubjectProbeCheck.ObserveBindings(int.Parse(args[1]), args[2]);
        if (args.Length == 3 && args[0] == "--camera-subject-uniform-observe") return CameraSubjectProbeCheck.ObserveUniforms(int.Parse(args[1]), args[2]);
        if (args.Length == 3 && args[0] == "--camera-subject-motion-observe") return CameraSubjectProbeCheck.ObserveUniforms(int.Parse(args[1]), args[2],motion:true);
        if (args.Length == 3 && args[0] == "--camera-subject-stencil-observe") return CameraSubjectProbeCheck.ObserveStencil(int.Parse(args[1]), args[2]);
        if (args.Length == 3 && args[0] == "--camera-subject-mask-preview") return CameraSubjectProbeCheck.ObserveStencil(int.Parse(args[1]), args[2],preview:true);
        if (args.Length == 1 && args[0] == "--camera-subject-native-check") { CameraSubjectNativeChecks.Run(Check); Console.WriteLine($"{_checks} subject observer checks passed"); return 0; }
        if (args.Length == 3 && args[0] == "--camera-version-check") return CameraVersionChecks.VerifyImage(int.Parse(args[1]), args[2]);
        if (args.Length == 3 && args[0] == "--camera-drone-ownership-check") return CameraVersionChecks.VerifyDroneOwnership(int.Parse(args[1]), args[2]);
        if (args.Length == 1 && args[0] == "--camera-diagnostic-fixture")
        { Console.WriteLine("ready"); Console.ReadLine(); return 0; }
        if (args.Length != 0 && args[0] == "--native-aspect-smoke") return LiveAspectCheck.Run(args);
        if (args.Length != 0 && args[0] == "--native-recording-smoke") return LiveRecordingCheck.Run(args);
        if (args.Length == 2 && args[0] == "--camera-window-monitor-smoke") return CameraWindowMonitorCheck.Run(int.Parse(args[1]));
        if (args.Length == 2 && args[0] == "--camera-window-monitor-page-smoke") return CameraWindowMonitorCheck.Run(int.Parse(args[1]), page: true);
        if (args.Length == 2 && args[0] == "--camera-monitor-vulkan-check") return CameraMonitorVulkanCheck.Run(args[1]);
        if (args.Length == 3 && args[0] == "--camera-secondary-observe") return CameraSecondaryObservationCheck.Run(int.Parse(args[1]), args[2]);
        if (args.Length == 3 && args[0] == "--camera-monitor-photo-observe") return CameraMonitorPhotoObservationCheck.Run(int.Parse(args[1]), args[2]);
        if (args.Length == 1 && args[0] == "--camera-monitor-photo-code-check")
        { CameraMonitorPhotoObservationChecks.Run(Check); Console.WriteLine($"{_checks} native photo observer checks passed"); return 0; }
        if (args.Length == 1 && args[0] == "--camera-presentation-code-check")
        { CameraPresentationObservationChecks.Run(Check); Console.WriteLine($"{_checks} native presentation checks passed"); return 0; }
        if (args.Length == 3 && args[0] == "--camera-presentation-observe") return CameraPresentationObservationCheck.Run(int.Parse(args[1]), args[2]);
        if (args.Length == 1 && args[0] == "--camera-secondary-frame-code-check")
        { CameraSecondaryFrameExperimentChecks.Run(Check); Console.WriteLine($"{_checks} secondary frame checks passed"); return 0; }
        if (args.Length == 3 && args[0] == "--camera-secondary-frame-experiment") return CameraSecondaryFrameExperimentCheck.Run(int.Parse(args[1]), args[2]);
        if (args.Length == 3 && args[0] == "--camera-secondary-lowres-experiment") return CameraSecondaryFrameExperimentCheck.Run(int.Parse(args[1]), args[2], lowResolution: true);
        if (args.Length == 1 && args[0] == "--camera-secondary-auto-code-check")
        { CameraSecondaryAutoExperimentChecks.Run(Check); Console.WriteLine($"{_checks} automatic secondary checks passed"); return 0; }
        if (args.Length == 3 && args[0] == "--camera-secondary-auto-experiment") return CameraSecondaryAutoExperimentCheck.Run(int.Parse(args[1]), args[2]);
        if (args.Length == 4 && args[0] == "--camera-secondary-auto-sequence") return CameraSecondaryAutoExperimentCheck.Run(int.Parse(args[1]), args[2], int.Parse(args[3]));
        if (args.Length == 3 && args[0] == "--camera-secondary-pose-check") return CameraSecondaryPreviewLiveCheck.PoseCheck(int.Parse(args[1]), args[2]);
        if (args.Length != 0 && args[0] is "--special-filter-gpu-check" or "--scene-shader-gpu-check" or "--professional-shader-gpu-check" or "--focus-marker-shader-gpu-check" or "--route-visual-shader-gpu-check" or "--composition-guides-gpu-check" or "--tone-curve-gpu-check" or "--subject-shader-gpu-check") return SceneShaderGpuCheck.Run(args);
        try
        {
            CameraCompatibilityChecks.Run(Check);
            if (args.Contains("--compatibility-check")) { Console.WriteLine($"{_checks} compatibility checks passed"); return 0; }
            CameraVersionChecks.Run(Check);
            CameraIconHideChecks.Run(Check);
            CameraActionCancellationChecks.Run(Check);
            CameraSkatingChecks.Run(Check);
            CameraSkatingDiagnosticChecks.Run(Check);
            CameraSubjectNativeChecks.Run(Check);
            CameraSubjectOutlineChecks.Run(Check,Output);
            CameraFocusTargetReadbackChecks.Run(Check);
            CameraPlayerTrackingChecks.Run(Check);
            CameraPlayerUidChecks.Run(Check); CameraActorChecks.Run(Check);
            SpatialInterpolationChecks();
            Directory.CreateDirectory(Output); CameraAllocationChecks.Run(Check); Calibration(); ProcessCatalog(); CameraNativeChecks.Run(Check); CameraMotionChecks.Run(Check); CameraDroneChecks.Run(Check); CameraDroneOwnershipChecks.Run(Check); CameraDroneDetachChecks.Run(Check); CameraDronePoseChecks.Run(Check); CameraAspectChecks.Run(Check); CameraSceneChecks.Run(Check); CameraSceneCapacityChecks.Run(Check); CameraFilterChecks.Run(Check); CameraProfessionalChecks.Run(Check); CameraCurveQualityChecks.Run(Check); CameraHslChecks.Run(Check); CameraRecordingChecks.Run(Check);
            CameraRuntimeDiagnosticsChecks.Run(Check, Output);
            CameraDebugLogChecks.RunAsync(Check, Output).GetAwaiter().GetResult();
            CameraMediaPathsChecks.Run(Check, Output);
            CameraUpdateInfoChecks.Run(Check, Output);
            CameraFocusMarkerChecks.Run(Check,Output);
            CameraRouteMarkerChecks.Run(Check);
            CameraShotChecks.Run(Check);
            CameraRouteChecks.Run(Check);
            CameraEditHistoryChecks.Run(Check);
            CameraRouteLibraryChecks.Run(Check); CameraRouteScriptChecks.Run(Check,Output);
            CameraV087Checks.Run(Check,Output);
            CameraRotationChecks.Run(Check); CameraShootingChecks.Run(Check);
            CameraSecondaryObservationChecks.Run(Check);
            CameraMonitorPhotoObservationChecks.Run(Check);
            CameraPresentationObservationChecks.Run(Check);
            CameraSecondaryFrameExperimentChecks.Run(Check);
            CameraSecondaryAutoExperimentChecks.Run(Check);
            CameraSecondaryPreviewChecks.Run(Check);
            var app = new App { TestMode = true }; app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Exception failure = null;
            app.Startup += async (_, _) =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                try { if(args.Contains("--wall-live-ui-check")) await WallUi(); else if(args.Contains("--wall-ui-check")){await StoryUi();await WallUi();await MonitorUi();await RouteSharingUi();await HotkeysUi();} else if(args.Contains("--story-ui-check")) await StoryUi(); else if (args.Contains("--layout-ui-check"))
                {
                    // 桌面布局回归不需要捕获前台窗口。直方图的真实采样仍由完整套件和 --shooting-ui-check 验证。
                    await StoryUi(); await EnhancementUi(); await Ui(); await SettingsUi(); await HotkeysUi(); await VideoPostUi();
                    await ActorsUi(); await PlayersUi(); await MotionWorkspaceUi(); await SkatingUi(); await SubjectUi();
                    await WallUi(); await MonitorUi(); await MonitorClipUi(); await DebugUi();
                }
                else if(args.Contains("--camera-update-ui-check")){await MotionWorkspaceUi();await RouteSharingUi();await RotationUi();await HotkeysUi();await Ui();} else if (args.Contains("--shooting-ui-check")) { await ShootingHistogramUi(); await SkatingUi(); await Ui(); } else if (args.Contains("--video-ui-check")) await VideoPostUi(); else if (args.Contains("--actors-ui-check")) await ActorsUi(); else if (args.Contains("--skating-ui-check")) await SkatingUi(); else if (args.Contains("--compatibility-ui-check")) await CompatibilityUi(); else if (args.Contains("--orbit-ui-check")) await OrbitUi(); else if (args.Contains("--subject-ui-check")) await SubjectUi(); else if (args.Contains("--v087-ui-check")) await V087Ui(); else if (args.Contains("--route-history-ui-check")) await RouteHistoryUi(); else if (args.Contains("--route-sharing-ui-check")) await RouteSharingUi(); else if (args.Contains("--hotkeys-ui-check")) await HotkeysUi(); else if (args.Contains("--debug-ui-check")) await DebugUi(); else if (args.Contains("--settings-ui-check")) await SettingsUi(); else if (args.Contains("--image-tools-ui-check")) await Ui(); else if (args.Contains("--enhancement-ui-check")) await EnhancementUi(); else if (args.Contains("--spatial-ui-check")) await SpatialPreviewUi(); else if (args.Contains("--players-ui-check")) await PlayersUi(); else if (args.Contains("--motion-workspace-ui-check")) await MotionWorkspaceUi(); else { await VideoPostUi(); await SkatingUi(); await CompatibilityUi(); await OrbitUi(); await SubjectUi(); await V087Ui(); await RouteSharingUi(); await HotkeysUi(); await SpatialPreviewUi(); await ActorsUi(); await PlayersUi(); await MotionWorkspaceUi(); await ShootingHistogramUi(); await Ui(); await SettingsUi(); await EnhancementUi();  await RoutesUi(); await RouteTracksUi(); await RouteHistoryUi(); await RotationUi(); await MonitorUi(); await MonitorClipUi();  await DebugUi(); } } catch (Exception ex) { failure = ex; }
                finally { app.Shutdown(); }
            };
            app.Run(); if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            Console.WriteLine($"{_checks} SkyCamera checks passed"); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static CameraSample Sample(CameraPose pose)
    {
        int index = (int)pose;
        return new(pose, 123, 9999, new string('A', 64), "same-owner", "CandleSpace", DateTimeOffset.Now,
            new[] { new CameraField("Appearance", 0x44, index == 0 ? "other-prop" : "camera", null),
                new CameraField("Module", 0x100, "fov-" + index, index == 3 ? 100f : index == 4 ? 30f : 60f),
                new CameraField("Player", 0x50, "stable", 1f) });
    }
    private static void Calibration()
    {
        var first = Sample(CameraPose.Unequipped);
        var samples = Enum.GetValues<CameraPose>().ToDictionary(p => p, Sample);
        var comparison = CameraCalibration.Compare(samples);
        Check(comparison.EquipmentCandidates.Single().Offset == 0x44, "equipment candidates persist across carrying, holding and zooming");
        Check(comparison.LensCandidates.Single().Offset == 0x100, "zoom difference is a candidate, not a validation");
        foreach (var changed in new[] { first with { ProcessId = 124 }, first with { CreatedFileTime = 10000 },
            first with { ImageSha256 = new string('B',64) }, first with { OwnerToken = "new-avatar" }, first with { Map = "Dawn" } })
            Reject(() => CameraCalibration.RequireSameSession(first, changed), "reject mixed process/version/actor/map");
        string folder = Path.Combine(Output, "test-" + Guid.NewGuid().ToString("N"));
        var calibration = new CameraCalibration(folder);
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        Reject(() => calibration.Save(first, cancellation.Token), "cancel before disk write");
        Check(calibration.Count == 0 && !Directory.Exists(folder), "cancel leaves no sample or directory");
        foreach (var sample in samples.Values) calibration.Save(sample, CancellationToken.None);
        Check(calibration.Count == 5 && calibration.Contains(CameraPose.Telephoto), "five poses persist");
        string file = Path.Combine(folder, "calibration.json");
        using (var json = JsonDocument.Parse(File.ReadAllText(file)))
        {
            Check(!json.RootElement.GetProperty("VerifiedForWrites").GetBoolean(), "capture bundle never authorizes writes");
            Check(json.RootElement.GetProperty("Comparison").GetProperty("EquipmentCandidateCount").GetInt32() == 1, "candidate report is saved atomically with samples");
        }
        string original = File.ReadAllText(file);
        Reject(() => calibration.Save(first with { Map = "Dawn" }, CancellationToken.None), "reject cross-map sample before overwriting bundle");
        Check(File.ReadAllText(file) == original, "failed sample preserves previous bundle");
        calibration.Save(first with { Fields = Array.Empty<CameraField>() }, CancellationToken.None);
        using (var json = JsonDocument.Parse(File.ReadAllText(file)))
            Check(json.RootElement.GetProperty("Comparison").GetProperty("EquipmentCandidateCount").GetInt32() == 0, "recapture replaces stale comparison");
        Check(typeof(CameraCalibrationReader).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).All(m => !m.Name.Contains("Write") && !m.Name.Contains("Protect") && !m.Name.Contains("Alloc")), "calibration reader exposes no native write or injection APIs");
    }
    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T self) yield return self;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in All<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    private static void ProcessCatalog()
    {
        var identity = new GameProcessIdentity(321, 1000, "Sky", "C:/game/Sky.exe", "旧标题");
        var denied = new CameraProcessEntry(654, null, "", "拒绝访问");
        var retained = CameraProcessCatalog.RetainSelection(new[] {
            new CameraProcessEntry(321, identity with { WindowTitle = "新标题" }, "新标题", ""), denied }, identity);
        Check(retained.Length == 2 && ReferenceEquals(retained[0].Identity, identity) && retained[0].Label.Contains("新标题"), "refresh keeps selected identity after the game window title changes");
        Check(retained[1].Label.Contains("654") && retained[1].Identity == null && retained[1].Failure == "拒绝访问", "permission-denied games remain visible without authorizing reads");
        retained = CameraProcessCatalog.RetainSelection(new[] { denied }, identity);
        Check(retained.Length == 2 && ReferenceEquals(retained[1].Identity, identity), "refresh preserves an exited selection without redirecting to another PID");
        var recycled = new CameraProcessEntry(321, identity with { CreatedFileTime = 1001 }, "新进程", "");
        Check(CameraProcessCatalog.RetainSelection(new[] { recycled }, identity).Length == 2, "a recycled PID cannot replace the captured game identity");
        string executable = Path.Combine(AppContext.BaseDirectory, "SkyCamera.exe");
        Check(ReadManifest(executable).Contains("level=\"requireAdministrator\""), "built camera executable requests the rights needed to read elevated game processes");
    }
    private static string ReadManifest(string path)
    {
        IntPtr library = LoadLibraryEx(path, IntPtr.Zero, 0x02);
        if (library == IntPtr.Zero) throw new Exception("Cannot inspect executable resources");
        try
        {
            IntPtr resource = FindResource(library, (IntPtr)1, (IntPtr)24);
            int size = checked((int)SizeofResource(library, resource));
            return Marshal.PtrToStringUTF8(LockResource(LoadResource(library, resource)), size);
        }
        finally { FreeLibrary(library); }
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadLibraryExW")] private static extern IntPtr LoadLibraryEx(string name, IntPtr file, uint flags);
    [DllImport("kernel32.dll", EntryPoint = "FindResourceW")] private static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);
    [DllImport("kernel32.dll")] private static extern uint SizeofResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32.dll")] private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32.dll")] private static extern IntPtr LockResource(IntPtr resource);
    [DllImport("kernel32.dll")] private static extern bool FreeLibrary(IntPtr module);
    private static void Render(FrameworkElement element, string name)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(Output, name + ".png")); encoder.Save(file);
    }
    private static async Task Ui()
    {
        ThemeSettings.Initialize(Path.Combine(Output, "test-appearance.json"));
        ThemeSettings.Set(ThemeChoice.Light);
        var window = new MainWindow(preview: true); window.Show(); await Task.Delay(200);
        Check(window.TryFindResource("SolidBackgroundFillColorBaseBrush") is SolidColorBrush { Color.A: 255 }, "window shell has an opaque theme background");
        var navigation = (Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        var picker = (ComboBox)window.FindName("ProcessPicker");
        var refresh = (Button)window.FindName("RefreshButton");
        var denied = new CameraProcessEntry(654, null, "", "拒绝访问");
        window.EnumerateProcesses = () => new[] { denied };
        refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(() => refresh.IsEnabled);
        Check(picker.Items.Count == 2 && ((CameraProcessEntry)picker.Items[1]).ProcessId == 654, "refresh button displays discovered games even when their identity cannot be read");
        picker.SelectedIndex = 1;
        Check(((TextBlock)window.FindName("FooterText")).Text.Contains("拒绝访问"), "selecting an inaccessible process displays its failure reason");
        var fakeIdentity = new GameProcessIdentity(321, 1000, "Sky", "C:/fixture/Sky.exe", "账号");
        window.EnumerateProcesses = () => new[] { new CameraProcessEntry(321, fakeIdentity, "账号", "") };
        refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(() => refresh.IsEnabled);
        Check(picker.SelectedIndex == 0, "refreshing discoveries never automatically connects an account");
        var comboPeer = new System.Windows.Automation.Peers.ComboBoxAutomationPeer(picker);
        var dropdown = (System.Windows.Automation.Provider.IExpandCollapseProvider)comboPeer;
        dropdown.Expand();
        await Wait(() => picker.IsDropDownOpen && picker.ItemContainerGenerator.ContainerFromIndex(1) is ComboBoxItem { IsVisible: true });
        var row = (ComboBoxItem)picker.ItemContainerGenerator.ContainerFromIndex(1);
        Check(row.IsEnabled && row.ActualHeight > 0, "the process dropdown opens with a selectable account row");
        var account = comboPeer.GetChildren().OfType<System.Windows.Automation.Provider.ISelectionItemProvider>().Last();
        account.Select();
        dropdown.Collapse();
        await Wait(() => !picker.IsDropDownOpen);
        Check(picker.SelectedIndex == 1 && (await VisiblePage<CameraPage>(window)).CurrentTarget == fakeIdentity,
            "selecting a process from the expanded list updates the active camera account");
        Render(window,"process-picker-selected");
        window.EnumerateProcesses = () => new[] { new CameraProcessEntry(321, fakeIdentity with { WindowTitle = "新标题" }, "新标题", "") };
        refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(() => refresh.IsEnabled);
        Check(picker.Items.Count == 2 && ReferenceEquals(((CameraProcessEntry)picker.SelectedItem).Identity, fakeIdentity), "refresh button retains selection without adding duplicate rows after title changes");
        using (var finishEnumeration = new ManualResetEventSlim())
        {
            window.EnumerateProcesses = () =>
            {
                if (!finishEnumeration.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
                return new[] { new CameraProcessEntry(321, fakeIdentity, "账号", "") };
            };
            refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            try { picker.SelectedIndex = 0; }
            finally { finishEnumeration.Set(); }
            await Wait(() => refresh.IsEnabled);
            Check(picker.SelectedIndex == 0 && (await VisiblePage<CameraPage>(window)).CurrentTarget == null,
                "a selection cleared during discovery must stay cleared in both the picker and camera");
        }
        Check(window is Wpf.Ui.Controls.FluentWindow
            && navigation.MenuItems.Cast<Wpf.Ui.Controls.NavigationViewItem>().Select(i => i.Content.ToString())
                .SequenceEqual(new[] { "相机增强", "画面表现", "相机滤镜", "运镜系统", "动作优化", "机位监视窗口" }),
            "main navigation exposes the six camera workspaces in order");
        var camera = (await VisiblePage<CameraPage>(window));
        var toggle = (FeatureStateButton)camera.FindName("InjectionSwitch");
        var droneDetach = (FeatureStateButton)camera.FindName("DroneDetachSwitch");
        var wide = (FeatureStateButton)camera.FindName("WideAngleSwitch");
        navigation.Navigate(typeof(CameraMotionPage)); await Task.Delay(250);
        var motion = (await VisiblePage<CameraMotionPage>(window));
        ((RadioButton)motion.FindName("ManualPageButton")).IsChecked=true;
        var smoothZoom = (FeatureStateButton)motion.FindName("SmoothZoomSwitch");
        var smoothStrength = (Slider)motion.FindName("SmoothZoomStrengthSlider");
        var smoothRate = (Slider)motion.FindName("SmoothZoomRateSlider");
        var cinematic = (FeatureStateButton)motion.FindName("CinematicSwitch");
        var turnStrength = (Slider)motion.FindName("CinematicStrengthSlider");
        var turnRate = (Slider)motion.FindName("CinematicRateSlider");
        var breathing = (FeatureStateButton)motion.FindName("BreathingSwitch");
        var breathStrength = (Slider)motion.FindName("BreathStrengthSlider");
        var breathRate = (Slider)motion.FindName("BreathRateSlider");
        var movement = (FeatureStateButton)motion.FindName("MovementSwitch");
        var movementStrength = (Slider)motion.FindName("MovementStrengthSlider");
        var movementRate = (Slider)motion.FindName("MovementRateSlider");
        Check(new[]{smoothRate,turnRate,movementRate}.All(s=>s.Value==100 && s.Minimum==10 && s.Maximum==300 && !s.IsEnabled),
            "three independent response sliders default to 100 percent and require injection and their parent feature");
        var focus = (FeatureStateButton)motion.FindName("FocusSwitch");
        var focusDistance = (Slider)motion.FindName("FocusDistanceSlider");
        var focusRetarget = (Button)motion.FindName("FocusRetargetButton");
        var focusHighlight = (FeatureStateButton)motion.FindName("FocusHighlightSwitch");
        var focusSeeThrough = (FeatureStateButton)motion.FindName("FocusSeeThroughSwitch");
        var focusMode = (ComboBox)motion.FindName("FocusModePicker");
        Check(focusMode.SelectedIndex==0 && !focusMode.IsEnabled && focusMode.Items.Count==2,
            "focus mode starts strict and remains gated until injection and fixed-point activation");
        Check(focusSeeThrough.IsChecked==false && !focusSeeThrough.IsEnabled,"world marker see-through defaults off and requires highlighting");
        Check(focusHighlight.IsChecked==false && !focusHighlight.IsEnabled,"target highlight starts off and requires injection and fixed-point mode");
        Check(focus.IsChecked==false && !focus.IsEnabled && !focusDistance.IsEnabled && focusDistance.Value==50 && !focusRetarget.IsEnabled,
            "drone fixed-point controls default off and wait for completed injection");
        Check(movement.IsChecked==false && !movement.IsEnabled && !movementStrength.IsEnabled && movementStrength.Value==50,
            "spatial smoothing defaults off and waits for injection");
        Check(turnStrength.Maximum==100 && breathStrength.Maximum==100 && smoothStrength.Maximum==100,
            "all three motion intensity sliders retain a normalized 100 percent maximum");
        Check(cinematic.IsChecked == false && !cinematic.IsEnabled && !turnStrength.IsEnabled && turnStrength.Value == 50
            && breathing.IsChecked == false && !breathing.IsEnabled && !breathStrength.IsEnabled && !breathRate.IsEnabled
            && breathStrength.Value == 25 && breathRate.Value == 14,"cinematic and breathing controls start off and wait for completed injection");
        Check(smoothZoom.IsChecked == false && !smoothZoom.IsEnabled && !smoothStrength.IsEnabled && smoothStrength.Value == 50,
            "smooth zoom starts off and requires the shared injection");
        Check(navigation.MenuItems.OfType<Wpf.Ui.Controls.NavigationViewItem>().Single(i => i.TargetPageType == typeof(CameraMotionPage)).Content.ToString()=="运镜系统"
            && navigation.MenuItems.OfType<Wpf.Ui.Controls.NavigationViewItem>().Single(i => i.TargetPageType == typeof(CameraMonitorPage)).Content.ToString()=="机位监视窗口"
            && camera.FindName("RecordingSwitch")==null && camera.FindName("RecordingFpsPicker")==null
            && motion.FindName("RecordingSwitch")==null && motion.FindName("RecordingFpsPicker")==null,
            "native recording controls leave camera and motion tabs");
        Render(window,"motion-light");
        ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(100); Render(window,"motion-dark");
        ThemeSettings.Set(ThemeChoice.Light);
        Check(camera.FindName("GameFpsSwitch")==null && camera.FindName("GameFpsPicker")==null,
            "game FPS controls are moved out of the camera page");
        navigation.Navigate(typeof(DisplayPage)); await Task.Delay(250);
        var display = (await VisiblePage<DisplayPage>(window));
        Check(display.FindName("Dlss5Card")==null && display.FindName("Dlss5Switch")==null,
            "removed experimental deployment has no display controls");
        display.InspectReShadeDependencies = () => Task.FromResult(new Sky.Camera.ReShade.ReShadeDependencies(Array.Empty<string>(), true, "fixture dependencies installed"));
        Check(display.FindName("RecordingSwitch")==null && display.FindName("RecordingFpsPicker")==null,"no separate recording controls");
        var durationSwitch = (CheckBox)display.FindName("RecordingDurationSwitch");
        var durationPicker = (ComboBox)display.FindName("RecordingDurationPicker");
        Check(durationSwitch.IsChecked != true && !durationSwitch.IsEnabled && !durationPicker.IsEnabled
            && durationPicker.Items.Count == 5 && durationPicker.SelectedIndex == 0,
            "recording duration child defaults off with exactly one, two, three, six and twelve hours");
        var gameFpsSwitch = (FeatureStateButton)display.FindName("GameFpsSwitch");
        var gameFps = (ComboBox)display.FindName("GameFpsPicker");
        Check(gameFpsSwitch.Content.ToString()=="帧率优化" && gameFps.Items.Count==7,"single FPS control for game and recorder");
        var photoSceneSwitch = (FeatureStateButton)display.FindName("PhotoSceneSwitch");
        var reShadePresets = (ComboBox)display.FindName("ReShadePresetPicker");
        Check(!photoSceneSwitch.IsEnabled && photoSceneSwitch.IsChecked==false && reShadePresets.Items.Count == 7
            && photoSceneSwitch.Content.ToString() == "ReShade画质调优",
            "ReShade exposes all seven presets and defaults off until an account is selected");
        Check(new[] { "PhotoSceneTile", "GameFpsTile" }.Select(name => (Border)display.FindName(name))
            .All(tile => tile.ActualWidth == 100 && tile.ActualHeight == 70),
            "display features share the complete 100 by 70 tile size including configuration strips");
        var displayPopup = (System.Windows.Controls.Primitives.Popup)display.FindName("DisplayOptionsPopup");
        var photoSceneOptionsButton = (Button)display.FindName("PhotoSceneOptionsButton");
        var gameFpsOptionsButton = (Button)display.FindName("GameFpsOptionsButton");
        photoSceneOptionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(displayPopup.IsOpen && !displayPopup.StaysOpen && photoSceneSwitch.IsChecked == false
            && displayPopup.PlacementTarget == display.FindName("PhotoSceneTile"),
            "display dropdown opens anchored configuration without enabling the feature");
        displayPopup.IsOpen = false;
        gameFpsOptionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(displayPopup.IsOpen && displayPopup.PlacementTarget==display.FindName("GameFpsTile")
            && ((StackPanel)display.FindName("GameFpsOptions")).IsAncestorOf(durationSwitch)
            && gameFpsSwitch.IsChecked==false,"duration lives in shared FPS options");
        gameFpsOptionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!displayPopup.IsOpen,"reopening the FPS dropdown dismisses it");
        Render(window,"display-light");
        photoSceneOptionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        navigation.Navigate(typeof(CameraFilterPage)); await Task.Delay(250);
        Check(!displayPopup.IsOpen, "leaving display dismisses its transient configuration menu");
        var filters=(await VisiblePage<CameraFilterPage>(window));
        var aspect = (ComboBox)filters.FindName("AspectPicker");
        Check(camera.FindName("AspectPicker") == null && !All<TextBlock>(camera).Any(t => t.Text.Contains("广角上限 130°")),
            "aspect lives only on the filter page and the redundant wide-angle description is removed");
        var filterPicker=(ComboBox)filters.FindName("FilterPicker");
        var strength=(Slider)filters.FindName("StrengthSlider");
        var strengthText=(TextBlock)filters.FindName("StrengthText");
        Check(((Wpf.Ui.Controls.NavigationViewItem)navigation.MenuItems[2]).Content.ToString()=="相机滤镜"
            && filterPicker.Items.Count==CameraFilterPage.FilterChoices.Length && filterPicker.SelectedIndex==0 && !filterPicker.IsEnabled
            && strength.Value==65 && !strength.IsEnabled && strength.Minimum==0 && strength.Maximum==100,
            "filter tab defaults to no filter with a gated 0 to 100 percent slider");
        var qualitySwitch=(FeatureStateButton)filters.FindName("PhotoQualitySwitch");
        var repairStrength=(Slider)filters.FindName("RepairStrengthSlider");
        var repairTiles=(ComboBox)filters.FindName("RepairTilePicker");
        var channelPicker=(ComboBox)filters.FindName("CurveChannelPicker");
        var curveEditor=(ToneCurveEditor)filters.FindName("CurveEditor");
        Check(!qualitySwitch.IsEnabled && qualitySwitch.IsChecked==false && repairStrength.Minimum == 0 && repairStrength.Maximum == 1
            && repairStrength.Value == .65, "AI photo repair starts off with configurable 0 to 1 strength");
        Check(repairTiles.Items.Count == 3 && (int)repairTiles.SelectedItem == 256,
            "AI photo repair defaults to 256 pixel tiles with selectable 128 and 512 sizes");
        var proSwitch = (Wpf.Ui.Controls.ToggleSwitch)filters.FindName("ProfessionalSwitch");
        var proControls = (StackPanel)filters.FindName("ProfessionalControls");
        var temperature = (Slider)filters.FindName("TemperatureSlider");
        var tint = (Slider)filters.FindName("TintSlider");
        var exposure = (Slider)filters.FindName("ExposureSlider");
        var contrast = (Slider)filters.FindName("ContrastSlider");
        Check(!contrast.IsEnabled && contrast.Value == 0 && contrast.Minimum == -100 && contrast.Maximum == 100,
            "contrast starts neutral and requires injection plus professional mode");
        var hue = (HslWheel)filters.FindName("HueWheel");
        var hslSaturation = (HslWheel)filters.FindName("HslSaturationWheel");
        var hslLightness = (HslWheel)filters.FindName("HslLightnessWheel");
        Check(!hue.IsEnabled && hue.Value == 0 && hslSaturation.Value == 0 && hslLightness.Value == 0
            && hue.Minimum == -180 && hue.Maximum == 180 && hslSaturation.Minimum == -100 && hslLightness.Maximum == 100,
            "HSL starts neutral with injection-gated hue, saturation and lightness wheels");
        var iso = (ComboBox)filters.FindName("IsoPicker");
        var shutter = (ComboBox)filters.FindName("ShutterPicker");
        var metering = (RadioButton)filters.FindName("MeteringCenter");
        var guides = (ComboBox)filters.FindName("GuidesPicker");
        Check(!proSwitch.IsEnabled && proSwitch.IsChecked == false && !proControls.IsEnabled && temperature.Value==6500
            && exposure.Value==0 && iso.SelectedIndex==0 && shutter.SelectedIndex==2 && guides.SelectedIndex==0,
            "professional settings default neutral and require injection");
        var aspectSwitch=(FeatureStateButton)filters.FindName("AspectSwitch");
        var filterSwitch=(FeatureStateButton)filters.FindName("FilterSwitch");
        var guidesSwitch=(FeatureStateButton)filters.FindName("GuidesSwitch");
        var filterPopup=(System.Windows.Controls.Primitives.Popup)filters.FindName("FilterOptionsPopup");
        foreach (string key in new[] { "Aspect", "Filter", "PhotoQuality", "Guides" })
        {
            var tile=(Border)filters.FindName(key+"Tile");
            Check(tile.ActualWidth==100 && tile.ActualHeight==70 && tile.TranslatePoint(new Point(),filters).Y < proSwitch.TranslatePoint(new Point(),filters).Y,
                key+" is a complete 100 by 70 tile before professional controls");
            ((Button)filters.FindName(key+"OptionsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(40);
            Check(filterPopup.IsOpen && !filterPopup.StaysOpen && filterPopup.PlacementTarget==tile
                && ((StackPanel)filters.FindName(key+"Options")).Visibility==Visibility.Visible,
                key+" footer opens its anchored settings without activating the feature");
            Render((FrameworkElement)filters.FindName("FilterOptionsCard"),"filter-"+key.ToLowerInvariant()+"-menu-light");
            ((Button)filters.FindName(key+"OptionsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!filterPopup.IsOpen, key+" footer closes the same menu on a second click");
        }
        Check(!aspectSwitch.IsEnabled && !filterSwitch.IsEnabled && !guidesSwitch.IsEnabled && !qualitySwitch.IsEnabled,
            "all filter feature tiles require injection and start off");
        Render(window,"filter-light");
        navigation.Navigate(typeof(CameraPage)); await Task.Delay(250);
        Check(All<Slider>(camera).All(s=>s.Name is "RotationStrengthSlider" or "FlightSlider"), "camera uses game controls without an external zoom slider");
        var status = (TextBlock)camera.FindName("StatusText");
        Check(!toggle.IsEnabled && toggle.IsChecked == false, "new camera session starts off without a selected target");
        Check(!camera.GameFrameRate.CanEdit && !camera.HiddenDroneRequested, "drone starts off and unavailable without injection");
        Check(!droneDetach.IsEnabled && droneDetach.IsChecked==false,"drone detach starts off and requires injection plus drone");
        Check(!wide.IsEnabled && wide.IsChecked == false, "wide angle starts off and unavailable without injection");
        Check(!aspect.IsEnabled && aspect.SelectedIndex == 0 && aspect.Items.Count == 6, "aspect starts native and requires injection");
        Check(!gameFpsSwitch.IsEnabled && gameFpsSwitch.IsChecked == false && !gameFps.IsEnabled
            && gameFps.SelectedIndex == 3 && gameFps.Items.Count == 7, "recording defaults off with all seven rates and 120 FPS selected");
        Check(!All<TextBlock>(window).Any(t => t.Text.Contains("校准")), "normal camera UI has no calibration steps or requirement");
        Render(window, "camera-light");
        Check(!gameFpsSwitch.IsEnabled && gameFpsSwitch.IsChecked==false && !gameFps.IsEnabled
            && gameFps.SelectedIndex==3 && gameFps.Items.Count==7,"game FPS starts independently off with seven targets and injection required");
        var target = new GameProcessIdentity(123, 9999, "Sky", "C:/fixture/Sky.exe", "fixture");
        var other = target with { ProcessId = 124, CreatedFileTime = 10000 };
        var first = new FakeCamera(); var second = new FakeCamera();
        var leases = new List<FakeLease>();
        camera.CreateController = t => t.ProcessId == 123 ? first : second;
        camera.AcquireLease = _ => { var lease = new FakeLease(); leases.Add(lease); return lease; };
        camera.Select(target);
        Check(toggle.IsEnabled && toggle.IsChecked == false, "selecting an account permits injection immediately without sampling");
        toggle.IsChecked = true;
        await Wait(() => status.Text == "waiting");
        Check(toggle.IsChecked == true && first.Injected, "injection waits for native camera mode without external FOV input");
        Check(camera.GameFrameRate.CanEdit && !camera.HiddenDroneRequested && !first.DroneEnabled, "injection does not implicitly enable drone");
        Check(droneDetach.IsEnabled && !first.DroneDetached,"owned drone unlocks lock control without enabling the hidden gate");
        Check(wide.IsEnabled && wide.IsChecked == false && !first.WideAngleEnabled, "injection does not implicitly enable wide angle");
        Check(aspect.IsEnabled && first.Aspect == CameraAspect.Native, "injection preserves native framing by default");
        Check(gameFpsSwitch.IsEnabled && gameFps.IsEnabled && !first.RecordingEnabled && first.RecordingFps == 120,
            "injection leaves native recording unchanged and unlocks FPS selection");
        Check(filterPicker.IsEnabled && filterPicker.SelectedIndex==0 && !strength.IsEnabled && first.Filter==CameraFilter.None,
            "injection unlocks filter choice without enabling an effect");
        navigation.Navigate(typeof(CameraFilterPage)); await Task.Delay(250);
        Check(qualitySwitch.IsEnabled && repairStrength.IsEnabled && !first.Quality.Enabled,"AI photo repair is available without modifying native render settings");
        ClickFeature(aspectSwitch); await Wait(()=>first.Aspect==CameraAspect.Square);
        aspect.SelectedIndex=4; await Wait(()=>first.Aspect==CameraAspect.SixteenNine);
        ClickFeature(aspectSwitch); await Wait(()=>first.Aspect==CameraAspect.Native);
        ClickFeature(aspectSwitch); await Wait(()=>first.Aspect==CameraAspect.SixteenNine);
        ClickFeature(aspectSwitch); await Wait(()=>first.Aspect==CameraAspect.Native);
        ClickFeature(filterSwitch); await Wait(()=>first.Filter==CameraFilter.OldMovie);
        filterPicker.SelectedIndex=3; await Wait(()=>first.Filter==CameraFilter.SilentFilm);
        ClickFeature(filterSwitch); await Wait(()=>first.Filter==CameraFilter.None);
        ClickFeature(filterSwitch); await Wait(()=>first.Filter==CameraFilter.SilentFilm);
        ClickFeature(filterSwitch); await Wait(()=>first.Filter==CameraFilter.None);
        ClickFeature(guidesSwitch); await Wait(()=>first.Professional.Guides==CameraGuides.Thirds);
        Check(!first.Professional.Enabled && !proControls.IsEnabled && guides.IsEnabled && guidesSwitch.IsActive,
            "guide button activates composition guides with professional grading off");
        guides.SelectedIndex=2; await Wait(()=>first.Professional.Guides==CameraGuides.Golden);
        ClickFeature(guidesSwitch); await Wait(()=>first.Professional.Guides==CameraGuides.None);
        ClickFeature(guidesSwitch); await Wait(()=>first.Professional.Guides==CameraGuides.Golden);
        Check(new[] { aspectSwitch, filterSwitch, qualitySwitch, guidesSwitch }.All(b=>Contrast(b)>=4.5),
            "filter tiles keep readable contrast in active and inactive states");
        ((Button)filters.FindName("GuidesOptionsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(50);
        ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(60); Render(window,"filter-buttons-dark");
        Render((FrameworkElement)filters.FindName("FilterOptionsCard"),"filter-guides-menu-dark");
        filterPopup.IsOpen=false; ThemeSettings.Set(ThemeChoice.Light);
        ClickFeature(guidesSwitch); await Wait(()=>first.Professional.Guides==CameraGuides.None);
        ((Button)filters.FindName("PhotoQualityOptionsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        navigation.Navigate(typeof(DisplayPage)); await Task.Delay(80);
        Check(!filterPopup.IsOpen, "leaving filter page closes configuration without touching feature state");
        navigation.Navigate(typeof(CameraFilterPage)); await Task.Delay(80);
        var firstRepair = camera.ImageRepair;
        string repairDirectory = Path.Combine(Output,"ai-watch-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repairDirectory);
        await firstRepair.SetEnabledAsync(true,repairDirectory); await Wait(()=>qualitySwitch.IsChecked==true);
        foreach(int size in new[]{128,256,512})
        {repairTiles.SelectedItem=size;await Wait(()=>firstRepair.TileSize==size);}
        Check(repairTiles.IsEnabled && firstRepair.TileSize==512,"AI tile selector updates the account image module");
        foreach(double amount in new[]{0,.35,.7,1}) {repairStrength.Value=amount;await Wait(()=>firstRepair.Strength==amount);}
        Check(!first.Quality.Enabled && !first.Professional.Enabled && first.Filter==CameraFilter.None && !first.RecordingEnabled,"AI repair does not enable native photo quality, grading, filter or recording");
        qualitySwitch.IsChecked=false; await Wait(()=>!firstRepair.Enabled);
        Check(repairStrength.Value==1 && repairStrength.IsEnabled,"disabling automatic repair keeps manual repair parameters available");
        Check(repairTiles.IsEnabled && (int)repairTiles.SelectedItem==512,"AI repair retains its tile size while off");
        await firstRepair.SetEnabledAsync(true,repairDirectory);repairStrength.Value=.5; await Wait(()=>firstRepair.Enabled && firstRepair.Strength==.5);
        navigation.Navigate(typeof(DisplayPage)); await Task.Delay(200);
        int installPrompts=0,installCalls=0;
        display.InspectReShadeDependencies = () => Task.FromResult(new Sky.Camera.ReShade.ReShadeDependencies(new[]{"fixture missing runtime"},false,"fixture missing runtime"));
        display.ConfirmReShadeInstall = _=>{installPrompts++;return false;};
        display.InstallReShadeDependencies = ()=>{installCalls++;return Task.FromResult("fixture installation complete; restart required");};
        ClickFeature(photoSceneSwitch);await Wait(()=>!camera.ReShadeSettings.Enabled && photoSceneSwitch.IsEnabled);
        Check(installPrompts==1 && installCalls==0,"enabling with missing dependencies prompts and declining keeps the feature off without downloading");
        display.ConfirmReShadeInstall = _=>{installPrompts++;return true;};
        ClickFeature(photoSceneSwitch);await Wait(()=>installCalls==1 && photoSceneSwitch.IsEnabled);
        Check(installPrompts==2 && !photoSceneSwitch.IsActive,"accepting install starts exactly one installation and waits for actual game acknowledgement before green state");
        ClickFeature(photoSceneSwitch);await Wait(()=>!camera.ReShadeSettings.Enabled);
        display.InspectReShadeDependencies = () => Task.FromResult(new Sky.Camera.ReShade.ReShadeDependencies(Array.Empty<string>(),true,"fixture ready"));
        ClickFeature(photoSceneSwitch);await Wait(()=>camera.ReShadeSettings.Enabled);
        Check(photoSceneSwitch.IsChecked==true && !photoSceneSwitch.IsActive && photoSceneSwitch.HasError && photoSceneSwitch.Background is SolidColorBrush awaitingBrush && awaitingBrush.Color==((SolidColorBrush)photoSceneSwitch.FindResource("SolidBackgroundFillColorBaseBrush")).Color && photoSceneSwitch.BorderBrush==photoSceneSwitch.FindResource("SystemFillColorCriticalBrush"),
            "ReShade requested state awaits addon confirmation before active indication");
        Check(((TextBlock)display.FindName("ReShadeSummary")).Text.Length > 0 && ((Button)display.FindName("ReShadeDeployButton")).IsEnabled,
            "ReShade dependency status and deployment action remain visible outside parameter popup");
        Check(ReferenceEquals(((StackPanel)filters.FindName("RepairResultPanel")).DataContext,firstRepair),
            "AI result path and open-result actions stay bound to the selected account outside parameter popup");
        photoSceneOptionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(80);
        Render(window,"display-photo-enabled-light");
        Render((FrameworkElement)display.FindName("DisplayOptionsCard"),"display-photo-menu-light");
        var reShadeCapture=(CheckBox)display.FindName("ReShadeCapture");
        Check(reShadeCapture.IsChecked==true,"ReShade capture preference defaults on independently of master switch");
        reShadeCapture.IsChecked=false;await Wait(()=>!camera.ReShadeSettings.ApplyToCapture);
        Check(reShadePresets.Items.Count==7,"ReShade exposes three original and four distinct new style presets");
        foreach(int style in new[]{3,4,5,6}) {
            reShadePresets.SelectedIndex=style;await Wait(()=>camera.ReShadeSettings.PresetIndex==style);
            Check(!camera.ReShadeSettings.ApplyToCapture && !string.IsNullOrWhiteSpace(((TextBlock)display.FindName("ReShadePresetDescription")).Text),"new ReShade style preserves capture policy and shows its description "+style);
        }
        reShadePresets.SelectedIndex=1;await Wait(()=>camera.ReShadeSettings.PresetIndex==1);
        Check(!camera.ReShadeSettings.ApplyToCapture&&reShadeCapture.IsChecked==false,"preset change preserves capture preference");
        var reShadeSharpen=(Slider)display.FindName("ReShadeSharpen");
        reShadeSharpen.Value=.6;await Wait(()=>Math.Abs(camera.ReShadeSettings.Sharpen-.6)<.001);
        Check(firstRepair.Strength==.5 && firstRepair.TileSize==512 && !first.Quality.SceneResolution,
            "ReShade preset and sliders leave AI repair and native resolution independent");
        ClickFeature(photoSceneSwitch);await Wait(()=>!camera.ReShadeSettings.Enabled);
        Check(firstRepair.Enabled && camera.ReShadeSettings.PresetIndex==1 && reShadePresets.IsEnabled,
            "ReShade off retains preset editing and automatic image repair");
        navigation.Navigate(typeof(CameraFilterPage)); await Task.Delay(150);
        Check(proSwitch.IsEnabled && !proControls.IsEnabled && !first.Professional.Enabled, "injection unlocks professional feature without enabling it");
        proSwitch.IsChecked = true; await Wait(()=>first.Professional.Enabled);
        contrast.Value = 30; await Wait(() => first.Professional.Contrast == 30);
        var professionalBank=(System.Windows.Controls.Primitives.UniformGrid)filters.FindName("ProfessionalSliderBank");
        var isoSlider=(Slider)filters.FindName("IsoSlider");
        var shutterSlider=(Slider)filters.FindName("ShutterSlider");
        foreach (int index in Enumerable.Range(0,CameraProfessional.IsoValues.Length))
        {
            isoSlider.Value=index; await Wait(()=>first.Professional.Iso==CameraProfessional.IsoValues[index]);
            Check(iso.SelectedIndex==index && first.Professional.Contrast==30 && first.Professional.Shutter==125,
                "vertical ISO slider maps discrete camera setting without changing shutter or grading: "+index);
        }
        iso.SelectedIndex=0; await Wait(()=>isoSlider.Value==0 && first.Professional.Iso==100);
        foreach (int index in Enumerable.Range(0,CameraProfessional.ShutterValues.Length))
        {
            shutterSlider.Value=index; await Wait(()=>first.Professional.Shutter==CameraProfessional.ShutterValues[index]);
            Check(shutter.SelectedIndex==index && first.Professional.Iso==100 && first.Professional.Contrast==30,
                "vertical shutter slider maps discrete speed without changing ISO or grading: "+index);
        }
        shutter.SelectedIndex=2; await Wait(()=>shutterSlider.Value==2 && first.Professional.Shutter==125);
        Check(new[]{temperature,tint,exposure,contrast,isoSlider,shutterSlider}.All(s=>s.Orientation==Orientation.Vertical && s.IsEnabled)
            && hue.Kind==HslWheelKind.Hue && hslSaturation.Kind==HslWheelKind.Saturation && hslLightness.Kind==HslWheelKind.Lightness,
            "six professional sliders remain vertical with three independent HSL color wheels");
        Check(((StackPanel)filters.FindName("MeteringControls")).TranslatePoint(new Point(),proControls).Y < professionalBank.TranslatePoint(new Point(),proControls).Y,
            "metering is the first professional setting before all vertical controls");
        HslWheelUi(hue);
        ((FrameworkElement)filters.FindName("MeteringControls")).BringIntoView(); await Task.Delay(100);
        Render(window,"metering-histogram-light");
        Render((FrameworkElement)filters.FindName("MeteringControls"),"metering-histogram-controls-light");
        professionalBank.BringIntoView(); await Task.Delay(100); Render(window, "professional-vertical-light");
        Render(professionalBank,"professional-vertical-bank-light"); Render(window, "contrast-light");
        ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(100); Render(window, "contrast-dark");
        Render(professionalBank,"professional-vertical-bank-dark");
        ThemeSettings.Set(ThemeChoice.Light);
        temperature.Value=8200; tint.Value=20; exposure.Value=3; iso.SelectedIndex=1; shutter.SelectedIndex=3;
        metering.IsChecked=true; guides.SelectedIndex=1;
        await Wait(()=>first.Professional.Temperature==8200 && first.Professional.Tint==20 && first.Professional.ExposureThirds==3
            && first.Professional.Iso==200 && first.Professional.Shutter==250 && first.Professional.Metering==CameraMetering.CenterWeighted && first.Professional.Guides==CameraGuides.Thirds);
        Check(first.Filter==CameraFilter.None && !first.GameFpsEnabled && !first.RecordingEnabled && proControls.IsEnabled,
            "all professional controls reach controller independently of filter and frame rate");
        var hslGestureOrigin=camera.Professional;
        Point HueAt(double degrees) { double radians=degrees*Math.PI/180, radius=Math.Min(hue.ActualWidth,hue.ActualHeight)/2-16;
            return new Point(hue.ActualWidth/2+Math.Sin(radians)*radius,hue.ActualHeight/2-Math.Cos(radians)*radius); }
        Check(hue.BeginDrag(HueAt(0)),"live HSL wheel accepts the same gesture path as captured mouse input");
        hue.DragTo(HueAt(90));
        Check(camera.Professional==hslGestureOrigin && hue.DisplayValue==90
            && ((TextBlock)filters.FindName("HueText")).Text=="+90°","live wheel previews its number without publishing intermediate camera settings");
        hue.EndDrag(HueAt(90));await Wait(()=>first.Professional.HueDegrees==90);
        Check(first.Professional.Temperature==8200 && first.Professional.Contrast==30
            && first.Professional.Metering==CameraMetering.CenterWeighted,"wheel release applies to the active account and preserves other professional settings");
        hue.Value = 120; hslSaturation.Value = 35; hslLightness.Value = -20;
        await Wait(() => first.Professional.HueDegrees == 120 && first.Professional.HslSaturation == 35 && first.Professional.HslLightness == -20);
        Check(first.Filter == CameraFilter.None && first.Professional.HasHsl && first.Professional.Temperature == 8200
            && ((TextBlock)filters.FindName("HueText")).Text == "+120°", "HSL controls publish into the current account and update value labels");
        ((StackPanel)filters.FindName("HslControls")).BringIntoView(); await Task.Delay(100); Render(window, "hsl-light");
        ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(100); Render(window, "hsl-dark");
        ThemeSettings.Set(ThemeChoice.Light);
        camera.SetProfessional(camera.Professional with{HueDegrees=0,HslSaturation=0,HslLightness=0});
        await Wait(() => !first.Professional.HasHsl);
        Check(hue.Value == 0 && hslSaturation.Value == 0 && hslLightness.Value == 0 && first.Professional.Temperature == 8200 && contrast.Value == 30,
            "HSL reset preserves other professional parameters");
        hue.Value = -35; hslSaturation.Value = 25; hslLightness.Value = 10;
        await Wait(() => first.Professional.HueDegrees == -35 && first.Professional.HslSaturation == 25 && first.Professional.HslLightness == 10);
        // Exercise the same gesture path used by mouse capture: many packets and
        // background status polls must yield one stable controller publication.
        var gestureOrigin = camera.Professional;
        int curveCommits = 0; void CountCurve(CameraToneCurve _) => curveCommits++;
        curveEditor.CurveChanged += CountCurve;
        var editorPlot = new Rect(32, 12, curveEditor.ActualWidth - 48, curveEditor.ActualHeight - 44);
        var middle = new Point(editorPlot.X + editorPlot.Width / 2, editorPlot.Y + editorPlot.Height / 2);
        Check(curveEditor.BeginDrag(middle), "curve drag begins inside plot");
        for (int i = 0; i < 250; i++)
        {
            curveEditor.DragTo(new Point(middle.X, editorPlot.Bottom - editorPlot.Height * (.5 + i / 1000d)));
            curveEditor.Show(gestureOrigin, 0, camera.CurrentTarget);
        }
        Check(curveCommits == 0 && camera.Professional == gestureOrigin && curveEditor.Curve.Points[1].Y == 749,
            "250 drag packets and status refreshes preview locally without compiling transient camera configurations");
        curveEditor.EndDrag(new Point(middle.X, editorPlot.Bottom - editorPlot.Height * .75));
        await Wait(() => first.Professional.MasterCurve.Points[1].Y == 750);
        Check(curveCommits == 1 && !curveEditor.IsEditing && first.Professional.Contrast == 30,
            "mouse release commits the final curve once while preserving contrast");
        Check(curveEditor.BeginDrag(new Point(middle.X, editorPlot.Bottom - editorPlot.Height * .75)), "second curve drag begins");
        curveEditor.DragTo(new Point(double.PositiveInfinity, double.NaN));
        curveEditor.DragTo(new Point(middle.X, -100000));
        curveEditor.CancelEdit();
        Check(curveCommits == 1 && curveEditor.Curve == first.Professional.MasterCurve && !curveEditor.IsEditing,
            "invalid pointer coordinates and cancelled capture cannot publish an invalid curve");
        var beforeScope = camera.Professional;
        curveEditor.BeginDrag(new Point(middle.X, editorPlot.Bottom - editorPlot.Height * .75));
        curveEditor.DragTo(new Point(middle.X, editorPlot.Top));
        curveEditor.Show(beforeScope, 0, new object());
        curveEditor.EndDrag(middle);
        Check(curveCommits == 1 && !curveEditor.IsEditing && camera.Professional == beforeScope,
            "switching account scope during drag cancels without writing into the new account");
        curveEditor.Show(beforeScope, 0, camera.CurrentTarget);
        curveEditor.CurveChanged -= CountCurve;
        foreach(int channel in new[]{0,1,2,3})
        {
            channelPicker.SelectedIndex=channel;
            var knot = curveEditor.Curve.Points;
            var start = channel == 0 ? knot[1] : new CameraCurvePoint(500,500);
            var mouseStart = new Point(editorPlot.X+editorPlot.Width*start.X/1000d,editorPlot.Bottom-editorPlot.Height*start.Y/1000d);
            Check(curveEditor.BeginDrag(mouseStart), "select or insert knot in channel "+channel);
            var mouseEnd = new Point(mouseStart.X+editorPlot.Width*(490+channel*10-start.X)/1000d,mouseStart.Y-editorPlot.Height*(620-channel*40-start.Y)/1000d);
            curveEditor.EndDrag(mouseEnd);
            await Wait(()=>first.Professional==camera.Professional);
            var curve=channel switch{1=>first.Professional.RedCurve,2=>first.Professional.GreenCurve,3=>first.Professional.BlueCurve,_=>first.Professional.MasterCurve};
            Check(curve.Points[1]==new CameraCurvePoint(490+channel*10,620-channel*40),"dragged tone control reaches account channel "+channel);
        }
        var curvesBeforeExposure=first.Professional;
        exposure.Value=4; await Wait(()=>first.Professional.ExposureThirds==4);
        Check(first.Professional.RedCurve==curvesBeforeExposure.RedCurve && first.Professional.MasterCurve==curvesBeforeExposure.MasterCurve
            && first.Professional.HueDegrees == -35 && first.Professional.HslSaturation == 25 && first.Professional.HslLightness == 10,
            "adjusting other professional parameters never resets tone curves or HSL");
        curveEditor.BringIntoView(); await Task.Delay(100); Render(window,"curves-light");
        ThemeSettings.Set(ThemeChoice.Dark);await Task.Delay(80);Render(window,"curves-dark");ThemeSettings.Set(ThemeChoice.Light);
        channelPicker.SelectedIndex=1;
        var redPoint=new Point(editorPlot.X+editorPlot.Width*.5,editorPlot.Bottom-editorPlot.Height*.58);
        Check(curveEditor.BeginDrag(redPoint), "select saved red channel knot without changing its position"); curveEditor.EndDrag(redPoint);
        curveEditor.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(curveEditor),Environment.TickCount,Key.Up){RoutedEvent=Keyboard.KeyDownEvent});
        await Wait(()=>first.Professional.RedCurve.Points[1].Y==590);
        Check(first.Professional.GreenCurve==curvesBeforeExposure.GreenCurve,"keyboard tone adjustment changes only selected channel");
        FreeCurveUi(curveEditor);
        ((ScrollViewer)filters.Content).ScrollToVerticalOffset(620); await Task.Delay(100); Render(window,"professional-light");
        ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(100); Render(window,"professional-dark");
        ((ScrollViewer)filters.Content).ScrollToBottom(); await Task.Delay(100); Render(window,"professional-bottom-dark");
        var priorWidth=window.Width; var priorHeight=window.Height;
        window.Width=window.MinWidth; window.Height=window.MinHeight;
        await Task.Delay(100); ((ScrollViewer)filters.Content).ScrollToBottom(); await Task.Delay(100);
        Render(window,"professional-small-dark");
        professionalBank.BringIntoView(); await Task.Delay(80); window.UpdateLayout();
        Render(window,"professional-vertical-small-dark");
        var hslBank=(System.Windows.Controls.Primitives.UniformGrid)filters.FindName("HslWheelBank");
        hslBank.BringIntoView();await Task.Delay(80);Render(window,"hsl-wheel-small-dark");
        var wheelPositions=new[]{hue,hslSaturation,hslLightness}.Select(w=>w.TranslatePoint(new Point(),hslBank)).ToArray();
        Check(new[]{hue,hslSaturation,hslLightness}.All(w=>w.ActualWidth>=130 && w.ActualHeight==190)
            && Enumerable.Range(1,2).All(i=>Math.Abs(wheelPositions[i].X-wheelPositions[i-1].X-hslBank.ActualWidth/3)<1)
            && hslBank.ActualWidth<=((ScrollViewer)filters.Content).ViewportWidth,"minimum window keeps three complete equally spaced HSL wheels without horizontal overflow");
        var verticalPositions=new[]{temperature,tint,exposure,contrast,isoSlider,shutterSlider}.Select(s=>s.TranslatePoint(new Point(),professionalBank)).ToArray();
        double columnStep=professionalBank.ActualWidth/6;
        Check(Enumerable.Range(1,5).All(i=>Math.Abs(verticalPositions[i].X-verticalPositions[i-1].X-columnStep)<1
            && Math.Abs(verticalPositions[i].Y-verticalPositions[0].Y)<1)
            && professionalBank.ActualWidth<=((ScrollViewer)filters.Content).ViewportWidth
            && new[]{iso,shutter}.All(c=>c.ActualWidth<columnStep),
            "minimum window keeps six equal columns and aligned sliders with ISO shutter menus fitting inside");
        ((ScrollViewer)filters.Content).ScrollToBottom(); await Task.Delay(50);
        var proViewport=(ScrollViewer)filters.Content;
        double beforeProWheel=proViewport.VerticalOffset;
        shutter.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,120)
            { RoutedEvent=Mouse.PreviewMouseWheelEvent,Source=shutter });
        await Task.Delay(80);
        Check(proViewport.ScrollableHeight>0 && proViewport.VerticalOffset<beforeProWheel && proViewport.ExtentWidth<=proViewport.ViewportWidth+1,
            "professional controls remain reachable and wheel scrolling works at minimum window size");
        window.Width=priorWidth; window.Height=priorHeight;
        ThemeSettings.Set(ThemeChoice.Light);
        var savedProfessional=first.Professional;
        proSwitch.IsChecked=false; await Wait(()=>!first.Professional.Enabled);
        Check(!proControls.IsEnabled && temperature.Value==8200 && hue.Value == -35 && hslSaturation.Value == 25 && hslLightness.Value == 10,
            "professional disable retains exposure and HSL preferences");
        proSwitch.IsChecked=true; await Wait(()=>first.Professional==savedProfessional);
        camera.SetProfessional(CameraProfessional.Default with{Enabled=true,Guides=camera.Professional.Guides});
        await Wait(()=>first.Professional==CameraProfessional.Default with { Enabled=true, Guides=CameraGuides.Thirds });
        Check(temperature.Value==6500 && exposure.Value==0 && guides.SelectedIndex==1 && !first.Professional.HasCurves
            && hue.Value == 0 && hslSaturation.Value == 0 && hslLightness.Value == 0 && contrast.Value == 0,
            "professional reset clears grading while preserving independent composition guides");
        camera.SetProfessional(savedProfessional); await Wait(()=>first.Professional==savedProfessional);
        ((ScrollViewer)filters.Content).ScrollToTop();
        camera.SetProfessional(camera.Professional with { Enabled = false });
        savedProfessional = savedProfessional with { Enabled = false };
        foreach(var choice in CameraFilterPage.FilterChoices.Where(f=>f!=CameraFilter.None))
        {
            filterPicker.SelectedIndex=Array.IndexOf(CameraFilterPage.FilterChoices,choice); await Wait(()=>first.Filter==choice);
            Check(((ComboBoxItem)filterPicker.SelectedItem).Content.ToString()==CameraFilters.Name(choice)
                && ((TextBlock)filters.FindName("FilterDescription")).Text.Contains(CameraFilters.Description(choice))
                && strength.IsEnabled&&first.FilterStrength==65&&!first.WideAngleEnabled&&!first.DroneEnabled
                &&first.Aspect==CameraAspect.Native,"filter selection and description reach the account: "+choice);
            if(CameraFilters.IsSpecial(choice)||choice==CameraFilter.Cartoon)
            {
                foreach(int level in new[]{0,35,100})
                {
                    strength.Value=level; await Wait(()=>first.FilterStrength==level);
                    Check(first.Filter==choice && strengthText.Text==level+"%",choice+" retains its selection while strength reaches the account: "+level);
                }
                strength.Value=65;await Wait(()=>first.FilterStrength==65);
            }
        }
        filterPicker.SelectedIndex=1; await Wait(()=>first.Filter==CameraFilter.OldMovie);
        Check(strength.IsEnabled && first.FilterStrength==65 && !first.WideAngleEnabled && !first.DroneEnabled
            && !first.RecordingEnabled && !first.GameFpsEnabled && first.Aspect==CameraAspect.Native,
            "old movie works independently of crop, drone, wide angle, FPS and recording");
        foreach(int level in new[]{0,1,30,65,83,100}) {strength.Value=level; await Wait(()=>first.FilterStrength==level);}
        Check(strengthText.Text=="100%" && first.Filter==CameraFilter.OldMovie,"slider endpoints and intermediate strengths reach the account controller");
        strength.Value=83; await Wait(()=>first.FilterStrength==83);
        filterPicker.SelectedIndex=0; await Wait(()=>first.Filter==CameraFilter.None);
        Check(!strength.IsEnabled && strength.Value==83 && !first.Disposed,"no-filter selection disables effect and retains preferred strength");
        filterPicker.SelectedIndex=1; await Wait(()=>first.Filter==CameraFilter.OldMovie);
        ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(100); Render(window,"filter-dark"); ThemeSettings.Set(ThemeChoice.Light);
        proSwitch.IsChecked = true; await Wait(() => first.Filter == CameraFilter.None && first.Professional.Enabled);
        Check(!filterPicker.IsEnabled && !strength.IsEnabled && !filterSwitch.IsEnabled && camera.PhotoFilter.Filter == CameraFilter.OldMovie,
            "professional mode pauses the grade and retains original selection while locking grade controls");
        var shootingSwitch = (FeatureStateButton)filters.FindName("EffectSwitch");
        var shootingPicker = (ComboBox)filters.FindName("EffectPicker");
        ClickFeature(shootingSwitch); await Wait(() => first.Professional.ShootingEffect == CameraFilter.Impact);
        shootingPicker.SelectedIndex = 1; await Wait(() => first.Professional.ShootingEffect == CameraFilter.FishEye);
        Check(first.Professional.Enabled && first.Filter == CameraFilter.None,
            "independent shooting effects remain available during professional grading");
        proSwitch.IsChecked = false; await Wait(() => first.Filter == CameraFilter.OldMovie && !first.Professional.Enabled);
        Check(first.Professional.ShootingEffect == CameraFilter.FishEye && filterPicker.IsEnabled && strength.IsEnabled,
            "professional disable restores grade selection without disabling independent effect");
        ClickFeature(shootingSwitch); await Wait(() => first.Professional.ShootingEffect == CameraFilter.None);
        var histogramSwitch = (FeatureStateButton)filters.FindName("HistogramSwitch");
        Check(histogramSwitch.IsChecked != true && camera.Histogram != null && !camera.Histogram.Enabled
            && histogramSwitch.IsEnabled && !metering.IsEnabled,
            "histogram and floating view default off for every account");
        navigation.Navigate(typeof(CameraPage)); await Task.Delay(250);
        Check(first.Filter==CameraFilter.OldMovie && first.FilterStrength==83 && leases.Count==1,
            "leaving filter tab keeps the shared injection and filter active");
        await Scrolling(window,navigation,camera,filters,aspect,display,gameFps);
        navigation.Navigate(typeof(DisplayPage)); await Task.Delay(250);
        ClickFeature(gameFpsSwitch); await Wait(()=>first.GameFpsEnabled);
        Check(gameFpsSwitch.IsActive && Contrast(gameFpsSwitch) >= 4.5,
            "game frame rate button click retains its active request and readable status");
        Check(ReferenceEquals(display,(await VisiblePage<DisplayPage>(window))) && first.GameFpsEnabled
            && toggle.IsChecked==true && leases.Count==1,"display navigation reuses page and running account controller");
        Render(window,"display-enabled-light");
        gameFpsOptionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(80);
        ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(80);
        Render(window,"display-enabled-dark");
        Render((FrameworkElement)display.FindName("DisplayOptionsCard"),"display-fps-menu-dark");
        ThemeSettings.Set(ThemeChoice.Light);
        navigation.Navigate(typeof(CameraPage)); await Task.Delay(250);
        Check(!displayPopup.IsOpen, "leaving the game FPS menu preserves injection and closes the popup");
        Check(first.GameFpsEnabled && !first.Disposed,"leaving display keeps game FPS active");
        Check(first.RecordingEnabled && !first.WideAngleEnabled && !first.DroneEnabled,
            "FPS optimization enables native recording too");
        foreach(int i in Enumerable.Range(0,7)) { gameFps.SelectedIndex=i; await Wait(()=>first.GameFps==CameraRecordingRates.Values[i] && first.RecordingFps==first.GameFps); }
        Check(first.GameFps==240,"all seven choices reach both controllers");
        gameFpsSwitch.IsChecked=false; await Wait(()=>!first.GameFpsEnabled);
        navigation.Navigate(typeof(CameraMotionPage)); await Task.Delay(250);
        Check(ReferenceEquals(motion,(await VisiblePage<CameraMotionPage>(window))) && leases.Count==1,
            "motion navigation reuses the page and original account injection");
        Check(cinematic.IsEnabled && breathing.IsEnabled && !turnStrength.IsEnabled && !breathStrength.IsEnabled,
            "shared injection unlocks both motion switches while leaving strengths gated");
        focusDistance.Value=12.5;focus.IsChecked=true;
        await Wait(()=>first.Motion.FixedPoint && first.Motion.FocusDistance==12.5f);
        Check(focusMode.IsEnabled,"enabling fixed point unlocks its two-mode choice");
        uint modeRevision=first.Motion.FocusRevision;
        focusMode.SelectedIndex=1;await Wait(()=>first.Motion.FocusMode==CameraFocusMode.Soft);
        Check(first.Motion.FocusRevision==modeRevision && first.Motion.FocusDistance==12.5f && first.Motion.FixedPoint
            && ((TextBlock)motion.FindName("FocusModeDescription")).Text.Contains("短暂偏离"),
            "soft-follow selection publishes independently without changing capture revision, target distance or activation");
        focusMode.SelectedIndex=0;await Wait(()=>first.Motion.FocusMode==CameraFocusMode.Strict);
        Check(first.Motion.FocusRevision==modeRevision && ((TextBlock)motion.FindName("FocusModeDescription")).Text.Contains("即时校正"),
            "strict selection returns to immediate composition lock without asking for a new target");
        focusMode.SelectedIndex=1;await Wait(()=>first.Motion.FocusMode==CameraFocusMode.Soft);
        Check(focusHighlight.IsEnabled && focusHighlight.IsChecked==false,"fixed-point switch independently unlocks target highlighting");
        uint beforeHighlightRevision=first.Motion.FocusRevision;
        focusHighlight.IsChecked=true;await Wait(()=>first.Motion.HighlightTarget);
        Check(focusSeeThrough.IsEnabled,"highlight unlocks the independent world occlusion preference");
        focusSeeThrough.IsChecked=true;await Wait(()=>first.Motion.TargetSeeThrough);
        Check(first.Motion.FixedPoint && first.Motion.FocusDistance==12.5f && first.Motion.FocusRevision==beforeHighlightRevision,
            "highlight switch preserves locked point, distance and retarget generation");
        focusHighlight.IsChecked=false;await Wait(()=>!first.Motion.HighlightTarget);
        Check(!focusSeeThrough.IsEnabled && focusSeeThrough.IsChecked==true && first.Motion.TargetSeeThrough,
            "hiding marker retains see-through preference without allowing inactive edits");
        Check(first.Motion.FixedPoint,"hiding marker leaves fixed-point camera control enabled");
        focusHighlight.IsChecked=true;await Wait(()=>first.Motion.HighlightTarget);
        Check(!first.DroneEnabled && !first.Motion.Cinematic && !first.Motion.Breathing && !first.Zoom.Enabled && !focusRetarget.IsEnabled,
            "fixed point does not enable other features and cannot retarget outside drone mode");
        first.InDrone=true;await Wait(()=>focusRetarget.IsEnabled);
        uint focusRevision=first.Motion.FocusRevision;
        focusRetarget.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>first.Motion.FocusRevision!=focusRevision);
        Check(first.Motion.FocusRevision==focusRevision+1 && first.Motion.FixedPoint,"retarget publishes a new account-local capture request");
        focus.IsChecked=false;await Wait(()=>!first.Motion.FixedPoint);
        Check(!focusMode.IsEnabled && focusMode.SelectedIndex==1 && first.Motion.FocusMode==CameraFocusMode.Soft,
            "disabling focus retains the account mode while gating its picker");
        Check(focusDistance.Value==12.5 && !focusRetarget.IsEnabled && !focusHighlight.IsEnabled && focusHighlight.IsChecked==true,
            "disabling fixed point retains distance and highlight preference while gating its child controls");
        focus.IsChecked=true;await Wait(()=>first.Motion.FixedPoint);
        movement.IsChecked=true;movementStrength.Value=67;
        await Wait(()=>first.Motion.SmoothMovement && first.Motion.MovementStrength==67);
        movementRate.Value=175;
        await Wait(()=>first.Motion.MovementRate==175);
        Check(movementRate.IsEnabled && turnRate.Value==100 && smoothRate.Value==100,
            "movement rate publishes independently without editing turn or zoom speed");
        Check(!first.Motion.Cinematic && !first.Motion.Breathing && !first.Zoom.Enabled && movementStrength.IsEnabled,
            "movement starts independently and publishes its per-account strength");
        movement.IsChecked=false;await Wait(()=>!first.Motion.SmoothMovement);
        Check(!movementStrength.IsEnabled && movementStrength.Value==67,"movement disables independently while retaining its preferred strength");
        Check(!movementRate.IsEnabled && movementRate.Value==175,"movement rate is retained and gated when movement stops");
        movement.IsChecked=true;await Wait(()=>first.Motion.SmoothMovement);
        cinematic.IsChecked=true; turnStrength.Value=68;
        await Wait(()=>first.Motion.Cinematic && first.Motion.Smoothness==68);
        turnRate.Value=65;
        await Wait(()=>first.Motion.CinematicRate==65);
        Check(turnRate.IsEnabled && first.Motion.MovementRate==175,"turning has its own slower rate alongside faster movement");
        Check(!first.Motion.Breathing && !first.Zoom.Enabled && !first.RecordingEnabled && !first.WideAngleEnabled,
            "cinematic controls reach the account independently of breathing, zoom and recording");
        breathing.IsChecked=true;breathStrength.Value=42;breathRate.Value=18;
        await Wait(()=>first.Motion.Breathing && first.Motion.BreathStrength==42 && first.Motion.BreathsPerMinute==18);
        Check(turnStrength.IsEnabled && breathStrength.IsEnabled && breathRate.IsEnabled
            && ((TextBlock)motion.FindName("BreathRateText")).Text=="18 次/分","breathing rhythm and amplitude publish alongside cinematic turning");
        cinematic.IsChecked=false;await Wait(()=>!first.Motion.Cinematic);
        Check(first.Motion.Breathing && !turnStrength.IsEnabled && breathStrength.IsEnabled,"breathing can remain active independently of cinematic damping");
        Check(!turnRate.IsEnabled && turnRate.Value==65,"turn rate remains preferred while breathing continues alone");
        cinematic.IsChecked=true; await Wait(()=>first.Motion.Cinematic);
        breathing.IsChecked=false;await Wait(()=>!first.Motion.Breathing);
        Check(first.Motion.Cinematic && !breathStrength.IsEnabled && breathStrength.Value==42 && breathRate.Value==18,
            "breathing disables independently while preserving its session preferences");
        breathing.IsChecked=true;await Wait(()=>first.Motion.Breathing);
        Check(smoothZoom.IsEnabled && !smoothStrength.IsEnabled, "injection unlocks smooth zoom without silently enabling it");
        smoothZoom.IsChecked = true; smoothStrength.Value = 73;
        await Wait(() => first.Zoom.Enabled && first.Zoom.Strength == 73);
        smoothRate.Value=220;
        await Wait(()=>first.Zoom.Rate==220);
        Check(smoothRate.IsEnabled && first.Motion.CinematicRate==65 && first.Motion.MovementRate==175,
            "zoom rate reaches its worker while keeping movement and turn rates independent");
        Check(!first.WideAngleEnabled && !first.DroneEnabled && !first.RecordingEnabled,
            "smooth zoom reaches the controller without enabling other features");
        smoothZoom.IsChecked = false; await Wait(() => !first.Zoom.Enabled);
        Check(!smoothStrength.IsEnabled && smoothStrength.Value == 73, "smooth zoom disables independently and retains its strength");
        Check(!smoothRate.IsEnabled && smoothRate.Value==220,"zoom rate remains preferred and gated when zoom stops");
        smoothZoom.IsChecked = true; await Wait(() => first.Zoom.Enabled);
        turnStrength.Value=100;breathStrength.Value=100;smoothStrength.Value=100;
        await Wait(()=>first.Motion.Smoothness==100 && first.Motion.BreathStrength==100 && first.Zoom.Strength==100);
        Check(((TextBlock)motion.FindName("CinematicStrengthText")).Text=="100%"
            && ((TextBlock)motion.FindName("BreathStrengthText")).Text=="100%"
            && ((TextBlock)motion.FindName("SmoothZoomStrengthText")).Text=="100%" && first.Motion.SmoothMovement,
            "normalized maximal strengths reach the controller together without disabling movement");
        turnStrength.Value=68;breathStrength.Value=42;smoothStrength.Value=73;
        await Wait(()=>first.Motion.Smoothness==68 && first.Motion.BreathStrength==42 && first.Zoom.Strength==73);
        gameFpsSwitch.IsChecked = true; await Wait(() => first.RecordingEnabled);
        Check(!first.WideAngleEnabled && !first.DroneEnabled && first.Aspect == CameraAspect.Native,
            "native recording alone leaves wide angle, drone and aspect independent");
        foreach (int i in Enumerable.Range(0, 7))
        {
            gameFps.SelectedIndex = i; await Wait(() => first.RecordingFps == CameraRecordingRates.Values[i]);
        }
        Check(first.RecordingFps == 240, "every recording FPS choice reaches the production controller contract");
        Check(durationSwitch.IsEnabled && !durationPicker.IsEnabled && !first.RecordingExtended,
            "recording duration is a gated child rather than enabled with the parent");
        durationSwitch.IsChecked = true; await Wait(() => first.RecordingExtended);
        foreach(int index in Enumerable.Range(0,5))
        {
            durationPicker.SelectedIndex=index;
            await Wait(() => first.RecordingHours==CameraRecordingDurations.Hours[index]);
        }
        Check(first.RecordingHours==12 && durationPicker.IsEnabled,"all five duration choices reach the native contract");
        gameFpsSwitch.IsChecked=false;await Wait(()=>!first.RecordingEnabled && !first.GameFpsEnabled && !first.RecordingExtended);
        Check(!durationPicker.IsEnabled && first.RecordingHours==12,"turning off FPS also suspends the duration extension");
        gameFpsSwitch.IsChecked=true;await Wait(()=>first.RecordingExtended && first.RecordingEnabled && first.GameFpsEnabled);
        durationSwitch.IsChecked = false; await Wait(() => !first.RecordingExtended);
        Check(!durationPicker.IsEnabled && camera.RecordingDuration.Hours==12,"disabling extension retains its preferred duration");
        Render(window,"motion-enabled-light");
        ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(100); Render(window,"motion-enabled-dark");
        ThemeSettings.Set(ThemeChoice.Light);
        window.Width=window.MinWidth; window.Height=window.MinHeight; await Task.Delay(150); window.UpdateLayout();
        var motionViewport=(ScrollViewer)motion.FindName("MotionFeatureScroll");
        Check(!All<Wpf.Ui.Controls.NavigationViewContentPresenter>(navigation).Single().IsDynamicScrollViewerEnabled
            && motionViewport.ViewportHeight>0 && motionViewport.ActualHeight<=navigation.ActualHeight,
            "motion page owns a constrained viewport at minimum window size");
        int recordingChoice=gameFps.SelectedIndex;
        Wheel(gameFps,-120); window.UpdateLayout();
        Check(gameFps.SelectedIndex==recordingChoice,"motion page wheel does not change the recording FPS choice");
        Wheel(focusMode,-120);window.UpdateLayout();
        Check(focusMode.SelectedIndex==1,"motion page scrolling cannot accidentally change the focus behavior");
        Render(window,"motion-small-light");
        window.Width=1080; window.Height=860;
        navigation.Navigate(typeof(CameraPage)); await Task.Delay(250);
        Check(first.RecordingEnabled && gameFpsSwitch.IsChecked==true && !first.Disposed,
            "leaving motion page keeps native recording enhancement running");
        Check(first.Motion.Cinematic && first.Motion.Breathing,"leaving motion page keeps both effects in the existing account session");
        Check(first.Motion.SmoothMovement && first.Motion.MovementStrength==67,"movement continues after leaving its page");
        Check(first.Motion.FixedPoint && first.Motion.FocusDistance==12.5f && first.Motion.HighlightTarget,"fixed-point request and target highlight survive navigation");
        Check(first.Motion.FocusMode==CameraFocusMode.Soft,"soft-follow preference survives navigation without ending camera control");
        gameFpsSwitch.IsChecked=true; await Wait(()=>first.GameFpsEnabled);
        Check(first.RecordingEnabled && first.GameFps==240,"game and recording share one target");
        aspect.SelectedIndex = 1; await Wait(() => first.Aspect == CameraAspect.Square);
        Check(!first.WideAngleEnabled && !first.DroneEnabled, "aspect alone does not enable wide angle or drone");
        wide.IsChecked = true; await Wait(() => first.WideAngleEnabled);
        Check(!first.DroneEnabled, "wide angle alone leaves native drone availability unchanged");
        first.Ownership=CameraDroneOwnership.NotOwned; await Wait(()=>camera.DroneOwnership==CameraDroneOwnership.NotOwned); camera.EnableHiddenDrone(); await Wait(() => first.DroneEnabled);
        Check(droneDetach.IsEnabled && droneDetach.IsChecked==false,"drone enables the default-off detach child");
        droneDetach.IsChecked=true; await Wait(()=>first.DroneDetached);
        var motionBeforeLock=first.Motion;var zoomBeforeLock=first.Zoom;
        droneDetach.IsChecked=false;await Wait(()=>!first.DroneDetached);
        Check(first.Motion==motionBeforeLock && first.Zoom==zoomBeforeLock,
            "unlocking drone retains all armed motion settings and captured target revision");
        droneDetach.IsChecked=true;await Wait(()=>first.DroneDetached);
        Check(first.Motion==motionBeforeLock && first.Zoom==zoomBeforeLock,
            "repeated drone locking does not require re-enabling motion features");
        Check(first.WideAngleEnabled, "enabling drone preserves an already enabled wide angle");
        wide.IsChecked = false; await Wait(() => !first.WideAngleEnabled);
        Check(first.DroneEnabled, "disabling wide angle keeps drone enabled");
        wide.IsChecked = true; await Wait(() => first.WideAngleEnabled);
        Check(!first.Disposed && toggle.IsChecked == true, "drone request reaches the existing account controller");
        first.InCamera = true; await Wait(() => status.Text == "ready");
        Check(first.InCamera, "native camera readiness reaches the page");
        navigation.Navigate(typeof(DisplayPage)); await Task.Delay(250);
        navigation.Navigate(typeof(CameraFilterPage)); await Task.Delay(80);
        ((Button)filters.FindName("GuidesOptionsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        camera.Select(other);
        Check(!filterPopup.IsOpen && !guidesSwitch.IsChecked.GetValueOrDefault() && guides.SelectedIndex==0,
            "switching account closes filter settings and shows independently disabled composition guides");
        navigation.Navigate(typeof(DisplayPage)); await Task.Delay(80);
        Check(focusMode.SelectedIndex==0 && !focusMode.IsEnabled && first.Motion.FocusMode==CameraFocusMode.Soft,
            "another account defaults to strict without altering the hidden account soft-follow request");
        Check(focusSeeThrough.IsChecked==false && !focusSeeThrough.IsEnabled && first.Motion.TargetSeeThrough,
            "another account has its own off see-through preference while the hidden account retains its choice");
        Check(focus.IsChecked==false && !focus.IsEnabled && focusDistance.Value==50 && first.Motion.FixedPoint
            && focusHighlight.IsChecked==false && !focusHighlight.IsEnabled && first.Motion.HighlightTarget,
            "fixed-point settings remain bound to their account when another account is selected");
        Check(movement.IsChecked==false && !movement.IsEnabled && movementStrength.Value==50 && first.Motion.SmoothMovement,
            "another account shows neutral movement settings while original-account smoothing continues");
        Check(cinematic.IsChecked==false && breathing.IsChecked==false && !cinematic.IsEnabled && !breathing.IsEnabled
            && turnStrength.Value==50 && breathStrength.Value==25 && breathRate.Value==14 && first.Motion.Active,
            "switching accounts shows independent neutral motion controls without stopping the hidden account");
        Check(!smoothZoom.IsEnabled && smoothZoom.IsChecked == false && smoothStrength.Value == 50 && first.Zoom.Enabled,
            "new account starts with neutral smooth zoom while the hidden account continues running");
        Check(new[]{smoothRate,turnRate,movementRate}.All(s=>s.Value==100 && !s.IsEnabled)
            && first.Zoom.Rate==220 && first.Motion.CinematicRate==65 && first.Motion.MovementRate==175,
            "fresh accounts have neutral response rates while hidden account controls retain their rates");
        Check(toggle.IsChecked == false, "second account starts with independent off state");
        Check(!camera.HiddenDroneRequested && !camera.GameFrameRate.CanEdit, "second account starts with independent drone off state");
        Check(droneDetach.IsChecked==false && !droneDetach.IsEnabled,"another account starts with drone detach disabled");
        Check(wide.IsChecked == false && !wide.IsEnabled, "second account starts with independent wide angle off state");
        Check(aspect.SelectedIndex == 0 && !aspect.IsEnabled, "another account starts with native aspect");
        Check(gameFpsSwitch.IsChecked == false && !gameFpsSwitch.IsEnabled && gameFps.SelectedIndex == 3,
            "another account starts with its own recording off and 120 FPS preference");
        Check(gameFpsSwitch.IsChecked==false && !gameFpsSwitch.IsEnabled && gameFps.SelectedIndex==3,
            "new account has its own game FPS disabled with default target");
        Check(filterPicker.SelectedIndex==0 && !filterPicker.IsEnabled && !strength.IsEnabled && strength.Value==65,
            "new accounts have independent no-filter and default-strength settings");
        Check(qualitySwitch.IsChecked==false && qualitySwitch.IsEnabled && firstRepair.Enabled && firstRepair.Strength==.5,"AI watcher remains bound to hidden account and defaults off for new accounts");
        Check(!camera.ReShadeSettings.Enabled && camera.ReShadeSettings.PresetIndex==0,"new account ReShade starts off with independent preset");
        Check(proSwitch.IsChecked==false && !proSwitch.IsEnabled && temperature.Value==6500 && first.Professional==savedProfessional
            && hue.Value == 0 && hslSaturation.Value == 0 && hslLightness.Value == 0,
            "professional settings remain active for hidden account while a new account shows neutral HSL");
        Check(ReferenceEquals(display,(await VisiblePage<DisplayPage>(window))) && first.GameFpsEnabled,
            "account switch on display page preserves the previous account's active FPS");
        await Task.Delay(180);
        Check(toggle.IsChecked == false && status.Text.Contains("未注入"), "previous-account background results cannot overwrite selected account");
        toggle.IsChecked = true; second.InCamera = true; await Wait(() => status.Text == "ready");
        Check(!second.DroneEnabled && first.DroneEnabled, "drone remains enabled only for its original account after switching");
        camera.SetPhotoAspectEnabled(true); camera.SetPhotoFilterEnabled(true); camera.SetGuidesEnabled(true);
        await Wait(()=>second.Aspect==CameraAspect.Square && second.Filter==CameraFilter.OldMovie && second.Professional.Guides==CameraGuides.Thirds);
        Check(!second.Professional.Enabled && first.Professional==savedProfessional,
            "fresh account feature buttons use independent defaults without enabling grading or changing hidden account");
        camera.SetPhotoAspect(CameraAspect.NineSixteen); camera.SetPhotoFilter(CameraFilter.Clear); camera.SetGuides(CameraGuides.Cross);
        camera.SetPhotoAspectEnabled(false); camera.SetPhotoFilterEnabled(false); camera.SetGuidesEnabled(false);
        camera.SetPhotoAspectEnabled(true); camera.SetPhotoFilterEnabled(true); camera.SetGuidesEnabled(true);
        await Wait(()=>second.Aspect==CameraAspect.NineSixteen && second.Filter==CameraFilter.Clear && second.Professional.Guides==CameraGuides.Cross);
        Check(first.Aspect==CameraAspect.Square && first.Filter==CameraFilter.OldMovie && first.Professional==savedProfessional,
            "remembered aspect filter and guide choices remain bound to each account");
        camera.SetPhotoAspectEnabled(false); camera.SetPhotoFilterEnabled(false); camera.SetGuidesEnabled(false);
        await Wait(()=>second.Aspect==CameraAspect.Native && second.Filter==CameraFilter.None && second.Professional.Guides==CameraGuides.None);
        camera.Select(target);
        Check(focusMode.SelectedIndex==1 && focusMode.IsEnabled && first.Motion.FocusMode==CameraFocusMode.Soft
            && second.Motion.FocusMode==CameraFocusMode.Strict,"returning to the original account restores its independent focus mode");
        Check(focusSeeThrough.IsChecked==true && focusSeeThrough.IsEnabled && first.Motion.TargetSeeThrough,
            "returning to account restores independent world marker occlusion preference");
        Check(focus.IsChecked==true && focusDistance.Value==12.5 && first.Motion.FixedPoint && !second.Motion.FixedPoint
            && focusHighlight.IsChecked==true && focusHighlight.IsEnabled && first.Motion.HighlightTarget && !second.Motion.HighlightTarget,
            "switching back restores the original account's fixed-point request");
        Check(movement.IsChecked==true && movementStrength.Value==67 && first.Motion.SmoothMovement && !second.Motion.SmoothMovement,
            "returning to an account restores its movement switch and strength without affecting the other account");
        Check(cinematic.IsChecked==true && breathing.IsChecked==true && turnStrength.Value==68 && breathStrength.Value==42
            && breathRate.Value==18 && first.Motion.Active && !second.Motion.Active,"returning to an account restores both motion preferences without leaking to another account");
        Check(smoothZoom.IsChecked == true && smoothStrength.Value == 73 && first.Zoom.Enabled && !second.Zoom.Enabled,
            "smooth zoom survives tab and account switches with per-account ownership");
        Check(smoothRate.Value==220 && turnRate.Value==65 && movementRate.Value==175
            && new[]{smoothRate,turnRate,movementRate}.All(s=>s.IsEnabled),
            "returning to an account restores its three independent response rates");
        Check(camera.HiddenDroneRequested, "returning to an account preserves its drone switch");
        Check(droneDetach.IsChecked==true && first.DroneDetached,"returning to an account retains its independent drone detach");
        Check(wide.IsChecked == true && first.WideAngleEnabled && !second.WideAngleEnabled, "wide angle remains isolated and survives account switching");
        Check(aspect.SelectedIndex == 1 && first.Aspect == CameraAspect.Square && second.Aspect == CameraAspect.Native,
            "aspect survives switching and stays bound to its original account");
        Check(gameFpsSwitch.IsChecked == true && gameFps.SelectedIndex == 6 && first.RecordingEnabled && !second.RecordingEnabled,
            "recording switch and FPS survive account switching without affecting the other process");
        Check(gameFpsSwitch.IsChecked==true && gameFps.SelectedIndex==6 && first.GameFpsEnabled && !second.GameFpsEnabled,
            "game FPS keeps separate account ownership and preference while hidden");
        Check(filterPicker.SelectedIndex==1 && strength.Value==83 && first.Filter==CameraFilter.OldMovie
            && second.Filter==CameraFilter.None,"filter and strength survive account switching without leaking to another account");
        navigation.Navigate(typeof(CameraFilterPage)); await Task.Delay(250);
        Check(qualitySwitch.IsChecked==true && repairStrength.Value==.5 && !second.Quality.Enabled,"AI watcher and repair strength survive account switching independently");
        Check(camera.ReShadeSettings.PresetIndex==1 && Math.Abs(camera.ReShadeSettings.Sharpen-.6)<.001,"ReShade preset and parameters survive account switching");
        Check(proSwitch.IsChecked==false && temperature.Value==8200 && first.Professional==savedProfessional && !second.Professional.Enabled
            && hue.Value == -35 && hslSaturation.Value == 25 && hslLightness.Value == 10,
            "professional settings and HSL controls survive navigation and remain isolated per account");
        Check(ReferenceEquals(filters,(await VisiblePage<CameraFilterPage>(window))),"filter navigation reuses the same page instance");
        ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(100); Render(window,"display-dark");
        ThemeSettings.Set(ThemeChoice.Light);
        navigation.Navigate(typeof(CameraPage)); await Task.Delay(250);
        gameFpsSwitch.IsChecked = false; await Wait(() => !first.RecordingEnabled);
        Check(first.WideAngleEnabled && first.DroneEnabled && first.Aspect == CameraAspect.Square,
            "disabling recording preserves all other camera features");
        Check(!first.GameFpsEnabled,"disabling FPS restores both game and recording");
        gameFpsSwitch.IsChecked = true; await Wait(() => first.RecordingEnabled);
        droneDetach.IsChecked=false; await Wait(()=>!first.DroneDetached);
        Check(first.DroneEnabled && camera.HiddenDroneRequested,"unlocking the drone retains the session's hidden entry");
        Check(first.WideAngleEnabled && toggle.IsChecked==true && !first.Disposed,"drone unlock preserves wide angle and the running injection");
        camera.EnableHiddenDrone(); await Wait(()=>first.DroneEnabled);
        first.InCamera = false; await Wait(() => status.Text == "waiting");
        Check(toggle.IsChecked == true, "leaving camera keeps injection enabled for the next viewfinder session");
        first.InCamera = true; await Wait(() => status.Text == "ready");
        Check(first.Injected, "reentering native camera needs no repeated setup");
        droneDetach.IsChecked = true; await Wait(() => first.DroneDetached);
        navigation.Navigate(typeof(CameraPage)); await Task.Delay(50);
        Check(ReferenceEquals(camera, (await VisiblePage<CameraPage>(window))), "navigation reuses the camera workspace");
        first.FailRestore = true;
        toggle.IsChecked = false; await Wait(() => status.Text.Contains("恢复失败") && toggle.IsEnabled);
        Check(toggle.IsChecked == true && !leases[0].Disposed, "failed restoration retains controller and UI-thread lease for retry");
        Check(camera.HiddenDroneRequested, "failed close retains the drone request until restoration succeeds");
        Check(droneDetach.IsChecked == true && !droneDetach.IsEnabled,"failed close retains hover request and gates changes until cleanup retry");
        Check(wide.IsChecked == true, "failed close retains the wide angle request until restoration succeeds");
        Check(aspect.SelectedIndex == 1, "failed close retains aspect for cleanup retry");
        Check(gameFpsSwitch.IsChecked == true && gameFps.SelectedIndex == 6,
            "failed restore retains native recording request and selected FPS");
        Check(gameFpsSwitch.IsChecked==true && gameFps.SelectedIndex==6,"failed restoration retains independent game FPS request");
        Check(smoothZoom.IsChecked == true && !smoothZoom.IsEnabled && smoothStrength.Value == 73,
            "failed restore keeps smooth zoom settings and gates further edits until retry");
        Check(smoothRate.Value==220 && turnRate.Value==65 && movementRate.Value==175
            && new[]{smoothRate,turnRate,movementRate}.All(s=>!s.IsEnabled),
            "failed restoration retains response rates and gates edits until recovery");
        Check(cinematic.IsChecked==true && breathing.IsChecked==true && !cinematic.IsEnabled && !breathRate.IsEnabled
            && turnStrength.Value==68 && breathStrength.Value==42,"failed restore retains cinematic and breathing requests until retry succeeds");
        Check(movement.IsChecked==true && !movement.IsEnabled && movementStrength.Value==67 && first.Motion.SmoothMovement,
            "failed restoration retains movement configuration and resources for retry");
        Check(focus.IsChecked==true && !focus.IsEnabled && !focusRetarget.IsEnabled && first.Motion.FixedPoint
            && focusHighlight.IsChecked==true && !focusHighlight.IsEnabled && first.Motion.HighlightTarget,
            "failed restoration retains fixed-point settings and gates new captures for retry");
        Check(focusMode.SelectedIndex==1 && !focusMode.IsEnabled && first.Motion.FocusMode==CameraFocusMode.Soft,
            "restore failure retains soft-follow mode and gates changes until retry");
        Check(focusSeeThrough.IsChecked==true && !focusSeeThrough.IsEnabled && first.Motion.TargetSeeThrough,
            "failed restoration retains and gates marker visibility preference for cleanup retry");
        Check(filterPicker.SelectedIndex==1 && strength.Value==83 && !filterPicker.IsEnabled,
            "failed restoration retains filter request and disables further changes");
        Check(qualitySwitch.IsChecked==true && qualitySwitch.IsEnabled && firstRepair.Strength==.5,"native restoration failure retains independent AI watcher and parameters");
        Check(proSwitch.IsChecked==false && !proSwitch.IsEnabled && camera.Professional==savedProfessional, "failed restoration retains professional snapshot for retry");
        first.FailRestore = false; toggle.IsChecked = false;
        await Wait(() => first.Disposed && leases[0].Disposed);
        Check(toggle.IsChecked == false, "turning off restores and releases only the selected account");
        Check(movement.IsChecked==false && !movement.IsEnabled && movementStrength.Value==50 && !first.Motion.SmoothMovement,
            "successful cleanup resets movement only after restoring native control");
        Check(focus.IsChecked==false && focusDistance.Value==50 && !focusRetarget.IsEnabled && !first.Motion.FixedPoint
            && focusHighlight.IsChecked==false && !focusHighlight.IsEnabled && !first.Motion.HighlightTarget,
            "successful cleanup clears fixed-point capture and distance");
        Check(focusMode.SelectedIndex==0 && !focusMode.IsEnabled && first.Motion.FocusMode==CameraFocusMode.Strict,
            "successful cleanup returns focus behavior to the strict default only after restoration");
        Check(focusSeeThrough.IsChecked==false && !focusSeeThrough.IsEnabled && !first.Motion.TargetSeeThrough,
            "successful restoration clears marker see-through only after native control is restored");
        Check(cinematic.IsChecked==false && breathing.IsChecked==false && !cinematic.IsEnabled && !breathing.IsEnabled
            && turnStrength.Value==50 && breathStrength.Value==25 && breathRate.Value==14 && !first.Motion.Active,
            "successful close clears motion effects only after restoration completes");
        Check(smoothZoom.IsChecked == false && !smoothZoom.IsEnabled && smoothStrength.Value == 50 && !first.Zoom.Enabled,
            "successful cleanup resets smoothing and releases its session settings");
        Check(new[]{smoothRate,turnRate,movementRate}.All(s=>s.Value==100 && !s.IsEnabled),
            "successful restoration resets all response rates to their neutral defaults");
        Check(!camera.HiddenDroneRequested && !camera.GameFrameRate.CanEdit && !first.DroneEnabled, "successful injection close resets drone and disables its control");
        Check(droneDetach.IsChecked == false && !droneDetach.IsEnabled && !first.DroneDetached,"successful close clears hover only after restoration completes");
        Check(wide.IsChecked == false && !wide.IsEnabled && !first.WideAngleEnabled, "successful injection close resets wide angle and disables its control");
        Check(aspect.SelectedIndex == 0 && !aspect.IsEnabled, "successful close resets aspect to native");
        Check(gameFpsSwitch.IsChecked == false && !gameFpsSwitch.IsEnabled && !first.RecordingEnabled
            && gameFps.SelectedIndex == 6, "successful close resets recording toggle and retains account FPS preference");
        Check(gameFpsSwitch.IsChecked==false && !gameFpsSwitch.IsEnabled && !first.GameFpsEnabled && gameFps.SelectedIndex==6,
            "successful close resets independent game FPS while retaining target preference");
        Check(filterPicker.SelectedIndex==0 && !strength.IsEnabled && strength.Value==83 && first.Filter==CameraFilter.None,
            "successful close clears filter while preserving account strength preference");
        Check(qualitySwitch.IsChecked==true && repairStrength.IsEnabled && firstRepair.Enabled && camera.PhotoQuality==CameraPhotoQuality.Default,"closing native injection preserves independent AI watcher");
        Check(proSwitch.IsChecked==false && !proControls.IsEnabled && camera.Professional==CameraProfessional.Default, "successful restoration resets professional settings");
        camera.Select(other); ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(100); Render(window, "camera-dark");
        second.FailRestore = true; window.Close();
        await Wait(() => window.IsEnabled);
        Check(window.IsVisible && !leases[1].Disposed, "window remains open with retained resources when close restoration fails");
        second.FailRestore = false; window.Close(); await Wait(() => !window.IsVisible);
        Check(second.Disposed && leases[1].Disposed, "retrying close restores every account and releases its lease");
        var pendingWindow = new MainWindow(preview: true); pendingWindow.Show(); await Task.Delay(100);
        var pendingCamera = (await VisiblePage<CameraPage>(pendingWindow));
        var pending = new FakeCamera { BlockInjection = true };
        var pendingLease = new FakeLease();
        pendingCamera.AcquireLease = _ => pendingLease;
        pendingCamera.CreateController = _ => pending;
        pendingCamera.Select(target);
        ((FeatureStateButton)pendingCamera.FindName("InjectionSwitch")).IsChecked = true;
        await Wait(() => pending.Started);
        Check(!pendingCamera.GameFrameRate.CanEdit
            && !((FeatureStateButton)pendingCamera.FindName("DroneDetachSwitch")).IsEnabled
            && !((FeatureStateButton)pendingCamera.FindName("WideAngleSwitch")).IsEnabled,
            "feature controls remain unavailable while injection is still pending");
        var pendingNavigation=(Wpf.Ui.Controls.NavigationView)pendingWindow.FindName("Navigation");
        pendingNavigation.Navigate(typeof(CameraMotionPage)); await Task.Delay(250);
        var pendingMotion=(await VisiblePage<CameraMotionPage>(pendingWindow));
        Check(!((FeatureStateButton)pendingMotion.FindName("FocusSwitch")).IsEnabled
            && !((Slider)pendingMotion.FindName("FocusDistanceSlider")).IsEnabled,
            "pending injection cannot start a fixed-point capture");
        Check(!((ComboBox)pendingMotion.FindName("FocusModePicker")).IsEnabled,
            "pending injection cannot change the focus behavior");
        Check(!((FeatureStateButton)pendingMotion.FindName("MovementSwitch")).IsEnabled,
            "pending injection cannot enable movement before controller installation completes");
        Check(!((FeatureStateButton)pendingMotion.FindName("CinematicSwitch")).IsEnabled
            && !((FeatureStateButton)pendingMotion.FindName("BreathingSwitch")).IsEnabled,
            "in-flight injection keeps cinematic and breathing unavailable across navigation");
        pendingNavigation.Navigate(typeof(DisplayPage)); await Task.Delay(250);
        var pendingDisplay=(await VisiblePage<DisplayPage>(pendingWindow));
        Check(!((FeatureStateButton)pendingDisplay.FindName("GameFpsSwitch")).IsEnabled
            && !((ComboBox)pendingDisplay.FindName("GameFpsPicker")).IsEnabled,
            "recording optimization on display waits for completed injection");
        Check(!((FeatureStateButton)pendingDisplay.FindName("GameFpsSwitch")).IsEnabled
            && !((ComboBox)pendingDisplay.FindName("GameFpsPicker")).IsEnabled,"game FPS waits for completed injection across pages");
        pendingNavigation.Navigate(typeof(CameraFilterPage)); await Task.Delay(250);
        var pendingFilters=(await VisiblePage<CameraFilterPage>(pendingWindow));
        Check(!((Wpf.Ui.Controls.ToggleSwitch)pendingFilters.FindName("ProfessionalSwitch")).IsEnabled
            && !((StackPanel)pendingFilters.FindName("ProfessionalControls")).IsEnabled, "professional controls wait for completed injection");
        Check(!((ComboBox)pendingFilters.FindName("FilterPicker")).IsEnabled && !((Slider)pendingFilters.FindName("StrengthSlider")).IsEnabled,
            "filter choice and strength remain gated until injection completes");
        pendingWindow.Close(); await Wait(() => !pendingWindow.IsVisible);
        Check(pending.Cancelled && pending.Disposed && pendingLease.Disposed, "closing cancels and waits for an in-flight injection before release");
    }
    private static void Wheel(UIElement source,int delta)
    {
        var preview=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta)
            {RoutedEvent=Mouse.PreviewMouseWheelEvent};
        source.RaiseEvent(preview);
        if(!preview.Handled) source.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta)
            {RoutedEvent=Mouse.MouseWheelEvent});
    }
    private static async Task Scrolling(MainWindow window,Wpf.Ui.Controls.NavigationView navigation,
        CameraPage camera,CameraFilterPage filters,ComboBox aspect,DisplayPage display,ComboBox gameFps)
    {
        window.Height=window.MinHeight; window.Width=window.MinWidth; await Task.Delay(250); window.UpdateLayout();
        window.UpdateLayout();
        var viewport=(ScrollViewer)camera.Content;
        Check(!All<Wpf.Ui.Controls.NavigationViewContentPresenter>(navigation).Single().IsDynamicScrollViewerEnabled
            && viewport.ViewportHeight>0 && viewport.ScrollableHeight>=0 && viewport.ActualHeight<=navigation.ActualHeight,
            "camera has one constrained page viewport instead of nested infinite-height scrolling");
        var text=All<TextBlock>(camera).First(t=>t.Text=="相机增强");
        Wheel(text,-120); window.UpdateLayout();
        Check(viewport.ScrollableHeight==0 || viewport.VerticalOffset>0,"wheel scrolls the camera page when its compact controls overflow");
        double offset=viewport.VerticalOffset;
        Wheel(text,120); window.UpdateLayout();
        Check(offset==0 || viewport.VerticalOffset<offset,"wheel up returns a scrollable camera page toward the top");
        viewport.ScrollToVerticalOffset(0); window.UpdateLayout();
        navigation.Navigate(typeof(CameraFilterPage)); await Task.Delay(250); window.UpdateLayout();
        viewport = (ScrollViewer)filters.Content; viewport.ScrollToTop(); window.UpdateLayout();
        Render(window,"filter-buttons-small-light");
        int selected=aspect.SelectedIndex;
        Wheel((UIElement)filters.FindName("AspectSwitch"),-120); window.UpdateLayout();
        Check(viewport.VerticalOffset>0 && aspect.SelectedIndex==selected,
            "wheel over the aspect tile scrolls page without changing settings");
        viewport.ScrollToBottom(); window.UpdateLayout();
        double bottom=viewport.VerticalOffset;
        Wheel((UIElement)viewport.Content,-120); window.UpdateLayout();
        Check(Math.Abs(viewport.VerticalOffset-bottom)<1,"wheel at page bottom stays within its boundary");
        Render(window,"camera-scrolled-light");
        viewport.ScrollToTop(); window.UpdateLayout();
        ((Button)filters.FindName("AspectOptionsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(100); window.UpdateLayout();
        double beforeDropdown=viewport.VerticalOffset;
        Wheel(aspect,-120); window.UpdateLayout();
        Check(aspect.SelectedIndex==selected && Math.Abs(viewport.VerticalOffset-beforeDropdown)<1,
            "closed selector in filter popup never changes selection or scrolls the background page");
        double previousMax=aspect.MaxDropDownHeight;
        aspect.MaxDropDownHeight=80; aspect.IsDropDownOpen=true; await Task.Delay(150); window.UpdateLayout();
        DependencyObject item=(ComboBoxItem)aspect.Items[0];
        while(item is not ScrollViewer && item!=null) item=VisualTreeHelper.GetParent(item);
        Check(item is ScrollViewer {ScrollableHeight:>0},"open dropdown has its own scrollable list");
        var dropdown=(ScrollViewer)item;
        Wheel(dropdown,-120); dropdown.UpdateLayout();
        Check(dropdown.VerticalOffset>0 && Math.Abs(viewport.VerticalOffset-beforeDropdown)<1,
            "open dropdown wheel scrolls its list while page stays still");
        aspect.IsDropDownOpen=false; aspect.MaxDropDownHeight=previousMax;
        ((System.Windows.Controls.Primitives.Popup)filters.FindName("FilterOptionsPopup")).IsOpen=false;
        viewport.ScrollToTop(); window.UpdateLayout();
        navigation.Navigate(typeof(DisplayPage)); await Task.Delay(250); window.UpdateLayout();
        var displayViewport=(ScrollViewer)display.Content;
        Check(!All<Wpf.Ui.Controls.NavigationViewContentPresenter>(navigation).Single().IsDynamicScrollViewerEnabled
            && displayViewport.ActualHeight<=navigation.ActualHeight && displayViewport.ViewportHeight>0,
            "display page also owns a constrained viewport at minimum window size");
        selected=gameFps.SelectedIndex;
        Wheel(gameFps,-120); window.UpdateLayout();
        Check(gameFps.SelectedIndex==selected,"display wheel does not change the selected FPS");
        Render(window,"display-small-light");
        navigation.Navigate(typeof(CameraPage)); await Task.Delay(250);
        window.Height=860; window.Width=1080; await Task.Delay(150);
    }
    private sealed class FakeLease : IDisposable
    {
        private readonly int _thread = Environment.CurrentManagedThreadId;
        internal bool Disposed;
        public void Dispose() { Check(Environment.CurrentManagedThreadId == _thread, "camera lease releases on original UI thread"); Disposed = true; }
    }
    private sealed class FakeCamera : ICameraSkatingController, ICameraCompatibilitySource, ICameraDronePoseController, ICameraIconHideController, ICameraController, ICameraFlightSpeed, ICameraRigController, ICameraRotationController, ICameraRouteController, ICameraRouteMarkerController, ICameraPlayerTrackingController, ICameraSpatialPreviewController, ICameraFocusTargetController, ICameraRouteVisualController, ICameraSubjectController, ICameraOrbitController
    {
        internal CameraOrbitProgress OrbitProgress=new();
        internal int OrbitStarts,OrbitStops,OrbitThread;
        public void StartOrbit(CameraOrbit settings,CameraRouteTarget target,bool player,bool soft,CancellationToken token){
            token.ThrowIfCancellationRequested();if(!InDrone||DroneDetached||target.Map!=Map)throw new InvalidDataException("fixture orbit unavailable");
            OrbitStarts++;OrbitThread=Environment.CurrentManagedThreadId;OrbitProgress=new(1,1,target.X,target.Y,target.Z);
        }
        public void StopOrbit(CancellationToken token){token.ThrowIfCancellationRequested();OrbitStops++;OrbitThread=Environment.CurrentManagedThreadId;OrbitProgress=new(2);}
        public CameraOrbitProgress ReadOrbit()=>OrbitProgress;
        internal CameraSubjectRequest SubjectRequest=new();
        public void SetSubject(CameraSubjectRequest request)=>SubjectRequest=request;
        public bool SubjectActive=>SubjectRequest.Enabled&&InCamera;
        public bool SubjectRejected=>false;
        public string SubjectNotice=>"fixture subject active";
        internal CameraRouteTarget ObservedFocus;
        public CameraRouteTarget ReadFocusTarget(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(!InDrone||!Motion.FixedPoint||ObservedFocus==null)throw new InvalidDataException("fixture focus unavailable");
            return Motion.FocusTarget??ObservedFocus;
        }
        internal int SpeedPercent;
        public void SetFlightSpeed(int percent)=>SpeedPercent=percent;
        internal int SpatialReads, SpatialReadThread;
        public CameraSpatialPose ReadSpatialPose(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();SpatialReads++;SpatialReadThread=Environment.CurrentManagedThreadId;
            if(!InDrone)throw new InvalidDataException("fixture drone unavailable");
            return new(Map,Pose.X,Pose.Y,Pose.Z,Pose.ForwardX,Pose.ForwardY,Pose.ForwardZ);
        }
        internal ScenePlayerSnapshot ScenePlayers=ScenePlayerSnapshot.Unavailable("fixture not fetched");
        internal CameraPlayerTrackRequest PlayerRequest=new();
        internal int PlayerReadThread,PlayerReads;
        public ScenePlayerSnapshot ReadScenePlayers(CancellationToken token){token.ThrowIfCancellationRequested();PlayerReadThread=Environment.CurrentManagedThreadId;PlayerReads++;return ScenePlayers;}
        public void SetPlayerTracking(CameraPlayerTrackRequest request)=>PlayerRequest=request;
        public string PlayerTrackingNotice=>"fixture player tracking";
        public bool PlayerTrackingActive=>PlayerRequest.Owner!=CameraPlayerTrackOwner.None&&InDrone&&!DroneDetached;
        internal CameraRouteTarget MarkerTarget;
        internal bool MarkerSeeThrough;
        public void SetRouteMarker(CameraRouteTarget target,bool seeThrough){MarkerTarget=target;MarkerSeeThrough=seeThrough;}
        internal CameraRoute VisualRoute; internal bool VisualPath, VisualCameras; public void SetRouteVisuals(CameraRoute route, bool path, bool cameras) { VisualRoute=route; VisualPath=path; VisualCameras=cameras; }
        internal CameraRoute LastRoute;
        internal CameraRouteProgress RouteProgress=new();
        internal int RouteThread,RouteStarts,RouteStops;
        internal bool RotationAtStart;
        public void StartRoute(CameraRoute route,CancellationToken token)
        {
            RigReady(token);route.Validate(true);if(route.Points[0].Map!=Map)throw new InvalidDataException("fixture map mismatch");
            RotationAtStart=Rotation.Enabled;LastRoute=route;RouteStarts++;RouteThread=Environment.CurrentManagedThreadId;RouteProgress=new(1,0,0,1);
        }
        public void RouteCommand(int command,CancellationToken token)
        {
            RigReady(token);RouteThread=Environment.CurrentManagedThreadId;
            RouteProgress=RouteProgress with{Status=command==2?2:command==3?1:5};if(command==4)RouteStops++;
        }
        public CameraRouteProgress ReadRoute()=>RouteProgress;
        internal CameraRotation Rotation=CameraRotation.Default;
        public void SetRotation(CameraRotation settings) => Rotation=settings;
        internal volatile bool InCamera, InDrone, Injected, Disposed, FailRestore, BlockInjection, Started, Cancelled, DroneEnabled, DroneDetached, WideAngleEnabled;
        internal volatile CameraAspect Aspect;
        internal volatile bool RecordingEnabled, GameFpsEnabled;
        public CompatibilityReport Compatibility { get; set; }
        internal volatile bool SuppressFeatureConfirmation, FailInjection;
        internal bool DronePoseRepair;
        internal bool IconHideRepair;
        public void SetIconHideRepair(bool enabled) => IconHideRepair = enabled;
        internal volatile bool SkatingRequested, SkatingConfirmed, SkatingHeadingRequested, SkatingUprightRequested;
        public void SetSkatingUpright(bool enabled) => SkatingUprightRequested = enabled;
        public bool SkatingUprightActive => SkatingActive && SkatingUprightRequested;
        public void SetSkatingHeadingLock(bool enabled) => SkatingHeadingRequested = enabled;
        public bool SkatingHeadingActive => SkatingActive && SkatingHeadingRequested;
        public void SetSkatingOptimization(bool enabled) => SkatingRequested = enabled;
        public bool SkatingActive => SkatingRequested && SkatingConfirmed;
        public string SkatingNotice => SkatingActive ? "fixture skating active" : "fixture waiting for emote";
        public void SetDronePoseRepair(bool enabled) => DronePoseRepair = enabled;
        internal volatile CameraDroneOwnership Ownership=CameraDroneOwnership.Owned;
        internal volatile int RecordingFps, GameFps;
        internal volatile CameraFilter Filter;
        internal CameraProfessional Professional = CameraProfessional.Default;
        internal CameraPhotoQuality Quality = CameraPhotoQuality.Default;
        internal CameraZoom Zoom = CameraZoom.Default;
        internal CameraMotion Motion = CameraMotion.Default;
        internal volatile int FilterStrength;
        internal volatile bool BlockRig, RigStarted, RigCancelled, FailRig;
        internal int RigThread, Captures, Switches, Resets;
        internal bool RotationAtCapture;
        internal string Map = "CandleSpace";
        internal CameraRigPose Pose = new(12,34,56,0,0,1,0,.4f,.3f,.8f,.9f);
        private void RigReady(CancellationToken token)
        {
            RigStarted = true; RigThread = Environment.CurrentManagedThreadId;
            while (BlockRig && !token.IsCancellationRequested) token.WaitHandle.WaitOne(5);
            RigCancelled = token.IsCancellationRequested; token.ThrowIfCancellationRequested();
            if (FailRig || !InDrone || DroneDetached) throw new InvalidDataException("fixture drone unavailable");
        }
        public CameraRigCapture CaptureRig(CancellationToken token) { RigReady(token); RotationAtCapture=Rotation.Enabled; Captures++; return new(Map,Pose); }
        public void SwitchRig(CameraRigCapture capture,CancellationToken token)
        { RigReady(token); if(capture.Map!=Map) throw new InvalidDataException("fixture map changed"); Switches++; Pose=capture.Pose; }
        public void ResetRig(CancellationToken token) { RigReady(token); Resets++; }
        public void Inject(CancellationToken token)
        {
            Started = true;
            while(BlockInjection && !token.IsCancellationRequested) token.WaitHandle.WaitOne(5);
            Cancelled = token.IsCancellationRequested; token.ThrowIfCancellationRequested();
            Compatibility?.RequirePassed();
            if (FailInjection) throw new IOException("fixture injection rejected");
            Injected = true;
        }
        public volatile bool RecordingExtended; public volatile int RecordingHours;
        public CameraStatus Update(bool enableWideAngle = false, bool enableDrone = false, CameraAspect aspect = CameraAspect.Native,
            bool enableRecording = false, int recordingFps = CameraRecordingRates.Default,
            bool enableGameFps = false, int gameFps = CameraRecordingRates.Default,
            CameraFilter filter = CameraFilter.None, int filterStrength = CameraFilters.DefaultStrength, bool detachDrone = false, CameraProfessional professional = null, CameraPhotoQuality quality = null, CameraZoom zoomSettings = null, CameraMotion motionSettings = null, bool extendRecording = false, int recordingHours = CameraRecordingDurations.DefaultHours)
        { RecordingExtended = extendRecording; RecordingHours = recordingHours; if(OrbitProgress.Active&&(!InDrone||detachDrone||Map!="CandleSpace"))OrbitProgress=new(3);Motion = motionSettings ?? CameraMotion.Default; Zoom = zoomSettings ?? CameraZoom.Default; Quality = quality ?? CameraPhotoQuality.Default; Professional = professional ?? CameraProfessional.Default; WideAngleEnabled = enableWideAngle; DroneEnabled = enableDrone; DroneDetached=detachDrone; Aspect = aspect; RecordingEnabled = enableRecording;
            RecordingFps = recordingFps; GameFpsEnabled = enableGameFps; GameFps = gameFps; Filter=filter; FilterStrength=filterStrength; return new(true, InCamera, InCamera ? "ready" : "waiting", InDrone:InDrone,
                Features: SuppressFeatureConfirmation ? default : new(enableWideAngle && InCamera, enableDrone, detachDrone && InDrone, Rotation.Enabled, Rotation.Enabled && Rotation.Smooth, DronePoseRepair && InDrone, IconHideRepair, Motion.Follow && Motion.FollowActor!=null && InDrone && !DroneDetached), DroneOwnership:Ownership,
                Focus:Motion.FixedPoint&&ObservedFocus!=null?CameraFocusStatus.Active:CameraFocusStatus.Off); }
        public void Dispose() { if(FailRestore) throw new IOException("fixture restore failure"); Zoom = CameraZoom.Default; Motion = CameraMotion.Default; SkatingUprightRequested = SkatingHeadingRequested = SkatingRequested = IconHideRepair = DronePoseRepair = DroneEnabled = DroneDetached = WideAngleEnabled = RecordingEnabled = GameFpsEnabled = false; Filter=CameraFilter.None; Disposed = true; }
    }
    private static async Task<T> VisiblePage<T>(DependencyObject root) where T : DependencyObject
    {
        await Wait(() => All<T>(root).Any());
        return All<T>(root).Single();
    }
    private static async Task Wait(Func<bool> ready)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!ready()) { if(DateTime.UtcNow > until) throw new TimeoutException("UI operation did not complete"); await Task.Delay(10); }
    }
}



