using System;
using System.Collections.Generic;

namespace InfiniteEnergy.Camera;

// Runs before the native screenshot waits/rebuilds its render targets. Only
// stack-local photo dimensions change; native code owns allocation and recovery.
internal static class CameraPhotoResolutionCode
{
    internal const int Site = 0x183F8DC;
    internal static readonly byte[] Original = Convert.FromHexString("488B01FF9030010000");
    internal static byte[] Build(long state, long global, long contextType, long playerType, long backendType, long continuation)
    {
        var b = new List<byte>(); var exits = new List<int>();
        void H(string s) => b.AddRange(Convert.FromHexString(s));
        void D(int v) => b.AddRange(BitConverter.GetBytes(v));
        void Q(long v) => b.AddRange(BitConverter.GetBytes(v));
        void Reject(string s) { H(s); exits.Add(b.Count); D(0); }
        H("9C505152415041514152415349BB"); Q(state);
        H("F041FF8390000000"); // track entered stubs before reading admission
        H("493B7310"); Reject("0F85");
        H("49837B2000"); Reject("0F84"); // frozen local shutter, not monitor/recording
        H("41837B6401"); Reject("0F85");
        H("458B536C41C7436C00000000"); // consume this photo's scale exactly once
        H("4181FA96000000"); H("0F84"); int scaleOk = b.Count; D(0);
        H("4181FAC8000000"); Reject("0F85");
        BitConverter.GetBytes(b.Count - scaleOk - 4).CopyToRange(b, scaleOk);
        H("48B8"); Q(global); H("488B00493B4308"); Reject("0F85"); H("4885C0"); Reject("0F84");
        H("48BA"); Q(contextType); H("483910"); Reject("0F85");
        H("4839B0C0010000"); Reject("0F85");
        H("8B96C0170000412B535083FA78"); Reject("0F87");
        H("488B90300300004885D2"); Reject("0F84"); H("4883C230493B5340"); Reject("0F85");
        H("49B8"); Q(playerType); H("4C3902"); Reject("0F85"); H("80BA30B9000001"); Reject("0F85");
        H("488B80780800004885C0"); Reject("0F84"); H("488B40704885C0"); Reject("0F84");
        H("48395048"); Reject("0F85"); H("80786401"); Reject("0F85");
        H("80783801"); Reject("0F82"); H("80783804"); Reject("0F87");
        H("83BEAC17000000"); Reject("0F85"); H("80BEF410000000"); Reject("0F85");
        H("4883BE8017000000"); Reject("0F85"); H("4180FC01"); Reject("0F85"); // history recovery required
        H("483B8E40180000"); Reject("0F85"); H("48B8"); Q(backendType); H("483901"); Reject("0F85");
        H("80B99A21000000"); Reject("0F85");
        H("8B45008B55044189437041895374"); // source dimensions, diagnostics only
        H("41C7838400000001000000"); // size-limit fallback unless admitted
        H("83F808"); Reject("0F82"); H("3D00400000"); Reject("0F87");
        H("83FA08"); Reject("0F82"); H("81FA00400000"); Reject("0F87");
        // Unsigned 64-bit multiplication/division prevents overflow before limits.
        H("448B4500448B4D044D0FAFC24D0FAFCA"); // r8/r9 = original width/height * percent
        H("4C89C033D241BA6400000049F7F24989C04C89C833D249F7F24989C1");
        H("4981F800200000"); Reject("0F87"); H("4981F900200000"); Reject("0F87");
        H("4C89C0490FAFC1483D00000001"); Reject("0F87");
        H("4489450044894D044589437845894B7C41FF838000000041C7838400000000000000");
        int end = b.Count;
        H("F041FF8B90000000415B415A415941585A59589D");
        b.AddRange(Original); H("FF2500000000"); Q(continuation);
        foreach (int at in exits) BitConverter.GetBytes(end - at - 4).CopyToRange(b, at);
        return b.ToArray();
    }
    private static void CopyToRange(this byte[] source, List<byte> target, int at)
    { for (int i = 0; i < source.Length; i++) target[at + i] = source[i]; }
}
