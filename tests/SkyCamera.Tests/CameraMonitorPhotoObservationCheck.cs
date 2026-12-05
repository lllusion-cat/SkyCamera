using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

// Explicit live command only; waits for one native saved photo, never requests it.
internal static class CameraMonitorPhotoObservationCheck
{
    internal static int Run(int pid, string folder)
    {
        folder = Path.GetFullPath(folder); Directory.CreateDirectory(folder);
        void Save(string name, object value)
        {
            string path = Path.Combine(folder, name);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(path + ".tmp", path, true);
        }
        Mutex lease = null; bool acquired = false; CameraMonitorPhotoObservation probe = null;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.ProcessName != "Sky") throw new InvalidDataException("Expected Sky process");
            var target = GameProcessIdentity.Capture(process); TargetProcessSelection.Bind(target);
            lease = new Mutex(false, $@"Local\SkySaki.Camera.{pid}.{target.CreatedFileTime}");
            try { acquired = lease.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new InvalidOperationException("请正常关闭占用相机的 SkyCamera 后重试");
            probe = new CameraMonitorPhotoObservation(target); probe.Install();
            Save("ready.json", new { Process = target, PassiveNativePixels = true, ChangesView = false, ExtraRender = false, TimeoutSeconds = 900 });
            var timer = Stopwatch.StartNew(); bool copied = false;
            while (timer.Elapsed.TotalSeconds < 900 && !process.HasExited && !File.Exists(Path.Combine(folder, "stop")))
            {
                var frame = probe.Snapshot();
                if (frame.HasValue)
                {
                    var value = frame.Value;
                    // Preserve raw byte/channel order as evidence. PNG is a convenience
                    // preview; RGB order and vertical orientation require live comparison.
                    File.WriteAllBytes(Path.Combine(folder, "native-frame.raw"), value.Pixels);
                    byte[] rgb = new byte[value.Width * value.Height * 3];
                    for (int i = 0, j = 0; i < value.Pixels.Length; i += value.Channels, j += 3)
                    { rgb[j] = value.Pixels[i]; rgb[j + 1] = value.Pixels[i + 1]; rgb[j + 2] = value.Pixels[i + 2]; }
                    var bitmap = BitmapSource.Create(value.Width, value.Height, 96, 96,
                        PixelFormats.Rgb24, null, rgb, value.Width * 3);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var output = File.Create(Path.Combine(folder, "native-frame.png"))) encoder.Save(output);
                    Save("frame.json", new { value.Width, value.Height, value.Channels, Bytes = value.Pixels.Length,
                        NativeCpuPixels = true, IndependentGameView = false, ChannelOrderVerified = false, Seconds = timer.Elapsed.TotalSeconds });
                    copied = true; break;
                }
                Thread.Sleep(100);
            }
            probe.Dispose(); probe = null;
            Save("complete.json", new { Restored = true, FrameCopied = copied, IndependentGameView = false });
            return copied ? 0 : 2;
        }
        catch (Exception ex) { Save("error.json", new { Error = ex.ToString() }); Console.Error.WriteLine(ex); return 1; }
        finally
        {
            if (probe != null)
                while (true)
                    try { probe.Dispose(); Save("restored.json", new { Restored = true }); break; }
                    catch (Exception ex) { Save("restore-error.json", new { Error = ex.ToString() }); Thread.Sleep(500); }
            if (acquired) lease.ReleaseMutex(); lease?.Dispose();
        }
    }
}
