using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using InfiniteEnergy;
using WpfApp1;

internal static partial class Program
{
    private static void ToggleFeature(FeatureStateButton button) =>
        ((IToggleProvider)new ToggleButtonAutomationPeer(button)).Toggle();

    // Exercise ToggleButton.OnClick (toggle plus Click), not just writing IsChecked.
    private static void ClickFeature(FeatureStateButton button)
    {
        Check(button.IsEnabled, "clicked feature is available");
        typeof(System.Windows.Controls.Primitives.ToggleButton).GetMethod("OnClick",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(button, null);
    }
    private static double Contrast(FeatureStateButton button)
    {
        static double Luminance(Brush brush)
        {
            var c = ((SolidColorBrush)brush).Color;
            static double Linear(byte value) => value / 255d <= .04045
                ? value / 255d / 12.92 : Math.Pow((value / 255d + .055) / 1.055, 2.4);
            return .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);
        }
        double a = Luminance(button.Foreground), b = Luminance(button.Background);
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendPickerHitTest(nint hwnd, uint message, nint wParam, nint lParam);

    private static void CheckClientHit(Window window, FrameworkElement control, double x, double y)
    {
        var screen = control.PointToScreen(new Point(x, y));
        int packed = ((int)Math.Round(screen.X) & 0xffff) | ((int)Math.Round(screen.Y) << 16);
        // WPF 的 InputHitTest 无法判断 Windows 会不会把点击交给标题栏拖动。
        var result = SendPickerHitTest(new System.Windows.Interop.WindowInteropHelper(window).Handle, 0x0084, 0, packed);
        Check(result == 1, $"{control.Name} ({x},{y}) must be HTCLIENT, actual {result}");
    }

    private static async Task EnhancementUi()
    {
        var window = new MainWindow(preview: true); window.Show(); await Task.Delay(200);
        var navigation = (Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        var camera = (await VisiblePage<CameraPage>(window));
        var injection = (FeatureStateButton)camera.FindName("InjectionSwitch");
        var wide = (FeatureStateButton)camera.FindName("WideAngleSwitch");
        var locked = (FeatureStateButton)camera.FindName("DroneDetachSwitch");
        var pose = (FeatureStateButton)camera.FindName("DronePoseSwitch");
        var icons = (FeatureStateButton)camera.FindName("IconHideSwitch");
        var rotation = (FeatureStateButton)camera.FindName("RotationSwitch");
        var smooth = (FeatureStateButton)camera.FindName("RotationSmoothSwitch");
        var features = new[] { injection, wide, locked, rotation, smooth, pose, icons };
        Check(new FrameworkElement[] { injection, wide, locked, pose, icons, (Border)camera.FindName("RotationTile") }
            .All(b => b.ActualWidth == 100 && b.ActualHeight == 70),
            "complete feature tiles including their dropdown measure exactly 100 by 70");
        Check(camera.FindName("InjectionOptionsButton") == null && camera.FindName("WideAngleOptionsButton") == null,
            "features without child settings have no expansion strip");
        var popup = (Popup)camera.FindName("FeatureOptionsPopup");
        var popupCard = (FrameworkElement)camera.FindName("FeatureOptionsCard");
        Check(!popup.IsOpen && !popup.StaysOpen && popup.Placement == PlacementMode.Bottom,
            "child menus start closed and dismiss on outside input below their owner");
        Check(features.All(b => !b.IsActive && b.IsChecked != true && b.Content is string label && label.Length > 0),
            "unconnected and disabled features show gray inactive labels");
        // 进程工具栏必须位于标题栏与导航内容之间。
        var picker = (ComboBox)window.FindName("ProcessPicker");
        var refresh = (Button)window.FindName("RefreshButton");
        var titleBar = (FrameworkElement)window.FindName("AppTitleBar");
        var navigationTop = (FrameworkElement)window.FindName("Navigation");
        double originalWidth = window.Width, originalMin = window.MinWidth;
        window.MinWidth = 900;
        foreach (var width in new[] { 900, 1350 })
        {
            window.Width = width; await Task.Delay(100); window.UpdateLayout();
            var controls = new FrameworkElement[] { picker, refresh };
            Check(controls.All(c => c.IsVisible && c.ActualWidth > 0 && c.ActualHeight >= 32
                && c.TranslatePoint(new Point(0, 0), window).Y >= titleBar.TranslatePoint(new Point(0, titleBar.ActualHeight), window).Y
                && c.TranslatePoint(new Point(0, c.ActualHeight), window).Y <= navigationTop.TranslatePoint(new Point(), window).Y
                && c.TranslatePoint(new Point(c.ActualWidth, 0), window).X <= window.ActualWidth
                && window.InputHitTest(c.TranslatePoint(new Point(c.ActualWidth / 2, c.ActualHeight / 2), window)) is DependencyObject hit
                && (hit == c || c.IsAncestorOf(hit))), "client area picker and refresh remain reachable at " + width);
            foreach (var control in controls)
                foreach (double y in new[] { 4d, control.ActualHeight / 2, control.ActualHeight - 4 })
                    CheckClientHit(window, control, control.ActualWidth / 2, y);
            CheckClientHit(window, picker, picker.ActualWidth - 16, picker.ActualHeight / 2);
            Render(window, "fluent-camera-" + width);
        }
        window.Width = originalWidth; window.MinWidth = originalMin;
        var native = new FakeCamera { BlockInjection = true, InCamera = true, InDrone = true };
        camera.AcquireLease = _ => new FakeLease(); camera.CreateController = _ => native;
        camera.Select(new GameProcessIdentity(3456, 12345, "Sky", "C:/status-ui/Sky.exe", ""));
        ToggleFeature(injection); await Wait(() => native.Started);
        Check(injection.IsChecked == true && !injection.IsActive && injection.StateText.Contains("等待"),
            "pending injection retains the request while its status waits for controller confirmation");
        native.BlockInjection = false; await Wait(() => injection.IsActive);
        Check(injection.Content.ToString() == "注入相机" && injection.StateText == "已生效" && Contrast(injection) >= 4.5,
            "confirmed injection turns green with an explicit label and readable text");
        Check(camera.FindName("DroneSwitch")==null && camera.FindName("DroneOptionsButton")==null
            && locked.IsVisible && locked.IsEnabled,"drone lock replaces the old parent and is available to an owning account");
        native.SuppressFeatureConfirmation = true;
        ClickFeature(wide); ToggleFeature(locked); ClickFeature(pose); ClickFeature(icons);
        ClickFeature(rotation); camera.ShowFeatureOptions("Rotation"); ToggleFeature(smooth);
        await Wait(() => native.WideAngleEnabled && native.DroneDetached && native.DronePoseRepair && native.IconHideRepair && native.Rotation.Smooth);
        Check(features.Skip(1).All(b => b.IsChecked == true && !b.IsActive && b.StateText.Contains("等待") && Contrast(b) >= 4.5),
            "requested tiles retain their enabled state while native confirmation is pending");
        native.SuppressFeatureConfirmation = false; await Wait(() => features.All(b => b.IsActive));
        native.InCamera = false; await Wait(() => !wide.IsActive);
        Check(icons.IsActive&&native.IconHideRepair,"native icon hide repair remains available outside viewfinder without changing other camera controls");
        camera.RefreshMonitorStatus(); await Task.Delay(220);
        Check(wide.IsChecked == true && wide.StateText.Contains("等待") && native.WideAngleEnabled
            && !wide.IsActive && wide.BorderBrush == wide.FindResource("TextFillColorSecondaryBrush"),
            "leaving viewfinder preserves the request and distinct waiting state across repeated refreshes");
        native.InCamera = true; await Wait(() => wide.IsActive);
        foreach (var theme in new[] { ThemeChoice.Light, ThemeChoice.Dark })
        {
            ThemeSettings.Set(theme); await Task.Delay(100); window.UpdateLayout();
            Check(features.All(b => Contrast(b) >= 4.5 && b.StateText == "已生效" && b.BorderBrush == b.FindResource("SystemFillColorSuccessBrush")),
                "active status buttons meet text contrast in " + theme);
            ((ScrollViewer)camera.Content).ScrollToTop(); await Task.Delay(80);
            Render(window, "enhancement-enabled-" + theme.ToString().ToLowerInvariant());
            camera.ShowFeatureOptions("Rotation"); await Task.Delay(80);
            Render(popupCard, "enhancement-menu-" + theme.ToString().ToLowerInvariant());
        }
        Check(((TextBlock)camera.FindName("SelectedFeatureTitle")).Text == "镜头旋转"
            && popup.IsOpen && smooth.ActualWidth == 100 && smooth.ActualHeight == 70,
            "clicking a feature selects its detail panel without discarding expanded configuration");
        popupCard.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(popupCard),
            Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
        Check(!popup.IsOpen && native.Rotation.Smooth && smooth.IsChecked == true,
            "Escape dismisses the child menu without stopping active settings");
        var paneToggle = All<Button>(navigation).First(b => b.Name.Contains("Toggle"));
        Check(navigation.IsPaneToggleVisible && navigation.IsPaneOpen && paneToggle.IsVisible,
            "navigation exposes a visible collapse button");
        double expandedX = camera.TranslatePoint(new Point(), window).X;
        paneToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(250); window.UpdateLayout();
        Check(!navigation.IsPaneOpen && expandedX - camera.TranslatePoint(new Point(), window).X > 90
            && features.All(b => b.IsActive) && ReferenceEquals(camera, (await VisiblePage<CameraPage>(window))),
            "collapsing navigation releases width while preserving page and active controls");
        Check(navigation.MenuItems.Cast<Wpf.Ui.Controls.NavigationViewItem>().All(i =>
            i.Icon != null && i.ToolTip?.ToString() == i.Content.ToString() && i.ActualWidth <= 60),
            "compact navigation retains labeled tooltips and icons within a compact rail");
        window.Width = window.MinWidth; window.Height = window.MinHeight; await Task.Delay(100);
        Render(window, "enhancement-compact-dark");
        camera.ShowFeatureOptions("Rotation");
        navigation.Navigate(typeof(CameraFilterPage)); await Task.Delay(200);
        Check(!popup.IsOpen && native.DroneDetached, "navigation dismisses the transient popup while its child effect stays active");
        var filters = (await VisiblePage<CameraFilterPage>(window));
        var aspect = (ComboBox)filters.FindName("AspectPicker"); aspect.SelectedIndex = 1;
        await Wait(() => native.Aspect == InfiniteEnergy.Camera.CameraAspect.Square);
        Check(camera.FindName("AspectPicker") == null && camera.PhotoAspect == InfiniteEnergy.Camera.CameraAspect.Square,
            "filter page edits the existing account aspect setting after migration");
        Render(window, "filter-compact-dark");
        paneToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(250);
        Check(navigation.IsPaneOpen && aspect.SelectedIndex == 1 && native.Rotation.Smooth,
            "expanding navigation preserves filter framing and the running enhancement worker");
        navigation.Navigate(typeof(CameraPage)); await Task.Delay(150);
        ToggleFeature(rotation); await Wait(() => !rotation.IsActive && !smooth.IsActive);
        Check(!smooth.IsEnabled && smooth.IsChecked == true && smooth.StateText.Contains("暂停"),
            "suspended child preferences never display an effective green state");
        ToggleFeature(locked); ToggleFeature(wide);
        await Wait(() => !locked.IsActive && !wide.IsActive);
        Check(locked.IsEnabled && locked.IsChecked == false && !native.DroneDetached,
            "the independent drone lock can be turned off without changing native availability");
        Check(pose.IsActive && native.DronePoseRepair && !native.DroneDetached,
            "posture repair stays active when hover is released");
        ToggleFeature(locked); await Wait(() => native.DroneDetached && locked.IsActive);
        ToggleFeature(pose); await Wait(() => !native.DronePoseRepair && !pose.IsActive);
        Check(native.DroneDetached && locked.IsActive, "disabling posture repair leaves drone hover active");
        ToggleFeature(pose); await Wait(() => pose.IsActive);
        ToggleFeature(icons);await Wait(()=>!native.IconHideRepair&&!icons.IsActive);
        Check(native.DronePoseRepair&&native.DroneDetached,"disabling icon repair preserves the independent drone controls");
        ToggleFeature(icons);await Wait(()=>icons.IsActive);
        var firstAccount=new GameProcessIdentity(3456,12345,"Sky","C:/status-ui/Sky.exe","");
        camera.Select(new GameProcessIdentity(3458,12347,"Sky","C:/status-ui/Second/Sky.exe",""));
        Check(icons.IsChecked==false&&!icons.IsActive&&native.IconHideRepair,"a new account defaults icon repair off while the previous account continues");
        camera.Select(firstAccount);await Wait(()=>icons.IsActive);
        Check(icons.IsChecked==true&&native.IconHideRepair,"returning to an account restores its independent icon repair request and confirmation");
        camera.ResetUserConfig(CameraConfigArea.Enhancement);
        await Wait(() => !native.DronePoseRepair && !native.DroneDetached && !native.IconHideRepair);
        Check(icons.IsChecked==false,"enhancement defaults disarm the native icon repair request");
        Check(pose.IsChecked == false && locked.IsChecked == false, "enhancement defaults turn off both independent drone requests");
        native.FailRestore = true; ToggleFeature(injection);
        await Wait(() => ((TextBlock)camera.FindName("StatusText")).Text.Contains("恢复失败"));
        Check(features.All(b => !b.IsActive), "failed restoration retains resources without claiming active effects");
        foreach (var theme in new[] { ThemeChoice.Light, ThemeChoice.Dark })
        {
            ThemeSettings.Set(theme); await Task.Delay(100);
            Check(features.All(b => Contrast(b) >= 4.5), "inactive button contrast remains readable in " + theme);
        }
        native.FailRestore = false; ToggleFeature(injection); await Wait(() => native.Disposed);
        var rejected = new FakeCamera { FailInjection = true };
        camera.CreateController = _ => rejected;
        camera.Select(new GameProcessIdentity(3457, 12346, "Sky", "C:/status-ui/Sky.exe", ""));
        ClickFeature(injection); await Wait(() => rejected.Disposed);
        Check(injection.IsChecked == false && injection.HasError && injection.StateText.Contains("运行状态")
            && ((TextBlock)camera.FindName("StatusText")).Text.Contains("fixture injection rejected")
            && !popup.IsOpen,
            "a rejected injection retains its concrete error rather than silently reverting to an inactive label");
        camera.RefreshMonitorStatus(); await Task.Delay(200);
        Check(injection.HasError && !injection.IsActive, "ordinary refresh does not erase the failed activation reason");
        var recovered = new FakeCamera(); camera.CreateController = _ => recovered;
        ClickFeature(injection); await Wait(() => injection.IsActive);
        Check(!injection.HasError, "retrying injection clears the old error only after a fresh request");
        window.Close(); await Wait(() => !window.IsVisible); ThemeSettings.Set(ThemeChoice.Light);
    }
}
