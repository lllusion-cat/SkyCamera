using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;

internal interface ICameraSkatingController
{
    void SetSkatingOptimization(bool enabled);
    void SetSkatingHeadingLock(bool enabled);
    bool SkatingHeadingActive { get; }
    void SetSkatingUpright(bool enabled);
    bool SkatingUprightActive { get; }
    bool SkatingActive { get; }
    string SkatingNotice { get; }
}

// Keep the complete native SlowWalk graph across local locomotion updates.
// Never substitute an upper-body pose or write avatar position/velocity.
internal sealed class CameraSkatingController(ActivityMemory memory)
{
    internal enum Kind { StartMotion, MovementCommand, Release, Stop, Cancel, NodeCompletion, PhysicsMotion, ModelHeight, AnimationMotion, TaskMotionExit }
    internal sealed record Site(Kind Kind, int Rva, byte[] Original);
    internal const int SlotBytes = 3072, CodeBytes = 65536;
    internal const int MetadataOffset = 944, CancellationOffset = 976, SiteCountersOffset = 1024;
    internal const int ActivationFrameOffset = 112, ActivationReleaseOffset = 116;
    internal const int HeadingSite = 0x1AE3446;
    internal const int HeadingEnabled = 1264, HeadingReady = 1268, HeadingX = 1272, HeadingZ = 1276, HeadingFrame = 1280;
    internal const int UprightEnabled = 1284, UprightFrame = 1288, UprightApplied = 1292;
    internal const int MotionVector = 0x1B33870;
    internal static readonly (long Rva, string Hex)[] DependencyAnchors = {
        (MotionVector, "554157415641545657534881EC80000000"),
        (0xCA44BC, "89F84881C4480900005B5F5E415C415D415E415F5DC3"),
        (0xCB1A62, "C5F828B5C00000004881C4580100005B5F5E415C415D415E")
    };
    private const int Command = CameraDronePoseController.CommandSite;
    // Only local locomotion call sites: the shared command entry remains owned
    // by drone pose repair and also accepts explicit user emote/cancel requests.
    internal static readonly int[] MovementCommands = {
        0xA5E441, 0xA5E4C2, 0xA5E567,
        0xA9501B, 0xA95123, 0xA95714, 0xA95AD5
    };
    private static Site CommandSite(Kind kind, int rva) => new(kind, rva,
        new byte[] { 0xE8 }.Concat(BitConverter.GetBytes(Command - rva - 5)).ToArray());
    internal static readonly Site[] Sites = new[] {
        new Site(Kind.StartMotion, 0xCA425E, Convert.FromHexString("C5FA118028530000")),
        CommandSite(Kind.Release, 0xCA44FE),
        new Site(Kind.Stop, 0x1AF2260, Convert.FromHexString("5541574156")),
        new Site(Kind.Cancel, CameraActionCancellationObservation.Site, CameraActionCancellationObservation.Original),
        // The old node's completion callback can run after Enter -> Move has
        // already installed the next full-body graph in this native frame.
        // Keep its resource unlink intact and intercept only its mode clear.
        new Site(Kind.NodeCompletion, CameraActionCancellationObservation.CompletionModeReset,
            Convert.FromHexString("C7816834000000000000")),
        // The native evaluator has just copied the collision body's origin to
        // its private model-position local. Compensate skating compression in
        // that local only, before the model matrix and skeleton are evaluated.
        new Site(Kind.ModelHeight, 0x1ADB3E9, Convert.FromHexString("488B8DA0120000")),
        // Final native model basis, before its existing terrain translation.
        // Optional heading and upright controls change this render basis only.
        new Site(Kind.ModelHeight, HeadingSite, Convert.FromHexString("4889F14881C180000000")),
        // Native movement predicates reach this block after dispatching Move
        // and immediately terminate the task. The protected graph then loops
        // without its owner to dispatch idle. Keep this task scheduled only
        // while it still owns the current grounded, full-body backhand node.
        new Site(Kind.TaskMotionExit, 0xCB1DE0, Convert.FromHexString("488B8F30080000"))
    }.Concat(MovementCommands.Select(rva => CommandSite(Kind.MovementCommand, rva)))
        // Keep idle/moving transitions inside the native emote task. It owns
        // the graph handle (+5F8), moving flag (+608), delay (+60C), and the
        // original command parameters. Only its two local speed tests read
        // this horizontal velocity instead of the projected response vector.
        .Concat(new[] { 0xCB17F7, 0xCB18B9 }.Select(rva => new Site(Kind.AnimationMotion, rva,
            new byte[] { 0xE8 }.Concat(BitConverter.GetBytes(MotionVector - rva - 5)).ToArray())))
        // These are physics predicates, not animation graph startup. A nonzero
        // emote motion amount forces walking input, disables native steering,
        // and multiplies the speed by 0.1. Present ordinary ground locomotion
        // only to these readers; keep mode 8 and the motion amount in the graph.
        // The final predicate also clears the native skating flag at +562;
        // preserving only the earlier input/speed predicates is insufficient.
        .Concat(new[] { 0xA62A29, 0xA66089, 0xA66C3F, 0xA8823B }.Select(rva =>
            new Site(Kind.PhysicsMotion, rva, Convert.FromHexString("83B86834000008")))).ToArray();
    internal static readonly string[] Actions = { "MoveSlowWalkEmote_1", "MoveSlowWalkEmote_2", "SlowWalkEmote_1Enter", "SlowWalkEmote_2Enter", "SlowWalkEmote_1", "SlowWalkEmote_2" };
    internal static readonly int[] AutomaticCancellationCallers = { 0x1AA4440, 0x1AD8407, 0x1AF26C9, 0xA5F31D, 0xA95A1C };
    private long _cave, _context, _player, _renderer;
    private readonly List<(Site Site, byte[] Jump)> _patches = new();
    private bool _published, _complete;
    private long _heightBody;
    private float _heightScale, _heightCandidate;
    private int _heightSamples;
    private long Data => _cave + CodeBytes;
    internal bool Active { get; private set; }
    internal bool HeadingActive => Active && _cave != 0 && memory.Int32(Data + HeadingEnabled) == 1
        && memory.Int32(Data + HeadingReady) == 1
        && unchecked((uint)(memory.Int32(_renderer + 0x17C0) - memory.Int32(Data + HeadingFrame))) <= 120;
    internal bool UprightActive => Active && _cave != 0 && memory.Int32(Data + UprightEnabled) == 1
        && memory.Int32(Data + UprightApplied) == 1
        && unchecked((uint)(memory.Int32(_renderer + 0x17C0) - memory.Int32(Data + UprightFrame))) <= 120;
    internal string Notice { get; private set; } = "动作优化已关闭。";

