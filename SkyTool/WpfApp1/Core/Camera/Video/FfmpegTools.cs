using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Sky.Camera.Video;

public sealed record VideoInfo(int Width, int Height, long FpsNumerator, long FpsDenominator, double Duration, bool HasAudio)
{
    public double FrameRate => (double)FpsNumerator / FpsDenominator;
}

public static class FfmpegTools
{
    internal sealed record VideoEncoder(string Name, string Description, string[] Arguments);
    internal static VideoEncoder SoftwareEncoder(int quality) => new("libx264", "CPU / libx264", ["-c:v", "libx264", "-preset", "medium", "-crf", quality.ToString(CultureInfo.InvariantCulture)]);
    internal static async Task<VideoEncoder> SelectEncoderAsync(string ffmpeg, VideoInfo info, VideoOptions options, Action<string> log, CancellationToken token)
    {
        var software = SoftwareEncoder(options.Crf);
        if (!options.PreferHardwareEncoding || info.Width % 2 != 0 || info.Height % 2 != 0)
        { log("视频编码：" + software.Description + "（禁用硬件编码或原片为奇数尺寸）。"); return software; }
        uint vendor = 0;
        try { vendor = DirectMlDevice.Enumerate().FirstOrDefault(a => a.Index == options.DeviceId)?.Vendor ?? 0; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or DllNotFoundException or EntryPointNotFoundException)
        { log("编码显卡检测失败：" + ex.Message); }
        string quality = options.Crf.ToString(CultureInfo.InvariantCulture);
        VideoEncoder? hardware = vendor switch {
            0x10de => new("h264_nvenc", "GPU / NVIDIA NVENC", ["-c:v","h264_nvenc","-preset","p4","-tune","hq","-rc","vbr","-cq",quality,"-b:v","0"]),
            0x8086 => new("h264_qsv", "GPU / Intel Quick Sync", ["-c:v","h264_qsv","-preset","medium","-global_quality",quality]),
            0x1002 => new("h264_amf", "GPU / AMD AMF", ["-c:v","h264_amf","-quality","balanced","-rc","cqp","-qp_i",quality,"-qp_p",quality]),
            _ => null
        };
        if (hardware == null) { log("视频编码：" + software.Description + "（未识别到支持的硬件编码器）。"); return software; }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            // 用实际宽高和目标帧率编码一帧，不能仅凭 -encoders 列表认定驱动可用。
            var args = new List<string> {"-hide_banner","-loglevel","error","-nostdin","-f","lavfi","-i",$"color=size={info.Width}x{info.Height}:rate={info.FpsNumerator * options.InterpolationFactor}/{info.FpsDenominator}","-frames:v","1","-an"};
            args.AddRange(hardware.Arguments); args.AddRange(["-pix_fmt","yuv420p","-f","null","-"]);
            await RunAsync(ffmpeg, args, "硬件编码预检失败", timeout.Token);
            log("视频编码：" + hardware.Description + "（实际编码预检通过）。"); return hardware;
        }
        catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        { log($"{hardware.Description} 不可用，视频编码回退 CPU / libx264：{(timeout.IsCancellationRequested ? "预检超时" : ex.Message)}"); return software; }
    }
    public static string Resolve(string executable)
    {
        if (Path.IsPathFullyQualified(executable))
            return File.Exists(executable) ? executable : throw new FileNotFoundException("找不到视频工具：" + executable);
        foreach (string directory in new[] { Path.Combine(AppContext.BaseDirectory, "Tools", "ffmpeg"), AppContext.BaseDirectory }
                     .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)))
        {
            if (string.IsNullOrWhiteSpace(directory)) continue;
            string path = Path.Combine(directory.Trim('"'), executable); if (File.Exists(path)) return Path.GetFullPath(path);
        }
        throw new FileNotFoundException($"缺少 {executable}。请将 ffmpeg.exe 与 ffprobe.exe 放入 Tools/ffmpeg，或在页面中指定各自路径。");
    }
    internal static Process Start(string executable, IEnumerable<string> arguments, bool input = false, bool binaryOutput = false)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, RedirectStandardInput = input };
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        try { return Process.Start(start) ?? throw new IOException("无法启动视频工具。"); }
        catch (Win32Exception ex) { throw new IOException("无法启动 FFmpeg / FFprobe，请检查路径及 x64 运行环境：" + ex.Message, ex); }
    }
    internal static void Kill(Process process) { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } catch (Win32Exception) { } }
    internal static async Task<string> ReadTailAsync(StreamReader reader)
    {
        var tail = new Queue<string>(); string? line;
        while ((line = await reader.ReadLineAsync()) != null) { tail.Enqueue(line); if (tail.Count > 60) tail.Dequeue(); }
        return string.Join(Environment.NewLine, tail);
    }
    public static async Task<VideoInfo> ProbeAsync(string executable, string input, CancellationToken token = default, double maxFrameRate = 240)
    {
        if (!double.IsFinite(maxFrameRate) || maxFrameRate <= 0) throw new ArgumentOutOfRangeException(nameof(maxFrameRate));
        using var process = Start(Resolve(executable), ["-v", "error", "-show_streams", "-show_format", "-of", "json", input]);
        using var cancel = token.Register(() => Kill(process));
        var stdout = process.StandardOutput.ReadToEndAsync(token); var stderr = ReadTailAsync(process.StandardError);
        try
        {
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0) throw new InvalidDataException("视频信息读取失败：" + await stderr);
            using var json = JsonDocument.Parse(await stdout);
            var streams = json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
            var video = streams.FirstOrDefault(x => x.GetProperty("codec_type").GetString() == "video" && (!x.TryGetProperty("disposition", out var d) || !d.TryGetProperty("attached_pic", out var pic) || pic.GetInt32() == 0));
            if (video.ValueKind == JsonValueKind.Undefined) throw new InvalidDataException("文件中没有视频流。");
            int w = video.GetProperty("width").GetInt32(), h = video.GetProperty("height").GetInt32();
            if (video.TryGetProperty("side_data_list", out var side))
                foreach (var data in side.EnumerateArray()) if (data.TryGetProperty("rotation", out var rotation) && Math.Abs(rotation.GetInt32()) % 180 == 90) (w, h) = (h, w);
            string rate = video.GetProperty("avg_frame_rate").GetString() ?? "0/0";
            var fps = rate.Split('/');
            if (fps.Length != 2 || !long.TryParse(fps[0], out long n) || !long.TryParse(fps[1], out long den) || n <= 0 || den <= 0 || (double)n / den > maxFrameRate)
                throw new InvalidDataException($"无法识别有效视频帧率（须大于 0 且不超过 {maxFrameRate:0.###} fps）；请检查视频文件。");
            double duration = 0;
            if (json.RootElement.TryGetProperty("format", out var format) && format.TryGetProperty("duration", out var dur)) double.TryParse(dur.GetString(), CultureInfo.InvariantCulture, out duration);
            if (w < 1 || h < 1 || !double.IsFinite(duration) || duration <= 0) throw new InvalidDataException("视频尺寸或时长无效。");
            return new(w, h, n, den, duration, streams.Any(x => x.GetProperty("codec_type").GetString() == "audio"));
        }
        finally { Kill(process); await process.WaitForExitAsync(); await stderr; }
    }
    internal static async Task<int> ExtractAsync(string executable, string input, VideoInfo info, RawFrameStore store, IProgress<VideoProgress>? progress, CancellationToken token)
    {
        string filters = $"fps={info.FpsNumerator}/{info.FpsDenominator}";
        if (store.Width != info.Width || store.Height != info.Height) throw new InvalidDataException("RIFE 拆帧必须保持原视频分辨率。");
        using var process = Start(executable, ["-hide_banner", "-loglevel", "error", "-nostdin", "-i", input, "-map", "0:v:0", "-an", "-sn", "-vf", filters, "-pix_fmt", "rgb24", "-f", "rawvideo", "pipe:1"], binaryOutput: true);
        using var cancel = token.Register(() => Kill(process));
        var stderr = ReadTailAsync(process.StandardError); int count = 0;
        long expected = Math.Max(1, (long)Math.Ceiling(info.Duration * info.FrameRate));
        progress?.Report(new(.05, "拆帧", "正在按原分辨率拆帧。", 0, expected));
        try
        {
            var buffer = new byte[store.FrameBytes];
            while (true)
            {
                token.ThrowIfCancellationRequested(); int read = 0;
                while (read < buffer.Length) { int n = await process.StandardOutput.BaseStream.ReadAsync(buffer.AsMemory(read), token); if (n == 0) break; read += n; }
                if (read == 0) break;
                if (read != buffer.Length) throw new InvalidDataException("拆帧时收到不完整视频帧。");
                await File.WriteAllBytesAsync(store.PathFor(count++), buffer, token);
                progress?.Report(new(Math.Min(.15, .05 + .10 * Math.Min(1, count / (info.Duration * info.FrameRate))), "拆帧", $"已提取 {count} 帧；输入 {store.Width}×{store.Height}。", Math.Min(count, expected), expected));
            }
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0 || count == 0) throw new InvalidDataException("拆帧失败：" + await stderr);
            return count;
        }
        finally { Kill(process); await process.WaitForExitAsync(); await stderr; }
    }

    // 先独立提取全部音轨，不重新编码；最终 MP4 仅做流复制封装。
    internal static async Task ExtractAudioAsync(string executable, string input, string audio, CancellationToken token)
        => await RunAsync(executable, ["-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-i", input,
            "-map", "0:a", "-vn", "-c:a", "copy", audio], "提取原音轨失败", token);

    internal static async Task MuxAsync(string executable, string video, string? audio, string output, CancellationToken token)
    {
        var arguments = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-i", video };
        if (audio != null) arguments.AddRange(["-i", audio]);
        arguments.AddRange(["-map", "0:v:0"]);
        if (audio != null) arguments.AddRange(["-map", "1:a"]);
        arguments.AddRange(["-c:v", "copy", "-c:a", "copy", "-movflags", "+faststart", output]);
        await RunAsync(executable, arguments, "原音轨无损封装失败（音频编码可能不兼容 MP4）；未交付成片，原视频保持不变", token);
    }
    private static async Task RunAsync(string executable, IEnumerable<string> arguments, string failure, CancellationToken token)
    {
        using var process = Start(executable, arguments);
        using var cancellation = token.Register(() => Kill(process));
        var stderr = ReadTailAsync(process.StandardError); var stdout = ReadTailAsync(process.StandardOutput);
        try
        {
            await process.WaitForExitAsync(token); token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new IOException(failure + "：" + await stderr);
        }
        finally { Kill(process); await process.WaitForExitAsync(); await stderr; await stdout; }
    }
}
