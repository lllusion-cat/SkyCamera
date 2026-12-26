using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task RotationUi()
    {
        var target=new GameProcessIdentity(9876,1234,"Sky","C:/rotation-ui/Sky.exe","");
        var other=target with{ProcessId=9877};
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(100);
        var page=(await VisiblePage<CameraPage>(window));page.ShowFeatureOptions("Rotation");
        var first=new FakeCamera();var second=new FakeCamera();
        page.CreateController=t=>t.ProcessId==target.ProcessId?first:second;page.AcquireLease=_=>new FakeLease();page.Select(target);
        var injection=(FeatureStateButton)page.FindName("InjectionSwitch");
        var enabled=(FeatureStateButton)page.FindName("RotationSwitch");
        var smooth=(FeatureStateButton)page.FindName("RotationSmoothSwitch");
        var strength=(Slider)page.FindName("RotationStrengthSlider");
        Check(!enabled.IsEnabled && !smooth.IsEnabled && !strength.IsEnabled && page.Rotation==CameraRotation.Default,
            "rotation controls are off and gated before injection");
        injection.IsChecked=true;await Wait(()=>page.GameFrameRate.CanEdit);
        Check(enabled.IsEnabled && !smooth.IsEnabled && !strength.IsEnabled,"global rotation can be enabled outside photography but its child controls require the parent");
        enabled.IsChecked=true;await Wait(()=>first.Rotation.Enabled);
        Check(smooth.IsEnabled && !strength.IsEnabled && !first.Rotation.Smooth,"default enabled rotation uses immediate control");
        smooth.IsChecked=true;strength.Value=87;await Wait(()=>first.Rotation.Smooth && first.Rotation.Strength==87);
        await Wait(()=>enabled.IsActive && smooth.IsActive);
        first.SuppressFeatureConfirmation=true;await Wait(()=>!enabled.IsActive && !smooth.IsActive);
        Check(enabled.IsChecked==true && smooth.IsChecked==true,"rotation waits for actual confirmation even with both switches requested");
        first.SuppressFeatureConfirmation=false;await Wait(()=>enabled.IsActive && smooth.IsActive);
        Check(strength.IsEnabled && ((TextBlock)page.FindName("RotationStrengthText")).Text=="87%","smooth rotation publishes its normalized strength on the account worker");
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        navigation.Navigate(typeof(CameraMotionPage));await Task.Delay(100);navigation.Navigate(typeof(CameraPage));await Task.Delay(100);
        Check(ReferenceEquals(page,(await VisiblePage<CameraPage>(window))) && first.Rotation.Strength==87,"navigation retains the rotation settings and worker");
        page.ShowFeatureOptions("Rotation");
        var scroll=(ScrollViewer)page.FindName("FeatureOptionsScroll");scroll.ScrollToVerticalOffset(450);await Task.Delay(100);
        ThemeSettings.Set(ThemeChoice.Light);Render(window,"rotation-light");
        ThemeSettings.Set(ThemeChoice.Dark);Render(window,"rotation-dark");
        window.Width=window.MinWidth;window.Height=window.MinHeight;await Task.Delay(100);scroll.ScrollToVerticalOffset(520);await Task.Delay(100);Render(window,"rotation-small-dark");
        scroll.ScrollToBottom();await Task.Delay(100);Render(window,"rotation-small-bottom");
        scroll.UpdateLayout();
        Check(scroll.ViewportHeight>0 && (scroll.ScrollableHeight==0 || scroll.VerticalOffset>0),
            "rotation child settings fit or scroll within their popup at minimum window size");
        page.Select(other);Check(page.Rotation==CameraRotation.Default && !enabled.IsEnabled && first.Rotation.Enabled,"new accounts start off while the original rotation remains running");
        injection.IsChecked=true;await Wait(()=>page.GameFrameRate.CanEdit);enabled.IsChecked=true;await Wait(()=>second.Rotation.Enabled);
        page.Select(target);Check(enabled.IsChecked==true && smooth.IsChecked==true && strength.Value==87,"switching back restores independent rotation settings");
        enabled.IsChecked=false;await Wait(()=>!first.Rotation.Enabled);
        Check(!smooth.IsEnabled && !strength.IsEnabled && page.Rotation.Strength==87 && second.Rotation.Enabled,"disabling one account gates its children and preserves its preference without changing another account");
        first.FailRestore=true;injection.IsChecked=false;await Wait(()=>!page.GameFrameRate.CanEdit && ((TextBlock)page.FindName("StatusText")).Text.Contains("恢复失败"));
        Check(page.Rotation.Smooth && page.Rotation.Strength==87 && !first.Disposed,"a failed restore retains rotation settings and controller ownership for retry");
        first.FailRestore=false;injection.IsChecked=false;await Wait(()=>first.Disposed && page.Rotation==CameraRotation.Default);
        Check(page.Rotation==CameraRotation.Default,"successful restore resets account rotation controls to defaults");
        window.Close();await Wait(()=>!window.IsVisible);Check(second.Disposed,"closing drains the other account worker before releasing ownership");
        ThemeSettings.Set(ThemeChoice.Light);
    }
}