    internal static byte[] Build(Kind kind, long data, long module, long continuation, int siteIndex = -1)
    {
        bool heading = kind == Kind.ModelHeight && siteIndex >= 0 && Sites[siteIndex].Rva == HeadingSite;
        byte[] original = siteIndex >= 0 ? Sites[siteIndex].Original : Sites.First(s => s.Kind == kind).Original;
        var c = new CandleHookCode.Builder();
        c.Hex("9C504152415349BB"); c.Int64(data);
        void Stage(int value) {
            c.Hex("41C783"); c.Bytes(BitConverter.GetBytes(MetadataOffset + 4)); c.Bytes(BitConverter.GetBytes(value));
            c.Hex("F049FF83"); c.Bytes(BitConverter.GetBytes(128 + (int)kind * 80 + value * 8));
        }
        c.Hex("49FF83"); c.Bytes(BitConverter.GetBytes(MetadataOffset + 8));
        c.Hex("41C783"); c.Bytes(BitConverter.GetBytes(MetadataOffset)); c.Bytes(BitConverter.GetBytes((int)kind)); Stage(0);
        c.Hex("41833B01"); c.Jcc(0x85, "native");
        Stage(1);
        c.Hex("49BA"); c.Int64(module + 0x4728460); c.Hex("4D8B124D85D2"); c.Jcc(0x84, "native");
        c.Hex("4D3B5308"); c.Jcc(0x85, "native");
        c.Hex("48B8"); c.Int64(module + 0x2437900); c.Hex("493902"); c.Jcc(0x85, "native");
        Stage(2);
        c.Hex("498B82300300004885C0"); c.Jcc(0x84, "native");
        c.Hex("4883C03049394310"); c.Jcc(0x85, "native");
        c.Hex("49BA"); c.Int64(module + 0x2495CC0); c.Hex("4C3910"); c.Jcc(0x85, "native");
        c.Hex("80B830B9000001"); c.Jcc(0x85, "native");
        Stage(3);
        c.Hex("4D8B53084D8B92C00100004D85D2"); c.Jcc(0x84, "native");
        c.Hex("4D3B5318"); c.Jcc(0x85, "native");
        c.Hex("458B92C0170000452B53044183FA78"); c.Jcc(0x87, "native");
        Stage(4);
        c.Hex("4C8D504041C1EA094183E2184E8B5410404D85D2"); c.Jcc(0x84, "native");
        c.Hex("493982F8530000"); c.Jcc(0x85, "native");
        Stage(5);
        c.Hex(kind switch {
            Kind.StartMotion or Kind.PhysicsMotion => "4C3B542410", // original RAX, saved before validation
            Kind.ModelHeight => "4939F2", // RSI is this evaluator's animation receiver
            Kind.AnimationMotion => "49398BC0040000", // RCX is the exact learned local collision body
            Kind.TaskMotionExit => "483986F0050000", // RSI task belongs to the validated local player in RAX
            _ => "4939CA" // RCX
        });
        c.Jcc(0x85, "native");
        Stage(6);
        if (kind == Kind.PhysicsMotion && siteIndex >= 0 && Sites[siteIndex].Rva == 0xA8823B) {
            // Snapshot native state for live validation; never write the game
            // controller. RAX is saved by the trampoline prologue; R10 must
            // remain the validated receiver for the following mode/hash tests.
            c.Hex("0FB68362050000418983B0040000");
            c.Hex("8B83200A0000418983B4040000");
            c.Hex("8B83B0000000418983B8040000");
        }
        if (kind == Kind.Cancel) {
            c.Hex("488B442420498983"); c.Bytes(BitConverter.GetBytes(CancellationOffset));
            c.Hex("498B4208498983"); c.Bytes(BitConverter.GetBytes(CancellationOffset + 8));
            c.Hex("418B8268340000418983"); c.Bytes(BitConverter.GetBytes(CancellationOffset + 16));
        }
        c.Hex("4183BA6834000008"); c.Jcc(0x85, "native");
        Stage(7);
        if (kind == Kind.StartMotion) {
            // At this site the command has not been dispatched: the current
            // animation hash still describes skating. Match the requested
            // native action definition instead (MSVC inline string).
            c.Hex("4883BE900000000D"); c.Jcc(0x85, "native");
            c.Hex("4883BE9800000010"); c.Jcc(0x83, "native");
            c.Hex("48B8"); c.Bytes(System.Text.Encoding.ASCII.GetBytes("SlowWalk"));
            c.Hex("48398680000000"); c.Jcc(0x85, "native");
            c.Hex("81BE88000000456D6F74"); c.Jcc(0x85, "native");
            c.Hex("6681BE8C0000006500"); c.Jcc(0x85, "native");
        } else {
            foreach (string action in Actions) {
                c.Hex("48B8"); c.Int64(unchecked((long)CameraDronePoseController.Hash(action)));
                c.Hex("49394208"); c.Jcc(0x84, "action");
            }
            c.Jump("native");
        }
        c.Label("action");
        Stage(8);
        if (kind == Kind.AnimationMotion) {
            c.Hex("80B9300D000000"); c.Jcc(0x85, "native");
            c.Hex("80B9D001000000"); c.Jcc(0x85, "native");
            c.Hex("81B9640100000000003F"); c.Jcc(0x82, "native");
            c.Hex("81B9640100000000803F"); c.Jcc(0x87, "native");
            foreach (int axis in new[] { 0x140, 0x148 }) {
                c.Hex("8B81"); c.Bytes(BitConverter.GetBytes(axis));
                c.Hex("25FFFFFF7F3D0000807F"); c.Jcc(0x83, "native");
            }
        }
        if (kind == Kind.TaskMotionExit) {
            c.Hex("F6462404"); c.Jcc(0x85, "native"); // never revive an already ended task
            c.Hex("8B86F8050000413B82041B0000"); c.Jcc(0x85, "native");
            c.Hex("498B43104883C038480300493B83C0040000"); c.Jcc(0x85, "native");
            c.Hex("4885C0"); c.Jcc(0x84, "native");
            c.Hex("80B8300D000000"); c.Jcc(0x85, "native");
            c.Hex("80B8D001000000"); c.Jcc(0x85, "native");
            c.Hex("81B8640100000000003F"); c.Jcc(0x82, "native");
            c.Hex("81B8640100000000803F"); c.Jcc(0x87, "native");
            foreach (int axis in new[] { 0x140, 0x144, 0x148 }) {
                c.Hex("448B90"); c.Bytes(BitConverter.GetBytes(axis));
                c.Hex("4181E2FFFFFF7F4181FA0000807F"); c.Jcc(0x83, "native");
            }
        }
        if (kind == Kind.StartMotion) {
            c.Hex("498B43188B80C0170000418943"); c.Bytes(new[] { (byte)ActivationFrameOffset });
            c.Hex("41C743"); c.Bytes(new[] { (byte)ActivationReleaseOffset }); c.Bytes(BitConverter.GetBytes(1));
        }
        if (kind == Kind.Release) {
            // The domestic client dispatches an immediate button-release in
            // the same native frame as activation. Ignore that single release
            // before it clears both body channels and changes mode to 7.
            // A later real user cancellation must retain the original path.
            c.Hex("41837B"); c.Bytes(new[] { (byte)ActivationReleaseOffset }); c.Hex("01"); c.Jcc(0x85, "native");
            c.Hex("498B43188B80C0170000412B43"); c.Bytes(new[] { (byte)ActivationFrameOffset }); c.Hex("83F802"); c.Jcc(0x87, "native");
            c.Hex("41C743"); c.Bytes(new[] { (byte)ActivationReleaseOffset }); c.Bytes(BitConverter.GetBytes(0));
        }
        if (kind == Kind.Cancel) {
            foreach (int caller in AutomaticCancellationCallers) {
                c.Hex("48B8"); c.Int64(module + caller);
                c.Hex("4839442420"); c.Jcc(0x84, "apply");
            }
            c.Jump("native");
        }
        if (heading) {
            c.Hex("4183BB"); c.Bytes(BitConverter.GetBytes(HeadingEnabled)); c.Hex("01"); c.Jcc(0x84, "posture-enabled");
            c.Hex("4183BB"); c.Bytes(BitConverter.GetBytes(UprightEnabled)); c.Hex("01"); c.Jcc(0x85, "native");
            c.Label("posture-enabled");
            c.Hex("488B85A0120000493B83C0040000"); c.Jcc(0x85, "native");
            c.Hex("80B8300D000000"); c.Jcc(0x85, "native");
            c.Hex("80B8D001000000"); c.Jcc(0x85, "native");
            c.Hex("81B8640100000000003F"); c.Jcc(0x82, "native");
            c.Hex("81B8640100000000803F"); c.Jcc(0x87, "native");
        }
        c.Label("apply");
        Stage(9);
        c.Hex("49FF43" + (32 + (int)kind * 8).ToString("X2"));
        if (siteIndex >= 0) { c.Hex("49FF83"); c.Bytes(BitConverter.GetBytes(SiteCountersOffset + siteIndex * 8)); }
        if (heading) {
            CameraSkatingHeadingCode.Emit(c);
            CameraSkatingUprightCode.Emit(c);
            Pop(c); c.Bytes(original); Jump(c, continuation);
        } else if (kind == Kind.TaskMotionExit) {
            // Return through this native update's own epilogue. Next frame it
            // runs its original node-valid check and idle/moving state machine,
            // retaining its command parameters, handle and delay. Explicit
            // cancellation and invalid nodes still take their original exits.
            Pop(c); Jump(c, module + 0xCB1A62);
        } else if (kind == Kind.AnimationMotion) {
            // Write only the native task's caller-owned stack vector. The
            // task then chooses its own full-body idle/moving command and
            // updates all its bookkeeping. No graph dispatch occurs here.
            c.Hex("8B81"); c.Bytes(BitConverter.GetBytes(0x140));
            c.Hex("418983E00400008902C7420400000000");
            c.Hex("8B81"); c.Bytes(BitConverter.GetBytes(0x148));
            c.Hex("418983E4040000894208C7420C00000000");
            Pop(c); c.Hex("4889D0C3");
        } else if (kind == Kind.ModelHeight) {
            // The reference clearance is learned from this actor at rest. The
            // raycast producer at 1B3139C supplies body+150 and normal+160.
            // No fixed elevation, limb pose or game physics field is written.
            c.Hex("41C783DC040000000000004183BBD804000001"); c.Jcc(0x85, "height-done");
            c.Hex("488B85A0120000493B83C0040000"); c.Jcc(0x85, "height-done");
            c.Hex("448B90C8000000453B93D4040000"); c.Jcc(0x85, "height-done");
            c.Hex("80B8300D000000"); c.Jcc(0x85, "height-done");
            c.Hex("80B8D001000000"); c.Jcc(0x85, "height-done");
            c.Hex("81B8640100000000003F"); c.Jcc(0x82, "height-done");
            c.Hex("4883EC200F1104240F114C2410");
            c.Hex("F30F108054010000F3410F5883D0040000F30F5C40040F57C90F2EC1");
            c.Jcc(0x86, "height-pop"); // negative, zero or unordered correction
            c.Hex("410F2E83D0040000"); c.Jcc(0x87, "height-pop");
            c.Hex("F3410F1183DC040000F30F588594080000F30F118594080000");
            c.Label("height-pop"); c.Hex("0F1004240F104C24104883C420");
            c.Label("height-done"); Pop(c);
            c.Bytes(original); Jump(c, continuation);
        } else if (kind == Kind.StartMotion) {
            Pop(c);
            // The graph requires its native motion amount to start.
            c.Bytes(original);
            Jump(c, continuation);
        } else if (kind == Kind.Release) {
            Pop(c);
            // This hook is BEFORE the exit command, not after it. Discard
            // only our synthetic CALL return and go to the native epilogue.
            c.Hex("4883C408"); Jump(c, module + 0xCA44BC);
        } else if (kind == Kind.MovementCommand) {
            Pop(c);
            // Physics may retain this handle; return the existing full-body
            // graph node instead of publishing a skating replacement node.
            c.Hex("8B81041B0000C3");
        } else if (kind == Kind.PhysicsMotion) {
            Pop(c);
            // Match CMP [animation+3468],8 with a physics-only value of zero.
            // POP preserves the comparison flags for the native branch. No
            // animation, velocity, input vector or friction field is written.
            c.Hex("50B80000000083F80858"); Jump(c, continuation);
        } else { Pop(c); if (kind == Kind.NodeCompletion) Jump(c, continuation); else c.Hex("C3"); }
        c.Label("native"); Pop(c);
        if (kind == Kind.AnimationMotion) {
            Jump(c, module + MotionVector);
        } else if (kind is Kind.Release or Kind.MovementCommand) {
            // The patched instruction is CALL rel32. Our CALL has already
            // pushed the original return address and supplied shadow space.
            Jump(c, module + Command);
        } else {
            c.Bytes(original); Jump(c, continuation);
        }
        return c.Finish();
    }
    private static void Pop(CandleHookCode.Builder c) => c.Hex("415B415A589D");
    private static void Jump(CandleHookCode.Builder c, long address) { c.Hex("FF2500000000"); c.Int64(address); }
    private void Require(long rva, byte[] bytes)
    {
        if (!memory.Read(memory.ModuleBase + rva, bytes.Length).SequenceEqual(bytes))
            throw new InvalidDataException($"滑冰背手接口不匹配或被占用：模块+0x{rva:X}。");
    }
    private void Install()
    {
        if (_cave != 0) throw new InvalidOperationException("动作优化尚未恢复，请先关闭注入后重试。");
        foreach (var site in Sites) Require(site.Rva, site.Original);
        foreach (var (rva, hex) in DependencyAnchors) Require(rva, Convert.FromHexString(hex));
        _cave = memory.AllocateNear(memory.ModuleBase + Sites[0].Rva, CodeBytes);
        memory.Write(Data, new byte[4096]);
        if (Sites.Length * SlotBytes > CodeBytes) throw new InvalidDataException("动作优化挂钩超出执行页。");
        for (int index = 0; index < Sites.Length; index++) {
            var site = Sites[index];
            long at = _cave + index * SlotBytes;
            byte[] code = Build(site.Kind, Data, memory.ModuleBase, memory.ModuleBase + site.Rva + site.Original.Length, index);
            if (code.Length > SlotBytes) throw new InvalidDataException("动作优化代码超出执行页。");
            memory.Write(at, code);
        }
        memory.MakeExecutable(_cave, CodeBytes);
        for (int index = 0; index < Sites.Length; index++) {
            var site = Sites[index];
            byte[] jump = CameraAspectHookCode.Jump(memory.ModuleBase + site.Rva, _cave + index * SlotBytes, site.Original.Length);
            if (site.Kind is Kind.Release or Kind.MovementCommand or Kind.AnimationMotion) jump[0] = 0xE8;
            _patches.Add((site, jump)); _published = true;
            memory.Patch(memory.ModuleBase + site.Rva, site.Original, jump);
        }
        _complete = true;
    }
    internal void Update(bool enabled, long context, long player, bool headingLocked = false, bool upright = false)
    {
        if (!enabled) { Disarm(); return; }
        if (_cave == 0) Install();
        if (!_complete) throw new InvalidOperationException("动作优化安装未完成，请关闭注入恢复后重试。");
        foreach (var patch in _patches) Require(patch.Site.Rva, patch.Jump);
        long renderer = memory.Pointer(context + 0x1C0);
        if (_context != context || _player != player || _renderer != renderer) {
            Disarm();
            memory.Write(Data + 8, BitConverter.GetBytes(context).Concat(BitConverter.GetBytes(player)).Concat(BitConverter.GetBytes(renderer)).ToArray());
            _context = context; _player = player; _renderer = renderer;
        }
        long animation = memory.Pointer(player + 0x40 + (((uint)(player + 0x40) >> 9) & 0x18));
        if (memory.Pointer(animation + 0x53F8) != player) throw new InvalidDataException("动作组件所属角色不匹配。");
        ulong hash = BitConverter.ToUInt64(memory.Read(animation + 8, 8));
        Active = memory.Int32(animation + 0x3468) == 8 && Actions.Any(a => CameraDronePoseController.Hash(a) == hash);
        ObserveRestHeight(player, animation);
        if ((memory.Int32(Data + UprightEnabled) == 1) != upright) {
            memory.Write(Data + UprightEnabled, new byte[12]);
            if (upright) memory.Write(Data + UprightEnabled, BitConverter.GetBytes(1));
        }
        if ((memory.Int32(Data + HeadingEnabled) == 1) != headingLocked) {
            memory.Write(Data + HeadingEnabled, BitConverter.GetBytes(0));
            memory.Write(Data + HeadingReady, new byte[16]);
            if (headingLocked) memory.Write(Data + HeadingEnabled, BitConverter.GetBytes(1));
        }
        Notice = memory.Int32(Data + 1240) != 1
            ? "请先在地面站稳约 1 秒，采集当前角色高度；高速滑行的高度补偿尚未就绪（实验）。"
            : Active ? "已检测到完整背手动作，正在保护滑行中的动作切换（实验）。" : "高度已校准；先起步滑冰，再点击背手走路（实验）。";
        memory.Write(Data + 4, memory.Read(renderer + 0x17C0, 4));
        memory.Write(Data, BitConverter.GetBytes(1));
    }
    private void ObserveRestHeight(long player, long animation)
    {
        long relative = player + 0x38;
        long body = checked(relative + BitConverter.ToInt64(memory.Read(relative, 8)));
        byte[] state = memory.Read(body, 0x1E0);
        float F(int offset) => BitConverter.ToSingle(state, offset);
        float scale = F(0xC8);
        if (body != _heightBody || scale != _heightScale) {
            memory.Write(Data + 1240, BitConverter.GetBytes(0));
            memory.Write(Data + HeadingReady, new byte[16]);
            memory.Write(Data + UprightFrame, new byte[8]);
            _heightSamples = 0; _heightBody = body; _heightScale = scale;
            memory.Write(Data + 1216, BitConverter.GetBytes(body));
            memory.Write(Data + 1236, BitConverter.GetBytes(scale));
        }
        float clearance = F(4) - F(0x154);
        float speedSquared = F(0x140)*F(0x140) + F(0x144)*F(0x144) + F(0x148)*F(0x148);
        bool standing = (memory.Int32(animation + 0x3468) == 0 || Active) &&
            float.IsFinite(scale) && scale > 0 && float.IsFinite(clearance) && clearance > scale*.1f && clearance < scale*2 &&
            float.IsFinite(speedSquared) && speedSquared < .0025f && F(0x164) > .98f &&
            memory.Byte(body + 0xD30) == 0 && state[0x1D0] == 0;
        if (!standing) { _heightSamples = 0; return; }
        if (_heightSamples == 0 || Math.Abs(clearance - _heightCandidate) > scale*.01f) { _heightCandidate = clearance; _heightSamples = 1; return; }
        if (++_heightSamples < 20) return;
        memory.Write(Data + 1232, BitConverter.GetBytes(clearance));
        memory.Write(Data + 1240, BitConverter.GetBytes(1));
    }
    internal object ReadDiagnostics() => _cave == 0 ? null : new {
        Active, Notice, State = Convert.ToHexString(memory.Read(Data, 120)),
        LastSite = memory.Int32(Data + MetadataOffset), LastStage = memory.Int32(Data + MetadataOffset + 4),
        Calls = BitConverter.ToUInt64(memory.Read(Data + MetadataOffset + 8, 8)),
        NativeMotion = new { Skating = memory.Int32(Data + 1200), Speed = memory.Float(Data + 1204), State = memory.Int32(Data + 1208) },
        ModelHeight = new { Ready = memory.Int32(Data + 1240) == 1, RestClearance = memory.Float(Data + 1232), Scale = memory.Float(Data + 1236), Correction = memory.Float(Data + 1244) },
        HeadingLock = new { Requested = memory.Int32(Data + HeadingEnabled) == 1, Active = HeadingActive,
            Captured = memory.Int32(Data + HeadingReady) == 1, X = memory.Float(Data + HeadingX), Z = memory.Float(Data + HeadingZ) },
        Upright = new { Requested = memory.Int32(Data + UprightEnabled) == 1, Active = UprightActive,
            Applied = memory.Int32(Data + UprightApplied) == 1, Frame = memory.Int32(Data + UprightFrame) },
        AnimationMotion = new { VelocityX = memory.Float(Data + 1248), VelocityZ = memory.Float(Data + 1252) },
        LastCancellation = Convert.ToHexString(memory.Read(Data + CancellationOffset, 24)),
        Sites = Sites.Select((s, index) => new { Site = s.Rva == HeadingSite ? "ModelHeading" : s.Kind.ToString(), Rva = $"0x{s.Rva:X}",
            Hits = BitConverter.ToUInt64(memory.Read(Data + SiteCountersOffset + index * 8, 8)) }).ToArray(),
        Guards = Sites.DistinctBy(s => s.Kind).Select(s => new {
            Site = s.Kind.ToString(),
            Stages = Enumerable.Range(0, 10).Select(stage => BitConverter.ToUInt64(memory.Read(Data + 128 + (int)s.Kind * 80 + stage * 8, 8))).ToArray()
        }).ToArray()
    };
    internal void Disarm()
    {
        Active = false; Notice = "动作优化已关闭。";
        if (_cave != 0 && !memory.HasExited) {
            memory.Write(Data, BitConverter.GetBytes(0));
            memory.Write(Data + ActivationFrameOffset, new byte[8]);
            memory.Write(Data + 1240, BitConverter.GetBytes(0));
            memory.Write(Data + HeadingEnabled, new byte[32]);
            _heightBody = 0; _heightSamples = 0;
        }
    }
    internal void Restore()
    {
        Disarm();
        if (memory.HasExited) return;
        for (int n = _patches.Count - 1; n >= 0; n--) {
            var patch = _patches[n];
            if (!memory.Read(memory.ModuleBase + patch.Site.Rva, patch.Site.Original.Length).SequenceEqual(patch.Site.Original))
                memory.Patch(memory.ModuleBase + patch.Site.Rva, patch.Jump, patch.Site.Original);
            _patches.RemoveAt(n);
        }
        // Published trampolines remain inert until game exit; never free code
        // that an already-entered native thread could still be executing.
        if (_cave != 0 && !_published) { memory.FreeUninstalled(_cave); _cave = 0; }
    }
}
