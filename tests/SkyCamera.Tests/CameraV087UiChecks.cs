using System.IO;
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task ResetFromUserConfiguration(MainWindow window,CameraConfigArea area)
    {
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        navigation.Navigate(typeof(CameraSettingsPage));await Task.Delay(60);
        var settings=await VisiblePage<CameraSettingsPage>(window);
        ((ComboBox)settings.FindName("ResetConfigArea")).SelectedIndex=(int)area;
        ((Button)settings.FindName("ResetConfigButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        navigation.Navigate(typeof(CameraFilterPage));await Task.Delay(60);
    }
    private static async Task V087Ui()
    {
        string folder=Path.Combine(Output,"v087-ui",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var store=new CameraUserConfigStore(Path.Combine(folder,"Config","user-config.json"));
        store.Save(new(){Professional=new(){Temperature=7300,Contrast=17},Zoom=new(false,87,170),GameFps=165});
        var window=new MainWindow(preview:true){GuideStore=new(Path.Combine(folder,"guide.txt"))};
        window.Show();await Task.Delay(100);
        var camera=(await VisiblePage<CameraPage>(window));camera.ConfigureUserStore(store);
        var account=new GameProcessIdentity(48701,871,"Sky","C:/v087-a/Sky.exe","");
        var second=account with {ProcessId=48702,CreatedFileTime=872,ImagePath="C:/v087-b/Sky.exe"};
        var native=new FakeCamera{InCamera=true,InDrone=true};
        var other=new FakeCamera{InCamera=true,InDrone=true};
        camera.AcquireLease=_=>new FakeLease();camera.CreateController=t=>t==account?native:other;
        camera.CreateRouteStore=t=>new(t,Path.Combine(folder,"routes"));
        
        var guide=(FrameworkElement)window.FindName("GuideCard");
        var title=(TextBlock)window.FindName("GuideTitle");
        var next=(Button)window.FindName("GuideNext");
        window.ShowStartupGuide();
        Check(guide.IsVisible&&title.Text.Contains("选择游戏进程")&&!next.IsEnabled&&!native.Started,
            "first-run guide waits for process selection without creating a controller");
        camera.Select(account);
        Check(title.Text.Contains("进入游戏相机")&&next.IsEnabled&&camera.Professional.Temperature==7300
            &&camera.Professional.Contrast==17&&camera.SmoothZoom.Settings.Strength==87&&!camera.InjectionActive
            &&!camera.Professional.Enabled&&!camera.SmoothZoom.Settings.Enabled,
            "process selection restores Config values with all controls inactive and advances the guide");
        next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(title.Text.Contains("开启注入相机")&&!next.IsEnabled&&!native.Started,
            "viewfinder guide step still requires an explicit injection click");
        Render(window,"v087-guide-light");
        ClickFeature((FeatureStateButton)camera.FindName("InjectionSwitch"));
        await Wait(()=>camera.InjectionActive&&title.Text.Contains("已就绪"));
        Check(window.GuideStore.Seen&&next.IsEnabled&&!native.DroneEnabled&&!native.Professional.Enabled
            &&!native.GameFpsEnabled&&!native.RecordingEnabled&&!native.Motion.Active,
            "confirmed injection completes the guide without activating saved feature switches");
        next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));window.ShowStartupGuide();
        Check(guide.Visibility==Visibility.Collapsed,"completed guide does not reopen automatically");
        window.ShowStartupGuide(false);Check(guide.IsVisible,"settings can reopen the completed guide");
        ((Button)window.FindName("GuideSkip")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        camera.SetProfessional(camera.Professional with{Enabled=true,Temperature=8200,Contrast=29});
        camera.SetMotion(camera.MotionControls.Settings with{Cinematic=true,Smoothness=81,MovementRate=160});
        await Wait(()=>native.Professional.Temperature==8200&&native.Motion.Cinematic);
        var resetCurve=CameraToneCurve.Identity.Insert(430,680,out _);
        camera.SetShootingEffect(CameraFilter.FishEye);
        camera.SetProfessional(camera.Professional with{HueDegrees=35,HslSaturation=15,RedCurve=resetCurve,EffectStrength=77});
        await ResetFromUserConfiguration(window,CameraConfigArea.Hsl);
        await Wait(()=>!native.Professional.HasHsl);
        Check(camera.Professional.Enabled&&camera.Professional.Temperature==8200&&camera.Professional.RedCurve==resetCurve
            &&camera.Professional.ShootingEffect==CameraFilter.FishEye,
            "migrated HSL reset runs from settings and preserves active exposure and curves");
        await ResetFromUserConfiguration(window,CameraConfigArea.RedCurve);
        await Wait(()=>!native.Professional.HasCurves);
        Check(camera.Professional.Enabled&&camera.Professional.Temperature==8200&&camera.MotionControls.Settings.Cinematic,
            "migrated channel reset preserves active grading, motion and unrelated parameters");
        camera.FlushConfig();
        var saved=new CameraUserConfigStore(store.FilePath).Load();
        Check(saved.Professional.Temperature==8200&&saved.Professional.Contrast==29&&saved.Motion.Smoothness==81
            &&saved.Motion.MovementRate==160&&!saved.Motion.Cinematic&&!saved.Professional.Enabled,
            "live parameter edits automatically persist values while stripping active feature state");
        string exported=Path.Combine(folder,"export.skyconfig");camera.ExportConfig(exported);
        bool blocked=false;try{camera.ImportConfig(exported);}catch(InvalidOperationException){blocked=true;}
        Check(blocked&&camera.InjectionActive,"Config import refuses active accounts before changing the profile");
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        navigation.Navigate(typeof(CameraMotionPage));await Task.Delay(100);
        var motion=(await VisiblePage<CameraMotionPage>(window));
        ((CheckBox)motion.FindName("ShowWorldRoute")).IsChecked=true;
        ((CheckBox)motion.FindName("ShowWorldCameras")).IsChecked=true;
        await Wait(()=>native.VisualPath&&native.VisualCameras);
        Check(ReferenceEquals(native.VisualRoute,camera.Routes.Route),
            "world route and camera display toggles reach the selected account's worker with the current route");
        var retainedRoute=camera.Routes.Route;var retainedTracks=camera.RouteTracks.Items.Length;
        camera.ResetUserConfig(CameraConfigArea.Professional);
        await Wait(()=>native.Professional.Temperature==6500&&!native.Professional.Enabled);
        Check(camera.MotionControls.Settings.Cinematic&&camera.Professional.Contrast==0
            &&camera.Professional.ShootingEffect==CameraFilter.FishEye&&camera.Professional.EffectStrength==77
            &&ReferenceEquals(camera.Routes.Route,retainedRoute)&&camera.RouteTracks.Items.Length==retainedTracks,
            "professional reset reaches the active controller, retains motion and never deletes route data");
        await ResetFromUserConfiguration(window,CameraConfigArea.ShootingEffects);
        await Wait(()=>!native.Professional.HasEffect);
        Check(camera.SelectedEffect==CameraFilter.Impact&&camera.Professional.EffectStrength==CameraFilters.DefaultStrength,
            "shooting effect defaults clear activation and restore the independent picker and strength");
        camera.Select(second);ClickFeature((FeatureStateButton)camera.FindName("InjectionSwitch"));
        await Wait(()=>camera.InjectionActive);camera.SetMotion(camera.MotionControls.Settings with{Cinematic=true,Smoothness=67});
        await Wait(()=>other.Motion.Cinematic);
        camera.Select(account);camera.ResetUserConfig(CameraConfigArea.Motion);
        await Wait(()=>!native.Motion.Active);
        Check(other.Motion.Cinematic&&camera.MotionControls.Settings.FocusDistance==50,
            "motion defaults reset the selected account and leave another running account's control unchanged");
        camera.SetProfessional(camera.Professional with{Temperature=8200,Contrast=29});
        Render(window,"v087-route-options-light");
        camera.Select(second);
        Check(!camera.RouteVisualSettings.Path&&!camera.RouteVisualSettings.Cameras,
            "world visualization toggles remain isolated between game accounts");
        camera.Select(account);Check(camera.RouteVisualSettings.Path&&camera.RouteVisualSettings.Cameras,
            "returning to an account preserves both world visualization requests");
        Check(await camera.StopAsync(),"Config and visualization test drains all workers and releases camera ownership");
        camera.ImportConfig(exported);
        Check(camera.Professional.Temperature==8200&&!camera.Professional.Enabled&&!camera.MotionControls.Settings.Active
            &&!camera.InjectionActive,"successful Config import restores parameters without resuming any feature");
        navigation.Navigate(typeof(CameraSettingsPage));await Task.Delay(60);
        var settings=(await VisiblePage<CameraSettingsPage>(window));
        Check(((TextBox)settings.FindName("ConfigPathText")).Text==store.FilePath,
            "settings reports the same Config path used by automatic persistence");
        Check(((TextBlock)settings.FindName("UserConfigTitle")).Text=="用户配置"
            &&((ComboBox)settings.FindName("ResetConfigArea")).Items.Count==Enum.GetValues<CameraConfigArea>().Length,
            "user configuration is renamed and retains every migrated reset choice including HSL and curve channels");
        ((ComboBox)settings.FindName("ResetConfigArea")).SelectedIndex=0;
        ((Button)settings.FindName("ResetConfigButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(camera.Professional.Temperature==6500&&camera.Professional.Contrast==0
            &&camera.RouteTracks.Items.Length==retainedTracks&&ReferenceEquals(camera.Routes.Route,retainedRoute),
            "full Config defaults retain named tracks and keyframes after all controllers are stopped");
        Check(new CameraUserConfigStore(store.FilePath).Load()==new CameraUserPreferences().Normalize(),
            "full defaults are persisted for the next application launch");
        ThemeSettings.Set(ThemeChoice.Dark);window.Width=window.MinWidth;window.Height=window.MinHeight;
        Render(window,"v087-config-small-dark");
        foreach(var pageType in new[]{typeof(CameraPage),typeof(CameraFilterPage),typeof(DisplayPage),typeof(CameraMotionPage)}){
            navigation.Navigate(pageType);
            await Wait(()=>All<Page>(window).Any(p=>p.GetType()==pageType&&p.IsVisible));
            var current=All<Page>(window).First(p=>p.GetType()==pageType&&p.IsVisible);
            Check(All<Button>(current).All(b=>b.Content is not string label||!label.Contains("默认值")&&!label.StartsWith("重置")),
                "parameter reset actions are centralized rather than duplicated on "+pageType.Name);
        }
        window.Close();await Task.Delay(100);
    }
}
