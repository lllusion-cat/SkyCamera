using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace InfiniteEnergy.Camera;

// One bounded render-thread pass, explicitly rearmed by the preview worker.
// Reuses native screenshot targets/waits/history; not an independent renderer.
internal sealed class CameraSecondaryAutoExperiment : ICameraSecondarySource
{
    internal const int SchedulerSite = 0x18417A7, ReadbackSite = 0x183FEFA;
    internal const int Capacity = 640 * 360 * 4, HeaderBytes = 256;
    internal const int CaptureStartedTimestamp = HeaderBytes + Capacity + 128;
    internal const int CaptureCompletedTimestamp = HeaderBytes + Capacity + 136;
    internal const int DataBytes = (HeaderBytes + Capacity + 4095) & ~4095;
    internal static readonly byte[] SchedulerOriginal = Convert.FromHexString("0FB68E86100000");
    private readonly ActivityMemory memory;
    private readonly GameProcessIdentity identity;
    private CameraSecondaryFrameExperiment pose;
    private long cave, renderer;
    private readonly byte[][] patches = new byte[2][];
    private readonly List<int> installed = new();
    private bool disposed, everInstalled;
    public long ScopeAddress => cave + 4096 + 72;
    public long RotationPhaseAddress => pose == null ? 0 : pose.StateAddress + CameraSecondaryFrameExperiment.Phase;

    public bool Pause()
    {
        if (cave == 0 || memory.HasExited) return true;
        memory.Write(cave + 4096, BitConverter.GetBytes(0));
        byte[] h = Snapshot();
        if (BitConverter.ToInt32(h, 72) != 0 || BitConverter.ToInt32(h, 80) != 0) return false;
        // Disabled entries cannot admit another pass. Cancel only a request
        // which has not entered; completed poses stay in phase 2 for rearming.
        if (BitConverter.ToInt32(h, 76) == 1) memory.Write(cave + 4096 + 76, BitConverter.GetBytes(0));
        return BitConverter.ToInt32(h, 76) != 2;
    }

    public bool ArmShot(CameraShot shot)
    {
        shot.Validate();
        byte[] h = Snapshot();
        int request = BitConverter.ToInt32(h, 76);
        if (BitConverter.ToInt32(h, 72) != 0 || BitConverter.ToInt32(h, 80) != 0 || request is not (0 or 3))
            throw new InvalidOperationException("副机位取帧尚未返回");
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        long manager = memory.Pointer(actor.Context + 0x350);
        if (actor.Context != BitConverter.ToInt64(h, 8) || actor.Player != BitConverter.ToInt64(h, 56)
            || manager != BitConverter.ToInt64(h, 40) || memory.Pointer(actor.Context + 0x1C0) != renderer
            || memory.Pointer(manager + 0x160) != BitConverter.ToInt64(h, 48))
            throw new InvalidDataException("副机位场景归属已变化，请停止后重新开启");
        long map = memory.ModuleBase + 0x4867000, expected = cave + 4096 + HeaderBytes + Capacity;
        byte[] mapLine = memory.Read(map, 128);
        if (CameraShotProtocol.Map((_, _) => mapLine, memory.ModuleBase) != shot.Map)
            throw new InvalidDataException("副机位属于其他地图：" + shot.Map);
        long camera = BitConverter.ToInt64(memory.Read(memory.Pointer(actor.Context + 0x878) + 0x70, 8));
        if (camera < 0x10000 || memory.Byte(camera + 0x38) != 4 || memory.Byte(camera + 0x64) != 1
            || BitConverter.ToInt64(memory.Read(camera + 0x48, 8)) != actor.Player)
            return false;
        if (new[] { 0x1086, 0x1087, 0x1089, 0x10F4 }.Any(at => memory.Byte(renderer + at) != 0)
            || BitConverter.ToInt32(memory.Read(renderer + 0x1100, 4)) != 0) return false;
        pose.SetOwnedTarget(CameraSecondaryPose.FromShot(memory.Read(manager + 0x170, 80), shot.Pose));
        memory.Write(expected, mapLine);
        memory.Write(cave + 4096 + 144, BitConverter.GetBytes(camera));
        memory.Write(cave + 4096 + 160, BitConverter.GetBytes(expected).Concat(BitConverter.GetBytes(map)).ToArray());
        memory.Write(cave + 4096 + 176, BitConverter.GetBytes(1));
        Arm();
        return true;
    }

