using System.IO;
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task StoryUi()
    {
        var state=new FlightSpeedState(); var owner=new FlightOwner(1,2,3);float value=8;
        void Speed(int n,bool flying=true)=>state.Update(flying?owner:null,n,_=>true,_=>value,(_,v)=>value=v);
        Speed(200);Speed(200);Check(value==16,"flight speed does not compound");
        Speed(50);Check(value==4,"flight slider uses original speed");Speed(50,false);Check(value==8,"leaving drone restores native speed");
        Speed(500);value=11;Speed(100);Check(value==11,"restore preserves external changes");
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(80);
        var camera=await VisiblePage<CameraPage>(window);
        var account=new GameProcessIdentity(44983,7162,"Sky","C:/story-test/Sky.exe","");
        var native=new FakeCamera{InCamera=true,InDrone=true};
        string root=Path.Combine(Output,"story-test-"+Guid.NewGuid().ToString("N"));
        camera.CreateRouteStore=t=>new(t,root);camera.CreateActorRoster=()=>new(root);
        camera.CreateController=_=>native;camera.AcquireLease=_=>new FakeLease();camera.Select(account);
        var slider=(Slider)camera.FindName("FlightSlider");
        Check(slider.Value==100&&slider.Minimum==20&&slider.Maximum==500,"flight slider initial range");
        slider.Value=175;
        ((FeatureStateButton)camera.FindName("InjectionSwitch")).IsChecked=true;
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");navigation.Navigate(typeof(CameraMotionPage));await Task.Delay(300);
        var page=await VisiblePage<CameraMotionPage>(window);
        ((RadioButton)page.FindName("StoryPageButton")).IsChecked=true;
        var panel=(CameraStoryPanel)page.FindName("StoryPanel");
        void Click(string name)=>((Button)panel.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>camera.CanRecordStory&&panel.IsVisible);
        window.Width=1490;window.Height=948;await Task.Delay(130);
        double tall=panel.Preview.ActualHeight;
        Render(window,"story-wide");
        window.Width=window.MinWidth;window.Height=window.MinHeight;await Task.Delay(130);
        Render(window,"story-compact");
        Check(tall>panel.Preview.ActualHeight+150 && panel.Preview.ActualHeight>100 && panel.Capture.IsVisible && panel.Redo.ActualWidth>32,"preview expands while transport and edits remain available");
        Check(native.SpeedPercent==175,"flight speed reaches account worker");
        Click("Capture");await Wait(()=>!camera.Routes.Busy);
        Check(camera.Story.Current.Keys.Length==9&&camera.Routes.Route.Points.Length==0,"story captures all channels without changing route");
        ((Slider)panel.FindName("CursorTime")).Value=2500;native.Pose=native.Pose with{X=22};Click("Capture");await Wait(()=>!camera.Routes.Busy);
        Check(camera.Story.Current.Sample(1250).X==17,"local-time smooth interpolation");
        var a=camera.Story;var copy=a.Arrange("copy");camera.ChangeStory(a,copy);
        Check(copy.Index==1&&copy.Current.Id!=a.Current.Id&&copy.Current.Keys!=a.Current.Keys&&copy.Locate(5000)==(1,0),"copy and cut boundary use independent local clocks");
        var file=new StoryStore(Path.Combine(root,"export.skystory"));file.Save(copy);
        Check(file.Load(false).Current.Sample(1250).X==17,"export opens with independent timing");
        var held=a.Current with{Keys=a.Current.Keys.Select(k=>k.Track==0?k with{Ease=StoryEase.Hold}:k).ToArray()};
        Check(a.Replace(held).Bake(false,native.Map).Points[0].Path==CameraRoutePath.Cut,"unchanged channels cannot override a hold");
        window.UpdateLayout();Render(window,"story-workspace");
        Click("AllClips");await Wait(()=>!camera.Routes.Busy);
        Check(native.RouteStarts==1&&native.LastRoute.Points[1].Path==CameraRoutePath.Cut&&native.LastRoute.TotalSeconds==10,"continuous flight hard cuts without adding time");
        Click("Stop");await Wait(()=>!camera.Routes.Busy&&!camera.Routes.Progress.Active);
        native.BlockRig=true;native.RigStarted=false;Click("Capture");await Wait(()=>native.RigStarted);
        native.Map="Prairie";native.BlockRig=false;await Wait(()=>!camera.Routes.Busy&&camera.SpatialPreview.Pose?.Map==native.Map);
        Check(ReferenceEquals(copy,camera.Story),"map change during capture discards stale operation");
        camera.ChangeStory(copy,copy.Arrange("new"));var empty=camera.Story;
        camera.RunStory(empty,0,false);
        Check(empty.Current.Start==null&&empty.Current.Keys.Length==0&&native.Switches==0&&native.RouteStarts==1&&!camera.Routes.Busy,"new map empty shot never drives camera");
        Click("Capture"); await Wait(()=>!camera.Routes.Busy);
        Check(camera.Story.Current.Start.Map==native.Map,"new shot binds live scene on first capture");
        Click("AllClips");Check(!camera.Routes.Busy&&native.RouteStarts==1,"mixed map playback rejected before start");
        Click("Undo");Check(camera.Story.Current.Start==null,"undo capture restores empty clip");Click("Redo");
        var loaded=new StoryStore(new CameraRouteStore(account,root).StoryPath).Load();
        Check(loaded.Current.Start.Map==native.Map&&loaded.Clips.Length==3,"storyboard round trips separately from normal tracks");
        camera.Select(account with{ProcessId=44984});Check(camera.Story.Clips.Length==1&&camera.Story.Current.Start==null,"separate account story");
        camera.Select(account);Check(camera.Story.Clips.Length==3&&slider.Value==175,"switch back preserves story and speed");
        window.Close();await Wait(()=>!window.IsVisible);
    }
}
