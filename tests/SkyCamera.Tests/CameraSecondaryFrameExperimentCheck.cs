using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraSecondaryFrameExperimentCheck
{
    internal static int Run(int pid, string folder, bool lowResolution = false)
    {
        folder = Path.GetFullPath(folder); Directory.CreateDirectory(folder);
        void Save(string name, object value)
        {
            string at = Path.Combine(folder, name);
            File.WriteAllText(at + ".tmp", JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(at + ".tmp", at, true);
        }
        Mutex lease = null; bool acquired = false;
        CameraSecondaryFrameExperiment experiment = null;
        CameraMonitorPhotoObservation pixels = null;
        CameraPresentationObservation presentation = null;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.ProcessName != "Sky") throw new InvalidDataException("Expected Sky process");
            var identity = GameProcessIdentity.Capture(process); TargetProcessSelection.Bind(identity);
            lease = new Mutex(false, $@"Local\SkySaki.Camera.{pid}.{identity.CreatedFileTime}");
            try { acquired = lease.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new InvalidOperationException("SkyCamera currently owns the camera");
            presentation = new CameraPresentationObservation(identity); presentation.Install();
            pixels = new CameraMonitorPhotoObservation(identity); pixels.Install();
            experiment = new CameraSecondaryFrameExperiment(identity); experiment.Install(lowResolution);
            Save("ready.json", new { Process = identity, SingleNativeShutterExperiment = true,
                AlternateView = "three units right, sixty degree turn", ChangesSavedTestPhoto = true,
                ChangesMainViewIntentionally = false, LowResolutionRequested = lowResolution, TimeoutSeconds = 900 });
            var timer = Stopwatch.StartNew(); bool copied = false, complete = false, lowResolutionVerified = false; long resumePresent = -1;
            while (!process.HasExited && timer.Elapsed.TotalSeconds < 900 && !File.Exists(Path.Combine(folder, "stop")))
            {
                byte[] state = experiment.Snapshot(); var slots = presentation.Snapshot(); var scope = presentation.Scope();
                int phase = BitConverter.ToInt32(state, 72);
                File.WriteAllBytes(Path.Combine(folder, "experiment-state.raw"), state);
                Save("status.json", new { Phase = phase, InFlight = BitConverter.ToInt32(state, 76),
                    Thread = BitConverter.ToInt64(state, 400), EnterFrame = BitConverter.ToInt32(state, 408),
                    RestoreFrame = BitConverter.ToInt32(state, 412), ScopeActive = scope.Active, scope.Entered, scope.Exited,
                    DimensionAdmitted = BitConverter.ToInt32(state, 416),
                    EndFrameCalls = slots[0] == null ? -1 : BitConverter.ToInt64(slots[0], 8),
                    ScreenshotEndFrameCalls = slots[0] == null ? -1 : BitConverter.ToInt64(slots[0], 16),
                    ScreenshotAcquiredWindowCalls = slots[0] == null ? -1 : BitConverter.ToInt64(slots[0], 32),
                    PresentCalls = slots[1] == null ? -1 : BitConverter.ToInt64(slots[1], 8),
                    ScreenshotPresentCalls = slots[1] == null ? -1 : BitConverter.ToInt64(slots[1], 16), Seconds = timer.Elapsed.TotalSeconds });
                if (!copied)
                {
                    var frame = pixels.Snapshot();
                    if (frame.HasValue)
                    {
                        var f = frame.Value;
                        lowResolutionVerified = lowResolution && BitConverter.ToInt32(state, 416) == 1 && f.Width == 640 && f.Height == 360;
                        File.WriteAllBytes(Path.Combine(folder, "alternate-frame.raw"), f.Pixels);
                        byte[] rgb = new byte[f.Width * f.Height * 3];
                        for (int i = 0, j = 0; i < f.Pixels.Length; i += f.Channels, j += 3)
                        { rgb[j] = f.Pixels[i]; rgb[j + 1] = f.Pixels[i + 1]; rgb[j + 2] = f.Pixels[i + 2]; }
                        var bitmap = BitmapSource.Create(f.Width, f.Height, 96, 96, PixelFormats.Rgb24, null, rgb, f.Width * 3);
                        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using (var output = File.Create(Path.Combine(folder, "alternate-frame.png"))) encoder.Save(output);
                        Save("frame.json", new { f.Width, f.Height, f.Channels, NativeRenderingResolution = true,
                            AlternatePoseAdmitted = phase > 0, LowResolutionRequested = lowResolution, LowResolutionRenderVerified = lowResolutionVerified });
                        copied = true;
                    }
                }
                bool nativeRestored = phase == 2 && scope.Active == 0 && scope.Exited >= scope.Entered && scope.Entered > 0;
                if (scope.Exited > 0 && scope.Active == 0 && phase == 0)
                {
                    Save("rejected.json", new { Reason = "Native screenshot admission guards rejected this path", LowResolutionRequested = lowResolution });
                    break;
                }
                if (nativeRestored && slots[1] != null)
                {
                    long presents = BitConverter.ToInt64(slots[1], 8);
                    if (resumePresent < 0) resumePresent = presents;
                    if (presents >= resumePresent + 10)
                    {
                        bool exactPose = state.AsSpan(80, 80).SequenceEqual(state.AsSpan(320, 80));
                        bool targetObserved = state.AsSpan(160, 80).SequenceEqual(state.AsSpan(240, 80));
                        bool noPresent = BitConverter.ToInt64(slots[1], 16) == 0 && slots[0] != null && BitConverter.ToInt64(slots[0], 32) == 0;
                        complete = copied && exactPose && targetObserved && noPresent && (!lowResolution || lowResolutionVerified);
                        Save("verification.json", new { Copied = copied, ExactMainPoseRestoredBeforeComposition = exactPose,
                            AlternatePoseUsedAtRestoreBoundary = targetObserved, NoScreenshotPresented = noPresent,
                            NativeScopeReturned = true, NormalPresentsResumed = presents - resumePresent,
                            LowResolutionRenderVerified = lowResolutionVerified,
                            IndependentContinuousView = false, MainViewVisualVerificationPending = true });
                        break;
                    }
                }
                Thread.Sleep(50);
            }
            experiment.Dispose(); experiment = null;
            pixels.Dispose(); pixels = null; presentation.Dispose(); presentation = null;
            Save("complete.json", new { Restored = true, SingleAlternateFrameChecksPassed = complete,
                IndependentContinuousView = false, LowResolutionRenderVerified = lowResolutionVerified });
            return complete ? 0 : 2;
        }
        catch (Exception ex) { Save("error.json", new { Error = ex.ToString() }); return 1; }
        finally
        {
            // Retain recovery and ownership until the game has actually undone
            // the temporary pose; never release on a host timeout alone.
            foreach (var resource in new IDisposable[] { experiment, pixels, presentation })
                if (resource != null)
                    while (true)
                        try { resource.Dispose(); break; }
                        catch (Exception ex) { Save("restore-error.json", new { Error = ex.ToString() }); Thread.Sleep(100); }
            if (acquired) lease.ReleaseMutex(); lease?.Dispose();
        }
    }
}
