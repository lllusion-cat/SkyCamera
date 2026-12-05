using System.Windows;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private sealed class FakeMonitor : ICameraMonitor
    {
        internal bool Disposed,FailDispose;
        public bool IsRunning=>!Disposed;
        public string Status=>"测试窗口已连接";
        public CameraMonitorStats ReadStats()=>default;
        public void Attach(IntPtr host) { }
        public void Dispose(){if(FailDispose)throw new InvalidOperationException("busy");Disposed=true;}
    }
    private static async Task MonitorUi()
    {
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(100);
        var camera=(await VisiblePage<CameraPage>(window));
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        window.AllowExperimentalMonitor=true;navigation.Navigate(typeof(CameraMonitorPage));await Task.Delay(100);
        var page=(await VisiblePage<CameraMonitorPage>(window));
        Check(page.FindName("MonitorSwitch") == null && page.FindName("MonitorHost") == null,
            "monitor page removes the main-view capture controls and native host");
        var first=new GameProcessIdentity(12345,123,"Sky","C:/monitor/Sky.exe","");
        var second=first with{ProcessId=12346};
        var entered=new TaskCompletionSource();var release=new TaskCompletionSource();
        var captured=new FakeMonitor();
        camera.CreateMonitor=target=>{entered.TrySetResult();release.Task.GetAwaiter().GetResult();return captured;};
        camera.Select(first);
        var start=camera.SetMonitorEnabledAsync(true);await entered.Task;
        Check(!camera.Monitor.CanChange&&camera.Monitor.Enabled,"monitor startup gates duplicate operations without requiring camera injection");
        camera.Select(second);Check(!camera.Monitor.Enabled&&camera.Monitor.Controller==null,"another account begins with its own disabled monitor");
        release.SetResult();await start;
        Check(!camera.Monitor.Enabled&&camera.Monitor.Controller==null,"hidden account capture startup cannot replace selected account preview");
        camera.Select(first);Check(ReferenceEquals(camera.Monitor.Controller,captured)&&!captured.Disposed,"switching back retains the account capture session");
        navigation.Navigate(typeof(CameraMotionPage));await Task.Delay(100);
        Check(!captured.Disposed,"page navigation does not stop GPU capture");
        window.AllowExperimentalMonitor=true;navigation.Navigate(typeof(CameraMonitorPage));await Task.Delay(100);
        Check(ReferenceEquals(page,(await VisiblePage<CameraMonitorPage>(window))),"monitor tab reuses its existing page and multi-shot controls");
        ThemeSettings.Set(ThemeChoice.Light);Render(window,"monitor-light");
        ThemeSettings.Set(ThemeChoice.Dark);Render(window,"monitor-dark");
        window.Width=window.MinWidth;window.Height=window.MinHeight;await Task.Delay(100);Render(window,"monitor-small-dark");
        captured.FailDispose=true;
        await camera.SetMonitorEnabledAsync(false);
        Check(camera.Monitor.Enabled&&camera.Monitor.Controller==captured&&!captured.Disposed&&camera.Monitor.Notice.Contains("失败"),"failed monitor stop preserves native ownership and allows retry");
        captured.FailDispose=false;await camera.SetMonitorEnabledAsync(false);
        Check(captured.Disposed&&!camera.Monitor.Enabled&&camera.Monitor.Controller==null,"successful monitor stop clears ownership and preview");
        entered=new TaskCompletionSource();release=new TaskCompletionSource();var pending=new FakeMonitor();
        camera.CreateMonitor=target=>{entered.TrySetResult();release.Task.GetAwaiter().GetResult();return pending;};
        start=camera.SetMonitorEnabledAsync(true);await entered.Task;
        var close=camera.StopAsync();Check(!close.IsCompleted,"shutdown waits for an in-flight monitor creation");
        release.SetResult();await start;
        Check(await close&&pending.Disposed,"shutdown drains capture startup and disposes the resulting native session");
        window.Close();await Wait(()=>!window.IsVisible);
        ThemeSettings.Set(ThemeChoice.Light);
    }
}
