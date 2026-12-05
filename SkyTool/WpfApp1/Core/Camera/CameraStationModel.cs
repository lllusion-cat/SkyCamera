using System;
using System.Numerics;

namespace InfiniteEnergy.Camera;

// Shared proportions and basis for the game marker and the desktop schematic.
internal static class CameraStationModel
{
    internal const float HalfWidth=.36f, HalfHeight=.25f, HalfDepth=.3f, LensRadius=.19f, LensLength=.38f;
    internal const float GameScale=.5f;
    internal const int ModelKind=3, BasisKind=4;
    internal static (Vector3 Forward,Vector3 Right,Vector3 Up) Basis(Vector3 direction,float roll=0)
    {
        var forward=Vector3.Normalize(direction);
        var reference=MathF.Abs(forward.Y)>.98f?Vector3.UnitZ:Vector3.UnitY;
        var right=Vector3.Normalize(Vector3.Cross(forward,reference));
        var up=Vector3.Cross(right,forward);
        var rotation=Quaternion.CreateFromAxisAngle(forward,roll);
        return(forward,Vector3.Transform(right,rotation),Vector3.Transform(up,rotation));
    }
}
