#nullable enable
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraMotionPage
{
    private bool _sharingBusy;
    internal Func<string?> PickRouteScript=()=>{
        var picker=new OpenFileDialog{Title="导入运镜轨迹",Filter="SkyCamera 运镜脚本 (*.skyroute)|*.skyroute|JSON 文件 (*.json)|*.json",CheckFileExists=true};
        return picker.ShowDialog()==true?picker.FileName:null;
    };
    internal Func<string?> PickRouteDirectory=()=>{
        var picker=new OpenFolderDialog{Title="选择运镜脚本导出文件夹（以后沿用，可在设置修改）"};
        return picker.ShowDialog()==true?picker.FolderName:null;
    };
    internal Func<string,MessageBoxResult> ChooseRouteMap=message=>MessageBox.Show(message,"导出运镜轨迹",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
    internal Func<string,bool> ConfirmRouteSharing=message=>MessageBox.Show(message,"运镜脚本分享提示",MessageBoxButton.OKCancel,MessageBoxImage.Warning)==MessageBoxResult.OK;
    private void RefreshRouteSharing()
    {
        RouteScriptImportButton.IsEnabled=!_sharingBusy&&_session.Routes.CanEdit&&_session.RouteTracks.Items.Length<CameraRouteLibrary.MaximumTracks;
        RouteScriptExportButton.IsEnabled=!_sharingBusy&&_session.Routes.CanEdit;
        var missing=_session.MissingRoutePlayers.ToHashSet();
        RouteMissingTargetWarning.Visibility=missing.Count>0?Visibility.Visible:Visibility.Collapsed;
        foreach(var point in _session.Routes.Route.Points){
            if(RouteList.ItemContainerGenerator.ContainerFromItem(point) is not ListBoxItem item)continue;
            if(missing.Contains(point.Id)){
                item.Tag="MissingTarget";
                item.ToolTip="追踪人物丢失：请在关键帧编辑中重新选择人物，或切换为固定注视／无目标运镜。";
            }else{
                item.ClearValue(FrameworkElement.TagProperty);item.ClearValue(FrameworkElement.ToolTipProperty);
            }
        }
    }
    private async void RouteScriptImportClicked(object sender,RoutedEventArgs e)=>await ImportRouteScriptAsync();
    internal async Task ImportRouteScriptAsync()
    {
        if(!RouteScriptImportButton.IsEnabled||_session.CurrentTarget is not {} account)return;
        _sharingBusy=true;RefreshRouteSharing();
        try{
            string? path=PickRouteScript();if(path==null)return;
            var script=await Task.Run(()=>CameraRouteScript.Read(path,AppInformation.Version));
            if(_session.CurrentTarget!=account)return;
            int missing=script.Track.Route.Points.Count(p=>p.TargetKind==CameraRouteLook.Player);
            if(!ConfirmRouteSharing($"{(script.IsRelative?"跨地图相对轨迹：将以当前无人机位置作为第一帧，固定目标同步平移。\n":"")}将导入“{script.Track.Name}”，共 {script.Track.Route.Points.Length} 个关键帧，其中 {missing} 帧需要重新指定人物。\n\n{CameraRouteScript.SharingWarning}\n\n导入后新建独立轨迹，不自动移动镜头或开始播放。"))return;
            _session.ImportRouteScript(account,script);
        }catch(Exception ex){_session.RouteSharingNotice(account,"导入失败："+ex.Message);SkyCameraDebug.Exception("route.script-import-failed",ex);}
        finally{_sharingBusy=false;RefreshRouteSharing();}
    }
    private async void RouteScriptExportClicked(object sender,RoutedEventArgs e)=>await ExportRouteScriptAsync();
    internal async Task ExportRouteScriptAsync()
    {
        if(!RouteScriptExportButton.IsEnabled||_session.CurrentTarget is not {} account)return;
        _sharingBusy=true;RefreshRouteSharing();
        try{
            var script=_session.CreateRouteScript();if(script==null)return;
            var choice=ChooseRouteMap($"导出当前轨迹“{script.Track.Name}”时，是否记录地图信息？\n\n是：保留原地图和绝对机位。\n否：以第一帧为原点，导入时对齐当前无人机，可跨地图使用。\n\n{CameraRouteScript.SharingWarning}");
            if(_session.CurrentTarget!=account || choice is not (MessageBoxResult.Yes or MessageBoxResult.No))return;
            if(choice==MessageBoxResult.No)script=script.Relative();
            var settings=_session.RouteExportSettings;string directory=settings.DirectoryPath;
            if(directory.Length==0){
                var picked=PickRouteDirectory();if(picked==null)return;
                if(_session.CurrentTarget!=account)return;
                settings.Save(picked);directory=settings.DirectoryPath;
            }
            if(_session.CurrentTarget!=account)return;
            string path=await Task.Run(()=>script.Write(directory,AppInformation.Version));
            _session.RouteSharingNotice(account,"已导出："+path);
            SkyCameraDebug.Record("route.script-exported",new{account,path,script.Track.Name});
        }catch(Exception ex){_session.RouteSharingNotice(account,"导出失败："+ex.Message);SkyCameraDebug.Exception("route.script-export-failed",ex);}
        finally{_sharingBusy=false;RefreshRouteSharing();}
    }
}
