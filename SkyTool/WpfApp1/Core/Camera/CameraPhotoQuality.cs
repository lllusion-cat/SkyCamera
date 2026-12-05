using System;

namespace InfiniteEnergy.Camera;

internal sealed record CameraPhotoQuality
{
    internal static readonly CameraPhotoQuality Default = new();
    internal bool Enabled { get; init; }
    internal int Detail { get; init; } = 35;
    internal int RenderPercent { get; init; } = 200;
    internal bool SceneResolution { get; init; }
    internal static readonly int[] RenderPercents = { 100, 150, 200 };
    internal const int MaximumDimension = 8192, MaximumPixels = 16 * 1024 * 1024;
    internal static CameraPhotoQuality Validate(CameraPhotoQuality value)
    {
        value ??= Default;
        if (value.Detail is < 0 or > 100 || Array.IndexOf(RenderPercents, value.RenderPercent) < 0) throw new ArgumentOutOfRangeException(nameof(value));
        return value.Enabled ? value : Default;
    }
    internal (int Width, int Height) RenderSize(int width, int height)
    {
        Validate(this);
        if (width is < 8 or > 16384 || height is < 8 or > 16384) throw new ArgumentOutOfRangeException(nameof(width));
        int percent = Enabled ? RenderPercent : 100;
        long w = (long)width * percent / 100, h = (long)height * percent / 100;
        return w <= MaximumDimension && h <= MaximumDimension && w * h <= MaximumPixels
            ? ((int)w, (int)h) : (width, height);
    }
}
