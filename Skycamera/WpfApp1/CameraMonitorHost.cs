using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Media;
using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;
#nullable enable

namespace WpfApp1;

public sealed class CameraMonitorHost : HwndHost
{
    private IntPtr _hwnd;
    private ICameraMonitor? _monitor;
    private (int Left, int Top, int Right, int Bottom)? _region;
    public string Details { get; private set; } = "预览尚未连接。";
    public CameraMonitorHost()
    {
        Visibility = Visibility.Collapsed;
        // A child HWND is outside WPF's drawing/clipping tree. In particular,
        // ScrollViewer.ClipToBounds alone cannot keep it below the app header.
        LayoutUpdated += (_, _) => UpdateClip();
        IsVisibleChanged += (_, _) => UpdateClip();
    }
    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        base.OnWindowPositionChanged(rcBoundingBox);
        UpdateClip();
    }
    private void UpdateClip()
    {
        if (_hwnd == IntPtr.Zero) return;
        Rect visible = new(0, 0, ActualWidth, ActualHeight);
        if (!IsVisible || PresentationSource.FromVisual(this)?.CompositionTarget == null)
            visible = Rect.Empty;
        else
        {
            for (DependencyObject? parent = VisualTreeHelper.GetParent(this); parent != null; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is not FrameworkElement element) continue;
                if (element.ClipToBounds || element is ScrollContentPresenter)
                    visible.Intersect(element.TransformToDescendant(this).TransformBounds(new Rect(element.RenderSize)));
                if (element.Clip != null)
                    visible.Intersect(element.TransformToDescendant(this).TransformBounds(element.Clip.Bounds));
            }
        }
        var dpi = VisualTreeHelper.GetDpi(this);
        var region = visible.IsEmpty ? (0, 0, 0, 0) :
            ((int)Math.Ceiling(visible.Left * dpi.DpiScaleX), (int)Math.Ceiling(visible.Top * dpi.DpiScaleY),
             (int)Math.Floor(visible.Right * dpi.DpiScaleX), (int)Math.Floor(visible.Bottom * dpi.DpiScaleY));
        if (_region == region) return;
        IntPtr handle = Native.CreateRectRgn(region.Item1, region.Item2, Math.Max(region.Item1, region.Item3), Math.Max(region.Item2, region.Item4));
        if (handle == IntPtr.Zero) return;
        // Windows takes ownership only on success. Replacing the region also
        // frees the previous one, so scrolling does not accumulate GDI objects.
        if (Native.SetWindowRgn(_hwnd, handle, true) == 0) Native.DeleteObject(handle);
        else _region = region;
    }
    internal void Bind(ICameraMonitor? monitor)
    {
        if(ReferenceEquals(_monitor,monitor))return;
        if(_monitor!=null)try{_monitor.Attach(IntPtr.Zero);}catch(Exception ex){Details="预览解绑失败："+ex.Message;}
        _monitor = monitor;
        Visibility = monitor == null ? Visibility.Collapsed : Visibility.Visible;
        if (_hwnd != IntPtr.Zero && monitor != null)
        {
            try { monitor.Attach(_hwnd); Details = monitor.Status; }
            catch (Exception ex) { Details = ex.Message; }
        }
    }
    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _hwnd = Native.CreateChild(hwndParent.Handle);
        if(_hwnd==IntPtr.Zero)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        if (_monitor != null) try { _monitor.Attach(_hwnd);Details=_monitor.Status; } catch(Exception ex) { Details=ex.Message; }
        return new HandleRef(this, _hwnd);
    }
    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        if(_monitor!=null)try{_monitor.Attach(IntPtr.Zero);}catch(Exception ex){Details=ex.Message;}
        _hwnd = IntPtr.Zero;
        _region = null;
        Native.Destroy(hwnd.Handle);
    }
    private static class Native
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowEx(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("gdi32.dll")] internal static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr value);
        [DllImport("user32.dll")] internal static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
        internal static IntPtr CreateChild(IntPtr parent) => CreateWindowEx(0, "STATIC", "SkyCameraMonitor", 0x40000000 | 0x10000000 | 0x04000000, 0, 0, 1, 1, parent, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        internal static void Destroy(IntPtr hwnd) { if (hwnd != IntPtr.Zero) DestroyWindow(hwnd); }
    }
}
