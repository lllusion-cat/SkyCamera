#nullable enable
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraPage : Page, Sky.Camera.Contracts.IShutdownParticipant
{
    string Sky.Camera.Contracts.IShutdownParticipant.Name => "全部相机账号";
    Task<bool> Sky.Camera.Contracts.IShutdownParticipant.StopAsync() => StopAsync();
    private sealed class Workspace(GameProcessIdentity target)
    {
        internal readonly ImageRepairViewModel ImageRepair = new();
        internal Sky.Camera.ReShade.ReShadeController? ReShade;
        internal Sky.Camera.ReShade.ReShadeSettings ReShadePreferences = new();
        internal Task ReShadeDeployment = Task.CompletedTask;
        internal CancellationTokenSource? ReShadeInstallCancellation;
        internal Sky.Camera.ReShade.ReShadeInstallProgress ReShadeInstallProgress = new("");
        internal readonly CompatibilityViewModel Compatibility = new();
        internal readonly GameProcessIdentity Target = target;
        internal string Status = "未注入 · 进入游戏相机后开启注入即可操作";
        internal string ActivationError = "";
        internal bool RestorationFailed;
        internal bool Running, Injected, InCamera, Stopping;
        internal volatile bool DroneRequested, DroneDetachRequested, DronePoseRequested, IconHideRequested, WideAngleRequested, GameFpsRequested;
        internal volatile bool SkatingRequested, SkatingHeadingRequested, SkatingUprightRequested;
        internal bool SkatingActive, SkatingHeadingActive, SkatingUprightActive;
        internal string SkatingNotice = "动作优化已关闭。";
        internal volatile bool RecordingDurationRequested;
        internal volatile int RecordingHours = CameraRecordingDurations.DefaultHours;
        internal volatile int GameFps = CameraRecordingRates.Default;
        internal volatile CameraAspect AspectRequested;
        internal volatile CameraFilter FilterRequested;
        internal CameraAspect LastAspect = CameraAspect.Square;
        internal CameraFilter LastFilter = CameraFilter.OldMovie;
        internal CameraFilter LastEffect = CameraFilter.Impact;
        internal bool FpvRequested;
        internal readonly HistogramSession Histogram = new(target);
        internal CameraGuides LastGuides = CameraGuides.Thirds;
        internal volatile int FilterStrength = CameraFilters.DefaultStrength;
        internal volatile CameraProfessional Professional = CameraProfessional.Default;
        internal volatile CameraPhotoQuality Quality = CameraPhotoQuality.Default;
        internal volatile CameraZoom Zoom = CameraZoom.Default;
        internal volatile CameraMotion Motion = CameraMotion.Default;
        internal volatile CameraRotation Rotation = CameraRotation.Default;
        internal readonly CameraPlayerTrackingSession Players = new();
        internal CameraActorRoster Actors = new();
        internal string? FollowUid;
        internal volatile ScenePlayerEntry? FollowActor;
        internal volatile CameraSubjectRequest SubjectRequest = new();
        internal string[] SubjectIdentities=Array.Empty<string>();
        internal bool SubjectLocked,SubjectActive;
        internal string SubjectNotice="获取场景人物，选中并锁定后开启幕布（实验）。";
        internal volatile CameraPlayerTrackRequest PlayerRequest = new();
        internal int FetchPlayersRequested;
        internal bool PlayerListRequested;
        internal long NextPlayerRead;
        internal string PlayerNotice="开启注入后自动同步演员列表。";
        internal bool PlayerTrackingActive;
        internal volatile bool RoutePreviewPlayers, ManualPreviewPlayers, ManualPreviewVisible, ActorsPreviewVisible;
        internal volatile bool ShowWorldRoute,ShowWorldCameras;
        internal volatile CameraOrbit Orbit=new();
        internal CameraOrbitProgress OrbitProgress=new();
        internal CameraRoute? OrbitPreview;
        internal int PendingOrbit;
        internal bool OrbitEnabled,OrbitBusy,ShowManualRoute,ShowManualCameras;
        internal string OrbitNotice="先开启固定点注视或人物追踪，锁定有效目标后开始环绕。";
        internal CameraSpatialPose? SpatialPose;
        internal CameraRouteTarget? FocusPoint;
        internal volatile CameraRouteTarget? FocusDraft;
        internal CameraRouteTarget? FocusDraftOrigin;
        internal string SpatialNotice="进入无人机取景后显示实时机位。";
        internal volatile int FlightPercent=100;
        internal bool InDrone;
        internal StoryStore? StoryStore;
        internal string StoryError="";
        internal StoryBoard Board=StoryBoard.Create();
        internal readonly List<StoryBoard> StoryUndo=[],StoryRedo=[];
        internal CameraFocusStatus Focus;
        internal CameraFeatureStatus Features;
        internal CameraDroneOwnership DroneOwnership;
        internal bool HiddenNoticePending;
        internal ICameraController? Controller;
        internal IDisposable? Lease;
        internal CancellationTokenSource? Cancellation;
        internal Task Pending = Task.CompletedTask;
        internal readonly SemaphoreSlim CleanupGate = new(1, 1);
        internal CameraRouteStore? RouteStore;
        internal CameraUserPreferences ConfigBaseline = new();
        internal CameraRouteLibrary RouteLibrary=CameraRouteLibrary.Create();
        internal CameraRoute Route=>RouteLibrary.Current.Route;
        internal string TrackName="轨迹 1";
        internal readonly CameraEditHistory<CameraRouteLibrary> RouteHistory=new(SameRouteLibrary);
        internal object? RouteEditSource,RouteEditGroup;
        internal long RouteHistoryRevision;
        internal CameraRouteProgress RouteProgress=new();
        internal Guid? SelectedRoute;
        internal string RouteName="关键帧 1",RouteNotice="按顺序记录无人机关键帧，至少两个点即可试播。",RouteLoadError="";
        internal bool RouteBusy,RouteStarting;
        internal bool RouteTargetHighlight,RouteTargetSeeThrough;
        internal volatile CameraRouteTarget? RouteTargetDraft;
        internal CameraRoute? RouteTargetDraftRoute;
        internal CameraRigCapture? RouteTargetRay;
        internal float RouteTargetDistance=50;
        internal RouteOperation? PendingRoute;
        internal bool MonitorEnabled,MonitorBusy;
        internal ICameraMonitor? MonitorController;
        internal Task MonitorPending = Task.CompletedTask;
        internal string MonitorNotice = "监视未开启。";
    }
    private readonly Dictionary<(int, long, string), Workspace> _workspaces = new();
    private Workspace? _workspace;
    private volatile CameraRotationKeys _rotationKeys=CameraRotationKeys.Default;
    internal void SetRotationKeys(CameraRotationKeys keys)
    {
        keys.Validate();_rotationKeys=keys;
        RotationKeysText.Text=$"{CameraHotkeyManager.Label(keys.Left)} / {CameraHotkeyManager.Label(keys.Right)} 旋转画面，{CameraHotkeyManager.Label(keys.Level)} 回正。游戏窗口位于前台时响应，作用于全局视角、拍照和录像。";
    }
    private bool _updating, _stopping;
    internal event Action? StateChanged;
    internal event Action<GameProcessIdentity>? HiddenDroneEnabled;
    internal bool DroneAvailable => _workspace?.DroneOwnership == CameraDroneOwnership.Owned
        || _workspace?.DroneRequested == true && _workspace.Features.Drone;
    internal bool FollowApplied=>_workspace?.Features.Follow==true;
    internal bool CanUseDrone => GameFrameRate.CanEdit && DroneAvailable;
    internal bool HiddenDroneRequested => _workspace?.DroneRequested == true;
    internal bool InjectionActive => _workspace?.Running == true && _workspace.Injected && !_workspace.Stopping;
    internal CameraDroneOwnership DroneOwnership => _workspace?.DroneOwnership ?? CameraDroneOwnership.Unknown;
    internal bool EnableHiddenDrone()
    {
        if (!GameFrameRate.CanEdit || _workspace == null) return false;
        if (_workspace.DroneOwnership == CameraDroneOwnership.Owned) return false;
        _workspace.DroneRequested = true;
        _workspace.HiddenNoticePending = true;
        Refresh(); return true;
    }
    internal readonly record struct FrameRateState(bool CanEdit, bool Enabled, int Target, string Status);
    internal FrameRateState GameFrameRate => new(
        !_stopping && _workspace?.Running == true && _workspace.Injected && !_workspace.Stopping && !_workspace.RouteBusy,
        _workspace?.GameFpsRequested == true, _workspace?.GameFps ?? CameraRecordingRates.Default,
        _workspace?.Status ?? "请先在右上角选择游戏进程，再到“相机增强”开启注入相机。");
    internal readonly record struct RecordingDurationState(bool CanEdit, bool Enabled, int Hours);
    internal RecordingDurationState RecordingDuration => new(GameFrameRate.CanEdit && _workspace?.GameFpsRequested == true,
        _workspace?.RecordingDurationRequested == true, _workspace?.RecordingHours ?? CameraRecordingDurations.DefaultHours);
    internal void SetRecordingDurationEnabled(bool enabled)
    {
        if (!RecordingDuration.CanEdit) return;
        _workspace!.RecordingDurationRequested = enabled; Refresh();
    }
    internal void SetRecordingDurationHours(int hours)
    {
        if (!RecordingDuration.CanEdit || !CameraRecordingDurations.Hours.Contains(hours)) return;
        _workspace!.RecordingHours = hours; Refresh();
    }
    internal readonly record struct FilterState(bool CanEdit, CameraFilter Filter, int Strength, string Status);
    internal FilterState PhotoFilter => new(GameFrameRate.CanEdit, _workspace?.FilterRequested ?? CameraFilter.None,
        _workspace?.FilterStrength ?? CameraFilters.DefaultStrength, GameFrameRate.Status);
    internal readonly record struct ZoomState(bool CanEdit, CameraZoom Settings);
    internal ZoomState SmoothZoom => new(GameFrameRate.CanEdit, _workspace?.Zoom ?? CameraZoom.Default);
    internal void SetSmoothZoom(CameraZoom settings)
    {
        if (!GameFrameRate.CanEdit) return;
        _workspace!.Zoom = CameraZoom.Validate(settings); Refresh();
    }
    internal readonly record struct MotionState(bool CanEdit, CameraMotion Settings);
    internal MotionState MotionControls => new(GameFrameRate.CanEdit && !RouteActive, _workspace?.Motion ?? CameraMotion.Default);
    internal bool CanRetarget => CanUseDrone && _workspace?.InDrone == true
        && !_workspace.DroneDetachRequested && _workspace.Motion.FixedPoint;
    internal string FocusNotice => !DroneAvailable ? DroneOwnership == CameraDroneOwnership.Unknown ? "无人机拥有状态待确认。" : "当前账号尚未启用无人机。"
        : _workspace?.Motion.FixedPoint != true ? "先用无人机对准目标，设置距离，再开启固定点注视。"
        : _workspace.DroneDetachRequested ? "机位锁定期间暂停；解除后如提示失效，请重新定点。"
        : _workspace.Focus == CameraFocusStatus.NeedsReset ? "定点已失效；请在无人机取景中点击“重新定点”。"
        : !_workspace.InDrone ? "等待进入无人机取景；其他摄影模式不受影响。"
        : _workspace.Focus == CameraFocusStatus.Active ? _workspace.Motion.FocusMode == CameraFocusMode.Soft
            ? "柔和跟随中；快速移动可短暂偏离，停稳后回到取景中心。"
            : "严格锁定中；移动无人机时目标保持在取景中心。"
        : _workspace.Focus == CameraFocusStatus.NearTarget ? "已到目标附近，保持上次朝向；飞离后继续注视原目标。"
        : "等待有效无人机机位，确认定点中…";
    internal void RetargetFocus()
    {
        if (!CanRetarget) return;
        _workspace!.Motion = _workspace.Motion with { FocusTarget=null,FocusRevision = unchecked(_workspace.Motion.FocusRevision + 1) };
        _workspace.FocusPoint=null;_workspace.FocusDraft=null;_workspace.FocusDraftOrigin=null;
        _workspace.Focus = CameraFocusStatus.Waiting;
        Refresh();
    }
    internal void SetMotion(CameraMotion settings)
    {
        if (!MotionControls.CanEdit) return;
        if(settings.Follow && !_workspace!.Motion.Follow){
            if(!CanUseDrone)return;
            settings=settings with{SmoothMovement=false};
        }else if(settings.SmoothMovement)settings=settings with{Follow=false};
        if (!CanUseDrone && settings.FixedPoint && !_workspace!.Motion.FixedPoint) return;
        if(settings.Follow && settings.LockLens){
            if(settings.FixedPoint && !_workspace!.Motion.FixedPoint)settings=settings with{LockLens=false};
            else {
                settings=settings with{FixedPoint=false};
                _workspace!.Players.Enable(_workspace.Players.Owner,false);
                PublishPlayerRequest(_workspace);
            }
        }
        _workspace!.Motion = CameraMotion.Validate(settings);
        _workspace.RouteTargetDistance=settings.FocusDistance;
        if(!settings.FixedPoint){_workspace.FocusPoint=null;_workspace.FocusDraft=null;_workspace.FocusDraftOrigin=null;}
        if(settings.FixedPoint){_workspace.Players.Enable(_workspace.Players.Owner,false);PublishPlayerRequest(_workspace);}
        Refresh();
    }
    private void FlightChanged(object sender,System.Windows.RoutedPropertyChangedEventArgs<double> e)
    {
        if(_updating||_workspace==null||_stopping||_workspace.Stopping)return;
        _workspace.FlightPercent=(int)Math.Round(e.NewValue);
        FlightText.Text=_workspace.FlightPercent+"%";ObservePreferences();
    }
    private void ResetFlight(object sender,System.Windows.RoutedEventArgs e)=>FlightSlider.Value=100;
    internal CameraRotation Rotation => _workspace?.Rotation ?? CameraRotation.Default;
    internal void SetRotation(CameraRotation settings)
    {
        if(!GameFrameRate.CanEdit)return;
        _workspace!.Rotation=CameraRotation.Validate(settings);Refresh();
    }
    private void RotationChanged(object sender,RoutedEventArgs e)
    {
        if(_updating || !GameFrameRate.CanEdit)return;
        SetRotation(Rotation with { Enabled=RotationSwitch.IsChecked==true, Smooth=RotationSmoothSwitch.IsChecked==true });
    }
    private void RotationStrengthChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(_updating || RotationStrengthSlider?.IsEnabled!=true)return;
        SetRotation(Rotation with { Strength=(int)Math.Round(e.NewValue) });
    }
    internal CameraPhotoQuality PhotoQuality => _workspace?.Quality ?? CameraPhotoQuality.Default;
    internal void SetPhotoQuality(CameraPhotoQuality settings)
    {
        if (!GameFrameRate.CanEdit) return;
        CameraPhotoQuality.Validate(settings); _workspace!.Quality = settings; Refresh();
    }
    internal CameraProfessional Professional => _workspace?.Professional ?? CameraProfessional.Default;
    internal GameProcessIdentity? CurrentTarget => _workspace?.Target;
    internal readonly record struct MonitorState(bool CanChange,bool Enabled,string Notice,string Details,GameProcessIdentity? Target,ICameraMonitor? Controller);
    internal MonitorState Monitor => new(
        _workspace != null && !_stopping && !_workspace.Stopping && !_workspace.MonitorBusy,
        _workspace?.MonitorEnabled == true,
        _workspace == null ? "请先选择游戏进程。" : _workspace.MonitorNotice,
        _workspace?.MonitorController is { } monitor
            ? monitor.ReadStats().Describe()+" · 当前窗口捕获 → GPU 共享纹理 → 外部预览；不代表游戏 Vulkan 纹理直出。"
            : "当前阶段捕获游戏已呈现窗口，通过 GPU 共享纹理显示；包含 UI，不创建额外机位。",
        _workspace?.Target,_workspace?.MonitorController);
    internal Func<GameProcessIdentity,ICameraMonitor> CreateMonitor=target=>new CameraWindowMonitor(target);
    internal async Task SetMonitorEnabledAsync(bool enabled)
    {
        if (!Monitor.CanChange || _workspace == null) return;
        var workspace=_workspace;
        workspace.MonitorBusy=true;
        workspace.MonitorPending=ChangeMonitorAsync(workspace,enabled);
        await workspace.MonitorPending;
    }
    private async Task ChangeMonitorAsync(Workspace workspace,bool enabled)
    {
        try
        {
            if(enabled)
            {
                if(workspace.MonitorController!=null)return;
                workspace.MonitorEnabled=true;workspace.MonitorNotice="正在连接游戏窗口…";Refresh();
                workspace.MonitorController=await Task.Run(()=>CreateMonitor(workspace.Target));
                workspace.MonitorNotice=workspace.MonitorController.Status;
            }
            else await ReleaseMonitorAsync(workspace);
        }
        catch(Exception ex)
        {
            workspace.MonitorEnabled=workspace.MonitorController!=null;
            workspace.MonitorNotice="监视操作失败，请重试："+ex.Message;
        }
        finally{workspace.MonitorBusy=false;Refresh();}
    }
    private async Task ReleaseMonitorAsync(Workspace workspace)
    {
        // Remove the view binding on the UI thread before disposing the native session.
        workspace.MonitorEnabled=false;workspace.MonitorNotice="正在停止监视…";Refresh();
        if(workspace.MonitorController is {} monitor)await Task.Run(monitor.Dispose);
        workspace.MonitorController=null;workspace.MonitorNotice="监视未开启。";
    }
    internal void SetProfessional(CameraProfessional settings)
    {
        if (!GameFrameRate.CanEdit) return;
        CameraProfessional.Validate(settings);
        _workspace!.Professional = settings;
        if (settings.Guides != CameraGuides.None) _workspace.LastGuides = settings.Guides;
        Refresh();
    }
    internal void SetPhotoFilter(CameraFilter filter)
    {
        if (!GameFrameRate.CanEdit || !Enum.IsDefined(filter) || _workspace!.Professional.Enabled && !CameraFilters.IsSpecial(filter)) return;
        if (CameraFilters.IsSpecial(filter)) { SetShootingEffect(filter); return; }
        _workspace!.FilterRequested = filter;
        if (filter != CameraFilter.None) _workspace.LastFilter = filter;
        Refresh();
    }
    internal void SetFilterStrength(int strength)
    {
        if (!GameFrameRate.CanEdit || strength is < 0 or > 100) return;
        _workspace!.FilterStrength = strength; Refresh();
    }
    internal Func<GameProcessIdentity, ICameraController> CreateController = target => new CameraController(target);
    internal Func<GameProcessIdentity, IDisposable> AcquireLease = target => new CameraLease(target);
    private sealed class CameraLease : IDisposable
    {
        private static readonly HashSet<string> Held = new();
        private readonly string _name;
        private readonly Mutex _mutex;
        private bool _disposed;
        internal CameraLease(GameProcessIdentity target)
        {
            using var process = System.Diagnostics.Process.GetProcessById(target.ProcessId); target.Require(process);
            _name = $@"Local\SkySaki.Camera.{target.ProcessId}.{target.CreatedFileTime}";
            if (Held.Contains(_name)) throw new InvalidOperationException("此账号的相机已在其他窗口注入");
            _mutex = new(false, _name);
            bool acquired;
            try { acquired = _mutex.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) { _mutex.Dispose(); throw new InvalidOperationException("此账号的相机已被其他工具窗口占用"); }
            Held.Add(_name);
        }
        public void Dispose()
        {
            if (_disposed) return;
            _mutex.ReleaseMutex(); _mutex.Dispose(); Held.Remove(_name); _disposed = true;
        }
    }
    public CameraPage() { InitializeComponent(); PageScrolling.Attach((ScrollViewer)Content); RefreshFeatureOptions(); }
    internal void Select(GameProcessIdentity? target)
    {
        EndRouteEditGroup();
        SkyCameraDebug.Record("account.selected", new { Previous = _workspace?.Target, Target = target });
        SkyCameraDebug.Watch(target);
        FeatureOptionsPopup.IsOpen = false;
        if (_workspace != null) _workspace.HiddenNoticePending = false;
        if (target == null) _workspace = null;
        else
        {
            var key = (target.ProcessId, target.CreatedFileTime, target.ImagePath.ToUpperInvariant());
            if (!_workspaces.TryGetValue(key, out _workspace))
            {
                _workspaces[key] = _workspace = new(target);
                _workspace.Actors=CreateActorRoster();
                LoadPreferences(_workspace);
                _workspace.ImageRepair.PropertyChanged += (_, e) => {
                    if (e.PropertyName is nameof(ImageRepairViewModel.Strength) or nameof(ImageRepairViewModel.TileSize) or nameof(ImageRepairViewModel.Overlap)) ObservePreferences();
                };
                try{_workspace.RouteStore=CreateRouteStore(target);_workspace.RouteLibrary=_workspace.RouteStore.LoadLibrary();LoadTrackSelection(_workspace);LoadStory(_workspace);}
                catch(Exception ex){_workspace.RouteLoadError="路线文件读取失败，原文件已保留："+ex.Message;}
            }
        }
        if (_workspace != null) EnsureReShade(_workspace);
        Refresh();
    }
    private void Refresh()
    {
        ObservePreferences();
        if (_workspace != null) ObserveWorkspace(_workspace);
        _updating = true;
        try
        {
            InjectionSwitch.IsChecked = _workspace?.Running == true || _workspace?.Controller != null;
            InjectionSwitch.IsEnabled = !_stopping && _workspace != null && !_workspace.Stopping;
            FlightSlider.IsEnabled=FlightReset.IsEnabled=_workspace is {Stopping:false}&&!_stopping;
            FlightSlider.Value=_workspace?.FlightPercent??100;FlightText.Text=FlightSlider.Value+"%";
            WideAngleSwitch.IsChecked = _workspace?.WideAngleRequested == true;
            WideAngleSwitch.IsEnabled = GameFrameRate.CanEdit;
            DroneDetachSwitch.IsChecked = _workspace?.DroneDetachRequested == true;
            DroneDetachSwitch.IsEnabled = CanUseDrone && !RouteActive;
            DronePoseSwitch.IsChecked = _workspace?.DronePoseRequested == true;
            DronePoseSwitch.IsEnabled = CanUseDrone;
            IconHideSwitch.IsChecked = _workspace?.IconHideRequested == true;
            IconHideSwitch.IsEnabled = GameFrameRate.CanEdit;
            RotationSwitch.IsChecked=Rotation.Enabled;RotationSwitch.IsEnabled=GameFrameRate.CanEdit;
            RotationSmoothSwitch.IsChecked=Rotation.Smooth;RotationSmoothSwitch.IsEnabled=GameFrameRate.CanEdit && Rotation.Enabled;
            RotationStrengthSlider.Value=Rotation.Strength;
            RotationStrengthSlider.IsEnabled=GameFrameRate.CanEdit && Rotation.Enabled && Rotation.Smooth;
            RotationStrengthText.Text=Rotation.Strength+"%";
            bool live = _workspace?.Running == true && _workspace.Injected && !_workspace.Stopping && !_stopping;
            var applied = live ? _workspace!.Features : default;
            InjectionSwitch.IsActive = live;
            InjectionSwitch.HasError = _workspace?.ActivationError.Length > 0;
            WideAngleSwitch.IsActive = applied.WideAngle && _workspace?.WideAngleRequested == true;
            DroneDetachSwitch.IsActive = applied.DroneLocked;
            DronePoseSwitch.IsActive = applied.DronePoseRepair;
            IconHideSwitch.IsActive = applied.IconHideRepair && _workspace?.IconHideRequested == true;
            RotationSwitch.IsActive = applied.Rotation && Rotation.Enabled;
            RotationSmoothSwitch.IsActive = applied.RotationSmooth && Rotation.Enabled && Rotation.Smooth;
            StatusText.Text = _workspace?.Status ?? "请先在右上角选择游戏进程。";
            RefreshFeatureOptions();
        }
        finally { _updating = false; }
        StateChanged?.Invoke();
    }
    internal void RefreshMonitorStatus()
    {
        foreach(var workspace in _workspaces.Values.Where(w=>w.MonitorEnabled&&!w.MonitorBusy&&w.MonitorController!=null))
        {
            var stats=workspace.MonitorController!.ReadStats();
            workspace.MonitorNotice=stats.Closed?"游戏窗口已关闭，监视已停止。":stats.Error!=0?$"窗口监视错误 HRESULT 0x{stats.Error:X8}"
                :stats.Shared==0?"已连接，等待游戏新画面。"
                :(ulong)Environment.TickCount64>stats.LastFrame+3000?"正在等待游戏新画面；窗口可能已最小化或暂停绘制。"
                :"当前游戏画面正在监视。";
        }
        Refresh();
    }
    internal void SetGameFrameRateEnabled(bool enabled)
    {
        if (!GameFrameRate.CanEdit) return;
        _workspace!.GameFpsRequested = enabled;
        Refresh();
    }
    internal void SetGameFrameRate(int target)
    {
        if (!GameFrameRate.CanEdit || !CameraRecordingRates.Values.Contains(target)) return;
        _workspace!.GameFps = target;
        Refresh();
    }
    internal CameraAspect PhotoAspect => _workspace?.AspectRequested ?? CameraAspect.Native;
    internal void SetPhotoAspect(CameraAspect aspect)
    {
        if (!GameFrameRate.CanEdit || !Enum.IsDefined(aspect)) return;
        _workspace!.AspectRequested = aspect;
        if (aspect != CameraAspect.Native) _workspace.LastAspect = aspect;
        Refresh();
    }
    internal void SetPhotoAspectEnabled(bool enabled) => SetPhotoAspect(enabled ? _workspace?.LastAspect ?? CameraAspect.Square : CameraAspect.Native);
    internal void SetPhotoFilterEnabled(bool enabled) => SetPhotoFilter(enabled ? _workspace?.LastFilter ?? CameraFilter.OldMovie : CameraFilter.None);
    internal void SetGuides(CameraGuides guides) => SetProfessional(Professional with { Guides = guides });
    internal void SetGuidesEnabled(bool enabled) => SetGuides(enabled ? _workspace?.LastGuides ?? CameraGuides.Thirds : CameraGuides.None);
    private void DroneDetachChanged(object sender, RoutedEventArgs e)
    {
        if (_updating || !DroneDetachSwitch.IsEnabled || _workspace == null) return;
        _workspace.DroneDetachRequested = DroneDetachSwitch.IsChecked == true;
    }
    private void DronePoseChanged(object sender, RoutedEventArgs e)
    {
        if (_updating || !DronePoseSwitch.IsEnabled || _workspace == null) return;
        _workspace.DronePoseRequested = DronePoseSwitch.IsChecked == true;
    }
    private void IconHideChanged(object sender, RoutedEventArgs e)
    {
        if (_updating || !IconHideSwitch.IsEnabled || _workspace == null) return;
        _workspace.IconHideRequested = IconHideSwitch.IsChecked == true;
    }
    private void WideAngleChanged(object sender, RoutedEventArgs e)
    {
        if (_updating || _stopping || _workspace == null || !_workspace.Running || !_workspace.Injected || _workspace.Stopping) return;
        _workspace.WideAngleRequested = WideAngleSwitch.IsChecked == true;
    }
    private async void InjectionChanged(object sender, RoutedEventArgs e)
    {
        if (_updating || _stopping || _workspace == null) return;
        var workspace = _workspace;
        SkyCameraDebug.Record("camera.injection-request", new { workspace.Target, Enabled = InjectionSwitch.IsChecked == true });
        if (InjectionSwitch.IsChecked != true) { await StopWorkspaceAsync(workspace); return; }
        if (workspace.Running || workspace.Controller != null) return;
        try { workspace.Lease = AcquireLease(workspace.Target); }
        catch (Exception ex) { SkyCameraDebug.Exception("camera.lease-failed", ex, workspace.Target); workspace.ActivationError = ex.Message; workspace.Status = "未注入：" + ex.Message; Refresh(); return; }
        workspace.ActivationError = "";
        workspace.Compatibility.Begin();
        workspace.Cancellation = new(); workspace.Running = true;
        workspace.Status = "正在检测关键接口，通过后启用注入…"; Refresh();
        workspace.Pending = RunAsync(workspace, workspace.Cancellation.Token);
        await workspace.Pending;
    }
    private async Task RunAsync(Workspace workspace, CancellationToken token)
    {
        try
        {
            await Task.Run(async () =>
            {
                workspace.Controller = CreateController(workspace.Target);
                SkyCameraDebug.Record("camera.inject-started", workspace.Target);
                workspace.Controller.Inject(token);
                await Dispatcher.InvokeAsync(() => PublishCompatibility(workspace));
                SkyCameraDebug.Record("camera.inject-completed", workspace.Target);
                await using var diagnostics = workspace.Controller is CameraController native
                    ? new CameraRuntimeDiagnostics(workspace.Target, () => new {
                        Motion = workspace.Motion, Zoom = workspace.Zoom, Rotation = workspace.Rotation with { Keys=_rotationKeys }, Aspect = workspace.AspectRequested,
                        Filter = workspace.FilterRequested, Strength = workspace.FilterStrength,
                        Professional = workspace.Professional, Quality = workspace.Quality,
                        Subject = new { workspace.SubjectRequest.Enabled, workspace.SubjectRequest.Color, workspace.SubjectRequest.Outline,
                            SelectedCount = workspace.SubjectRequest.SelectedPlayers.Length, workspace.SubjectActive, workspace.SubjectNotice },
                        Drone = workspace.DroneRequested, DroneLocked = workspace.DroneDetachRequested,
                        ExtendRecording = workspace.RecordingDurationRequested, RecordingHours = workspace.RecordingHours,
                        GameFpsEnabled = workspace.GameFpsRequested, GameFps = workspace.GameFps }, native.ReadDiagnostics,
                        value => { if (SkyCameraDebug.Enabled) SkyCameraDebug.Record("game.native-diagnostic", new { workspace.Target, Value = value }); })
                    : null;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    var status = UpdateController(workspace, CurrentLook(workspace));
                    await Dispatcher.InvokeAsync(() =>
                    {
                        workspace.Injected = status.Injected; workspace.InCamera = status.InCamera;
                        workspace.InDrone = status.InDrone; workspace.Focus = status.Focus; workspace.Features = status.Features;
                        if(!status.InDrone||status.Focus==CameraFocusStatus.NeedsReset){workspace.FocusPoint=null;workspace.FocusDraft=null;workspace.FocusDraftOrigin=null;}
                        workspace.DroneOwnership = status.DroneOwnership;
                        if(workspace.Controller is ICameraSkatingController skating) {
                            workspace.SkatingActive = skating.SkatingActive;
                            workspace.SkatingHeadingActive = skating.SkatingHeadingActive;
                            workspace.SkatingUprightActive = skating.SkatingUprightActive;
                            workspace.SkatingNotice = skating.SkatingNotice;
                        }
                        if (workspace.HiddenNoticePending && workspace.DroneRequested && status.Features.Drone)
                        {
                            workspace.HiddenNoticePending = false;
                            if (ReferenceEquals(workspace, _workspace)) HiddenDroneEnabled?.Invoke(workspace.Target);
                        }
                        if(workspace.Controller is ICameraSubjectController subject){
                            workspace.SubjectActive=subject.SubjectActive;
                            if(workspace.SubjectRequest.Enabled){
                                if(subject.SubjectRejected)ClearSubject(workspace,subject.SubjectNotice);
                                else workspace.SubjectNotice=subject.SubjectNotice;
                            }
                        }
                        workspace.Status = status.Message; ObserveWorkspace(workspace); Refresh();
                    });
                    var routeOperation=Interlocked.Exchange(ref workspace.PendingRoute,null);
                    if(routeOperation!=null)await ExecuteRouteAsync(workspace,routeOperation,status,token);
                    await PollRouteAsync(workspace);
                    await PollPlayersAsync(workspace,token);
                    await PollOrbitAsync(workspace,token);
                    // 同一账号工作线程在两次完整刷新之间只更新旋转输入，不并发访问控制器。
                    if(workspace.Rotation.Enabled && workspace.Controller is ICameraRotationController rotationInput)
                    {
                        for(int poll=0;poll<5;poll++)
                        {
                            await Task.Delay(20,token);
                            if(!workspace.Rotation.Enabled)break;
                            if(poll==4)break;
                            try { rotationInput.PollRotationInput(); }
                            catch(Exception ex) when(ex is not OperationCanceledException)
                            {
                                // 停止本轮短轮询，交给下一次完整刷新检查归属和控制状态。
                                SkyCameraDebug.Exception("camera.rotation-input",ex,workspace.Target);
                                break;
                            }
                        }
                    }
                    else await Task.Delay(100, token);
                }
            }, token);
        }
        catch (OperationCanceledException) { workspace.Compatibility.Incomplete("接口检测已取消，可重新开启注入重试。"); workspace.Status = "未注入 · 已交回原版相机控制"; }
        catch (Exception ex)
        {
            PublishCompatibility(workspace, ex);
            SkyCameraDebug.Exception("camera.session-failed", ex, workspace.Target);
            workspace.ActivationError = ex.Message;
            workspace.Status = ex is CompatibilityException ? ex.Message : "注入已停止：" + ex.Message;
        }
        finally
        {
            await Dispatcher.InvokeAsync(()=>{workspace.Players.Clear();workspace.Actors.ClearPresence();workspace.FollowActor=null;workspace.FollowUid=null;ClearSubject(workspace,"注入已关闭；重新获取并锁定人物后可使用。");PublishPlayerRequest(workspace);workspace.PlayerListRequested=false;workspace.SpatialPose=null;workspace.FocusPoint=null;});
            Interlocked.Exchange(ref workspace.PendingRoute,null);workspace.RouteBusy=workspace.RouteStarting=false;
            Interlocked.Exchange(ref workspace.PendingOrbit,0);workspace.OrbitBusy=false;workspace.OrbitProgress=new();
            workspace.Injected = workspace.InCamera = false; workspace.Features = default;
            workspace.Stopping = true; Refresh();
            await CleanupAsync(workspace);
            workspace.Cancellation?.Dispose(); workspace.Cancellation = null;
            workspace.Running = workspace.Stopping = false; Refresh();
        }
    }
    private static void PublishCompatibility(Workspace workspace, Exception? error = null)
    {
        var report = error is CompatibilityException rejected ? rejected.Report
            : (workspace.Controller as ICameraCompatibilitySource)?.Compatibility;
        if (report != null)
        {
            workspace.Compatibility.Apply(report);
            SkyCameraDebug.Record("camera.compatibility", new { workspace.Target, Report = report });
        }
        else workspace.Compatibility.Incomplete(error == null ? "当前控制器未提供接口检测结果。" : "接口检测未完成：" + error.Message);
    }
    internal CompatibilityViewModel? Compatibility => _workspace?.Compatibility;
    private async Task StopWorkspaceAsync(Workspace workspace)
    {
        workspace.Stopping = true; workspace.Cancellation?.Cancel(); Refresh();
        await workspace.Pending;
        await CleanupAsync(workspace);
        workspace.Stopping = false; Refresh();
    }
    private async Task CleanupAsync(Workspace workspace)
    {
        await workspace.CleanupGate.WaitAsync();
        try
        {
            if (workspace.Controller != null || workspace.Lease != null)
                SkyCameraDebug.Record("camera.restore-started", workspace.Target);
            if (workspace.Controller != null) await Task.Run(workspace.Controller.Dispose);
            workspace.Controller = null;
            workspace.SkatingRequested = workspace.SkatingActive = workspace.SkatingHeadingRequested = workspace.SkatingHeadingActive = workspace.SkatingUprightRequested = workspace.SkatingUprightActive = false;
            workspace.SkatingNotice = "动作优化已关闭。";
            workspace.IconHideRequested = workspace.DronePoseRequested = workspace.DroneRequested = workspace.DroneDetachRequested = workspace.WideAngleRequested = workspace.GameFpsRequested = false;
            workspace.RecordingDurationRequested = false;
            workspace.AspectRequested = CameraAspect.Native;
            workspace.FilterRequested = CameraFilter.None;
            workspace.FpvRequested = false;
            workspace.Professional = CameraProfessional.Default;
            workspace.Quality = CameraPhotoQuality.Default;
            workspace.Zoom = CameraZoom.Default;
            workspace.Motion = CameraMotion.Default;
            workspace.RouteTargetDistance=CameraMotion.Default.FocusDistance;workspace.FocusPoint=null;
            workspace.Rotation = CameraRotation.Default;
            workspace.InDrone = false; workspace.Focus = CameraFocusStatus.Off;
            workspace.DroneOwnership = CameraDroneOwnership.Unknown; workspace.HiddenNoticePending = false;
            workspace.RouteProgress=new();workspace.OrbitEnabled=false;workspace.OrbitProgress=new();workspace.OrbitPreview=null;
            workspace.Lease?.Dispose(); workspace.Lease = null;
            SkyCameraDebug.Record("camera.restore-completed", workspace.Target);
            if (workspace.RestorationFailed)
            {
                workspace.RestorationFailed = false; workspace.ActivationError = "";
                workspace.Status = "未注入 · 已交回原版相机控制";
            }
        }
        catch (Exception ex) { SkyCameraDebug.Exception("camera.restore-failed", ex, workspace.Target); workspace.RestorationFailed = true; workspace.ActivationError = ex.Message; workspace.Status = "恢复失败，请再次关闭重试：" + ex.Message; }
        finally { workspace.CleanupGate.Release(); }
    }
    internal async Task<bool> StopAsync()
    {
        FlushConfig();
        _stopping = true;
        await _unboundImageRepair.StopAsync();
        foreach (var workspace in _workspaces.Values) { workspace.Cancellation?.Cancel(); workspace.ReShadeInstallCancellation?.Cancel(); }
        foreach (var workspace in _workspaces.Values)
        {
            try { await workspace.ReShadeDeployment; }
            catch (Exception ex) { SkyCameraDebug.Exception("reshade.deploy-failed", ex, workspace.Target); }
            await workspace.Histogram.StopAsync();
            await workspace.ImageRepair.StopAsync();
            if (workspace.ReShade != null) { await workspace.ReShade.DisposeAsync(); workspace.ReShade = null; }
            await StopWorkspaceAsync(workspace);
            try{await workspace.MonitorPending;await ReleaseMonitorAsync(workspace);}
            catch(Exception ex){workspace.MonitorNotice="监视释放失败，请再次关闭重试："+ex.Message;}
        }
        bool stopped = _workspaces.Values.All(w => w.Controller == null && w.Lease == null && w.MonitorController==null);
        if (!stopped) _stopping = false;
        Refresh(); return stopped;
    }
}

