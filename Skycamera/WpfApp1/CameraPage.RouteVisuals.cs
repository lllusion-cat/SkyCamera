#nullable enable
namespace WpfApp1;

public partial class CameraPage
{
    internal (bool Path,bool Cameras) RouteVisualSettings => (_workspace?.ShowWorldRoute==true,_workspace?.ShowWorldCameras==true);
    internal void SetRouteVisuals(bool path,bool cameras)
    {
        if(_workspace==null)return;
        _workspace.ShowWorldRoute=path;_workspace.ShowWorldCameras=cameras;Refresh();
    }
}
