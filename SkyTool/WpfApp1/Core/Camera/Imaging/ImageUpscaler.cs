using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Sky.Camera.Imaging;

/// <summary>独立的离线图像模块。调用方在后台线程调用，返回冻结的 4× BGRA 图像。</summary>
public sealed class ImageUpscaler : IDisposable
{
    public const int Scale = 4;
    public static string DefaultModelPath => Path.Combine(AppContext.BaseDirectory, "Assets", "Models", "realesr-general-x4v3.onnx");
    private readonly string _modelPath;
    private readonly object _gate = new();
    private bool _disposed;

    public ImageUpscaler(string? modelPath = null) => _modelPath = Path.GetFullPath(modelPath ?? DefaultModelPath);

    public UpscaleResult Upscale(BitmapSource source, UpscaleOptions? options = null,
        IProgress<UpscaleProgress>? progress = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        options ??= new(); options.Validate();
        // 在提交任务前做快照，调用中外部修改列表不会影响 UI 保护范围。
        options = options with { UiRegions = options.UiRegions.ToArray() };
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellation.ThrowIfCancellationRequested();
            if (!File.Exists(_modelPath)) throw new FileNotFoundException("缺少本地 AI 模型，请将 realesr-general-x4v3.onnx 放入 Assets/Models；程序不会联网下载。", _modelPath);
            var bgra = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            int ow = checked(w * Scale), oh = checked(h * Scale);
            long pixels = checked((long)ow * oh);
            if (w < 1 || h < 1 || pixels > options.MaxOutputPixels || pixels * 4 > int.MaxValue)
                throw new InvalidOperationException("4× 输出超过当前图片尺寸上限，请先裁剪图片，或调整 MaxOutputPixels。");
            var input = new byte[checked(w * h * 4)]; bgra.CopyPixels(input, checked(w * 4), 0);
            var notices = new List<string>();
            bool gpu = options.PreferDirectML;
            int tile = options.TileSize;
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                bool sessionReady = false;
                try
                {
                    progress?.Report(new(0, gpu ? "正在初始化 DirectML…" : "正在初始化 CPU 推理…"));
                    using var sessionOptions = new SessionOptions {
                        GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                        ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
                        EnableMemoryPattern = false,
                        IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2)
                    };
                    if (gpu) sessionOptions.AppendExecutionProvider_DML(options.DeviceId);
                    using var session = new InferenceSession(_modelPath, sessionOptions);
                    ValidateModel(session);
                    sessionReady = true;
                    var output = Stitch(session, input, w, h, tile, options, progress, cancellation);
                    cancellation.ThrowIfCancellationRequested();
                    var bitmap = BitmapSource.Create(ow, oh, source.DpiX > 0 ? source.DpiX : 96, source.DpiY > 0 ? source.DpiY : 96,
                        PixelFormats.Bgra32, null, output, checked(ow * 4));
                    bitmap.Freeze();
                    progress?.Report(new(1, "修复完成；原始截图保持不变。"));
                    return new(bitmap, gpu ? "DirectML（允许算子回退 CPU）" : "CPU", notices);
                }
                catch (Exception) when (cancellation.IsCancellationRequested) { throw new OperationCanceledException(cancellation); }
                catch (Exception ex) when (ex is OnnxRuntimeException or OutOfMemoryException or DllNotFoundException or EntryPointNotFoundException)
                {
                    if (gpu && !sessionReady) {
                        gpu = false; tile = Math.Min(128, options.TileSize);
                        notices.Add("DirectML 初始化不可用，已回退 CPU：" + ex.Message);
                    }
                    else if (tile > 64 && ex is not (DllNotFoundException or EntryPointNotFoundException))
                    {
                        tile = Math.Max(64, tile / 2);
                        notices.Add($"推理资源不足或执行失败，分块缩小至 {tile} 后重试：{ex.Message}");
                    }
                    else if (gpu)
                    {
                        gpu = false; tile = Math.Min(128, options.TileSize);
                        notices.Add("DirectML 不可用或显存不足，已切换 CPU：" + ex.Message);
                    }
                    else throw new InvalidOperationException("CPU 推理仍失败。请检查模型格式、运行库或降低图片尺寸。" + ex.Message, ex);
                    progress?.Report(new(0, notices[^1]));
                }
            }
        }
    }

    private static void ValidateModel(InferenceSession session)
    {
        if (session.InputMetadata.Count != 1 || session.OutputMetadata.Count != 1)
            throw new InvalidDataException("模型需要一个 NCHW RGB 输入和一个 4× RGB 输出。");
        foreach (var node in session.InputMetadata.Values.Concat(session.OutputMetadata.Values))
            if (!node.IsTensor || node.Dimensions.Length != 4 || node.Dimensions[0] is not (1 or -1) || node.Dimensions[1] is not (3 or -1)
                || node.ElementType != typeof(float) && node.ElementType != typeof(Float16))
                throw new InvalidDataException("不支持的模型张量：需要 FP32/FP16 NCHW RGB。");
        var shape = session.InputMetadata.Values.Single().Dimensions;
        if (shape[2] > 0 || shape[3] > 0) throw new InvalidDataException("分块模型必须具有动态宽高，不能使用固定输入尺寸导出。");
    }

    private static byte[] Stitch(InferenceSession session, byte[] original, int w, int h, int tile,
        UpscaleOptions options, IProgress<UpscaleProgress>? progress, CancellationToken cancellation)
    {
        int ow = checked(w * Scale), oh = checked(h * Scale), overlap = options.Overlap;
        int bandHeight = Math.Min(oh, checked((tile + 2 * overlap) * Scale));
        long working = (long)ow * bandHeight * 4 * sizeof(float) + (long)ow * oh * 4 + original.LongLength;
        if (working > options.MaxWorkingBytes) throw new OutOfMemoryException("条带拼接超出工作内存预算。");
        // 只保留当前横向条带和交叠行，避免为整张 4× 图分配浮点累积缓冲。
        var sums = new float[checked(ow * bandHeight * 4)];
        var result = new byte[checked(ow * oh * 4)];
        int bandTop = 0, rowsDone = 0, tilesDone = 0;
        int count = checked(((w + tile - 1) / tile) * ((h + tile - 1) / tile));
        for (int y = 0; y < h; y += tile)
        {
            int y0 = Math.Max(0, y - overlap), y1 = Math.Min(h, y + tile + overlap);
            for (int x = 0; x < w; x += tile)
            {
                cancellation.ThrowIfCancellationRequested();
                int x0 = Math.Max(0, x - overlap), x1 = Math.Min(w, x + tile + overlap);
                using var tileOutput = Infer(session, original, w, x0, y0, x1 - x0, y1 - y0, cancellation);
                Accumulate(tileOutput.Value, sums, ow, bandTop, x0 * Scale, y0 * Scale,
                    (x1 - x0) * Scale, (y1 - y0) * Scale, x0 == 0, y0 == 0, x1 == w, y1 == h, overlap * Scale, cancellation);
                progress?.Report(new(++tilesDone / (double)count, $"AI 修复 {tilesDone}/{count} 块"));
            }
            int flushTo = y + tile >= h ? oh : Math.Max(0, y + tile - overlap) * Scale;
            for (int oy = rowsDone; oy < flushTo; oy++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (int ox = 0; ox < ow; ox++)
                {
                    int p = ((oy - bandTop) * ow + ox) * 4, d = (oy * ow + ox) * 4;
                    float weight = sums[p + 3];
                    if (!(weight > 0)) throw new InvalidDataException("拼接中出现未覆盖像素。");
                    for (int c = 0; c < 3; c++)
                    {
                        float baseline = Sample(original, w, h, ox, oy, c);
                        result[d + c] = ToByte((float)(baseline * (1 - options.Strength) + sums[p + c] / weight * 255 * options.Strength));
                    }
                    result[d + 3] = original[((oy / Scale) * w + ox / Scale) * 4 + 3];
                }
            }
            int shift = flushTo - bandTop;
            int retained = Math.Max(0, y1 * Scale - flushTo);
            if (retained > 0) Array.Copy(sums, shift * ow * 4, sums, 0, retained * ow * 4);
            Array.Clear(sums, retained * ow * 4, sums.Length - retained * ow * 4);
            bandTop = rowsDone = flushTo;
        }
        RestoreUi(result, original, w, h, options.UiRegions, cancellation);
        return result;
    }

    private sealed class TileOutput(IDisposableReadOnlyCollection<OrtValue> owner) : IDisposable
    {
        public OrtValue Value => owner.First();
        public void Dispose() => owner.Dispose();
    }

    private static TileOutput Infer(InferenceSession session, byte[] pixels, int width, int x, int y, int tw, int th, CancellationToken cancellation)
    {
        var inputName = session.InputNames[0];
        int plane = checked(tw * th);
        var rgb = new float[checked(plane * 3)];
        for (int ty = 0; ty < th; ty++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int tx = 0; tx < tw; tx++)
            {
                int src = ((y + ty) * width + x + tx) * 4, dst = ty * tw + tx;
                rgb[dst] = pixels[src + 2] / 255f; rgb[plane + dst] = pixels[src + 1] / 255f; rgb[2 * plane + dst] = pixels[src] / 255f;
            }
        }
        using var value = session.InputMetadata[inputName].ElementType == typeof(float)
            ? OrtValue.CreateTensorValueFromMemory(rgb, new long[] { 1, 3, th, tw })
            : OrtValue.CreateTensorValueFromMemory(rgb.Select(v => (Float16)v).ToArray(), new long[] { 1, 3, th, tw });
        using var run = new RunOptions();
        using var registration = cancellation.Register(() => run.Terminate = true);
        var output = session.Run(run, new[] { inputName }, new[] { value }, session.OutputNames);
        try
        {
            var shape = output.First().GetTensorTypeAndShape();
            if (!shape.Shape.SequenceEqual(new long[] { 1, 3, th * Scale, tw * Scale })) throw new InvalidDataException("模型输出不是预期的 4× NCHW RGB。");
            return new(output);
        }
        catch { output.Dispose(); throw; }
    }

    private static void Accumulate(OrtValue output, float[] sums, int width, int top, int left, int y0, int tw, int th,
        bool edgeL, bool edgeT, bool edgeR, bool edgeB, int feather, CancellationToken cancellation)
    {
        var info = output.GetTensorTypeAndShape();
        bool half = info.ElementDataType == TensorElementType.Float16;
        var floats = half ? ReadOnlySpan<float>.Empty : output.GetTensorDataAsSpan<float>();
        var halves = half ? output.GetTensorDataAsSpan<Float16>() : ReadOnlySpan<Float16>.Empty;
        int plane = checked(tw * th);
        for (int y = 0; y < th; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            float wy = Weight(y, th, feather * 2, edgeT, edgeB);
            for (int x = 0; x < tw; x++)
            {
                float weight = wy * Weight(x, tw, feather * 2, edgeL, edgeR);
                int dest = ((y0 + y - top) * width + left + x) * 4;
                int src = y * tw + x;
                for (int c = 0; c < 3; c++)
                {
                    int at = (2 - c) * plane + src;
                    float sample = half ? (float)halves[at] : floats[at];
                    if (!float.IsFinite(sample)) throw new InvalidDataException("模型输出包含非有限数值。");
                    sums[dest + c] += Math.Clamp(sample, 0, 1) * weight;
                }
                sums[dest + 3] += weight;
            }
        }
    }

    private static float Weight(int p, int length, int feather, bool startEdge, bool endEdge)
        => Math.Min(startEdge ? 1f : Math.Min(1f, (p + .5f) / feather), endEdge ? 1f : Math.Min(1f, (length - p - .5f) / feather));

    private static float Sample(byte[] pixels, int w, int h, int x, int y, int c)
    {
        float fx = Math.Clamp((x + .5f) / Scale - .5f, 0, w - 1), fy = Math.Clamp((y + .5f) / Scale - .5f, 0, h - 1);
        int ix = (int)fx, iy = (int)fy, nx = Math.Min(ix + 1, w - 1), ny = Math.Min(iy + 1, h - 1);
        float ax = fx - ix, ay = fy - iy;
        return (pixels[(iy * w + ix) * 4 + c] * (1 - ax) + pixels[(iy * w + nx) * 4 + c] * ax) * (1 - ay)
            + (pixels[(ny * w + ix) * 4 + c] * (1 - ax) + pixels[(ny * w + nx) * 4 + c] * ax) * ay;
    }
    private static byte ToByte(float value) => (byte)Math.Clamp((int)MathF.Round(value), 0, 255);

    private static void RestoreUi(byte[] output, byte[] original, int w, int h, IReadOnlyList<Int32Rect> regions, CancellationToken cancellation)
    {
        int stride = checked(w * Scale * 4);
        foreach (var r in regions)
        {
            int x0 = Math.Clamp(r.X, 0, w), y0 = Math.Clamp(r.Y, 0, h);
            int x1 = (int)Math.Clamp((long)r.X + r.Width, 0, w), y1 = (int)Math.Clamp((long)r.Y + r.Height, 0, h);
            for (int y = y0; y < y1; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (int x = x0; x < x1; x++)
                    for (int sy = 0; sy < Scale; sy++)
                        for (int sx = 0; sx < Scale; sx++)
                            Buffer.BlockCopy(original, (y * w + x) * 4, output, (y * Scale + sy) * stride + (x * Scale + sx) * 4, 4);
            }
        }
    }

    public void Dispose() { lock (_gate) _disposed = true; } // 会话、输入、输出及取消回调均在每次工作范围内释放。
}
