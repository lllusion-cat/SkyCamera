using System.Diagnostics;
using System.IO;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraPresentationObservationCheck
{
    internal static int Run(int pid, string folder)
    {
        folder = Path.GetFullPath(folder); Directory.CreateDirectory(folder);
        void Save(string name, object value)
        {
            string at = Path.Combine(folder, name); File.WriteAllText(at + ".tmp", JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true })); File.Move(at + ".tmp", at, true);
        }
        Mutex lease = null; bool acquired = false; CameraPresentationObservation probe = null;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.ProcessName != "Sky") throw new InvalidDataException("Expected Sky process");
            var target = GameProcessIdentity.Capture(process); TargetProcessSelection.Bind(target);
            lease = new Mutex(false, $@"Local\SkySaki.Camera.{pid}.{target.CreatedFileTime}");
            try { acquired = lease.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new InvalidOperationException("SkyCamera currently owns the camera");
            probe = new CameraPresentationObservation(target); probe.Install();
            Save("ready.json", new { Process = target, PassivePresentationObservation = true, ChangesView = false, TimeoutSeconds = 900 });
            var timer = Stopwatch.StartNew(); long[] sequences = new long[2]; bool complete = false;
            while (!process.HasExited && timer.Elapsed.TotalSeconds < 900 && !File.Exists(Path.Combine(folder, "stop")))
            {
                byte[][] slots = probe.Snapshot(); var scope = probe.Scope();
                for (int i = 0; i < slots.Length; i++)
                {
                    byte[] r = slots[i]; if (r == null) continue; long seq = BitConverter.ToInt64(r); if (seq == sequences[i]) continue; sequences[i] = seq;
                    var sample = new { Stage = i == 0 ? "BeforeNativeEndFrame" : "BeforeQueuePresent",
                        Sequence = seq, Calls = BitConverter.ToInt64(r, 8), InScreenshotCalls = BitConverter.ToInt64(r, 16),
                        AcquiredWindowCalls = BitConverter.ToInt64(r, 24), InScreenshotAcquiredCalls = BitConverter.ToInt64(r, 32),
                        Frame = BitConverter.ToInt32(r, 48), Phase = BitConverter.ToInt32(r, 52), Scope = BitConverter.ToInt32(r, 56),
                        WindowAcquired = BitConverter.ToInt32(r, 60), NativeThread = BitConverter.ToInt64(r, 64),
                        LastScreenshotFrame = BitConverter.ToInt32(r, 88), Seconds = timer.Elapsed.TotalSeconds,
                        ScopeActive = scope.Active, ScopeEntries = scope.Entered, ScopeExits = scope.Exited };
                    Save($"stage-{i}.json", sample);
                    File.AppendAllText(Path.Combine(folder, "samples.jsonl"), JsonSerializer.Serialize(sample) + Environment.NewLine);
                }
                if (scope.Entered > 0 && scope.Exited >= scope.Entered && scope.Active == 0
                    && slots[0] != null && BitConverter.ToInt64(slots[0], 16) > 0)
                { complete = true; break; }
                Thread.Sleep(50);
            }
            probe.Dispose(); probe = null;
            Save("complete.json", new { Restored = true, ScreenshotScopeCompleted = complete, IndependentGameView = false });
            return complete ? 0 : 2;
        }
        catch (Exception ex) { Save("error.json", new { Error = ex.ToString() }); return 1; }
        finally
        {
            if (probe != null) while (true)
                try { probe.Dispose(); Save("restored.json", new { Restored = true }); break; }
                catch (Exception ex) { Save("restore-error.json", new { Error = ex.ToString() }); Thread.Sleep(500); }
            if (acquired) lease.ReleaseMutex(); lease?.Dispose();
        }
    }
}
