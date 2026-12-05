using System;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;

// Scoped native hover: retain the last camera pose, release character input and
// exempt only this local drone from movement/action dismissal. Never force a
// camera mode or pose back after a native transition or an explicit exit.
internal sealed class CameraDroneDetachController(ActivityMemory memory)
{
    internal const int Site = 0x19306E9, ActionSite = 0x1ACF324, Exit = 0x193CA00;
    internal const int PoseSite = 0x1937C00, InputSite = 0x1935A3D, InputEnd = 0x1935AB0;
    internal const int PublishSite = 0x1930589, SlotBytes = 768;
    internal static readonly byte[] Original = Convert.FromHexString("807838030F94C0");
    internal static readonly byte[] ActionOriginal = Convert.FromHexString("488B01FF5078");
    internal static readonly byte[] PoseOriginal = Convert.FromHexString("5541574156");
    internal static readonly byte[] InputOriginal = Convert.FromHexString("807E3804756D");
    internal static readonly byte[] PublishOriginal = Convert.FromHexString("0F940180B9C300000001");
    internal static readonly byte[] ExitWrapper = Convert.FromHexString("554889E541B0015DE9633FFFFF");
    private long _cave, _context, _player, _renderer;
    private readonly byte[][] _jumps = new byte[5][];
    private bool _installed, _everInstalled;
    private CameraDroneInputRoute _input;
    internal bool Enabled { get; private set; }

    private static CandleHookCode.Builder Start(long data, byte counter)
    {
        var c = new CandleHookCode.Builder();
        c.Hex("9C504152415349BB"); c.Int64(data);
        c.Hex("49FF43" + counter.ToString("X2") + "41833B01"); c.Jcc(0x85, "done");
        return c;
    }
    private static void Resume(CandleHookCode.Builder c, long target)
    { c.Hex("FF2500000000"); c.Int64(target); }
    private static void Pop(CandleHookCode.Builder c) => c.Hex("415B415A589D");

