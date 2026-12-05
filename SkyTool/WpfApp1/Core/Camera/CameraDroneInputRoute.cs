using System;
using System.IO;

namespace InfiniteEnergy.Camera;

// The native selfie/tripod input-release byte, scoped to a captured local drone.
// Capture ownership and baseline; the native publication hook releases input.
// Polling never writes the release flag. Cleanup restores a captured baseline.
internal sealed class CameraDroneInputRoute(Func<long, int, byte[]> read, Action<long, byte[]> write, long module)
{
    private long _context, _player, _camera, _route;
    private byte _original;
    private bool _conflict;
    internal bool Captured => _route != 0;
    internal long Route => _route;
    private long Q(long p) => BitConverter.ToInt64(read(p, 8));
    private byte B(long p) => read(p, 1)[0];
    private bool Local(long context, long player)
        => Q(module + 0x4728460) == context && Q(context) == module + 0x2437900
            && Q(context + 0x330) + 0x30 == player && Q(player) == module + 0x2495CC0 && B(player + 0xB930) == 1;
    private long Drone(long context, long player)
    {
        if (!Local(context, player)) return 0;
        long manager = Q(context + 0x878);
        if (manager < 0x10000) return 0;
        long camera = Q(manager + 0x70);
        return camera >= 0x10000 && B(camera + 0x64) == 1 && B(camera + 0x38) == 4
            && Q(camera + 0x48) == player ? camera : 0;
    }
    internal bool Update(long context, long player)
    {
        if (_conflict) throw new InvalidDataException("无人机输入已变化，请关闭锁定后重试");
        long camera = Drone(context, player);
        if (Captured && (context != _context || player != _player || camera != _camera)) Restore();
        if (camera == 0) return false;
        if (Captured)
        {
            if (Q(player + 0xE8) != _route || Q(_route + 8) != player || B(_route) > 1)
            {
                _conflict = true;
                throw new InvalidDataException("无人机人物输入状态已变化，已停止悬停");
            }
            return true;
        }
        long route = Q(player + 0xE8);
        if (route < 0x10000 || Q(route + 8) != player)
            throw new InvalidDataException("无人机人物输入归属校验失败");
        byte original = B(route);
        if (original > 1) throw new InvalidDataException("无人机人物输入标志无效");
        _context = context; _player = player; _camera = camera; _original = original; _route = route;
        return true;
    }
    internal void Reset() { Restore(); _conflict = false; }
    internal void Restore()
    {
        if (!Captured) return;
        // Native transitions can destroy the old camera. Check the live manager
        // first, before dereferencing any captured camera or input object.
        if (!Local(_context, _player)) { _route = 0; return; }
        long manager = Q(_context + 0x878);
        if (manager < 0x10000 || Q(manager + 0x70) != _camera) { _route = 0; return; }
        if (B(_camera + 0x64) != 1 || B(_camera + 0x38) != 4 || Q(_camera + 0x48) != _player
            || Q(_player + 0xE8) != _route || Q(_route + 8) != _player) { _route = 0; return; }
        byte current = B(_route);
        if (current > 1) throw new InvalidDataException("人物输入恢复冲突，请重试关闭");
        if (_original == 0 && current == 1)
        {
            write(_route, new byte[] { 0 });
            if (B(_route) != 0) throw new InvalidDataException("人物输入恢复读回失败，请重试关闭");
        }
        _route = 0;
    }
}
