using System.IO;
using System.Diagnostics;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
internal static class CameraSubjectLiveCheck
{
    internal static int Run(int pid,string folder,bool coverage=false)
    {
        Directory.CreateDirectory(folder);
        void Save(string name,object value){
            string path=Path.Combine(folder,name);File.WriteAllText(path+".tmp",JsonSerializer.Serialize(value,new JsonSerializerOptions{WriteIndented=true}));
            for(int attempt=0;;attempt++)try{File.Move(path+".tmp",path,true);return;}
                catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){
                    if(attempt==9){if(name=="progress.json")return;throw;}Thread.Sleep(10);
                }
        }
        CameraController controller=null;Mutex lease=null;bool acquired=false;
        try{
            using var process=Process.GetProcessById(pid);var target=GameProcessIdentity.Capture(process);
            if(process.ProcessName!="Sky")throw new InvalidDataException("Expected Sky");
            lease=new(false,$@"Local\SkySaki.Camera.{pid}.{target.CreatedFileTime}");
            try{acquired=lease.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
            if(!acquired)throw new InvalidOperationException("Camera is already owned");
            controller=new(target);controller.Inject(default);
            var roster=controller.ReadScenePlayers(default);var row=roster.Players.Single(p=>p.IsLocal);
            controller.SetSubject(new(true,row,CameraSubjectColor.Green));
            Save("ready.json",new{ProductionController=true,Selected=row.Slot,TimeoutSeconds=600,roster.MapKey,Players=roster.Players.Select(p=>new{p.Slot,p.IsLocal,p.Distance,p.SessionIdentity})});
            var timer=Stopwatch.StartNew();int active=0;CameraSubjectColor color=CameraSubjectColor.Green;bool enabled=true;
            string lastSlots="";var selected=new[]{row};
            using var samples=new StreamWriter(Path.Combine(folder,"samples.jsonl")){AutoFlush=true};
            while(timer.Elapsed.TotalSeconds<600&&!process.HasExited&&!File.Exists(Path.Combine(folder,"stop.request"))){
                bool wanted=!File.Exists(Path.Combine(folder,"off.request"));
                string colorFile=Path.Combine(folder,"color.txt");var next=File.Exists(colorFile)?Enum.Parse<CameraSubjectColor>(File.ReadAllText(colorFile).Trim()):CameraSubjectColor.Green;
                string slotsFile=Path.Combine(folder,"selected-slots.txt"),slots=File.Exists(slotsFile)?File.ReadAllText(slotsFile).Trim():"";
                if(slots!=lastSlots){
                    var wantedSlots=slots.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(int.Parse).ToHashSet();
                    selected=wantedSlots.Count==0?new[]{row}:roster.Players.Where(p=>wantedSlots.Contains(p.Slot)).ToArray();
                    if(selected.Length!=wantedSlots.Count&&wantedSlots.Count!=0)throw new InvalidDataException("Requested diagnostic player is unavailable");
                }
                if(wanted!=enabled||next!=color||slots!=lastSlots){enabled=wanted;color=next;lastSlots=slots;controller.SetSubject(new(enabled,null,color){Players=selected});}
                var status=controller.Update();if(controller.SubjectActive)active++;
                Save("progress.json",new{Seconds=timer.Elapsed.TotalSeconds,status.InCamera,controller.SubjectActive,controller.SubjectRejected,controller.SubjectNotice,ActiveSamples=active,Diagnostics=controller.ReadDiagnostics(),Coverage=coverage?controller.SubjectCoverageForDiagnostics:null});
                samples.WriteLine(JsonSerializer.Serialize(new{Seconds=timer.Elapsed.TotalSeconds,Selected=selected.Select(p=>p.Slot),controller.SubjectActive,controller.SubjectRejected,Diagnostics=controller.ReadDiagnostics()}));
                if(controller.SubjectRejected)throw new InvalidDataException(controller.SubjectNotice);
                Thread.Sleep(150);
            }
            controller.SetSubject(new());controller.Update();controller.Dispose();controller=null;
            Save("restored.json",new{Restored=true,Responding=process.Responding,ActiveSamples=active});return 0;
        }catch(Exception ex){Save("error.json",new{Error=ex.ToString()});return 1;}
        finally{
            if(controller!=null)while(true){try{controller.Dispose();Save("restored-after-error.json",new{Restored=true});break;}catch(Exception ex){Save("restore-error.json",new{Error=ex.ToString()});Thread.Sleep(500);}}
            if(acquired)lease.ReleaseMutex();lease?.Dispose();
        }
    }
}
