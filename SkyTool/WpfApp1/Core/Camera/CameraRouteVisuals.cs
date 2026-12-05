using System;
using System.Collections.Generic;
using System.Numerics;

namespace InfiniteEnergy.Camera;

internal interface ICameraRouteVisualController
{
    void SetRouteVisuals(CameraRoute route, bool path, bool cameras);
}

internal sealed record CameraWorldLine(Vector3 A, Vector3 B, int Kind);
internal static class CameraRouteVisuals
{
    internal const int MaximumLines = 192, SnapshotBytes = 8192, UniformStride = 8192;
    internal static CameraWorldLine[] Build(CameraRoute route, bool path, bool cameras)
    {
        route.Validate(); var lines = new List<CameraWorldLine>();
        void Line(Vector3 a, Vector3 b, int kind) { if (Vector3.DistanceSquared(a,b) > 1e-10f) lines.Add(new(a,b,kind)); }
        if (path) for (int i=0;i<route.Points.Length-1;i++) {
            // Cuts are a discontinuity, never a fictitious flight through space.
            if (route.Points[i].Path == CameraRoutePath.Cut) continue;
            int steps = route.Points[i].Path == CameraRoutePath.Curve ? 3 : 1;
            var a = route.Position(i,0);
            for (int j=1;j<=steps;j++) { var b=route.Position(i,j/(float)steps); Line(a,b,0); a=b; }
        }
        if (cameras) foreach (int index in route.CameraMarkerIndices) {
            var point=route.Points[index];
            var p=point.Pose; var eye=CameraRoute.V(p);
            var forward=new Vector3(p.ForwardX,p.ForwardY,p.ForwardZ);
            if (point.TargetKind == CameraRouteLook.Fixed && route.Target is {} target && Vector3.DistanceSquared(eye,target.Position)>.0001f)
                forward=Vector3.Normalize(target.Position-eye);
            var basis=CameraStationModel.Basis(forward,p.Roll);
            // Two records describe an oriented box and coaxial cylinder. The
            // shader intersects them directly instead of uploading every edge.
            lines.Add(new(eye,basis.Forward,CameraStationModel.ModelKind));
            lines.Add(new(basis.Right,basis.Up,CameraStationModel.BasisKind));
            Line(eye+basis.Forward*.75f,eye+basis.Forward*1.2f,2);
        }
        if(lines.Count>MaximumLines)throw new InvalidOperationException("空间路线超出可视化预算。");
        return lines.ToArray();
    }
    internal static byte[] Encode(CameraWorldLine[] lines, uint sequence)
    {
        if(lines.Length>MaximumLines)throw new ArgumentOutOfRangeException(nameof(lines));
        var data=new byte[SnapshotBytes]; BitConverter.GetBytes(sequence).CopyTo(data,0);
        BitConverter.GetBytes(lines.Length).CopyTo(data,4);
        for(int i=0;i<lines.Length;i++) {
            var line=lines[i]; float[] v={line.A.X,line.A.Y,line.A.Z,line.Kind,line.B.X,line.B.Y,line.B.Z,0};
            for(int j=0;j<v.Length;j++)BitConverter.GetBytes(v[j]).CopyTo(data,16+i*32+j*4);
        }
        return data;
    }
}

internal sealed partial class CameraController : ICameraRouteVisualController
{
    private CameraRoute _visualRoute;
    private bool _visualPath, _visualCameras;
    public void SetRouteVisuals(CameraRoute route, bool path, bool cameras)
    {
        route?.Validate(); _visualRoute=route; _visualPath=path; _visualCameras=cameras;
    }
}
