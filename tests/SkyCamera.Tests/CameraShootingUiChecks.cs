using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Interop;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    [DllImport("user32.dll")] private static extern uint GetGuiResources(IntPtr process, uint flags);
    [DllImport("user32.dll", EntryPoint="SetWindowDisplayAffinity", SetLastError=true)]
    private static extern bool ProbeHistogramAffinity(nint window, uint affinity);
    [DllImport("user32.dll", EntryPoint="GetWindowDisplayAffinity", SetLastError=true)]
    private static extern bool ReadHistogramAffinity(nint window, out uint affinity);
    [DllImport("user32.dll", EntryPoint="GetForegroundWindow")]
    private static extern nint HistogramForegroundWindow();
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")]
    private static extern nint HistogramWindowStyle(nint window, int index);
    [DllImport("user32.dll", EntryPoint="SetForegroundWindow")]
    private static extern bool SetHistogramForeground(nint window);
    private static async Task FocusHistogramFixture(Window fixture, GameProcessIdentity target)
    {
        Console.WriteLine($"Histogram focus: fixture={new WindowInteropHelper(fixture).Handle:X}, foreground={HistogramForegroundWindow():X}, main={Process.GetCurrentProcess().MainWindowHandle:X}");
        await Wait(()=>{
            fixture.Activate(); SetHistogramForeground(new WindowInteropHelper(fixture).Handle);
            try { return CameraHistogram.Locate(target).Window==new WindowInteropHelper(fixture).Handle; }
            catch(InvalidOperationException) { return false; }
        });
    }
    private static async Task ShootingHistogramUi()
    {
        var fixture = new Window { Title = "Histogram capture fixture", Width = 420, Height = 240,
            Background = Brushes.Red, WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true };
        fixture.Show(); fixture.Activate(); await Task.Delay(150);
        HistogramSession session = null;
        try {
            using var process = Process.GetCurrentProcess();
            var target = GameProcessIdentity.Capture(process);
            uint before = GetGuiResources(process.Handle, 0);
            int[][] bins = null;
            for (int i = 0; i < 12; i++) {
                await FocusHistogramFixture(fixture,target);
                bins = await Task.Run(() => CameraHistogram.Capture(target));
            }
            uint after = GetGuiResources(process.Handle, 0);
            Check(bins[1].Skip(250).Sum() > CameraHistogram.Width * CameraHistogram.Height * .98
                && bins[2].Take(5).Sum() > CameraHistogram.Width * CameraHistogram.Height * .98,
                "GDI histogram samples the target client area with expected red pixels");
            Check(after <= before + 2,"repeated histogram capture releases bitmap and DC handles");
            session = new HistogramSession(target); session.SetDisplayed(true); session.SetEnabled(true);
            await Wait(() => session.Values != null);
            // Hosted Windows desktops may reject WDA_EXCLUDEFROMCAPTURE. Probe the
            // OS independently; production must refuse unsafe self-feedback there.
            bool captureExclusion;
            var probe = new Window { Width=32, Height=32, WindowStyle=WindowStyle.None,
                AllowsTransparency=true, Background=Brushes.Transparent, ShowActivated=false };
            try {
                var handle=new WindowInteropHelper(probe).EnsureHandle();
                captureExclusion=ProbeHistogramAffinity(handle,0x11);
                if(captureExclusion)
                    Check(ReadHistogramAffinity(handle,out uint mode) && mode==0x11,
                        "desktop confirms requested capture-exclusion mode through native readback");
                Console.WriteLine($"Histogram desktop capture exclusion: {captureExclusion}; Win32={Marshal.GetLastWin32Error()}");
            } finally { probe.Close(); }
            await FocusHistogramFixture(fixture,target);
            nint fixtureHandle=new WindowInteropHelper(fixture).Handle;
            await Wait(()=>HistogramForegroundWindow()==fixtureHandle);
            session.SetFloating(true);
            var overlay = Application.Current.Windows.OfType<HistogramOverlay>().Single();
            if(captureExclusion) {
                await Wait(()=>overlay.IsVisible);
                nint handle=new WindowInteropHelper(overlay).Handle;
                long style=HistogramWindowStyle(handle,-20).ToInt64();
                Check(overlay.IsVisible && !overlay.ShowActivated && !overlay.ShowInTaskbar && !overlay.IsHitTestVisible
                    && HistogramForegroundWindow()==fixtureHandle && (style & 0x08000020)==0x08000020,
                    "floating histogram is visible, native click-through/nonactivating and retains fixture focus: " + session.Status);
                Check(ReadHistogramAffinity(handle,out uint mode) && mode==0x11,
                    "visible histogram is actually excluded from screen sampling");
                Render(overlay,"histogram-floating");
            } else {
                Check(!overlay.IsVisible && session.Enabled && session.Floating
                    && session.Status.Contains("系统不支持排除悬浮窗采样"),
                    "unsupported capture exclusion rejects floating display with an explicit error and keeps sampling enabled: " + session.Status);
                session.SetFloating(false); session.SetFloating(true);
                Check(!overlay.IsVisible && session.Status.Contains("系统不支持排除悬浮窗采样"),
                    "retry cannot display an unprotected histogram on an unsupported desktop");
            }
            session.SetDisplayed(false);
            Check(!overlay.IsVisible && session.Enabled,"account switch hides old floating chart without stopping its account sampling");
            session.SetDisplayed(true); session.SetEnabled(false);
            Check(!overlay.IsVisible && !session.Enabled && !session.Floating,"disabling histogram also hides and disables floating view");
            await session.StopAsync(); session = null;
            Check(!Application.Current.Windows.OfType<HistogramOverlay>().Any(),"histogram shutdown waits for sampling and closes floating window");
        }
        finally { if (session != null) await session.StopAsync(); fixture.Close(); }
    }
}
