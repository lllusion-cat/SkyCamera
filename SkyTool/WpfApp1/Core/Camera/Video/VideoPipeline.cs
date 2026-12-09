using System.Globalization;

namespace Sky.Camera.Video;

/// <summary>原音轨提取 → 原尺寸拆帧 → RIFE 插帧 → 编码 → 无损音轨封装。调用方在 Task.Run 中执行。</summary>
public sealed class VideoPipeline
{
    public async Task<VideoResult> RunAsync(string inputPath, string outputPath, VideoOptions options, IProgress<VideoProgress>? progress = null,
        Action<string>? notice = null, CancellationToken token = default)
    {
        options.Validate();
        string input = Path.GetFullPath(inputPath), output = Path.GetFullPath(outputPath);
        if (!File.Exists(input)) throw new FileNotFoundException("请选择存在的视频文件。", input);
        if (input.Equals(output, StringComparison.OrdinalIgnoreCase) || File.Exists(output)) throw new IOException("输出须为新文件，不能覆盖原片或已有文件。");
        if (!Path.GetExtension(output).Equals(".mp4", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("输出请使用 .mp4。");
        var models = new ModelManager(options.ModelRoot); var missing = models.MissingFiles();
        if (missing.Count > 0) throw new FileNotFoundException("模型尚未就绪：" + string.Join("、", missing));
        string ffmpeg = FfmpegTools.Resolve(options.FfmpegPath);
        var info = await FfmpegTools.ProbeAsync(options.FfprobePath, input, token);
        var geometry = VideoGeometry.Plan(info.Width, info.Height, options);
        int w = geometry.Width, h = geometry.Height;
        if ((long)w * h > options.MaxOutputPixels || (long)w * h * 3 > int.MaxValue)
            throw new InvalidOperationException("原视频尺寸超过当前处理像素上限，未对画面缩放。");
        string workRoot = string.IsNullOrWhiteSpace(options.WorkRoot) ? Path.Combine(Path.GetDirectoryName(output)!, ".SkyCamera-video") : Path.GetFullPath(options.WorkRoot);
        Directory.CreateDirectory(workRoot); Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        long estimated = geometry.EstimateWorkBytes((long)Math.Ceiling(info.Duration * info.FrameRate + 2));
        long free = new DriveInfo(Path.GetPathRoot(workRoot)!).AvailableFreeSpace;
        if (free < estimated) throw new IOException($"临时目录空间不足：预计至少需要 {estimated / 1073741824d:F1} GB，当前可用 {free / 1073741824d:F1} GB。请选择空间充足的磁盘。");
        string work = Path.Combine(workRoot, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(work);
        string logDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCamera", "Logs", "Video"); Directory.CreateDirectory(logDirectory);
        string logPath = Path.Combine(logDirectory, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8] + ".log");
        using var log = new StreamWriter(logPath) { AutoFlush = true };
        void Record(string message) { log.WriteLine($"{DateTimeOffset.Now:O} {message}"); notice?.Invoke(message); }
        string candidate = Path.Combine(Path.GetDirectoryName(output)!, "." + Guid.NewGuid().ToString("N") + ".partial.mp4");
        try
        {
            Record($"输入：{input}；原分辨率 {w}×{h}；{info.FpsNumerator}/{info.FpsDenominator} fps；RIFE 插帧 {options.InterpolationFactor}×；临时目录 {work}");
            if(options.PreferDirectML) options=options with { DeviceId=DirectMlDevice.Resolve(options.DeviceId,Record) };
            progress?.Report(new(0, "RIFE 预检", "正在加载并试运行 RIFE 模型。"));
            using var rife = new RifeInterpolator(models.RifePath, options, Record);
            rife.Preflight(w, h, token);
            progress?.Report(new(.01, "RIFE 预检", rife.ProviderStatus, Backend: rife.ProviderStatus));
            var encoder = await FfmpegTools.SelectEncoderAsync(ffmpeg, info, options, Record, token);
            if (options.RifeTileSize < 512) Record($"提示：当前核心 {options.RifeTileSize}，会增加推理调度和重复边缘计算；显存充足时建议使用 512。");
            if (info.FrameRate >= 60) Record($"原片已有 {info.FrameRate:F2} fps，本次目标 {info.FrameRate * options.InterpolationFactor:F2} fps；总工作量按真实帧数增长，短视频也可能包含数千帧。");
            string? audio = info.HasAudio ? Path.Combine(work, "original-audio.mka") : null;
            progress?.Report(new(.02, "提取音轨", audio == null ? "原视频无音轨。" : "正在无损提取原音轨。"));
            if (audio != null) await FfmpegTools.ExtractAudioAsync(ffmpeg, input, audio, token);
            string sourceDirectory = Path.Combine(work, "source"); Directory.CreateDirectory(sourceDirectory);
            var source = new RawFrameStore(sourceDirectory, w, h);
            int frames = await FfmpegTools.ExtractAsync(ffmpeg, input, info, source, progress, token);
            token.ThrowIfCancellationRequested();
            Record($"RIFE 分块计划：原片 {w}×{h}，核心 {options.RifeTileSize}×{options.RifeTileSize}，每帧对 {VideoTileGrid.Count(w,h,options.RifeTileSize,options.RifeTileSize)} 块，共 {Math.Max(0,frames-1)} 对；没有超分或尺寸缩放。");
            string encoded = Path.Combine(work, "interpolated.mp4");
            await EncodeAsync(ffmpeg, encoded, info, source, frames, rife, options, encoder, progress, token);
            token.ThrowIfCancellationRequested();
            progress?.Report(new(.98, "封装音轨", "正在复制原音轨与 MP4 视频流。"));
            await FfmpegTools.MuxAsync(ffmpeg, encoded, audio, candidate, token);
            token.ThrowIfCancellationRequested();
            double targetFps = info.FrameRate * options.InterpolationFactor;
            // 源片上限 240 fps；合法插帧成片可达 1920 fps，不能复用源片上限。
            var verified = await FfmpegTools.ProbeAsync(options.FfprobePath, candidate, token, maxFrameRate: targetFps + .02);
            if (verified.Width != w || verified.Height != h || verified.HasAudio != info.HasAudio || Math.Abs(verified.FrameRate - targetFps) > .02)
                throw new InvalidDataException("编码成片的分辨率或帧率校验失败，未交付输出文件。");
            File.Move(candidate, output); Record("完成：" + output);
            progress?.Report(new(1, "已完成", "插帧与原音轨封装完成，分辨率和原片保持不变。"));
            return new(output, w, h, targetFps, checked((long)frames * options.InterpolationFactor), logPath);
        }
        catch (Exception ex) { log.WriteLine($"{DateTimeOffset.Now:O} {ex}"); throw; }
        finally
        {
            try { if (File.Exists(candidate)) File.Delete(candidate); } catch (IOException) { }
            if (!options.KeepWorkFiles) try { Directory.Delete(work, true); } catch (IOException ex) { log.WriteLine("临时目录清理失败：" + ex.Message); } catch (UnauthorizedAccessException ex) { log.WriteLine(ex.Message); }
        }
    }
    private static async Task EncodeAsync(string ffmpeg, string candidate, VideoInfo info, RawFrameStore frames, int count,
        RifeInterpolator rife, VideoOptions options, FfmpegTools.VideoEncoder encoder, IProgress<VideoProgress>? progress, CancellationToken token)
    {
        int factor = options.InterpolationFactor;
        long fpsN = checked(info.FpsNumerator * factor), total = checked((long)count * factor), completed = 0;
        // 奇数宽高使用 yuv444p 保留原始尺寸；不放大、缩小或补齐整幅图像。
        string pixelFormat = frames.Width % 2 == 0 && frames.Height % 2 == 0 ? "yuv420p" : "yuv444p";
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", $"{frames.Width}x{frames.Height}",
            "-framerate", $"{fpsN}/{info.FpsDenominator}", "-i", "pipe:0", "-an" };
        args.AddRange(encoder.Arguments); args.AddRange(["-pix_fmt", pixelFormat, candidate]);
        using var process = FfmpegTools.Start(ffmpeg, args, input: true);
        using var cancel = token.Register(() => FfmpegTools.Kill(process));
        var stderr = FfmpegTools.ReadTailAsync(process.StandardError); var stdout = FfmpegTools.ReadTailAsync(process.StandardOutput);
        double lastFraction = .15;
        string activeBackend = rife.ProviderStatus;
        var speedClock = System.Diagnostics.Stopwatch.StartNew();
        void Report(double fraction, string backend = "")
        {
            if (backend.Length > 0) activeBackend = backend == "CPU" ? "CPU（当前帧对）" : rife.ProviderStatus;
            lastFraction = Math.Max(lastFraction, Math.Clamp(fraction,.15,.96));
            progress?.Report(new(lastFraction, "RIFE / 编码", $"已处理 {completed} 帧 / 总帧数 {total}" +
                $" · 插帧：{activeBackend} · 编码：{encoder.Description} · {completed / Math.Max(.1, speedClock.Elapsed.TotalSeconds):F1} 输出帧/秒", completed, total, activeBackend));
        }
        async Task Write(VideoFrame frame)
        {
            token.ThrowIfCancellationRequested();
            if (frame.Width != info.Width || frame.Height != info.Height) throw new InvalidDataException("RIFE 帧尺寸与原片不一致，已阻止编码。");
            await process.StandardInput.BaseStream.WriteAsync(frame.Rgb, token);
            completed++; Report(.15 + .81 * completed / total);
        }
        try
        {
            var first = frames.Read(0); Report(.15);
            for (int i = 0; i < count; i++)
            {
                await Write(first);
                if (i + 1 < count)
                {
                    var second = frames.Read(i + 1);
                    var inserted = rife.InterpolatePair(first, second, factor, token, (done, pairTotal, backend) =>
                        Report(.15 + .81 * (completed + (factor - 1d) * done / Math.Max(1,pairTotal)) / total, backend));
                    foreach (var frame in inserted) await Write(frame);
                    first = second;
                }
                else // 保持末帧至原时长；不丢掉末尾帧间隔。
                    for (int extra = 1; extra < factor; extra++) await Write(first);
                if (!options.KeepWorkFiles) File.Delete(frames.PathFor(i));
            }
            progress?.Report(new(.97, "编码收尾", $"已处理 {completed} 帧 / 总帧数 {total}，正在写入视频索引。",completed,total));
            process.StandardInput.Close(); await process.WaitForExitAsync(token);
            if (process.ExitCode != 0) throw new IOException("FFmpeg 编码失败：" + await stderr);
        }
        catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (IOException ex) { FfmpegTools.Kill(process); await process.WaitForExitAsync(); throw new IOException(ex.Message + Environment.NewLine + await stderr, ex); }
        finally { FfmpegTools.Kill(process); await process.WaitForExitAsync(); await stderr; await stdout; }
    }
}
