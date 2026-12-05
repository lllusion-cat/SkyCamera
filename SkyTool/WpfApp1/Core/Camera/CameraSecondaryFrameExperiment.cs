using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace InfiniteEnergy.Camera;

// Explicit native screenshot-path experiment. A private automatic owner may
// rearm only after recovery; ordinary native photos remain unchanged in that mode.
// The native screenshot renderer owns GPU waits, targets and history recovery.
// Replace only its final CPU pose, then restore BEFORE native main composition.
internal sealed class CameraSecondaryFrameExperiment : IDisposable
{
    internal static readonly int[] Sites = { 0x183FACF, 0x183FFB3, 0x183F8D5 };
    internal const int Phase = 72, InFlight = 76, Saved = 80, Target = 160,
        BeforeRestore = 240, Restored = 320;
    private readonly ActivityMemory memory;
    private readonly List<int> installed = new();
    private readonly byte[][] patches = new byte[3][];
    private long cave, context, renderer, manager, player, ownedScope;
    private bool disposed, everInstalled;

    internal CameraSecondaryFrameExperiment(GameProcessIdentity identity)
    {
        using var image = File.OpenRead(identity.ImagePath);
        if (!GameImageVersions.Matches(Convert.ToHexString(SHA256.HashData(image)), CameraGameLayout.Create().ImageSha256))
            throw new InvalidDataException("副机位单帧实验不支持此游戏版本");
        memory = new ActivityMemory(identity.ProcessId, identity);
    }

    internal static byte[] AlternatePose(byte[] source)
    {
        if (source.Length != 80) throw new InvalidDataException("原生相机姿态长度错误");
        var result = source.ToArray(); var m = new float[16];
        for (int i = 0; i < 16; i++)
        {
            m[i] = BitConverter.ToSingle(source, 16 + i * 4);
            if (!float.IsFinite(m[i])) throw new InvalidDataException("相机姿态包含非法数值");
        }
        float fov = BitConverter.ToSingle(source, 4);
        if (!float.IsFinite(fov) || fov is < 0.1f or > 3.1f || Math.Abs(m[15] - 1) > .001f)
            throw new InvalidDataException("原生相机投影校验失败");
        for (int row = 0; row < 3; row++)
        {
            float norm = 0;
            for (int col = 0; col < 3; col++) norm += m[row * 4 + col] * m[row * 4 + col];
            if (Math.Abs(norm - 1) > .02f || Math.Abs(m[row * 4 + 3]) > .001f)
                throw new InvalidDataException("原生相机基向量校验失败");
        }
        // A conspicuously different real viewpoint: three world units to the
        // camera's right and sixty degrees around its local vertical axis.
        float c = .5f, s = MathF.Sqrt(3) / 2;
        for (int i = 0; i < 3; i++)
        {
            BitConverter.GetBytes(c * m[i] + s * m[8 + i]).CopyTo(result, 16 + i * 4);
            BitConverter.GetBytes(-s * m[i] + c * m[8 + i]).CopyTo(result, 48 + i * 4);
            BitConverter.GetBytes(m[12 + i] + 3 * m[i]).CopyTo(result, 64 + i * 4);
        }
        return result;
    }

    internal long StateAddress => cave == 0 ? throw new InvalidOperationException("尚未安装") : cave + 4096;

