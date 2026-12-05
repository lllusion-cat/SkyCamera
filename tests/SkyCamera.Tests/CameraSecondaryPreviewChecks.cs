using System.IO;
using System.Numerics;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static class CameraSecondaryPreviewChecks
{
    private sealed class Source : ICameraSecondarySource
    {
        public long ScopeAddress => 123456;
        public long RotationPhaseAddress => 234567;
        internal int Installs, Arms, Pauses;
        internal double RenderMilliseconds = 20;
        internal bool Complete, BusyPause, FailDispose, Disposed, BusyNative, Ready = true, Restore = true, Readback = true;
        public void Install() => Installs++;
        public bool ArmShot(CameraShot shot) { if (!Ready) return false; Arms++; Complete = false; return true; }
        public bool Pause() { Pauses++; return !BusyPause; }
        public byte[] Snapshot() { var h = new byte[256]; BitConverter.GetBytes(Complete ? 3 : 1).CopyTo(h, 76); BitConverter.GetBytes(BusyNative ? 1 : 0).CopyTo(h, 152); return h; }
        public double CaptureCostMilliseconds() => RenderMilliseconds;
        public byte[] PoseSnapshot()
        {
            var p = new byte[448]; BitConverter.GetBytes(Restore ? 2 : 1).CopyTo(p, 72); return p;
        }
        public byte[] Pixels() => Readback ? new byte[640 * 360 * 4] : null;
        public void Dispose() { if (FailDispose) throw new IOException("busy"); Disposed = true; }
    }
    internal static CameraShot Shot(string name = "副机位") => new(Guid.NewGuid(), name, "DuskStart",
        new(10, 20, 30, 0, 0, 1, 0, .5f, 0, .5f, .8f),
        new(false, CameraAspect.Native, CameraFilter.None, 65, CameraProfessional.Default, CameraPhotoQuality.Default));
    internal static void Run(Action<bool, string> check)
    {
        var shot = Shot(); var native = new byte[80];
        BitConverter.GetBytes(0x2df).CopyTo(native, 0); BitConverter.GetBytes(.8f).CopyTo(native, 4);
        for (int i = 0; i < 4; i++) BitConverter.GetBytes(1f).CopyTo(native, 16 + i * 20);
        byte[] pose = CameraSecondaryPose.FromShot(native, shot.Pose);
        check(BitConverter.ToSingle(pose, 16) == -1 && BitConverter.ToSingle(pose, 36) == 1 && BitConverter.ToSingle(pose, 56) == -1 && BitConverter.ToSingle(pose, 64) == 10
            && BitConverter.ToSingle(pose, 68) == 20 && BitConverter.ToSingle(pose, 72) == 30,
            "saved secondary pose maps world coordinates and native forward basis without moving the live rig");
        pose = CameraSecondaryPose.FromShot(native, shot.Pose with { Roll = MathF.PI / 2, FieldOfView = 1.2f });
        check(MathF.Abs(BitConverter.ToSingle(pose, 20) - 1) < .00001f && MathF.Abs(BitConverter.ToSingle(pose, 32) - 1) < .00001f
            && BitConverter.ToSingle(pose, 4) == 1.2f && pose.AsSpan(8, 8).SequenceEqual(native.AsSpan(8, 8)),
            "secondary target applies saved absolute roll and FOV while preserving unknown native optics");
        foreach (var direction in new[] { Vector3.UnitY, -Vector3.UnitY, Vector3.Normalize(new Vector3(1, 2, 3)) })
        {
            pose = CameraSecondaryPose.FromShot(native, shot.Pose with { ForwardX = direction.X, ForwardY = direction.Y, ForwardZ = direction.Z, Roll = .31f });
            var r = new Vector3(BitConverter.ToSingle(pose, 16), BitConverter.ToSingle(pose, 20), BitConverter.ToSingle(pose, 24));
            var u = new Vector3(BitConverter.ToSingle(pose, 32), BitConverter.ToSingle(pose, 36), BitConverter.ToSingle(pose, 40));
            check(Vector3.Distance(Vector3.Cross(r, u), -direction) < .00001f, "saved direction including vertical targets yields an orthonormal secondary basis");
        }
        byte[] rgba = new byte[640 * 360 * 4]; rgba[0] = 11; rgba[1] = 22; rgba[2] = 33;
        var bitmap = CameraPage.SecondaryBitmap(rgba); var bgra = new byte[rgba.Length]; bitmap.CopyPixels(bgra, 2560, 0);
        check(bitmap.IsFrozen && bgra[0] == 33 && bgra[1] == 22 && bgra[2] == 11 && bgra[3] == 255,
            "secondary preview converts native RGBA without swapping colors or inheriting transparent alpha");
        var identity = new GameProcessIdentity(12345, 123, "Sky", "C:/secondary/Sky.exe", "");
        var source = new Source(); long now = 1000, scope = 0;
        var preview = new CameraSecondaryPreview(identity, value => scope = value, _ => source, () => now);
        preview.Tick(null); check(source.Installs == 0, "disabled secondary preview installs no hooks or native buffers");
        preview.Tick(shot); for (int i = 0; i < 50; i++) preview.Tick(shot);
        check(source.Installs == 1 && source.Arms == 1 && scope == source.RotationPhaseAddress, "preview queues at most one native pass and publishes its rotation phase before arming");
        source.Complete = true; var update = preview.Tick(shot);
        check(update.Image?.Shot == shot && update.Image.Sequence == 1, "completed pixels publish only after exact main pose recovery");
        now += 499; preview.Tick(shot); check(source.Arms == 1, "preview retains the minimum quiet interval before another render pass");
        now++; preview.Tick(shot); check(source.Arms == 2, "paced preview explicitly rearms the same installed buffer");
        var other = Shot("另一个机位"); source.Complete = true;
        check(preview.Tick(other).Image == null, "late pixels from a former selected shot are discarded");
        preview.Tick(null); now += 2000; preview.Tick(other);
        check(source.Installs == 1 && source.Arms == 3 && source.Pauses > 0, "off/on and target changes reuse the same native allocation");
        source.BusyPause = true;
        check(preview.Tick(null).Notice.Contains("等待") && !source.Disposed, "pause waits for an entered pass instead of discarding its recovery owner");
        source.BusyPause = false; preview.Tick(null);
        source.FailDispose = true; bool rejected = false;
        try { preview.Dispose(); } catch (IOException) { rejected = true; }
        check(rejected && !source.Disposed && scope != 0, "failed secondary cleanup retains its scope and controller for retry");
        source.FailDispose = false; preview.Dispose(); check(source.Disposed && scope == 0, "successful secondary cleanup clears the main rotation scope");
        source = new Source { Ready = false }; preview = new(identity, null, _ => source, () => now);
        check(preview.Tick(shot).Notice.Contains("等待") && source.Arms == 0, "native photo/recording rejection pauses preview without queuing a hidden request");
        source.Ready = true; preview.Tick(shot); now += 10001; rejected = false;
        try { preview.Tick(shot); } catch (InvalidDataException) { rejected = true; }
        check(rejected && source.Arms == 1, "unreceived native capture times out without an unbounded retry queue");
        preview.Dispose();
        source = new Source(); preview = new(identity, null, _ => source, () => now); preview.Tick(shot);
        source.Complete = true; source.Restore = false; rejected = false;
        try { preview.Tick(shot); } catch (InvalidDataException) { rejected = true; }
        check(rejected, "unrestored main pose can never be published as a valid secondary preview"); preview.Dispose();
        source = new Source(); preview = new(identity, null, _ => source, () => now); preview.Tick(shot);
        source.BusyNative = true;
        check(preview.Tick(shot).Notice.Contains("暂停") && source.Pauses == 1, "a native recording started after queuing cancels the unentered request before timeout");
        source.BusyNative = false; preview.Tick(shot);
        check(source.Arms == 2 && source.Installs == 1, "preview resumes after recording with the same controller and no injection restart");
        preview.Dispose();
        source = new Source { RenderMilliseconds = 400 }; preview = new(identity, null, _ => source, () => now);
        preview.Tick(shot); source.Complete = true; preview.Tick(shot);
        now += 3599; preview.Tick(shot);
        check(source.Arms == 1, "slow native capture backs off for nine times its render cost instead of forcing a high FPS");
        now++; preview.Tick(shot);
        check(source.Arms == 2, "adaptive pacing resumes after leaving the game its render time budget");
        source.RenderMilliseconds = 20; source.Complete = true; preview.Tick(shot);
        now += 2879; preview.Tick(shot);
        check(source.Arms == 2, "render budget recovers gradually after a slow pass rather than immediately oscillating");
        now++; preview.Tick(shot); check(source.Arms == 3, "faster captures gradually shorten the adaptive interval");
        preview.Dispose();
        source = new Source { RenderMilliseconds = 20 }; preview = new(identity, null, _ => source, () => now);
        preview.Tick(shot); now += 3000; source.Complete = true; preview.Tick(shot);
        now += 500; preview.Tick(shot);
        check(source.Arms == 2, "a delayed host poll does not turn a fast native pass into an artificially slow render estimate");
        preview.Dispose();
        foreach (double invalid in new[] { double.NaN, double.PositiveInfinity, -1d })
        {
            source = new Source { RenderMilliseconds = invalid }; preview = new(identity, null, _ => source, () => now);
            preview.Tick(shot); now += 600; source.Complete = true; preview.Tick(shot);
            now += 5399; preview.Tick(shot);
            check(source.Arms == 1, "invalid native timing falls back to conservative host elapsed time instead of accelerating requests");
            now++; preview.Tick(shot); check(source.Arms == 2, "fallback pacing remains recoverable without restarting injection");
            preview.Dispose();
        }
    }
}
