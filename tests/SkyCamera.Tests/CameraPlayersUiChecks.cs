using System.IO;
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task PlayersUi()
    {
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(80);
        var session=(await VisiblePage<CameraPage>(window));
        var account=new GameProcessIdentity(43930,12345,"Sky","C:/players-ui/Sky.exe","");
        var other=account with{ProcessId=43931};
        var native=new FakeCamera{InCamera=true,InDrone=true};
        var self=new ScenePlayerEntry(0,true,0,0,0,0){SessionIdentity="self",Target=new(account.ProcessId,"CandleSpace",100,200,0,true,"self")};
        var a=new ScenePlayerEntry(1,false,2,0,0,2){SessionIdentity="a",Target=new(account.ProcessId,"CandleSpace",100,200,1,false,"a")};
        var b=new ScenePlayerEntry(2,false,3,0,0,3){SessionIdentity="b",Target=new(account.ProcessId,"CandleSpace",100,200,2,false,"b")};
        native.ScenePlayers=new(){Available=true,MapKey="CandleSpace",ProcessId=account.ProcessId,Players=[self,a,b]};
        session.CreateController=_=>native;session.AcquireLease=_=>new FakeLease();
        string root=Path.Combine(Output,"players-ui-"+Guid.NewGuid().ToString("N"));
        session.CreateRouteStore=t=>new(t,root);session.Select(account);
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");navigation.Navigate(typeof(CameraMotionPage));await Task.Delay(90);
        var page=(await VisiblePage<CameraMotionPage>(window));
        var motion=(CameraPlayerTrackingPanel)page.FindName("MotionPlayersPanel");var route=(CameraPlayerTrackingPanel)page.FindName("RoutePlayersPanel");
        T Find<T>(CameraPlayerTrackingPanel p,string name)=>(T)p.FindName(name);
        var motionList=Find<ComboBox>(motion,"PlayerPicker");var routeList=Find<ComboBox>(route,"PlayerPicker");
        Check(motion.FindName("FetchButton")==null&&route.FindName("FetchButton")==null&&motion.FindName("AliasInput")==null,
            "both tracking panels remove fetch and alias controls in favor of the shared actors page");
        ((FeatureStateButton)session.FindName("InjectionSwitch")).IsChecked=true;await Wait(()=>session.PlayerPanel(CameraPlayerTrackOwner.Motion).CanEdit);
        await Wait(()=>motionList.Items.Count==3&&routeList.Items.Count==3);
        Check(ReferenceEquals(motionList.ItemsSource,routeList.ItemsSource)&&native.PlayerReadThread!=Environment.CurrentManagedThreadId,"fetch reads the scene on the account worker and binds both panels to the same player list");
        motionList.SelectedIndex=1;session.RenamePlayer(CameraPlayerTrackOwner.Motion,"演员甲");
        Check(((CameraPlayerRow)routeList.Items[1]).Name=="演员甲","temporary rename is immediately shared by both scene player selectors");
        ClickFeature(Find<FeatureStateButton>(motion,"TrackButton"));await Wait(()=>native.PlayerRequest.Owner==CameraPlayerTrackOwner.Motion);
        session.QueueRoute(1);await Wait(()=>!session.Routes.Busy&&session.Routes.Route.Points.Length==1);
        native.Pose=native.Pose with{X=30};session.QueueRoute(1);await Wait(()=>!session.Routes.Busy&&session.Routes.Route.Points.Length==2);
        var first=session.Routes.Route.Points[0];var second=session.Routes.Route.Points[1];
        var targetPicker=(ComboBox)page.FindName("RouteTargetPicker");var follow=(ComboBox)page.FindName("RouteAimPicker");
        var path=(ComboBox)page.FindName("RoutePathPicker");var ease=(ComboBox)page.FindName("RouteEasePicker");
        var targetOptions=(Expander)page.FindName("RouteTargetOptions");
        var fixedOptions=(StackPanel)page.FindName("RouteFixedTargetPanel");
        var cameraOptions=(Expander)page.FindName("RouteCameraOptions");
        ((ScrollViewer)page.FindName("RouteInspectorScroll")).ScrollToTop();await Task.Delay(60);Render(window,"route-editor-compact-light");
        Check(page.FindName("RouteApplyButton")==null,"keyframe editor removes the Apply button");
        Check(targetOptions.Parent==cameraOptions.Parent&&((Panel)targetOptions.Parent).Children.IndexOf(targetOptions)<((Panel)cameraOptions.Parent).Children.IndexOf(cameraOptions),
            "shared target configuration appears before camera and lens settings");
        Check(!follow.IsEnabled&&route.Visibility==Visibility.Collapsed&&targetPicker.Parent==follow.Parent
            &&Grid.GetColumn(follow)==2,"target and follow share one row and no-target mode disables follow and hides player settings");
        targetPicker.SelectedIndex=2;follow.SelectedIndex=1;routeList.SelectedIndex=2;
        ((TextBox)page.FindName("RouteDurationInput")).Text="7.5";
        Check(route.FindName("BodyPicker")==null&&motion.FindName("BodyPicker")==null,
            "both tracking panels remove upper/lower presets and expose only the height slider");
        var routeHeight=Find<Slider>(route,"HeightSlider");
        Check(routeHeight.Value==2.25,"opening an existing keyframe displays its feet-relative height without changing stored aim");
        routeHeight.Value=0;
        Check(session.Routes.Route.Points[1].PlayerHeight==-1.05f,"keyframe slider zero records a foot-level target");
        routeHeight.Value=1.7;
        Check(((TextBox)page.FindName("RouteDurationInput")).Text=="7.5"&&targetPicker.SelectedIndex==2&&follow.SelectedIndex==1,
            "player and body edits preserve immediately saved duration and target-follow settings");
        var configured=session.Routes.Route.Points[1];
        Check(configured.TargetKind==CameraRouteLook.Player&&configured.PlayerIdentity=="b"&&configured.PlayerBody==CameraPlayerBody.Upper
            &&configured.PlayerHeight==.65f&&configured.Aim==CameraRouteAim.Soft&&configured.Duration==7.5f,
            "selected outgoing keyframe stores its own player, body height and soft-follow settings");
        targetOptions.IsExpanded=true;await Task.Delay(50);
        Check(Find<FeatureStateButton>(route,"TrackButton").Visibility==Visibility.Collapsed&&Find<ComboBox>(route,"FollowPicker").Visibility==Visibility.Collapsed
            &&All<CameraPlayerTrackingPanel>((DependencyObject)page.FindName("RouteLibraryCard")).Count()==0
            &&All<CameraPlayerTrackingPanel>((DependencyObject)page.FindName("RouteInspectorCard")).Single()==route,
            "route player settings live only in keyframe inspector with no duplicate global tracking switch or follow selector");
        session.SelectRoutePoint(first.Id);targetPicker.SelectedIndex=2;routeList.SelectedIndex=1;follow.SelectedIndex=0;
        Check(session.Routes.Route.Points[0].PlayerIdentity=="a"&&session.Routes.Route.Points[1]==configured
            &&native.PlayerRequest.Owner==CameraPlayerTrackOwner.Motion,"editing one keyframe neither alters another frame nor activates global route tracking");
        var saved=new CameraRouteStore(account,root).Load();
        Check(saved.Points.All(p=>p.PlayerIdentity==null)&&saved.Points[1].TargetKind==CameraRouteLook.Player&&saved.Points[1].PlayerHeight==.65f,
            "disk route preserves per-segment configuration but never reuses player identities across sessions");
        session.QueueRoute(3);await Wait(()=>!session.Routes.Busy&&session.Routes.Progress.Active&&native.PlayerRequest.Owner==CameraPlayerTrackOwner.None);
        Check(native.LastRoute.Points[0].PlayerIdentity=="a"&&native.LastRoute.Points[0].Aim==CameraRouteAim.Strict
            &&native.LastRoute.Points[1].PlayerIdentity=="b"&&native.LastRoute.Points[1].Aim==CameraRouteAim.Soft&&native.LastRoute.Target==null,
            "playback carries distinct per-keyframe player targets and releases manual ownership without rewriting saved aim");
        session.QueueRoute(6);await Wait(()=>!session.Routes.Busy&&!session.Routes.Progress.Active);
        session.SelectRoutePoint(second.Id);targetPicker.BringIntoView();await Task.Delay(50);Render(route,"player-tracking-route-light");Render(window,"player-tracking-route-workspace-light");
        targetPicker.SelectedIndex=1;
        Check(follow.IsEnabled&&route.Visibility==Visibility.Collapsed&&fixedOptions.Visibility==Visibility.Visible
            &&targetOptions.Header.ToString()=="空间目标与标记"&&targetOptions.IsEnabled&&!targetOptions.IsExpanded,
            "fixed focus switches the shared expander to spatial target and marker configuration");
        targetOptions.IsExpanded=true;await Task.Delay(100);Check(fixedOptions.IsVisible&&!route.IsVisible,"opening fixed target options shows only its own configuration");
        window.Height=1000;targetOptions.BringIntoView();await Task.Delay(100);Render(window,"route-auto-edit-fixed-light");
        targetPicker.SelectedIndex=2;
        Check(targetOptions.Header.ToString()=="空间人物追踪"&&!targetOptions.IsExpanded&&fixedOptions.Visibility==Visibility.Collapsed,
            "switching to player tracking replaces target content and collapses the shared expander");
        targetOptions.IsExpanded=true;await Task.Delay(100);Check(route.IsVisible&&!fixedOptions.IsVisible,"opening player target options shows the shared player list and body configuration");
        targetOptions.BringIntoView();await Task.Delay(100);Render(window,"route-auto-edit-player-light");
        targetPicker.SelectedIndex=0;
        Check(!follow.IsEnabled&&!targetOptions.IsEnabled&&!targetOptions.IsExpanded&&targetOptions.Header.ToString()=="无"
            &&route.Visibility==Visibility.Collapsed&&fixedOptions.Visibility==Visibility.Collapsed,
            "no-target mode grays out both follow and the empty collapsed target expander");
        targetPicker.SelectedIndex=2;path.SelectedIndex=2;Check(!ease.IsEnabled&&((TextBlock)page.FindName("RoutePathDescription")).Text.Contains("快切"),"cut mode disables easing and explains its delay then teleport behavior");
        Check(session.Routes.Route.Points[1].Path==CameraRoutePath.Cut,"cut mode persists with the selected outgoing keyframe");
        path.SelectedIndex=1;Check(ease.IsEnabled,"leaving cut mode restores the speed interpolation selector");
        ThemeSettings.Set(ThemeChoice.Dark);window.Width=window.MinWidth;window.Height=window.MinHeight;
        ((ScrollViewer)page.FindName("RouteInspectorScroll")).ScrollToTop();await Task.Delay(100);Render(window,"route-editor-compact-small-dark");
        ((FrameworkElement)page.FindName("RouteDurationInput")).BringIntoView();await Task.Delay(60);Render(window,"route-editor-compact-row-small-dark");
        targetPicker.BringIntoView();await Task.Delay(80);Render(window,"route-segment-target-small-dark");
        targetPicker.SelectedIndex=0;targetOptions.BringIntoView();await Task.Delay(100);Render(window,"route-auto-edit-none-dark");
        targetPicker.SelectedIndex=2;
        var targetBounds=targetPicker.TransformToAncestor(page).TransformBounds(new Rect(targetPicker.RenderSize));
        var followBounds=follow.TransformToAncestor(page).TransformBounds(new Rect(follow.RenderSize));
        Check(targetPicker.ActualWidth>=100&&follow.ActualWidth>=100&&Math.Abs(targetBounds.Top-followBounds.Top)<1,
            "target and follow controls stay side by side and usable at the minimum window width");
        ThemeSettings.Set(ThemeChoice.Dark);window.Width=window.MinWidth;window.Height=window.MinHeight;
        ((RadioButton)page.FindName("ManualPageButton")).IsChecked=true;
        ((Button)page.FindName("PlayersOptionsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>((System.Windows.Controls.Primitives.Popup)page.FindName("MotionOptionsPopup")).IsOpen&&motion.ActualWidth>0&&motion.ActualHeight>0);
        await Task.Delay(60);Render(motion,"player-tracking-motion-small-dark");Render((FrameworkElement)page.FindName("MotionOptionsCard"),"player-tracking-options-small-dark");Render(window,"player-tracking-workspace-small-dark");
        Check(Find<FeatureStateButton>(motion,"TrackButton").ActualWidth==100&&Find<FeatureStateButton>(motion,"TrackButton").ActualHeight==70
            &&Contrast(Find<FeatureStateButton>(motion,"TrackButton"))>=4.5,"player tracking uses the established 100 by 70 readable feature button style");
        Check(motion.ActualWidth>100&&Find<ComboBox>(motion,"PlayerPicker").ActualWidth>100,"player controls remain usable in the narrow motion rail");
        Find<Slider>(motion,"HeightSlider").Value=0;
        session.EnablePlayer(CameraPlayerTrackOwner.Motion,true);
        await Wait(()=>native.PlayerRequest.Owner==CameraPlayerTrackOwner.Motion&&native.PlayerRequest.Height==-1.05f);
        Check(Find<TextBlock>(motion,"HeightText").Text.Contains("距脚部 0.00"),"manual slider zero publishes the same foot offset and labels the new reference explicitly");
        session.EnablePlayer(CameraPlayerTrackOwner.Motion,false);
        await Wait(()=>native.PlayerRequest.Owner==CameraPlayerTrackOwner.None);
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[self,a]);
        await Wait(()=>routeList.Items.Count==2&&native.PlayerRequest.Owner==CameraPlayerTrackOwner.None);
        Check(session.Routes.Route.Points[1].PlayerIdentity==null&&session.Routes.Route.Points[0].PlayerIdentity=="a","periodic departure clears only affected per-keyframe bindings and preserves other players");
        Check(session.UndoRouteEdit()&&session.Routes.Route.Points.All(p=>p.PlayerIdentity!="b"),"undo cannot resurrect a departed player from a history snapshot");
        Check(session.RedoRouteEdit()&&session.Routes.Route.Points.All(p=>p.PlayerIdentity!="b"),"redo also keeps departed player bindings cleared");
        session.Select(other);
        Check(motionList.Items.Count==0&&routeList.Items.Count==0&&!Find<FeatureStateButton>(motion,"TrackButton").IsEnabled,"account switch exposes no previous account's players or active state");
        session.Select(account);await Wait(()=>motionList.Items.Count==2);
        motionList.SelectedIndex=1;ClickFeature(Find<FeatureStateButton>(motion,"TrackButton"));await Wait(()=>native.PlayerRequest.Owner==CameraPlayerTrackOwner.Motion);
        session.SetMotion(new(FixedPoint:true));await Wait(()=>native.PlayerRequest.Owner==CameraPlayerTrackOwner.None&&native.Motion.FixedPoint);
        Check(!session.PlayerPanel(CameraPlayerTrackOwner.Motion).Enabled,"enabling fixed world-point focus releases player tracking instead of fighting over direction");
        window.Close();await Wait(()=>!window.IsVisible);Check(native.Disposed,"player refresh drains with the account worker on close");ThemeSettings.Set(ThemeChoice.Light);
        await UidPlayersUi();
    }
    private static async Task UidPlayersUi()
    {
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(60);
        var session=await VisiblePage<CameraPage>(window);
        var account=new GameProcessIdentity(43932,56789,"Sky","C:/players-uid-ui/Sky.exe","");
        var self=new ScenePlayerEntry(0,true,0,0,0,0){Uid=new string('3',32),Target=new(account.ProcessId,"CandleSpace",100,200,0,true,"self")};
        var actor=new ScenePlayerEntry(1,false,3,0,0,3){Uid=new string('B',32),Target=new(account.ProcessId,"CandleSpace",100,200,1,false,"instance-1")};
        var native=new FakeCamera{InCamera=true,InDrone=true,ScenePlayers=new(){Available=true,MapKey="CandleSpace",ProcessId=account.ProcessId,Players=[self,actor]}};
        string root=Path.Combine(Path.GetTempPath(),"camera-uid-route-ui-"+Guid.NewGuid().ToString("N"));
        session.CreateRouteStore=t=>new(t,root);session.CreateActorRoster=()=>new(Path.Combine(root,"actors"));
        session.CreateController=_=>native;session.AcquireLease=_=>new FakeLease();session.Select(account);
        ((FeatureStateButton)session.FindName("InjectionSwitch")).IsChecked=true;
        await Wait(()=>session.PlayerPanel(CameraPlayerTrackOwner.Motion).CanEdit);
        session.FetchPlayers();await Wait(()=>session.ScenePlayerRows.Length==2);
        session.QueueRoute(1);await Wait(()=>session.Routes.Route.Points.Length==1&&!session.Routes.Busy);
        native.Pose=native.Pose with{X=30};session.QueueRoute(1);await Wait(()=>session.Routes.Route.Points.Length==2&&!session.Routes.Busy);
        session.EditRoutePoint(p=>p with{Look=CameraRouteLook.Player,PlayerIdentity=actor.Uid});
        var point=session.Routes.Route.Points.Single(p=>p.TargetKind==CameraRouteLook.Player);
        Check(new CameraRouteStore(account,root).Load().Points.Single(p=>p.Id==point.Id).PlayerUid==actor.Uid,
            "keyframe player UID is automatically saved by the actual UI route store");
        session.EditActor(self.Uid,routeVisible:true,manualVisible:true);
        Check(session.SpatialPreview.Rows.Length==1&&session.ScenePlayerRows.Length==2&&session.MissingRoutePlayers.Length==0,
            "preview whitelist never removes a hidden actor from keyframe targeting");
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[self]);await Wait(()=>session.ScenePlayerRows.Length==1);
        Check(session.Routes.Route.Points.Single(p=>p.Id==point.Id).PlayerUid==actor.Uid&&session.MissingRoutePlayers.Contains(point.Id),
            "departed UID remains bound and is reported missing instead of silently changing target");
        session.EditRoutePoint(p=>p with{Duration=8});
        Check(session.UndoRouteEdit()&&session.Routes.Route.Points.Single(p=>p.Id==point.Id).PlayerUid==actor.Uid,
            "undo preserves absent stable UID bindings");
        Check(session.RedoRouteEdit()&&session.Routes.Route.Points.Single(p=>p.Id==point.Id).PlayerUid==actor.Uid,
            "redo preserves absent stable UID bindings");
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[self,actor with{Uid=new string('C',32)}]);session.FetchPlayers();
        await Wait(()=>session.ScenePlayerRows.Length==2);
        Check(session.MissingRoutePlayers.Contains(point.Id),"different UID in the same slot cannot satisfy keyframe lock");
        var migrated=actor with{Slot=7,Target=actor.Target with{Slot=7,Fingerprint="instance-7"}};
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[self,migrated]);session.FetchPlayers();
        await Wait(()=>session.ScenePlayerRows.Any(r=>r.Entry.Slot==7));
        Check(session.MissingRoutePlayers.Length==0&&session.Routes.Route.Points.Single(p=>p.Id==point.Id).PlayerUid==actor.Uid,
            "returning UID in another slot automatically satisfies original keyframe binding");
        session.QueueRoute(3);await Wait(()=>session.Routes.Progress.Active&&!session.Routes.Busy);
        Check(native.LastRoute.Points.Single(p=>p.Id==point.Id).PlayerUid==actor.Uid,"playback carries stable UID without substituting current slot index");
        session.QueueRoute(6);await Wait(()=>!session.Routes.Progress.Active&&!session.Routes.Busy);
        var script=session.CreateRouteScript();Check(script.Track.Route.Points.All(p=>p.PlayerIdentity==null),"actual UI export strips local UID bindings");
        window.Close();await Wait(()=>!window.IsVisible);Directory.Delete(root,true);
    }
    private static ScenePlayerSnapshot WithPlayers(ScenePlayerSnapshot snapshot,ScenePlayerEntry[] players)=>new()
    {Available=true,ProcessId=snapshot.ProcessId,MapKey=snapshot.MapKey,Players=players};
}
