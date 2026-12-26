using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    [DllImport("user32.dll")] private static extern uint GetGuiResources(IntPtr process, uint flags);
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
            for (int i = 0; i < 12; i++) bins = await Task.Run(() => CameraHistogram.Capture(target));
            uint after = GetGuiResources(process.Handle, 0);
            Check(bins[1].Skip(250).Sum() > CameraHistogram.Width * CameraHistogram.Height * .98
                && bins[2].Take(5).Sum() > CameraHistogram.Width * CameraHistogram.Height * .98,
                "GDI histogram samples the target client area with expected red pixels");
            Check(after <= before + 2,"repeated histogram capture releases bitmap and DC handles");
            session = new HistogramSession(target); session.SetDisplayed(true); session.SetEnabled(true);
            await Wait(() => session.Values != null);
            session.SetFloating(true); await Task.Delay(100);
            var overlay = Application.Current.Windows.OfType<HistogramOverlay>().Single();
            Check(overlay.IsVisible && !overlay.ShowActivated && !overlay.ShowInTaskbar && !overlay.IsHitTestVisible,
                "floating histogram is visible, click-through and does not take game focus");
            Render(overlay,"histogram-floating");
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
