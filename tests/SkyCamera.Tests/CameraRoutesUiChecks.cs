using System.IO;
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;
using System.Numerics;
using System.Windows.Input;

internal static partial class Program
{
    private static async Task RoutesUi()
    {
        string root=Path.Combine(Output,"routes-ui-"+Guid.NewGuid().ToString("N"));
        var target=new GameProcessIdentity(27654,6321,"Sky","C:/routes-ui/Sky.exe","");var other=target with{ProcessId=27655};
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(100);
        var camera=(await VisiblePage<CameraPage>(window));var native=new FakeCamera{InCamera=true};var lease=new FakeLease();
        camera.CreateController=_=>native;camera.AcquireLease=_=>lease;camera.CreateRouteStore=t=>new(t,root);camera.CreateShotStore=t=>new(t,Path.Combine(root,"shots"));camera.Select(target);
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");navigation.Navigate(typeof(CameraMotionPage));await Task.Delay(100);
        var page=(await VisiblePage<CameraMotionPage>(window));var list=(ListBox)page.FindName("RouteList");var name=(TextBox)page.FindName("RouteNameInput");
        var record=(Button)page.FindName("RouteRecordButton");var play=(Button)page.FindName("RoutePlayButton");var pause=(Button)page.FindName("RoutePauseButton");var stop=(Button)page.FindName("RouteStopButton");
        var enter=(Button)page.FindName("RouteEnterButton");
        void Click(string control)=>((Button)page.FindName(control)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(list.Items.Count==0&&!record.IsEnabled&&!play.IsEnabled&&!pause.IsEnabled&&!stop.IsEnabled,"route editor starts empty and all playback is gated before injection");
        Check(!enter.IsEnabled&&!((Expander)page.FindName("RouteCameraOptions")).IsExpanded&&!((Expander)page.FindName("RouteTargetOptions")).IsExpanded,
            "keyframe enter is unavailable without a drone and both detail menus start collapsed");
        ((FeatureStateButton)camera.FindName("InjectionSwitch")).IsChecked=true;await Wait(()=>camera.RecordingFrameRate.CanEdit);
        Check(!record.IsEnabled,"route capture independently refuses handheld photography");native.InDrone=true;await Wait(()=>record.IsEnabled);
        name.Text="开场";Click("RouteRecordButton");await Wait(()=>!camera.Routes.Busy&&list.Items.Count==1);var first=camera.Routes.Route.Points[0];
        Check(first.Name=="开场"&&first.Pose==native.Pose&&first.Hold==0&&first.Path==CameraRoutePath.Curve&&!play.IsEnabled,"route capture stores the displayed drone optics and defaults to continuous smooth movement");
        native.Pose=native.Pose with{X=38,Zoom=.7f};name.Text="环绕";Click("RouteRecordButton");await Wait(()=>!camera.Routes.Busy&&list.Items.Count==2);
        Check(play.IsEnabled&&camera.Routes.Route.Points[0].Pose.X!=camera.Routes.Route.Points[1].Pose.X,"second distinct keyframe enables trial playback");
        list.SelectedIndex=0;Click("RouteEnterButton");await Wait(()=>!camera.Routes.Busy&&native.Switches==1);
        Check(native.Pose==first.Pose&&native.RigThread!=Environment.CurrentManagedThreadId&&camera.Routes.Notice.Contains("已进入"),
            "enter keyframe restores the complete recorded drone pose and optics through the account worker");
        native.Map="Prairie";Click("RouteEnterButton");await Wait(()=>!camera.Routes.Busy);
        Check(native.Switches==1&&camera.Routes.Notice.Contains("未完成")&&!native.Disposed,"enter keyframe rejects a different map without stopping injection");native.Map="CandleSpace";
        list.SelectedIndex=0;name.Text="开场全景";Click("RouteRenameButton");Check(camera.Routes.Route.Points[0].Name=="开场全景","route keyframes can be renamed without changing identity");
        var duration=(TextBox)page.FindName("RouteDurationInput");var hold=(TextBox)page.FindName("RouteHoldInput");
        duration.Text="7.5";hold.Text="1.25";await Task.Delay(300);
        Check(duration.Text=="7.5"&&hold.Text=="1.25","valid numeric edits remain visible and save automatically during periodic refresh");
        ((ComboBox)page.FindName("RoutePathPicker")).SelectedIndex=0;((ComboBox)page.FindName("RouteTargetPicker")).SelectedIndex=1;((ComboBox)page.FindName("RouteAimPicker")).SelectedIndex=0;
        Check(camera.Routes.Route.Points[0].Duration==7.5f&&camera.Routes.Route.Points[0].Hold==1.25f&&camera.Routes.Route.Points[0].Aim==CameraRouteAim.Strict,"changing controls immediately persists duration, hold, path and aim settings");
        var beforeInvalid=camera.Routes.Route;duration.Text="-";hold.Text="2.5";await Task.Delay(300);
        Check(duration.Text=="-"&&camera.Routes.Route.Points[0].Duration==7.5f&&camera.Routes.Route.Points[0].Hold==2.5f
            &&new CameraRouteStore(target,root).Load().Points[0].Hold==2.5f&&native.RouteStarts==0&&native.Switches==1,
            "incomplete numeric input survives refresh while unrelated settings persist immediately without moving the game camera");
        list.SelectedIndex=1;
        Check(duration.Text==camera.Routes.Route.Points[1].Duration.ToString("R")&&!((TextBlock)page.FindName("RouteEditNotice")).Text.Contains("保留上次有效值"),
            "selecting a different keyframe clears incomplete input and its validation state");
        list.SelectedIndex=0;duration.Text="8.25";hold.Text="1.25";duration.Text="7.5";
        Check(new CameraRouteStore(target,root).Load().Points[0].Duration==7.5f&&camera.Routes.Route.Points[1]==beforeInvalid.Points[1],
            "corrected numeric edits are saved to the selected frame without changing another frame");
        Click("RoutePlayButton");Check(!camera.Routes.Busy&&native.RouteStarts==0&&camera.Routes.Notice.Contains("空间目标"),"fixed target playback is rejected with a useful message before any native start");
        var targetDistance=(Slider)page.FindName("RouteTargetDistance");targetDistance.Value=12.5;Click("RouteTargetButton");await Wait(()=>!camera.Routes.Busy&&camera.Routes.Route.Target!=null);
        var targetPoint=camera.Routes.Route.Target;Check(targetPoint.Z==native.Pose.Z+12.5f&&targetPoint.X==native.Pose.X,"target recording preserves a fractional chosen distance as an immutable spatial point");
        Check(targetDistance.Maximum==200&&targetDistance.SmallChange==.1&&targetDistance.TickFrequency==.1
            &&camera.MotionControls.Settings.FocusDistance==12.5f,"route target supports fifty-unit defaults and synchronized fractional distances");
        targetDistance.Value=12.6;Check(Math.Abs(camera.Routes.Route.Target!.Z-native.Pose.Z-12.6f)<.0001f,"target distance edits immediately move the recorded target along the captured world ray");
        targetDistance.Value=12.5;targetPoint=camera.Routes.Route.Target;
        var tx=(TextBox)page.FindName("RouteTargetXInput");var ty=(TextBox)page.FindName("RouteTargetYInput");var tz=(TextBox)page.FindName("RouteTargetZInput");
        var priorCoordinates=camera.Routes.Route;
        tx.Text="23.5";ty.Text="42";tz.Text="67";
        tx.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(page),0,System.Windows.Input.Key.Enter){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent});
        Check(camera.Routes.Route.Target==new CameraRouteTarget(native.Map,23.5f,42,67)
            &&new CameraRouteStore(target,root).Load().Target==camera.Routes.Route.Target
            &&native.Switches==1,"route target XYZ entry persists a world point without moving the live camera");
        Check(!camera.SetRouteTargetCoordinates(priorCoordinates,Vector3.Zero),"coordinate edits against a replaced route are rejected");
        camera.SetRouteTargetCoordinates(camera.Routes.Route,targetPoint.Position);
        var viewport=(CameraRouteViewport)page.FindName("RoutePreview");
        await RouteViewportUi(camera,page,viewport,target,other,root);
        await RouteTargetUi(camera,page,viewport,native,target,other,root);
        Click("RouteDuplicateButton");Check(list.Items.Count==3&&camera.Routes.Route.Points.Select(p=>p.Id).Distinct().Count()==3,"duplicating inserts a new independently named keyframe after selection");
        Click("RouteUpButton");var moved=camera.Routes.Route.Points[0];Check(moved.Id==camera.Routes.Selected,"up moves the selected keyframe together with outgoing segment settings");
        Click("RouteDownButton");Check(camera.Routes.Route.Points[1].Id==moved.Id,"down preserves selection and route order");Click("RouteDeleteButton");Check(list.Items.Count==2,"delete removes only the selected route keyframe");
        var selectedForDrag=camera.Routes.Route.Points.First(p=>p.Id==camera.Routes.Selected);
        viewport.BeginPointDrag(selectedForDrag.Id,viewport.Project(CameraRoute.V(selectedForDrag.Pose)));
        camera.SetMotion(new(FixedPoint:true));camera.SetRotation(new(){Enabled=true});Click("RoutePlayButton");await Wait(()=>!camera.Routes.Busy&&camera.Routes.Progress.Active);
        Check(!viewport.Dragging&&!viewport.BeginPointDrag(selectedForDrag.Id,new Point(100,100)),"starting playback cancels pending spatial edits and gates further dragging");
        Check(native.RouteStarts==1&&native.RouteThread!=Environment.CurrentManagedThreadId&&!camera.MotionControls.CanEdit&&!record.IsEnabled&&!list.IsEnabled&&!camera.Shots.CanOperate&&pause.IsEnabled&&stop.IsEnabled,
            "route playback runs on account worker and gates conflicting shot and motion edits while keeping pause and stop accessible");
        await Wait(()=>!native.Rotation.Enabled&&!native.Motion.FixedPoint);Check(camera.Rotation.Enabled,"route temporarily suspends roll hook and releases independent focus without erasing rotation preference");
        camera.SetRecordingEnabled(true);await Wait(()=>native.RecordingEnabled);Check(camera.RecordingFrameRate.CanEdit,"native recording controls remain usable during route playback");
        ((RadioButton)page.FindName("ManualPageButton")).IsChecked=true;await Task.Delay(60);
        Check(camera.Routes.Progress.Active&&!record.IsVisible&&page.FindName("RecordingTile")==null,
            "switching to manual page preserves active keyframe playback with recording moved to display");
        ((Button)page.FindName("MovementOptionsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ((RadioButton)page.FindName("KeyframePageButton")).IsChecked=true;
        Check(!((System.Windows.Controls.Primitives.Popup)page.FindName("MotionOptionsPopup")).IsOpen&&camera.Routes.Progress.Active&&record.IsVisible,
            "returning to keyframes dismisses manual menus without interrupting the route or changing selection");
        Click("RoutePauseButton");await Wait(()=>!camera.Routes.Busy&&camera.Routes.Progress.Status==2);Check(pause.ToolTip.ToString()=="继续"&&((Wpf.Ui.Controls.SymbolIcon)pause.Content).Symbol==Wpf.Ui.Controls.SymbolRegular.Play24,"pause changes to resume without releasing route ownership");
        native.RouteProgress=native.RouteProgress with{Seconds=2,Index=0};await Wait(()=>camera.Routes.Progress.Seconds==2);
        viewport.BringIntoView();await Task.Delay(100);Render(window,"route-editor-light");Render(viewport,"route-viewport-light");
        ThemeSettings.Set(ThemeChoice.Dark);window.Width=window.MinWidth;window.Height=window.MinHeight;viewport.BringIntoView();await Task.Delay(100);Render(window,"route-editor-small-dark");Render(viewport,"route-viewport-dark");
        Click("RoutePauseButton");await Wait(()=>!camera.Routes.Busy&&camera.Routes.Progress.Status==1);
        camera.Select(other);Check(list.Items.Count==0&&!pause.IsEnabled&&!stop.IsEnabled,"switching accounts never exposes another account's active route controls");
        camera.Select(target);await Wait(()=>pause.IsEnabled);Check(camera.Routes.Progress.Active&&list.Items.Count==2,"switching back restores the original route and live playback state");
        Click("RouteStopButton");await Wait(()=>!camera.Routes.Busy&&!camera.Routes.Progress.Active);await Wait(()=>native.Rotation.Enabled);
        Check(native.RouteStops==1&&record.IsEnabled&&list.IsEnabled,"stop returns editor and native camera controls and restores rotation preference");
        camera.EnableHiddenDrone();((FeatureStateButton)camera.FindName("DroneDetachSwitch")).IsChecked=true;await Wait(()=>native.DroneDetached);
        Check(!record.IsEnabled&&!play.IsEnabled,"route capture and start refuse locked drone flight");((FeatureStateButton)camera.FindName("DroneDetachSwitch")).IsChecked=false;await Wait(()=>record.IsEnabled);
        native.Map="Prairie";Click("RoutePlayButton");await Wait(()=>!camera.Routes.Busy);Check(camera.Routes.Notice.Contains("未完成")&&native.RouteStarts==1&&!native.Disposed,"cross-map start failure preserves injection and reports an operation error");native.Map="CandleSpace";
        native.BlockRig=true;native.RigStarted=false;name.Text="取消关键帧";Click("RouteRecordButton");await Wait(()=>native.RigStarted);
        window.Close();await Wait(()=>!window.IsVisible);Check(native.RigCancelled&&native.Disposed&&lease.Disposed&&new CameraRouteStore(target,root).Load().Points.Length==2,"closing cancels route capture, drains worker and releases original account lease without saving stale frames");
        var reloaded=new CameraPage{CreateRouteStore=t=>new(t,root),CreateShotStore=t=>new(t,Path.Combine(root,"shots"))};reloaded.Select(target);
        Check(reloaded.Routes.Route.Points.Length==2&&reloaded.Routes.Route.Target==targetPoint&&!reloaded.Routes.Progress.Active,"reopening restores route library and fixed target without automatically starting playback");ThemeSettings.Set(ThemeChoice.Light);
    }
    private static async Task RouteTargetUi(CameraPage camera,CameraMotionPage page,CameraRouteViewport viewport,FakeCamera native,GameProcessIdentity account,GameProcessIdentity other,string root)
    {
        var targetPicker=(ComboBox)page.FindName("RouteTargetPicker");
        targetPicker.SelectedIndex=1;
        ((Expander)page.FindName("RouteTargetOptions")).IsExpanded=true;
        var original=camera.Routes.Route;var target=original.Target!;
        var highlight=(Wpf.Ui.Controls.ToggleSwitch)page.FindName("RouteTargetHighlightSwitch");
        var through=(Wpf.Ui.Controls.ToggleSwitch)page.FindName("RouteTargetSeeThroughSwitch");
        Check(!highlight.IsChecked.GetValueOrDefault()&&!through.IsChecked.GetValueOrDefault(),"route world marker and see-through start disabled for a new account");
        highlight.IsChecked=true;await Wait(()=>native.MarkerTarget==target);
        through.IsChecked=true;await Wait(()=>native.MarkerSeeThrough);
        Check(!native.Motion.FixedPoint&&ReferenceEquals(camera.Routes.Route,original),"route marker independently publishes the stored target without enabling live fixed-point control");
        viewport.SetView(0);viewport.SetMoveMode(0);viewport.Fit();var start=viewport.Project(target.Position);
        Check(viewport.HitTarget(start)&&viewport.BeginTargetDrag(start),"3D target picking starts an editable spatial target transaction");
        viewport.MovePointDrag(start+new System.Windows.Vector(36,-24));var draft=viewport.DraftPosition;
        await Task.Delay(300);
        Check(native.MarkerTarget?.Position==draft,"target drag reaches the game marker before mouse release without committing route data");
        var selectedPose=camera.Routes.Route.Points.First(p=>p.Id==camera.Routes.Selected).Pose;
        var measured=Vector3.Distance(draft,CameraRoute.V(selectedPose));
        Check(Math.Abs(camera.RouteTargetDistance-measured)<.001
            &&((TextBlock)page.FindName("RouteTargetDistanceText")).Text==$"距离：{measured:0.0} 游戏单位",
            "keyframe target drag distance matches the displayed target-to-selected-camera world coordinates");
        Check(viewport.Dragging&&ReferenceEquals(camera.Routes.Route,original)&&draft.Y==target.Y
            &&new CameraRouteStore(account,root).Load().Target==target,"target drag previews horizontal motion without saving until release and survives polling");
        viewport.EndPointDrag(true);var moved=camera.Routes.Route;
        await Wait(()=>native.MarkerTarget==moved.Target);
        Check(moved.Target!.Position==draft&&moved.Points.SequenceEqual(original.Points)
            &&new CameraRouteStore(account,root).Load().Target==moved.Target,"target release persists only target XYZ and updates the world marker");
        Check(!camera.TryEditRouteTarget(original,target.Position),"stale target drag cannot overwrite a saved route");
        viewport.SetMoveMode(1);start=viewport.Project(moved.Target.Position);viewport.BeginTargetDrag(start);
        viewport.MovePointDrag(start+new System.Windows.Vector(20,-20));viewport.EndPointDrag(true);var raised=camera.Routes.Route;
        Check(raised.Target!.Y>moved.Target.Y&&raised.Target.X==moved.Target.X&&raised.Target.Z==moved.Target.Z,"target height drag changes world Y without shifting X or Z");
        start=viewport.Project(raised.Target.Position);viewport.BeginTargetDrag(start);viewport.MovePointDrag(start+new System.Windows.Vector(0,-25));viewport.EndPointDrag(false);
        await Wait(()=>native.MarkerTarget==raised.Target);
        Check(ReferenceEquals(camera.Routes.Route,raised)&&native.MarkerTarget==raised.Target,
            "cancelled target drag restores the prior game marker and leaves saved target untouched");
        Check(!camera.TryEditRouteTarget(raised,new(float.NaN,0,0))&&ReferenceEquals(camera.Routes.Route,raised),"invalid target coordinates preserve the previous route and file");
        viewport.BeginTargetDrag(start);viewport.MovePointDrag(start+new System.Windows.Vector(0,-25));camera.Select(other);viewport.EndPointDrag(true);
        Check(!viewport.Dragging&&!camera.RouteTargetHighlight&&!camera.RouteTargetSeeThrough
            &&!camera.TryEditRouteTarget(raised,Vector3.Zero),"account switch cancels a target drag and isolates marker preferences");
        camera.Select(account);Check(camera.RouteTargetHighlight&&camera.RouteTargetSeeThrough&&ReferenceEquals(camera.Routes.Route,raised),"switching back restores the original target and its independent marker switches");
        camera.TryEditRouteTarget(raised,target.Position);through.IsChecked=false;highlight.IsChecked=false;
        await Wait(()=>native.MarkerTarget==null&&!native.MarkerSeeThrough);
        viewport.SetMoveMode(0);viewport.Fit();
        Check(camera.Routes.Route.Target==target&&camera.Routes.Route.Points.SequenceEqual(original.Points),"turning off the marker preserves the saved target and all keyframe settings");
    }
    private static async Task RouteViewportUi(CameraPage camera,CameraMotionPage page,CameraRouteViewport viewport,GameProcessIdentity account,GameProcessIdentity other,string root)
    {
        viewport.BringIntoView();await Task.Delay(100);viewport.Fit();
        var original=camera.Routes.Route;var first=original.Points[0];var second=original.Points[1];
        Check(viewport.HitPoint(viewport.Project(CameraRoute.V(first.Pose)))==first.Id&&viewport.HitPoint(new Point(-100,-100))==null,
            "3D picking locates the spatial keyframe and rejects empty space");
        double width=viewport.ViewWidth;var before=viewport.Project(CameraRoute.V(first.Pose));viewport.Orbit(.3,.2);var after=viewport.Project(CameraRoute.V(first.Pose));viewport.Zoom(1);
        Check(before!=after&&viewport.ViewWidth<width&&ReferenceEquals(camera.Routes.Route,original),"orbit and zoom alter only the schematic camera, never the saved or live route");
        var scroll=(ScrollViewer)page.FindName("RouteLibraryScroll");double offset=scroll.VerticalOffset;width=viewport.ViewWidth;
        var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=Mouse.MouseWheelEvent};viewport.RaiseEvent(wheel);
        Check(wheel.Handled&&viewport.ViewWidth>width&&scroll.VerticalOffset==offset,"wheel inside the 3D preview zooms without moving the surrounding page");
        viewport.SetView(0);viewport.Fit();viewport.SetMoveMode(0);
        var start=viewport.Project(CameraRoute.V(first.Pose));
        Check(viewport.BeginPointDrag(first.Id,start)&&camera.Routes.Selected==first.Id&&((ListBox)page.FindName("RouteList")).SelectedItem is CameraRoutePoint p&&p.Id==first.Id,
            "selecting a spatial keyframe synchronizes the ordered list and inspector");
        viewport.MovePointDrag(start+new System.Windows.Vector(45,-20));var draft=viewport.DraftPosition;
        Check(draft.Y==first.Pose.Y&&draft!=CameraRoute.V(first.Pose)&&ReferenceEquals(camera.Routes.Route,original)
            &&new CameraRouteStore(account,root).Load().Points[0].Pose==first.Pose,"horizontal drag previews X/Z with fixed Y and makes no disk writes before release");
        await Task.Delay(300);Check(viewport.Dragging&&viewport.DraftPosition==draft,"periodic refresh preserves a pending spatial drag");
        viewport.EndPointDrag(true);var moved=camera.Routes.Route;
        Check(moved.Points[0].Pose.X==draft.X&&moved.Points[0].Pose.Z==draft.Z&&moved.Target==original.Target&&moved.Points[1]==second
            &&new CameraRouteStore(account,root).Load().Points[0].Pose==moved.Points[0].Pose,"release atomically persists only the moved frame and preserves the fixed space target");
        Check(!camera.TryEditRoutePoint(original,first.Id,p=>p with{Hold=99}),"a stale drag transaction cannot overwrite a newer route");
        start=viewport.Project(CameraRoute.V(moved.Points[0].Pose));viewport.BeginPointDrag(first.Id,start);viewport.MovePointDrag(start+new System.Windows.Vector(2,1));viewport.EndPointDrag(true);
        Check(ReferenceEquals(camera.Routes.Route,moved),"a click with tiny hand movement only selects and does not save an accidental edit");
        viewport.BeginPointDrag(first.Id,start);viewport.MovePointDrag(start+new System.Windows.Vector(15,10));
        viewport.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.LostMouseCaptureEvent});
        Check(!viewport.Dragging&&ReferenceEquals(camera.Routes.Route,moved),"losing mouse capture cancels an unfinished spatial edit");
        viewport.SetMoveMode(1);start=viewport.Project(CameraRoute.V(moved.Points[0].Pose));viewport.BeginPointDrag(first.Id,start);viewport.MovePointDrag(start+new System.Windows.Vector(60,-32));viewport.EndPointDrag(true);
        var raised=camera.Routes.Route;
        Check(raised.Points[0].Pose.Y>moved.Points[0].Pose.Y&&raised.Points[0].Pose.X==moved.Points[0].Pose.X&&raised.Points[0].Pose.Z==moved.Points[0].Pose.Z,"height drag changes only world Y even when the mouse also moves sideways");
        start=viewport.Project(CameraRoute.V(raised.Points[0].Pose));viewport.BeginPointDrag(first.Id,start);viewport.MovePointDrag(start+new System.Windows.Vector(0,-15));
        viewport.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(viewport),0,Key.Escape){RoutedEvent=Keyboard.KeyDownEvent});
        Check(!viewport.Dragging&&ReferenceEquals(camera.Routes.Route,raised),"Escape cancels the preview without saving");
        viewport.BeginPointDrag(first.Id,start);viewport.MovePointDrag(start+new System.Windows.Vector(0,-15));camera.SelectRoutePoint(second.Id);viewport.EndPointDrag(true);
        Check(!viewport.Dragging&&ReferenceEquals(camera.Routes.Route,raised),"changing selection cancels the previous frame's pending drag");
        camera.SelectRoutePoint(first.Id);viewport.BeginPointDrag(first.Id,start);viewport.MovePointDrag(start+new System.Windows.Vector(0,-15));
        camera.Select(other);viewport.EndPointDrag(true);
        Check(!viewport.Dragging&&camera.Routes.Route.Points.Length==0&&!camera.TryEditRoutePoint(raised,first.Id,p=>p with{Hold=88}),"account switch cancels spatial edits and rejects a stale original-account commit");
        camera.Select(account);Check(ReferenceEquals(camera.Routes.Route,raised),"switching back retains the saved route without any pending drag");
        // Restore the capture before checking the optical editor and existing playback tests.
        camera.TryEditRoutePoint(raised,first.Id,p=>p with{Pose=first.Pose});
        Check(camera.Routes.Route.Points[0].Pose==first.Pose,"refreshing segment settings without editing optics preserves the exact captured pose");
        ((Slider)page.FindName("RouteYawSlider")).Value=90;((Slider)page.FindName("RoutePitchSlider")).Value=30;
        ((Slider)page.FindName("RouteRollSlider")).Value=15;((Slider)page.FindName("RouteZoomSlider")).Value=65;
        ((Slider)page.FindName("RouteBlurSlider")).Value=12;((Slider)page.FindName("RouteBrightnessSlider")).Value=77;
        await Task.Delay(250);Check(((Slider)page.FindName("RouteYawSlider")).Value==90,"periodic refresh preserves automatically saved optical slider values");
        var optics=camera.Routes.Route.Points[0].Pose;
        Check(Math.Abs(optics.ForwardX-MathF.Cos(MathF.PI/6))<.0001f&&Math.Abs(optics.ForwardY-.5f)<.0001f&&Math.Abs(optics.ForwardZ)<.0001f
            &&Math.Abs(optics.Roll-MathF.PI/12)<.0001f&&optics.Zoom==.65f&&optics.Blur==.12f&&optics.Brightness==.77f,"selected frame editor persists normalized camera direction, roll and optical sliders");
        var valid=camera.Routes.Route;((TextBox)page.FindName("RouteXInput")).Text="NaN";
        Check(ReferenceEquals(valid,camera.Routes.Route)&&((TextBlock)page.FindName("RouteEditNotice")).Text.Contains("保留上次有效值"),"invalid spatial input preserves the saved route and shows inline validation");
        camera.TryEditRoutePoint(valid,first.Id,p=>p with{Pose=first.Pose});
        ((TextBox)page.FindName("RouteXInput")).Text=first.Pose.X.ToString("R");
        var restored=camera.Routes.Route;viewport.SetMoveMode(0);viewport.SetView(1);viewport.Fit();
        start=viewport.Project(CameraRoute.V(first.Pose));viewport.BeginPointDrag(first.Id,start);viewport.MovePointDrag(start+new System.Windows.Vector(0,-30));
        Check(viewport.DraftPosition.Z!=first.Pose.Z&&viewport.DraftPosition.Y==first.Pose.Y,"top-down drag follows the X/Z plane with stable height");viewport.EndPointDrag(false);
        viewport.SetView(2);start=viewport.Project(CameraRoute.V(first.Pose));viewport.BeginPointDrag(first.Id,start);viewport.MovePointDrag(start+new System.Windows.Vector(0,-30));
        Check(float.IsFinite(viewport.DraftPosition.Z)&&viewport.DraftPosition.Y==first.Pose.Y,"edge-on view dragging stays finite without a ray-plane singularity");viewport.EndPointDrag(false);
        Check(CameraRouteViewport.PlaybackPosition(restored,0)==CameraRoute.V(first.Pose)&&CameraRouteViewport.PlaybackPosition(restored,restored.TotalSeconds)==CameraRoute.V(second.Pose),"3D playback cursor respects holds and the final frame");
        viewport.SetView(0);viewport.Fit();
        // A non-flat scene verifies depth and height labels in the actual renderer.
        var schematic=restored with{Points=new[]{first,second with{Pose=second.Pose with{Y=second.Pose.Y+15,Z=second.Pose.Z+12}},second with{Id=Guid.NewGuid(),Name="高处环绕",Pose=second.Pose with{X=second.Pose.X-8,Y=second.Pose.Y+28,Z=second.Pose.Z-18}}}};
        viewport.Update(schematic,first.Id,true,new());viewport.Fit();Render(viewport,"route-viewport-3d");viewport.Update(restored,first.Id,true,new());viewport.Fit();
    }
}
