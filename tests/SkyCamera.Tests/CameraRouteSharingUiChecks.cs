using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task RouteSharingUi()
    {
        string root=Path.Combine(Output,"route-sharing-ui",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var exportSettings=new CameraRouteExportSettings(Path.Combine(root,"export.json"));
        var window=new MainWindow(preview:true,routeExportStore:exportSettings);window.Show();await Task.Delay(80);
        var session=(await VisiblePage<CameraPage>(window));var account=new GameProcessIdentity(33771,998,"Sky","C:/sharing-ui/Sky.exe","");
        var native=new FakeCamera{InCamera=true,InDrone=true};session.CreateController=_=>native;session.AcquireLease=_=>new FakeLease();
        session.CreateRouteStore=t=>new(t,Path.Combine(root,"routes"));session.Select(account);
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");navigation.Navigate(typeof(CameraMotionPage));await Task.Delay(80);
        var page=(await VisiblePage<CameraMotionPage>(window));
        string selectedFile=null;int prompts=0,picks=0;
        page.PickRouteScript=()=>selectedFile;page.PickRouteDirectory=()=>{picks++;return root;};page.ChooseRouteMap=message=>{prompts++;return MessageBoxResult.Yes;};page.ConfirmRouteSharing=message=>{prompts++;return message.Contains(CameraRouteScript.SharingWarning);};
        var line=CameraRouteChecks.Line();var route=line with{Points=[line.Points[0] with{Look=CameraRouteLook.Player,Aim=CameraRouteAim.Soft,PlayerIdentity="unrelated-remote-session"},line.Points[1]],Target=new(line.Points[0].Map,4,5,6)};
        var script=CameraRouteScript.Create(new(Guid.NewGuid(),"社区环绕",route,route.Points[0].Id),AppInformation.Version,true,true,50);
        selectedFile=script.Write(root,AppInformation.Version);
        await page.ImportRouteScriptAsync();await Task.Delay(100);
        var imported=session.Routes.Route;var list=(ListBox)page.FindName("RouteList");var warning=(TextBlock)page.FindName("RouteMissingTargetWarning");
        Check(session.RouteTracks.Items.Length==2&&session.RouteTracks.Name=="社区环绕"&&imported.Points[0].Id!=route.Points[0].Id
            &&session.Routes.Selected==imported.Points[0].Id&&imported.Target==route.Target&&native.Switches==0&&native.RouteStarts==0,
            "import adds an independent selected route with fresh frame identities and never moves or starts the game camera");
        Check(prompts==1&&warning.Visibility==Visibility.Visible&&warning.Text=="该段轨迹存在关键帧任务目标丢失"&&warning.FontSize<16,
            "import warns about portable player bindings and shows the exact smaller missing-target heading");
        await Wait(()=>list.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem);
        var missing=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);var valid=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
        Check(missing.ToolTip!=null&&missing.Tag?.ToString()=="MissingTarget"&&missing.FontWeight==FontWeights.Bold
            &&valid.ToolTip==null,"only the keyframe with a lost player receives a red error style and repair hint");
        Render(window,"route-sharing-missing-light");ThemeSettings.Set(ThemeChoice.Dark);await Task.Delay(80);Render(window,"route-sharing-missing-dark");
        await page.ExportRouteScriptAsync();Check(picks==1&&exportSettings.DirectoryPath==root&&prompts==2&&session.Routes.Notice.Contains("已导出"),"first export asks for a directory, remembers it and includes the sharing warning");
        await page.ExportRouteScriptAsync();Check(picks==1&&prompts==3&&Directory.GetFiles(root,"社区环绕*.skyroute").Length==3,"subsequent exports reuse the saved directory and retain older files");
        var before=Directory.GetFiles(root,"*.skyroute");
        page.ChooseRouteMap=_=>MessageBoxResult.Cancel;await page.ExportRouteScriptAsync();
        Check(!Directory.GetFiles(root,"*.skyroute").Except(before).Any(),"cancel leaves the export folder untouched");
        page.ChooseRouteMap=_=>MessageBoxResult.No;await page.ExportRouteScriptAsync();
        var relative=Directory.GetFiles(root,"*.skyroute").Except(before).Single();
        Check(CameraRouteScript.Read(relative,AppInformation.Version).IsRelative,"choosing no exports a portable script");
        var target=(ComboBox)page.FindName("RouteTargetPicker");target.SelectedIndex=0;await Task.Delay(80);
        Check(warning.Visibility==Visibility.Collapsed&&session.MissingRoutePlayers.Length==0&&((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0)).ToolTip==null,
            "changing the affected keyframe to no-target mode clears both the error style and heading immediately");
        target.SelectedIndex=2;await Task.Delay(80);Check(warning.Visibility==Visibility.Visible,"switching back to unbound player tracking restores the missing-target error");
        var self=new ScenePlayerEntry(0,true,1,2,3,0){SessionIdentity="local-actor",Target=new(account.ProcessId,line.Points[0].Map,1,2,0,true,"local")};
        native.ScenePlayers=new(){Available=true,ProcessId=account.ProcessId,MapKey=line.Points[0].Map,Players=[self]};
        ((FeatureStateButton)session.FindName("InjectionSwitch")).IsChecked=true;await Wait(()=>session.CanUseDrone);session.FetchPlayers();
        await Wait(()=>session.PlayerPanel(CameraPlayerTrackOwner.Route).Rows.Length==1);session.SelectPlayer(CameraPlayerTrackOwner.Route,"local-actor");
        await Wait(()=>warning.Visibility==Visibility.Collapsed);Check(session.MissingRoutePlayers.Length==0,"choosing a valid local scene player repairs the imported frame without changing its tracking mode");
        native.ScenePlayers=WithPlayers(native.ScenePlayers,[]);await Wait(()=>warning.Visibility==Visibility.Visible);
        Check(session.Routes.Route.Points[0].PlayerIdentity==null,"a tracked player leaving the scene reopens the matching keyframe error");
        int previous=session.RouteTracks.Items.Length, switches=native.Switches;var anchor=native.Pose;
        native.FailRig=true;selectedFile=relative;await page.ImportRouteScriptAsync();
        await Wait(()=>!session.Routes.Busy && session.Routes.Notice.Contains("未导入相对轨迹"));
        Check(session.RouteTracks.Items.Length==previous && native.Switches==switches,"failed drone capture keeps the existing library and camera intact");
        native.FailRig=false;native.Map="Dawn";await page.ImportRouteScriptAsync();
        await Wait(()=>!session.Routes.Busy && session.RouteTracks.Items.Length==previous+1);
        var placed=session.Routes.Route.Points[0];
        Check(placed.Map==native.Map && placed.Pose.X==anchor.X && placed.Pose.Y==anchor.Y && placed.Pose.Z==anchor.Z
            && native.Switches==switches && native.Pose==anchor,"relative import starts at the current drone without moving it");
        int count=session.RouteTracks.Items.Length;selectedFile=Path.Combine(root,"broken.skyroute");File.WriteAllText(selectedFile,"{broken");await page.ImportRouteScriptAsync();
        Check(session.RouteTracks.Items.Length==count&&session.Routes.Notice.Contains("导入失败"),"bad import leaves all existing tracks intact and reports the error");
        selectedFile=script.Write(root,AppInformation.Version);page.ConfirmRouteSharing=_=>{session.Select(account with{ProcessId=33772});return true;};await page.ImportRouteScriptAsync();
        Check(session.RouteTracks.Items.Length==1,"an account switch during import confirmation cannot inject a script into the replacement account");
        session.Select(account);navigation.Navigate(typeof(CameraSettingsPage));await Task.Delay(80);
        var settings=(await VisiblePage<CameraSettingsPage>(window));var exportPath=(TextBox)settings.FindName("RouteExportPathText");
        Check(exportPath.Text==root,"settings reflects the directory remembered during first export");
        exportPath.Text=Path.Combine(root,"changed");((Button)settings.FindName("SaveRouteExportPathButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(exportSettings.DirectoryPath==exportPath.Text,"saving a new directory in settings changes subsequent route export destinations");
        bool navigated=navigation.Navigate(typeof(CameraMonitorPage));await Task.Delay(80);
        Check(navigated && (await VisiblePage<CameraMonitorPage>(window)).IsVisible,
            "multi-account monitor is accessible from normal navigation");
        window.Close();await Wait(()=>!window.IsVisible);ThemeSettings.Set(ThemeChoice.Light);
    }
}
