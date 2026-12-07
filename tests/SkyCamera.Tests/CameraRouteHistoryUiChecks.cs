using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task RouteHistoryUi()
    {
        string root=Path.Combine(Output,"route-history-ui-"+Guid.NewGuid().ToString("N"));
        var account=new GameProcessIdentity(38771,712,"Sky","C:/history-ui/Sky.exe","");var other=account with{ProcessId=38772};
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(80);
        var camera=await VisiblePage<CameraPage>(window);var native=new FakeCamera{InCamera=true,InDrone=true};
        camera.CreateController=_=>native;camera.AcquireLease=_=>new FakeLease();camera.CreateRouteStore=t=>new(t,root);camera.Select(account);
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");navigation.Navigate(typeof(CameraMotionPage));await Task.Delay(80);
        var page=await VisiblePage<CameraMotionPage>(window);
        void Click(string name)=>((Button)page.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!camera.RouteHistory.CanUndo&&!camera.RouteHistory.CanRedo,"a fresh account starts with empty edit history");
        var route=CameraRouteChecks.Line();var script=CameraRouteScript.Create(new(Guid.NewGuid(),"撤销测试",route,route.Points[0].Id),AppInformation.Version,false,false,50);
        camera.ImportRouteScript(account,script);var original=camera.Routes.Route;var first=original.Points[0];
        Check(camera.RouteHistory.CanUndo&&((Button)page.FindName("RouteUndoButton")).IsEnabled,"import is reversible and enables the visible undo action");
        Click("RouteDeleteButton");Check(camera.Routes.Route.Points.Length==1,"history fixture deletes selected keyframe");
        Click("RouteUndoButton");
        Check(camera.Routes.Route.Points.SequenceEqual(original.Points)&&camera.Routes.Selected==first.Id&&new CameraRouteStore(account,root).Load().Points.SequenceEqual(original.Points),
            "undo restores deleted keyframe identity, data, order, selection and persisted file");
        Click("RouteRedoButton");Check(camera.Routes.Route.Points.Length==1,"redo reapplies keyframe deletion");Click("RouteUndoButton");
        var token=new object();camera.BeginRouteEditGroup(token);
        foreach(float x in new[]{20f,30f,40f})camera.TryEditRoutePoint(camera.Routes.Route,first.Id,p=>p with{Pose=p.Pose with{X=x}});
        camera.EndRouteEditGroup();Click("RouteUndoButton");
        Check(camera.Routes.Route.Points[0].Pose==first.Pose,"one undo restores a grouped position adjustment");
        Check(page.ApplyRouteHistoryShortcut(Key.Y,ModifierKeys.Control)&&camera.Routes.Route.Points[0].Pose.X==40,"Ctrl+Y redoes the completed position adjustment");
        var duration=(TextBox)page.FindName("RouteDurationInput");camera.BeginRouteEditGroup(duration);
        duration.Text="1";duration.Text="12";duration.Text="12.5";camera.EndRouteEditGroup();
        Check(camera.Routes.Route.Points[0].Duration==12.5f,"numeric editor persists completed typed value");
        page.ApplyRouteHistoryShortcut(Key.Z,ModifierKeys.Control,input:duration);
        Check(camera.Routes.Route.Points[0].Duration==first.Duration&&duration.Text==first.Duration.ToString("R"),"Ctrl+Z restores the complete numeric edit and refreshes its field");
        page.ApplyRouteHistoryShortcut(Key.Z,ModifierKeys.Control|ModifierKeys.Shift);
        Check(camera.Routes.Route.Points[0].Duration==12.5f,"Ctrl+Shift+Z provides the alternate redo shortcut");
        duration.Text="-";var valid=camera.Routes.Route;
        Check(!page.ApplyRouteHistoryShortcut(Key.Z,ModifierKeys.Control,input:duration)&&ReferenceEquals(camera.Routes.Route,valid),"invalid uncommitted numeric text keeps native text undo without changing document history");
        Click("RouteUndoButton");Check(duration.Text==first.Duration.ToString("R")&&!((TextBlock)page.FindName("RouteEditNotice")).Text.Contains("保留上次有效值"),"toolbar undo clears stale numeric validation and shows restored values");
        var name=(TextBox)page.FindName("RouteNameInput");
        Check(!page.ApplyRouteHistoryShortcut(Key.Z,ModifierKeys.Control,input:name),"uncommitted name editing retains native text undo");
        ((Slider)page.FindName("RouteZoomSlider")).Value=63;
        Check(!camera.RouteHistory.CanRedo,"new optical edit after undo clears redo branch");
        var pose=camera.Routes.Route.Points[0].Pose;Click("RouteUndoButton");Click("RouteRedoButton");
        Check(camera.Routes.Route.Points[0].Pose==pose,"optical values participate in reversible edit history");
        var zoom=(Slider)page.FindName("RouteZoomSlider");var beforeDrag=camera.Routes.Route.Points[0].Pose;
        zoom.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent});
        zoom.Value=55;zoom.Value=45;zoom.Value=35;
        zoom.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseUpEvent});
        Click("RouteUndoButton");
        Check(camera.Routes.Route.Points[0].Pose==beforeDrag,"slider press, continuous changes and release form one undoable gesture");
        camera.SetRouteTargetCoordinates(camera.Routes.Route,new Vector3(10,20,30));var target=camera.Routes.Route.Target;
        camera.TryEditRouteTarget(camera.Routes.Route,new Vector3(40,50,60));Click("RouteUndoButton");
        Check(camera.Routes.Route.Target==target,"undo restores fixed target coordinates");
        camera.ManageRouteTrack(1);Guid blank=camera.RouteTracks.Selected!.Value;Click("RouteUndoButton");
        Check(camera.RouteTracks.Items.Length==2&&camera.Routes.Route.Points.Length==2,"undoing a new track restores prior selected track");Click("RouteRedoButton");
        Check(camera.RouteTracks.Selected==blank&&camera.Routes.Route.Points.Length==0,"redo recreates track with the same identity");
        camera.Select(other);Check(!camera.RouteHistory.CanUndo&&!camera.RouteHistory.CanRedo&&!camera.UndoRouteEdit(),"account switch isolates history and prevents cross-account undo");
        camera.Select(account);Click("RouteUndoButton");
        Check(camera.RouteTracks.Items.Length==2&&camera.Routes.Route.Points.Length==2,"returning to an account restores its independent edit history");
        ((FeatureStateButton)camera.FindName("InjectionSwitch")).IsChecked=true;await Wait(()=>camera.Routes.CanPlay);
        Click("RoutePlayButton");await Wait(()=>camera.Routes.Progress.Active&&!camera.Routes.Busy);
        var playing=camera.Routes.Route;
        Check(!camera.RouteHistory.CanUndo&&!camera.RouteHistory.CanRedo&&!camera.UndoRouteEdit()&&ReferenceEquals(camera.Routes.Route,playing),"playback gates undo and redo at the session boundary");
        Click("RouteStopButton");await Wait(()=>!camera.Routes.Progress.Active&&!camera.Routes.Busy);
        Check(camera.RouteHistory.CanUndo&&native.Switches==0&&native.RouteStarts==1,"stopping restores edit history without undo teleporting the live camera");
        var beforeRecord=camera.Routes.Route;camera.QueueRoute(1);
        await Wait(()=>!camera.Routes.Busy&&camera.Routes.Route.Points.Length==beforeRecord.Points.Length+1);
        Click("RouteUndoButton");
        Check(camera.Routes.Route.Points.SequenceEqual(beforeRecord.Points),"recording a new keyframe can be undone without altering existing frames");
        // A failing disk write must leave both the current document and history retriable.
        string file=Directory.GetFiles(root,"*.json").Single(p=>File.ReadAllText(p).Contains(camera.RouteTracks.Selected.ToString()!));
        string saved=File.ReadAllText(file);File.WriteAllText(file,"{broken");var beforeFailure=camera.Routes.Route;
        Check(!camera.UndoRouteEdit()&&ReferenceEquals(camera.Routes.Route,beforeFailure)&&camera.RouteHistory.CanUndo,"failed undo save leaves document and history unchanged");
        File.WriteAllText(file,saved);Check(camera.UndoRouteEdit(),"failed undo can retry after persistence recovers");
        Render(window,"route-history-light");ThemeSettings.Set(ThemeChoice.Dark);window.Width=window.MinWidth;window.Height=window.MinHeight;await Task.Delay(80);Render(window,"route-history-small-dark");
        window.Close();await Wait(()=>!window.IsVisible);ThemeSettings.Set(ThemeChoice.Light);
    }
}