    internal void Install(bool lowResolution = false, long requiredScope = 0, int nativeSamples = 0)
    {
        if (disposed || cave != 0) throw new InvalidOperationException("单帧实验不可重复安装");
        ownedScope = requiredScope;
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        context = actor.Context; player = actor.Player;
        renderer = memory.Pointer(context + 0x1C0); manager = memory.Pointer(context + 0x350);
        long backend = memory.Pointer(renderer + 0x1840);
        if (memory.Pointer(backend) != memory.ModuleBase + 0x24D6560
            || memory.Pointer(manager + 0x160) != memory.Pointer(renderer + 0x1860))
            throw new InvalidDataException("单帧实验渲染归属校验失败");
        byte[] target = AlternatePose(memory.Read(manager + 0x170, 80));
        int count = lowResolution ? 3 : 2;
        for (int i = 0; i < count; i++) Require(i, Original(i));
        cave = memory.AllocateNear(memory.ModuleBase + Sites[0]);
        byte[] state = new byte[4096];
        void Q(int at, long v) => BitConverter.GetBytes(v).CopyTo(state, at);
        Q(8, context); Q(16, renderer); Q(24, memory.ModuleBase + 0x4728460);
        Q(32, memory.ModuleBase + 0x2437900); Q(40, manager);
        Q(48, memory.Pointer(manager + 0x160)); Q(56, player); Q(64, memory.ModuleBase + 0x2495CC0);
        memory.Read(renderer + 0x17C0, 4).CopyTo(state, 4); target.CopyTo(state, Target);
        BitConverter.GetBytes(lowResolution ? 1 : 0).CopyTo(state, 420);
        Q(432, backend); Q(440, memory.ModuleBase + 0x24D6560);
        memory.Write(cave + 4096, state);
        for (int i = 0; i < count; i++)
        {
            int offset = i == 2 ? 3072 : i * 1536;
            byte[] code = i == 2 ? BuildDimensions(cave + 4096, memory.ModuleBase + Sites[2] + 7, requiredScope)
                : Build(cave + 4096, i, memory.ModuleBase + 0x19297A0, requiredScope, nativeSamples);
            if (code.Length > (i == 2 ? 1024 : 1536)) throw new InvalidDataException("单帧实验代码过长");
            memory.Write(cave + offset, code);
            patches[i] = i == 2 ? CameraAspectHookCode.Jump(memory.ModuleBase + Sites[i], cave + offset, 7)
                : CameraSecondaryObservation.Call(memory.ModuleBase + Sites[i], cave + offset);
        }
        memory.MakeExecutable(cave, 4096);
        // Restoration must exist before admitting any changed view.
        foreach (int i in lowResolution ? new[] { 1, 0, 2 } : new[] { 1, 0 })
        {
            installed.Add(i); everInstalled = true;
            memory.Patch(memory.ModuleBase + Sites[i], Original(i), patches[i]);
        }
        memory.Write(cave + 4096, BitConverter.GetBytes(1));
    }

    private byte[] Original(int i) => i == 2 ? Convert.FromHexString("488B8E40180000")
        : CameraSecondaryObservation.Call(memory.ModuleBase + Sites[i], memory.ModuleBase + 0x19297A0);
    private void Require(int i, byte[] expected)
    {
        if (!memory.Read(memory.ModuleBase + Sites[i], expected.Length).SequenceEqual(expected))
            throw new InvalidDataException("单帧实验原生指令不匹配");
    }

