using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task SkatingUi()
    {
        var window = new MainWindow(preview: true); window.Show();
        await Wait(() => All<CameraPage>(window).Any());
        var navigation = (Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        var session = (await VisiblePage<CameraPage>(window));
        var first = new GameProcessIdentity(9936, 76, "Sky", "C:/skating-ui/Sky.exe", "");
        var second = first with { ProcessId = 9937 };
        var native = new FakeCamera();
        session.CreateController = _ => native; session.AcquireLease = _ => new FakeLease(); session.Select(first);
        navigation.Navigate(typeof(CameraActionPage));
        await Wait(() => All<CameraActionPage>(window).Any());
        var page = (await VisiblePage<CameraActionPage>(window));
        var options=(Popup)page.FindName("SkatingOptionsPopup");
        var optionsButton=(Button)page.FindName("SkatingOptionsButton");
        Check(!options.IsOpen,"action options start collapsed so the page only displays the skating icon tile");
        optionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>options.IsOpen);
        var upright = (FeatureStateButton)page.FindName("UprightSwitch");
        Check(!upright.IsEnabled && upright.IsChecked != true, "upright is off by default and requires skating");
        var heading = (FeatureStateButton)page.FindName("HeadingSwitch");
        Check(((Image)page.FindName("SkatingIcon")).Source != null, "action tile loads the game silhouette with skate boots from packaged resources");
        Check(!heading.IsEnabled && heading.IsChecked != true, "heading is off by default and requires skating enabled");
        var button = (FeatureStateButton)page.FindName("SkatingSwitch");
        Check(!button.IsEnabled && button.IsChecked != true, "skating starts disabled until the selected account is injected");
        ((FeatureStateButton)session.FindName("InjectionSwitch")).IsChecked = true;
        await Wait(() => button.IsEnabled);
        var fpv = (FeatureStateButton)page.FindName("FpvSwitch");
        Check(!fpv.IsEnabled && fpv.IsChecked != true && !session.FpvRequested, "FPV remains unavailable even after injection completes");
        session.SetFpvFlight(true);
        fpv.IsChecked = true;
        await Task.Delay(150);
        Check(!session.FpvRequested && fpv.IsChecked != true && !native.Rotation.FpvFlight && !native.Rotation.Enabled && !native.SkatingRequested,
            "disabled FPV rejects both direct and routed activation without starting a rotation hook");
        ClickFeature(button); await Wait(() => native.SkatingRequested);
        Check(button.IsChecked == true && !button.IsActive, "request reaches the controller while waiting for the native emote");
        Check(heading.IsEnabled, "the direction option becomes available after enabling skating");
        ClickFeature(upright); await Wait(() => native.SkatingUprightRequested);
        Check(upright.IsChecked == true && !upright.IsActive && !native.SkatingHeadingRequested,
            "upright can be requested independently of heading and waits for native confirmation");
        ClickFeature(heading); await Wait(() => native.SkatingHeadingRequested);
        Check(heading.IsChecked == true && !heading.IsActive, "heading request waits for a native active action before confirming");
        native.SkatingConfirmed = true; await Wait(() => button.IsActive);
        Check(((TextBlock)page.FindName("StatusText")).Text.Contains("fixture skating active"), "game confirmation updates the action page status");
        await Wait(() => heading.IsActive && upright.IsActive);
        Check(((TextBlock)page.FindName("UprightStatusText")).Text.Contains("已保持竖直"),
            "upright confirms its own active state alongside heading");
        Check(((TextBlock)page.FindName("HeadingStatusText")).Text.Contains("已固定"), "heading confirms actual direction capture in its own status");
        options.IsOpen=false;await Task.Delay(40);
        Check(native.SkatingRequested&&native.SkatingHeadingRequested&&native.SkatingUprightRequested,
            "closing the icon menu preserves all active skating options");
        ThemeSettings.Set(ThemeChoice.Light); await Task.Delay(100); Render(window, "skating-action-page-light");
        ThemeSettings.Set(ThemeChoice.Dark); await Task.Delay(100); Render(window, "skating-action-page-dark");
        optionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Wait(()=>options.IsOpen);
        await Task.Delay(100);
        Render((FrameworkElement)page.FindName("SkatingOptionsCard"),"skating-action-options-dark");
        window.Width=window.MinWidth;window.Height=window.MinHeight;await Task.Delay(80);
        options.IsOpen=false;optionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(80);
        Render(window,"skating-action-page-small-dark");
        Render((FrameworkElement)page.FindName("SkatingOptionsCard"),"skating-action-options-small-dark");
        navigation.Navigate(typeof(DisplayPage)); await Task.Delay(80);
        Check(!options.IsOpen,"leaving the action page closes its options popup");
        Check(native.SkatingRequested, "navigating away never stops a running account's skating controller");
        session.Select(second); Check(!session.FpvRequested, "new account FPV defaults off"); Check(!session.ActionOptimization.Requested, "another account starts with skating off");
        Check(!session.ActionOptimization.UprightRequested, "another account starts with upright off");
        Check(!session.ActionOptimization.HeadingRequested, "another account also starts with heading off");
        session.Select(first); Check(session.ActionOptimization.UprightRequested, "returning preserves upright for the first account"); Check(session.ActionOptimization.HeadingRequested, "returning preserves the first account heading setting"); Check(session.ActionOptimization.Requested, "returning preserves the first account's skating request");
        navigation.Navigate(typeof(CameraActionPage));
        await Wait(() => All<CameraActionPage>(window).Any());
        Check(ReferenceEquals(page, (await VisiblePage<CameraActionPage>(window))), "the action tab reuses its page and keeps the running account settings");
        optionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Wait(()=>options.IsOpen);
        session.Select(second);
        Check(!options.IsOpen,"account switch closes the previous account action menu");
        session.Select(first);
        Check(!session.FpvRequested && !fpv.IsEnabled && !native.Rotation.FpvFlight && !native.Rotation.Enabled,
            "account switching cannot reactivate suspended FPV");
        ClickFeature(heading); await Wait(() => !native.SkatingHeadingRequested && !heading.IsActive);
        Check(native.SkatingUprightRequested && upright.IsActive, "turning heading off retains upright");
        ClickFeature(upright); await Wait(() => !native.SkatingUprightRequested && !upright.IsActive);
        Check(native.SkatingRequested && !upright.IsActive, "turning upright off retains skating");
        ClickFeature(upright); await Wait(() => native.SkatingUprightRequested);
        Check(native.SkatingRequested && !heading.IsActive, "turning direction off preserves the base skating feature");
        ClickFeature(heading); await Wait(() => native.SkatingHeadingRequested);
        session.SetSkatingOptimization(false); await Wait(() => !native.SkatingRequested && !session.ActionOptimization.Active);
        Check(!session.ActionOptimization.Active, "switching skating off clears active status and reaches native control");
        await Wait(() => !native.SkatingHeadingRequested && !heading.IsActive);
        Check(!heading.IsEnabled && !session.ActionOptimization.HeadingRequested, "disabling skating clears its direction request and confirmation");
        await Wait(() => !native.SkatingUprightRequested && !upright.IsActive);
        Check(!upright.IsEnabled && !session.ActionOptimization.UprightRequested, "disabling skating clears upright request and confirmation");
        window.Close(); await Wait(() => !window.IsVisible);
        Check(native.Disposed && !native.SkatingRequested, "closing drains the session and releases skating state");
    }
}
