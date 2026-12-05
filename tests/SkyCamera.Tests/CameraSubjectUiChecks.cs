using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;
internal static partial class Program
{
    private static async Task SubjectUi()
    {
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(80);
        var session=(await VisiblePage<CameraPage>(window));
        var account=new GameProcessIdentity(44801,12345,"Sky","C:/subject-ui/Sky.exe","");var other=account with{ProcessId=44802};
        var native=new FakeCamera{InCamera=true,InDrone=false,Ownership=CameraDroneOwnership.NotOwned};
        var self=new ScenePlayerEntry(0,true,0,0,0,0){SessionIdentity="self",Target=new(account.ProcessId,"CandleSpace",100,200,0,true,"self")};
        var a=new ScenePlayerEntry(1,false,2,0,0,2){SessionIdentity="a",Target=new(account.ProcessId,"CandleSpace",100,200,1,false,"a")};
        native.ScenePlayers=new(){Available=true,MapKey="CandleSpace",ProcessId=account.ProcessId,Players=[self,a]};
        session.CreateController=_=>native;session.AcquireLease=_=>new FakeLease();session.Select(account);
        ((Wpf.Ui.Controls.NavigationView)window.FindName("Navigation")).Navigate(typeof(DisplayPage));await Task.Delay(80);
        var page=(await VisiblePage<DisplayPage>(window));
        var picker=(ListBox)page.FindName("SubjectPicker");var locked=(CheckBox)page.FindName("SubjectLock");
        var button=(FeatureStateButton)page.FindName("SubjectRenderButton");var fetch=(Button)page.FindName("SubjectFetchButton");
        var outline=(ComboBox)page.FindName("SubjectOutlinePicker");
        Check(outline.Items.Count==5&&!outline.IsEnabled&&outline.SelectedIndex==0,"subject outlines default off and expose the four requested styles");
        Check(!fetch.IsEnabled&&!button.IsEnabled,"subject selection is disabled before account injection");
        ((FeatureStateButton)session.FindName("InjectionSwitch")).IsChecked=true;await Wait(()=>session.SubjectPanel.CanEdit);
        session.SetSubjectEnabled(true);Check(!session.SubjectPanel.Enabled,"solid background cannot enable without a locked live person");
        fetch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Wait(()=>picker.Items.Count==2);
        picker.SelectedIndex=1;Check(session.SubjectPanel.Selected=="a"&&!session.SubjectPanel.Locked,"subject picker selects a real shared roster row without implicitly locking it");
        picker.SelectedItems.Add(picker.Items[0]);
        Check(session.SubjectPanel.SelectedIdentities.Length==2,"subject list supports selecting several players without Ctrl");
        locked.IsChecked=true;Check(!picker.IsEnabled&&button.IsEnabled,"locking freezes selection and unlocks the render button without requiring drone ownership");
        ClickFeature(button);await Wait(()=>native.SubjectRequest.Enabled&&session.SubjectPanel.Active);
        Check(native.SubjectRequest.SelectedPlayers.Length==2&&native.SubjectRequest.SelectedPlayers.Any(p=>p.Target==a.Target)
            &&native.SubjectRequest.SelectedPlayers.Any(p=>p.Target==self.Target)&&native.PlayerRequest.Owner==CameraPlayerTrackOwner.None,"solid background preserves all exact selected identities independently of motion tracking");
        ((ComboBox)page.FindName("SubjectColorPicker")).SelectedIndex=1;await Wait(()=>native.SubjectRequest.Color==CameraSubjectColor.Blue);
        foreach(var style in Enum.GetValues<CameraSubjectOutline>()){
            outline.SelectedIndex=(int)style;await Wait(()=>native.SubjectRequest.Outline==style);
            Check(native.SubjectRequest.Enabled&&native.SubjectRequest.SelectedPlayers.Length==2,"changing outline keeps exact multi-person selection and rendering active: "+style);
        }
        await Task.Delay(650);Check(session.SubjectPanel.Locked&&session.SubjectPanel.Enabled&&picker.SelectedItems.Count==2,"normal scene refresh preserves every selected identity and lock");
        session.Select(other);Check(!session.SubjectPanel.Enabled&&!session.SubjectPanel.Locked&&picker.Items.Count==0&&outline.SelectedIndex==0,"switching accounts exposes no other account's selected person, outline or enabled background");
        session.Select(account);Check(session.SubjectPanel.Enabled&&session.SubjectPanel.Locked&&outline.SelectedIndex==(int)CameraSubjectOutline.Doodle,"returning to an account retains its independent subject controls and outline");
        locked.IsChecked=false;await Wait(()=>!native.SubjectRequest.Enabled);Check(!session.SubjectPanel.Active,"unlocking stops the compositor and preserves native motion settings");
        picker.SelectedItems.Remove(picker.Items[0]);Check(session.SubjectPanel.SelectedIdentities.SequenceEqual(new[]{"a"}),"unchecked players are removed from the next locked group");
        locked.IsChecked=true;ClickFeature(button);await Wait(()=>native.SubjectRequest.Enabled);
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[self]);await Wait(()=>!session.SubjectPanel.Locked&&!session.SubjectPanel.Enabled&&picker.Items.Count==1);
        Check(session.SubjectPanel.Selected==null,"departure removes the selection rather than rebinding to a reused player slot");
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[self,a]);session.FetchPlayers();await Wait(()=>picker.Items.Count==2);
        picker.SelectedIndex=0;locked.IsChecked=true;ClickFeature(button);await Wait(()=>native.SubjectRequest.Enabled);
        session.ResetUserConfig(CameraConfigArea.Display);await Wait(()=>!native.SubjectRequest.Enabled);
        Check(!session.SubjectPanel.Locked&&!session.SubjectPanel.Enabled&&outline.SelectedIndex==0,"reset display clears locked subject, outline and render request");
        ThemeSettings.Set(ThemeChoice.Dark);window.Width=window.MinWidth;window.Height=window.MinHeight;
        fetch.BringIntoView();await Task.Delay(70);Render(window,"subject-filter-small-dark");
        Check(button.ActualWidth==100&&button.ActualHeight==70&&Contrast(button)>=4.5,"subject uses the readable 100 by 70 feature style");
        ThemeSettings.Set(ThemeChoice.Light);Render(window,"subject-filter-small-light");
        outline.BringIntoView();await Task.Delay(70);outline.IsDropDownOpen=true;Render(window,"subject-outline-options-light");
        Check(outline.IsVisible&&outline.IsEnabled&&outline.ActualWidth>=210,"outline picker remains readable and reachable in the minimum window");
        outline.IsDropDownOpen=false;ThemeSettings.Set(ThemeChoice.Dark);await Task.Delay(70);Render(window,"subject-outline-small-dark");
        window.Close();await Wait(()=>!window.IsVisible);Check(native.Disposed,"subject and shared roster stop with the account controller");
    }
}
