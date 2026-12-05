using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfApp1;

internal static partial class Program
{
    [StructLayout(LayoutKind.Sequential)] private struct MonitorRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out MonitorRect rect);
    [DllImport("user32.dll")] private static extern int GetWindowRgn(IntPtr hwnd, IntPtr region);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] private static extern int GetRgnBox(IntPtr region, out MonitorRect box);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);

    internal static void RequireMonitorViewport(CameraMonitorHost host, ScrollViewer scroll)
    {
        IntPtr region=CreateRectRgn(0,0,0,0);
        try
        {
            if(GetWindowRgn(host.Handle,region)==0)throw new InvalidOperationException("Missing native preview region.");
            int kind=GetRgnBox(region,out var clip);
            if(kind==1)return; // NULLREGION: entirely outside the viewport.
            GetWindowRect(host.Handle,out var window);
            var viewport=All<ScrollContentPresenter>(scroll).First();
            var top=viewport.PointToScreen(new Point());
            var bottom=viewport.PointToScreen(new Point(viewport.ActualWidth,viewport.ActualHeight));
            if(window.Left+clip.Left<top.X-1 || window.Top+clip.Top<top.Y-1
                ||window.Left+clip.Right>bottom.X+1 || window.Top+clip.Bottom>bottom.Y+1)
                throw new InvalidOperationException("Native GPU preview extends outside its scroll viewport.");
            Console.WriteLine($"native visible region=({window.Left+clip.Left},{window.Top+clip.Top})-({window.Left+clip.Right},{window.Top+clip.Bottom}); viewport=({top.X},{top.Y})-({bottom.X},{bottom.Y})");
        }
        finally{DeleteObject(region);}
    }

    private static async Task MonitorClipUi()
    {
        var host = new CameraMonitorHost { Height = 200 };
        var monitor = new FakeMonitor(); host.Bind(monitor);
        var content = new StackPanel();
        content.Children.Add(new Border { Height = 100 }); content.Children.Add(host);
        content.Children.Add(new Border { Height = 600 });
        var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var layout = new Grid(); layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(80) });
        layout.RowDefinitions.Add(new RowDefinition()); layout.Children.Add(new TextBlock { Text = "Header must stay above preview" });
        Grid.SetRow(scroll, 1); layout.Children.Add(scroll);
        var window = new Window { Title = "Monitor clipping regression", Width = 600, Height = 500, Content = layout };
        window.Show(); await Task.Delay(100);
        try
        {
            var dpi = VisualTreeHelper.GetDpi(host);
            MonitorRect Region()
            {
                IntPtr region = CreateRectRgn(0, 0, 0, 0);
                try { Check(GetWindowRgn(host.Handle, region) != 0, "native monitor owns an explicit window region"); GetRgnBox(region, out var rect); return rect; }
                finally { DeleteObject(region); }
            }
            void Position()
            {
                GetWindowRect(host.Handle, out var actual); var expected = host.PointToScreen(new Point());
                Check(Math.Abs(actual.Left - expected.X) <= 1 && Math.Abs(actual.Top - expected.Y) <= 1,
                    "native preview position follows WPF layout in physical pixels");
            }
            Position(); var full = Region();
            Check(full.Top == 0 && Math.Abs(full.Bottom - 200 * dpi.DpiScaleY) <= 1, "unscrolled preview keeps its full image region");
            scroll.ScrollToVerticalOffset(160); window.UpdateLayout(); await Task.Delay(80);
            Position(); var partial = Region();
            Check(Math.Abs(partial.Top - 60 * dpi.DpiScaleY) <= 1 && partial.Bottom == full.Bottom,
                "scrolling clips native pixels above the viewport without moving or stretching the image");
            scroll.ScrollToVerticalOffset(310); window.UpdateLayout(); await Task.Delay(80);
            var empty = Region();
            Check(empty.Right == 0 && empty.Bottom == 0, "fully scrolled-away preview cannot cover the app header");
            scroll.ScrollToTop(); window.Width = 450; window.UpdateLayout(); await Task.Delay(80);
            Position(); var restored = Region();
            Check(restored.Top == 0 && restored.Bottom == full.Bottom && restored.Right < full.Right,
                "scrolling back and resizing restore the visible native region");
            host.Visibility = Visibility.Hidden; window.UpdateLayout(); await Task.Delay(80);
            empty = Region(); Check(empty.Right == 0 && empty.Bottom == 0, "hidden native preview has an empty region");
            host.Visibility = Visibility.Visible; window.UpdateLayout(); await Task.Delay(80);
            Check(Region().Bottom == full.Bottom && !monitor.Disposed, "showing the preview restores clipping without stopping capture");
        }
        finally { window.Close(); monitor.Dispose(); }
    }
}
