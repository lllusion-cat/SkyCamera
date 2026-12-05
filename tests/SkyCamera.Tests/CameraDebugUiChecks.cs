using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using WpfApp1;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static partial class Program
{
    private static async Task DebugUi()
    {
        string fixture = Path.Combine(Output, "debug-ui-" + Guid.NewGuid().ToString("N"));
        string preference = Path.Combine(fixture, "debug.json");
        SkyCameraDebug.Initialize(Path.Combine(fixture, "SkyCameraLog"), preference);
        var window = new MainWindow(preview: true);
        try
        {
            window.Show(); await Task.Delay(100);
            var navigation = (Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
            var camera = (await VisiblePage<CameraPage>(window));
            var injection = (FeatureStateButton)camera.FindName("InjectionSwitch");
            using var self = Process.GetCurrentProcess();
            var target = GameProcessIdentity.Capture(self);
            var fake = new FakeCamera { InCamera = true, InDrone = true, Ownership = CameraDroneOwnership.Owned };
            camera.CreateController = _ => fake; camera.AcquireLease = _ => new FakeLease(); camera.Select(target);
            navigation.Navigate(typeof(CameraSettingsPage)); await Task.Delay(80);
            var settings = (await VisiblePage<CameraSettingsPage>(window));
            var toggle = (CheckBox)settings.FindName("DebugSwitch");
            var notice = (TextBlock)settings.FindName("DebugNotice");
            string opened = null; settings.OpenFolder = folder => opened = folder;
            Check(!toggle.IsChecked.Value && !Directory.Exists(SkyCameraDebug.Root), "debug UI starts off without creating a log folder");
            toggle.IsChecked = true;
            await Wait(() => SkyCameraDebug.Enabled && toggle.IsEnabled);
            Check(JsonDocument.Parse(File.ReadAllText(preference)).RootElement.GetProperty("Enabled").GetBoolean()
                && notice.Text.Contains("正在记录"), "debug switch enables the real writer and persists its startup preference");
            ((Button)settings.FindName("OpenDebugFolderButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(opened == SkyCameraDebug.Folder && Directory.Exists(opened), "debug folder shortcut opens this launch's actual log session");
            window.Width = window.MinWidth; window.Height = window.MinHeight;
            ((ScrollViewer)settings.Content).ScrollToVerticalOffset(120);
            await Task.Delay(60); Render(window, "debug-small-light");
            ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(60); Render(window, "debug-small-dark");
            navigation.Navigate(typeof(CameraPage)); await Task.Delay(60);
            ClickFeature(injection); await Wait(() => camera.InjectionActive);
            camera.SetPhotoAspect(CameraAspect.Square);
            camera.SetProfessional(CameraProfessional.Default with { Enabled = true, Contrast = 19 });
            await Task.Delay(1200);
            Check(SkyCameraDebug.Enabled, "leaving settings keeps session logging and game observations running");
            navigation.Navigate(typeof(CameraSettingsPage)); await Task.Delay(60);
            toggle.IsChecked = false; await Wait(() => !SkyCameraDebug.Enabled && toggle.IsEnabled);
            var entries = Directory.GetFiles(SkyCameraDebug.Folder, "*.jsonl").SelectMany(File.ReadAllLines)
                .Select(line => JsonDocument.Parse(line).RootElement.Clone()).ToArray();
            bool Has(string name) => entries.Any(e => e.GetProperty("Event").GetString() == name);
            Check(Has("app.starting") && Has("ui.toggle") && Has("ui.click") && Has("app.health") && Has("game.health"),
                "real UI debug logs startup replay, routed interactions, application health and pinned game process health");
            Check(Has("camera.request") && Has("camera.game-result") && Has("camera.workspace")
                && entries.Where(e => e.GetProperty("Event").GetString() == "camera.request").Any(e =>
                    e.GetProperty("Data").GetProperty("Look").GetProperty("Professional").GetProperty("Contrast").GetInt32() == 19),
                "debug integration separates exact requested settings from controller readback and workspace notices");
            Check(!JsonDocument.Parse(File.ReadAllText(preference)).RootElement.GetProperty("Enabled").GetBoolean(),
                "turning debug off persists the disabled preference for the next launch");
        }
        finally
        {
            window.Close(); await Wait(() => !window.IsVisible);
            await SkyCameraDebug.ShutdownAsync(); ThemeSettings.Set(ThemeChoice.Light);
        }
    }
}
