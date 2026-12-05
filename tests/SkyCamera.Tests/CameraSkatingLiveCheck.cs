using System.Diagnostics;
using System.IO;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraSkatingLiveCheck
{
    internal static int Run(int pid, string folder, bool observePlacement = false)
    {
        Directory.CreateDirectory(folder);
        bool SaveResult(string name, object value) {
            bool saved = CameraSkatingDiagnosticFiles.TrySave(Path.Combine(folder, name), value, attempts: 8);
            if (!saved) Console.Error.WriteLine($"Unable to publish diagnostic file: {name}");
            return saved;
        }
        Mutex lease = null; bool acquired = false;
        ActivityMemory memory = null; CameraSkatingController skating = null;
        CameraActionCancellationObservation transitions = null;
        try {
            using var process = Process.GetProcessById(pid);
            if (!process.ProcessName.Equals("Sky", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Expected Sky process.");
            var target = GameProcessIdentity.Capture(process);
            lease = new Mutex(false, $@"Local\SkySaki.Camera.{pid}.{target.CreatedFileTime}");
            try { acquired = lease.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new InvalidOperationException("请先正常关闭 SkyCamera。");
            CameraCompatibilityChecker.Check(target).RequirePassed();
            memory = new ActivityMemory(pid, target); skating = new(memory);
            // The skating controller now owns the observed completion reset.
            transitions = new(target); transitions.Install(transitionsOnly:true, observeCompletion:false, observeTask:true);
            using var log = new StreamWriter(Path.Combine(folder, "skating.jsonl"), append: true) { AutoFlush = true };
            using var events = new StreamWriter(Path.Combine(folder, "transitions.jsonl"), append: true) { AutoFlush = true };
            var until = Stopwatch.StartNew(); bool ready = false;
            double nextProgress = 0; int skippedProgress = 0;
            byte[] lastPosition = null; double lastSeconds = 0;
            while (until.Elapsed < TimeSpan.FromMinutes(15) && !process.HasExited && !File.Exists(Path.Combine(folder, "stop.request"))) {
                var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
                bool enabled = !File.Exists(Path.Combine(folder, "disable.request"));
                skating.Update(enabled, actor.Context, actor.Player);
                foreach(var row in transitions.Read()) events.WriteLine(JsonSerializer.Serialize(new { Time=DateTimeOffset.UtcNow, Sample=row }));
                long animation = memory.Pointer(actor.Player + 0x40 + (((uint)(actor.Player + 0x40) >> 9) & 0x18));
                byte[] position = memory.Read(actor.Position, 12);
                double seconds = until.Elapsed.TotalSeconds, dt = seconds - lastSeconds;
                double? measuredSpeed = lastPosition != null && dt > 0 ? Math.Sqrt(Enumerable.Range(0,3)
                    .Sum(i => Math.Pow(BitConverter.ToSingle(position,i*4)-BitConverter.ToSingle(lastPosition,i*4),2))) / dt : null;
                lastPosition = position; lastSeconds = seconds;
                object placement = null;
                if (observePlacement) {
                    // Compare collision/body height with the native model and
                    // graph root without changing any transform or bone.
                    long root = memory.Pointer(animation+0x1A38);
                    placement = new {
                        Body = Convert.ToHexString(memory.Read(actor.Position,0x200)),
                        BodyGround = Convert.ToHexString(memory.Read(actor.Position+0xC20,0x80)),
                        Animation = Convert.ToHexString(memory.Read(animation+0x80,0x100)),
                        AnimationMotion = Convert.ToHexString(memory.Read(animation+0x300,0x40)),
                        GroundResponse = Convert.ToHexString(memory.Read(animation+0x49B0,0xB0)),
                        Root = Convert.ToHexString(memory.Read(root,0x40)),
                        Anchors = Convert.ToHexString(memory.Read(animation+0x680,0x40)),
                        FootState = Convert.ToHexString(memory.Read(animation+0x1640,0x40))
                    };
                }
                log.WriteLine(JsonSerializer.Serialize(new { Time = DateTimeOffset.UtcNow, Enabled = enabled,
                    Mode = memory.Int32(animation + 0x3468), Hash = Convert.ToHexString(memory.Read(animation + 8, 8)),
                    Motion = memory.Float(animation + 0x5328), Lower = memory.Int32(animation + 0x52CC), Upper = memory.Int32(animation + 0x52D4),
                    Position = Convert.ToHexString(position), MeasuredSpeed = measuredSpeed, Placement = placement,
                    Frame = memory.Int32(memory.Pointer(actor.Context+0x1C0)+0x17C0), State = skating.ReadDiagnostics() }));
                if (!ready) {
                    if (!SaveResult("ready.json", new { ProcessId = pid, FullBody = true, NativeMovement = true, TimeoutSeconds = 900 }))
                        throw new IOException("Cannot publish experiment readiness.");
                    ready = true;
                }
                if (seconds >= nextProgress) {
                    nextProgress = seconds + .5;
                    // A reader may deny delete sharing on Windows. Progress is
                    // optional: never stop the controller or delay its heartbeat.
                    if (!CameraSkatingDiagnosticFiles.TrySave(Path.Combine(folder, "progress.json"),
                        new { Time = DateTimeOffset.UtcNow, Elapsed = seconds, Enabled = enabled,
                            skating.Active, skating.Notice, SkippedProgress = skippedProgress })) skippedProgress++;
                }
                Thread.Sleep(20);
            }
            transitions.Dispose(); transitions = null;
            skating.Restore(); skating = null;
            return SaveResult("restored.json", new { Restored = true }) ? 0 : 1;
        } catch (Exception ex) { SaveResult("error.json", new { Error = ex.ToString() }); return 1; }
        finally {
            if (transitions != null) while (true) try { transitions.Dispose(); break; }
                catch (Exception ex) { SaveResult("transition-restore-error.json", new { Error = ex.ToString() }); Thread.Sleep(500); }
            if (skating != null) {
                while (true) try { skating.Restore(); break; }
                    catch (Exception ex) { SaveResult("restore-error.json", new { Error = ex.ToString() }); Thread.Sleep(500); }
                SaveResult("restored.json", new { Restored = true });
            }
            memory?.Dispose(); if (acquired) lease.ReleaseMutex(); lease?.Dispose();
        }
    }
}

internal static class CameraSkatingDiagnosticFiles
{
    internal static bool TrySave(string path, object value, int attempts = 1)
    {
        string temp = path + ".tmp";
        string json = JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true });
        for (int attempt = 0; attempt < attempts; attempt++) {
            try {
                File.WriteAllText(temp, json);
                File.Move(temp, path, true);
                return true;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                if (attempt + 1 < attempts) Thread.Sleep(25);
            }
        }
        return false;
    }
}
