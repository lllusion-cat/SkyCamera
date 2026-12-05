using System.Diagnostics;
using System.IO;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

// Explicit developer smoke test only. Never entered by the normal test suite.
// Uses the production controller, process identity checks and account lease.
internal static class LiveAspectCheck
{
    internal static int Run(string[] args)
    {
        if (args.Length != 5 || args[0] != "--native-aspect-smoke"
            || !int.TryParse(args[1], out int pid) || pid <= 0
            || !Enum.TryParse(args[2], out CameraAspect aspect) || !Enum.IsDefined(aspect)
            || !int.TryParse(args[3], out int seconds) || seconds is < 5 or > 1800) return 2;
        string folder = Path.GetFullPath(args[4]); Directory.CreateDirectory(folder);
        void Save(string name, object value)
        {
            string path = Path.Combine(folder, name);
            string json = JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true });
            // A diagnostic reader may briefly hold the destination without
            // FileShare.Delete. That must not tear down a live camera test.
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.WriteAllText(path + ".tmp", json);
                    File.Move(path + ".tmp", path, true);
                    return;
                }
                catch (Exception ex) when (attempt < 20 && ex is IOException or UnauthorizedAccessException)
                { Thread.Sleep(25); }
            }
        }
        CameraController controller = null; LiveDroneExitTrace exitTrace = null; Mutex lease = null; bool acquired = false;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.ProcessName != "Sky") throw new InvalidDataException("Expected Sky process");
            var target = GameProcessIdentity.Capture(process); TargetProcessSelection.Bind(target);
            lease = new Mutex(false, $@"Local\SkySaki.Camera.{pid}.{target.CreatedFileTime}");
            try { acquired = lease.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new InvalidOperationException("Camera is already owned by another window");
            controller = new CameraController(target); controller.Inject(CancellationToken.None);
            if (File.Exists(Path.Combine(folder,"trace-drone"))) exitTrace = new LiveDroneExitTrace(target);
            using var memory = new ActivityMemory(pid, target);
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed.TotalSeconds < seconds && !File.Exists(Path.Combine(folder, "stop")))
            {
                int strength = 0;
                string strengthPath = Path.Combine(folder, "filter-strength.txt");
                if (File.Exists(strengthPath) && (!int.TryParse(File.ReadAllText(strengthPath), out strength) || strength is < 0 or > 100))
                    throw new InvalidDataException("Filter strength must be 0..100");
                CameraFilter filter = strength > 0 ? CameraFilter.OldMovie : CameraFilter.None;
                string filterPath = Path.Combine(folder, "filter.txt");
                if (File.Exists(filterPath) && (!Enum.TryParse(File.ReadAllText(filterPath).Trim(), out filter) || !Enum.IsDefined(filter)))
                    throw new InvalidDataException("Unknown camera filter");
                string detailPath=Path.Combine(folder,"quality-detail.txt");
                var quality=CameraPhotoQuality.Default;
                if(File.Exists(detailPath))
                {
                    if(!int.TryParse(File.ReadAllText(detailPath),out int detail) || detail is <0 or >100) throw new InvalidDataException("Photo detail must be 0..100");
                    quality=new CameraPhotoQuality{Enabled=true,Detail=detail};
                    string renderPath=Path.Combine(folder,"quality-render-percent.txt");
                    if(File.Exists(renderPath)) quality=quality with { RenderPercent=int.Parse(File.ReadAllText(renderPath)) };
                    quality=quality with { SceneResolution=File.Exists(Path.Combine(folder,"quality-scene")) };
                    CameraPhotoQuality.Validate(quality);
                }
                var professional=CameraProfessional.Default;
                var motion=CameraMotion.Default;
                string motionPath=Path.Combine(folder,"motion.json");
                if(File.Exists(motionPath))
                    motion=CameraMotion.Validate(JsonSerializer.Deserialize<CameraMotion>(File.ReadAllText(motionPath)));
                string rotationPath=Path.Combine(folder,"rotation.json");
                controller.SetRotation(File.Exists(rotationPath)
                    ? CameraRotation.Validate(JsonSerializer.Deserialize<CameraRotation>(File.ReadAllText(rotationPath))) : CameraRotation.Default);
                string curvesPath=Path.Combine(folder,"curves.json");
                if(File.Exists(curvesPath))
                {
                    using var curves=JsonDocument.Parse(File.ReadAllText(curvesPath));
                    CameraToneCurve ReadCurve(string name)
                    {
                        if(!curves.RootElement.TryGetProperty(name,out var value)) return CameraToneCurve.Identity;
                        var points=value.EnumerateArray().Select(p=>new CameraCurvePoint(p[0].GetInt32(),p[1].GetInt32())).ToArray();
                        return CameraToneCurve.FromPoints(points);
                    }
                    professional=new CameraProfessional{Enabled=true,MasterCurve=ReadCurve("Master"),RedCurve=ReadCurve("Red"),GreenCurve=ReadCurve("Green"),BlueCurve=ReadCurve("Blue")};
                    CameraProfessional.Validate(professional);
                }
                controller.SetDronePoseRepair(File.Exists(Path.Combine(folder,"pose-repair")));
                var status = controller.Update(enableDrone: File.Exists(Path.Combine(folder, "enable-drone")), aspect: aspect,
                    filter: filter, filterStrength: strength, detachDrone: File.Exists(Path.Combine(folder, "detach-drone")),professional:professional,quality:quality,motionSettings:motion);
                byte[] site = memory.Read(memory.ModuleBase + CameraAspectHookCode.RequestSite, 5);
                long cave = site[0] == 0xe9 ? memory.ModuleBase + CameraAspectHookCode.RequestSite + 5 + BitConverter.ToInt32(site, 1) : 0;
                byte[] data = cave != 0 ? memory.Read(cave + 4096, 192) : new byte[192];
                byte[] sceneSite = memory.Read(memory.ModuleBase + CameraSceneController.BindSite, 5);
                long sceneCave = sceneSite[0] == 0xe9 ? memory.ModuleBase + CameraSceneController.BindSite + 5 + BitConverter.ToInt32(sceneSite, 1) : 0;
                byte[] scene = sceneCave != 0 ? memory.Read(sceneCave + CameraSceneLayout.CodeBytes, CameraSceneLayout.StateBytes) : new byte[CameraSceneLayout.StateBytes];
                long Counter(int offset) => BitConverter.ToInt64(scene, offset);
                long context = memory.Pointer(memory.ModuleBase + 0x4728460);
                long active = BitConverter.ToInt64(memory.Read(memory.Pointer(context + 0x878) + 0x70, 8));
                byte[] detachSite = memory.Read(memory.ModuleBase + CameraDroneDetachController.Site,5);
                long detachCave = memory.ModuleBase + CameraDroneDetachController.Site + 5 + BitConverter.ToInt32(detachSite,1);
                bool detachInstalled = detachSite[0]==0xe9;
                byte[] detach = detachInstalled ? memory.Read(detachCave+4096,128) : new byte[128];
                byte[] pose = active >= 65536 ? memory.Read(active + 0x100, 48) : new byte[48];
                if (detachInstalled)
                    File.AppendAllText(Path.Combine(folder,"drone-samples.jsonl"), JsonSerializer.Serialize(new {
                        Seconds=timer.Elapsed.TotalSeconds,Camera=active.ToString("X"),
                        Mode=active>=65536?memory.Byte(active+0x38):(byte)0,Enabled=BitConverter.ToInt32(detach,0),
                        Pose=Convert.ToHexString(pose),PoseFrozen=BitConverter.ToInt64(detach,72),
                        InputSkipped=BitConverter.ToInt64(detach,88),ActionSuppressed=BitConverter.ToInt64(detach,56),
                        PublishCalls=BitConverter.ToInt64(detach,104),Published=BitConverter.ToInt64(detach,112) })+Environment.NewLine);
                Save("status.json", new { Process = target, Aspect = aspect.ToString(), Seconds = timer.Elapsed.TotalSeconds,
                    Motion=motion,Native=controller.ReadDiagnostics(),
                    DroneDetach = new {Enabled=BitConverter.ToInt32(detach,0),Calls=BitConverter.ToInt64(detach,32),Suppressed=BitConverter.ToInt64(detach,40),
                        ActionCalls=BitConverter.ToInt64(detach,48),ActionSuppressed=BitConverter.ToInt64(detach,56),
                        PoseCalls=BitConverter.ToInt64(detach,64),PoseFrozen=BitConverter.ToInt64(detach,72),
                        InputCalls=BitConverter.ToInt64(detach,80),InputSkipped=BitConverter.ToInt64(detach,88),
                        PublishCalls=BitConverter.ToInt64(detach,104),Published=BitConverter.ToInt64(detach,112),
                        Pose=Convert.ToHexString(pose)},
                    DroneExit = exitTrace?.Snapshot(),
                    Quality = new {quality.Enabled,quality.Detail,quality.RenderPercent,quality.SceneResolution,SceneApplied=BitConverter.ToInt32(data,168),
                        SceneWidth=BitConverter.ToInt32(data,176),SceneHeight=BitConverter.ToInt32(data,180),SceneInFlight=BitConverter.ToInt32(data,184),
                        CurrentSceneWidth=memory.Float(memory.Pointer(context+0x1c0)+0x1028),CurrentSceneHeight=memory.Float(memory.Pointer(context+0x1c0)+0x102c),Latched=BitConverter.ToInt32(data,100),
                        RenderSourceWidth=BitConverter.ToInt32(data,112),RenderSourceHeight=BitConverter.ToInt32(data,116),
                        RenderWidth=BitConverter.ToInt32(data,120),RenderHeight=BitConverter.ToInt32(data,124),
                        Rendered=BitConverter.ToInt32(data,128),Fallback=BitConverter.ToInt32(data,132)}, Curves=professional.HasCurves,
                    Filter = filter.ToString(), FilterStrength = strength, Status = status, SourceWidth = BitConverter.ToInt32(data, 40), SourceHeight = BitConverter.ToInt32(data, 44),
                    PhotoWidth = BitConverter.ToInt32(data, 48), PhotoHeight = BitConverter.ToInt32(data, 52),
                    Cropped = BitConverter.ToUInt32(data, 56), Requested = BitConverter.ToUInt32(data, 72),
                    Latched = BitConverter.ToInt64(data, 32), Mode = active >= 65536 ? memory.Byte(active + 0x38) : (byte)0,
                    Scene = new { Binds = Counter(64), Applied = Counter(72), Config = Counter(80),
                        Error = BitConverter.ToInt32(scene, 60), CacheCount = BitConverter.ToInt32(scene, 100),
                        Eligible = Counter(6328), Invalid = Counter(6336), ConfigMiss = Counter(6344),
                        LockMiss = Counter(6352), CacheHits = Counter(6360), CacheMiss = Counter(6368),
                        LastProgram = BitConverter.ToInt32(scene, 6380), EligibleLockMiss = Counter(6384),
                        PhotoPrograms = new[]{BitConverter.ToInt32(scene,24848),BitConverter.ToInt32(scene,24852)},
                        PhotoBinds=Counter(24864),PhotoEligible=Counter(24872),PhotoApplied=Counter(24880),
                        PhotoPending=Counter(24888),PhotoAge=Counter(24896),PhotoConfigAtBind=Counter(24904),
                        PhotoFrameAtBind=Counter(24912),PhotoClock=Counter(24920),
                        PendingPrograms=Enumerable.Range(0,1024).Where(i=>BitConverter.ToUInt32(scene,24928+4*i)>0)
                            .ToDictionary(i=>i,i=>BitConverter.ToUInt32(scene,24928+4*i)) } });
                Thread.Sleep(100);
            }
            exitTrace?.Dispose(); exitTrace=null;
            controller.Dispose(); controller = null;
            Save("complete.json", new { Restored = true }); return 0;
        }
        catch (Exception ex) { Save("error.json", new { Error = ex.ToString() }); return 1; }
        finally
        {
            exitTrace?.Dispose();
            // Restore before releasing the account lease. Retry transient capture
            // completion failures; never free the controller's executable pages.
            if (controller != null)
            {
                while (true)
                {
                    try { controller.Dispose(); Save("complete.json",new {Restored=true}); break; }
                    catch (Exception ex) { Save("restore-error.json", new { Error = ex.ToString() }); Thread.Sleep(250); }
                }
            }
            if (acquired) lease.ReleaseMutex(); lease?.Dispose();
        }
    }
}
