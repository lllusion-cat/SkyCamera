using System.IO;
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task ShotsUi()
    {
        string root=Path.Combine(Output,"shots-ui-"+Guid.NewGuid().ToString("N"));
        var target=new GameProcessIdentity(8765,4321,"Sky","C:/shots-ui/Sky.exe","");
        var other=target with{ProcessId=8766};
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(100);
        var camera=(await VisiblePage<CameraPage>(window));
        var native=new FakeCamera {InCamera=true};var lease=new FakeLease();
        camera.CreateController=_=>native;camera.AcquireLease=_=>lease;
        camera.CreateShotStore=t=>new(t,root);camera.Select(target);
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        window.AllowExperimentalMonitor=true;navigation.Navigate(typeof(CameraMonitorPage));await Task.Delay(150);
        var page=(await VisiblePage<CameraMonitorPage>(window));
        var name=(TextBox)page.FindName("ShotNameInput");var list=(ComboBox)page.FindName("ShotPicker");
        var record=(Button)page.FindName("ShotRecordButton");var recall=(Button)page.FindName("ShotSwitchButton");
        var reset=(Button)page.FindName("ShotResetButton");var rename=(Button)page.FindName("ShotRenameButton");var delete=(Button)page.FindName("ShotDeleteButton");
        void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!record.IsEnabled && !recall.IsEnabled && !reset.IsEnabled && list.Items.Count==0,"multi-shot controls require an injected drone and start empty");
        ((FeatureStateButton)camera.FindName("InjectionSwitch")).IsChecked=true;
        await Wait(()=>camera.RecordingFrameRate.CanEdit);
        Check(!record.IsEnabled && !reset.IsEnabled,"handheld camera cannot capture or recall a drone shot");
        native.InDrone=true;await Wait(()=>record.IsEnabled);
        camera.SetPhotoFilter(CameraFilter.OldMovie);camera.SetFilterStrength(81);
        var pro=new CameraProfessional {Enabled=true,Temperature=7500,Contrast=22,RedCurve=CurveFixtures.LegacyIdentity.Move(4,500,640)};
        camera.SetProfessional(pro);camera.SetPhotoQuality(new(){Enabled=true,Detail=66});
        name.Text="河边全景";await Task.Delay(250);
        Check(name.Text=="河边全景","periodic refresh does not erase a name being typed");
        Click(record);await Wait(()=>!camera.Shots.Busy && list.Items.Count==1);
        var first=camera.Shots.Items.Single(s => s.Id == (Guid)list.SelectedValue);
        Check(first.Name=="河边全景" && first.Pose==native.Pose && first.Look.Professional==pro && first.Look.FilterStrength==81
            && first.Look.Quality.Detail==66 && native.RigThread!=Environment.CurrentManagedThreadId,
            "record captures current optics and immutable look on the account worker rather than the UI thread");
        native.Pose=native.Pose with{X=88,ForwardX=1,ForwardZ=0,Zoom=.8f,Blur=.1f,Brightness=.6f};
        name.Text="桥头近景";Click(record);await Wait(()=>!camera.Shots.Busy && list.Items.Count==2);
        var second=camera.Shots.Items.Single(s => s.Id == (Guid)list.SelectedValue);
        Check(second.Id!=first.Id && first.Pose.X!=second.Pose.X,"multiple named virtual shots preserve independent camera poses");
        name.Text=first.Name;Click(record);await Wait(()=>!camera.Shots.Busy && list.Items.Count==3);
        Check(camera.Shots.Items.Single(s=>s.Id==(Guid)list.SelectedValue).Name==first.Name+"（2）" && name.Text==first.Name+"（2）",
            "recording a repeated name assigns a unique name and updates the editable draft");
        Click(delete);list.SelectedValue=second.Id;name.Text=first.Name;Click(rename);
        Check(camera.Shots.Items.Single(s=>s.Id==second.Id).Name==first.Name+"（2）" && name.Text==first.Name+"（2）",
            "renaming cannot create another ambiguous shot name");
        name.Text="桥头特写";Click(rename);
        Check(camera.Shots.Items.Single(s=>s.Id==second.Id).Name=="桥头特写","rename persists the selected shot without changing its identity");
        list.SelectedValue=first.Id;
        Check(name.Text=="河边全景","selecting a shot loads its editable name");
        camera.SetPhotoFilter(CameraFilter.None);camera.SetProfessional(CameraProfessional.Default);camera.SetPhotoQuality(CameraPhotoQuality.Default);
        camera.SetMotion(new CameraMotion(FixedPoint:true,SmoothMovement:true,Cinematic:true,Breathing:true));
        Click(recall);await Wait(()=>!camera.Shots.Busy && native.Switches==1 && native.Filter==CameraFilter.OldMovie && !native.Motion.FixedPoint);
        Check(native.Pose==first.Pose && native.Professional==pro && native.Quality.Detail==66 && native.Motion.SmoothMovement && native.Motion.Cinematic && native.Motion.Breathing,
            "recall restores shot look and angle, releases old focus, and retains other motion preferences");
        ThemeSettings.Set(ThemeChoice.Light);((ScrollViewer)page.Content).ScrollToTop();await Task.Delay(100);Render(window,"shots-light");
        ThemeSettings.Set(ThemeChoice.Dark);await Task.Delay(100);Render(window,"shots-dark");
        window.Width=window.MinWidth;window.Height=window.MinHeight;await Task.Delay(100);Render(window,"shots-small-dark");
        int selection=list.SelectedIndex;Wheel(list,-120);window.UpdateLayout();
        Check(list.SelectedIndex==selection && ((ScrollViewer)page.Content).ScrollableHeight>0,"shot list allows page scrolling without accidentally recalling or selecting a different camera");
        window.Width=1080;window.Height=860;ThemeSettings.Set(ThemeChoice.Light);
        native.Map="Prairie";Click(recall);await Wait(()=>!camera.Shots.Busy);
        Check(camera.Shots.Notice.Contains("未完成") && native.Switches==1 && !native.Disposed,"failed cross-map recall reports failure without stopping injection");native.Map="CandleSpace";
        camera.EnableHiddenDrone();
        ((FeatureStateButton)camera.FindName("DroneDetachSwitch")).IsChecked=true;
        await Wait(()=>native.DroneDetached&&!camera.Shots.CanOperate&&!record.IsEnabled&&!recall.IsEnabled&&!reset.IsEnabled);
        Check(!record.IsEnabled && !recall.IsEnabled && !reset.IsEnabled,"locking the drone gates all virtual shot operations");
        ((FeatureStateButton)camera.FindName("DroneDetachSwitch")).IsChecked=false;await Wait(()=>record.IsEnabled);
        Click(reset);await Wait(()=>!camera.Shots.Busy && native.Resets==1);
        Check(camera.Shots.Items.Length==2,"restoring the native drone keeps the shot library");
        native.BlockRig=true;native.RigStarted=false;name.Text="后台机位";Click(record);await Wait(()=>native.RigStarted);
        Check(!record.IsEnabled && !name.IsEnabled && !camera.RecordingFrameRate.CanEdit,"pending native capture gates edits and duplicate commands");
        camera.Select(other);
        Check(list.Items.Count==0 && name.Text=="机位 1" && !record.IsEnabled,"another account has its own shot library and name draft while the old capture runs");
        name.Text="另一个账号草稿";native.BlockRig=false;await Wait(()=>new CameraShotStore(target,root).Load().Length==3);
        Check(list.Items.Count==0 && name.Text=="另一个账号草稿","completed hidden-account capture cannot overwrite selected account UI");
        camera.Select(target);await Wait(()=>record.IsEnabled);
        Check(list.Items.Count==3 && name.Text=="后台机位","switching back restores the original account list, selection and name");
        Click(delete);Check(list.Items.Count==2 && list.SelectedItem==null,"delete removes only the selected named shot");
        var legacy=target with{ProcessId=8767};
        var legacyShots=new[]{first with{Id=Guid.NewGuid(),Name="旧机位"},second with{Id=Guid.NewGuid(),Name="旧机位"}};
        new CameraShotStore(legacy,root).Save(legacyShots);camera.Select(legacy);
        var labels=list.Items.Cast<CameraMonitorPage.ShotChoice>().Select(s=>s.Label).ToArray();
        Check(labels.Length==2 && labels.Distinct().Count()==2 && labels.All(s=>s.Contains("列表第")),
            "legacy duplicate names display distinct list positions without collapsing different camera poses");
        list.SelectedValue=legacyShots[1].Id;
        Check(camera.Shots.Selected==legacyShots[1].Id && name.Text=="旧机位"
            && new CameraShotStore(legacy,root).Load().SequenceEqual(legacyShots),
            "legacy shot selection uses identity and never rewrites user names or poses during display");
        camera.Select(target);await Wait(()=>record.IsEnabled);
        navigation.Navigate(typeof(CameraPage));await Task.Delay(100);window.AllowExperimentalMonitor=true;navigation.Navigate(typeof(CameraMonitorPage));await Task.Delay(100);
        Check(ReferenceEquals(page,(await VisiblePage<CameraMonitorPage>(window))) && list.Items.Count==2 && !native.Disposed,"navigation reuses the motion page and preserves saved shots and account worker");
        native.InDrone=false;await Wait(()=>!record.IsEnabled);
        Check(!recall.IsEnabled && !reset.IsEnabled && list.Items.Count==2,"leaving drone mode keeps records but prevents camera writes");
        native.InDrone=true;await Wait(()=>record.IsEnabled);
        native.BlockRig=true;native.RigStarted=false;name.Text="取消机位";Click(record);await Wait(()=>native.RigStarted);
        window.Close();await Wait(()=>!window.IsVisible);
        Check(native.RigCancelled && native.Disposed && lease.Disposed && new CameraShotStore(target,root).Load().Length==2,
            "closing cancels the in-flight rig request, waits for the worker, preserves saved shots and releases the original UI lease");
        var reloaded=new CameraPage {CreateShotStore=t=>new(t,root)};reloaded.Select(target);
        Check(reloaded.Shots.Items.Length==2 && !reloaded.Shots.CanOperate,"a new tool session reloads the running account library without enabling camera controls");
    }
}


