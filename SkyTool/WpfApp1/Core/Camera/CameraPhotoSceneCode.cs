using System;
using System.Collections.Generic;

namespace InfiniteEnergy.Camera;

// Native target construction has two independent sizes: scene/HDR targets and
// final output. Override only the former for the admitted local photo. The
// subsequent native window rebuild executes these original instructions again.
internal static class CameraPhotoSceneCode
{
    internal const int Site = 0x183D1A3;
    internal static readonly byte[] Original = Convert.FromHexString("C5FA10839C0B0000C5FA118628100000C5FA108BA00B0000C5FA118E2C100000");
    internal static byte[] Build(long state, long photoReturn, long continuation)
    {
        var b = new List<byte>(); var exits = new List<int>();
        void H(string s) => b.AddRange(Convert.FromHexString(s));
        void Q(long v) => b.AddRange(BitConverter.GetBytes(v));
        void Reject(string s) { H(s); exits.Add(b.Count); b.AddRange(new byte[4]); }
        b.AddRange(Original);
        H("9C505152415349BB"); Q(state);
        H("F041FF83B8000000"); // entered trampoline, retained for recovery retry
        H("48B8"); Q(photoReturn); H("48394568"); Reject("0F85");
        H("493B7310"); Reject("0F85");
        H("4183BBA400000001"); Reject("0F85"); // immutable shutter setting
        H("49837B2000"); Reject("0F84");
        H("41837B6401"); Reject("0F85");
        H("4183BB8400000000"); Reject("0F85"); // resolution limit fallback
        H("418B43783D00200000"); Reject("0F87"); H("83F808"); Reject("0F82");
        H("418B537C81FA00200000"); Reject("0F87"); H("83FA08"); Reject("0F82");
        // The caller's requested output must exactly match this frozen photo.
        H("C5FA2CCE3BC8"); Reject("0F85");
        H("C5FA2CCF3BCA"); Reject("0F85");
        H("C5FA2AC0C5F22ACA");
        H("C5FA118628100000C5FA118E2C100000418983B0000000418993B400000041FF83A8000000");
        int end = b.Count;
        H("F041FF8BB8000000415B5A59589DFF2500000000"); Q(continuation);
        foreach (int at in exits) BitConverter.GetBytes(end - at - 4).CopyTo(b, at);
        return b.ToArray();
    }
    private static void CopyTo(this byte[] source, List<byte> target, int at)
    { for (int i = 0; i < source.Length; i++) target[at + i] = source[i]; }
}
