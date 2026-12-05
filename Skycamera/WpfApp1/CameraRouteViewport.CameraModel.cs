#nullable enable
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public sealed partial class CameraRouteViewport
{
    private void DrawCameraModel(DrawingContext dc,Vector3 position,Vector3 direction,float roll,Color tint)
    {
        var (forward,right,up)=CameraStationModel.Basis(direction,roll);
        float size=(float)Math.Clamp(32/Scale,.4,1e5);
        Vector3 At(float x,float y,float z)=>position+(right*x+up*y+forward*z)*size;
        var vertices=new List<Vector3>();
        float w=CameraStationModel.HalfWidth,h=CameraStationModel.HalfHeight,d=CameraStationModel.HalfDepth;
        foreach(float z in new[]{-d,d})foreach(var xy in new[]{(-w,-h),(w,-h),(w,h),(-w,h)})vertices.Add(At(xy.Item1,xy.Item2,z));
        var faces=new List<(int[] Indices,bool Lens)>();
        faces.Add((new[]{3,2,1,0},false));faces.Add((new[]{4,5,6,7},false));
        for(int i=0;i<4;i++)faces.Add((new[]{i,(i+1)%4,(i+1)%4+4,i+4},false));
        const int sides=12;
        foreach(float z in new[]{d,d+CameraStationModel.LensLength})for(int i=0;i<sides;i++){
            float a=i*MathF.Tau/sides;
            vertices.Add(At(MathF.Cos(a)*CameraStationModel.LensRadius,MathF.Sin(a)*CameraStationModel.LensRadius,z));
        }
        for(int i=0;i<sides;i++)faces.Add((new[]{8+i,8+(i+1)%sides,8+sides+(i+1)%sides,8+sides+i},true));
        faces.Add((Enumerable.Range(8+sides,sides).ToArray(),true));
        var light=new Vector3D(-.45,.8,.55);light.Normalize();
        Color Shade(double factor)=>Color.FromRgb((byte)Math.Clamp(tint.R*factor,0,255),(byte)Math.Clamp(tint.G*factor,0,255),(byte)Math.Clamp(tint.B*factor,0,255));
        foreach(var face in faces.OrderBy(f=>f.Indices.Average(i=>Vector3D.DotProduct(V(vertices[i]),Eye)))){
            var a=vertices[face.Indices[0]];var b=vertices[face.Indices[1]];var c=vertices[face.Indices[2]];
            var normal=Vector3D.CrossProduct(V(b-a),V(c-a));normal.Normalize();
            double brightness=(face.Lens ? .48 : .85)+.18*Vector3D.DotProduct(normal,light);
            var geometry=new StreamGeometry();
            using(var path=geometry.Open()){
                path.BeginFigure(Project(a),true,true);
                foreach(int i in face.Indices.Skip(1))path.LineTo(Project(vertices[i]),true,false);
            }
            geometry.Freeze();dc.DrawGeometry(new SolidColorBrush(Shade(brightness)),new Pen(new SolidColorBrush(Shade(.38)),.85),geometry);
        }
    }
}
