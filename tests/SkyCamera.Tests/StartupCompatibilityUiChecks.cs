using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task StartupCompatibilityUi()
    {
        var target=new GameProcessIdentity(19501,321,"Sky","C:/startup/a/Sky.exe","");
        CameraProcessEntry Entry(GameProcessIdentity value)=>new(value.ProcessId,value,"Sky","");
        CompatibilityReport Report(bool pass)=>new("future version",Enumerable.Range(0,CameraCompatibilityChecker.InterfaceCount)
            .Select(i=>new InterfaceCheckResult("interface-"+i,"接口 "+i,pass||i!=4,pass||i!=4?"通过":"模块+0x123 锚点不匹配")).ToArray());
        using var gate=new ManualResetEventSlim();
        var splash=new StartupAnimationWindow(()=>[Entry(target)],(identity,token,progress)=>{
            Check(identity==target,"startup check keeps captured target identity");
            var report=Report(true);
            for(int i=0;i<report.Interfaces.Length;i++){
                progress.Report(new(i,report.Interfaces.Length,report.Interfaces[i].Id,report.Interfaces[i].Name));
                if(i==2)gate.Wait(token);
                progress.Report(new(i+1,report.Interfaces.Length,report.Interfaces[i].Id,report.Interfaces[i].Name,report.Interfaces[i]));
            }
            return report;
        },TimeSpan.Zero){CloseWhenReady=false};
        splash.Show();
        await Wait(()=>splash.Spokes.Count==CameraCompatibilityChecker.InterfaceCount&&splash.Spokes[0]==2&&splash.Spokes[2]==1);
        Check(splash.Spokes.Count(s=>s==2)==2&&!splash.ChecksFinished,"spokes advance only after actual interface results");
        splash.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(splash),Environment.TickCount,Key.Escape)
            {RoutedEvent=Keyboard.PreviewKeyDownEvent});
        Check(splash.IsVisible&&!splash.ChecksFinished&&splash.Spokes[2]==1,"Escape skips ident delay without bypassing active checks");
        ((StartupAnimationVisual)splash.FindName("Scene")).Seek(2.1);splash.UpdateLayout();
        Render(splash,"startup-interface-progress");
        gate.Set();await splash.Pending;
        Check(splash.Reports.Single().Passed&&splash.Spokes.All(s=>s==2)
            &&((TextBlock)splash.FindName("CheckStatusText")).Text.Contains("已适配"),"completed startup checks show actual passed spokes and soft version hint");
        splash.Close();

        int attempts=0;
        var retry=new StartupAnimationWindow(()=>[Entry(target)],(_,_,_)=>Report(Interlocked.Increment(ref attempts)>1),TimeSpan.Zero){CloseWhenReady=false};
        retry.Show();await Wait(()=>retry.ChecksFinished);
        Check(retry.Spokes[4]==3&&((FrameworkElement)retry.FindName("FailurePanel")).IsVisible
            &&((TextBlock)retry.FindName("FailureText")).Text.Contains("接口 4：模块+0x123"),"failed splash identifies interface and reason in red progress state");
        ((StartupAnimationVisual)retry.FindName("Scene")).Seek(2.1);retry.UpdateLayout();Render(retry,"startup-interface-failure");
        ((Button)retry.FindName("RetryButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>attempts==2&&retry.ChecksFinished);
        Check(retry.Spokes.All(s=>s==2)&&((FrameworkElement)retry.FindName("FailurePanel")).Visibility==Visibility.Collapsed,
            "retry resets failed spokes and clears error panel after fresh success");retry.Close();

        var empty=new StartupAnimationWindow(()=>[],(_,_,_)=>throw new Exception("must not probe"),TimeSpan.Zero){CloseWhenReady=false};
        empty.Show();await Wait(()=>empty.ChecksFinished);
        Check(empty.Spokes.Count==0&&empty.Reports.Count==0&&((TextBlock)empty.FindName("CheckStatusText")).Text.Contains("未检测"),
            "no running game is untested instead of a fabricated compatible result");empty.Close();

        var next=target with{ProcessId=19502,ImagePath="C:/startup/b/Sky.exe"};
        var inspected=new List<GameProcessIdentity>();
        var multiple=new StartupAnimationWindow(()=>[Entry(target),Entry(next)],(identity,_,_)=>{
            inspected.Add(identity);return Report(identity==target);
        },TimeSpan.Zero){CloseWhenReady=false};
        multiple.Show();await Wait(()=>multiple.ChecksFinished);
        Check(inspected.SequenceEqual(new[]{target,next})&&multiple.Reports.Count==2
            &&multiple.Spokes.Count==CameraCompatibilityChecker.InterfaceCount*2
            &&multiple.Spokes.Take(CameraCompatibilityChecker.InterfaceCount).All(s=>s==2),"multiple game accounts receive independent read-only checks and spokes");
        Check(((TextBlock)multiple.FindName("FailureText")).Text.Contains("19502"),"multi-account failure names only failing process");multiple.Close();

        int reads=0;
        var inaccessible=new StartupAnimationWindow(()=>[new(19503,null,"Sky","拒绝访问")],(_,_,_)=>{reads++;return Report(true);},TimeSpan.Zero){CloseWhenReady=false};
        inaccessible.Show();await Wait(()=>inaccessible.ChecksFinished);
        Check(reads==0&&inaccessible.Spokes[0]==3&&inaccessible.Spokes.Skip(1).All(s=>s==4)
            &&((TextBlock)inaccessible.FindName("FailureText")).Text.Contains("拒绝访问"),"inaccessible process is reported without probing an unauthenticated PID");inaccessible.Close();

        var broken=new StartupAnimationWindow(()=>throw new InvalidOperationException("discovery failed"),(_,_,_)=>Report(true),TimeSpan.Zero){CloseWhenReady=false};
        broken.Show();await Wait(()=>broken.ChecksFinished);
        Check(((TextBlock)broken.FindName("FailureText")).Text.Contains("discovery failed"),"discovery exceptions leave startup error controls usable");broken.Close();

        using var blocked=new ManualResetEventSlim();int started=0;
        var cancelled=new StartupAnimationWindow(()=>[Entry(target)],(_,token,_)=>{
            Interlocked.Exchange(ref started,1);blocked.Wait(token);return Report(true);
        },TimeSpan.Zero){CloseWhenReady=false};
        cancelled.Show();await Wait(()=>started==1);cancelled.Close();await cancelled.Pending;
        Check(!cancelled.IsVisible&&cancelled.Reports.Count==0,"closing startup cancels and drains active read-only checks without publishing success");

        var modal=new StartupAnimationWindow(()=>[Entry(target)],(_,_,_)=>Report(false),TimeSpan.Zero);
        Exception modalFailure=null;
        modal.ContentRendered+=async(_,_)=>{
            try{await Wait(()=>modal.ChecksFinished);((Button)modal.FindName("ContinueButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
            catch(Exception ex){modalFailure=ex;modal.Close();}
        };
        bool? accepted=modal.ShowDialog();await modal.Pending;
        if(modalFailure!=null)throw modalFailure;
        Check(accepted==true&&!modal.Reports.Single().Passed,"failed startup can enter app without granting interface admission");

        var ready=new StartupAnimationWindow(()=>[Entry(target)],(_,_,_)=>Report(true),TimeSpan.FromMilliseconds(150));
        Exception readyFailure=null;
        ready.ContentRendered+=async(_,_)=>{
            try{
                await Wait(()=>ready.ScanFinished);
                Check(ready.IsVisible,"fast successful checks retain the minimum animation time");
            }catch(Exception ex){readyFailure=ex;ready.Close();}
        };
        Check(ready.ShowDialog()==true,"successful startup automatically enters after checks and animation finish");
        await ready.Pending;if(readyFailure!=null)throw readyFailure;

        using var slowGate=new ManualResetEventSlim();
        var slow=new StartupAnimationWindow(()=>[Entry(target)],(_,token,_)=>{
            slowGate.Wait(token);return Report(true);
        },TimeSpan.FromMilliseconds(1));
        Exception slowFailure=null;
        slow.ContentRendered+=async(_,_)=>{
            try{
                await Task.Delay(50);
                Check(slow.IsVisible&&!slow.ChecksFinished,"elapsed animation cannot auto-enter while interfaces are still checking");
                slowGate.Set();
            }catch(Exception ex){slowFailure=ex;slow.Close();}
        };
        Check(slow.ShowDialog()==true,"slow successful checks enter once real validation completes");
        await slow.Pending;if(slowFailure!=null)throw slowFailure;

        var paced=new StartupAnimationWindow(()=>[Entry(target)],(_,_,_)=>Report(true),TimeSpan.FromMilliseconds(660)){CloseWhenReady=false};
        paced.Show();await Wait(()=>paced.ScanFinished);
        Check(!paced.ChecksFinished&&paced.Spokes.Any(s=>s==0),"instant scan results remain queued for readable sequential presentation");
        await Wait(()=>paced.Spokes.Count(s=>s==2)>=2&&paced.Spokes.Count(s=>s==2)<paced.Spokes.Count);
        Check(paced.Spokes.Any(s=>s==0)&&!paced.ChecksFinished,"fast scan visibly reveals intermediate progress instead of jumping to full");
        ((StartupAnimationVisual)paced.FindName("Scene")).Seek(1.6);paced.UpdateLayout();Render(paced,"startup-paced-progress");
        await paced.Pending;
        Check(paced.ChecksFinished&&paced.Spokes.All(s=>s==2),"paced presentation finishes with the exact actual report");paced.Close();

        var pacedFailure=new StartupAnimationWindow(()=>[Entry(target)],(_,_,_)=>Report(false),TimeSpan.FromMilliseconds(330)){CloseWhenReady=false};
        pacedFailure.Show();await Wait(()=>pacedFailure.ScanFinished);
        Check(!pacedFailure.ChecksFinished&&!((FrameworkElement)pacedFailure.FindName("FailurePanel")).IsVisible,
            "failure presentation waits for sequential results without showing false compatibility");
        await pacedFailure.Pending;
        Check(pacedFailure.Spokes[4]==3&&((FrameworkElement)pacedFailure.FindName("FailurePanel")).IsVisible,
            "paced reveal preserves the failing interface and diagnostic panel");pacedFailure.Close();

        var closing=new StartupAnimationWindow(()=>[Entry(target)],(_,_,_)=>Report(true),TimeSpan.FromSeconds(2)){CloseWhenReady=false};
        closing.Show();await Wait(()=>closing.ScanFinished);closing.Close();await closing.Pending;
        Check(!closing.IsVisible&&!closing.ChecksFinished,"closing during progress animation cancels pending presentation promptly");
    }
}
