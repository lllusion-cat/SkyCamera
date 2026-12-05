#nullable enable
using System.Windows.Threading;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraPage
{
    private CameraUserConfigStore? _configStore;
    private CameraUserPreferences _savedPreferences = new();
    private CameraUserPreferences? _pendingPreferences;
    private readonly DispatcherTimer _configTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    internal string ConfigPath => _configStore?.FilePath ?? "";
    internal string ConfigNotice { get; private set; } = "相机参数自动保存；新账号的功能开关仍默认关闭。";
    internal void ConfigureUserStore(CameraUserConfigStore store)
    {
        _configStore = store; _savedPreferences = store.Load();
        if (store.Error.Length > 0) ConfigNotice = store.Error;
        _configTimer.Tick += (_, _) => FlushConfig();
    }
    private static CameraUserPreferences Preferences(Workspace w) => new CameraUserPreferences {
        Aspect = w.LastAspect, Filter = w.LastFilter, Guides = w.LastGuides, FilterStrength = w.FilterStrength,
        GameFps = w.GameFps, RecordingFps = w.RecordingFps, Professional = w.Professional, Quality = w.Quality,
        Orbit = w.Orbit, Motion = w.Motion, Zoom = w.Zoom, Rotation = w.Rotation,
        SubjectColor = w.SubjectRequest.Color, SubjectOutline = w.SubjectRequest.Outline
    }.Normalize();
    private void LoadPreferences(Workspace w)
    {
        var p = _savedPreferences;
        w.LastAspect = p.Aspect; w.LastFilter = p.Filter; w.LastGuides = p.Guides; w.FilterStrength = p.FilterStrength;
        w.GameFps = p.GameFps; w.RecordingFps = p.RecordingFps; w.Professional = p.Professional;
        w.Quality = p.Quality; w.Orbit=p.Orbit;w.OrbitPreview=null;w.Motion = p.Motion; w.Zoom = p.Zoom; w.Rotation = p.Rotation;
        w.SubjectRequest = w.SubjectRequest with { Color = p.SubjectColor, Outline = p.SubjectOutline };
        w.RouteTargetDistance = p.Motion.FocusDistance; w.ConfigBaseline = p;
    }
    private void ObservePreferences()
    {
        if (_configStore == null || _workspace is not { Running: true, Injected: true, Stopping: false } w) return;
        var current = Preferences(w);
        if (current == w.ConfigBaseline) return;
        w.ConfigBaseline = current; _pendingPreferences = current;
        _configTimer.Stop(); _configTimer.Start();
    }
    internal void FlushConfig()
    {
        _configTimer.Stop();
        if (_configStore == null || _pendingPreferences == null) return;
        try {
            _configStore.Save(_pendingPreferences); _savedPreferences = _pendingPreferences; _pendingPreferences = null;
            ConfigNotice = "Config 已自动保存；下次启动恢复参数，功能需手动启用。";
        } catch (Exception ex) { ConfigNotice = "配置未保存：" + ex.Message; SkyCameraDebug.Exception("config.save-failed", ex); }
    }
    internal void ExportConfig(string path)
    {
        var value = _workspace != null ? Preferences(_workspace) : _savedPreferences;
        CameraConfigDocument.Create(value, AppInformation.Version).Write(path, AppInformation.Version);
    }
    internal void ImportConfig(string path)
    {
        if (_workspaces.Values.Any(w => w.Running || w.Controller != null))
            throw new InvalidOperationException("请先关闭各账号的相机注入，再导入配置。");
        var value = CameraConfigDocument.Read(path, AppInformation.Version);
        // Parse and validate completely before replacing the saved profile.
        _configStore?.Save(value, replace: true); _savedPreferences = value;
        _pendingPreferences = null; _configTimer.Stop();
        foreach (var w in _workspaces.Values) LoadPreferences(w);
        ConfigNotice = "配置已导入；已恢复参数，所有功能保持关闭。"; Refresh();
    }
    internal void ResetUserConfig(CameraConfigArea area)
    {
        var w = _workspace;
        if (w is { Stopping: true } || w is { ShotBusy: true } || w is { RouteBusy: true }
            || w is { RouteStarting: true } || w?.RouteProgress.Active == true || w!=null&&OrbitOccupies(w))
            throw new InvalidOperationException("请先停止轨迹播放并等待当前机位操作完成，再恢复默认值。");
        var value = (w == null ? _savedPreferences : Preferences(w)).Reset(area).Normalize();
        // Persist before changing live requests. A failed write leaves the account untouched.
        _configStore?.Save(value);
        _configTimer.Stop(); _pendingPreferences = null; _savedPreferences = value;
        bool Includes(CameraConfigArea part) => area == CameraConfigArea.All || area == part;
        if (w != null) {
            if (Includes(CameraConfigArea.Enhancement)) { w.Rotation = value.Rotation; w.WideAngleRequested = false; w.DroneDetachRequested = false; w.DronePoseRequested = false; }
            if (Includes(CameraConfigArea.Filters)) {
                w.LastAspect = value.Aspect; w.AspectRequested = CameraAspect.Native;
                w.LastFilter = value.Filter; w.FilterRequested = CameraFilter.None; w.FilterStrength = value.FilterStrength;
            }
            if (Includes(CameraConfigArea.Professional)) w.Professional = value.Professional with { Guides = w.Professional.Guides };
            if (Includes(CameraConfigArea.Guides)) { w.LastGuides = value.Guides; w.Professional = w.Professional with { Guides = CameraGuides.None }; }
            if (Includes(CameraConfigArea.Quality)) w.Quality = value.Quality;
            if (Includes(CameraConfigArea.Display)) {
                ClearSubject(w,"已恢复画面表现默认值；幕布已关闭。");
                w.SubjectRequest = w.SubjectRequest with { Color = value.SubjectColor, Outline = value.SubjectOutline };
                w.GameFps = value.GameFps; w.RecordingFps = value.RecordingFps;
                w.GameFpsRequested = w.RecordingRequested = false; w.Quality = w.Quality with { SceneResolution = false };
            }
            if (Includes(CameraConfigArea.Motion)) {
                w.Orbit=new();w.OrbitEnabled=false;w.OrbitPreview=null;w.Motion = value.Motion; w.Zoom = value.Zoom; w.RouteTargetDistance = value.Motion.FocusDistance;
                w.FocusPoint = w.FocusDraft = w.FocusDraftOrigin = null; w.Focus = CameraFocusStatus.Off;
                w.Players.Enable(w.Players.Owner, false); PublishPlayerRequest(w);
            }
            w.ConfigBaseline = Preferences(w);
        }
        ConfigNotice = "已恢复默认参数并关闭对应效果；保留轨迹、关键帧、机位、目录及快捷键。";
        Refresh();
    }
    private void ResetEnhancementClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        try { ResetUserConfig(CameraConfigArea.Enhancement); ResetNoticeText.Text = ConfigNotice; }
        catch (Exception ex) { ConfigNotice = ex.Message; ResetNoticeText.Text = ex.Message; }
    }
}
