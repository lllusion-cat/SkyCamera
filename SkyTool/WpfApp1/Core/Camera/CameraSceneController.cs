using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal sealed class CameraSceneCapacityException(string message) : InvalidOperationException(message);

internal sealed partial class CameraSceneController(ActivityMemory memory, string imagePath)
{
    internal const int BindSite = 0x1FD62C9, CreateSite = 0x1FD565C;
    internal static readonly byte[] BindOriginal = Convert.FromHexString("488B4E0831D2FF154B4B0A03");
    internal static readonly byte[] CreateOriginal = Convert.FromHexString("FF154E590A03");
    private static readonly Dictionary<string, string> Sources = new()
    {
        ["Tonemap_p3_display"] = "BBDC3D6FDE85CB0FD98C00E427DB0B4CD6FB6842B7872A01F9502B32BE672770",
        ["Tonemap_p3_display_pq"] = "39D1DFCDBDBCF57EF921DF713B5BE7FCE6D47E8B13F11A2A2D3B2E6BACA8D089",
        ["Tonemap_p3_linear"] = "F8B0AF669BBD73035664B28F20115C3D4D3D420D89743D2A972C121A267ED3E9",
        ["Tonemap_p3_dci"] = "B6610ACA523C32D5A9BB597233F46AFAD95327D835C8B5FA535856814403C23A",
        ["Tonemap_rec2020_pq"] = "A6B54F212356621DD8110EF07C3C5E1C7B5E9FAAA314D5E5496469B625CECA50",
        ["Tonemap_rec709_sRGB"] = "2330B36BCAC86CEDB966CF7E42EEDB2C8C74E04D36A4FDB6567D1306AF6889E4",
        ["Tonemap_rec709"] = "D3648071B953D27D1BF11F5ED23C9B976ACC6E6AD0A1856C66AF7B6BD7603778",
        ["Tonemap_screenshot"] = "AB3C86E13B15877CA203F8697D967CB66D17D3E22E8B21D859C620DC12D3C6C8",
        ["Tonemap_screenshot_uirecord"] = "0D8115A7FC6219191D2E9EDFD239871EC58333C276E6340F5E491FC50D7AC888",
        ["Tonemap_screenshot_hdr"] = "4A5571C343BB243A248755004288276C30ECDB879B084F572AEE6ACAAE94F5E4",
        ["Tonemap_screenshot_uirecord_hdr"] = "4FC693F6B05163841BD57EF9C1DE7B7F4B60F59CFC98EE1EBFCDC03D39DCD17A",
        ["Tonemap_movie"] = "9746722F727689378CF6F0F8119AA315EA8A466438DFABA1F82ECD4735088F90",
        ["Tonemap_movie_hdr"] = "4A5571C343BB243A248755004288276C30ECDB879B084F572AEE6ACAAE94F5E4",
        ["Tonemap_movie_uirecord"] = "9C446BCFFD91476691D12E5D7CE9973B96F6EE73C804549AC8663ABA90949B1B",
        ["Tonemap_movie_uirecord_hdr"] = "4FC693F6B05163841BD57EF9C1DE7B7F4B60F59CFC98EE1EBFCDC03D39DCD17A",
        ["Tonemap_movie_uirecord_rgb"] = "0D8115A7FC6219191D2E9EDFD239871EC58333C276E6340F5E491FC50D7AC888",
        ["Tonemap_movie_uirecord_rgb_hdr"] = "0ABE140F884CD06B55395D8F3DAA65F3DEB86F1212BE1963A3201BDAFA2144FC"
    };
    private readonly Dictionary<int, string> _programs = new();
    private readonly Dictionary<(int, long, int, int, CameraAspect, CameraFilter, int, CameraProfessional, CameraPhotoQuality, CameraFocusMarker), long> _configs = new();
    private readonly Dictionary<(int, long, int, int, string), long> _shaderConfigs = new();
    private readonly Dictionary<string, long> _sets = new();
    private readonly Dictionary<string, byte[]> _sourceCode = new();
    private readonly List<long> _configPages = new();
    private long _configPage;
    private long _cave, _context, _player, _renderer, _backend;
    internal const int ConfigStart = (CameraSceneLayout.CodeBytes + CameraSceneLayout.StateBytes + 4095) & ~4095;
    private int _nextConfig = ConfigStart, _requestedStrength;
    private long _strengthChanged;
    private CameraProfessional _requestedProfessional = CameraProfessional.Default;
    private CameraPhotoQuality _requestedQuality = CameraPhotoQuality.Default;
    private (int, int, CameraAspect, CameraFilter, int, CameraProfessional, CameraPhotoQuality, CameraFocusMarker, long, CameraSubjectColor, CameraSubjectOutline)? _deferredSettings;
    private string _deferredNotice;
    internal const int Capacity = 32 * 1024 * 1024;
    internal const int MaxConfigPages = 4;
    private byte[] _bindJump, _createCall;
    private bool _bindInstalled, _createInstalled, _attempted, _everInstalled;
    internal string AdjustmentNotice { get; private set; }
    internal long Applied => _cave == 0 ? 0 : BitConverter.ToInt64(memory.Read(State + 72, 8));
    internal bool CurrentApplied => _cave != 0 && memory.Int32(State + 56) == 1
        && (BitConverter.ToInt64(memory.Read(State + 80, 8)) == BitConverter.ToInt64(memory.Read(State + 168, 8))
            || BitConverter.ToInt64(memory.Read(State + CameraSceneLayout.MarkerConfig, 8)) == BitConverter.ToInt64(memory.Read(State + 168, 8))
            || BitConverter.ToInt64(memory.Read(State + CameraSceneLayout.RecordingConfig, 8)) == BitConverter.ToInt64(memory.Read(State + 168, 8)))
        && unchecked((ulong)(Environment.TickCount64 - BitConverter.ToInt64(memory.Read(State + 176, 8)))) < 1500;
    private long State => _cave + CameraSceneLayout.CodeBytes;
    internal object ReadDiagnostics()
    {
        if (_cave == 0) return null;
        long Q(int offset) => BitConverter.ToInt64(memory.Read(State + offset, 8));
        return new { Cave = _cave, Enabled = memory.Int32(State + 56), Error = memory.Int32(State + 60),
            Binds = Q(64), Applied = Q(72), Busy = memory.Int32(State + 96), CacheCount = memory.Int32(State + 100),
            CacheLimit = memory.Int32(State + CameraSceneLayout.PipelineLimit),
            Eligible = Q(6328), ConfigMiss = Q(6344), LockMiss = Q(6352), LastFrame = memory.Int32(State + 6376),
            BuildPhase = memory.Int32(State + CameraSceneLayout.BuildPhase),
            BuildStarted = Q(CameraSceneLayout.BuildStarted), BuildFinished = Q(CameraSceneLayout.BuildFinished),
            BuildThread = Q(CameraSceneLayout.BuildThread),
            MarkerGpuFailed=memory.Int32(State+CameraSceneLayout.MarkerGpu+4),
            MarkerGpuLayouts=memory.Int32(State+CameraSceneLayout.MarkerGpu+352),
            PhotoBinds=Q(24864),PhotoEligible=Q(24872),PhotoApplied=Q(24880),
            PhotoPending=Q(24888),PhotoAge=Q(24896),PhotoConfigAtBind=Q(24904),PhotoFrameAtBind=Q(24912),PhotoClock=Q(24920),
            SubjectDisplay=SubjectSample(0),SubjectPhoto=SubjectSample(1),SubjectRecording=SubjectSample(2),
            SubjectRecordingBinds=Q(CameraSceneLayout.RecordingBinds),SubjectRecordingApplied=Q(CameraSceneLayout.RecordingApplied),
            CaptureProgramBinds=CaptureProgramBinds() };
        object SubjectSample(int index){int start=CameraSceneLayout.SubjectSamples+index*16;
            return new{Status=memory.Int32(State+start),Frame=memory.Int32(State+start+4),MaskFrame=memory.Int32(State+start+8)};}
        object CaptureProgramBinds(){byte[] data=memory.Read(State+24928,4096);
            return Enumerable.Range(0,1024).Select(i=>new{Program=i,Name=_programs.GetValueOrDefault(i),Count=BitConverter.ToUInt32(data,i*4)}).Where(p=>p.Count!=0).ToArray();}
    }
    private static bool IsPhoto(string name) => name.StartsWith("Tonemap_screenshot", StringComparison.Ordinal);
    private static bool IsMovie(string name) => name.StartsWith("Tonemap_movie", StringComparison.Ordinal);
    private static bool IsDisplay(string name) => !IsPhoto(name) && !IsMovie(name);
    private void Require(long at, byte[] expected)
    {
        if (!memory.Read(at, expected.Length).SequenceEqual(expected)) throw new InvalidDataException("原生场景合成指令校验失败");
    }
    internal static byte[] BindThunk(long state, long entry, long continuation)
    {
        var b = new List<byte>(Convert.FromHexString("4883EC308B4504894424204989D94989F84889F248B9"));
        b.AddRange(BitConverter.GetBytes(state)); b.AddRange(new byte[] { 0x48, 0xB8 }); b.AddRange(BitConverter.GetBytes(entry));
        b.AddRange(Convert.FromHexString("FFD04883C430FF2500000000")); b.AddRange(BitConverter.GetBytes(continuation)); return b.ToArray();
    }
    internal static byte[] CreateThunk(long state, long entry)
    {
        var b = new List<byte>(Convert.FromHexString("4883EC38488B4424604889442420488B442468488944242848B8"));
        b.AddRange(BitConverter.GetBytes(state)); b.AddRange(Convert.FromHexString("488944243048B8")); b.AddRange(BitConverter.GetBytes(entry));
        b.AddRange(Convert.FromHexString("FFD04883C438C3")); return b.ToArray();
    }
    private void Install(long context, long player)
    {
        if (_bindInstalled && _createInstalled) return;
        if (_attempted) throw new InvalidOperationException("场景遮罩安装未完成，请关闭注入后重试");
        _attempted = true; long module = memory.ModuleBase;
        if (512 + CameraSceneNativeCode.Bytes.Length > CameraSceneLayout.CodeBytes)
            throw new InvalidDataException("场景辅助代码超出执行页");
        Require(module + BindSite, BindOriginal); Require(module + CreateSite, CreateOriginal);
        Require(module + 0x202CD5B, Convert.FromHexString("488D159BD87F014889F1FF153DE0040348890526E30403"));
        Require(module + 0x1FD4EC0, Convert.FromHexString("5541574156415541545657534881ECF8030000"));
        Require(module+0x1FC3CB0,Convert.FromHexString("4C8DB340200000488B8B301E0000"));
        Require(module+0x1FC940D,Convert.FromHexString("8B8190210000486BC05883BC0160220000FF"));
        foreach(var (rva,bytes) in new (long,string)[]{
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
            (0x202F25A,"488D15B6B37A014889F1FF153EBB0403488905E7BE0403")})Require(module+rva,Convert.FromHexString(bytes));
        _context = context; _player = player; _renderer = memory.Pointer(context + 0x1C0); _backend = memory.Pointer(_renderer + 0x1840);
        if (memory.Pointer(module + 0x4868340) != _backend || memory.Pointer(_backend) != module + 0x24D6560)
            throw new InvalidDataException("当前图形后端未支持原生场景遮罩");
        int count = memory.Int32(_backend + 0xF40);
        if (count is < 1 or > 4096) throw new InvalidDataException("原生着色器列表无效");
        long pool = memory.Pointer(_backend + 0xF48);
        byte[] entries = memory.Read(pool, checked(count * 0x1A8)), bits = memory.Read(memory.Pointer(_backend + 0xF50), (count + 31) / 32 * 4);
        for (int i = 0; i < count; i++)
        {
            if ((bits[i / 8] & (1 << (i % 8))) == 0) continue;
            long namePointer = BitConverter.ToInt64(entries, i * 0x1A8);
            if (namePointer < 65536) continue;
            byte[] name = memory.Read(namePointer, 64); int end = Array.IndexOf(name, (byte)0);
            if (end > 0 && Sources.ContainsKey(Encoding.ASCII.GetString(name, 0, end)))
                _programs.Add(i, Encoding.ASCII.GetString(name, 0, end));
        }
        if (_programs.Count(p => IsDisplay(p.Value)) != 7 || _programs.Count(p => IsPhoto(p.Value)) != 4
            || _programs.Count(p => IsMovie(p.Value)) != 6) throw new InvalidDataException("显示合成着色器布局未通过校验");
        _cave = memory.AllocateNear(module + BindSite, Capacity);
        _configPage = _cave;
        byte[] data = new byte[_nextConfig - CameraSceneLayout.CodeBytes];
        void Q(int at, long value) => BitConverter.GetBytes(value).CopyTo(data, at);
        Q(0, 0x534B5946524F5354); Q(8, module); Q(16, context); Q(24, player); Q(32, _renderer); Q(40, _backend);
        Q(88, memory.ResolveTickCount64()); BitConverter.GetBytes(-1).CopyTo(data, 128); BitConverter.GetBytes(7).CopyTo(data, 132);
        BitConverter.GetBytes(CameraSceneLayout.InitialPipelineCapacity).CopyTo(data, CameraSceneLayout.PipelineLimit);
        BitConverter.GetBytes(-1).CopyTo(data, CameraSceneLayout.PhotoPrograms);
        for (int i = 1; i < 4; i++) BitConverter.GetBytes(-1).CopyTo(data, CameraSceneLayout.PhotoPrograms + 4 * i);
        int index = 0, photos = 0, movies = 0;
        foreach (var program in _programs)
            BitConverter.GetBytes(program.Key).CopyTo(data, IsMovie(program.Value) ? CameraSceneLayout.MoviePrograms + 4 * movies++ : IsPhoto(program.Value)
                ? CameraSceneLayout.PhotoPrograms + 4 * photos++ : 136 + 4 * index++);
        memory.Write(State, data); memory.Write(_cave + 512, CameraSceneNativeCode.Bytes);
        memory.Write(_cave, BindThunk(State, _cave + 512 + CameraSceneNativeCode.Bind, module + BindSite + BindOriginal.Length));
        memory.Write(_cave + 128, CreateThunk(State, _cave + 512 + CameraSceneNativeCode.Create)); memory.MakeExecutable(_cave, CameraSceneLayout.CodeBytes);
        _bindJump = CameraAspectHookCode.Jump(module + BindSite, _cave, BindOriginal.Length);
        _createCall = CameraAspectHookCode.Jump(module + CreateSite, _cave + 128, CreateOriginal.Length); _createCall[0] = 0xE8;
        _createInstalled = _everInstalled = true; memory.Patch(module + CreateSite, CreateOriginal, _createCall);
        _bindInstalled = true; memory.Patch(module + BindSite, BindOriginal, _bindJump);
    }
    internal void Update(CameraAspect aspect, long context, long player, bool inCamera, int filterStrength = 0, long photoMailbox = 0,
        CameraFilter filter = CameraFilter.OldMovie, CameraProfessional professional = null, CameraPhotoQuality quality = null, long focusShared = 0, bool targetSeeThrough = false,
        bool routeVisuals = false, bool showTarget = true, long subjectSelection = 0, CameraSubjectColor subjectColor = CameraSubjectColor.Green,
        CameraSubjectOutline subjectOutline = CameraSubjectOutline.None)
    {
        AdjustmentNotice = null;
        professional = CameraProfessional.Validate(professional);
        quality = CameraPhotoQuality.Validate(quality);
        filterStrength = CameraFilters.Effective(filter, filterStrength);
        if (filterStrength == 0) filter = CameraFilter.None;
        bool highlight = focusShared != 0;
        var marker = CameraFocusMarker.Read(memory, focusShared, context, player);
        if (marker != null) marker = marker with { X=0,Y=0,Z=0,Revision=0,Scene=0,SeeThrough = targetSeeThrough,Dynamic=true,RouteVisuals=routeVisuals,ShowTarget=showTarget };
        if (subjectSelection!=0) {marker=null;highlight=false;focusShared=0;}
        if (aspect == CameraAspect.Native && filterStrength == 0 && !professional.Active && !quality.Enabled && !highlight && subjectSelection==0 || !inCamera) { Disarm(); return; }
        Install(context, player);
        // Turning the marker off must take effect even if grading is debounced
        // or retained at its cache limit. The focus allocation stays account-local.
        memory.Write(State + CameraSceneLayout.FocusShared, BitConverter.GetBytes(focusShared));
        if ((filterStrength > 0 || professional.PhotoAdjustments || professional.HasEffect || quality.Enabled) && _programs.Count(p => IsPhoto(p.Value)) < 4)
            throw new InvalidDataException("原生照片合成着色器尚未就绪，滤镜暂缓");
        if (context != _context || player != _player || memory.Pointer(context + 0x1C0) != _renderer || memory.Pointer(_renderer + 0x1840) != _backend)
            throw new InvalidDataException("渲染对象已切换，请关闭注入后重试");
        Require(memory.ModuleBase + BindSite, _bindJump); Require(memory.ModuleBase + CreateSite, _createCall);
        int error = memory.Int32(State + 60);
        if (error != 0 && error != 14) throw new InvalidDataException($"原生场景遮罩创建失败 ({error})");
        if(highlight&&memory.Int32(State+CameraSceneLayout.MarkerGpu+4)!=0)
            AdjustmentNotice="空间标记 GPU 资源创建失败，已保留拍摄比例与调色；请关闭注入后重试。";
        // Capacity only grows; immutable entries and recorded command buffers
        // keep their original addresses. Never clear native errors externally.
        ExpandPipelineCapacity(highlight);
        long window = memory.Pointer(context + 0x90); float wf = memory.Float(window + 0xBC0), hf = memory.Float(window + 0xBC4);
        if (!float.IsFinite(wf) || !float.IsFinite(hf) || wf is < 8 or > 16384 || hf is < 8 or > 16384)
            throw new InvalidDataException("场景取景尺寸无效");
        int w = (int)wf, h = (int)hf;
        (int Width, int Height) photoSize = (w, h);
        if (quality.Enabled)
        {
            float pw = memory.Float(window + 0xB78), ph = memory.Float(window + 0xB7C);
            if (!float.IsFinite(pw) || !float.IsFinite(ph) || pw is < 8 or > 16384 || ph is < 8 or > 16384)
                throw new InvalidDataException("原生照片渲染尺寸无效");
            photoSize = quality.RenderSize((int)pw, (int)ph);
        }
        var requestedSettings = (w, h, aspect, filter, filterStrength, professional, quality, marker, subjectSelection, subjectColor, subjectOutline);
        if (_deferredSettings.HasValue && _deferredSettings.Value == requestedSettings)
        {
            RetainPublication(_deferredNotice); return;
        }
        if (filterStrength != _requestedStrength || professional != _requestedProfessional || quality != _requestedQuality) { _requestedQuality = quality; _requestedProfessional = professional; _requestedStrength = filterStrength; _strengthChanged = Environment.TickCount64; }
        // Wait briefly for a moving slider to settle instead of compiling a new
        // native pipeline for every mouse packet. Never publish half a config set.
        if ((filterStrength > 0 || professional.Active || quality.Enabled) && memory.Int32(State + 56) == 1 && Environment.TickCount64 - _strengthChanged < 180)
        {
            memory.Write(State + 48, BitConverter.GetBytes(Environment.TickCount64)); return;
        }
        long pool = memory.Pointer(_backend + 0xF48);
        try
        {
            var configs = _programs.Where(p => !IsMovie(p.Value) && (!IsPhoto(p.Value) || filterStrength > 0 || professional.PhotoAdjustments || professional.HasEffect || quality.Enabled || subjectSelection!=0))
                .Select(p => EnsureConfig(p.Key, p.Value, memory.Pointer(pool + p.Key * 0x1A8L + 0x88), IsPhoto(p.Value) ? photoSize.Width : w, IsPhoto(p.Value) ? photoSize.Height : h,
                    aspect, filterStrength, filter, IsPhoto(p.Value) ? professional.ForPhoto : professional, quality)).ToArray();
            long set = EnsureSet(configs, quality: quality), markedSet = 0;
            if(subjectSelection!=0)set=SubjectSet(configs,set,subjectSelection,subjectColor,outline:subjectOutline);
            long recordingSet=0;
            if(subjectSelection!=0){
                var moviesConfigs=_programs.Where(p=>IsMovie(p.Value)).Select(p=>EnsureConfig(p.Key,p.Value,memory.Pointer(pool+p.Key*0x1A8L+0x88),w,h,
                    CameraAspect.Native,filterStrength,filter,professional,CameraPhotoQuality.Default)).ToArray();
                recordingSet=SubjectSet(moviesConfigs,EnsureSet(moviesConfigs),subjectSelection,subjectColor,outline:subjectOutline);
            }
            if (marker != null)
                markedSet = EnsureSet(_programs.Where(p => IsDisplay(p.Value))
                    .Select(p => EnsureConfig(p.Key, p.Value, memory.Pointer(pool + p.Key * 0x1A8L + 0x88), w, h,
                        aspect, filterStrength, filter, professional, quality, marker)).ToArray(), marker, quality);
            // Publish all display programs together. The render threads only read
            // immutable tables and do not depend on the 100 ms external poll.
            memory.Write(State + CameraSceneLayout.RecordingConfig, BitConverter.GetBytes(recordingSet));
            memory.Write(State + 80, BitConverter.GetBytes(set));
            // A read can overlap a native focus update. Keep its immutable
            // geometry until a complete capture is available; native binding
            // still checks status, revision, XYZ and scene every frame.
            if (marker != null || !highlight)
            {
                memory.Write(State + CameraSceneLayout.MarkerConfig, BitConverter.GetBytes(markedSet));
                memory.Write(State + CameraSceneLayout.MarkerBase, BitConverter.GetBytes(set));
            }
            if (photoMailbox != 0)
            {
                memory.Write(State + CameraSceneLayout.PhotoMailbox, BitConverter.GetBytes(photoMailbox));
                if (BitConverter.ToInt64(memory.Read(photoMailbox + 88, 8)) != State)
                    memory.Write(photoMailbox + 88, BitConverter.GetBytes(State));
            }
            memory.Write(State + 48, BitConverter.GetBytes(Environment.TickCount64));
            memory.Write(State + 56, BitConverter.GetBytes(1));
        }
        catch (CameraSceneCapacityException ex)
        {
            // Nothing selects a partially prepared set. Keep the existing
            // immutable publication and heartbeat instead of disarming ratios,
            // filters and every professional adjustment on a budget boundary.
            _deferredSettings = requestedSettings; _deferredNotice = ex.Message;
            RetainPublication(ex.Message);
        }
    }
    private long EnsureSet(long[] configs, CameraFocusMarker marker = null, CameraPhotoQuality quality = null)
    {
        if(configs.Length>16)throw new InvalidDataException("合成配置超过原生表容量。");
        int renderPercent = quality?.Enabled == true ? quality.RenderPercent : 0;
        bool sceneResolution = quality?.Enabled == true && quality.SceneResolution;
        string key = string.Join(",", configs) + $"/quality:{renderPercent}/{sceneResolution}" + (marker == null ? "" : $"/{marker.Revision}/{marker.Scene}");
        if (_sets.TryGetValue(key, out long set)) return set;
        var table = new byte[160]; BitConverter.GetBytes(configs.Length).CopyTo(table, 0);
        // The header's reserved word travels with the immutable publication.
        // Shutter scale and JPEG quality must match the selected photo shaders,
        // including while sliders are debounced or a cache limit retains a set.
        BitConverter.GetBytes(renderPercent).CopyTo(table, 4);
        if(marker?.Dynamic==true)BitConverter.GetBytes(unchecked((int)0x80000000)).CopyTo(table,4);
        BitConverter.GetBytes(sceneResolution ? 1 : 0).CopyTo(table, 156);
        for (int i = 0; i < configs.Length; i++) BitConverter.GetBytes(configs[i]).CopyTo(table, 8 + 8 * i);
        if (marker != null)
        {
            BitConverter.GetBytes(marker.X).CopyTo(table, 136); BitConverter.GetBytes(marker.Y).CopyTo(table, 140);
            BitConverter.GetBytes(marker.Z).CopyTo(table, 144); BitConverter.GetBytes(marker.Revision).CopyTo(table, 148);
            BitConverter.GetBytes(marker.Scene).CopyTo(table, 152);
        }
        Reserve(table.Length); set = ConfigPage + _nextConfig;
        memory.Write(set, table); _nextConfig += table.Length; _sets.Add(key, set);
        return set;
    }
    private long ConfigPage => _configPage == 0 ? _cave : _configPage;
    private int PipelineCapacity
    {
        get
        {
            int limit = memory.Int32(State + CameraSceneLayout.PipelineLimit);
            if (limit == 0) return CameraSceneLayout.InitialPipelineCapacity;
            if (limit < CameraSceneLayout.InitialPipelineCapacity || limit > CameraSceneLayout.MaxPipelineCapacity
                || limit % CameraSceneLayout.InitialPipelineCapacity != 0)
                throw new InvalidDataException("调色管线缓存容量校验失败");
            return limit;
        }
    }
    private void ExpandPipelineCapacity(bool highlight)
    {
        int count = memory.Int32(State + 100), limit = PipelineCapacity;
        if (count < 0 || count > limit) throw new InvalidDataException("调色管线缓存计数校验失败");
        int needed = _programs.Count + (highlight ? _programs.Count(p => !IsPhoto(p.Value)) : 0);
        if (count > limit - needed && limit < CameraSceneLayout.MaxPipelineCapacity)
            memory.Write(State + CameraSceneLayout.PipelineLimit,
                BitConverter.GetBytes(Math.Min(limit + CameraSceneLayout.InitialPipelineCapacity, CameraSceneLayout.MaxPipelineCapacity)));
    }
    private void RetainPublication(string message)
    {
        AdjustmentNotice = message;
        memory.Write(State + 48, BitConverter.GetBytes(Environment.TickCount64));
        // Leaving camera mode disarms selection. A validated return to the same
        // owner may re-enable an existing complete publication without allocating.
        long previous = BitConverter.ToInt64(memory.Read(State + 80, 8));
        if (_sets.Values.Contains(previous)) memory.Write(State + 56, BitConverter.GetBytes(1));
    }
    private void Reserve(int bytes)
    {
        if (bytes < 1 || bytes > Capacity) throw new InvalidDataException("调色配置大小无效");
        if (_nextConfig <= Capacity - bytes) return;
        if (_configPages.Count >= MaxConfigPages - 1)
            throw new CameraSceneCapacityException("调色配置缓存已达安全上限，保持上一设置；可复用已缓存效果");
        long page;
        try { page = memory.AllocateNear(memory.ModuleBase + BindSite, Capacity); }
        catch (NearAllocationException ex)
        { throw new CameraSceneCapacityException("调色缓存扩容失败，保持上一设置：" + ex.Message); }
        _configPages.Add(page); _configPage = page; _nextConfig = 0;
    }
    private long EnsureConfig(int program, string name, long fragment, int w, int h, CameraAspect aspect, int filterStrength, CameraFilter filter, CameraProfessional professional, CameraPhotoQuality quality, CameraFocusMarker marker = null)
    {
        if (IsPhoto(name)) marker = null;
        var key = (program, fragment, w, h, aspect, filter, filterStrength, professional, quality, marker);
        if (_configs.TryGetValue(key, out long config)) return config;
        if (fragment < 65536) throw new InvalidDataException("原生场景着色器尚未就绪");
        if (!_sourceCode.TryGetValue(name, out byte[] source))
        {
            using var pak = ZipFile.OpenRead(Path.Combine(Path.GetDirectoryName(imagePath), "pak", "initial.pak"));
            source = ReadVerifiedSource(pak, name);
            // Keep only verified immutable bytes; a slider move need not reopen the game package nine times.
            _sourceCode.Add(name, source);
        }
        byte[] shader = CameraSceneShader.Build(source, CameraAspects.Crop(w, h, IsPhoto(name) ? CameraAspect.Native : aspect), w, h, filterStrength, filter, professional, CameraAspects.Crop(w, h, aspect), quality, marker);
        var shaderKey = (program, fragment, w, h, Convert.ToHexString(SHA256.HashData(shader)));
        // Grid/ratio or inactive controls may change a request without changing
        // a program's actual shader. Share its immutable configuration/pipeline.
        if (_shaderConfigs.TryGetValue(shaderKey, out config))
        {
            RememberConfig(); return config;
        }
        if (memory.Int32(State + 100) > PipelineCapacity - _programs.Count)
            throw new CameraSceneCapacityException("调色管线缓存已达安全上限，保持上一设置；可复用已缓存效果");
        int bytes = (32 + shader.Length + 15) & ~15; Reserve(bytes);
        config = ConfigPage + _nextConfig; var blob = new byte[bytes];
        BitConverter.GetBytes(fragment).CopyTo(blob, 0); BitConverter.GetBytes(program).CopyTo(blob, 8); BitConverter.GetBytes(shader.Length).CopyTo(blob, 12);
        BitConverter.GetBytes(w).CopyTo(blob, 16); BitConverter.GetBytes(h).CopyTo(blob, 20); BitConverter.GetBytes(config).CopyTo(blob, 24); shader.CopyTo(blob, 32);
        memory.Write(config, blob); _nextConfig += bytes; _shaderConfigs.Add(shaderKey, config); RememberConfig();
        return config;
        void RememberConfig()
        {
            // This is only a fast request index; evicting it never frees native
            // objects. Content-addressed configurations stay available for reuse.
            if (_configs.Count >= 16384) _configs.Clear();
            _configs[key] = config;
        }
    }
    internal void Disarm() { if (_cave != 0 && !memory.HasExited) memory.Write(State + 56, BitConverter.GetBytes(0)); }
    internal void Restore()
    {
        Disarm(); if (memory.HasExited) return;
        // Detach selection first. A rebuild already executing must retain its
        // create trampoline until it has finished and released the native lock.
        if (_bindInstalled)
        {
            long site = memory.ModuleBase + BindSite;
            if (!memory.Read(site, BindOriginal.Length).SequenceEqual(BindOriginal)) memory.Patch(site, _bindJump, BindOriginal);
            _bindInstalled = false;
        }
        if (_cave != 0)
        {
            for (int i = 0; memory.Int32(State + 96) != 0; i++)
            { if (i == 200) throw new InvalidOperationException("场景管线仍在创建，请稍后重试关闭"); Thread.Sleep(10); if (memory.HasExited) return; }
        }
        if (_createInstalled)
        {
            long site = memory.ModuleBase + CreateSite;
            if (!memory.Read(site, CreateOriginal.Length).SequenceEqual(CreateOriginal)) memory.Patch(site, _createCall, CreateOriginal);
            _createInstalled = false;
        }
        // Recorded Vulkan command buffers can outlive this controller. Keep the
        // bounded immutable pipeline cache and inert code until process exit.
        if (_cave != 0 && !_everInstalled) { memory.FreeUninstalled(_cave); _cave = 0; }
    }
}
