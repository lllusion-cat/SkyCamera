using System.Diagnostics;
using System.IO;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

// Explicit diagnostic only; ordinary tests never attach to the game.
internal static class LiveRecordingCheck
{
    internal static int Run(string[] args)
    {
        if (args.Length != 5 || !int.TryParse(args[1], out int pid) || pid <= 0
            || !int.TryParse(args[2], out int fps) || !CameraRecordingRates.Values.Contains(fps)
            || !int.TryParse(args[3], out int seconds) || seconds is < 5 or > 600) return 2;
        string folder=Path.GetFullPath(args[4]); Directory.CreateDirectory(folder);
        void Save(string name,object value)
        {
            string path=Path.Combine(folder,name);
            for(int attempt=0;;attempt++)
                try { File.WriteAllText(path+".tmp",JsonSerializer.Serialize(value,new JsonSerializerOptions{WriteIndented=true})); File.Move(path+".tmp",path,true); return; }
                catch(Exception ex) when(attempt<20 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(25); }
        }
        CameraController controller=null; Mutex lease=null; bool acquired=false;
        try
        {
            using var process=Process.GetProcessById(pid);
            if(!string.Equals(process.ProcessName,"Sky",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Expected Sky process");
            var target=GameProcessIdentity.Capture(process); TargetProcessSelection.Bind(target);
            lease=new(false,$@"Local\SkySaki.Camera.{pid}.{target.CreatedFileTime}");
            try { acquired=lease.WaitOne(0); } catch(AbandonedMutexException) { acquired=true; }
            if(!acquired) throw new InvalidOperationException("Camera is already owned by another window");
            controller=new(target); controller.Inject(CancellationToken.None);
            using var memory=new ActivityMemory(pid,target);
            var timer=Stopwatch.StartNew(); long previousFrame=0,previousMs=0;
            using var samples=new StreamWriter(Path.Combine(folder,"samples.jsonl"),false) { AutoFlush=true };
            while(timer.Elapsed.TotalSeconds<seconds && !File.Exists(Path.Combine(folder,"stop")))
            {
                string requested=Path.Combine(folder,"fps.txt");
                if(File.Exists(requested) && int.TryParse(File.ReadAllText(requested),out int next) && CameraRecordingRates.Values.Contains(next)) fps=next;
                bool gameFpsEnabled=int.TryParse(File.Exists(Path.Combine(folder,"game-fps.txt"))?File.ReadAllText(Path.Combine(folder,"game-fps.txt")):null,out int gameFps)
                    && CameraRecordingRates.Values.Contains(gameFps);
                var status=controller.Update(enableRecording:!File.Exists(Path.Combine(folder,"disable")),recordingFps:fps,
                    enableGameFps:gameFpsEnabled,gameFps:gameFpsEnabled?gameFps:CameraRecordingRates.Default);
                long context=memory.Pointer(memory.ModuleBase+0x4728460),renderer=memory.Pointer(context+0x1C0),
                    platform=memory.Pointer(context+0x78),window=memory.Pointer(memory.Pointer(context+0x88)+0x190);
                int frame=memory.Int32(renderer+0x17C0); long ms=timer.ElapsedMilliseconds;
                byte[] site=memory.Read(memory.ModuleBase+CameraRecordingHookCode.FpsSite,5);
                long code=site[0]==0xe9?memory.ModuleBase+CameraRecordingHookCode.FpsSite+5+BitConverter.ToInt32(site,1):0;
                byte[] data=code!=0?memory.Read(code+4096,128):new byte[128];
                object value=new {Milliseconds=ms,Status=status,SelectedFps=fps,Frame=frame,
                    RenderCap=memory.Int32(window+0x4B4),NativeRecording=memory.Byte(platform+0x2F18),
                    Owner=BitConverter.ToInt64(data,32).ToString("X"),ActiveFps=BitConverter.ToInt32(data,40),
                    Active=BitConverter.ToInt32(data,44),PreviousCap=BitConverter.ToInt32(data,48),AppliedCap=BitConverter.ToInt32(data,52),
                    Starts=BitConverter.ToInt32(data,56),Stops=BitConverter.ToInt32(data,60),Conflicts=BitConverter.ToInt32(data,64),
                    CaptureFailed=BitConverter.ToInt32(data,68),RenderPolicyCalls=BitConverter.ToInt32(data,80),
                    NativePolicyFps=BitConverter.ToInt32(data,84),EnhancedPolicyFps=BitConverter.ToInt32(data,88),
                    GameFpsEnabled=gameFpsEnabled,GameFps=gameFps,GamePolicyCalls=BitConverter.ToInt32(data,112),
                    MeasuredRenderFps=previousMs>0?(frame-previousFrame)*1000.0/(ms-previousMs):0};
                Save("status.json",value);
                if(ms-previousMs>=1000) { samples.WriteLine(JsonSerializer.Serialize(value)); previousMs=ms; previousFrame=frame; }
                Thread.Sleep(100);
            }
            controller.Dispose(); controller=null; Save("complete.json",new{Restored=true}); return 0;
        }
        catch(Exception ex) { Save("error.json",new{Error=ex.ToString()}); return 1; }
        finally
        {
            if(controller!=null)
                while(true)
                    try { controller.Dispose(); break; }
                    catch(Exception ex) { Save("restore-error.json",new{Error=ex.ToString()}); Thread.Sleep(250); }
            if(acquired) lease.ReleaseMutex(); lease?.Dispose();
        }
    }
}