    internal CameraSecondaryAutoExperiment(GameProcessIdentity target)
    {
        identity = target;
        using var image = File.OpenRead(target.ImagePath);
        if (!GameImageVersions.Matches(Convert.ToHexString(SHA256.HashData(image)), CameraGameLayout.Create().ImageSha256))
            throw new InvalidDataException("自动副机位实验不支持此版本");
        memory = new ActivityMemory(target.ProcessId, target);
    }

    public void Install()
    {
        if (disposed || cave != 0) throw new InvalidOperationException("实验不可重复安装");
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        long context = actor.Context, manager = memory.Pointer(context + 0x350);
        renderer = memory.Pointer(context + 0x1C0);
        long backend = memory.Pointer(renderer + 0x1840);
        if (memory.Pointer(backend) != memory.ModuleBase + 0x24D6560
            || memory.Pointer(memory.Pointer(backend) + 0x290) != memory.ModuleBase + 0x1FCD9C0
            || memory.Pointer(memory.Pointer(backend) + 0x2D8) != memory.ModuleBase + 0x1FD16C0)
            throw new InvalidDataException("自动读回后端不匹配");
        Require(0, Original(0)); Require(1, Original(1));
        cave = memory.AllocateNear(memory.ModuleBase + SchedulerSite, DataBytes);
        byte[] state = new byte[HeaderBytes];
        void Q(int at, long value) => BitConverter.GetBytes(value).CopyTo(state, at);
        Q(8, context); Q(16, renderer); Q(24, memory.ModuleBase + 0x4728460);
        Q(32, memory.ModuleBase + 0x2437900); Q(40, manager); Q(48, memory.Pointer(manager + 0x160));
        Q(56, actor.Player); Q(64, memory.ModuleBase + 0x2495CC0);
        Q(112, backend); Q(120, memory.ModuleBase + 0x24D6560); Q(128, cave + 4096 + HeaderBytes);
        memory.Write(cave + 4096, state);
        byte[] scheduler = BuildScheduler(cave + 4096, memory.ModuleBase + SchedulerSite + 7,
            memory.ModuleBase + 0x183F7C0, memory.ResolvePerformanceCounter(),
            cave + 4096 + CaptureStartedTimestamp, cave + 4096 + CaptureCompletedTimestamp);
        byte[] readback = BuildReadback(cave + 4096, memory.ModuleBase + 0xE2D70);
        if (scheduler.Length > 2048 || readback.Length > 2048) throw new InvalidDataException("自动实验代码过长");
        memory.Write(cave, scheduler); memory.Write(cave + 2048, readback); memory.MakeExecutable(cave, 4096);
        patches[0] = CameraAspectHookCode.Jump(memory.ModuleBase + SchedulerSite, cave, 7);
        patches[1] = CameraSecondaryObservation.Call(memory.ModuleBase + ReadbackSite, cave + 2048);
        // An owned pass must never reach photo encoding, even if validation fails.
        installed.Add(1); everInstalled = true; memory.Patch(memory.ModuleBase + ReadbackSite, Original(1), patches[1]);
        pose = new CameraSecondaryFrameExperiment(identity); pose.Install(true, ScopeAddress, nativeSamples: 8);
        memory.Write(cave + 4096 + 184, BitConverter.GetBytes(pose.StateAddress));
        installed.Add(0); memory.Patch(memory.ModuleBase + SchedulerSite, Original(0), patches[0]);
    }

    internal void Arm()
    {
        if (disposed || installed.Count != 2) throw new InvalidOperationException("实验未就绪");
        byte[] h = Snapshot();
        int request = BitConverter.ToInt32(h, 76);
        if (BitConverter.ToInt32(h, 72) != 0 || BitConverter.ToInt32(h, 80) != 0 || (request != 0 && request != 3))
            throw new InvalidOperationException("自动副机位仍在途，不覆盖像素缓冲");
        if (request == 3) pose.PrepareNextOwnedPass();
        // The host must finish consuming the previous immutable publication
        // before explicitly arming another pass. Native code never loops.
        memory.Write(cave + 4096 + 84, new byte[16]);
        memory.Write(cave + 4096 + CaptureStartedTimestamp, new byte[16]);
        memory.Write(cave + 4100, memory.Read(renderer + 0x17C0, 4));
        memory.Write(cave + 4096, BitConverter.GetBytes(1));
        memory.Write(cave + 4096 + 76, BitConverter.GetBytes(1));
    }