    internal static byte[] Build(long state, int slot, long original, long requiredScope = 0, int nativeSamples = 0)
    {
        if (slot is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(slot));
        if (nativeSamples < 0 || nativeSamples > 8 || (nativeSamples != 0 && requiredScope == 0))
            throw new ArgumentOutOfRangeException(nameof(nativeSamples));
        var b = new List<byte>(); var exits = new List<int>();
        void H(string s) => b.AddRange(Convert.FromHexString(s));
        void D(int v) => b.AddRange(BitConverter.GetBytes(v));
        void Q(long v) => b.AddRange(BitConverter.GetBytes(v));
        void Reject(string s) { H(s); exits.Add(b.Count); D(0); }
        // No SIMD, calls or blocking. Preserve original GPR arguments and flags.
        H("9C505152415041514152415349BB"); Q(state);
        H("F041FF434C"); // in-flight increment BEFORE reading enable
        H("488B4C2428493B4B28"); Reject("0F85"); // exact manager RCX
        H("488B542420493B5310"); Reject("0F85"); // exact renderer RDX
        if (slot == 0)
        {
            if (requiredScope != 0) { H("48B8"); Q(requiredScope); H("833801"); Reject("0F85"); }
            H("41833B01"); Reject("0F85");
            H("498B4318488B00493B4308"); Reject("0F85");
            H("4885C0"); Reject("0F84");
            H("498B5320483910"); Reject("0F85");
            H("488B90C0010000493B5310"); Reject("0F85");
            H("8B92C0170000412B530481FA70170000"); Reject("0F87");
            H("488B9050030000493B5328"); Reject("0F85");
            H("488B9260010000493B5330"); Reject("0F85");
            H("488B90300300004883C230493B5338"); Reject("0F85");
            H("498B4340483902"); Reject("0F85"); H("80BA30B9000001"); Reject("0F85");
            H("498B531083BAAC17000000"); Reject("0F85"); // ordinary single screenshot only
            H("4180FC01"); Reject("0F85"); // native saved r12b guarantees history recovery branch
            H("488B9240180000493B93B0010000"); Reject("0F85");
            H("498B83B8010000483902"); Reject("0F85");
            H("80BA9A21000000"); Reject("0F85"); // no acquired swapchain image
            H("4183BBA401000000"); H("0F84"); int fullResolution = b.Count; D(0);
            H("4183BBA001000001"); Reject("0F85");
            var fullDelta = BitConverter.GetBytes(b.Count - fullResolution - 4);
            for (int j = 0; j < 4; j++) b[fullResolution + j] = fullDelta[j];
            H("33C041BA01000000F0450FB15348"); Reject("0F85"); // phase 0 -> 1, once only
            CopyPose(0, Saved); CopyPose(Target, 0);
            // Only the private automatic pass may reduce its screenshot
            // accumulation. The eight main-history restoration renders remain.
            if (nativeSamples != 0) { H("C78518020000"); D(nativeSamples); }
            H("65488B04254800000049898390010000");
            H("498B43108B80C017000041898398010000");
        }
        else
        {
            // Restore owes the original owner even if disabled, expired, the
            // actor changed, or admission guards no longer match. Never write
            // a replacement object's address and never depend on host polling.
            H("41837B4801"); Reject("0F85");
            CopyPose(0, BeforeRestore); CopyPose(Saved, 0); CopyPose(0, Restored);
            H("498B43108B80C01700004189839C010000");
            H("41C7434802000000");
        }
        int end = b.Count;
        H("F041FF4B4C415B415A415941585A59589DFF2500000000"); Q(original);
        foreach (int at in exits)
        { var v = BitConverter.GetBytes(end - at - 4); for (int j = 0; j < 4; j++) b[at + j] = v[j]; }
        return b.ToArray();

        void CopyPose(int from, int to)
        {
            for (int i = 0; i < 80; i += 8)
            {
                H(from == 0 ? "488B81" : "498B83"); D((from == 0 ? 0x170 : from) + i);
                H(to == 0 ? "488981" : "498983"); D((to == 0 ? 0x170 : to) + i);
            }
        }
    }

    internal byte[] Snapshot()
    {
        if (disposed || cave == 0) throw new InvalidOperationException("单帧实验尚未运行");
        foreach (int i in installed) Require(i, patches[i]);
        memory.Write(cave + 4100, memory.Read(renderer + 0x17C0, 4));
        return memory.Read(cave + 4096, 448);
    }

    internal void PrepareNextOwnedPass()
    {
        if (disposed || cave == 0 || ownedScope == 0 || BitConverter.ToInt32(memory.Read(ownedScope, 4)) != 0)
            throw new InvalidOperationException("仅已返回的独立自动取帧可重新准备");
        byte[] state = Snapshot();
        if (BitConverter.ToInt32(state, Phase) != 2 || BitConverter.ToInt32(state, InFlight) != 0)
            throw new InvalidOperationException("等待原生机位恢复，不能覆盖在途保存状态");
        memory.Write(cave + 4096 + 416, BitConverter.GetBytes(0));
        memory.Write(cave + 4096 + Phase, BitConverter.GetBytes(0));
    }

