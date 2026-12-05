using System.IO;
using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraSecondaryAutoExperimentChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Invoke(long a, long b, long c, long d);
    [DllImport("kernel32.dll")] private static extern nint VirtualAlloc(nint at, nuint size, uint kind, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(nint at, nuint size, uint kind);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(nint at, nuint size, uint protection, out uint old);
    [DllImport("kernel32.dll")] private static extern bool FlushInstructionCache(nint process, nint at, nuint size);
    internal static void Run(Action<bool, string> check)
    {
        var allocations = new List<nint>();
        long Alloc(int n) { nint p = VirtualAlloc(0, (nuint)n, 0x3000, 4); if (p == 0) throw new Exception("auto fixture allocation"); allocations.Add(p); return p; }
        void Q(long p, long v) => Marshal.WriteInt64((nint)p, v);
        void I(long p, int v) => Marshal.WriteInt32((nint)p, v);
        int R(long p) => Marshal.ReadInt32((nint)p);
        void B(long p, byte v) => Marshal.WriteByte((nint)p, v);
        void Put(long p, byte[] v) => Marshal.Copy(v, 0, (nint)p, v.Length);
        byte[] Read(long p, int n) { var b = new byte[n]; Marshal.Copy((nint)p, b, 0, n); return b; }
        try
        {
            check(CameraSecondaryAutoExperiment.DataBytes % 4096 == 0
                && CameraSecondaryAutoExperiment.DataBytes >= CameraSecondaryAutoExperiment.HeaderBytes + CameraSecondaryAutoExperiment.Capacity,
                "auto pixel allocation obeys page alignment and contains the complete frame header");
            long state = Alloc(4096), code = Alloc(16384), context = Alloc(4096), global = Alloc(4096),
                renderer = Alloc(0x60000), manager = Alloc(4096), history = Alloc(4096), playerBlock = Alloc(0xC000),
                backend = Alloc(0x3000), vtable = Alloc(4096), wrapper = Alloc(4096), buffers = Alloc(4096),
                textures = Alloc(4096), bits = Alloc(4096), allocation = Alloc(4096), pixels = Alloc(CameraSecondaryAutoExperiment.Capacity + 32);
            const long contextType = 1234, playerType = 5678, marker = 0x456789;
            Q(global, context); Q(context, contextType); Q(context + 0x1C0, renderer); Q(context + 0x350, manager);
            Q(context + 0x330, playerBlock); Q(playerBlock + 0x30, playerType); B(playerBlock + 0x30 + 0xB930, 1);
            Q(manager + 0x160, history); Q(renderer + 0x1840, backend); Q(backend, vtable); I(renderer + 0x17C0, 100);
            I(state, 1); I(state + 4, 100); Q(state + 8, context); Q(state + 16, renderer); Q(state + 24, global);
            Q(state + 32, contextType); Q(state + 40, manager); Q(state + 48, history); Q(state + 56, playerBlock + 0x30);
            Q(state + 64, playerType); Q(state + 112, backend); Q(state + 120, vtable); Q(state + 128, pixels + 16);
            I(wrapper + 0x2C, CameraSecondaryAutoExperiment.Capacity);
            Q(backend + 0x21A8, allocation); I(backend + 0xFB0, 2); Q(backend + 0xFB8, buffers); Q(backend + 0xFC0, bits);
            I(bits, 3); Q(buffers + 0x38 + 8, allocation); Q(allocation + 0x30, CameraSecondaryAutoExperiment.Capacity);
            I(backend + 0x1020, 2); Q(backend + 0x1028, textures); Q(backend + 0x1030, bits);
            long tex = textures + 0xB8;
            Q(tex, allocation); I(tex + 0x64, 640); I(tex + 0x68, 360); I(tex + 0x6C, 1); I(tex + 0x7C, 1);
            B(tex + 0xB0, 8); B(tex + 0xB2, 1);
            byte[] sentinel = Enumerable.Repeat((byte)0xCD, CameraSecondaryAutoExperiment.Capacity + 32).ToArray(); Put(pixels, sentinel);

            var fake = new List<byte>(); void H(string s) => fake.AddRange(Convert.FromHexString(s)); void V(long v) => fake.AddRange(BitConverter.GetBytes(v));
            // Fake readback records the real Win64 arguments and fills only the owned target.
            H("49BA"); V(state); H("F041FF82C800000049898AD0000000418992D80000004D8982E00000004D898AE8000000488B442428498982F0000000488BC483E00F418982F8000000");
            H("57498BF8B8556677FFB900840300FCF3AB5FC3"); Put(code + 8192, fake.ToArray());
            Q(vtable + 0x290, code + 8192); Q(vtable + 0x2D8, code + 8192);
            fake.Clear(); H("49BA"); V(state); H("F041FF82FC000000B809000000C3"); Put(code + 9216, fake.ToArray());
            byte[] readback = CameraSecondaryAutoExperiment.BuildReadback(state, code + 9216); Put(code, readback);
            check(readback.Length < 2048, "auto readback fits its bounded executable slot");
            // Wrapper forwards exact screenshot stack arguments; D chooses staging/texture.
            fake.Clear(); H("5641554881EC88000000488BF14D8BE8498BC14889442470C744242801000000C744243080020000C744243868010000C74424400800000048B8");
            V(code); H("FFD04881C488000000415D5EC3"); Put(code + 10240, fake.ToArray());
            var capture = Marshal.GetDelegateForFunctionPointer<Invoke>((nint)(code + 10240));

            // Fake screenshot captures its arguments but never invokes the game.
            fake.Clear(); H("49BA"); V(state); H("F041FF82C800000049898AD0000000498992D80000004D8982E00000004D898AE8000000488B442440498982F0000000488BC483E00F418982F8000000B801000000C3");
            Put(code + 11264, fake.ToArray());
            byte[] scheduler = CameraSecondaryAutoExperiment.BuildScheduler(state, code + 14336, code + 11264); Put(code + 2048, scheduler);
            check(scheduler.Length < 2048, "auto scheduler fits its bounded executable slot");
            fake.Clear(); H("565741564883EC20488BF1488BFA4D8BF048B8"); V(marker); H("FF2500000000"); V(code + 2048); Put(code + 12288, fake.ToArray());
            long timing = Alloc(4096);
            nint kernel = NativeLibrary.Load("kernel32.dll");
            byte[] timed = CameraSecondaryAutoExperiment.BuildScheduler(state, code + 14336, code + 11264,
                NativeLibrary.GetExport(kernel, "QueryPerformanceCounter"), timing, timing + 8);
            Put(code + 4096, timed);
            check(timed.Length < 2048 && CameraSecondaryAutoExperiment.CaptureCompletedTimestamp + 8 <= CameraSecondaryAutoExperiment.DataBytes,
                "timed scheduler fits the existing code page and allocation padding without growing the pixel pool");
            fake.Clear(); H("565741564883EC20488BF1488BFA4D8BF048B8"); V(marker); H("FF2500000000"); V(code + 4096); Put(code + 13312, fake.ToArray());
            Put(code + 14336, Convert.FromHexString("4883C420415E5F5EC3"));
            var schedule = Marshal.GetDelegateForFunctionPointer<Invoke>((nint)(code + 12288));
            var timedSchedule = Marshal.GetDelegateForFunctionPointer<Invoke>((nint)(code + 13312));
            if (!VirtualProtect((nint)code, 16384, 0x20, out _) || !FlushInstructionCache(-1, (nint)code, 16384)) throw new Exception("auto fixture protection");

            void ResetCapture()
            { I(state + 72, 1); Q(state + 136, GetCurrentThreadId()); I(state + 84, 0); I(state + 88, 0); I(state + 200, 0); I(state + 252, 0); Put(pixels, sentinel); }
            ResetCapture(); capture(renderer, 0, wrapper, 1);
            check(R(state + 84) == 2 && R(state + 88) == 0 && R(state + 200) == 1 && R(state + 252) == 0, "owned staging readback publishes once without calling photo encoder");
            check(Marshal.ReadInt64((nint)(state + 208)) == backend && R(state + 216) == 1
                && Marshal.ReadInt64((nint)(state + 224)) == pixels + 16 && R(state + 232) == CameraSecondaryAutoExperiment.Capacity
                && Marshal.ReadByte((nint)(state + 240)) == 0 && R(state + 248) == 8, "staging readback forwards valid ABI, capacity, wait=false and aligned stack");
            check(Read(pixels, 16).All(v => v == 0xCD) && Read(pixels + 16 + CameraSecondaryAutoExperiment.Capacity, 16).All(v => v == 0xCD)
                && R(pixels + 16) == unchecked((int)0xFF776655) && R(pixels + 12 + CameraSecondaryAutoExperiment.Capacity) == unchecked((int)0xFF776655),
                "owned readback fills exact pixel region and preserves both guard regions");
            capture(renderer, 0, wrapper, 1);
            check(R(state + 200) == 1 && R(state + 252) == 0, "duplicate owned capture skips readback and encoder");
            ResetCapture(); capture(renderer, 0, wrapper, -1);
            check(R(state + 84) == 2 && R(state + 200) == 1 && R(state + 232) == 2560 && R(state + 252) == 0, "owned mapped texture uses exact row pitch without encoder");
            ResetCapture(); I(state + 72, 0); check(capture(renderer, 0, wrapper, 1) == 9 && R(state + 252) == 1 && R(state + 200) == 0, "ordinary native photos keep their original save path");
            ResetCapture(); Q(state + 136, 0); capture(renderer, 0, wrapper, 1);
            check(R(state + 252) == 1 && R(state + 200) == 0, "foreign thread keeps native photo behavior");
            void Drop(string name, Action change, Action undo, long id = 1)
            { ResetCapture(); change(); capture(renderer, 0, wrapper, id); check(R(state + 84) == 0 && R(state + 88) == 1 && R(state + 200) == 0 && R(state + 252) == 0 && Read(pixels, sentinel.Length).SequenceEqual(sentinel), name); undo(); }
            Drop("undersized source wrapper drops owned pass without photo job", () => I(wrapper + 0x2C, 100), () => I(wrapper + 0x2C, CameraSecondaryAutoExperiment.Capacity));
            Drop("staging capacity guard rejects out-of-range ID", () => I(backend + 0xFB0, 1), () => I(backend + 0xFB0, 2));
            Drop("staging allocation bit guard rejects missing buffer", () => I(bits, 1), () => I(bits, 3));
            Drop("staging source allocation guard rejects short buffer", () => Q(allocation + 0x30, 1), () => Q(allocation + 0x30, CameraSecondaryAutoExperiment.Capacity));
            Drop("texture dimensions guard rejects oversized image", () => I(tex + 0x64, 1920), () => I(tex + 0x64, 640), -1);
            Drop("texture mapping guard rejects optimal image", () => B(tex + 0xB2, 0), () => B(tex + 0xB2, 1), -1);
            Drop("texture format guard rejects unsupported HDR", () => B(tex + 0xB0, 10), () => B(tex + 0xB0, 8), -1);
            Drop("texture sample guard rejects multisampling", () => I(tex + 0x7C, 4), () => I(tex + 0x7C, 1), -1);
            Drop("texture capacity guard rejects missing ID", () => I(backend + 0x1020, 1), () => I(backend + 0x1020, 2), -1);

            void ResetSchedule() { I(state + 72, 0); I(state + 76, 1); I(state + 80, 0); I(state + 200, 0); I(state, 1); B(renderer + 0x108C, 0); }
            ResetSchedule(); long answer = schedule(renderer, 0x123456, manager, 0);
            check(answer == marker && R(state + 76) == 3 && R(state + 72) == 0 && R(state + 80) == 0 && R(state + 200) == 1,
                "automatic single pass preserves parent result, completes once and leaves no active scope");
            check(Marshal.ReadInt64((nint)(state + 208)) == renderer && Marshal.ReadInt64((nint)(state + 216)) == 0x123456
                && Marshal.ReadInt64((nint)(state + 224)) == manager && Marshal.ReadInt64((nint)(state + 232)) == 0
                && Marshal.ReadInt64((nint)(state + 240)) == state + 192 && R(state + 248) == 8,
                "automatic scheduler forwards private screenshot arguments on aligned render-thread stack");
            check(Marshal.ReadByte((nint)(renderer + 0x108C)) == 0 && Marshal.ReadByte((nint)(renderer + 0x1086)) == 0,
                "automatic scheduler restores history flag and never requests native shutter UI");
            schedule(renderer, 1, manager, 0); check(R(state + 200) == 1, "one-shot request cannot become an unbounded render loop");
            void Reject(string name, Action change, Action undo)
            { ResetSchedule(); change(); schedule(renderer, 1, manager, 0); check(R(state + 200) == 0 && R(state + 80) == 0 && R(state + 72) == 0, name); undo(); }
            Reject("auto scheduler is inert when disabled", () => I(state, 0), () => I(state, 1));
            Reject("auto scheduler refuses acquired swapchain image", () => B(backend + 0x219A, 1), () => B(backend + 0x219A, 0));
            Reject("auto scheduler yields to user native shutter", () => B(renderer + 0x1086, 1), () => B(renderer + 0x1086, 0));
            Reject("auto scheduler yields to active recording", () => B(renderer + 0x10F4, 1), () => B(renderer + 0x10F4, 0));
            Reject("auto scheduler rejects changed scene owner", () => Q(global, 0), () => Q(global, context));
            Reject("auto scheduler rejects expired heartbeat", () => I(renderer + 0x17C0, 701), () => I(renderer + 0x17C0, 100));
            Reject("auto scheduler rejects replaced history", () => Q(manager + 0x160, 0), () => Q(manager + 0x160, history));
            long cameraHolder = Alloc(4096), camera = Alloc(4096), map = Alloc(4096), expectedMap = Alloc(4096);
            Q(context + 0x878, cameraHolder); Q(cameraHolder + 0x70, camera); Q(camera + 0x48, playerBlock + 0x30);
            B(camera + 0x38, 4); B(camera + 0x64, 1); Q(state + 144, camera); Q(state + 160, expectedMap); Q(state + 168, map); I(state + 176, 1);
            byte[] line = System.Text.Encoding.UTF8.GetBytes("CurrentLevel=DuskStart\n"); Put(map, line); Put(expectedMap, line);
            ResetSchedule(); schedule(renderer, 1, manager, 0);
            check(R(state + 200) == 1, "saved-shot admission accepts the exact local drone and bounded map line");
            Reject("saved-shot admission rejects leaving drone mode on the render thread", () => B(camera + 0x38, 1), () => B(camera + 0x38, 4));
            Reject("saved-shot admission rejects inactive camera", () => B(camera + 0x64, 0), () => B(camera + 0x64, 1));
            Reject("saved-shot admission rejects a replaced drone", () => Q(cameraHolder + 0x70, camera + 8), () => Q(cameraHolder + 0x70, camera));
            Reject("saved-shot admission rejects a drone belonging to another player", () => Q(camera + 0x48, 0), () => Q(camera + 0x48, playerBlock + 0x30));
            Reject("saved-shot admission rejects map handover before native rendering", () => B(map + 13, 88), () => B(map + 13, (byte)'D'));
            B(map + line.Length + 3, 99); ResetSchedule(); schedule(renderer, 1, manager, 0);
            check(R(state + 200) == 1, "map guard stops at the native line terminator and ignores unrelated trailing bytes");
            ResetSchedule(); answer = timedSchedule(renderer, 0x123456, manager, 0);
            check(answer == marker && Marshal.ReadInt64((nint)timing) > 0
                && Marshal.ReadInt64((nint)(timing + 8)) >= Marshal.ReadInt64((nint)timing)
                && Marshal.ReadInt64((nint)(state + 216)) == 0x123456
                && Marshal.ReadInt64((nint)(state + 240)) == state + 192 && R(state + 248) == 8 && R(state + 76) == 3,
                "native QPC timing preserves screenshot arguments, stack alignment, parent result and completion");
            long lastTime = Marshal.ReadInt64((nint)(timing + 8));
            ResetSchedule(); B(renderer + 0x10F4, 1); timedSchedule(renderer, 1, manager, 0);
            check(R(state + 200) == 0 && R(state + 80) == 0 && R(state + 72) == 0,
                "timed scheduler also yields to native recording");
            B(renderer + 0x10F4, 0);
            check(Marshal.ReadInt64((nint)(timing + 8)) == lastTime,
                "rejected calls cannot publish timing from a capture that did not occur");
            NativeLibrary.Free(kernel);
        }
        finally { foreach (nint p in allocations) VirtualFree(p, 0, 0x8000); }
    }
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}