    public byte[] Snapshot()
    {
        foreach (int slot in installed) Require(slot, patches[slot]);
        memory.Write(cave + 4100, memory.Read(renderer + 0x17C0, 4));
        byte[] result = memory.Read(cave + 4096, HeaderBytes);
        // Host-only readiness metadata. Native +152 is deliberately unused.
        // A queued pass must be cancelled while recording/photo UI is busy,
        // rather than timing out and requiring an injection restart.
        bool busy = new[] { 0x1086, 0x1087, 0x1089, 0x10F4 }.Any(at => memory.Byte(renderer + at) != 0)
            || BitConverter.ToInt32(memory.Read(renderer + 0x1100, 4)) != 0;
        BitConverter.GetBytes(busy ? 1 : 0).CopyTo(result, 152);
        return result;
    }
    public double CaptureCostMilliseconds()
    {
        byte[] times = memory.Read(cave + 4096 + CaptureStartedTimestamp, 16);
        long began = BitConverter.ToInt64(times, 0), ended = BitConverter.ToInt64(times, 8);
        return began > 0 && ended >= began ? (ended - (double)began) * 1000 / System.Diagnostics.Stopwatch.Frequency : double.NaN;
    }
    public byte[] PoseSnapshot() => pose.Snapshot();
    public byte[] Pixels()
    {
        var h = Snapshot();
        if (BitConverter.ToInt32(h, 84) != 2) return null;
        return memory.Read(cave + 4096 + HeaderBytes, Capacity);
    }
    private int Site(int slot) => slot == 0 ? SchedulerSite : ReadbackSite;
    private byte[] Original(int slot) => slot == 0 ? SchedulerOriginal
        : CameraSecondaryObservation.Call(memory.ModuleBase + ReadbackSite, memory.ModuleBase + 0xE2D70);
    private void Require(int slot, byte[] expected)
    {
        if (!memory.Read(memory.ModuleBase + Site(slot), expected.Length).SequenceEqual(expected))
            throw new InvalidDataException("自动副机位指令变化");
    }

