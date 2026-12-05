using System.Diagnostics;
using System.IO;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraSubjectProbeCheck
{
    internal static int ObserveStencil(int pid,string folder,bool preview=false)
    {
        Directory.CreateDirectory(folder);
        void Save(string name,object value)=>File.WriteAllText(Path.Combine(folder,name),JsonSerializer.Serialize(value,new JsonSerializerOptions{WriteIndented=true}));
        Mutex lease=null;bool acquired=false;CameraSubjectStencilExperiment stencil=null;CameraSubjectObservation binds=null;
        ActivityMemory sceneMemory=null;CameraSceneController scene=null;
        try{
            using var process=Process.GetProcessById(pid);var target=GameProcessIdentity.Capture(process);
            if(process.ProcessName!="Sky")throw new InvalidDataException("Expected Sky process");
            lease=new(false,$@"Local\SkySaki.Camera.{pid}.{target.CreatedFileTime}");
            try{acquired=lease.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
            if(!acquired)throw new InvalidOperationException("请先正常关闭 SkyCamera。");
            using var probe=new CameraSubjectProbe(target);var roster=probe.Read(default);
            var row=roster.Players.Single(p=>p.IsLocal);
            if(!preview){binds=new(target);binds.Install();}stencil=new(target);stencil.Install(row);
            if(preview){sceneMemory=new(pid,target);scene=new(sceneMemory,target.ImagePath);}
            Save("ready.json",new{SelectedSlot=row.Slot,stencil.RenderSlot,NativeStencilRequest=true,Compositing=preview,TimeoutSeconds=preview?35:10});
            ulong[] counts=null;int calls=0,selected=0,rejected=0;
            for(int i=0;i<(preview?175:50)&&!process.HasExited;i++){
                Thread.Sleep(200);(calls,selected,rejected)=stencil.Read();counts=binds?.Read();
                if(preview){
                    var actor=LocalActorResolver.Resolve(sceneMemory,CameraGameLayout.Create());
                    scene.PreviewSubject(actor.Context,actor.Player,stencil.SelectionState,CameraSubjectColor.Green,maskOnly:!File.Exists(Path.Combine(folder,"color.request")));
                    Save("progress.json",new{Calls=calls,Selected=selected,Rejected=rejected,Scene=scene.ReadDiagnostics()});
                }
                if(File.Exists(Path.Combine(folder,"stop.request")))break;
            }
            scene?.Restore();scene=null;sceneMemory?.Dispose();sceneMemory=null;
            stencil.Dispose();stencil=null;binds?.Dispose();binds=null;
            Save("stencil.json",new{Restored=true,IdentityUsesDirectOwner=true,MaskValidated=false,Compositing=false,
                Calls=calls,Selected=selected,Rejected=rejected,
                Programs=roster.Programs.Select(p=>new{p.Name,p.Index,Binds=counts?[p.Index]??0})});
            return 0;
        }catch(Exception ex){Save("error.json",new{Error=ex.ToString()});return 1;}
        finally{
            if(scene!=null)while(true){try{scene.Restore();Save("scene-restored.json",new{Restored=true});break;}
                catch(Exception ex){Save("restore-error.json",new{Error=ex.ToString()});Thread.Sleep(500);}}
            sceneMemory?.Dispose();
            if(stencil!=null)while(true){try{stencil.Dispose();Save("stencil-restored.json",new{Restored=true});break;}
                catch(Exception ex){Save("restore-error.json",new{Error=ex.ToString()});Thread.Sleep(500);}}
            if(binds!=null)while(true){try{binds.Dispose();Save("bindings-restored.json",new{Restored=true});break;}
                catch(Exception ex){Save("restore-error.json",new{Error=ex.ToString()});Thread.Sleep(500);}}
            if(acquired)lease.ReleaseMutex();lease?.Dispose();
        }
    }
    internal static int ObserveUniforms(int pid,string folder,bool motion=false)
    {
        Directory.CreateDirectory(folder);
        void Save(string name,object value)=>File.WriteAllText(Path.Combine(folder,name),JsonSerializer.Serialize(value,new JsonSerializerOptions{WriteIndented=true}));
        Mutex lease=null;bool acquired=false;CameraSubjectUniformObservation observer=null;
        try {
            using var process=Process.GetProcessById(pid);var target=GameProcessIdentity.Capture(process);
            if(process.ProcessName!="Sky")throw new InvalidDataException("Expected Sky process");
            lease=new(false,$@"Local\SkySaki.Camera.{pid}.{target.CreatedFileTime}");
            try{acquired=lease.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
            if(!acquired)throw new InvalidOperationException("请先正常关闭 SkyCamera。");
            using var probe=new CameraSubjectProbe(target);var roster=probe.Read(default);
            int[] programs=roster.Programs.Where(p=>p.Name.Contains("Avatar",StringComparison.OrdinalIgnoreCase)||p.Name.Contains("SkyKid",StringComparison.OrdinalIgnoreCase)).Select(p=>p.Index).ToArray();
            observer=new(target);observer.Install(programs);
            int seconds=motion?90:8;
            Save("ready.json",new{ObserveOnly=true,RenderChanged=false,TimeoutSeconds=seconds,SampleBudget=256,Motion=motion});
            CameraSubjectUniformObservation.Sample[] samples=Array.Empty<CameraSubjectUniformObservation.Sample>();
            object Serialize(CameraSubjectUniformObservation.Sample s)=>new{s.Frame,s.Program,
                Name=roster.Programs.First(p=>p.Index==s.Program).Name,Group=s.Group.ToString("X"),s.Signature,
                Data=Convert.ToHexString(s.ResourceGroup),Constants=Convert.ToHexString(s.Constants)};
            var windows=new List<object>();
            for(int i=0;i<seconds*5&&!process.HasExited;i++){
                Thread.Sleep(200);samples=observer.Read();
                if(motion&&i%10==9&&samples.Length!=0){
                    windows.Add(new{Window=windows.Count,roster.Frame,roster.Players,Samples=samples.Select(Serialize).ToArray()});
                    Save("motion-progress.json",new{Windows=windows.Count,ElapsedSeconds=(i+1)/5,LastFrame=roster.Frame});
                    observer.NextBatch();roster=probe.Read(default);
                }
                if(motion&&File.Exists(Path.Combine(folder,"stop.request")))break;
            }
            observer.Dispose();observer=null;
            Save("uniforms.json",new{Restored=true,MaskValidated=false,Players=roster.Players,
                Samples=samples.Select(Serialize)});
            if(motion)Save("motion.json",new{Restored=true,MaskValidated=false,Windows=windows});
            Console.WriteLine($"Observed {samples.Length} distinct avatar resource groups; native call restored.");return 0;
        }catch(Exception ex){Save("error.json",new{Error=ex.ToString()});return 1;}
        finally{
            if(observer!=null)while(true){try{observer.Dispose();Save("restored.json",new{Restored=true});break;}
                catch(Exception ex){Save("restore-error.json",new{Error=ex.ToString()});Thread.Sleep(500);}}
            if(acquired)lease.ReleaseMutex();lease?.Dispose();
        }
    }
    internal static int ObserveBindings(int pid,string folder)
    {
        Directory.CreateDirectory(folder);
        void Save(string name,object value)=>File.WriteAllText(Path.Combine(folder,name),JsonSerializer.Serialize(value,new JsonSerializerOptions{WriteIndented=true}));
        Mutex lease=null;bool acquired=false;CameraSubjectObservation observer=null;
        try {
            using var process=Process.GetProcessById(pid);var target=GameProcessIdentity.Capture(process);
            if(process.ProcessName!="Sky")throw new InvalidDataException("Expected Sky process");
            lease=new(false,$@"Local\SkySaki.Camera.{pid}.{target.CreatedFileTime}");
            try{acquired=lease.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
            if(!acquired)throw new InvalidOperationException("请先正常关闭 SkyCamera。");
            using var probe=new CameraSubjectProbe(target);var roster=probe.Read(default);
            observer=new(target);observer.Install();
            Save("ready.json",new{ObserveOnly=true,ReplacesPipeline=false,TimeoutSeconds=8});
            ulong[] counts=null;
            for(int i=0;i<40&&!process.HasExited;i++){Thread.Sleep(200);counts=observer.Read();}
            observer.Dispose();observer=null;
            Save("bindings.json",new{Restored=true,MaskValidated=false,Programs=roster.Programs.Select(p=>new{p.Index,p.Name,Binds=counts?[p.Index]??0})});
            return 0;
        } catch(Exception ex){Save("error.json",new{Error=ex.ToString()});return 1;}
        finally {
            if(observer!=null)while(true){try{observer.Dispose();Save("restored.json",new{Restored=true});break;}
                catch(Exception ex){Save("restore-error.json",new{Error=ex.ToString()});Thread.Sleep(500);}}
            if(acquired)lease.ReleaseMutex();lease?.Dispose();
        }
    }
    // Explicit command only; regression never opens a live process.
    internal static int Run(int pid, string folder)
    {
        Directory.CreateDirectory(folder);
        void Save(string name, object value) => File.WriteAllText(Path.Combine(folder, name),
            JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
        try {
            using var process = Process.GetProcessById(pid);
            if (process.ProcessName != "Sky") throw new InvalidDataException("Expected Sky process");
            var target = GameProcessIdentity.Capture(process);
            using var probe = new CameraSubjectProbe(target);
            Save("interfaces.json", CameraSubjectProbe.InspectAssets(target.ImagePath));
            var samples = new List<CameraSubjectProbe.Snapshot>();
            for (int i = 0; i < 10 && !process.HasExited; i++) {
                samples.Add(probe.Read(default)); Thread.Sleep(200);
            }
            Save("observation.json", new { ReadOnly = true, RenderChanged = false, MaskValidated = false, Samples = samples });
            Console.WriteLine($"Read-only subject experiment: {samples.Count} samples; no game changes."); return 0;
        } catch (Exception ex) { Save("error.json", new { Error = ex.ToString(), RenderChanged = false }); Console.Error.WriteLine(ex); return 1; }
    }
}
