using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraSecondaryObservationChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Invoke(long a, long b, long c, long d);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint VirtualAlloc(nint at, nuint bytes, uint type, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(nint at, nuint bytes, uint type);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(nint at, nuint bytes, uint protection, out uint old);
    [DllImport("kernel32.dll")] private static extern bool FlushInstructionCache(nint process, nint address, nuint size);
    internal static void Run(Action<bool, string> check)
    {
        var blocks = new List<nint>();
        long Alloc(int bytes) { var p = VirtualAlloc(0, (nuint)bytes, 0x3000, 4); if (p == 0) throw new Exception("probe fixture allocation"); blocks.Add(p); return p; }
        void Q(long at, long value) => Marshal.WriteInt64((nint)at, value);
        void I(long at, int value) => Marshal.WriteInt32((nint)at, value);
        long R(long at) => Marshal.ReadInt64((nint)at);
        void Put(long at, byte[] bytes) => Marshal.Copy(bytes, 0, (nint)at, bytes.Length);
        byte[] Read(long at, int bytes) { var result = new byte[bytes]; Marshal.Copy((nint)at, result, 0, bytes); return result; }
        try
        {
            long state = Alloc(4096), context = Alloc(4096), renderer = Alloc(0x2000), playerBlock = Alloc(0xC000),
                player = playerBlock + 0x30, global = Alloc(4096), manager = Alloc(4096), history = Alloc(4096), view = Alloc(4096), code = Alloc(4096);
            const long contextType = 0x12340000, playerType = 0x12350000;
            var pose = Enumerable.Range(0, 80).Select(i => (byte)(i * 7)).ToArray();
            var matrices = Enumerable.Range(0, 0x360).Select(i => (byte)(i * 11)).ToArray();
            Q(context, contextType); Q(context + 0xA0, view); Q(context + 0x350, manager); Q(manager + 0x160, history); Q(context + 0x1C0, renderer); Q(context + 0x330, playerBlock);
            Q(renderer + 0x1860, view); Q(global, context); Q(player, playerType); Marshal.WriteByte((nint)(player + 0xB930), 1);
            Put(manager + 0x170, pose); Put(history, matrices); I(renderer + 0x17C0, 1234); I(renderer + 0x1028, BitConverter.SingleToInt32Bits(640f)); I(renderer + 0x102C, BitConverter.SingleToInt32Bits(360f));
            I(state, 1); I(state + 4, 1234); Q(state + 8, context); Q(state + 16, renderer); Q(state + 24, global); Q(state + 32, contextType); Q(state + 40, manager); Q(state + 48, history); Q(state + 56, view); Q(state + 64, player);
            Put(code + 3072, Convert.FromHexString("4889C84831D04C31C04C31C8C3")); // original callee returns all four original arguments XORed
            var invoke = new Invoke[3];
            for (int i = 0; i < 3; i++)
            {
                byte[] thunk = CameraSecondaryObservation.Build(state, i, code + 3072, playerType);
                check(thunk.Length <= 1024, "secondary observer fits its dedicated code slot " + i); Put(code + i * 1024, thunk);
                invoke[i] = Marshal.GetDelegateForFunctionPointer<Invoke>((nint)(code + i * 1024));
            }
            if (!VirtualProtect((nint)code, 4096, 0x20, out _) || !FlushInstructionCache(-1, (nint)code, 4096)) throw new Exception("probe fixture executable protection");
            for (int i = 0; i < 3; i++)
            {
                long a = i == 1 ? renderer : manager, b = i == 1 ? 0x112233445566L : renderer;
                check(invoke[i](a, b, 0x23456789, 0x1122334455667788) == (a ^ b ^ 0x23456789 ^ 0x1122334455667788), "secondary observer tail-calls native function with all original arguments " + i);
                long record = state + CameraSecondaryObservation.HeaderBytes + i * CameraSecondaryObservation.SlotBytes;
                check(R(record) == 2 && R(record + 8) == 1 && R(record + 16) == a && R(record + 24) == b && R(record + 32) == 0x23456789 && R(record + 40) == 0x1122334455667788,
                    "secondary observer publishes complete sequence and native arguments " + i);
                check(Read(record + 88, 80).SequenceEqual(pose) && Read(record + 168, 0x360).SequenceEqual(matrices), "secondary observer records final transform and full native matrix history " + i);
                check(Read(manager + 0x170, 80).SequenceEqual(pose) && Read(history, 0x360).SequenceEqual(matrices) && R(manager + 0x160) == history && R(renderer + 0x1860) == view,
                    "secondary observer never mutates the game's camera or history " + i);
            }
            long first = state + CameraSecondaryObservation.HeaderBytes;
            void Reject(string name, Action change, Action restore)
            {
                long before = R(first + 8); change();
                check(invoke[0](manager, renderer, 123, 456) == (manager ^ renderer ^ 123 ^ 456) && R(first + 8) == before, name); restore();
            }
            Reject("disabled observer retains exact native execution", () => I(state, 0), () => I(state, 1));
            Reject("observer rejects another world context", () => Q(global, context + 8), () => Q(global, context));
            Reject("observer rejects replaced matrix storage before dereferencing it", () => Q(manager + 0x160, 1), () => Q(manager + 0x160, history));
            Reject("observer rejects replaced camera manager", () => Q(context + 0x350, manager + 8), () => Q(context + 0x350, manager));
            Reject("observer rejects another final camera", () => Q(context + 0xA0, view + 8), () => Q(context + 0xA0, view));
            Reject("observer rejects replaced renderer", () => Q(context + 0x1C0, renderer + 8), () => Q(context + 0x1C0, renderer));
            Reject("observer rejects another actor", () => Q(context + 0x330, playerBlock + 8), () => Q(context + 0x330, playerBlock));
            Reject("observer rejects stale heartbeat", () => I(renderer + 0x17C0, 7235), () => I(renderer + 0x17C0, 1234));
            Reject("observer rejects frame clock reset", () => I(renderer + 0x17C0, 0), () => I(renderer + 0x17C0, 1234));
            Reject("contended observer slot skips without blocking native execution", () => Q(first, 3), () => Q(first, 2));
            long beforeWrongArguments = R(first + 8); invoke[0](manager + 8, renderer, 0, 0); invoke[0](manager, renderer + 8, 0, 0);
            check(R(first + 8) == beforeWrongArguments, "observer rejects foreign native call arguments");
            byte[] call = CameraSecondaryObservation.Call(0x100000, 0x101234);
            check(call[0] == 0xE8 && 0x100005L + BitConverter.ToInt32(call, 1) == 0x101234, "observer call patch preserves native return location");
        }
        finally { foreach (var block in blocks) VirtualFree(block, 0, 0x8000); }
    }
}
