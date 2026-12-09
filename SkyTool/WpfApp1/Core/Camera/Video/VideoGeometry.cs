namespace Sky.Camera.Video;

/// <summary>保持原片尺寸，包括奇数宽高；编码选择兼容的像素格式。</summary>
public readonly record struct VideoGeometry(int Width, int Height)
{
    public static VideoGeometry Plan(int width, int height, VideoOptions options)
    {
        options.Validate();
        if (width < 1 || height < 1) throw new ArgumentException("原片尺寸无效。");
        return new(width, height);
    }
    public long EstimateWorkBytes(long frames) => checked(frames * 3 * (long)Width * Height + 1_073_741_824L);
}

public readonly record struct SpatialTile(int X, int Y, int Width, int Height);
/// <summary>只按空间尺寸切块；不在这里重复计入帧数或 RGB 通道数。</summary>
public static class VideoTileGrid
{
    public static long Count(int width, int height, int coreWidth, int coreHeight)
    {
        if (width < 1 || height < 1 || coreWidth < 1 || coreHeight < 1) throw new ArgumentException("分块尺寸无效。");
        return checked(((long)width + coreWidth - 1) / coreWidth * (((long)height + coreHeight - 1) / coreHeight));
    }
    public static IEnumerable<SpatialTile> Plan(int width, int height, int coreWidth, int coreHeight)
    {
        _ = Count(width, height, coreWidth, coreHeight);
        for (int y = 0; y < height; y = checked(y + coreHeight))
        for (int x = 0; x < width; x = checked(x + coreWidth))
            yield return new(x, y, Math.Min(coreWidth, width - x), Math.Min(coreHeight, height - y));
    }
}
