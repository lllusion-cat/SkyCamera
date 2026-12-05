using System.Diagnostics;
using System.IO;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

// Explicit live observation, never invoked by regression. Waits for a real
// native shutter; does not switch viewpoints, request a photo or call rendering.
internal static class CameraSecondaryObservationCheck
{
    internal static int Run(int pid, string folder)
    {
        folder = Path.GetFullPath(folder); Directory.CreateDirectory(folder);
        void Save(string file, object value)
        {
            string path = Path.Combine(folder, file);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(path + ".tmp", path, true);
        }
        Mutex lease = null; bool acquired = false; CameraSecondaryObservation probe = null;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.ProcessName != "Sky") throw new InvalidDataException("Expected Sky process");
            var target = GameProcessIdentity.Capture(process); TargetProcessSelection.Bind(target);
            lease = new Mutex(false, $@"Local\SkySaki.Camera.{pid}.{target.CreatedFileTime}");
            try { acquired = lease.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new InvalidOperationException("SkyCamera currently owns the camera; close it normally before observing");
            probe = new CameraSecondaryObservation(target); probe.Install();
            Save("ready.json", new { Process = target, PassiveScreenshotObservation = true, ChangesView = false, TimeoutSeconds = 900 });
            var timer = Stopwatch.StartNew(); var sequences = new long[3];
            while (timer.Elapsed.TotalSeconds < 900 && !File.Exists(Path.Combine(folder, "stop")) && !process.HasExited)
            {
                byte[][] slots = probe.Snapshot();
                for (int i = 0; i < slots.Length; i++)
                {
                    if (slots[i] == null) continue;
                    byte[] record = slots[i]; long sequence = BitConverter.ToInt64(record);
                    if (sequence == 0 || sequence == sequences[i]) continue;
                    sequences[i] = sequence;
                    var sample = new { Stage = new[] { "BeforeScreenshotComposition", "BeforeScreenshotRender", "BeforeMainCameraRestoration" }[i],
                        Seconds = timer.Elapsed.TotalSeconds, Sequence = sequence, Calls = BitConverter.ToInt64(record, 8),
                        Arg0 = BitConverter.ToInt64(record, 16).ToString("X"), Arg1 = BitConverter.ToInt64(record, 24).ToString("X"),
                        Frame = BitConverter.ToInt32(record, 48), Width = BitConverter.ToSingle(record, 52), Height = BitConverter.ToSingle(record, 56),
                        NativeThread = BitConverter.ToInt64(record, 64), History = BitConverter.ToInt64(record, 72).ToString("X"),
                        View = BitConverter.ToInt64(record, 80).ToString("X"), Snapshot = Convert.ToHexString(record) };
                    Save($"stage-{i}.json", sample);
                    File.AppendAllText(Path.Combine(folder, "samples.jsonl"), JsonSerializer.Serialize(sample) + Environment.NewLine);
                }
                if (sequences.All(value => value != 0)) break;
                Thread.Sleep(100);
            }
            probe.Dispose(); probe = null;
            Save("complete.json", new { Restored = true, AllStagesObserved = sequences.All(value => value != 0), Sequences = sequences, IndependentGameView = false });
            return 0;
        }
        catch (Exception ex) { Save("error.json", new { Error = ex.ToString() }); Console.Error.WriteLine(ex); return 1; }
        finally
        {
            if (probe != null)
            {
                while (true)
                {
                    try { probe.Dispose(); Save("restored.json", new { Restored = true }); break; }
                    catch (Exception ex) { Save("restore-error.json", new { Error = ex.ToString() }); Thread.Sleep(500); }
                }
            }
            if (acquired) lease.ReleaseMutex(); lease?.Dispose();
        }
    }
}
