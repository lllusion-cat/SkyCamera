#nullable enable
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public sealed partial class CameraRouteViewport
{
    // A world-aligned triangular body rotates around Y; its lower tip stays
    // anchored to the interpolated player's feet in every preview view.
    private Point DrawPlayerModel(DrawingContext dc,Vector3 position,Color tint,double now)
    {
        // Keep distant players legible without allowing close markers to cover
        // the whole route. Only the glyph size changes, never its world anchor.
        float size=(float)Math.Clamp(1,36/(1.85*Scale),80/(1.85*Scale));
        var feet=CameraPlayerGeometry.Feet(position);
        Vector3 At(float x,float y,float z)=>feet+new Vector3(x,y,z)*size;
        double angle=now%8*(Math.PI/4);
        var vertices=new Vector3[4];
        for(int i=0;i<3;i++){
            double a=angle+i*Math.PI*2/3;
            vertices[i]=At((float)Math.Cos(a)*.38f,1.2f,(float)Math.Sin(a)*.38f);
        }
        vertices[3]=feet;
        var faces=new[]{new[]{0,2,1},new[]{0,1,3},new[]{1,2,3},new[]{2,0,3}};
        Color Shade(double light)=>Color.FromRgb((byte)Math.Clamp(tint.R*light,0,255),
            (byte)Math.Clamp(tint.G*light,0,255),(byte)Math.Clamp(tint.B*light,0,255));
        var edge=new Pen(new SolidColorBrush(Shade(.52)),.85){LineJoin=PenLineJoin.Round};
        var light=new Vector3D(-.45,.8,.55);light.Normalize();
        foreach(var face in faces.OrderBy(f=>f.Average(i=>Vector3D.DotProduct(V(vertices[i]),Eye)))){
            var a=vertices[face[0]];var b=vertices[face[1]];var c=vertices[face[2]];
            var normal=Vector3D.CrossProduct(V(b-a),V(c-a));normal.Normalize();
            // Triangle indices wind outward, including the upper cap.
            double illumination=.73+.27*Vector3D.DotProduct(normal,light);
            var points=face.Select(i=>Project(vertices[i])).ToArray();
            var geometry=new StreamGeometry();
            using(var path=geometry.Open()){
                path.BeginFigure(points[0],true,true);
                path.LineTo(points[1],true,false);path.LineTo(points[2],true,false);
            }
            geometry.Freeze();dc.DrawGeometry(new SolidColorBrush(Shade(illumination)),edge,geometry);
        }
        var head=Project(At(0,1.59f,0));
        double radius=.23*size*Scale;
        var sphere=new RadialGradientBrush {
            Center=new Point(.36,.32),GradientOrigin=new Point(.28,.23),RadiusX=.78,RadiusY=.78
        };
        sphere.GradientStops.Add(new(Color.FromRgb(239,255,247),0));
        sphere.GradientStops.Add(new(tint,.38));sphere.GradientStops.Add(new(Shade(.5),1));
        sphere.Freeze();dc.DrawEllipse(sphere,edge,head,radius,radius);
        return new Point(head.X+radius,head.Y-radius);
    }
}
