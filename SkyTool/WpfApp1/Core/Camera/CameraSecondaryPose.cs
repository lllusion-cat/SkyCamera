using System;
using System.IO;
using System.Numerics;

namespace InfiniteEnergy.Camera;

// The composed native camera uses row vectors: right, up, forward, position.
// Preserve the native flags/unknown optical words; only the proven FOV and
// transform are replaced. This never changes the live drone or character.
internal static class CameraSecondaryPose
{
    internal static byte[] FromShot(byte[] source, CameraRigPose pose)
    {
        pose.Validate();
        CameraSecondaryFrameExperiment.AlternatePose(source); // validate native header/basis
        var result = (byte[])source.Clone();
        // Drone rig forward points opposite to the composed native transform's
        // viewing axis. This mapping is verified against the live drone pose.
        var forward = -Vector3.Normalize(new(pose.ForwardX, pose.ForwardY, pose.ForwardZ));
        float horizontal = MathF.Sqrt(forward.X * forward.X + forward.Z * forward.Z);
        var right = horizontal > .00001f ? new Vector3(forward.Z / horizontal, 0, -forward.X / horizontal) : Vector3.UnitX;
        var up = Vector3.Normalize(Vector3.Cross(forward, right));
        var rolledRight = right * MathF.Cos(pose.Roll) + up * MathF.Sin(pose.Roll);
        var rolledUp = up * MathF.Cos(pose.Roll) - right * MathF.Sin(pose.Roll);
        void F(int at, float value) => BitConverter.GetBytes(value).CopyTo(result, at);
        void Row(int at, Vector3 value, float w) { F(at, value.X); F(at + 4, value.Y); F(at + 8, value.Z); F(at + 12, w); }
        F(4, pose.FieldOfView);
        Row(16, rolledRight, 0); Row(32, rolledUp, 0); Row(48, forward, 0);
        Row(64, new(pose.X, pose.Y, pose.Z), 1);
        // Keep the experimentally verified projection range.
        if (pose.FieldOfView is < .1f or > 3.1f) throw new InvalidDataException("副机位视野超出当前支持范围");
        CameraSecondaryFrameExperiment.AlternatePose(result);
        return result;
    }
}