    internal void SetOwnedTarget(byte[] target)
    {
        if (disposed || cave == 0 || ownedScope == 0 || BitConverter.ToInt32(memory.Read(ownedScope, 4)) != 0)
            throw new InvalidOperationException("不能覆盖在途副机位姿态");
        byte[] state = Snapshot();
        if (BitConverter.ToInt32(state, Phase) == 1 || BitConverter.ToInt32(state, InFlight) != 0)
            throw new InvalidOperationException("等待主机位恢复后再更换目标");
        AlternatePose(target);
        memory.Write(cave + 4096 + Target, target);
    }

    public void Dispose()
    {
        if (disposed) return;
        if (!memory.HasExited)
        {
            if (cave != 0)
            {
                memory.Write(cave + 4096, BitConverter.GetBytes(0));
                // With admission disabled and no entered admission stub, a
                // new invocation cannot begin a pose replacement.
                byte[] status = memory.Read(cave + 4096 + Phase, 8);
                if (BitConverter.ToInt32(status, 4) != 0 || BitConverter.ToInt32(status) == 1)
                    throw new InvalidOperationException("等待原生截图恢复机位，保留恢复挂钩与占用锁");
            }
            foreach (int i in new[] { 2, 0, 1 })
                if (installed.Contains(i))
                {
                    if (!memory.Read(memory.ModuleBase + Sites[i], Original(i).Length).SequenceEqual(Original(i)))
                        memory.Patch(memory.ModuleBase + Sites[i], patches[i], Original(i));
                    installed.Remove(i);
                }
            if (cave != 0 && !everInstalled) memory.FreeUninstalled(cave);
        }
        disposed = true; memory.Dispose(); // retain entered inert code until process exit
    }

    internal static byte[] BuildDimensions(long state, long continuation, long requiredScope = 0)
    {
        var b = new List<byte>(); var exits = new List<int>();
        void H(string s) => b.AddRange(Convert.FromHexString(s));
        void D(int v) => b.AddRange(BitConverter.GetBytes(v));
        void Q(long v) => b.AddRange(BitConverter.GetBytes(v));
        void Reject(string s) { H(s); exits.Add(b.Count); D(0); }
        H("9C505152415041514152415349BB"); Q(state);
        H("F041FF434C41833B01"); Reject("0F85");
        if (requiredScope != 0) { H("48B8"); Q(requiredScope); H("833801"); Reject("0F85"); }
        H("41837B4800"); Reject("0F85"); H("493B7310"); Reject("0F85");
        H("498B4318488B00493B4308"); Reject("0F85"); H("4885C0"); Reject("0F84");
        H("498B4B20483908"); Reject("0F85");
        H("488B88C0010000493B4B10"); Reject("0F85");
        H("8B89C0170000412B4B0481F970170000"); Reject("0F87");
        H("488B8850030000493B4B28"); Reject("0F85");
        H("488B8960010000493B4B30"); Reject("0F85");
        H("488B88300300004883C130493B4B38"); Reject("0F85");
        H("498B5340483911"); Reject("0F85"); H("80B930B9000001"); Reject("0F85");
        H("83BEAC17000000"); Reject("0F85"); H("80BEF410000000"); Reject("0F85");
        H("4883BE8017000000"); Reject("0F85"); // reject existing native crop request
        H("4180FC01"); Reject("0F85"); // native history recovery guaranteed
        H("488B8640180000493B83B0010000"); Reject("0F85");
        H("498B8BB8010000483908"); Reject("0F85");
        H("80B89A21000000"); Reject("0F85");
        // Alter only screenshot stack-local dimensions. Native setup creates
        // smaller render targets; its normal restoration restores the window.
        H("488B4500498983A8010000"); // keep original integer width/height pair
        H("C7450080020000C7450468010000"); // 640 x 360
        H("41C783A001000001000000"); // dimension admission marker
        int end = b.Count;
        H("F041FF4B4C415B415A415941585A59589D488B8E40180000FF2500000000"); Q(continuation);
        foreach (int at in exits) { var d = BitConverter.GetBytes(end - at - 4); for (int j = 0; j < 4; j++) b[at + j] = d[j]; }
        return b.ToArray();
    }
}