    internal static byte[] BuildScheduler(long state, long continuation, long screenshot, long performanceCounter = 0,
        long startedTimestamp = 0, long completedTimestamp = 0)
    {
        var a = new Code();
        // Entry is a JMP from a call-aligned parent stack. Preserve volatile
        // registers, flags and XMM0..5 across the extra native call.
        a.H("9C505152415041514152415349BB"); a.Q(state);
        a.H("F041FF435041833B01"); a.Reject("0F85", "exit");
        a.H("41837B4C01"); a.Reject("0F85", "exit");
        a.H("493B7310"); a.Reject("0F85", "exit");
        a.H("4D3B7328"); a.Reject("0F85", "exit"); // parent's R14 manager
        a.H("498B4318488B00493B4308"); a.Reject("0F85", "exit");
        a.H("4885C0"); a.Reject("0F84", "exit");
        a.H("498B5320483910"); a.Reject("0F85", "exit");
        a.H("488B90C0010000493B5310"); a.Reject("0F85", "exit");
        a.H("8B92C0170000412B530481FA58020000"); a.Reject("0F87", "exit");
        a.H("488B9050030000493B5328"); a.Reject("0F85", "exit");
        a.H("488B9260010000493B5330"); a.Reject("0F85", "exit");
        a.H("488B90300300004883C230493B5338"); a.Reject("0F85", "exit");
        a.H("498B4340483902"); a.Reject("0F85", "exit");
        a.H("80BA30B9000001"); a.Reject("0F85", "exit");
        // Product passes pin the actual drone and the complete bounded map
        // line again on the render thread. Diagnostic one-shots leave +176=0.
        a.H("4183BBB000000000"); a.Reject("0F84", "target-ok");
        a.H("498B4308488B90780800004885D2"); a.Reject("0F84", "exit");
        a.H("488B5270493B9390000000"); a.Reject("0F85", "exit");
        a.H("80BA3800000004"); a.Reject("0F85", "exit");
        a.H("80BA6400000001"); a.Reject("0F85", "exit");
        a.H("488B5248493B5338"); a.Reject("0F85", "exit");
        a.H("498B8BA0000000498B93A800000041B880000000");
        a.Mark("map-loop");
        a.H("8A013A02"); a.Reject("0F85", "exit");
        a.H("84C0"); a.Reject("0F84", "target-ok");
        a.H("3C0A"); a.Reject("0F84", "target-ok");
        a.H("48FFC148FFC241FFC8"); a.Reject("0F85", "map-loop");
        a.Branch("exit");
        a.Mark("target-ok");
        foreach (int offset in new[] { 0x1086, 0x1087, 0x1089, 0x10F4 })
        { a.H("80BE"); a.D(offset); a.H("00"); a.Reject("0F85", "exit"); }
        foreach (int offset in new[] { 0x1100, 0x17AC })
        { a.H("83BE"); a.D(offset); a.H("00"); a.Reject("0F85", "exit"); }
        a.H("4883BE8017000000"); a.Reject("0F85", "exit");
        a.H("488B8640180000493B4370"); a.Reject("0F85", "exit");
        a.H("498B4B78483908"); a.Reject("0F85", "exit");
        a.H("80B89A21000000"); a.Reject("0F85", "exit");
        a.H("B801000000BA02000000F0410FB1534C"); a.Reject("0F85", "exit");
        a.H("65488B0425480000004989838800000041C7434801000000");
        a.H("0FB6868C10000041894364C6868C10000001");
        a.H("4881ECE0000000");
        for (int i = 0; i < 6; i++) { a.H("F30F7F"); a.H((0x84 + i * 8).ToString("X2") + "24"); a.D(0x60 + i * 16); }
        if (performanceCounter != 0 && startedTimestamp != 0)
        {
            a.H("48B9"); a.Q(startedTimestamp); a.H("48B8"); a.Q(performanceCounter); a.H("FFD0");
            // QueryPerformanceCounter may overwrite every volatile register.
            a.H("49BB"); a.Q(state);
        }
        // Five to eight: private callback=null, normal capture, flags=2,
        // private zero crop. No native shutter/UI request fields are set.
        a.H("48C74424200000000048C74424280000000048C744243002000000");
        a.H("498D83C00000004889442438488BCE488BD74D8BC64533C948B8"); a.Q(screenshot); a.H("FFD0");
        if (performanceCounter != 0 && completedTimestamp != 0)
        {
            a.H("48B9"); a.Q(completedTimestamp); a.H("48B8"); a.Q(performanceCounter); a.H("FFD0");
        }
        for (int i = 0; i < 6; i++) { a.H("F30F6F"); a.H((0x84 + i * 8).ToString("X2") + "24"); a.D(0x60 + i * 16); }
        a.H("4881C4E000000049BB"); a.Q(state);
        a.H("418B436488868C10000041C743480000000041C7434C03000000");
        a.Mark("exit"); a.H("F041FF4B50415B415A415941585A59589D");
        a.H("0FB68E86100000FF2500000000"); a.Q(continuation);
        return a.Finish();
    }

