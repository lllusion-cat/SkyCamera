using System.Runtime.InteropServices;
using System.IO;
using InfiniteEnergy.Camera;

internal static class CameraSecondaryFrameExperimentChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Invoke(long a, long b, long c, long d);
    [DllImport("kernel32.dll")] private static extern nint VirtualAlloc(nint at, nuint size, uint kind, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(nint at, nuint size, uint kind);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(nint at, nuint size, uint protection, out uint old);
    [DllImport("kernel32.dll")] private static extern bool FlushInstructionCache(nint process, nint at, nuint size);

    internal static void Run(Action<bool, string> check)
    {
        var allocations = new List<nint>();
        long Alloc(int n) { nint p = VirtualAlloc(0, (nuint)n, 0x3000, 4); if (p == 0) throw new Exception("single frame allocation"); allocations.Add(p); return p; }
        void Q(long at, long v) => Marshal.WriteInt64((nint)at, v);
        void I(long at, int v) => Marshal.WriteInt32((nint)at, v);
        int R(long at) => Marshal.ReadInt32((nint)at);
        void Put(long at, byte[] data) => Marshal.Copy(data, 0, (nint)at, data.Length);
        byte[] Read(long at, int n) { var b = new byte[n]; Marshal.Copy((nint)at, b, 0, n); return b; }
        try
        {
            long state = Alloc(4096), context = Alloc(4096), global = Alloc(4096), renderer = Alloc(0x2000),
                manager = Alloc(4096), history = Alloc(4096), playerBlock = Alloc(0xC000), backend = Alloc(0x3000), code = Alloc(12288), dimensions = Alloc(4096);
            const long contextType = 0x12340000, playerType = 0x12350000, backendType = 0x12360000;
            long player = playerBlock + 0x30;
            Q(global, context); Q(context, contextType); Q(context + 0x1C0, renderer); Q(context + 0x350, manager); Q(context + 0x330, playerBlock);
            Q(manager + 0x160, history); Q(player, playerType); Marshal.WriteByte((nint)(player + 0xB930), 1);
            Q(renderer + 0x1840, backend); I(renderer + 0x17C0, 1234);
            I(state, 1); I(state + 4, 1234); Q(state + 8, context); Q(state + 16, renderer); Q(state + 24, global);
            Q(state + 32, contextType); Q(state + 40, manager); Q(state + 48, history); Q(state + 56, player); Q(state + 64, playerType);
            Q(backend, backendType); Q(state + 432, backend); Q(state + 440, backendType);
            var pose = new byte[80];
            BitConverter.GetBytes(0x2df).CopyTo(pose, 0); BitConverter.GetBytes(.83f).CopyTo(pose, 4);
            for (int i = 0; i < 4; i++) BitConverter.GetBytes(1f).CopyTo(pose, 16 + (i * 4 + i) * 4);
            BitConverter.GetBytes(10f).CopyTo(pose, 64); BitConverter.GetBytes(20f).CopyTo(pose, 68); BitConverter.GetBytes(30f).CopyTo(pose, 72);
            byte[] target = CameraSecondaryFrameExperiment.AlternatePose(pose);
            check(BitConverter.ToSingle(target, 64) == 13f && BitConverter.ToSingle(target, 68) == 20f
                && BitConverter.ToSingle(target, 72) == 30f && Math.Abs(BitConverter.ToSingle(target, 16) - .5f) < .0001f,
                "secondary experiment creates translated and rotated real camera pose");
            check(target.AsSpan(0, 16).SequenceEqual(pose.AsSpan(0, 16)), "secondary pose preserves flags, focus and FOV words");
            var bad = pose.ToArray(); BitConverter.GetBytes(float.NaN).CopyTo(bad, 64);
            bool rejects = false; try { CameraSecondaryFrameExperiment.AlternatePose(bad); } catch (InvalidDataException) { rejects = true; }
            check(rejects, "secondary pose rejects invalid transforms before installation");
            Put(state + 160, target); Put(manager + 0x170, pose);
            Put(code + 7168, Convert.FromHexString("4889C84831D04C31C04C31C8C3"));
            var invoke = new Invoke[2];
            for (int slot = 0; slot < 2; slot++)
            {
                byte[] thunk = CameraSecondaryFrameExperiment.Build(state, slot, code + 7168, state + 480, nativeSamples: 8);
                check(thunk.Length < 1536, "single frame thunk fits code slot " + slot); Put(code + slot * 2048, thunk);
                // Set the native screenshot function's saved history-recovery
                // register while preserving the caller's nonvolatile R12.
                var wrapper = new List<byte>(Convert.FromHexString("5541544883EC2848BD"));
                wrapper.AddRange(BitConverter.GetBytes(dimensions)); wrapper.AddRange(Convert.FromHexString("41B40148B8"));
                wrapper.AddRange(BitConverter.GetBytes(code + slot * 2048)); wrapper.AddRange(Convert.FromHexString("FFD04883C428415C5DC3"));
                Put(code + 4096 + slot * 64, wrapper.ToArray());
                invoke[slot] = Marshal.GetDelegateForFunctionPointer<Invoke>((nint)(code + 4096 + slot * 64));
            }
            I(state + 480, 1);
            byte[] dims = CameraSecondaryFrameExperiment.BuildDimensions(state, code + 7168, state + 480);
            check(dims.Length < 1024, "low resolution dimensions thunk fits remaining code slot"); Put(code + 8192, dims);
            var dimensionWrapper = new List<byte>(Convert.FromHexString("555641544883EC204C89C54889CE41B40148B8"));
            dimensionWrapper.AddRange(BitConverter.GetBytes(code + 8192));
            dimensionWrapper.AddRange(Convert.FromHexString("FFD04883C420415C5E5DC3")); Put(code + 10240, dimensionWrapper.ToArray());
            var setDimensions = Marshal.GetDelegateForFunctionPointer<Invoke>((nint)(code + 10240));
            if (!VirtualProtect((nint)code, 12288, 0x20, out _) || !FlushInstructionCache(-1, (nint)code, 12288)) throw new Exception("single frame protection");
            long Call(int slot, long? a = null, long? b = null) => invoke[slot](a ?? manager, b ?? renderer, 123, 456);
            void Reset() { I(state, 1); I(state + 72, 0); Put(manager + 0x170, pose); }
            check(Call(0) == (manager ^ renderer ^ 123 ^ 456), "single frame admission preserves all original native call arguments and return");
            check(R(state + 72) == 1 && R(state + 76) == 0 && Read(state + 80, 80).SequenceEqual(pose)
                && Read(manager + 0x170, 80).SequenceEqual(target), "single frame saves exact main pose before alternate composition");
            check(R(dimensions + 0x218) == 8, "automatic monitor limits only its private accumulation to eight renders");
            Call(0);
            check(Read(state + 80, 80).SequenceEqual(pose), "reentrant or second screenshot cannot overwrite saved main pose");
            // Mandatory restore must outlive all admission conditions.
            I(state, 0); I(renderer + 0x17C0, 0); Q(global, context + 8); Q(context + 0x330, 0);
            check(Call(1) == (manager ^ renderer ^ 123 ^ 456), "single frame recovery preserves native compose call and return");
            check(R(state + 72) == 2 && R(state + 76) == 0 && Read(manager + 0x170, 80).SequenceEqual(pose)
                && Read(state + 320, 80).SequenceEqual(pose) && Read(state + 240, 80).SequenceEqual(target),
                "single frame restores original owner even when disabled, expired or actor/context changes");
            Q(global, context); Q(context + 0x330, playerBlock); I(renderer + 0x17C0, 1234);
            Put(manager + 0x170, target); Call(1);
            check(Read(manager + 0x170, 80).SequenceEqual(target), "completed recovery does not overwrite subsequent camera updates");
            void Reject(string name, Action change, Action restore)
            { Reset(); change(); Call(0); check(R(state + 72) == 0 && R(state + 76) == 0 && Read(manager + 0x170, 80).SequenceEqual(pose), name); restore(); }
            Reject("single frame disabled admission is inert", () => I(state, 0), () => I(state, 1));
            Reject("automatic pose scope never changes an ordinary user photo", () => I(state + 480, 0), () => I(state + 480, 1));
            Reject("single frame rejects changed context", () => Q(global, 0), () => Q(global, context));
            Reject("single frame rejects changed manager", () => Q(context + 0x350, manager + 8), () => Q(context + 0x350, manager));
            Reject("single frame rejects changed renderer", () => Q(context + 0x1C0, renderer + 8), () => Q(context + 0x1C0, renderer));
            Reject("single frame rejects changed history", () => Q(manager + 0x160, 0), () => Q(manager + 0x160, history));
            Reject("single frame rejects stale heartbeat", () => I(renderer + 0x17C0, 7235), () => I(renderer + 0x17C0, 1234));
            Reject("single frame rejects reset frame clock", () => I(renderer + 0x17C0, 0), () => I(renderer + 0x17C0, 1234));
            Reject("single frame rejects panorama or async screenshot state", () => I(renderer + 0x17AC, 2), () => I(renderer + 0x17AC, 0));
            Reject("single frame refuses an acquired window frame", () => Marshal.WriteByte((nint)(backend + 0x219A), 1), () => Marshal.WriteByte((nint)(backend + 0x219A), 0));
            Reject("single frame refuses replacement backend", () => Q(renderer + 0x1840, backend + 8), () => Q(renderer + 0x1840, backend));
            Reset(); Call(0, manager + 8); Call(0, manager, renderer + 8);
            check(R(state + 72) == 0, "single frame rejects foreign screenshot call arguments");
            Call(0); Call(1, manager + 8);
            check(R(state + 72) == 1 && Read(manager + 0x170, 80).SequenceEqual(target), "mandatory recovery never writes a replacement manager");
            Call(1); check(R(state + 72) == 2, "owner can complete recovery after a foreign call was skipped");
            Reset(); I(dimensions, 1920); I(dimensions + 4, 1009);
            check(setDimensions(renderer, 123, dimensions, 456) == (backend ^ 123 ^ dimensions ^ 456), "dimensions replay original backend load with remaining native arguments intact");
            check(R(dimensions) == 640 && R(dimensions + 4) == 360 && R(state + 416) == 1
                && R(state + 424) == 1920 && R(state + 428) == 1009 && R(state + 76) == 0,
                "low resolution changes only native screenshot local dimensions and records original size");
            check(Read(manager + 0x170, 80).SequenceEqual(pose), "low resolution setup never changes camera before native allocation");
            Reset(); I(state + 420, 1); I(state + 416, 0); Call(0);
            check(R(state + 72) == 0, "requested low resolution pose requires successful dimension admission");
            I(state + 416, 1); Call(0); Call(1);
            check(R(state + 72) == 2, "admitted low resolution completes mandatory pose recovery");
            void RejectDimensions(string name, Action change, Action restore)
            {
                Reset(); I(dimensions, 1920); I(dimensions + 4, 1009); I(state + 416, 0); change();
                setDimensions(renderer, 123, dimensions, 456);
                check(R(dimensions) == 1920 && R(dimensions + 4) == 1009 && R(state + 416) == 0 && R(state + 76) == 0, name); restore();
            }
            RejectDimensions("low resolution rejects async recording path", () => Marshal.WriteByte((nint)(renderer + 0x10F4), 1), () => Marshal.WriteByte((nint)(renderer + 0x10F4), 0));
            RejectDimensions("low resolution rejects existing crop request", () => Q(renderer + 0x1780, 1), () => Q(renderer + 0x1780, 0));
            RejectDimensions("low resolution rejects changed history object", () => Q(manager + 0x160, 0), () => Q(manager + 0x160, history));
            RejectDimensions("low resolution rejects replacement backend", () => Q(renderer + 0x1840, backend + 8), () => Q(renderer + 0x1840, backend));
            RejectDimensions("low resolution refuses acquired swapchain frame", () => Marshal.WriteByte((nint)(backend + 0x219A), 1), () => Marshal.WriteByte((nint)(backend + 0x219A), 0));
            RejectDimensions("low resolution disable preserves native local dimensions", () => I(state, 0), () => I(state, 1));
            RejectDimensions("automatic dimensions scope preserves ordinary user photo resolution", () => I(state + 480, 0), () => I(state + 480, 1));
        }
        finally { foreach (nint p in allocations) VirtualFree(p, 0, 0x8000); }
    }
}
