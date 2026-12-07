using System.Numerics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static void SpatialInterpolationChecks()
    {
        CameraPlayerRow Row(float x,string id="actor")=>new(new(1,false,x,0,0,0){SessionIdentity=id},"演员");
        var animation=new CameraSpatialInterpolation();
        animation.Update("account/map",[Row(10)],0);
        Check(animation.Sample(0).Single().Position.X==10,"new scene avatars appear at their actual position without sliding from the origin");
        animation.Update("account/map",[Row(12)],.1);
        Check(Math.Abs(animation.Sample(.15).Single().Position.X-11)<.001&&animation.Moving(.15),"avatar motion interpolates continuously between bounded worker samples");
        var earlier=animation.Sample(.14);var later=animation.Sample(.19);
        Check(later[0].Position.X>earlier[0].Position.X&&animation.Sample(.3)[0].Position.X==12&&!animation.Moving(.3),"sampling uses elapsed time and stops exactly at the latest confirmed location");
        animation.Update("account/map",[Row(100)],.3);
        Check(animation.Sample(.3)[0].Position.X==100,"teleports snap rather than drawing imaginary travel through the scene");
        animation.Update("account/map",[Row(101,"replacement")],.4);
        Check(animation.Count==1&&animation.Sample(.4)[0].Identity=="replacement"&&animation.Sample(.4)[0].Position.X==101,"departures and slot replacements never inherit another player's animation");
        animation.Update("another/map",[Row(2,"replacement")],.45);
        Check(animation.Sample(.45)[0].Position.X==2,"account and scene changes reset interpolation immediately");
        animation.Update("another/map",[],.5);
        Check(animation.Count==0,"unavailable and departed scene players disappear immediately");
    }
    private static async Task SpatialPreviewUi()
    {
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(60);
        var session=All<CameraPage>(window).Single();
        var native=new FakeCamera{InCamera=true,InDrone=true};
        var account=new GameProcessIdentity(43970,1234,"Sky","C:/spatial-ui/Sky.exe","");
        var self=new ScenePlayerEntry(0,true,12,0,10,0){Uid=new string('1',32),Target=new(account.ProcessId,"CandleSpace",1,2,0,true,"self")};
        var actor=new ScenePlayerEntry(1,false,15,0,12,3){Uid=new string('2',32),Target=new(account.ProcessId,"CandleSpace",1,2,1,false,"actor")};
        string whitelistRoot=Path.Combine(Path.GetTempPath(),"camera-whitelist-ui-"+Guid.NewGuid().ToString("N"));
        session.CreateActorRoster=()=>new(whitelistRoot);
        native.ScenePlayers=new(){Available=true,ProcessId=account.ProcessId,MapKey="CandleSpace",Players=[self,actor]};
        session.CreateController=_=>native;session.AcquireLease=_=>new FakeLease();session.Select(account);
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");navigation.Navigate(typeof(CameraMotionPage));await Task.Delay(80);
        var page=All<CameraMotionPage>(window).Single();
        var route=(CameraRouteViewport)page.FindName("RoutePreview");var manual=(CameraRouteViewport)page.FindName("ManualPreview");
        var rt=(CheckBox)page.FindName("RouteShowPlayers");var mt=(CheckBox)page.FindName("ManualShowPlayers");
        Check(((RadioButton)page.FindName("KeyframePageButton")).IsChecked==true&&!manual.IsVisible,"motion opens the keyframe page by default");
        rt.IsChecked=true;
        Check(native.PlayerReads==0,"preview display can be prepared before injection without reading the game");
        ((FeatureStateButton)session.FindName("InjectionSwitch")).IsChecked=true;
        await Wait(()=>session.ActorState.Ready);
        Check(route.VisiblePlayerCount==0&&session.PlayerPanel(CameraPlayerTrackOwner.Motion).Rows.Length==2,
            "new UID whitelist starts empty without filtering the shared full player list");
        session.EditActor(self.Uid,routeVisible:true,manualVisible:true);
        await Wait(()=>route.VisiblePlayerCount==1);
        session.EditActor(actor.Uid,routeVisible:true,manualVisible:true);
        await Wait(()=>route.VisiblePlayerCount==2);
        Check(manual.VisiblePlayerCount==0&&native.PlayerRequest.Owner==CameraPlayerTrackOwner.None&&native.Captures==0,
            "route player display automatically shares the read-only scene list without starting tracking or rig capture");
        ((RadioButton)page.FindName("ManualPageButton")).IsChecked=true;mt.IsChecked=true;
        await Wait(()=>manual.VisiblePlayerCount==2&&manual.HasLiveCamera);
        session.EditActor(actor.Uid,manualVisible:false);await Wait(()=>manual.VisiblePlayerCount==1&&route.VisiblePlayerCount==2);
        Check(session.ScenePlayerRows.Length==2,"actor visibility is independent for each preview and retains the complete target roster");
        session.EditActor(actor.Uid,manualVisible:true);await Wait(()=>manual.VisiblePlayerCount==2&&route.VisiblePlayerCount==2);
        await Task.Delay(300);
        var selfFeet=new Vector3(self.X,self.Y-1.05f,self.Z);
        bool Near(Vector3? actual,Vector3 expected)=>actual is {} position&&Vector3.Distance(position,expected)<.0001f;
        bool FeetMatch()=>Near(route.PlayerFeetPosition(self.Uid),selfFeet)&&Near(manual.PlayerFeetPosition(self.Uid),selfFeet)
            &&Near(route.PlayerFeetPosition(actor.Uid),new Vector3(actor.X,actor.Y-1.05f,actor.Z))
            &&Near(manual.PlayerFeetPosition(actor.Uid),new Vector3(actor.X,actor.Y-1.05f,actor.Z));
        await Wait(FeetMatch);
        Check(FeetMatch(),"manual and keyframe player tips share identical game-world XYZ and chest-to-feet offsets");
        Check(Math.Abs(route.ReferenceFloor+1.05)<.0001&&route.ReferenceFloor==manual.ReferenceFloor,
            "both previews place the grid at the player feet instead of the camera or focus target height");
        var stableProjection=manual.Project(selfFeet);double stableWidth=manual.ViewWidth;
        var testTarget=new CameraRouteTarget(native.Map,50,200,70);
        manual.Update(new CameraRoute([],testTarget),null,true,new());
        manual.Update(new CameraRoute([],testTarget with{X=60,Y=300}),null,true,new());
        Check((manual.Project(selfFeet)-stableProjection).Length<.001&&manual.ViewWidth==stableWidth
            &&manual.ReferenceFloor==route.ReferenceFloor,
            "changing a manual focus target neither reframes player positions nor moves the shared floor");
        Check(manual.AnimationSubscribed,"stationary player models keep their visible rotation animation active");
        Check(native.SpatialReadThread!=Environment.CurrentManagedThreadId&&native.Captures==0&&native.Switches==0,
            "manual camera observation runs on the bound account worker without switching or capturing the game camera");
        await ManualFocusTargetUi(session,page,manual,native,account);
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[self,actor with{X=16}]);
        await Wait(()=>manual.AnimationSubscribed);
        Check(!route.AnimationSubscribed,"hidden preview does not hold a rendering callback while the visible preview animates");
        Render(window,"motion-manual-players-light");
        Render(manual,"player-models-perspective-light");
        manual.SetView(2);Render(manual,"player-models-front-light");
        manual.SetView(1);Render(manual,"player-models-top-light");manual.SetView(0);
        mt.IsChecked=false;Check(manual.VisiblePlayerCount==0&&route.VisiblePlayerCount==2,"the two display controls are independent over the same scene source");
        mt.IsChecked=true;native.ScenePlayers=WithPlayers(native.ScenePlayers,[self]);
        await Wait(()=>manual.VisiblePlayerCount==1&&route.VisiblePlayerCount==1);
        Check(native.PlayerRequest.Owner==CameraPlayerTrackOwner.None,"departures update both previews without acquiring a tracking owner");
        native.ScenePlayers=ScenePlayerSnapshot.Unavailable("fixture scene changing");
        await Wait(()=>manual.VisiblePlayerCount==0&&route.VisiblePlayerCount==0);
        Check(manual.VisiblePlayerCount==0,"scene validation failure clears markers instead of displaying stale positions");
        native.ScenePlayers=WithPlayers(new(){Available=true,ProcessId=account.ProcessId,MapKey="CandleSpace"},[self,actor]);
        await Wait(()=>manual.VisiblePlayerCount==2);
        native.InDrone=false;await Wait(()=>!manual.HasLiveCamera);
        Check(manual.VisiblePlayerCount==2,"leaving drone view removes its camera indicator without hiding scene players");
        var beforeReturn=manual.Project(selfFeet);double beforeReturnWidth=manual.ViewWidth;
        native.InDrone=true;await Wait(()=>manual.HasLiveCamera);
        Check((manual.Project(selfFeet)-beforeReturn).Length<.001&&manual.ViewWidth==beforeReturnWidth,
            "re-entering drone preserves the established player projection and does not reset the scene coordinate frame");
        ThemeSettings.Set(ThemeChoice.Dark);window.Width=window.MinWidth;window.Height=window.MinHeight;await Task.Delay(80);
        Render(window,"motion-manual-players-small-dark");
        ((RadioButton)page.FindName("KeyframePageButton")).IsChecked=true;await Task.Delay(60);Render(window,"motion-keyframes-players-small-dark");
        int reads=native.SpatialReads;await Task.Delay(350);
        Check(native.SpatialReads<=reads+1,"leaving manual page stops only its optional camera reads");
        session.Select(account with{ProcessId=account.ProcessId+1});
        Check(!rt.IsChecked.Value&&!mt.IsChecked.Value&&route.VisiblePlayerCount==0&&manual.VisiblePlayerCount==0&&!manual.HasLiveCamera,
            "switching accounts immediately clears both previews and restores the new account's independent display settings");
        session.Select(account);await Wait(()=>route.VisiblePlayerCount==2);
        Check(rt.IsChecked==true&&mt.IsChecked==true,"returning to an account restores both preview display preferences");
        rt.IsChecked=false;mt.IsChecked=false;await Task.Delay(250);reads=native.PlayerReads;await Task.Delay(400);
        Check(!route.AnimationSubscribed&&!manual.AnimationSubscribed,"disabling player display releases stationary-model animation callbacks");
        await Wait(()=>native.PlayerReads>reads);
        Check(session.ScenePlayerRows.Length==2,"actors continue to synchronize automatically when both preview displays are off");
        session.SelectPlayer(CameraPlayerTrackOwner.Motion,actor.Uid);session.EnablePlayer(CameraPlayerTrackOwner.Motion,true);
        await Wait(()=>native.PlayerRequest.Owner==CameraPlayerTrackOwner.Motion);
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[self]);
        await Wait(()=>session.PlayerPanel(CameraPlayerTrackOwner.Motion).Rows.Length==1&&native.PlayerRequest.Owner==CameraPlayerTrackOwner.None);
        Check(!rt.IsChecked.Value&&!mt.IsChecked.Value,"tracking selected from preview data keeps departure checks when both display controls are off");
        window.Close();await Wait(()=>!window.IsVisible);
        Check(!route.AnimationSubscribed&&!manual.AnimationSubscribed&&native.Disposed,"closing drains the account worker and removes both preview rendering callbacks");
        ThemeSettings.Set(ThemeChoice.Light);
        Directory.Delete(whitelistRoot,true);
    }
}
