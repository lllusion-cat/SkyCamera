using System;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;

// Native availability, input, mode transition and movement all consume this flag.
// Never edit inventory ownership, the camera mode, pose or input fields.
internal sealed class CameraDroneGate(Func<long, int, byte[]> read, Action<long, byte[]> write, long moduleBase)
{
    internal const long Flag = 0x4783F12;
    internal static readonly (long Site, string Bytes)[] Readers =
    {
        (0x192EAA6, "440FB62D6454E502"), // Native toggle, before CameraDroneToggleOn/Off.
        (0x19358DD, "440FB63D2DE6E402"), // Native flight update.
        (0x19359F4, "440FB63D16E5E402"), // Native input and mode transition.
        (0x1937EB7, "0FB63D54C0E402"),   // Native camera update.
        (0x193B0E7, "0FB61D248EE402")    // Availability predicate used by the game UI.
    };
    private bool _captured;
    private byte _original;
    internal bool Enabled => _captured;

    private void Validate()
    {
        foreach (var (site, bytes) in Readers)
        {
            var expected = Convert.FromHexString(bytes);
            if (!read(moduleBase + site, expected.Length).SequenceEqual(expected))
                throw new InvalidDataException("原生无人机入口指令校验失败");
        }
    }
    private byte Value()
    {
        byte value = read(moduleBase + Flag, 1)[0];
        if (value > 1) throw new InvalidDataException("原生无人机启用标志已变化");
        return value;
    }
    internal void Enable()
    {
        if (_captured)
        {
            if (Value() != 1) throw new InvalidDataException("无人机启用读回不一致，未重复覆盖");
            return;
        }
        Validate();
        _original = Value();
        // Retain the baseline before a write that may succeed and then report failure.
        _captured = true;
        if (_original == 0) write(moduleBase + Flag, new byte[] { 1 });
        if (Value() != 1) throw new InvalidDataException("无人机启用读回不一致");
    }
    internal bool Restore(bool inDrone)
    {
        if (!_captured) return true;
        if (_original == 0)
        {
            byte current = Value();
            if (current == 1)
            {
                // The same gate guards the native exit button. Keep it available
                // until the game has completed its own flight-to-handheld transition.
                if (inDrone) return false;
                Validate();
                write(moduleBase + Flag, new byte[] { 0 });
                if (Value() != 0) throw new InvalidDataException("无人机恢复读回不一致，请重试关闭");
            }
        }
        _captured = false;
        return true;
    }
}
