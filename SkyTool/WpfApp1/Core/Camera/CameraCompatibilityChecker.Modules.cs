using System;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;

// 新增模块仍走开屏和注入共用的只读注册表，不能因界面未打开而漏检。
internal sealed partial class CameraCompatibilityChecker
{
    [CameraInterface("players-uid", "演员 UID 与人物锁定身份")]
    private void ValidatePlayerUid()
    {
        Anchor(ScenePlayerDataReader.UidDecodeSite, ScenePlayerDataReader.UidDecodeCode);
        long context = Context(), manager = P(context + 0x330), player = checked(manager + 0x30);
        var identity = Read(player + 0xB930, 20);
        if (identity[0] != 1 || ScenePlayerUid.Decode(player, identity) == null)
            throw new InvalidDataException("本地演员 UID 尚未就绪，请进入场景后重试。");
        var after = Read(player + 0xB930, 20);
        if (identity[0] != after[0] || !identity.Skip(4).SequenceEqual(after.Skip(4))
            || Context() != context || P(context + 0x330) != manager)
            throw new InvalidDataException("演员身份在检测期间发生变化，请稍后重试。");
    }

    [CameraInterface("skating-animation", "滑冰背手完整动作与停步")]
    private void ValidateSkatingAnimation()
    {
        foreach (var site in CameraSkatingController.Sites.Where(s =>
            s.Kind is not CameraSkatingController.Kind.PhysicsMotion and not CameraSkatingController.Kind.ModelHeight))
            Anchor(site.Rva, site.Original);
        // CALL 目标和跳过任务结束时的原生栈恢复也属于接口契约。
        foreach (var (rva, hex) in CameraSkatingController.DependencyAnchors) Anchor(rva, hex);
    }

    [CameraInterface("skating-physics", "滑冰速度、惯性与转向")]
    private void ValidateSkatingPhysics()
    {
        foreach (var site in CameraSkatingController.Sites.Where(s => s.Kind == CameraSkatingController.Kind.PhysicsMotion))
            Anchor(site.Rva, site.Original);
    }

    [CameraInterface("skating-model", "滑冰模型高度、定向与竖直")]
    private void ValidateSkatingModel()
    {
        foreach (var site in CameraSkatingController.Sites.Where(s => s.Kind == CameraSkatingController.Kind.ModelHeight))
            Anchor(site.Rva, site.Original);
    }

    internal static readonly (long Rva, string Hex)[] CaptureAnchors = {
        (0x1FE4F00, "5541574156415541545657534881EC28020000"),
        (0x1FE5AA0, "55564883EC28488D6C24204889CEC5FA10811C2F0000")
    };

    // 使用方只读复核自己的依赖，不能重新检查可能已由相机正常接管的其他挂钩入口。
    internal Sky.Camera.ReShade.ReShadeCaptureTarget ReadCaptureTarget()
    {
        long context = Context(), avatar = P(context + 0x330), renderer = P(context + 0x1C0);
        ValidateActor();
        ValidateCapture();
        if (Context() != context || P(context + 0x330) != avatar || P(context + 0x1C0) != renderer)
            throw new InvalidDataException("角色或渲染器正在切换，暂缓 ReShade 拍摄联动。");
        return new((ulong)_module, (ulong)context, (ulong)checked(avatar + 0x30), (ulong)renderer,
            (ulong)Environment.TickCount64);
    }

    internal static void RequireCalibrationInterfaces(GameProcessIdentity target)
    {
        using var memory = new CompatibilityMemory(target);
        new CameraCompatibilityChecker(memory.Module, memory.Read, memory.RequireRange, _ => { }).ValidateActor();
        memory.RequireIdentity();
    }

    [CameraInterface("capture", "原生拍摄与 ReShade 拍摄联动")]
    private void ValidateCapture()
    {
        foreach (var (rva, hex) in CaptureAnchors) Anchor(rva, hex);
        long context = Context(), platform = P(context + 0x78), type = P(platform);
        _range(type + 0x228, 8, false); _range(type + 0x2D0, 8, false);
        if (Q(type + 0x228) != _module + 0x1FE4F00 || Q(type + 0x2D0) != _module + 0x1FE5AA0)
            throw new InvalidDataException("原生拍摄平台类型或录像虚函数不匹配。");
        if (Read(platform + 0x2F18, 1)[0] > 1)
            throw new InvalidDataException("原生录像状态超出有效范围。");
        long renderer = P(context + 0x1C0), backend = P(renderer + 0x1840);
        if (Q(backend) != _module + 0x24D6560 || P(_module + 0x4868340) != backend)
            throw new InvalidDataException("拍摄纹理池所属渲染器不匹配。");
        int count = BitConverter.ToInt32(Read(backend + 0x1020, 4));
        if (count is < 0 or > 65536) throw new InvalidDataException("拍摄纹理池大小无效。");
        // 无拍摄纹理是正常状态；非空池才读取表与占用位，不要求用户先拍照。
        if (count > 0) { Read(P(backend + 0x1028), 8); Read(P(backend + 0x1030), checked((count + 31) / 32 * 4)); }
        if (Context() != context || P(context + 0x78) != platform || P(platform) != type
            || P(context + 0x1C0) != renderer || P(renderer + 0x1840) != backend)
            throw new InvalidDataException("拍摄接口在检测期间发生切换，请稍后重试。");
    }
}
