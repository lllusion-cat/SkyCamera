using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task MotionWorkspaceUi()
    {
        ThemeSettings.Set(ThemeChoice.Light);
        var window = new MainWindow(preview: true); window.Show(); await Task.Delay(100);
        var camera = (await VisiblePage<CameraPage>(window));
        var native = new FakeCamera { InCamera = true, InDrone = true };
        camera.CreateController = _ => native; camera.AcquireLease = _ => new FakeLease();
        var account = new GameProcessIdentity(43876, 12345, "Sky", "C:/motion-workspace/Sky.exe", "");
        string root=System.IO.Path.Combine(Output,"motion-list-"+Guid.NewGuid().ToString("N"));
        camera.CreateRouteStore=t=>new(t,root);
        camera.CreateActorRoster=()=>new(root);
        ScenePlayerEntry Actor(int slot,string uid)=>new(slot,slot==0,1,2,3,slot){Uid=uid,
            Target=new(account.ProcessId,native.Map,111,222,slot,slot==0,uid)};
        var self=Actor(0,new string('1',32));var partner=Actor(1,new string('2',32));var other=Actor(2,new string('3',32));
        ScenePlayerSnapshot Actors(params ScenePlayerEntry[] entries)=>new(){Available=true,ProcessId=account.ProcessId,MapKey=native.Map,Players=entries};
        native.ScenePlayers=Actors(self,partner,other);
        new CameraRouteStore(account,root).Save(new(Enumerable.Range(1,24).Select(i=>new CameraRoutePoint(Guid.NewGuid(),"关键帧 "+i,native.Map,native.Pose with{X=i})).ToArray()));
        camera.Select(account);
        var navigation = (Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        navigation.Navigate(typeof(CameraMotionPage)); await Task.Delay(350);
        var page = (await VisiblePage<CameraMotionPage>(window));
        FrameworkElement Find(string name) => (FrameworkElement)page.FindName(name);
        var popup = (Popup)page.FindName("MotionOptionsPopup");
        var keys = new[] { "Focus", "Movement", "Cinematic", "Breathing", "SmoothZoom" };
        void Options(string key) => ((Button)Find(key + "OptionsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Layout()
        {
            ((RadioButton)Find("KeyframePageButton")).IsChecked=true;
            window.UpdateLayout();
            Rect Bounds(string name) { var item = Find(name); return new(item.TranslatePoint(new Point(), page), item.RenderSize); }
            var preview = Bounds("RoutePreviewCard"); var library = Bounds("RouteLibraryCard");
            var inspector = Bounds("RouteInspectorCard");
            Check(preview.Right < library.Left && library.Right < inspector.Left
                && Math.Abs(preview.Top-library.Top)<1 && Math.Abs(library.Top - inspector.Top) < 1 && !Find("MotionFeaturesCard").IsVisible
                && library.Bottom <= page.ActualHeight + 1 && inspector.Bottom <= page.ActualHeight + 1
                && inspector.Right<=page.ActualWidth+1,
                "keyframe page places the route preview on the left and both full-height editors to the right");
            Check(Find("RoutePreview").ActualHeight >= 100 && library.Width >= 210 && inspector.Width >= 210,
                "route preview and both editors remain usable at this window size");
            Check(Math.Abs(Find("RoutePreview").ActualWidth-Find("RoutePreview").ActualHeight)<1
                && Math.Abs(inspector.Width/library.Width-4.0/3)<.01,
                "route viewport stays square and inspector is one third wider than the route library");
            var libraryScroll=(ScrollViewer)Find("RouteLibraryScroll");
            if(libraryScroll.ScrollableHeight<1)
            {
                Check(Math.Abs(Bounds("RouteLibraryFooter").Bottom-Bounds("RouteLibraryScroll").Bottom)<1,
                    "route actions, status and track management stay at the panel bottom when space is available");
                Check(Math.Abs(Bounds("RouteList").Bottom-Bounds("RouteLibraryFooter").Top)<1
                    &&Find("RouteList").ActualHeight>=112,
                    "the keyframe list fills the panel down to the footer without an empty spacer");
                Check(((ListBox)Find("RouteList")).Items.Count==24&&libraryScroll.ScrollableHeight<1,
                    "a full route scrolls inside the list without displacing the playback footer");
            }
            Render(window,window.Width==window.MinWidth?"route-three-columns-small-dark":"route-three-columns-light");
            ((RadioButton)Find("ManualPageButton")).IsChecked=true;window.UpdateLayout();
            var manual=Bounds("ManualPreviewCard");var rail=Bounds("MotionFeaturesCard");
            Check(!Find("RouteWorkspace").IsVisible&&manual.Right<rail.Left&&rail.Bottom<=page.ActualHeight+1
                &&Find("ManualPreview").ActualHeight>=100,"manual page has an independent 3D preview and complete feature rail");
            Check(keys.All(key => Find(key + "Tile").ActualWidth == 100 && Find(key + "Tile").ActualHeight == 70),
                "all five motion features retain their complete 100 by 70 tile size");
        }
        Layout(); Render(window, "motion-workspace-light");
        double initialListHeight=Find("RouteList").ActualHeight;
        double originalWidth=window.Width,originalHeight=window.Height;
        window.Width=1920;window.Height=1000;await Task.Delay(100);Layout();
        Check(Find("RouteList").ActualHeight>initialListHeight+150,"enlarging the window expands the usable keyframe list");
        ((RadioButton)Find("KeyframePageButton")).IsChecked=true;window.UpdateLayout();Render(window,"route-footer-enlarged-light");
        var actionNames=new[]{"Record","Enter","Up","Down","Duplicate","Delete","Play","Pause","Stop"};
        Check(actionNames.All(key=>Find("Route"+key+"Button") is Button b&&b.Content is Wpf.Ui.Controls.SymbolIcon
            &&!string.IsNullOrWhiteSpace(b.ToolTip?.ToString())
            &&System.Windows.Automation.AutomationProperties.GetName(b)==b.ToolTip.ToString()
            &&ToolTipService.GetShowOnDisabled(b)),"all nine route actions expose icons and named hover hints even when disabled");
        var actionPanel=(WrapPanel)Find("RouteActionIcons");
        Check(actionPanel.Children.Count==11&&actionNames.All(key=>actionPanel.Children.Contains(Find("Route"+key+"Button")))
            &&actionNames.Select(key=>Find("Route"+key+"Button").TranslatePoint(new Point(),actionPanel).Y).Distinct().Count()==1,
            "widening the window keeps route icons in one responsive toolbar");
        Check(new[]{"Undo","Redo"}.All(key=>Find("Route"+key+"Button") is Button b&&b.Content is Wpf.Ui.Controls.SymbolIcon
            &&actionPanel.Children.Contains(b)&&ToolTipService.GetShowOnDisabled(b)
            &&System.Windows.Automation.AutomationProperties.GetName(b).Length>0),
            "undo and redo move into the existing action toolbar with icons and accessible hints");
        Check(Find("RouteImportButton")==null&&actionPanel.Children.Contains(Find("RouteRecordButton"))
            &&((Button)Find("RouteRecordButton")).ToolTip.ToString()=="记录当前关键帧"
            &&((Wpf.Ui.Controls.SymbolIcon)((Button)Find("RouteRecordButton")).Content).Symbol==Wpf.Ui.Controls.SymbolRegular.Add24,
            "record keyframe uses a plus icon and the obsolete shot-import action is removed");
        ((RadioButton)Find("ManualPageButton")).IsChecked=true;
        window.Width=originalWidth;window.Height=originalHeight;await Task.Delay(100);
        Check(!popup.IsOpen && !popup.StaysOpen, "motion configuration dismisses on outside input");
        foreach (string key in keys)
        {
            Options(key); await Task.Delay(35);
            Check(popup.IsOpen && popup.PlacementTarget == Find(key + "Tile")
                && Find(key + "Options").Visibility == Visibility.Visible
                && keys.Where(k => k != key).All(k => Find(k + "Options").Visibility == Visibility.Collapsed)
                && ((FeatureStateButton)Find(key + "Switch")).IsChecked == false,
                "dropdown selects only its own configuration without toggling " + key);
        }
        Options("SmoothZoom");
        Check(!popup.IsOpen, "clicking the same motion dropdown closes its menu");
        ((FeatureStateButton)camera.FindName("InjectionSwitch")).IsChecked = true;
        await Wait(() => camera.GameFrameRate.CanEdit);
        var follow=(FeatureStateButton)Find("FollowSwitch");
        await Wait(()=>follow.IsEnabled);ClickFeature(follow);
        await Wait(()=>native.Motion.Follow && follow.IsActive);
        Check(!native.Motion.SmoothMovement && native.Motion.FollowMode==CameraFocusMode.Soft,"follow defaults to smooth translation and turning");
        Options("Follow");
        var picker=(ComboBox)Find("FollowActorPicker");
        Check(picker.Items.Count==3 && native.Motion.FollowActor?.Uid==self.Uid,"follow defaults to the local actor and lists even actors hidden in the preview");
        Check(camera.EditActor(partner.Uid,"演员",starred:true) && camera.EditActor(other.Uid,"演员"),"same-name actors can be marked independently");
        picker.SelectedValue=partner.Uid;
        await Wait(()=>native.Motion.FollowActor?.Uid==partner.Uid && follow.IsActive);
        Check(camera.PlayerPanel(CameraPlayerTrackOwner.Motion).Choice.Identity==null,"selecting a follow actor leaves aim alone");
        native.ScenePlayers=Actors(self,Actor(1,other.Uid));
        await Wait(()=>picker.Items.Count==2 && native.Motion.FollowActor==null && !follow.IsActive);
        Check(camera.FollowUid==partner.Uid && picker.SelectedIndex==-1 && native.Motion.Follow,"slot reuse pauses instead of switching to another actor");
        native.ScenePlayers=Actors(self,Actor(1,other.Uid),Actor(3,partner.Uid));
        await Wait(()=>native.Motion.FollowActor?.Slot==3 && follow.IsActive);
        Check((string)picker.SelectedValue==partner.Uid,"returning actor is bound by UID after a slot change");
        var relative=(System.Windows.Controls.CheckBox)Find("FollowPositionSwitch");
        var lens=(System.Windows.Controls.CheckBox)Find("FollowLensSwitch");
        var lockMode=(ComboBox)Find("FollowLensPicker");
        Check(relative.IsChecked==false && lens.IsChecked==false && !lockMode.IsEnabled,"follow locks default off");
        relative.IsChecked=true;lens.IsChecked=true;
        await Wait(()=>native.Motion.LockLens && native.Motion.RelativePosition && native.Motion.NeedsHeading);
        lockMode.SelectedIndex=1;relative.IsChecked=false;
        await Wait(()=>native.Motion.LockLens && !native.Motion.NeedsHeading && native.Motion.LensMode==FollowLensMode.Absolute);
        Check(native.Motion.FollowActor?.Uid==partner.Uid,"world lens keeps selected actor");
        lens.IsChecked=false;
        var softness=(Slider)Find("FollowSmoothnessSlider");
        Check(softness.IsEnabled && softness.Value==50,"soft mode starts at balanced smoothing");
        softness.Value=72;
        await Wait(()=>native.Motion.FollowSmoothness==72);
        ((ComboBox)Find("FollowModePicker")).SelectedIndex=0;
        await Wait(()=>native.Motion.FollowMode==CameraFocusMode.Strict && softness.IsEnabled);
        softness.Value=61;
        await Wait(()=>native.Motion.FollowSmoothness==61);
        ((ComboBox)Find("FollowModePicker")).SelectedIndex=1;
        Check(softness.IsEnabled && softness.Value==61,"switching modes preserves smoothing strength");
        await Wait(()=>native.Motion.FollowMode==CameraFocusMode.Soft);Options("Follow");
        Check(native.Motion.Follow && follow.IsActive,"soft mode keeps follow active");
        foreach (string key in keys) ClickFeature((FeatureStateButton)Find(key + "Switch"));
        await Wait(() => native.Motion.FixedPoint && native.Motion.SmoothMovement && native.Motion.Cinematic
            && native.Motion.Breathing && native.Zoom.Enabled && !native.RecordingEnabled);
        Check(!native.Motion.Follow && follow.IsChecked==false,"manual smooth movement releases follow ownership");
        Check(keys.All(key => ((FeatureStateButton)Find(key + "Switch")).IsChecked == true
            && ((FeatureStateButton)Find(key + "Switch")).IsActive && Contrast((FeatureStateButton)Find(key + "Switch")) >= 4.5),
            "real tile click events reach the account worker and preserve readable green active states");
        Options("Focus"); await Task.Delay(50);
        Render(Find("MotionOptionsCard"), "motion-workspace-options-light");
        foreach(string key in new[]{"Movement","Cinematic","SmoothZoom"})
        {
            Options(key);await Task.Delay(40);
            Render(Find("MotionOptionsCard"), "motion-rate-"+key.ToLowerInvariant()+"-light");
            Check(Find(key+"RateSlider").ActualWidth>180 && Find(key+"RateText").ActualWidth>20,
                "response rate slider and value remain readable in the "+key+" popup");
        }
        Find("MotionOptionsCard").RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(Find("MotionOptionsCard")), 0, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
        Check(!popup.IsOpen && native.Motion.FixedPoint, "Escape closes motion configuration without disabling control");
        ThemeSettings.Set(ThemeChoice.Dark); window.Width = window.MinWidth; window.Height = window.MinHeight;
        await Task.Delay(100); Layout(); Render(window, "motion-workspace-small-dark");
        ((RadioButton)Find("KeyframePageButton")).IsChecked=true;window.UpdateLayout();
        Check(actionNames.Select(key=>Find("Route"+key+"Button").TranslatePoint(new Point(),actionPanel).Y).Distinct().Count()>1
            &&actionNames.All(key=>{var b=Find("Route"+key+"Button");var p=b.TranslatePoint(new Point(),actionPanel);return p.X>=0&&p.X+b.ActualWidth<=actionPanel.ActualWidth+1;}),
            "minimum-width route icons wrap without horizontal clipping");
        ((RadioButton)Find("ManualPageButton")).IsChecked=true;window.UpdateLayout();
        Options("Focus"); await Task.Delay(50); Render(Find("MotionOptionsCard"), "motion-workspace-options-dark");
        var scroll = (ScrollViewer)Find("MotionOptionsScroll"); var libraryScroll = (ScrollViewer)Find("RouteLibraryScroll");
        double libraryOffset = libraryScroll.VerticalOffset;
        Wheel((ComboBox)Find("FocusModePicker"), -120); window.UpdateLayout();
        Check(scroll.VerticalOffset > 0 && libraryScroll.VerticalOffset == libraryOffset,
            "wheel inside a motion popup scrolls its configuration without moving the route library");
        foreach(string key in new[]{"Movement","Cinematic","SmoothZoom"})
        {
            Options(key);await Task.Delay(40);
            Render(Find("MotionOptionsCard"), "motion-rate-"+key.ToLowerInvariant()+"-small-dark");
            Check(Find(key+"RateSlider").ActualWidth>180 && Find(key+"RateText").ActualWidth>20,
                "small dark popup retains readable response rate control for "+key);
        }
        camera.Select(account with { ProcessId = account.ProcessId + 1 });
        Check(!popup.IsOpen && keys.All(key => ((FeatureStateButton)Find(key + "Switch")).IsChecked == false)
            && native.Motion.FixedPoint, "account switch dismisses stale popup and isolates its controls while the old account continues");
        camera.Select(account); Options("Movement"); navigation.Navigate(typeof(CameraPage)); await Task.Delay(70);
        Check(!popup.IsOpen && native.Motion.SmoothMovement, "leaving the motion workspace closes its menu and retains enabled motion");
        window.Close(); await Wait(() => !window.IsVisible);
        Check(native.Disposed, "motion workspace cleanup returns controller ownership to the original account");
        ThemeSettings.Set(ThemeChoice.Light);
    }
}
