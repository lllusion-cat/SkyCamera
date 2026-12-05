using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraSecondaryAutoExperimentCheck
{
    internal static int Run(int pid, string folder, int frames = 1)
    {
        if (frames is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(frames));
        folder = Path.GetFullPath(folder); Directory.CreateDirectory(folder);
        void Save(string file, object value)
        {
            string path = Path.Combine(folder, file);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(path + ".tmp", path, true);
        }
        Mutex lease = null; bool acquired = false, success = false;
        CameraSecondaryAutoExperiment experiment = null; CameraPresentationObservation presentation = null;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.ProcessName != "Sky") throw new InvalidDataException("Expected Sky process");
            var identity = GameProcessIdentity.Capture(process); TargetProcessSelection.Bind(identity);
            lease = new Mutex(false, $@"Local\SkySaki.Camera.{pid}.{identity.CreatedFileTime}");
            try { acquired = lease.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new InvalidOperationException("SkyCamera currently owns the camera");
            using var memory = new ActivityMemory(pid, identity);
            var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
            long renderer = memory.Pointer(actor.Context + 0x1C0);
            byte[] beforeCapture = memory.Read(renderer + 0x52640, 0x220);
            File.WriteAllBytes(Path.Combine(folder, "capture-before.raw"), beforeCapture);
            var photosBefore = PhotoFiles();
            experiment = new CameraSecondaryAutoExperiment(identity); experiment.Install();
            presentation = new CameraPresentationObservation(identity); presentation.Install(experiment.ScopeAddress);
            Save("ready.json", new { Process = identity, AutomaticOneShot = frames == 1, BoundedFrameCount = frames, ManualShutterRequired = false,
                NativePhotoJobBypassed = true, ContinuousMonitor = false, TimeoutSeconds = 60 });
            var timer = Stopwatch.StartNew(); long resumeAt = -1; int completedFrames = 0; var results = new List<object>();
            experiment.Arm();
            while (!process.HasExited && timer.Elapsed.TotalSeconds < 60 && !File.Exists(Path.Combine(folder, "stop")))
            {
                byte[] h = experiment.Snapshot(), pose = experiment.PoseSnapshot();
                byte[][] slots = presentation.Snapshot();
                File.WriteAllBytes(Path.Combine(folder, "auto-state.raw"), h);
                File.WriteAllBytes(Path.Combine(folder, "experiment-state.raw"), pose);
                Save("status.json", new { Request = BitConverter.ToInt32(h, 76), Scope = BitConverter.ToInt32(h, 72),
                    InFlight = BitConverter.ToInt32(h, 80), Copied = BitConverter.ToInt32(h, 84), Drop = BitConverter.ToInt32(h, 88),
                    PosePhase = BitConverter.ToInt32(pose, 72), Dimensions = BitConverter.ToInt32(pose, 416), Seconds = timer.Elapsed.TotalSeconds });
                if (BitConverter.ToInt32(h, 76) == 3 && BitConverter.ToInt32(h, 72) == 0
                    && BitConverter.ToInt32(h, 80) == 0 && slots[1] != null)
                {
                    long presents = BitConverter.ToInt64(slots[1], 8);
                    if (resumeAt < 0) resumeAt = presents;
                    if (presents >= resumeAt + 10)
                    {
                        byte[] pixels = experiment.Pixels();
                        if (pixels != null)
                        {
                            File.WriteAllBytes(Path.Combine(folder, "alternate-frame.raw"), pixels);
                            File.WriteAllBytes(Path.Combine(folder, $"frame-{completedFrames + 1:00}.raw"), pixels);
                            byte[] rgb = new byte[640 * 360 * 3];
                            for (int i = 0, j = 0; i < pixels.Length; i += 4, j += 3)
                            { rgb[j] = pixels[i]; rgb[j + 1] = pixels[i + 1]; rgb[j + 2] = pixels[i + 2]; }
                            var bitmap = BitmapSource.Create(640, 360, 96, 96, PixelFormats.Rgb24, null, rgb, 1920);
                            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                            using var output = File.Create(Path.Combine(folder, "alternate-frame.png")); png.Save(output);
                        }
                        byte[] afterCapture = memory.Read(renderer + 0x52640, 0x220);
                        File.WriteAllBytes(Path.Combine(folder, "capture-after.raw"), afterCapture);
                        bool poseRestored = BitConverter.ToInt32(pose, 72) == 2 && pose.AsSpan(80, 80).SequenceEqual(pose.AsSpan(320, 80));
                        bool alternateUsed = pose.AsSpan(160, 80).SequenceEqual(pose.AsSpan(240, 80));
                        bool noPresent = slots[0] != null && BitConverter.ToInt64(slots[0], 16) > 0
                            && BitConverter.ToInt64(slots[0], 32) == 0 && BitConverter.ToInt64(slots[1], 16) == 0;
                        bool noJob = beforeCapture.SequenceEqual(afterCapture), noFiles = PhotoFiles().SetEquals(photosBefore);
                        success = pixels != null && poseRestored && alternateUsed && noPresent && noJob && noFiles;
                        var result = new { AutomaticFrameCopied = pixels != null, Width = 640, Height = 360,
                            ExactMainPoseRestored = poseRestored, AlternatePoseObserved = alternateUsed,
                            NativeCaptureManagerUnchanged = noJob, NoNewNativePhotoFiles = noFiles,
                            NoOffscreenPassPresented = noPresent, OffscreenEndFrames = BitConverter.ToInt64(slots[0], 16),
                            OffscreenAcquiredWindowFrames = BitConverter.ToInt64(slots[0], 32),
                            OffscreenPresents = BitConverter.ToInt64(slots[1], 16), NormalPresentsAfter = presents - resumeAt,
                            MainViewVisualVerificationPending = true, ContinuousMonitor = false, Seconds = timer.Elapsed.TotalSeconds };
                        Save("verification.json", result); Save($"verification-{completedFrames + 1:00}.json", result);
                        File.WriteAllBytes(Path.Combine(folder, $"pose-{completedFrames + 1:00}.raw"), pose);
                        results.Add(result); Save("sequence.json", new { Frames = results, Bounded = true, ProductContinuousMonitor = false });
                        completedFrames++;
                        if (!success || completedFrames >= frames) break;
                        Thread.Sleep(1500); resumeAt = -1; experiment.Arm();
                    }
                }
                Thread.Sleep(50);
            }
            experiment.Dispose(); experiment = null; presentation.Dispose(); presentation = null;
            success &= completedFrames == frames;
            Save("complete.json", new { Restored = true, AutomaticSingleFrameChecksPassed = success,
                RequestedFrames = frames, CompletedFrames = completedFrames, ContinuousMonitor = false });
            return success ? 0 : 2;
        }
        catch (Exception ex) { Save("error.json", new { Error = ex.ToString() }); return 1; }
        finally
        {
            foreach (var resource in new IDisposable[] { experiment, presentation })
                if (resource != null)
                    while (true)
                        try { resource.Dispose(); break; }
                        catch (Exception ex) { Save("restore-error.json", new { Error = ex.ToString() }); Thread.Sleep(100); }
            if (acquired) lease.ReleaseMutex(); lease?.Dispose();
        }
    }
    private static HashSet<string> PhotoFiles()
    {
        const string directory = @"G:\FeverApps\sky\data\ThatGameCompany\com.netease.sky\images";
        return Directory.Exists(directory) ? Directory.GetFiles(directory).ToHashSet(StringComparer.OrdinalIgnoreCase) : new();
    }
}
