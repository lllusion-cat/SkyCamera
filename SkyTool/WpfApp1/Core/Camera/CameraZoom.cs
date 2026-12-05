using System;
namespace InfiniteEnergy.Camera;

internal sealed record CameraZoom(bool Enabled = false, int Strength = 50, int Rate = 100)
{
    internal static readonly CameraZoom Default = new();
    // Approximate settling time is three times this value. Lower is more responsive.
    internal float SmoothSeconds => 2 * (0.06f + Strength * 0.0034f) * (100f / Rate);
    internal static CameraZoom Validate(CameraZoom settings)
    {
        settings ??= Default;
        if (settings.Strength is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(settings.Strength));
        if (settings.Rate is < 10 or > 300) throw new ArgumentOutOfRangeException(nameof(settings.Rate));
        return settings;
    }
}
