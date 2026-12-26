using Microsoft.ML.OnnxRuntime;

using System.Numerics;
using System.Text.Json;

namespace Sky.Camera.Video;

/// <summary>使用 OrtValue 明确管理原生张量；DenseTensor 本身不是 IDisposable。</summary>
internal sealed class OnnxVideoModel : IDisposable
{
    private readonly string _path;
    private readonly VideoOptions _options;
    private readonly Action<string> _log;
    private InferenceSession? _gpu, _cpu;
    private bool _disposed;
    private string? _profilePrefix;
    private int _timingSamples;
    public string ProviderStatus { get; private set; } = "CPU";
    public bool IsGpu => _gpu != null;
    public InferenceSession Metadata => _gpu ?? _cpu ?? throw new ObjectDisposedException(nameof(OnnxVideoModel));

    public OnnxVideoModel(string path, VideoOptions options, Action<string> log)
    {
        _path = path; _options = options; _log = log;
        if (options.PreferDirectML)
        {
            try { _gpu = Create(true); ProviderStatus = "DirectML GPU（等待实际推理验证）"; }
            catch (Exception ex) when (CanFallback(ex)) { log($"{Path.GetFileName(path)} DirectML 初始化失败，已回退 CPU，性能会显著下降：{ex.Message}"); }
        }
        if (_gpu == null) _cpu = Create(false);
    }
    private InferenceSession Create(bool gpu)
    {
        using var options = new SessionOptions {
            EnableMemoryPattern = false, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            IntraOpNumThreads = _options.CpuThreads, GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        };
        if (gpu)
        {
            _profilePrefix = Path.Combine(Path.GetTempPath(), "SkyCamera-rife-" + Guid.NewGuid().ToString("N"));
            // EnableProfiling 会立即把当时的前缀传给原生 ORT，必须先设置路径。
            options.ProfileOutputPathPrefix = _profilePrefix; options.EnableProfiling = true;
            options.AppendExecutionProvider_DML(_options.DeviceId);
        }
        return new(_path, options);
    }
    public static bool CanFallback(Exception ex) => ex is OnnxRuntimeException or OutOfMemoryException or DllNotFoundException or EntryPointNotFoundException or VideoModelNumericalException;
    internal delegate void ConsumeTensor(ReadOnlySpan<float> data);
    public void RunInto(IReadOnlyDictionary<string, (float[] Data, long[] Shape)> inputs, ConsumeTensor consume, CancellationToken token, bool forceCpu = false,
        string context = "", float? maxMagnitude = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this); token.ThrowIfCancellationRequested();
        // GPU 运行失败交给外层按整个帧对回退，下一对仍保留 GPU Session。
        Execute(forceCpu || _gpu == null ? _cpu ??= Create(false) : _gpu, inputs, consume, token, context, maxMagnitude);
    }
    private void Execute(InferenceSession session, IReadOnlyDictionary<string, (float[] Data, long[] Shape)> inputs, ConsumeTensor consume, CancellationToken token, string context, float? maxMagnitude)
    {
        var values = new List<OrtValue>();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            string[] names = inputs.Keys.ToArray();
            foreach (var name in names)
            {
                int count = checked((int)inputs[name].Shape.Aggregate(1L, (a, b) => checked(a * b)));
                values.Add(OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance, inputs[name].Data.AsMemory(0, count), inputs[name].Shape));
            }
            using var run = new RunOptions();
            using var registration = token.Register(() => run.Terminate = true);
            token.ThrowIfCancellationRequested();
            long beforeRun = System.Diagnostics.Stopwatch.GetTimestamp();
            using var outputs = session.Run(run, names, values, session.OutputNames);
            long afterRun = System.Diagnostics.Stopwatch.GetTimestamp();
            if (outputs.Count != 1) throw new InvalidDataException("模型应只有一个输出。");
            var result = outputs[0].GetTensorDataAsSpan<float>();
            try { ValidateOutput(result, $"{Path.GetFileName(_path)} / {(ReferenceEquals(session, _gpu) ? "DirectML" : "CPU")} / {context}", maxMagnitude); }
            catch (VideoModelNumericalException ex)
            {
                throw new VideoModelNumericalException(ex.Message + " 输入范围：" +
                    string.Join("；", inputs.Select(x => $"{x.Key}=[{x.Value.Data.Min():G6},{x.Value.Data.Max():G6}]")), ex);
            }
            consume(result); // 原生输出有效期间拼接，不再逐块分配大 float[]。
            if (_timingSamples < 3 && inputs["img0"].Shape[2] > 128)
            {
                double scale = 1000d / System.Diagnostics.Stopwatch.Frequency;
                _log($"RIFE 调用采样 {++_timingSamples}：张量准备 {(beforeRun-started)*scale:F1} ms，Session.Run {(afterRun-beforeRun)*scale:F1} ms，取回/校验/拼接 {(System.Diagnostics.Stopwatch.GetTimestamp()-afterRun)*scale:F1} ms。");
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        finally { foreach (var value in values) value.Dispose(); }
    }
    internal static void ValidateOutput(ReadOnlySpan<float> result, string context, float? maxMagnitude = null)
    {
        int start = 0;
        if (Vector.IsHardwareAccelerated)
        {
            var limit = new Vector<float>(maxMagnitude ?? float.MaxValue);
            for (; start <= result.Length - Vector<float>.Count; start += Vector<float>.Count)
                if (!Vector.LessThanOrEqualAll(Vector.Abs(new Vector<float>(result.Slice(start, Vector<float>.Count))), limit)) break;
        }
        for (int i = start; i < result.Length; i++)
            if (!float.IsFinite(result[i]) || (maxMagnitude.HasValue && MathF.Abs(result[i]) > maxMagnitude.Value))
                throw new VideoModelNumericalException($"{context} 输出数值异常：索引 {i}，值 {result[i]:G6}。" +
                    (float.IsFinite(result[i]) ? $"模型输出绝对值超过保护上限 {maxMagnitude}，未将异常结果裁剪后交付。" : "模型输出包含 NaN / Infinity。"));
    }
    public void VerifyGpuExecution()
    {
        if (_gpu == null || _profilePrefix == null) return;
        string prefix = _profilePrefix; _profilePrefix = null;
        try
        {
            string path = _gpu.EndProfiling();
            using var profile = JsonDocument.Parse(File.ReadAllText(path));
            var summary = SummarizeProviders(profile.RootElement);
            ProviderStatus = summary.Gpu > 0 ? $"DirectML GPU（已验证 {summary.Gpu} 个 GPU 算子事件）" : "DirectML GPU 未能验证算子执行";
            _log($"RIFE 实际执行：{ProviderStatus}；CPU 辅助算子事件 {summary.Cpu}。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or OnnxRuntimeException)
        { ProviderStatus = "DirectML GPU（算子跟踪不可用）"; _log("GPU 算子跟踪不可用：" + ex.Message); }
        finally { DeleteProfiles(prefix); }
    }
    internal static (int Gpu, int Cpu) SummarizeProviders(JsonElement profile)
    {
        int gpu = 0, cpu = 0;
        foreach (var item in profile.EnumerateArray())
        {
            if (!item.TryGetProperty("args", out var args) || !args.TryGetProperty("provider", out var provider)) continue;
            if (provider.GetString() == "DmlExecutionProvider") gpu++;
            else if (provider.GetString() == "CPUExecutionProvider") cpu++;
        }
        return (gpu, cpu);
    }
    private static void DeleteProfiles(string prefix)
    {
        try { foreach (string path in Directory.EnumerateFiles(Path.GetDirectoryName(prefix)!, Path.GetFileName(prefix) + "*.json")) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    public void Dispose()
    {
        if (_disposed) return; _disposed = true; _gpu?.Dispose(); _cpu?.Dispose(); _gpu = _cpu = null;
        if (_profilePrefix != null) { DeleteProfiles(_profilePrefix); _profilePrefix = null; }
    }
}

internal sealed class VideoModelNumericalException(string message, Exception? inner = null) : ArithmeticException(message, inner);