    internal static byte[] Build(long data, long global, long contextType, long playerType, long continuation)
    {
        var c = Start(data, 32);
        OwnerGate(c, global, contextType, playerType);
        c.Hex("4C39542410"); c.Jcc(0x85, "done"); // Original RAX must be the same active camera.
        c.Hex("49FF4328C644241001"); Pop(c); Resume(c, continuation);
        c.Label("done"); Pop(c); c.Hex(Convert.ToHexString(Original)); Resume(c, continuation);
        return c.Finish();
    }
    internal static byte[] BuildActionExit(long data, long global, long contextType, long playerType,
        long exit, long continuation)
    {
        var c = Start(data, 48);
        OwnerGate(c, global, contextType, playerType);
        c.Hex("4939CA"); c.Jcc(0x85, "done");
        c.Hex("493B5308"); c.Jcc(0x85, "done");
        c.Hex("488B014C8B507849BB"); c.Int64(exit);
        c.Hex("4D39DA"); c.Jcc(0x85, "done");
        c.Hex("49BB"); c.Int64(data); c.Hex("49FF4338"); Pop(c); Resume(c, continuation);
        c.Label("done"); Pop(c); c.Hex(Convert.ToHexString(ActionOriginal)); Resume(c, continuation);
        return c.Finish();
    }
    internal static byte[] BuildPose(long data, long global, long contextType, long playerType, long continuation)
    {
        var c = Start(data, 64);
        OwnerGate(c, global, contextType, playerType);
        c.Hex("4939CA"); c.Jcc(0x85, "done");
        c.Hex("493B5308"); c.Jcc(0x85, "done");
        c.Hex("49FF4348"); Pop(c); c.Hex("C3");
        c.Label("done"); Pop(c); c.Hex(Convert.ToHexString(PoseOriginal)); Resume(c, continuation);
        return c.Finish();
    }
    internal static byte[] BuildInput(long data, long global, long contextType, long playerType,
        long continuation, long inputEnd)
    {
        var c = Start(data, 80);
        OwnerGate(c, global, contextType, playerType);
        c.Hex("4939F2"); c.Jcc(0x85, "done"); // RSI camera, RDI context at this native site.
        c.Hex("493B7B08"); c.Jcc(0x85, "done");
        c.Hex("49FF4358"); Pop(c); Resume(c, inputEnd);
        c.Label("done"); Pop(c);
        c.Hex("807E3804"); c.Jcc(0x85, "skip"); Resume(c, continuation);
        c.Label("skip"); Resume(c, inputEnd);
        return c.Finish();
    }
    internal static byte[] BuildPublish(long data, long global, long contextType, long playerType, long continuation)
    {
        var c = Start(data, 104);
        // This hook is the producer of the release flag. It must accept its
        // previous native value of zero; consumers still require the flag set.
        OwnerGate(c, global, contextType, playerType, false);
        c.Hex("4939FA"); c.Jcc(0x85, "done"); // RDI is the current camera.
        c.Hex("493B7308"); c.Jcc(0x85, "done"); // RSI is its context.
        c.Hex("493B4B60"); c.Jcc(0x85, "done"); // Exact native destination.
        c.Hex("49FF4370"); Pop(c); c.Hex("C6010180B9C300000001"); Resume(c, continuation);
        c.Label("done"); Pop(c); c.Hex(Convert.ToHexString(PublishOriginal)); Resume(c, continuation);
        return c.Finish();
    }
    // R11=data; outputs RAX=local player, R10=active drone. Arguments and SIMD
    // state stay intact. Every caller preserves scratch registers and flags.
    private static void OwnerGate(CandleHookCode.Builder c, long global, long contextType, long playerType, bool released = true)
    {
        c.Hex("49BA"); c.Int64(global); c.Hex("4D8B124D85D2"); c.Jcc(0x84, "done");
        c.Hex("4D3B5308"); c.Jcc(0x85, "done");
        c.Hex("48B8"); c.Int64(contextType); c.Hex("493902"); c.Jcc(0x85, "done");
        c.Hex("498B82300300004885C0"); c.Jcc(0x84, "done");
        c.Hex("4883C03049394310"); c.Jcc(0x85, "done");
        c.Hex("49BA"); c.Int64(playerType); c.Hex("4C3910"); c.Jcc(0x85, "done");
        c.Hex("80B830B9000001"); c.Jcc(0x85, "done");
        c.Hex("4C8B90E80000004D3B5360"); c.Jcc(0x85, "done");
        c.Hex("4D85D2"); c.Jcc(0x84, "done");
        c.Hex("41803A01"); c.Jcc(released ? (byte)0x85 : (byte)0x87, "done");
        c.Hex("49394208"); c.Jcc(0x85, "done");
        c.Hex("4D8B53084D8B92C00100004D3B5318"); c.Jcc(0x85, "done");
        c.Hex("4D85D2"); c.Jcc(0x84, "done");
        c.Hex("458B92C0170000452B53044183FA78"); c.Jcc(0x87, "done");
        c.Hex("4D8B53084D8B92780800004D85D2"); c.Jcc(0x84, "done");
        c.Hex("4D8B52704D85D2"); c.Jcc(0x84, "done");
        c.Hex("41807A3804"); c.Jcc(0x85, "done");
        c.Hex("41807A6401"); c.Jcc(0x85, "done");
        c.Hex("49394248"); c.Jcc(0x85, "done");
    }
    internal void Update(bool enabled, long context, long player)
    {
        if (!enabled) { Disarm(); _input?.Reset(); return; }
        if (!_installed) Install();
        int[] sites = { Site, ActionSite, PoseSite, InputSite, PublishSite };
        for (int i = 0; i < sites.Length; i++) Require(memory.ModuleBase + sites[i], _jumps[i]);
        long renderer = memory.Pointer(context + 0x1C0);
        if (context != _context || player != _player || renderer != _renderer)
        {
            Disarm();
            memory.Write(_cave + 4104, BitConverter.GetBytes(context).Concat(BitConverter.GetBytes(player))
                .Concat(BitConverter.GetBytes(renderer)).ToArray());
            _context = context; _player = player; _renderer = renderer;
        }
        _input ??= new CameraDroneInputRoute(memory.Read, memory.Write, memory.ModuleBase);
        // Waiting outside drone leaves native input/pose untouched.
        if (!_input.Update(context, player)) { Disarm(); return; }
        memory.Write(_cave + 4192, BitConverter.GetBytes(_input.Route));
        memory.Write(_cave + 4100, BitConverter.GetBytes(memory.Int32(renderer + 0x17C0)));
        memory.Write(_cave + 4096, BitConverter.GetBytes(1)); Enabled = true;
    }
    private void Require(long site, byte[] bytes)
    {
        if (!memory.Read(site, bytes.Length).SequenceEqual(bytes))
            throw new InvalidDataException("无人机悬停指令校验失败");
    }
    private void Install()
    {
        long module = memory.ModuleBase;
        int[] sites = { Site, ActionSite, PoseSite, InputSite, PublishSite };
        byte[][] original = { Original, ActionOriginal, PoseOriginal, InputOriginal, PublishOriginal };
        for (int i = 0; i < sites.Length; i++) Require(module + sites[i], original[i]);
        Require(module + Exit, ExitWrapper);
        Require(module + PoseSite, Convert.FromHexString("5541574156415541545657534881ECF8020000"));
        Require(module + 0x1ACF31B, Convert.FromHexString("488B4E184885C97419488B01FF507848837E18000F94C0"));
        _cave = memory.AllocateNear(module + Site);
        memory.Write(_cave + 4096, new byte[128]);
        long data = _cave + 4096, global = module + 0x4728460, ct = module + 0x2437900, pt = module + 0x2495CC0;
        byte[][] code = { Build(data, global, ct, pt, module + Site + Original.Length),
            BuildActionExit(data, global, ct, pt, module + Exit, module + ActionSite + ActionOriginal.Length),
            BuildPose(data, global, ct, pt, module + PoseSite + PoseOriginal.Length),
            BuildInput(data, global, ct, pt, module + InputSite + InputOriginal.Length, module + InputEnd),
            BuildPublish(data, global, ct, pt, module + PublishSite + PublishOriginal.Length) };
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i].Length > SlotBytes) throw new InvalidDataException("无人机悬停代码超过预留大小");
            memory.Write(_cave + SlotBytes * i, code[i]);
            _jumps[i] = CameraAspectHookCode.Jump(module + sites[i], _cave + SlotBytes * i, original[i].Length);
        }
        memory.MakeExecutable(_cave, 4096);
        _installed = _everInstalled = true;
        for (int i = 0; i < sites.Length; i++) memory.Patch(module + sites[i], original[i], _jumps[i]);
    }
    internal void Disarm()
    {
        if (memory.HasExited) { Enabled = false; return; }
        if (_cave != 0) memory.Write(_cave + 4096, BitConverter.GetBytes(0));
        Enabled = false;
        _input?.Restore();
    }
    internal void Restore()
    {
        Disarm();
        if (memory.HasExited) return;
        if (_installed)
        {
            int[] sites = { Site, ActionSite, PoseSite, InputSite, PublishSite };
            byte[][] original = { Original, ActionOriginal, PoseOriginal, InputOriginal, PublishOriginal };
            for (int i = sites.Length - 1; i >= 0; i--)
                if (!memory.Read(memory.ModuleBase + sites[i], original[i].Length).SequenceEqual(original[i]))
                    memory.Patch(memory.ModuleBase + sites[i], _jumps[i], original[i]);
            _installed = false;
        }
        // Already-entered trampolines may still return after detour restoration.
        if (_cave != 0 && !_everInstalled) { memory.FreeUninstalled(_cave); _cave = 0; }
    }
}
