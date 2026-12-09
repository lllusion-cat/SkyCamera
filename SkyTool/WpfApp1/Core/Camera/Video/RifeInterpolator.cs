using System.Buffers;
using System.Diagnostics;

namespace Sky.Camera.Video;

/// <summary>RIFE v4.9，RGB NCHW + timestep；保留 DirectML，失败只重算当前帧对。</summary>
public sealed class RifeInterpolator : IDisposable
{
    private readonly OnnxVideoModel _model;
    private readonly VideoOptions _options;
    private readonly Action<string> _log;
    private bool _disposed;
    private long _pairs;
    private readonly Stopwatch _reportClock = Stopwatch.StartNew();
    public string ProviderStatus => _model.ProviderStatus;
    public RifeInterpolator(string modelPath, VideoOptions options, Action<string>? log = null)
    {
        options.Validate(); _log = log ?? (_ => { });
        if(options.PreferDirectML && options.DeviceId<0) options=options with { DeviceId=DirectMlDevice.Resolve(options.DeviceId,_log) };
        _options = options;
        _model = new(modelPath, options, _log);
        try
        {
            var inputs = _model.Metadata.InputMetadata;
            if (!inputs.Keys.Order().SequenceEqual(new[] { "img0", "img1", "timestep" }.Order()))
                throw new InvalidDataException("RIFE 需要 img0、img1、timestep 三个输入；请使用页面指定的 v4.9 ONNX。");
            foreach (var name in new[] { "img0", "img1" })
            {
                var meta = inputs[name];
                if (meta.ElementType != typeof(float) || meta.Dimensions.Length != 4 || meta.Dimensions[0] != 1 || meta.Dimensions[1] != 3 || meta.Dimensions[2] > 0 || meta.Dimensions[3] > 0)
                    throw new InvalidDataException("RIFE 需要动态空间尺寸的 NCHW float32 模型。");
            }
            if (inputs["timestep"].ElementType != typeof(float) || !inputs["timestep"].Dimensions.SequenceEqual(new[] { 1 }))
                throw new InvalidDataException("RIFE timestep 必须是 float32 [1]。");
        }
        catch { _model.Dispose(); throw; }
    }
    public void Preflight(CancellationToken token = default) => Preflight(_options.RifeTileSize, _options.RifeTileSize, token);
    public void Preflight(int frameWidth, int frameHeight, CancellationToken token = default)
    {
        if (frameWidth < 1 || frameHeight < 1) throw new ArgumentException("预检尺寸无效。");
        int width = Math.Min(frameWidth, _options.RifeTileSize), height = Math.Min(frameHeight, _options.RifeTileSize);
        // DML 在首次运行时按输入形状准备图。小尺寸预检后再放大输入，实测会显著增加每块耗时。
        // 以真实核心形状预热，边缘块也保持同一模型输入形状；只复制填充并裁回核心，不缩放原图。
        var frame = new VideoFrame(width, height, Enumerable.Repeat((byte)128, checked(width * height * 3)).ToArray());
        _ = InterpolatePair(frame, frame, 2, token);
        _model.VerifyGpuExecution();
        _pairs = 0; _reportClock.Restart();
    }
    public IReadOnlyList<VideoFrame> InterpolatePair(VideoFrame first, VideoFrame second, int factor, CancellationToken token = default, Action<long, long, string>? tileProgress = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this); first.Validate(); second.Validate();
        if (first.Width != second.Width || first.Height != second.Height || factor is < 2 or > 8) throw new ArgumentException("RIFE 帧对尺寸或倍数无效。");
        // 一对帧完整成功后才返回；DML 中途失败不会把半幅图传给编码器。
        return RunPairWithFallback(cpu => ComputePair(first, second, factor, cpu, token, tileProgress),
            () => _model.IsGpu, _log, token, () => tileProgress?.Invoke(0,
                VideoTileGrid.Count(first.Width, first.Height, _options.RifeTileSize, _options.RifeTileSize), "CPU"));
    }
    internal static T RunPairWithFallback<T>(Func<bool, T> compute, Func<bool> isGpu, Action<string> log,
        CancellationToken token, Action? restarting = null)
    {
        try { return compute(false); }
        catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (Exception ex) when (isGpu() && OnnxVideoModel.CanFallback(ex))
        {
            log(IsOutOfMemory(ex)
                ? "显存不足，当前帧对已回退至 CPU 推理，请考虑调低分块大小"
                : $"RIFE 当前帧对 DirectML 失败，仅本帧对由 CPU 重算：{ex.Message}");
            log("DirectML 错误详情：" + ex.Message);
            restarting?.Invoke();
            return compute(true);
        }
    }
    internal static bool IsOutOfMemory(Exception error) => error is OutOfMemoryException || error.HResult == unchecked((int)0x8007000E)
        || new[] { "out of memory", "E_OUTOFMEMORY", "0x8007000e", "allocation failed", "not enough memory" }
            .Any(text => error.Message.Contains(text, StringComparison.OrdinalIgnoreCase))
        || error.InnerException is { } inner && IsOutOfMemory(inner);
    private IReadOnlyList<VideoFrame> ComputePair(VideoFrame first, VideoFrame second, int factor, bool cpu, CancellationToken token, Action<long, long, string>? tileProgress)
    {
        var outputs = new List<VideoFrame>();
        for (int i = 1; i < factor; i++) outputs.Add(new(first.Width, first.Height, new byte[first.Rgb.Length]));
        int core = _options.RifeTileSize, halo = _options.RifeTileOverlap;
        var shape = TensorShape(first.Width, first.Height, core, halo);
        long completed = 0, total = VideoTileGrid.Count(first.Width, first.Height, core, core);
        var watch = Stopwatch.StartNew(); long prepareTicks = 0, inferenceTicks = 0, pasteTicks = 0;
        int maxFloats = checked(shape.Width * shape.Height * 3);
        float[] a = ArrayPool<float>.Shared.Rent(maxFloats); float[]? b = null;
        try {
        b = ArrayPool<float>.Shared.Rent(maxFloats);
        foreach (var tile in VideoTileGrid.Plan(first.Width, first.Height, core, core))
        {
            int x = tile.X, y = tile.Y;
            token.ThrowIfCancellationRequested();
            int cw = tile.Width, ch = tile.Height;
            // v4.9 金字塔实际按 64 对齐，比最低 4 对齐更严格；边缘复制填充，裁回原尺寸。
            int tw = shape.Width, th = shape.Height;
            long prepareStart = Stopwatch.GetTimestamp();
            first.CopyPatchTo(x - halo, y - halo, tw, th, a); second.CopyPatchTo(x - halo, y - halo, tw, th, b);
            prepareTicks += Stopwatch.GetTimestamp() - prepareStart;
            for (int i = 1; i < factor; i++)
            {
                long inferenceStart = Stopwatch.GetTimestamp();
                _model.RunInto(new Dictionary<string, (float[], long[])> {
                    ["img0"] = (a, [1, 3, th, tw]), ["img1"] = (b, [1, 3, th, tw]), ["timestep"] = ([(float)i / factor], [1])
                }, result => {
                if (result.Length != tw * th * 3) throw new InvalidDataException("RIFE 输出尺寸错误。");
                // 每块包含四周上下文，仅拼接核心区域，避免在填充边界直接拼图。
                long pasteStart = Stopwatch.GetTimestamp();
                outputs[i - 1].Paste(result, tw, th, halo, halo, x, y, cw, ch);
                pasteTicks += Stopwatch.GetTimestamp() - pasteStart;
                }, token, cpu, context: $"空间块 ({x},{y})，插值 {i}/{factor}", maxMagnitude: _options.MaxRgbMagnitude);
                inferenceTicks += Stopwatch.GetTimestamp() - inferenceStart;
            }
            tileProgress?.Invoke(++completed, total, cpu || !_model.IsGpu ? "CPU" : "GPU");
        }
        }
        finally { ArrayPool<float>.Shared.Return(a); if (b != null) ArrayPool<float>.Shared.Return(b); }
        if (first.Width > 64 && (++_pairs == 1 || _reportClock.Elapsed.TotalSeconds >= 10))
        {
            double milliseconds = 1000d / Stopwatch.Frequency;
            _log($"RIFE 帧对 {_pairs}：{(cpu || !_model.IsGpu ? "CPU" : "DirectML GPU")}，{total} 块，耗时 {watch.Elapsed.TotalMilliseconds:F0} ms；输入转换 {prepareTicks * milliseconds:F0} ms，推理/传输/校验 {(inferenceTicks - pasteTicks) * milliseconds:F0} ms，拼接 {pasteTicks * milliseconds:F0} ms。");
            _reportClock.Restart();
        }
        return outputs;
    }
    private static int Align64(int value) => checked((value + 63) / 64 * 64);
    internal static (int Width, int Height) TensorShape(int frameWidth, int frameHeight, int core, int halo) =>
        (Align64(Math.Min(core, frameWidth) + 2 * halo), Align64(Math.Min(core, frameHeight) + 2 * halo));
    public void Dispose() { if (_disposed) return; _disposed = true; _model.Dispose(); }
}
