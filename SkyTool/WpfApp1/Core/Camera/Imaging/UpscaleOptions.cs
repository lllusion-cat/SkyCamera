using System.Windows;

namespace Sky.Camera.Imaging;

public sealed record UpscaleOptions
{
    public int TileSize { get; init; } = 256;
    public int Overlap { get; init; } = 16;
    public double Strength { get; init; } = 0.65;
    // 原图像素坐标；回贴时按 4 倍最近邻复制，保护文字及 UI，不经过 AI。
    public IReadOnlyList<Int32Rect> UiRegions { get; init; } = Array.Empty<Int32Rect>();
    public bool PreferDirectML { get; init; } = true;
    public int DeviceId { get; init; }
    public long MaxOutputPixels { get; init; } = 150_000_000;
    public long MaxWorkingBytes { get; init; } = 1_600_000_000;

    public void Validate()
    {
        if (TileSize < 32 || TileSize > 1024) throw new ArgumentOutOfRangeException(nameof(TileSize));
        if (Overlap < 12 || Overlap > 16 || Overlap * 2 >= TileSize) throw new ArgumentOutOfRangeException(nameof(Overlap));
        if (!double.IsFinite(Strength) || Strength < 0 || Strength > 1) throw new ArgumentOutOfRangeException(nameof(Strength));
        if (DeviceId < 0 || MaxOutputPixels < 1 || MaxWorkingBytes < 1 || UiRegions is null) throw new ArgumentOutOfRangeException(nameof(MaxOutputPixels));
        foreach (var rect in UiRegions)
            if (rect.Width < 0 || rect.Height < 0) throw new ArgumentException("UI 区域尺寸不能为负数。");
    }
}

public sealed record UpscaleProgress(double Fraction, string Message);
public sealed record UpscaleResult(System.Windows.Media.Imaging.BitmapSource Image, string Provider, IReadOnlyList<string> Notices);
