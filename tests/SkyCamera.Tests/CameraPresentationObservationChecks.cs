using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraPresentationObservationChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Invoke(long a, long b, long c, long d);
    [DllImport("kernel32.dll")] private static extern nint VirtualAlloc(nint at, nuint bytes, uint type, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(nint at, nuint bytes, uint type);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(nint at, nuint bytes, uint protection, out uint old);
    [DllImport("kernel32.dll")] private static extern bool FlushInstructionCache(nint process, nint at, nuint bytes);
    internal static void Run(Action<bool, string> check)
    {
        var blocks = new List<nint>();
        long Alloc(int n) { nint p = VirtualAlloc(0, (nuint)n, 0x3000, 4); if (p == 0) throw new Exception("presentation fixture allocation"); blocks.Add(p); return p; }
        void Q(long at, long v) => Marshal.WriteInt64((nint)at, v);
        void I(long at, int v) => Marshal.WriteInt32((nint)at, v);
        long R(long at) => Marshal.ReadInt64((nint)at);
        void Put(long at, byte[] bytes) => Marshal.Copy(bytes, 0, (nint)at, bytes.Length);
        try
        {
            long state = Alloc(4096), global = Alloc(4096), context = Alloc(4096), renderer = Alloc(0x2000),
                backend = Alloc(0x3000), vtable = Alloc(4096), playerBlock = Alloc(0xC000), player = playerBlock + 0x30, code = Alloc(8192);
            const long contextType = 0x22440000, playerType = 0x22450000, queue = 0x22460000;
            Q(global, context); Q(context, contextType); Q(context + 0x1C0, renderer); Q(context + 0x330, playerBlock);
            Q(renderer + 0x1840, backend); I(renderer + 0x17C0, 1000); Q(backend, vtable); Q(backend + 0x2058, queue);
            Q(player, playerType); Marshal.WriteByte((nint)(player + 0xB930), 1);
            I(state, 1); I(state + 4, 1000); Q(state + 8, context); Q(state + 16, renderer); Q(state + 24, global);
            Q(state + 32, contextType); Q(state + 40, player); Q(state + 48, playerType); Q(state + 56, backend); Q(state + 64, vtable); Q(state + 72, queue);
            Put(code + 6144, Convert.FromHexString("4889C84831D04C31C04C31C8C3"));
            var invoke = new Invoke[4];
            for (int i = 0; i < 4; i++)
            {
                byte[] bytes = CameraPresentationObservation.Build(state, i, code + 6144, i < 2 ? state + 80 : 0);
                check(bytes.Length <= 1024, "presentation observer fits dedicated code slot " + i); Put(code + i * 1024, bytes);
                invoke[i] = Marshal.GetDelegateForFunctionPointer<Invoke>((nint)(code + i * 1024));
            }
            var wrapper = new List<byte>(Convert.FromHexString("564883EC204889CEE8"));
            wrapper.AddRange(BitConverter.GetBytes(checked((int)(code + 3072 - (code + 7168 + wrapper.Count + 4)))));
            wrapper.AddRange(Convert.FromHexString("4883C4205EC3")); Put(code + 7168, wrapper.ToArray());
            invoke[3] = Marshal.GetDelegateForFunctionPointer<Invoke>((nint)(code + 7168));
            if (!VirtualProtect((nint)code, 8192, 0x20, out _) || !FlushInstructionCache(-1, (nint)code, 8192)) throw new Exception("presentation fixture executable protection");
            long endSlot = state + 128, presentSlot = endSlot + 256;
            long Call(int slot, long arg) { long result = invoke[slot](arg, 123, 456, 789); check(result == (arg ^ 123 ^ 456 ^ 789), "presentation observer preserves original arguments/result " + slot); return result; }
            // This setting is 1 in normal game frames too; it must never be
            // misclassified as proof that a native screenshot is in progress.
            Marshal.WriteByte((nint)(renderer + 0x1084), 1); Marshal.WriteByte((nint)(backend + 0x219A), 1);
            Call(0, backend); Call(1, queue);
            check(R(endSlot + 8) == 1 && R(presentSlot + 8) == 1 && R(endSlot + 16) == 0 && R(presentSlot + 16) == 0,
                "normal renderer flags do not masquerade as screenshot scope");
            check(R(endSlot + 24) == 1 && R(presentSlot + 24) == 1, "observer counts acquired native window images");
            Call(2, renderer); check(Marshal.ReadInt32((nint)(state + 80)) == 1 && R(state + 88) == 1, "native screenshot entry opens exact call scope");
            Marshal.WriteByte((nint)(backend + 0x219A), 0); Call(0, backend);
            check(R(endSlot + 16) == 1 && R(endSlot + 32) == 0, "offscreen native submission counts without window acquisition");
            Marshal.WriteByte((nint)(backend + 0x219A), 1); Call(0, backend); Call(1, queue);
            check(R(endSlot + 16) == 2 && R(endSlot + 32) == 1 && R(presentSlot + 16) == 1 && R(presentSlot + 32) == 1,
                "actual present and eligibility remain separately observable inside screenshot scope");
            Marshal.WriteInt16((nint)(renderer + 0x1086), 0x1234); Call(3, renderer);
            check(Marshal.ReadInt32((nint)(state + 80)) == 0 && R(state + 96) == 1 && Marshal.ReadInt16((nint)(renderer + 0x1086)) == 0,
                "scope return replays original request clearing and closes scope");
            void Reject(string name, Action change, Action restore)
            {
                long before = R(endSlot + 8); change(); invoke[0](backend, 123, 456, 789); check(R(endSlot + 8) == before, name); restore();
            }
            Reject("presentation observer rejects expired heartbeat", () => I(renderer + 0x17C0, 7001), () => I(renderer + 0x17C0, 1000));
            Reject("presentation observer rejects frame reset", () => I(renderer + 0x17C0, 0), () => I(renderer + 0x17C0, 1000));
            Reject("presentation observer rejects changed context", () => Q(global, context + 8), () => Q(global, context));
            Reject("presentation observer rejects replaced renderer", () => Q(context + 0x1C0, renderer + 8), () => Q(context + 0x1C0, renderer));
            Reject("presentation observer rejects replaced backend", () => Q(renderer + 0x1840, backend + 8), () => Q(renderer + 0x1840, backend));
            Reject("presentation observer rejects changed native queue", () => Q(backend + 0x2058, queue + 8), () => Q(backend + 0x2058, queue));
            Reject("presentation observer rejects foreign actor", () => Q(context + 0x330, playerBlock + 8), () => Q(context + 0x330, playerBlock));
            long beforeWrong = R(endSlot + 8); invoke[0](backend + 8, 0, 0, 0);
            check(R(endSlot + 8) == beforeWrong, "presentation observer rejects foreign native argument");
            Q(endSlot, R(endSlot) | 1); long busy = R(endSlot); invoke[0](backend, 0, 0, 0);
            check(R(endSlot) == busy && R(endSlot + 8) == beforeWrong, "presentation observer skips contention without native wait");
            I(state, 0); invoke[2](renderer, 0, 0, 0);
            check(Marshal.ReadInt32((nint)(state + 80)) == 0 && R(state + 88) == 1, "disabled scope observer preserves native execution without arming");
        }
        finally { foreach (nint block in blocks) VirtualFree(block, 0, 0x8000); }
    }
}
