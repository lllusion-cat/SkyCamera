using System;
using System.IO;

namespace InfiniteEnergy.Camera;

internal static class CameraHookCode
{
    internal const long Site = 0x19392FC;
    internal const int NativeCapacity = 36864, AllocationBytes = 8192 + NativeCapacity;
    internal static readonly byte[] Original = Convert.FromHexString("C5FA118850010000");
    // r12 = context, rsi = active camera state, rax = its camera node,
    // xmm1 = the game's freshly calculated vertical field of view, in radians.
    // Extend the wide end of the native zoom curve; preserve its telephoto end,
    // input, with optional additional time-based smoothing. Store exactly one
    // output at the native write site; never write the input zoom from a poll.
    internal static byte[] Build(long data, long contextGlobal, long contextVtable, long playerVtable, long continuation, long smoother = 0)
    {
        var c = new CandleHookCode.Builder();
        c.Hex("9C5141524153"); // Preserve flags and scratch registers; smoother saves remaining volatile state.
        c.Hex("49BB"); c.Int64(data);
        c.Hex("41FF430841833B00"); c.Jcc(0x8E, "expired");
        c.Hex("49BA"); c.Int64(contextGlobal);
        c.Hex("4D3B22"); c.Jcc(0x85, "ignored");
        c.Hex("4D3B6310"); c.Jcc(0x85, "done");
        c.Hex("49BA"); c.Int64(contextVtable);
        c.Hex("4D391424"); c.Jcc(0x85, "done");
        // This shared native store can also update an unrelated camera. Such
        // calls neither own this trajectory nor spend its renewal budget. Check
        // the active entry before interpreting another camera's mode/owner.
        c.Hex("4D8B9424780800004D85D2"); c.Jcc(0x84, "done");
        c.Hex("493B7270"); c.Jcc(0x85, "ignored");
        c.Hex("4C8B96880000004D85D2"); c.Jcc(0x84, "done");
        c.Hex("493B4210"); c.Jcc(0x85, "ignored");
        c.Hex("41FF0B"); // Expire after 120 updates of the actual local camera.
        c.Hex("4D8B9424300300004D85D2"); c.Jcc(0x84, "done");
        c.Hex("4983C2304D3B5318"); c.Jcc(0x85, "done");
        c.Hex("4C3B5648"); c.Jcc(0x85, "done");
        c.Hex("49BA"); c.Int64(playerVtable);
        c.Hex("488B4E484C3911"); c.Jcc(0x85, "done");
        c.Hex("80B930B9000001"); c.Jcc(0x85, "done");
        // Handheld and native drone share this original smoothed zoom calculation.
        // Other immersive states must not receive the wide-angle extension.
        c.Hex("807E3801"); c.Jcc(0x84, "photo");
        c.Hex("807E3804"); c.Jcc(0x85, "done");
        c.Label("photo");
        c.Hex("807E6401"); c.Jcc(0x85, "done");
        c.Hex("41FF433049894320"); // Begin output snapshot with the validated local node.
        c.Hex("8B8E3401000041894B34"); // Native smoothed zoom, including rejected inputs.
        c.Hex("660F7EC941894B28"); // Native FOV.
        c.Hex("4883EC10F30F7F0424"); // Preserve xmm0, including all lanes.
        // Positive IEEE-754 values can be range checked as integers. Reject NaN,
        // infinity and invalid zoom before extending FOV. Pose effects validate
        // their own inputs and must not lose a fixed point over a bad zoom frame.
        c.Hex("81F90000803D"); c.Jcc(0x82, "nativeFov");
        c.Hex("81F9DB0F4940"); c.Jcc(0x87, "nativeFov");
        c.Hex("8B8E3401000081F90000803F"); c.Jcc(0x87, "nativeFov");
        c.Hex("B90000803F660F6EC1F30F5C8634010000"); // xmm0 = 1 - native smoothed zoom.
        c.Hex("F3410F594304F30F58C1");
        c.Jump("effects");
        c.Label("nativeFov"); c.Hex("0F28C1"); // Keep rejected native FOV exactly as received.
        c.Label("effects");
        if (smoother != 0)
        {
            c.Hex("4983BB0802000000"); c.Jcc(0x85, "smooth"); // Optional player tracking state, including one-frame release.
            c.Hex("4183BBA003000000"); c.Jcc(0x85, "smooth"); // Route command.
            c.Hex("4183BBA403000001"); c.Jcc(0x84, "smooth"); // Playing.
            c.Hex("4183BBA403000002"); c.Jcc(0x84, "smooth"); // Paused pose.
            c.Hex("4183BB4002000000"); c.Jcc(0x85, "smooth"); // One-shot rig request.
            c.Hex("4183BB3003000000"); c.Jcc(0x85, "smooth"); // Active virtual translation.
            c.Hex("41837B3800"); c.Jcc(0x85, "smooth");
            c.Hex("4183BB8800000000"); c.Jcc(0x85, "smooth");
            c.Hex("4183BB9000000000"); c.Jcc(0x85, "smooth");
            c.Hex("4183BB800F000000"); c.Jcc(0x85, "smooth"); // Follow-only drone motion (shared + 3968).
            c.Hex("4183BB0801000000"); c.Jcc(0x85, "smooth");
            c.Hex("4183BB8801000000"); c.Jcc(0x85, "smooth");
            // One final game-thread handoff remains necessary after the last
            // optional control is switched off. Do not abandon a locked pose.
            c.Hex("4183BB9401000001"); c.Jcc(0x84, "smooth");
            c.Hex("4183BB9401000003"); c.Jcc(0x85, "unsmoothed");
            c.Label("smooth");
            // Save every volatile GPR and all YMM lanes, including the upper
            // lanes that a Win64 clock call is allowed to clear. The verified
            // original instruction already requires AVX. Align dynamically because
            // the game's mid-function stack is not a public Win64 call boundary.
            c.Hex("50515241504151415241534889E04883E4F04881EC400200004889842428020000");
            for (int register = 0; register < 16; register++) Ymm(c, register, false);
            c.Hex("4C89D94889F24C8B40300F28D848B8"); c.Int64(smoother); c.Hex("FFD0");
            c.Hex("F30F11842420020000"); // Preserve scalar result while restoring SIMD state.
            for (int register = 0; register < 16; register++) Ymm(c, register, true);
            c.Hex("F30F10842420020000488BA42428020000415B415A415941585A5958");
            c.Jump("write");
            c.Label("unsmoothed"); Reset(c,"unsmoothed");
            c.Label("write");
        }
        c.Hex("F30F118050010000F3410F11432C");
        c.Hex("F30F6F04244883C41041FF430C41FF4330");
        c.Jump("return");
        c.Label("done"); Reset(c,"done"); c.Jump("ignored");
        c.Label("expired"); Reset(c,"expired",2);
        c.Label("ignored"); c.Hex(Convert.ToHexString(Original));
        c.Label("return"); c.Hex("415B415A599DFF2500000000"); c.Int64(continuation);
        return c.Finish();
    }
    private static void Reset(CandleHookCode.Builder c,string label,int reason=1)
    {
        c.Hex("4D8B93080200004D85D2"); c.Jcc(0x84,label+"PlayerReset");
        c.Hex("41C742080200000041C7828400000000000000");
        c.Label(label+"PlayerReset");
        c.Hex("41C7436C0000000041C783BC0000000000000041C7831401000000000000");
        c.Hex("41C7833003000000000000"); // A rejected local session cannot retain a virtual offset.
        c.Hex("4183BBA403000001"); c.Jcc(0x84,label+"RouteLost");
        c.Hex("4183BBA403000002"); c.Jcc(0x84,label+"RouteLost");
        c.Hex("4183BBA003000001"); c.Jcc(0x85,label+"RouteDone");
        c.Label(label+"RouteLost");
        c.Hex("41C783A00300000000000041C783A403000004000000");
        c.Label(label+"RouteDone");
        // A target selected in an old camera session must never be silently
        // reused after a failed ownership/mode/heartbeat check.
        c.Hex("4183BB9401000001"); c.Jcc(0x84,label+"FocusLost");
        c.Hex("4183BB9401000003"); c.Jcc(0x85,label+"FocusReset");
        c.Label(label+"FocusLost");
        c.Hex("41C78300020000"); c.Bytes(BitConverter.GetBytes(reason));
        c.Hex("41C7839401000002000000"); c.Label(label+"FocusReset");
    }
    private static void Ymm(CandleHookCode.Builder c, int register, bool load)
    {
        c.Hex("C4" + (register < 8 ? "E1" : "61") + "7E" + (load ? "6F" : "7F")
            + (0x84 | ((register & 7) << 3)).ToString("X2") + "24"
            + Convert.ToHexString(BitConverter.GetBytes(32 + register * 32)));
    }
    internal static byte[] Jump(long site, long cave)
    {
        long distance = cave - site - 5;
        if (distance is < int.MinValue or > int.MaxValue) throw new InvalidDataException("相机注入目标超出范围");
        var bytes = new byte[Original.Length]; Array.Fill(bytes, (byte)0x90); bytes[0] = 0xE9;
        BitConverter.GetBytes((int)distance).CopyTo(bytes, 1); return bytes;
    }
}
