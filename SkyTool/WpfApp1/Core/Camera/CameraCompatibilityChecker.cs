using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal sealed partial class CameraCompatibilityChecker
{
    private static readonly (long Rva, string Hex)[] RenderAnchors = {
        (0x202CD5B,"488D159BD87F014889F1FF153DE0040348890526E30403"),
        (0x1FD4EC0,"5541574156415541545657534881ECF8030000"),
        (0x1FC3CB0,"4C8DB340200000488B8B301E0000"),
        (0x1FC940D,"8B8190210000486BC05883BC0160220000FF"),
        (0x202CA08,"488D1575B57B014889F1FF1590E3040348890541E50403"),
        (0x202CDFC,"488D158B367A014889F1FF159CDF0403488905E5E20403"),
        (0x202C5B8,"488D151D8B77014889F1FF15E0E7040348890511E80403"),
        (0x202C5E6,"488D15A58A77014889F1FF15B2E70403488905F3E70403"),
        (0x202CF10,"488D15A88177014889F1FF1588DE040348890571E20403"),
        (0x202CA7B,"488D157D2E78014889F1FF151DE30403488905F6E40403"),
        (0x202CA64,"488D1557787D014889F1FF1534E3040348890505E50403"),
        (0x202C5A1,"488D15E24B7A014889F1FF15F7E7040348890520E80403"),
        (0x202D024,"488D1548417A014889F1FF1574DD0403488905BDE10403"),
        (0x202CB33,"488D15F92D78014889F1FF1565E2040348890586E40403"),
        (0x202C642,"488D156F4B7A014889F1FF1556E70403488905B7E70403"),
        (0x202F25A,"488D15B6B37A014889F1FF153EBB0403488905E7BE0403")
    };
    private static readonly (long Rva, string Hex)[] RecordingAnchors = {
        (0xF62470,"554889E58B81B00000005DC3"),
        (0x7CEC75,"4489642420C644245000C7442430000000004C89F14889DA41FF9228020000"),
        (0x1FE5693,"0FB610C600068895A0000000488B48084C897808"),
        (0x1F80BD0,"554889E58991B40400005DC3"),
        (0x1F797A3,"8B86B40400008D488883F988772C"),
        (0x1FDFB3C,"C5F9EF057CB54F00C5F1EF0D84B54F00C5F9EBC1C4E27917C00F94C0"),
        (0x7CECB3,"7310488B8E88000000488B01FF90A8050000"),
        (0x7CEDD3,"7310488B8E88000000488B01FF90A8050000")
    };
    private readonly Func<long, int, byte[]> _read;
    private readonly Action<long, int, bool> _range;
    private readonly long _module;
    private readonly Action<CancellationToken> _resources;
    private CancellationToken _token;
    internal CameraCompatibilityChecker(long module, Func<long, int, byte[]> read, Action<long, int, bool> range,
        Action<CancellationToken> resources)
    { _module = module; _read = read; _range = range; _resources = resources ?? throw new ArgumentNullException(nameof(resources)); }
    internal static int InterfaceCount => typeof(CameraCompatibilityChecker).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
        .Count(method => method.IsDefined(typeof(CameraInterfaceAttribute)));
    internal static CompatibilityReport Check(GameProcessIdentity target, CancellationToken token = default,
        IProgress<InterfaceCheckProgress> progress = null)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            using var memory = new CompatibilityMemory(target);
            var checker = new CameraCompatibilityChecker(memory.Module, memory.Read, memory.RequireRange,
                ct => CameraSceneController.ValidateResources(target.ImagePath, ct));
            var report = checker.Validate(memory.VersionHint, token, progress);
            memory.RequireIdentity();
            return report;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { return new("未知", [new("process", "游戏进程与模块", false, ex.Message)]); }
    }
    internal static void RequireSubjectInterfaces(GameProcessIdentity target, bool coverageOnly = false)
    {
        using var memory = new CompatibilityMemory(target);
        var checker = new CameraCompatibilityChecker(memory.Module, memory.Read, memory.RequireRange,
            ct => CameraSceneController.ValidateResources(target.ImagePath, ct));
        if (coverageOnly) checker.ValidateCoverage();
        else checker.ValidatePlayers();
        memory.RequireIdentity();
    }
    internal static void RequireSubjectPropInterfaces(GameProcessIdentity target)
    {
        using var memory = new CompatibilityMemory(target);
        var checker = new CameraCompatibilityChecker(memory.Module, memory.Read, memory.RequireRange,
            ct => CameraSceneController.ValidateResources(target.ImagePath, ct));
        checker.ValidateSubjectProps();
        memory.RequireIdentity();
    }
    // A new attributed parameterless check is discovered automatically. Neither
    // the admission flow nor WPF needs another feature-specific branch.
    internal CompatibilityReport Validate(string version, CancellationToken token = default,
        IProgress<InterfaceCheckProgress> progress = null)
    {
        _token = token;
        var checks = GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Select(method => (Method: method, Info: method.GetCustomAttribute<CameraInterfaceAttribute>()))
            .Where(item => item.Info != null).OrderBy(item => item.Info.Id, StringComparer.Ordinal)
            .Select(item => {
                var action = item.Method.CreateDelegate<Action>(this);
                return new InterfaceCheck(item.Info.Id, item.Info.Name, _ => action());
            });
        return new InterfaceValidator(checks).Validate(version, token, progress);
    }
    private byte[] Read(long at, int size)
    {
        _token.ThrowIfCancellationRequested();
        var bytes = _read(at, size);
        if (bytes == null || bytes.Length != size) throw new IOException($"接口读取不完整：0x{at:X}。");
        return bytes;
    }
    private long Q(long at) => BitConverter.ToInt64(Read(at, 8));
    private long P(long at)
    {
        long pointer = Q(at);
        if (pointer < 65536 || pointer > 0x00007FFFFFFFEFFF || (pointer & 7) != 0)
            throw new InvalidDataException($"对象指针未就绪：0x{at:X}。请等待场景加载后重试。");
        return pointer;
    }
    private void Anchor(long rva, byte[] expected, bool executable = true)
    {
        _token.ThrowIfCancellationRequested();
        long at = checked(_module + rva);
        _range(at, expected.Length, executable);
        if (!Read(at, expected.Length).SequenceEqual(expected))
            throw new InvalidDataException($"接口锚点不匹配：模块+0x{rva:X}（可能地址变化或被其他工具占用）。");
    }
    private void Anchor(long rva, string hex) => Anchor(rva, Convert.FromHexString(hex));
    private long Context()
    {
        var layout = CameraGameLayout.Create();
        _range(_module + layout.ContextGlobal, 8, false);
        long context = P(_module + layout.ContextGlobal);
        if (Q(context) != _module + layout.ContextVtable) throw new InvalidDataException("场景对象类型校验失败。");
        _range(_module + layout.ContextVtable, 8, false);
        long entry = P(_module + layout.ContextVtable); _range(entry, 1, true);
        return context;
    }
    [CameraInterface("actor", "场景与本地人物")]
    private void ValidateActor()
    {
        var layout = CameraGameLayout.Create();
        long context = Context(), avatar = P(context + 0x330), player = checked(avatar + 0x30);
        if (Q(player) != _module + layout.PlayerVtable || Read(player + layout.LocalPlayerFlag, 1)[0] != 1)
            throw new InvalidDataException("本地人物类型或归属不匹配。");
        _range(_module + layout.PlayerVtable, 8, false); _range(P(_module + layout.PlayerVtable), 1, true);
        _range(_module + layout.PositionRelative, 8, false);
        long position = checked(player + 0x38 + Q(player + 0x38));
        if (position != checked(_module + layout.PositionRelative + Q(_module + layout.PositionRelative)))
            throw new InvalidDataException("人物坐标与场景全局坐标引用不一致。");
        var xyz = Read(position, 12);
        if (Enumerable.Range(0, 3).Any(i => !float.IsFinite(BitConverter.ToSingle(xyz, i * 4))))
            throw new InvalidDataException("人物坐标包含无效值。");
        long node = P(player + 0x78);
        if (Q(node) != player || Q(node + 0x658) != player || P(context + 0x330) != avatar || Context() != context)
            throw new InvalidDataException("人物场景节点归属变化，请等待加载完成。");
    }
    [CameraInterface("camera", "原生相机与变焦")]
    private void ValidateCamera()
    {
        Anchor(CameraHookCode.Site, CameraHookCode.Original);
        Anchor(0x19392D8, "488B8688000000488B4010C5FA108634010000");
        Anchor(0x246DBB0, BitConverter.GetBytes(CameraController.NativeCoefficient), false);
        Anchor(0x22BA85C, BitConverter.GetBytes(MathF.PI / 2), false);
        long manager = P(Context() + 0x878);
        Read(manager + 0x70, 8); // No active camera is a normal state, not an ABI failure.
    }
    [CameraInterface("motion", "无人机运镜、跟随拍摄与朝向")]
    private void ValidateMotion()
    {
        // 相对机位和镜头读取与滑冰定向相同的演员模型坐标轴。
        Anchor(CameraSkatingController.HeadingSite, CameraSkatingController.Sites.Single(s => s.Rva == CameraSkatingController.HeadingSite).Original);
        foreach (long site in new long[] { 0x1938675, 0x1938CFD, 0x1939125 }) Anchor(site, "C578299040010000");
        foreach (long site in new long[] { 0x1938358, 0x193868C, 0x1938CEA, 0x1939112 }) Anchor(site, "C5F8298030010000");
        Anchor(0x1937FED, "C5F8298E20010000"); Anchor(0x19380E1, "C5F8299610010000"); Anchor(0x19380F3, "C5F8298600010000");
    }
    [CameraInterface("drone", "无人机入口、拥有状态与飞行速度")]
    private void ValidateDrone()
    {
        long active=Q(P(Context()+0x878)+0x70);
        if(active>=0x10000 && Read(active+0x64,1)[0]==1 && Read(active+0x38,1)[0]==4){
            _range(active+FlightSpeedState.Offset,4,false);
            if(!FlightSpeedState.Valid(BitConverter.ToSingle(Read(active+FlightSpeedState.Offset,4))))
                throw new InvalidDataException("无人机速度参数尚未就绪，请退出无人机后重试。");
        }
        foreach (var (site, hex) in CameraDroneOwnershipReader.Fingerprints) Anchor(site, hex);
        foreach (var (site, hex) in CameraDroneGate.Readers) Anchor(site, hex);
        _range(_module + CameraDroneGate.Flag, 1, false);
        if (Read(_module + CameraDroneGate.Flag, 1)[0] > 1) throw new InvalidDataException("无人机入口标志超出有效范围。");
    }
    [CameraInterface("hover", "无人机锁定与姿势")]
    private void ValidateHover()
    {
        Anchor(CameraDroneDetachController.Site, CameraDroneDetachController.Original);
        Anchor(CameraDroneDetachController.ActionSite, CameraDroneDetachController.ActionOriginal);
        Anchor(CameraDroneDetachController.PoseSite, "5541574156415541545657534881ECF8020000");
        Anchor(CameraDroneDetachController.InputSite, CameraDroneDetachController.InputOriginal);
        Anchor(CameraDroneDetachController.PublishSite, CameraDroneDetachController.PublishOriginal);
        Anchor(CameraDroneDetachController.Exit, CameraDroneDetachController.ExitWrapper);
        Anchor(0x1ACF31B, "488B4E184885C97419488B01FF507848837E18000F94C0");
        Anchor(CameraDronePoseController.TickSite, CameraDronePoseController.TickOriginal);
        Anchor(CameraDronePoseController.CommandSite, "5541574156415541545657534881EC58090000");
        foreach (var (site, name) in new[] { (CameraDronePoseController.TakeOut, "RemoteControlTakeOut"),
            (CameraDronePoseController.PutBack, "RemotePutBack"), (CameraDronePoseController.TurnLeft, "Remote180TurnL"), (CameraDronePoseController.TurnRight, "Remote180TurnR") })
            Anchor(site, Encoding.ASCII.GetBytes(name + "\0"), false);
    }
    [CameraInterface("photo", "原生拍照与高清输出")]
    private void ValidatePhoto()
    {
        Anchor(CameraAspectHookCode.RequestSite, CameraAspectHookCode.RequestOriginal);
        Anchor(CameraAspectHookCode.CropSite, CameraAspectHookCode.CropOriginal);
        Anchor(CameraPhotoResolutionCode.Site, CameraPhotoResolutionCode.Original);
        Anchor(CameraPhotoSceneCode.Site, CameraPhotoSceneCode.Original);
        Anchor(0xCB9BB0, "4C8D0DC4F7AF02B201E8B26AB800");
        Anchor(0xE34F6, "4489B0A80000008998AC00000089B8B00000004C89B8A0000000");
        Anchor(0xFA4F9, "C5FA2C86E0000000488B8EA0000000448B8EAC000000");
    }
    [CameraInterface("render", "场景合成与滤镜")]
    private void ValidateRender()
    {
        Anchor(CameraSceneController.BindSite, CameraSceneController.BindOriginal);
        Anchor(CameraSceneController.CreateSite, CameraSceneController.CreateOriginal);
        foreach (var (site, hex) in RenderAnchors) Anchor(site, hex);
        long renderer = P(Context() + 0x1C0), backend = P(renderer + 0x1840);
        _range(_module + 0x4868340, 8, false);
        if (P(_module + 0x4868340) != backend || Q(backend) != _module + 0x24D6560)
            throw new InvalidDataException("渲染后端类型或全局引用不匹配。");
        int count = BitConverter.ToInt32(Read(backend + 0xF40, 4));
        if (count is < 1 or > 4096) throw new InvalidDataException("渲染程序列表大小无效。");
        Read(P(backend + 0xF48), 8); Read(P(backend + 0xF50), (count + 31) / 32 * 4);
    }
    [CameraInterface("resources", "场景合成资源接口")]
    private void ValidateResources() => _resources(_token);
    [CameraInterface("recording", "游戏帧率与内录")]
    private void ValidateRecording()
    {
        foreach (var (site, bytes) in new[] {
            (CameraRecordingHookCode.FpsSite, CameraRecordingHookCode.FpsOriginal), (CameraRecordingHookCode.StopSite, CameraRecordingHookCode.StopOriginal),
            (CameraRecordingHookCode.LimitSite, CameraRecordingHookCode.LimitOriginal), (CameraRecordingHookCode.ExitSite, CameraRecordingHookCode.ExitOriginal),
            (CameraRecordingHookCode.RenderSite, CameraRecordingHookCode.RenderOriginal), (CameraRecordingHookCode.BitrateSite, CameraRecordingHookCode.BitrateOriginal),
            (CameraRecordingHookCode.ResultSite, CameraRecordingHookCode.ResultOriginal) }) Anchor(site, bytes);
        foreach (var (site, hex) in RecordingAnchors) Anchor(site, hex);
    }
    [CameraInterface("recording-duration", "原生录制时长与进度显示")]
    private void ValidateRecordingDuration()
    {
        Anchor(CameraRecordingHookCode.DurationSite, CameraRecordingHookCode.DurationOriginal);
        Anchor(CameraRecordingHookCode.ProgressSite, CameraRecordingHookCode.ProgressOriginal);
        Anchor(CameraRecordingHookCode.SavingSite, CameraRecordingHookCode.SavingOriginal);
        _range(_module + 0x39BF918, 4, false);
        float limit = BitConverter.ToSingle(Read(_module + 0x39BF918, 4));
        if (!float.IsFinite(limit) || limit <= 0 || limit > 43200)
            throw new InvalidDataException("原生录制时长上限尚未就绪或布局已变化。");
    }
    [CameraInterface("rotation", "全局镜头旋转")]
    private void ValidateRotation()
    {
        Anchor(CameraRotationHookCode.Site, CameraRotationHookCode.Original);
        Anchor(0x1929CF9, "C5FC108680010000C5FC1180F0000000");
        Anchor(0x1929EC4, "E8D73671FE"); Anchor(0x1929EFB, "E8603771FE");
    }
    [CameraInterface("players", "场景人物列表与幕布")]
    private void ValidatePlayers()
    {
        Anchor(0x1BB71F0, "554889E50FB781E00A010083E0186683F8080F94C05DC3");
        Anchor(0x1BAC6B4, "4981C4600D01004981FCA04A4200");
        Anchor(0x1BB1D00, "554889E54885D20F8426010000488B81D04A4200");
        Anchor(CameraSubjectStencilExperiment.Site, CameraSubjectStencilExperiment.Original);
        Anchor(CameraSubjectStencilExperiment.Site - 8, "B8010000000F44C2");
        if(CameraSubjectStencilExperiment.IncludeExperimentalProps)ValidateSubjectProps();
        ValidateCoverage();
    }
    // Coverage may already own its call site when the prop hook is installed.
    // Check every prop dependency without inspecting that independently owned site.
    internal void ValidateSubjectProps()
    {
        Anchor(CameraSubjectPropStencil.Site,CameraSubjectPropStencil.Original);
        foreach(var item in CameraSubjectPropStencil.Dependencies)Anchor(item.Rva,item.Bytes);
    }
    private void ValidateCoverage()
    {
        Anchor(CameraSubjectUniformObservation.Site, CameraSubjectUniformObservation.Original);
        Anchor(0x1FD678E, "4889DA4D89F1C5F877");
    }
}
