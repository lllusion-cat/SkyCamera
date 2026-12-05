using System.IO;
using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private sealed class FakeSecondary : ICameraSecondaryPreview
    {
        public long ScopeAddress => 0;
        internal volatile bool Block, Entered, Disposed, FailDispose, FailTick;
        internal int Thread, Ticks, Pauses;
        public CameraSecondaryUpdate Tick(CameraShot target)
        {
            Thread = Environment.CurrentManagedThreadId;
            if (target == null) { Pauses++; return new("已暂停"); }
            Entered = true;
            while (Block) System.Threading.Thread.Sleep(5);
            if (FailTick) throw new IOException("fixture secondary failure");
            return new("副机位有效", new(target, ++Ticks, new byte[640 * 360 * 4]));
        }
        public void Dispose() { if (FailDispose) throw new IOException("fixture secondary restore failure"); Disposed = true; }
    }
    private static async Task SecondaryUi()
    {
        var window = new MainWindow(preview: true); window.Show(); await Task.Delay(100);
        var camera = (await VisiblePage<CameraPage>(window));
        var navigation = (Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        window.AllowExperimentalMonitor=true;navigation.Navigate(typeof(CameraMonitorPage)); await Task.Delay(100);
        var page = (await VisiblePage<CameraMonitorPage>(window));
        var toggle = (Wpf.Ui.Controls.ToggleSwitch)page.FindName("SecondarySwitch");
        var root = Path.Combine(Output, "secondary-ui-" + Guid.NewGuid().ToString("N"));
        var first = new GameProcessIdentity(12345, 567, "Sky", "C:/secondary/Sky.exe", "");
        var second = first with { ProcessId = 12346 };
        var shot = CameraSecondaryPreviewChecks.Shot(); var another = CameraSecondaryPreviewChecks.Shot("另一个机位");
        new CameraShotStore(first, root).Save(new[] { shot, another });
        camera.CreateShotStore = target => new(target, root);
        var native = new FakeCamera { InCamera = true, InDrone = true };
        var lease = new FakeLease(); var secondary = new FakeSecondary { Block = true };
        camera.CreateController = _ => native; camera.AcquireLease = _ => lease;
        GameProcessIdentity createdFor = null;
        camera.CreateSecondary = (target, _) => { createdFor = target; return secondary; };
        Check(!toggle.IsEnabled && toggle.IsChecked == false, "secondary monitor defaults off without an account");
        camera.Select(first); camera.SelectShot(shot.Id);
        Check(!toggle.IsEnabled, "saved shots alone cannot enable secondary rendering without injection");
        ((FeatureStateButton)camera.FindName("InjectionSwitch")).IsChecked = true;
        await Wait(() => toggle.IsEnabled);
        camera.SetSecondaryEnabled(true); await Wait(() => secondary.Entered);
        camera.SelectShot(another.Id); secondary.Block = false;
        await Wait(() => camera.Secondary.Image != null);
        Check(createdFor == first && secondary.Thread != Environment.CurrentManagedThreadId && native.Switches == 0,
            "selected-shot preview runs on the bound account worker without switching the main game rig");
        Check(camera.Secondary.Enabled && camera.Secondary.Image.IsFrozen, "secondary UI displays a complete frozen preview");
        camera.Select(second);
        Check(!camera.Secondary.Enabled && camera.Secondary.Image == null, "account selection clears a different account's secondary frame and settings");
        int ticks = secondary.Ticks; await Wait(() => secondary.Ticks > ticks);
        Check(camera.Secondary.Image == null, "hidden account preview frames cannot replace the selected account image");
        camera.Select(first); Check(camera.Secondary.Enabled && camera.Secondary.Image != null, "switching back restores the account's preview");
        navigation.Navigate(typeof(CameraMotionPage)); await Task.Delay(100);
        Check(!secondary.Disposed, "page navigation does not dispose the secondary render owner");
        window.AllowExperimentalMonitor=true;navigation.Navigate(typeof(CameraMonitorPage)); await Task.Delay(100);
        native.InDrone = false; await Wait(() => secondary.Pauses > 0 && camera.Secondary.Image == null);
        Check(camera.Secondary.Enabled, "leaving drone mode pauses preview without losing the selected shot");
        native.InDrone = true; await Wait(() => camera.Secondary.Image != null);
        camera.SetSecondaryEnabled(false); await Wait(() => secondary.Pauses > 1);
        Check(camera.Secondary.Image == null && !secondary.Disposed, "preview toggle clears the picture while keeping the buffer available for reuse");
        camera.SetSecondaryEnabled(true); await Wait(() => camera.Secondary.Image != null);
        secondary.FailTick = true; await Wait(() => !camera.Secondary.Enabled);
        await Task.Delay(250);
        Check(camera.Secondary.Notice.Contains("fixture secondary failure") && !camera.Secondary.CanStart && native.Injected && !native.Disposed,
            "secondary failures retain the error and recovery ownership without stopping ordinary camera injection");
        secondary.FailDispose = true;
        Check(!await camera.StopAsync() && !native.Disposed && !lease.Disposed && !secondary.Disposed,
            "failed secondary restoration retains both ordinary controller and original account lease");
        secondary.FailDispose = false;
        Check(await camera.StopAsync() && native.Disposed && secondary.Disposed && lease.Disposed,
            "shutdown retries secondary restoration before releasing the main camera and UI-thread lease");
        window.Close(); await Wait(() => !window.IsVisible);
    }
}
