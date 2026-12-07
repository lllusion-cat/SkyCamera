using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task ActorsUi()
    {
        ThemeSettings.Set(ThemeChoice.Light);
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(70);
        var session=await VisiblePage<CameraPage>(window);
        var account=new GameProcessIdentity(43988,5678,"Sky","C:/actors-ui/Sky.exe","");
        ScenePlayerEntry Player(int slot,string uid,float x,bool local=false)=>new(slot,local,x,0,slot,Math.Abs(x)){
            Uid=uid,Target=new(account.ProcessId,"CandleSpace",1,2,slot,local,"instance"+slot)};
        var self=Player(0,new string('1',32),0,true);var actor=Player(1,new string('A',32),8);var other=Player(2,new string('B',32),-8);
        var native=new FakeCamera{InCamera=true,InDrone=true,ScenePlayers=new(){Available=true,ProcessId=account.ProcessId,MapKey="CandleSpace",Players=[self,actor,other]}};
        string root=Path.Combine(Path.GetTempPath(),"actors-ui-"+Guid.NewGuid().ToString("N"));
        session.CreateActorRoster=()=>new(Path.Combine(root,"actors"));session.CreateRouteStore=t=>new(t,root);
        session.CreateController=_=>native;session.AcquireLease=_=>new FakeLease();session.Select(account);
        var nav=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");nav.Navigate(typeof(CameraMotionPage));
        var page=await VisiblePage<CameraMotionPage>(window);
        var actors=(CameraActorsPanel)page.FindName("ActorsPanel");var list=(ListBox)actors.FindName("ActorList");
        var preview=(CameraRouteViewport)actors.FindName("ActorPreview");
        var route=(CameraRouteViewport)page.FindName("RoutePreview");var manual=(CameraRouteViewport)page.FindName("ManualPreview");
        var actorButton=(RadioButton)page.FindName("ActorsPageButton");
        var manualButton=(RadioButton)page.FindName("ManualPageButton");var routeButton=(RadioButton)page.FindName("KeyframePageButton");
        actorButton.IsChecked=true;await Task.Delay(60);
        Check(actorButton.Parent==manualButton.Parent&&actorButton.Parent==routeButton.Parent,"actor page is a third sibling entry on the motion-system selector row");
        Check(list.Items.Count==0&&native.PlayerReads==0,"actors remain empty and perform no game reads before injection");
        ((FeatureStateButton)session.FindName("InjectionSwitch")).IsChecked=true;
        await Wait(()=>session.ActorState.Ready&&list.Items.Count==3&&preview.VisiblePlayerCount==3);
        Check(native.PlayerReadThread!=Environment.CurrentManagedThreadId,"actor roster auto-acquires on the account worker with no fetch button");
        var motionPanel=(CameraPlayerTrackingPanel)page.FindName("MotionPlayersPanel");var routePanel=(CameraPlayerTrackingPanel)page.FindName("RoutePlayersPanel");
        var motionPicker=(ComboBox)motionPanel.FindName("PlayerPicker");var routePicker=(ComboBox)routePanel.FindName("PlayerPicker");
        Check(motionPanel.FindName("FetchButton")==null&&routePanel.FindName("FetchButton")==null&&motionPanel.FindName("RenameButton")==null,
            "both motion systems have no duplicate acquisition or naming controls");
        Check(ReferenceEquals(motionPicker.ItemsSource,routePicker.ItemsSource)&&motionPicker.Items.Count==3,"both systems consume the same complete actor roster");
        var row=(CameraActorsPanel.ActorRow)list.Items[1];list.SelectedItem=row;list.ScrollIntoView(row);await Task.Delay(70);
        var name=All<TextBox>(actors).Single(t=>t.DataContext==row&&System.Windows.Automation.AutomationProperties.GetName(t)=="演员昵称");
        name.Focus();name.Text="主演甲";
        name.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(name),Environment.TickCount,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent});
        Check(row.Name=="主演甲"&&session.ScenePlayerRows.Single(r=>r.Entry.Uid==actor.Uid).Name=="主演甲"
            &&motionPicker.Items.Cast<CameraPlayerRow>().Single(r=>r.Entry.Uid==actor.Uid).Name=="主演甲","inline nickname Enter saves to the actor store and both selectors");
        ToggleButton Flag(string tag)=>All<ToggleButton>(actors).Single(c=>c.DataContext==row&&c.Tag as string==tag);
        var uidHint=All<Button>(actors).Single(c=>c.DataContext==row&&System.Windows.Automation.AutomationProperties.GetName(c)=="演员UID");
        Check(uidHint.Content as string=="?"&&uidHint.ToolTip as string==actor.Uid,"compact UID question mark reveals the full identity in its tooltip");
        Check(list.Items.Cast<CameraActorsPanel.ActorRow>().Select(r=>r.Index).SequenceEqual(new[]{1,2,3}),"actor table numbers rows independently of UID or native player slots");
        Check(Flag("Star") is not CheckBox,"actor star is an icon toggle instead of a checkbox");
        Flag("Star").IsChecked=true;Flag("Route").IsChecked=true;
        Flag("Star").ApplyTemplate();
        Check(((TextBlock)Flag("Star").Template.FindName("StarGlyph",Flag("Star"))).Text=="★","star toggle lights the filled star after saving");
        ((CheckBox)page.FindName("RouteShowPlayers")).IsChecked=true;
        ((CheckBox)page.FindName("ManualShowPlayers")).IsChecked=true;
        await Wait(()=>route.VisiblePlayerCount==1&&manual.VisiblePlayerCount==0);
        Check(preview.VisiblePlayerCount==3&&row.Starred,"star and preview flags never filter the actor page itself");
        Flag("Manual").IsChecked=true;Flag("Route").IsChecked=false;
        await Wait(()=>route.VisiblePlayerCount==0&&manual.VisiblePlayerCount==1);
        var blue=Color.FromRgb(64,145,255);
        Check(preview.PlayerTint(actor.Uid,false)==blue&&manual.PlayerTint(actor.Uid,false)==blue,"starred models use blue in actor and manual previews");
        Flag("Route").IsChecked=true;
        Check(route.PlayerTint(actor.Uid,false)==blue,"starred model also uses blue in keyframe preview");
        list.SelectedItem=null;await Task.Delay(80);preview.Fit();window.UpdateLayout();
        Check(preview.PickPlayer(preview.Project(new Vector3(actor.X,actor.Y,actor.Z)))&&list.SelectedItem==row,"clicking the 3D actor model selects and scrolls to its list row");
        name.Focus();name.Text="尚未提交";
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[self,actor with{X=9},other]);
        await Wait(()=>row.Position.StartsWith("9.00"));
        Check(ReferenceEquals(row,list.Items[1])&&name.Text=="尚未提交","live positions update stable rows without overwriting a nickname draft");
        name.Text=row.Name;Render(window,"actors-list-light");
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[self]);
        await Wait(()=>list.Items.Count==2&&preview.VisiblePlayerCount==1);
        Check(!row.Present&&row.Starred&&row.Position=="—"&&session.ScenePlayerRows.Length==1,"departed starred actor stays grey and loses its coordinate and live tracking row");
        Check(list.Items.Cast<CameraActorsPanel.ActorRow>().All(r=>r.Uid!=other.Uid),"unstarred departing actor disappears");
        Check(list.Items.Cast<CameraActorsPanel.ActorRow>().Select(r=>r.Index).SequenceEqual(new[]{1,2}),"row numbering stays consecutive when an unstarred actor departs");
        await Task.Delay(60);Render(window,"actors-starred-offline-light");
        var moved=actor with{Slot=7,X=11,Target=actor.Target with{Slot=7,Fingerprint="new-instance-7"}};
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[self,moved]);
        await Wait(()=>row.Present&&session.ScenePlayerRows.Any(r=>r.Entry.Slot==7));
        Check(row.Name=="主演甲"&&row.Starred&&row.RouteVisible&&row.ManualVisible,"UID return in another slot preserves metadata and independently configured visibility");
        session.SelectPlayer(CameraPlayerTrackOwner.Motion,actor.Uid);session.EnablePlayer(CameraPlayerTrackOwner.Motion,true);
        await Wait(()=>native.PlayerRequest.Owner==CameraPlayerTrackOwner.Motion);
        manualButton.IsChecked=true;routeButton.IsChecked=true;actorButton.IsChecked=true;
        Check(native.PlayerRequest.Owner==CameraPlayerTrackOwner.Motion,"changing pages does not stop account tracking or background synchronization");
        ThemeSettings.Set(ThemeChoice.Dark);window.Width=window.MinWidth;window.Height=window.MinHeight;await Task.Delay(110);
        Render(window,"actors-list-small-dark");
        Check(preview.ActualWidth>=180&&preview.ActualHeight>=100&&list.ActualWidth>=280&&list.ActualHeight>=100,"actor preview and scrollable list remain usable at minimum window size");
        var header=(Grid)list.Template.FindName("ActorTableHeader",list);
        var tableRows=All<Grid>(actors).Where(g=>g.Name=="ActorTableRow").ToArray();
        Check(tableRows.Length==2&&tableRows.All(g=>g.ActualHeight<=40),"compact actor table renders one short row per actor at minimum window size: "+string.Join(",",tableRows.Select(g=>$"{g.ActualWidth:0.0}x{g.ActualHeight:0.0}")));
        Check(tableRows.All(g=>g.ColumnDefinitions.Take(7).Select((c,i)=>Math.Abs(c.ActualWidth-header.ColumnDefinitions[i].ActualWidth)<1).All(v=>v)),"all seven table columns align with their header including the scrolling gutter");
        session.Select(account with{ProcessId=account.ProcessId+1});
        Check(list.Items.Count==0&&preview.VisiblePlayerCount==0,"switching accounts clears the previous actor list and model selection immediately");
        session.Select(account);await Wait(()=>list.Items.Count==2);
        Check(list.Items.Cast<CameraActorsPanel.ActorRow>().Single(r=>r.Uid==actor.Uid).Starred,"returning account restores its own actor metadata");
        window.Close();await Wait(()=>!window.IsVisible);
        Check(native.Disposed&&!preview.AnimationSubscribed,"closing waits for the shared roster worker and releases preview animation");
        ThemeSettings.Set(ThemeChoice.Light);Directory.Delete(root,true);
    }
}
