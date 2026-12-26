#nullable enable
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WpfApp1;

// 只使用本机已显示的游戏窗口。进程重启后原机位保留名称，必须重新选定来源。
internal sealed record MonitorSource(int Pid, long Started, nint Window, string Title="")
{
    public override string ToString() => $"{(string.IsNullOrWhiteSpace(Title)?"Sky":Title)} · {Pid}";
    internal static MonitorSource[] Discover()
    {
        var result = new List<MonitorSource>();
        foreach (var process in Process.GetProcessesByName("Sky"))
        {
            using (process)
            try
            {
                var source = new MonitorSource(process.Id, process.StartTime.ToFileTimeUtc(), process.MainWindowHandle,process.MainWindowTitle);
                if (source.OwnsWindow()) result.Add(source);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { }
        }
        return result.OrderBy(s=>s.Started).ToArray();
    }
    private bool OwnsWindow() => Window!=0 && GetWindowThreadProcessId(Window,out int pid)!=0 && pid==Pid;
    internal bool Minimized => IsIconic(Window);
    internal bool Activate()
    {
        try
        {
            using var process = Process.GetProcessById(Pid);
            if (process.StartTime.ToFileTimeUtc()!=Started || !string.Equals(process.ProcessName,"Sky",StringComparison.OrdinalIgnoreCase) || !OwnsWindow()) return false;
            if (Minimized) ShowWindowAsync(Window,9);
            return SetForegroundWindow(Window);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { return false; }
    }
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window,out int pid);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window,int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
}

// DWM 在目标顶层窗口的客户区内合成缩略图，坐标是物理像素，不复制帧到托管堆。
internal sealed class MonitorThumbnail : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Properties
    {
        public uint Flags;
        public Box Destination, Source;
        public byte Opacity;
        public int Visible, ClientOnly;
    }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint dest,nint source,out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail,ref Properties properties);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window,out Box rect);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint window,ref System.Drawing.Point point);
    private nint handle, host, source;
    private Box previous;
    internal bool Active => handle!=0;
    public void Dispose()
    {
        if (handle!=0) DwmUnregisterThumbnail(handle);
        handle=host=source=0;
        previous=default;
    }
    internal bool Show(FrameworkElement area, nint window)
    {
        if (!area.IsVisible || PresentationSource.FromVisual(area) is not HwndSource target ||
            !GetClientRect(window,out var size) || size.Right<=0 || size.Bottom<=0 || area.ActualHeight<2 || area.ActualWidth<2)
        { Dispose(); return false; }
        var start=area.PointToScreen(new Point(0,0));
        var end=area.PointToScreen(new Point(area.ActualWidth,area.ActualHeight));
        var origin=new System.Drawing.Point((int)Math.Round(start.X),(int)Math.Round(start.Y));
        if(!ScreenToClient(target.Handle,ref origin)) { Dispose(); return false; }
        double width=end.X-start.X, height=end.Y-start.Y;
        double scale=Math.Min(width/size.Right,height/size.Bottom);
        int w=(int)Math.Round(scale*size.Right), h=(int)Math.Round(scale*size.Bottom);
        int x=origin.X+(int)((width-w)/2), y=origin.Y+(int)((height-h)/2);
        var box=new Box { Left=x, Top=y, Right=x+w, Bottom=y+h };
        if (source!=window || host!=target.Handle)
        {
            Dispose();
            if (DwmRegisterThumbnail(target.Handle,window,out var registered)<0 || registered==0) return false;
            handle=registered; source=window; host=target.Handle;
        }
        else if (previous.Equals(box)) return true;
        // RECTDESTINATION | VISIBLE | SOURCECLIENTAREAONLY（排除标题栏和边框）。
        var settings=new Properties { Flags=0x19, Destination=box, Visible=1, ClientOnly=1 };
        if (DwmUpdateThumbnailProperties(handle,ref settings)<0) { Dispose(); return false; }
        previous=box;
        return true;
    }
}
