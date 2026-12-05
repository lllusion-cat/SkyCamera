using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;
#nullable enable

internal static class CameraWindowMonitorCheck
{
    internal static int Run(int processId, bool page=false)
    {
        if (page)
        {
            Console.Error.WriteLine("主视角监视已从产品页面移除；独立传输诊断请使用 --camera-window-monitor-smoke。");
            return 2;
        }
        var app=new Application();
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        Exception? failure=null;
        app.Startup+=async (_,_)=>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            try
            {
                using var process=Process.GetProcessById(processId);
                var identity=CameraWindowMonitor.CaptureIdentity(processId);
                var host=new CameraMonitorHost();
                var window=new Window{Title="SkyCamera GPU monitor diagnostic",Width=960,Height=620,Content=host,ShowInTaskbar=true};
                window.Show();await Task.Delay(300);
                using var monitor=new CameraWindowMonitor(identity);host.Bind(monitor);
                await Task.Delay(30000);
                var stats=monitor.ReadStats();
                Console.WriteLine($"pid={processId} running={monitor.IsRunning} status={monitor.Status} stats={stats.Describe()} opens={stats.Opens} adapter={stats.AdapterHigh:X8}:{stats.AdapterLow:X8}");
                if(stats.Shared==0||stats.Presented==0||stats.Error!=0)throw new InvalidOperationException("GPU frame transport did not complete a share and presentation.");
                window.Close();
            }
            catch(Exception ex){failure=ex;}
            finally{app.Shutdown();}
        };
        app.Run();if(failure!=null){Console.Error.WriteLine(failure);return 1;}return 0;
    }
}

