#nullable enable
using System.Windows;
using System.Windows.Media;
using InfiniteEnergy.Camera;
namespace WpfApp1;
public sealed partial class CameraRouteViewport
{
    private CameraRoute _orbitOverlay=CameraRoute.Empty;
    internal void UpdateOrbit(CameraRoute route)
    {
        if(ReferenceEquals(_orbitOverlay,route))return;
        bool first=_orbitOverlay.Points.Length==0&&route.Points.Length>0;
        _orbitOverlay=route;if(first)Fit();else InvalidateVisual();
    }
    private void DrawOrbit(DrawingContext dc)
    {
        var pen=new Pen(Brushes.MediumTurquoise,2){DashStyle=DashStyles.Dash};
        for(int i=0;i+1<_orbitOverlay.Points.Length;i++){
            for(int n=1;n<=8;n++)dc.DrawLine(pen,Project(_orbitOverlay.Position(i,(n-1)/8f)),Project(_orbitOverlay.Position(i,n/8f)));
        }
        foreach(int i in _orbitOverlay.CameraMarkerIndices){
            var pose=_orbitOverlay.Points[i].Pose;
            DrawCameraModel(dc,CameraRoute.V(pose),new(pose.ForwardX,pose.ForwardY,pose.ForwardZ),pose.Roll,Color.FromRgb(76,183,177));
        }
    }
}
