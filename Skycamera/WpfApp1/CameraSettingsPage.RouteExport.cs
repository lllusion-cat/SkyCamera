using System.Windows;
using Microsoft.Win32;

namespace WpfApp1;

public partial class CameraSettingsPage
{
    private CameraRouteExportSettings _routeExport;
    internal Func<string> PickExportDirectory=()=>{
        var picker=new OpenFolderDialog{Title="选择运镜脚本导出文件夹"};
        return picker.ShowDialog()==true?picker.FolderName:null;
    };
    private void InitializeRouteExport()
    {
        _routeExport=_camera?.RouteExportSettings??new();_routeExport.Load();
        RouteExportPathText.Text=_routeExport.DirectoryPath;
        RouteExportPathNotice.Text=_routeExport.Error.Length>0?"读取导出路径失败："+_routeExport.Error:"未设置时，首次导出会提示选择文件夹。";
        Loaded+=(_,_)=>{if(!RouteExportPathText.IsKeyboardFocusWithin)RouteExportPathText.Text=_routeExport.DirectoryPath;};
    }
    private void ChooseRouteExportPathClicked(object sender,RoutedEventArgs e)
    {var path=PickExportDirectory();if(path!=null){RouteExportPathText.Text=path;SaveRouteExportPathClicked(sender,e);}}
    private void SaveRouteExportPathClicked(object sender,RoutedEventArgs e)
    {
        try{_routeExport.Save(RouteExportPathText.Text);RouteExportPathText.Text=_routeExport.DirectoryPath;
            RouteExportPathNotice.Text=_routeExport.DirectoryPath.Length>0?"导出路径已保存，后续导出沿用此文件夹。":"已清空，下一次导出会选择文件夹。";}
        catch(Exception ex){RouteExportPathNotice.Text="保存失败："+ex.Message;}
    }
}