    internal static byte[] BuildReadback(long state, long original)
    {
        var a = new Code();
        a.H("9C505152415041514152415349BB"); a.Q(state);
        a.H("41837B4801"); a.Reject("0F85", "native");
        a.H("493B7310"); a.Reject("0F85", "native");
        a.H("65488B042548000000493B8388000000"); a.Reject("0F85", "native");
        // From here every exit suppresses the photo job. Owner recovery does
        // not depend on host enable/heartbeat or successful pixel readback.
        a.H("4883EC2841C7435801000000");
        a.H("41837B5400"); a.Reject("0F85", "drop");
        a.H("81BC24A000000080020000"); a.Reject("0F85", "drop");
        a.H("81BC24A800000068010000"); a.Reject("0F85", "drop");
        a.H("80BC24B000000008"); a.Reject("0F85", "drop"); // verified RGBA8 only
        a.H("41817D2C00100E00"); a.Reject("0F82", "drop"); // actual wrapper allocation >= 921600
        a.H("498B4B70488B01493B4378"); a.Reject("0F85", "drop");
        a.H("4883B9A821000000"); a.Reject("0F84", "drop");
        a.H("8B9424E000000083FAFF"); a.Reject("0F84", "texture");
        // Native staging path: validate pool entry, allocation, capacity and
        // bit before calling virtual +288 with wait=false.
        a.H("3B91B00F0000"); a.Reject("0F83", "drop");
        a.H("488B81C00F00004885C0"); a.Reject("0F84", "drop");
        a.H("4189D041C1E805428B04800FA3D0"); a.Reject("0F83", "drop");
        a.H("488B81B80F00004885C0"); a.Reject("0F84", "drop");
        a.H("446BC2384A8B4400084885C0"); a.Reject("0F84", "drop");
        a.H("4881B83000000000100E00"); a.Reject("0F82", "drop");
        a.H("4D8B838000000041B900100E00C644242000488B01488B8090020000"); a.Branch("call");
        a.Mark("texture");
        a.H("8B9424980000003B9120100000"); a.Reject("0F83", "drop");
        a.H("488B81301000004885C0"); a.Reject("0F84", "drop");
        a.H("4189D041C1E805428B04800FA3D0"); a.Reject("0F83", "drop");
        a.H("488B81281000004885C0"); a.Reject("0F84", "drop");
        a.H("4469C2B80000004C01C0");
        foreach (var p in new[] { (0x64, 640), (0x68, 360), (0x6C, 1), (0x7C, 1) })
        { a.H("81B8"); a.D(p.Item1); a.D(p.Item2); a.Reject("0F85", "drop"); }
        a.H("80B8B000000008"); a.Reject("0F85", "drop");
        a.H("F680B200000001"); a.Reject("0F84", "drop");
        a.H("488B004885C0"); a.Reject("0F84", "drop");
        a.H("4881B83000000000100E00"); a.Reject("0F82", "drop");
        a.H("4D8B838000000041B9000A0000C644242000488B01488B80D8020000");
        a.Mark("call");
        a.H("41C7435401000000FFD049BB"); a.Q(state);
        a.H("41C7435C8002000041C743606801000041C743580000000041C7435402000000");
        a.Mark("drop"); a.H("4883C428415B415A415941585A59589DC3");
        a.Mark("native"); a.H("415B415A415941585A59589DFF2500000000"); a.Q(original);
        return a.Finish();
    }

    private sealed class Code
    {
        private readonly List<byte> bytes = new();
        private readonly Dictionary<string, int> labels = new();
        private readonly List<(int Offset, string Label)> branches = new();
        internal void H(string hex) => bytes.AddRange(Convert.FromHexString(hex));
        internal void Q(long v) => bytes.AddRange(BitConverter.GetBytes(v));
        internal void D(int v) => bytes.AddRange(BitConverter.GetBytes(v));
        internal void Mark(string label) => labels.Add(label, bytes.Count);
        internal void Reject(string op, string label) { H(op); branches.Add((bytes.Count, label)); D(0); }
        internal void Branch(string label) => Reject("E9", label);
        internal byte[] Finish()
        {
            foreach (var p in branches)
            { byte[] delta = BitConverter.GetBytes(labels[p.Label] - p.Offset - 4); for (int j = 0; j < 4; j++) bytes[p.Offset + j] = delta[j]; }
            return bytes.ToArray();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        if (!memory.HasExited)
        {
            if (cave != 0)
            {
                memory.Write(cave + 4096, BitConverter.GetBytes(0));
                byte[] h = memory.Read(cave + 4096, HeaderBytes);
                if (BitConverter.ToInt32(h, 72) != 0 || BitConverter.ToInt32(h, 80) != 0)
                    throw new InvalidOperationException("等待自动副机位返回，保留读回、机位恢复和占用锁");
            }
            // Stop future scheduler entries first. Retain all entered caves.
            Restore(0); pose?.Dispose(); pose = null; Restore(1);
            if (cave != 0 && !everInstalled) memory.FreeUninstalled(cave);
        }
        else { pose?.Dispose(); pose = null; }
        disposed = true; memory.Dispose();
    }
    private void Restore(int slot)
    {
        if (!installed.Contains(slot)) return;
        if (!memory.Read(memory.ModuleBase + Site(slot), Original(slot).Length).SequenceEqual(Original(slot)))
            memory.Patch(memory.ModuleBase + Site(slot), patches[slot], Original(slot));
        installed.Remove(slot);
    }
}
