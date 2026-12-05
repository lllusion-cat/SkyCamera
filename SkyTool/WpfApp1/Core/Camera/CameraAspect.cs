using System;

namespace InfiniteEnergy.Camera;

internal enum CameraAspect { Native, Square, FourThree, ThreeTwo, SixteenNine, NineSixteen }
internal readonly record struct CameraCrop(int X, int Y, int Width, int Height);
internal static class CameraAspects
{
    internal static (int Width, int Height) Parts(CameraAspect aspect) => aspect switch
    {
        CameraAspect.Native => (0, 0), CameraAspect.Square => (1, 1),
        CameraAspect.FourThree => (4, 3), CameraAspect.ThreeTwo => (3, 2),
        CameraAspect.SixteenNine => (16, 9), CameraAspect.NineSixteen => (9, 16),
        _ => throw new ArgumentOutOfRangeException(nameof(aspect))
    };
    internal static string Name(CameraAspect aspect) => aspect switch
    {
        CameraAspect.Native => "跟随原版", CameraAspect.Square => "1:1", CameraAspect.FourThree => "4:3",
        CameraAspect.ThreeTwo => "3:2", CameraAspect.SixteenNine => "16:9", CameraAspect.NineSixteen => "9:16",
        _ => throw new ArgumentOutOfRangeException(nameof(aspect))
    };
    internal static long Packed(CameraAspect aspect)
    {
        var (n, d) = Parts(aspect); return ((long)d << 32) | (uint)n;
    }
    // Exact integer ratios, centered on the native pixels; no resampling/stretching.
    internal static CameraCrop Crop(int width, int height, CameraAspect aspect)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width));
        var (n, d) = Parts(aspect);
        if (n == 0) return new(0, 0, width, height);
        int unit = Math.Min(width / n, height / d);
        if (unit == 0) throw new ArgumentOutOfRangeException(nameof(width), "画面尺寸不足以生成所选比例");
        int w = unit * n, h = unit * d;
        return new((width - w) / 2, (height - h) / 2, w, h);
    }
}
