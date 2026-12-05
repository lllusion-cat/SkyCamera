using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task CompatibilityUi()
    {
        await StartupCompatibilityUi();
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(100);
        var camera=(await VisiblePage<CameraPage>(window));
        Check(camera.FindName("CompatibilityCard")==null,"main camera page has no compatibility card");
        var toggle=(FeatureStateButton)camera.FindName("InjectionSwitch");
        var first=new GameProcessIdentity(19401,1234,"Sky","C:/compatibility/a/Sky.exe","");
        var second=first with{ProcessId=19402,ImagePath="C:/compatibility/b/Sky.exe"};
        var failure=new CompatibilityReport("unknown future version",[new("render","场景合成与滤镜",false,"模块+0x123 接口锚点不匹配")]);
        var pass=new CompatibilityReport("unknown future version",[new("render","场景合成与滤镜",true,"接口通过")]);
        var native=new FakeCamera{BlockInjection=true,Compatibility=failure};
        var lease=new FakeLease();
        camera.CreateController=_=>native;camera.AcquireLease=_=>lease;
        camera.Select(first);
        var firstView=camera.Compatibility;
        Check(firstView.State==CompatibilityState.Idle,"selecting process does not write or start injection");
        ToggleFeature(toggle);await Wait(()=>native.Started);
        Check(firstView.State==CompatibilityState.Checking,"account tracks checking state while worker runs");
        native.BlockInjection=false;await Wait(()=>native.Disposed&&lease.Disposed&&!camera.InjectionActive);
        Check(firstView.State==CompatibilityState.Failed&&firstView.Title=="当前游戏版本暂不适配"
            &&firstView.Interfaces.Single().Reason.Contains("0x123"),"failed interface report survives controller cleanup in WPF");
        Check(toggle.IsEnabled&&toggle.HasError&&!camera.GameFrameRate.CanEdit,"failed validation leaves app usable and controls unavailable");
        camera.Select(second);
        Check(camera.Compatibility.State==CompatibilityState.Idle,"second account has independent compatibility state");
        camera.Select(first);
        Check(ReferenceEquals(camera.Compatibility,firstView)&&firstView.State==CompatibilityState.Failed,
            "switching accounts restores failed report for original process identity");
        native=new FakeCamera{BlockInjection=true,Compatibility=pass};lease=new FakeLease();
        ToggleFeature(toggle);await Wait(()=>native.Started);native.BlockInjection=false;
        await Wait(()=>camera.InjectionActive);
        Check(firstView.State==CompatibilityState.Passed&&firstView.Title=="已适配"&&firstView.VersionHint.Contains("unknown future"),
            "retry succeeds for unknown version when all interfaces pass");
        ToggleFeature(toggle);await Wait(()=>lease.Disposed);
        Check(firstView.State==CompatibilityState.Passed,"normal restore preserves last compatibility result");
        native=new FakeCamera{BlockInjection=true,Compatibility=pass};lease=new FakeLease();
        ToggleFeature(toggle);await Wait(()=>native.Started);ToggleFeature(toggle);
        await Wait(()=>lease.Disposed&&native.Cancelled);
        Check(firstView.State==CompatibilityState.Idle&&firstView.Title.Contains("取消"),"cancelled check can be retried without false pass");
        window.Close();await Wait(()=>!window.IsVisible);
    }
}
