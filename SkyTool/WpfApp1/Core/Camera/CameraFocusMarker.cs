using System;

namespace InfiniteEnergy.Camera;

// One immutable world point per native focus capture, never per camera frame.
internal sealed record CameraFocusMarker(float X, float Y, float Z, uint Revision, long Scene, bool SeeThrough = false, bool Dynamic = false,
    bool RouteVisuals = false, bool ShowTarget = true)
{
    internal static CameraFocusMarker Read(ActivityMemory memory, long shared, long context, long player)
    {
        if (shared == 0) return null;
        if(BitConverter.ToInt64(memory.Read(shared,8))==CameraRouteMarker.Magic)
            return CameraRouteMarker.Read(memory.Read,shared,context,player,System.Diagnostics.Stopwatch.GetTimestamp());
        byte[] state = memory.Read(shared + 392, 120);
        uint sequence = BitConverter.ToUInt32(state, 76);
        if ((sequence & 1) != 0 || BitConverter.ToInt32(state, 0) is not (1 or 2) || BitConverter.ToInt32(state, 12) != 1
            || BitConverter.ToUInt32(state, 8) != BitConverter.ToUInt32(state, 72)
            || BitConverter.ToInt64(state, 40) != context || BitConverter.ToInt64(state, 48) != player
            || BitConverter.ToInt64(state, 16) == 0 || BitConverter.ToInt64(state, 16) != BitConverter.ToInt64(state, 56)) return null;
        float x = BitConverter.ToSingle(state, 84), y = BitConverter.ToSingle(state, 88), z = BitConverter.ToSingle(state, 92);
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)
            || MathF.Abs(x) > 2000000 || MathF.Abs(y) > 2000000 || MathF.Abs(z) > 2000000
            || unchecked((uint)memory.Int32(shared + 468)) != sequence) return null;
        return new(x, y, z, BitConverter.ToUInt32(state, 72), BitConverter.ToInt64(state, 56));
    }
}
