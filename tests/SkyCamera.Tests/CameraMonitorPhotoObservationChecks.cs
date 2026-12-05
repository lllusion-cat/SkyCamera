using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraMonitorPhotoObservationChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Invoke(long spec);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint VirtualAlloc(nint at, nuint bytes, uint type, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(nint at, nuint bytes, uint type);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(nint at, nuint bytes, uint protection, out uint old);
    [DllImport("kernel32.dll")] private static extern bool FlushInstructionCache(nint process, nint address, nuint size);

    internal static void Run(Action<bool, string> check)
    {
        var blocks = new List<nint>();
        long Alloc(int count) { nint p = VirtualAlloc(0, (nuint)count, 0x3000, 4); if (p == 0) throw new Exception("readback fixture allocation"); blocks.Add(p); return p; }
        void Q(long at, long v) => Marshal.WriteInt64((nint)at, v);
        void I(long at, int v) => Marshal.WriteInt32((nint)at, v);
        long R(long at) => Marshal.ReadInt64((nint)at);
        void Put(long at, byte[] v) => Marshal.Copy(v, 0, (nint)at, v.Length);
        byte[] Read(long at, int count) { byte[] v = new byte[count]; Marshal.Copy((nint)at, v, 0, count); return v; }
        try
        {
            long state = Alloc(4096), context = Alloc(4096), renderer = Alloc(0x53000), playerBlock = Alloc(0xC000),
                player = playerBlock + 0x30, global = Alloc(4096), source = Alloc(4096), destination = Alloc(4096),
                task = Alloc(4096), spec = Alloc(4096), code = Alloc(4096);
            const long contextType = 0x22340000, playerType = 0x22350000;
            Q(global, context); Q(context, contextType); Q(context + 0x1C0, renderer); Q(context + 0x330, playerBlock);
            Q(player, playerType); Marshal.WriteByte((nint)(player + 0xB930), 1); I(renderer + 0x17C0, 1234);
            I(state, 1); I(state + 4, 1234); Q(state + 8, context); Q(state + 16, renderer); Q(state + 24, global);
            Q(state + 32, contextType); Q(state + 40, player); Q(state + 48, playerType); Q(state + 56, destination + 16); I(state + 80, 2048);
            Q(spec, task); Q(spec + 8, renderer + 0x52640); Q(spec + 16, source); I(spec + 24, 16); I(spec + 28, 8); I(spec + 32, 4); I(spec + 36, 512);
            byte[] pixels = Enumerable.Range(0, 512).Select(i => (byte)(i * 13)).ToArray(); Put(source, pixels);
            Put(destination, Enumerable.Repeat((byte)0xCD, 4096).ToArray());
            byte[] thunk = CameraMonitorPhotoObservation.Build(state, code + 2048);
            check(thunk.Length < 2048, "native pixel observer fits executable region"); Put(code, thunk); Put(code + 2048, new byte[] { 0xC3 });
            var wrapper = new List<byte>(Convert.FromHexString("5356574154415641574883EC28488B01488B71084C8B7910448B71188B591C8B7920448B6124E8"));
            wrapper.AddRange(BitConverter.GetBytes(checked((int)(code - (code + 3072 + wrapper.Count + 4)))));
            wrapper.AddRange(Convert.FromHexString("4883C428415F415E415C5F5E5BC3")); Put(code + 3072, wrapper.ToArray());
            if (!VirtualProtect((nint)code, 4096, 0x20, out _) || !FlushInstructionCache(-1, (nint)code, 4096)) throw new Exception("readback fixture executable protection");
            var invoke = Marshal.GetDelegateForFunctionPointer<Invoke>((nint)(code + 3072));
            invoke(spec);
            check(R(state + 72) == 2 && Marshal.ReadInt32((nint)(state + 96)) == 512
                && Marshal.ReadInt32((nint)(state + 84)) == 16 && Marshal.ReadInt32((nint)(state + 88)) == 8 && Marshal.ReadInt32((nint)(state + 92)) == 4,
                "native pixel observer publishes completed dimensions and byte length");
            check(Read(destination + 16, 512).SequenceEqual(pixels) && Read(source, 512).SequenceEqual(pixels), "native pixel observer copies actual source without altering native pixels");
            check(Read(destination, 16).All(v => v == 0xCD) && Read(destination + 528, 16).All(v => v == 0xCD), "native pixel observer respects destination bounds");
            check(R(task + 0xA0) == source && Marshal.ReadInt32((nint)(task + 0xA8)) == 16
                && Marshal.ReadInt32((nint)(task + 0xAC)) == 8 && Marshal.ReadInt32((nint)(task + 0xB0)) == 4, "native pixel observer preserves original encoder task fields");
            Put(source, Enumerable.Repeat((byte)0xAA, 512).ToArray()); invoke(spec);
            check(Read(destination + 16, 512).SequenceEqual(pixels) && R(state + 72) == 2, "completed readback remains immutable while external consumer reads");
            void Reject(string name, Action change, Action restore)
            {
                Q(state + 72, 0); Put(destination + 16, pixels); change(); invoke(spec);
                check(R(state + 72) == 0 && Read(destination + 16, 512).SequenceEqual(pixels), name); restore();
            }
            Reject("disabled pixel observer preserves native execution", () => I(state, 0), () => I(state, 1));
            Reject("pixel observer rejects foreign context", () => Q(global, context + 8), () => Q(global, context));
            Reject("pixel observer rejects foreign capture manager", () => Q(spec + 8, renderer + 8), () => Q(spec + 8, renderer + 0x52640));
            Reject("pixel observer rejects foreign renderer", () => Q(context + 0x1C0, renderer + 8), () => Q(context + 0x1C0, renderer));
            Reject("pixel observer rejects changed actor", () => Q(context + 0x330, playerBlock + 8), () => Q(context + 0x330, playerBlock));
            Reject("pixel observer expires without heartbeat", () => I(renderer + 0x17C0, 7235), () => I(renderer + 0x17C0, 1234));
            Reject("pixel observer rejects invalid source before copy", () => Q(spec + 16, 1), () => Q(spec + 16, source));
            Reject("pixel observer rejects oversized dimensions", () => I(spec + 24, 8193), () => I(spec + 24, 16));
            Reject("pixel observer rejects unsupported channels", () => I(spec + 32, 5), () => I(spec + 32, 4));
            Reject("pixel observer rejects capacity overflow", () => I(state + 80, 511), () => I(state + 80, 2048));
            Reject("pixel observer rejects truncated native allocation", () => I(spec + 36, 511), () => I(spec + 36, 512));
            Q(state + 72, 1); invoke(spec);
            check(R(state + 72) == 1, "contended pixel observer skips without waiting");
            Q(state + 72, 0); I(spec + 32, 3); I(spec + 36, 384); invoke(spec);
            check(R(state + 72) == 2 && Marshal.ReadInt32((nint)(state + 96)) == 384
                && Read(destination + 16, 384).All(v => v == 0xAA), "pixel observer supports packed RGB frames");
        }
        finally { foreach (nint block in blocks) VirtualFree(block, 0, 0x8000); }
    }
}
