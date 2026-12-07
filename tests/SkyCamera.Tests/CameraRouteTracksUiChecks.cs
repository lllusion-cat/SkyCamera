using System.IO;
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task RouteTracksUi()
    {
        string root=Path.Combine(Output,"route-tracks-ui-"+Guid.NewGuid().ToString("N"));
        var account=new GameProcessIdentity(28654,6451,"Sky","C:/route-tracks/Sky.exe","");var other=account with{ProcessId=28655};
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(100);
        var camera=(await VisiblePage<CameraPage>(window));var native=new FakeCamera{InCamera=true,InDrone=true};var lease=new FakeLease();
        camera.CreateController=_=>native;camera.AcquireLease=_=>lease;camera.CreateRouteStore=t=>new(t,root);camera.CreateShotStore=t=>new(t,Path.Combine(root,"shots"));camera.Select(account);
        ((Wpf.Ui.Controls.NavigationView)window.FindName("Navigation")).Navigate(typeof(CameraMotionPage));await Task.Delay(100);
        var page=(await VisiblePage<CameraMotionPage>(window));var picker=(ComboBox)page.FindName("RouteTrackPicker");var trackName=(TextBox)page.FindName("RouteTrackNameInput");
        void Click(string name)=>((Button)page.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Pick(Guid id)=>picker.SelectedItem=camera.RouteTracks.Items.Single(t=>t.Id==id);
        Guid first=camera.RouteTracks.Selected.Value;
        Check(picker.Items.Count==1&&camera.RouteTracks.Items[0].Name=="轨迹 1"&&!((Button)page.FindName("RouteTrackDeleteButton")).IsEnabled,"track editor starts with one empty route and protects the last track from deletion");
        trackName.Text="开场环绕";await Task.Delay(300);Check(trackName.Text=="开场环绕","periodic refresh preserves a draft track name");Click("RouteTrackRenameButton");
        ((FeatureStateButton)camera.FindName("InjectionSwitch")).IsChecked=true;await Wait(()=>camera.Routes.CanCapture);
        camera.SetRotation(new(){Enabled=true,Smooth=true});await Wait(()=>native.Rotation.Enabled);
        native.Pose=native.Pose with{Roll=.72f};Click("RouteRecordButton");await Wait(()=>!camera.Routes.Busy&&camera.Routes.Route.Points.Length==1);
        Check(native.RotationAtCapture&&camera.Routes.Route.Points[0].Pose.Roll==.72f,"recording a route keyframe keeps global rotation enabled and persists its displayed roll");
        native.Pose=native.Pose with{X=40,Roll=-.35f};Click("RouteRecordButton");await Wait(()=>!camera.Routes.Busy&&camera.Routes.Route.Points.Length==2);
        Click("RouteTargetButton");await Wait(()=>!camera.Routes.Busy&&camera.Routes.Route.Target!=null);
        var original=camera.Routes.Route;var firstPoint=original.Points[0];camera.SelectRoutePoint(firstPoint.Id);
        Click("RouteTrackCopyButton");Guid clone=camera.RouteTracks.Selected.Value;
        Check(picker.Items.Count==2&&camera.RouteTracks.Items[1].Name=="开场环绕 副本"&&camera.Routes.Route.Target==original.Target&&camera.Routes.Route.Points.Select(p=>p.Pose).SequenceEqual(original.Points.Select(p=>p.Pose))
            &&!camera.Routes.Route.Points.Select(p=>p.Id).Intersect(original.Points.Select(p=>p.Id)).Any(),"copy track retains optics, roll, target and order with independent point identities");
        camera.EditRoutePoint(p=>p with{Pose=p.Pose with{Roll=1.2f,Zoom=.85f},Duration=8});var copied=camera.Routes.Route;
        Pick(first);Check(ReferenceEquals(camera.Routes.Route,original)&&camera.Routes.Selected==firstPoint.Id&&trackName.Text=="开场环绕","switching restores each track's selected frame without replacing original route data");
        var viewport=(CameraRouteViewport)page.FindName("RoutePreview");viewport.BringIntoView();await Task.Delay(100);viewport.Fit();
        Check(viewport.BeginPointDrag(firstPoint.Id,viewport.Project(CameraRoute.V(firstPoint.Pose))),"track switch fixture begins a spatial edit");
        Pick(clone);viewport.EndPointDrag(true);
        Check(!viewport.Dragging&&ReferenceEquals(camera.Routes.Route,copied)&&!camera.TryEditRoutePoint(original,firstPoint.Id,p=>p with{Hold=99}),"switching tracks cancels spatial drag and rejects stale edits from the old route");
        Click("RouteTrackNewButton");Guid blank=camera.RouteTracks.Selected.Value;
        Check(camera.Routes.Route.Points.Length==0&&camera.Routes.Route.Target==null&&picker.Items.Count==3&&native.Switches==0&&native.RouteStarts==0,"new track is empty and switching or editing tracks never teleports the live camera");
        trackName.Text="开场环绕";Click("RouteTrackRenameButton");Check(camera.Routes.Notice.Contains("重复")&&camera.RouteTracks.Items.Single(t=>t.Id==blank).Name!="开场环绕","duplicate track names are rejected without changing saved tracks");
        trackName.Text="收尾推进";Click("RouteTrackRenameButton");Click("RouteTrackDeleteButton");
        Check(picker.Items.Count==2&&camera.RouteHistory.CanUndo,"deleting a track exposes a reversible recovery action");Click("RouteUndoButton");
        Check(picker.Items.Count==3&&camera.RouteTracks.Selected==blank&&trackName.Text=="收尾推进"&&camera.RouteHistory.CanRedo,"undo restores the deleted named track and selection and permits redo");
        Pick(clone);var cloneSelected=camera.Routes.Selected;Click("RoutePlayButton");await Wait(()=>!camera.Routes.Busy&&camera.Routes.Progress.Active);
        Check(ReferenceEquals(native.LastRoute,copied)&&native.LastRoute.Points[0].Pose.Roll==1.2f&&!native.RotationAtStart,"playback receives only the selected track and suspends independent rotation before the first route frame");
        await Wait(()=>!native.Rotation.Enabled);Check(!picker.IsEnabled&&!camera.RouteTracks.CanEdit,"playback suppresses independent roll and gates track switching");
        camera.SelectRouteTrack(first);camera.ManageRouteTrack(1);Check(camera.RouteTracks.Selected==clone&&camera.RouteTracks.Items.Length==3,"direct track operations also reject edits while playing");
        Click("RoutePauseButton");await Wait(()=>!camera.Routes.Busy&&camera.Routes.Progress.Status==2);Check(!picker.IsEnabled,"paused playback retains track ownership until stopped");
        camera.Select(other);Check(camera.RouteTracks.Items.Length==1&&camera.Routes.Route.Points.Length==0&&!camera.RouteTracks.CanUndo,"another account gets an independent track library and undo history");
        camera.Select(account);await Wait(()=>camera.Routes.Progress.Active);Check(camera.RouteTracks.Selected==clone,"account switching preserves active selected track and playback");
        Click("RouteStopButton");await Wait(()=>!camera.Routes.Busy&&!camera.Routes.Progress.Active&&native.Rotation.Enabled);
        Pick(first);Pick(clone);Check(camera.Routes.Selected==cloneSelected,"track switching remembers each track's keyframe selection");
        ((ScrollViewer)page.FindName("RouteLibraryScroll")).ScrollToTop();await Task.Delay(100);Render(window,"route-tracks-light");
        ThemeSettings.Set(ThemeChoice.Dark);window.Width=window.MinWidth;window.Height=window.MinHeight;await Task.Delay(100);Render(window,"route-tracks-small-dark");
        window.Close();await Wait(()=>!window.IsVisible);Check(native.Disposed&&lease.Disposed,"track editor closes after restoring the owning camera and lease");
        var reload=new CameraPage{CreateRouteStore=t=>new(t,root),CreateShotStore=t=>new(t,Path.Combine(root,"shots"))};reload.Select(account);
        Check(reload.RouteTracks.Items.Length==3&&reload.RouteTracks.Selected==clone&&reload.Routes.Route.Points.SequenceEqual(copied.Points)&&reload.Routes.Route.Target==copied.Target&&reload.Routes.Selected==cloneSelected&&!reload.Routes.Progress.Active,"reopening restores named tracks, current selection, target and roll without starting playback");
        ThemeSettings.Set(ThemeChoice.Light);
    }
}
