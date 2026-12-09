namespace Sky.Camera.Video;

/// <summary>仅插帧；输入与输出保持同一原生分辨率。</summary>
public sealed record VideoOptions
{
    public string ModelRoot { get; init; } = ModelManager.DefaultRoot;
    public string FfmpegPath { get; init; } = "ffmpeg.exe";
    public string FfprobePath { get; init; } = "ffprobe.exe";
    public string WorkRoot { get; init; } = "";
    public int RifeTileSize { get; init; } = 512;
    public int RifeTileOverlap { get; init; } = 32;
    public int InterpolationFactor { get; init; } = 2;
    public bool PreferDirectML { get; init; } = true;
    public bool PreferHardwareEncoding { get; init; } = true;
    public int DeviceId { get; init; } = -1;
    public int CpuThreads { get; init; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
    public float MaxRgbMagnitude { get; init; } = 16f;
    public int Crf { get; init; } = 18;
    public long MaxOutputPixels { get; init; } = 40_000_000;
    public bool KeepWorkFiles { get; init; }
    public void Validate()
    {
        if (InterpolationFactor is < 2 or > 8) throw new ArgumentException("插帧倍数须为 2～8。");
        if (RifeTileOverlap is < 16 or > 64 || RifeTileSize is < 64 or > 1024 || RifeTileSize % 4 != 0)
            throw new ArgumentException("RIFE 分块须为 64～1024 范围内的 4 的倍数，重叠须为 16～64。");
        if (DeviceId < -1 || CpuThreads < 1 || Crf is < 0 or > 51 || MaxOutputPixels < 1)
            throw new ArgumentException("推理或编码参数无效。");
        if (!float.IsFinite(MaxRgbMagnitude) || MaxRgbMagnitude <= 1) throw new ArgumentException("模型数值保护参数无效。");
        if (string.IsNullOrWhiteSpace(ModelRoot) || string.IsNullOrWhiteSpace(FfmpegPath) || string.IsNullOrWhiteSpace(FfprobePath))
            throw new ArgumentException("请设置模型目录及 FFmpeg / FFprobe 路径。");
    }
}
public sealed record VideoProgress(double Fraction, string Stage, string Message, long CompletedUnits = 0, long TotalUnits = 0, string Backend = "");
public sealed record VideoResult(string OutputPath, int Width, int Height, double FrameRate, long FrameCount, string LogPath);
