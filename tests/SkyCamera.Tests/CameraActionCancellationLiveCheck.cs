using System.Diagnostics;
using System.IO;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraActionCancellationLiveCheck
{
    internal static int Run(int pid, string folder)
    {
        Directory.CreateDirectory(folder);
        void Save(string name, object value)
        {
            string path = Path.Combine(folder,name), temp = path + ".tmp";
            File.WriteAllText(temp,JsonSerializer.Serialize(value,new JsonSerializerOptions{WriteIndented=true}));
            File.Move(temp,path,true);
        }
        Mutex lease = null; bool acquired = false;
        CameraActionCancellationObservation observation = null;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!process.ProcessName.Equals("Sky",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Expected Sky process.");
            var target = GameProcessIdentity.Capture(process);
            lease = new Mutex(false,$@"Local\SkySaki.Camera.{pid}.{target.CreatedFileTime}");
            try { acquired = lease.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new InvalidOperationException("请先正常关闭 SkyCamera。");
            observation = new(target); observation.Install();
            Save("ready.json",new{ObserveOnly=true,MovementChanged=false,LocalAvatarOnly=true,TimeoutSeconds=600});
            using var log = new StreamWriter(Path.Combine(folder,"cancellation.jsonl"),append:true){AutoFlush=true};
            var until = Stopwatch.StartNew(); int count = 0;
            while (until.Elapsed < TimeSpan.FromMinutes(10) && !process.HasExited && !File.Exists(Path.Combine(folder,"stop.request")))
            {
                foreach (var row in observation.Read()) { log.WriteLine(JsonSerializer.Serialize(new{Time=DateTimeOffset.UtcNow,Sample=row})); count++; }
                Save("progress.json",new{Samples=count,ElapsedSeconds=until.Elapsed.TotalSeconds});
                Thread.Sleep(20);
            }
            observation.Dispose(); observation = null;
            Save("restored.json",new{Restored=true,Samples=count});
            return 0;
        }
        catch (Exception ex) { Save("error.json",new{Error=ex.ToString()}); return 1; }
        finally
        {
            if (observation != null)
                while (true)
                    try { observation.Dispose(); Save("restored.json",new{Restored=true}); break; }
                    catch (Exception ex) { Save("restore-error.json",new{Error=ex.ToString()}); Thread.Sleep(500); }
            if (acquired) lease.ReleaseMutex(); lease?.Dispose();
        }
    }
}
