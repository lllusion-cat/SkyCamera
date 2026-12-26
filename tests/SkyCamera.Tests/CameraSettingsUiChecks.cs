using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task SettingsUi()
    {
        ThemeSettings.Initialize(System.IO.Path.Combine(Output,"settings-ui-theme.json"));ThemeSettings.Set(ThemeChoice.Light);
        await UpdateInfoUi();
        string mediaSettingsFile=System.IO.Path.Combine(Output,"settings-media-store",Guid.NewGuid().ToString("N"),"paths.json");
        var mediaStore=new CameraMediaPathStore(mediaSettingsFile);
        var window=new MainWindow(preview:true,mediaStore:mediaStore);window.Show();await Task.Delay(150);
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        var camera=(await VisiblePage<CameraPage>(window));
        var locked=(FeatureStateButton)camera.FindName("DroneDetachSwitch");
        var injection=(FeatureStateButton)camera.FindName("InjectionSwitch");
        var toast=(FrameworkElement)window.FindName("DroneToast");
        Check(navigation.FooterMenuItems.Count==1 && ReferenceEquals(navigation.FooterMenuItems[0],window.SettingsItem)
            && window.SettingsItem.Content.ToString()=="设置" && window.SettingsItem.Icon!=null,
            "settings gear is the sole bottom navigation item");
        Check(window.FindName("ThemePicker")==null && camera.FindName("DroneSwitch")==null
            && camera.FindName("DroneOptionsButton")==null && locked.IsVisible,
            "top-bar theme and visible drone unlock are removed while drone lock occupies the feature row");
        navigation.Navigate(typeof(CameraSettingsPage));await Task.Delay(80);
        var settings=(await VisiblePage<CameraSettingsPage>(window));
        Check(settings.FindName("DebugSwitch") is CheckBox { IsChecked: false }
            && settings.FindName("DebugPathText") is TextBox { IsReadOnly: true }
            && settings.FindName("OpenDebugFolderButton") is Button,
            "settings exposes an off-by-default debug switch, copyable session path and folder shortcut");
        Check(((TextBox)settings.FindName("DebugPathText")).Text.EndsWith("SkyCameraLog"),
            "debug directory is anchored beside the executable rather than the working directory");
        var picker=(ComboBox)settings.FindName("ThemePicker");
        var detect=(Button)settings.FindName("DetectMediaButton");
        var photos=(TextBox)settings.FindName("PhotoPathText");var videos=(TextBox)settings.FindName("VideoPathText");
        var openPhotos=(Button)settings.FindName("OpenPhotosButton");var openVideos=(Button)settings.FindName("OpenVideosButton");
        var saveMedia=(Button)settings.FindName("SaveMediaButton");
        Check(window.Icon!=null && window.Title.Contains(AppInformation.Version)
            && AppInformation.Version==typeof(MainWindow).Assembly.GetName().Version!.ToString(4)
            && ((TextBlock)settings.FindName("VersionText")).Text=="程序版本 "+AppInformation.Version,
            "executable metadata, window title and about page consistently identify the full product version");
        Check(((TextBlock)settings.FindName("AuthorText")).Text=="sky.柠檬气泡"
            && ((TextBlock)settings.FindName("DouyinText")).Text=="sky.柠檬气泡"
            && ((TextBlock)settings.FindName("FrameworkText")).Text.Contains(".NET 10 · WPF · WPF UI 4.3.0"),"about page shows the requested author, Douyin account and actual application frameworks");
        Check(!detect.IsEnabled && !openPhotos.IsEnabled && !openVideos.IsEnabled && !photos.IsReadOnly && !videos.IsReadOnly && !saveMedia.IsEnabled,
            "media discovery requires a game while manual path editing is available before connection");
        photos.Text=System.IO.Path.Combine(Output,"manual-photo-path");
        Check(saveMedia.IsEnabled && !openPhotos.IsEnabled,"unsaved path edits enable save without opening a stale saved folder");
        saveMedia.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!saveMedia.IsEnabled && new CameraMediaPathStore(mediaSettingsFile).Load("").Photos==photos.Text,
            "manual path save works without a running game and immediately persists to disk");
        var updates=(Button)settings.FindName("UpdateInfoButton");
        Window updateOwner=null;settings.ShowUpdates=owner=>updateOwner=owner;
        updates.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(ReferenceEquals(updateOwner,window),"settings update information button opens its dialog for the current window");
        Check(picker.Items.Count==3 && picker.SelectedIndex==(int)ThemeSettings.Current,"settings owns the existing three theme choices");
        picker.SelectedIndex=2;await Task.Delay(60);Check(ThemeSettings.Current==ThemeChoice.Dark,"settings color selector applies dark theme immediately");
        window.Width=window.MinWidth;window.Height=window.MinHeight;Render(window,"settings-small-dark");
        var settingsScroll=(ScrollViewer)settings.Content;
        settingsScroll.ScrollToEnd();await Task.Delay(60);Render(window,"settings-about-small-dark");
        Check(settingsScroll.ViewportHeight>0 && settingsScroll.ScrollableHeight>0 && settingsScroll.VerticalOffset>0,"settings remains scrollable with media and about cards at minimum window size");
        settingsScroll.ScrollToTop();
        picker.SelectedIndex=1;await Task.Delay(60);Render(window,"settings-small-light");
        settingsScroll.ScrollToEnd();await Task.Delay(60);Render(window,"settings-about-small-light");settingsScroll.ScrollToTop();
        navigation.Navigate(typeof(CameraPage));await Task.Delay(60);
        Check(!locked.IsEnabled && toast.Visibility==Visibility.Collapsed,"unconnected hidden entry cannot activate drone or display a success toast");
        var missing=new FakeCamera { Ownership=CameraDroneOwnership.NotOwned,InCamera=true,InDrone=true,SuppressFeatureConfirmation=true };
        var owned=new FakeCamera { Ownership=CameraDroneOwnership.Owned,InCamera=true,InDrone=true };
        var a=new GameProcessIdentity(44881,1,"Sky","C:/settings-a/Sky.exe","");
        var b=new GameProcessIdentity(44882,2,"Sky","C:/settings-b/Sky.exe","");
        camera.CreateController=t=>t==a?missing:owned;camera.AcquireLease=_=>new FakeLease();camera.Select(a);
        string mediaRoot=System.IO.Path.Combine(Output,"settings-media",Guid.NewGuid().ToString("N"));
        string photoFolder=System.IO.Path.Combine(mediaRoot,"照片"),videoFolder=System.IO.Path.Combine(mediaRoot,"视频");
        System.IO.Directory.CreateDirectory(photoFolder);System.IO.Directory.CreateDirectory(videoFolder);
        settings.DetectPaths=_=>new(photoFolder,videoFolder);
        await settings.DetectMediaAsync();
        Check(photos.Text==photoFolder && videos.Text==videoFolder && detect.IsEnabled && openPhotos.IsEnabled && openVideos.IsEnabled,"selected account detects both media paths without enabling camera injection");
        Check(new CameraMediaPathStore(mediaSettingsFile).Load(a.ImagePath)==new CameraMediaPaths(photoFolder,videoFolder),
            "successful automatic detection persists both directories without an extra save click");
        string manualPhoto=System.IO.Path.Combine(mediaRoot,"手动 照片");System.IO.Directory.CreateDirectory(manualPhoto);
        photos.Text=manualPhoto;await Task.Delay(100);
        Check(photos.Text==manualPhoto && saveMedia.IsEnabled,"periodic status refresh preserves an unsaved manual media draft");
        saveMedia.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(new CameraMediaPathStore(mediaSettingsFile).Load(a.ImagePath).Photos==manualPhoto && !saveMedia.IsEnabled,
            "manual save updates only the selected installation and clears the unsaved state");
        photos.Text="relative-folder";saveMedia.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(((TextBlock)settings.FindName("MediaNotice")).Text.Contains("保存失败")
            && new CameraMediaPathStore(mediaSettingsFile).Load(a.ImagePath).Photos==manualPhoto,"invalid manual path leaves the last successful save intact");
        settings.DetectPaths=_=>new(photoFolder,videoFolder);await settings.DetectMediaAsync();
        settings.DetectPaths=_=>new();await settings.DetectMediaAsync();
        Check(photos.Text==photoFolder && videos.Text==videoFolder && mediaStore.Load(a.ImagePath)==new CameraMediaPaths(photoFolder,videoFolder),
            "missing detection results preserve previously saved photo and video paths");
        settings.DetectPaths=_=>new(manualPhoto,"");await settings.DetectMediaAsync();
        Check(mediaStore.Load(a.ImagePath)==new CameraMediaPaths(manualPhoto,videoFolder),
            "partial detection saves discovered directory while preserving the other saved directory");
        settings.DetectPaths=_=>new(photoFolder,videoFolder);await settings.DetectMediaAsync();
        var opened=new List<string>();settings.OpenFolder=path=>opened.Add(path);
        openPhotos.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));openVideos.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(opened.SequenceEqual(new[]{photoFolder,videoFolder}),"folder icons open the exact detected photo and video directories");
        using(var entered=new ManualResetEventSlim())using(var release=new ManualResetEventSlim()){
            settings.DetectPaths=_=>{entered.Set();if(!release.Wait(TimeSpan.FromSeconds(5)))throw new TimeoutException();return new(photoFolder,videoFolder);};
            var pending=settings.DetectMediaAsync();await Wait(()=>entered.IsSet);
            camera.Select(b);release.Set();await pending;
            Check(photos.Text=="" && videos.Text=="" && !openPhotos.IsEnabled && detect.IsEnabled,"late path detection cannot overwrite another account after selection changes");
            Check(mediaStore.Load(b.ImagePath)==new CameraMediaPaths(),"stale detection results cannot persist into a different installation");
        }
        camera.Select(a);
        Check(photos.Text==photoFolder && videos.Text==videoFolder,"returning to the selected installation restores only its own media paths");
        settings.DetectPaths=_=>throw new System.IO.IOException("fixture inaccessible");await settings.DetectMediaAsync();
        Check(detect.IsEnabled && ((TextBlock)settings.FindName("MediaNotice")).Text.Contains("识别失败"),"media discovery reports access errors and remains retryable");
        settings.DetectPaths=_=>new(photoFolder,videoFolder);await settings.DetectMediaAsync();
        void Middle(uint timestamp)=>window.SettingsGesture(MouseButton.Middle,timestamp,new Point(12,12));
        Middle(100);Middle(200);Check(!camera.HiddenDroneRequested,"middle double-click before injection leaves hidden entry off");
        ClickFeature(injection);await Wait(()=>camera.InjectionActive);
        using(var entered=new ManualResetEventSlim())using(var release=new ManualResetEventSlim()){
            settings.DetectPaths=_=>{entered.Set();if(!release.Wait(TimeSpan.FromSeconds(5)))throw new TimeoutException();return new(photoFolder,videoFolder);};
            var pending=settings.DetectMediaAsync();await Wait(()=>entered.IsSet);await Task.Delay(300);release.Set();await pending;
            Check(photos.Text==photoFolder && detect.IsEnabled,"camera status refresh does not cancel in-flight media detection or leave the detect button stuck");
        }
        Check(!locked.IsEnabled && !camera.CanUseDrone,"account without native ownership requires explicit hidden activation");
        Middle(1000);Check(!camera.HiddenDroneRequested,"one middle click does not enable drone");
        Middle(1600);Check(!camera.HiddenDroneRequested,"slow middle clicks do not enable drone");
        window.SettingsGesture(MouseButton.Left,1650,new Point(12,12));Middle(1700);
        Check(!camera.HiddenDroneRequested,"another mouse button breaks a pending middle-click pair");
        Middle(1800);await Wait(()=>missing.DroneEnabled);
        Check(camera.HiddenDroneRequested && !locked.IsEnabled && toast.Visibility==Visibility.Collapsed,
            "hidden request waits for native readback before enabling related controls or claiming success");
        missing.SuppressFeatureConfirmation=false;await Wait(()=>locked.IsEnabled && toast.Visibility==Visibility.Visible);
        Check(((TextBlock)window.FindName("DroneToastText")).Text=="无人机已启用，记得周年庆去补票呦~" && !toast.IsHitTestVisible,
            "confirmed hidden entry displays the exact noninteractive reminder");
        Render(window,"settings-drone-toast-light");await Task.Delay(2100);
        Check(toast.Visibility==Visibility.Visible,"success reminder remains visible before its 2.5 second deadline");
        await Wait(()=>toast.Visibility==Visibility.Collapsed);
        Check(camera.CanUseDrone && missing.DroneEnabled,"reminder expiry does not disable the account's drone");
        ClickFeature(locked);await Wait(()=>missing.DroneDetached);ClickFeature(locked);await Wait(()=>!missing.DroneDetached);
        Middle(3000);camera.Select(b);Middle(3100);
        Check(!camera.HiddenDroneRequested && toast.Visibility==Visibility.Collapsed,"account switch cannot complete another account's middle-click pair or inherit its toast");
        ClickFeature(injection);await Wait(()=>camera.InjectionActive && locked.IsEnabled);
        Check(!owned.DroneEnabled && !camera.HiddenDroneRequested && camera.CanUseDrone,
            "native drone ownership unlocks related controls without writing a temporary enable request");
        ClickFeature(locked);await Wait(()=>owned.DroneDetached);Check(!owned.DroneEnabled,"owned drone lock operates without enabling hidden gate");
        owned.Ownership=CameraDroneOwnership.Unknown;await Wait(()=>!locked.IsEnabled);
        Check(!camera.CanUseDrone,"unknown ownership suspends related controls instead of assuming ownership");
        owned.Ownership=CameraDroneOwnership.Owned;await Wait(()=>locked.IsEnabled);
        camera.Select(a);Check(camera.HiddenDroneRequested && camera.CanUseDrone && !owned.DroneEnabled,"returning to account restores only its own confirmed hidden entry");
        // Exercise the registered routed event rather than only the gesture helper.
        ThemeSettings.Set(ThemeChoice.Dark);
        foreach(int timestamp in new[]{4000,4100})window.SettingsItem.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,timestamp,MouseButton.Middle){RoutedEvent=Mouse.PreviewMouseDownEvent});
        await Wait(()=>toast.Visibility==Visibility.Visible);Render(window,"settings-drone-toast-dark");
        navigation.Navigate(typeof(CameraSettingsPage));await Task.Delay(60);
        Check(ReferenceEquals(settings,(await VisiblePage<CameraSettingsPage>(window))) && missing.DroneEnabled,"settings navigation reuses its page without stopping account controls");
        camera.Select(b);Check(toast.Visibility==Visibility.Collapsed,"switching away dismisses another account's active reminder");
        window.Close();await Wait(()=>!window.IsVisible);
        Check(missing.Disposed && owned.Disposed,"settings and toast lifetime preserve orderly cleanup for every account");
        var restartedWindow=new MainWindow(preview:true,mediaStore:new CameraMediaPathStore(mediaSettingsFile));restartedWindow.Show();
        var restartedNavigation=(Wpf.Ui.Controls.NavigationView)restartedWindow.FindName("Navigation");
        restartedNavigation.Navigate(typeof(CameraSettingsPage));await Task.Delay(80);
        var restartedSettings=(await VisiblePage<CameraSettingsPage>(restartedWindow));
        Check(((TextBox)restartedSettings.FindName("PhotoPathText")).Text==photoFolder
            && ((TextBox)restartedSettings.FindName("VideoPathText")).Text==videoFolder
            && !((Button)restartedSettings.FindName("DetectMediaButton")).IsEnabled,
            "reopening settings restores persisted directories before selecting or injecting any game");
        restartedWindow.Close();await Wait(()=>!restartedWindow.IsVisible);
        ThemeSettings.Set(ThemeChoice.Light);
    }

    private static async Task UpdateInfoUi()
    {
        string root=System.IO.Path.Combine(Output,"updates-ui",Guid.NewGuid().ToString("N"));
        var store=new CameraUpdateNoticeStore(System.IO.Path.Combine(root,"read.json"));
        var owner=new Window{Width=760,Height=640,Title="更新信息验证"};owner.Show();
        var dialog=new UpdateInformationWindow(store){Owner=owner};
        Check(!store.HasSeen(AppInformation.Version),"constructing the update window does not prematurely mark its content read");
        dialog.Show();await Wait(()=>store.HasSeen(AppInformation.Version));
        var renderedLog = ((TextBlock)dialog.FindName("UpdateLogText")).Text;
        var headings = CameraUpdateInfo.Changelog.Split('\n').Where(line => line.StartsWith("## ")).Select(line => line[3..].Trim()).ToArray();
        Check(headings.Length == 3 && headings.All(title => renderedLog.Contains(title)) && renderedLog.Contains("• ")
            && ((TextBlock)dialog.FindName("UpdateVersionText")).Text.Contains(AppInformation.Version),
            "update dialog renders its bundled release text before recording the first display");
        Render(dialog,"update-info-light");
        ThemeSettings.Set(ThemeChoice.Dark);await Task.Delay(60);Render(dialog,"update-info-dark");
        dialog.Width=dialog.MinWidth;dialog.Height=dialog.MinHeight;
        var scroll=(ScrollViewer)dialog.FindName("UpdateScroll");scroll.ScrollToEnd();await Task.Delay(60);
        Check(scroll.ScrollableHeight>0 && scroll.VerticalOffset>0,"update log remains scrollable at minimum window size");
        Render(dialog,"update-info-small-dark");
        ((Button)dialog.FindName("CloseUpdateButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!dialog.IsVisible && owner.IsVisible,"closing update information leaves the application window open");
        Check(!CameraUpdateInfo.Show(owner,onlyIfNew:true,store:new CameraUpdateNoticeStore(System.IO.Path.Combine(root,"read.json"))),
            "subsequent startup skips an already displayed version");
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(60)};
        bool manualShown=false;
        timer.Tick+=(_,_)=>{
            var shown=Application.Current.Windows.OfType<UpdateInformationWindow>().FirstOrDefault();
            if(shown?.IsLoaded!=true)return;
            manualShown=true;timer.Stop();shown.Close();
        };
        timer.Start();Check(CameraUpdateInfo.Show(owner,store:store) && manualShown,"manual update information remains accessible after the first-launch notice is consumed");
        string blocked=System.IO.Path.Combine(root,"blocked");System.IO.File.WriteAllText(blocked,"not a directory");
        var failed=new UpdateInformationWindow(new CameraUpdateNoticeStore(System.IO.Path.Combine(blocked,"read.json"))){Owner=owner};
        failed.Show();await Wait(()=>((TextBlock)failed.FindName("UpdateSaveNotice")).Text.Length>0);
        Check(failed.IsVisible,"failed read-marker persistence reports the limitation without closing the release window");failed.Close();
        owner.Close();ThemeSettings.Set(ThemeChoice.Light);
    }
}
