using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal sealed record CameraSpatialPose(string Map, float X, float Y, float Z, float ForwardX, float ForwardY, float ForwardZ);
internal interface ICameraSpatialPreviewController
{
    CameraSpatialPose ReadSpatialPose(CancellationToken token);
}

internal sealed partial class CameraController : ICameraSpatialPreviewController
{
    // A read-only observation: never request a capture, change a rig or enqueue
    // work on the game's render thread just to draw the external schematic.
    public CameraSpatialPose ReadSpatialPose(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_memory == null || !_mayBeInstalled || _memory.HasExited)
            throw new InvalidDataException("等待相机注入。");
        var actor = LocalActorResolver.Resolve(_memory, _layout);
        long camera = _memory.Pointer(_memory.Pointer(actor.Context + 0x878) + 0x70);
        bool Active() => _memory.Byte(camera + 0x38) == 4 && _memory.Byte(camera + 0x64) == 1
            && _memory.Pointer(camera + 0x48) == actor.Player;
        if (!Active()) throw new InvalidDataException("进入无人机取景后显示实时机位。");
        long node = _memory.Pointer(_memory.Pointer(camera + 0x88) + 0x10);
        string map = CameraShotProtocol.Map(_memory.Read, _memory.ModuleBase);
        byte[] data = null;
        bool stable = false;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            var before = _memory.Read(node + 0x130, 12);
            var snapshot = _memory.Read(node + 0x130, 28);
            var after = _memory.Read(node + 0x130, 12);
            if (before.AsSpan().SequenceEqual(after) && snapshot.AsSpan(0, 12).SequenceEqual(after))
            { data = snapshot; stable = true; break; }
            token.ThrowIfCancellationRequested();
        }
        if (!stable) throw new InvalidDataException("无人机正在移动，暂时无法取得一致的空间坐标。");
        float F(int offset) => BitConverter.ToSingle(data, offset);
        var values = new[] { F(0), F(4), F(8), F(16), F(20), F(24) };
        float length = values.Skip(3).Sum(v => v * v);
        if (values.Any(v => !float.IsFinite(v) || Math.Abs(v) > 1e6f) || length is < .25f or > 4f)
            throw new InvalidDataException("机位空间数据暂不可用。");
        token.ThrowIfCancellationRequested();
        if (LocalActorResolver.Resolve(_memory, _layout) != actor || !Active()
            || camera != _memory.Pointer(_memory.Pointer(actor.Context + 0x878) + 0x70)
            || node != _memory.Pointer(_memory.Pointer(camera + 0x88) + 0x10)
            || map != CameraShotProtocol.Map(_memory.Read, _memory.ModuleBase))
            throw new InvalidDataException("场景已变化，丢弃本次机位预览。");
        float norm = MathF.Sqrt(length);
        return new(map, values[0], values[1], values[2], values[3] / norm, values[4] / norm, values[5] / norm);
    }
}
