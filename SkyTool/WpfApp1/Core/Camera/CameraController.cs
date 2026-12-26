using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal readonly record struct CameraFeatureStatus(bool WideAngle = false, bool Drone = false,
    bool DroneLocked = false, bool Rotation = false, bool RotationSmooth = false, bool DronePoseRepair = false, bool IconHideRepair = false, bool Follow = false);

internal sealed record CameraStatus(bool Injected, bool InCamera, string Message,
    CameraAspect Aspect = CameraAspect.Native, int FrameWidth = 0, int FrameHeight = 0,
    bool InDrone = false, CameraFocusStatus Focus = CameraFocusStatus.Off, CameraFeatureStatus Features = default,
    CameraDroneOwnership DroneOwnership = CameraDroneOwnership.Unknown)
{
    internal bool DroneAvailable => DroneOwnership == CameraDroneOwnership.Owned || Features.Drone;
}
internal interface ICameraController : IDisposable
{
    void Inject(CancellationToken cancellation);
    CameraStatus Update(bool enableWideAngle = false, bool enableDrone = false, CameraAspect aspect = CameraAspect.Native,
        bool enableRecording = false, int recordingFps = CameraRecordingRates.Default,
        bool enableGameFps = false, int gameFps = CameraRecordingRates.Default,
        CameraFilter filter = CameraFilter.None, int filterStrength = CameraFilters.DefaultStrength, bool detachDrone = false, CameraProfessional professional = null, CameraPhotoQuality quality = null, CameraZoom zoomSettings = null, CameraMotion motionSettings = null,
        bool extendRecording = false, int recordingHours = CameraRecordingDurations.DefaultHours);
}

internal sealed partial class CameraController(GameProcessIdentity target) : ICameraController, ICameraRigController, ICameraRotationController, ICameraDronePoseController, ICameraIconHideController, ICameraSkatingController, ICameraCompatibilitySource
{
    public CompatibilityReport Compatibility { get; private set; }
    private CameraRotation _rotationSettings = CameraRotation.Default;
    private CameraRotationController _rotation;
    private long _secondaryScope;
    internal void SetSecondaryScope(long scope)
    {
        _secondaryScope=scope;_rotation?.SetSecondaryScope(scope);
    }
    public void PollRotationInput() => _rotation?.PollInput();
    public void SetRotation(CameraRotation settings) => _rotationSettings = CameraRotation.Validate(settings) with { FpvFlight = false };
    private readonly ActivityLayout _layout = CameraGameLayout.Create();
    private ActivityMemory _memory;
    private CameraDroneGate _drone;
    private CameraDroneOwnershipReader _droneOwnershipReader;
    private bool _droneAvailable;
    private CameraDroneDetachController _droneDetach;
    private CameraDronePoseController _dronePose;
    private bool _dronePoseRequested;
    public void SetDronePoseRepair(bool enabled) => _dronePoseRequested = enabled;
    private CameraIconHideController _iconHide;
    private bool _iconHideRequested;
    public void SetIconHideRepair(bool enabled) => _iconHideRequested = enabled;
    private CameraSkatingController _skating;
    private bool _skatingRequested, _skatingHeadingRequested, _skatingUprightRequested;
    public void SetSkatingUpright(bool enabled) => _skatingUprightRequested = enabled;
    public bool SkatingUprightActive => _skating?.UprightActive == true;
    public bool SkatingHeadingActive => _skating?.HeadingActive == true;
    public void SetSkatingHeadingLock(bool enabled) => _skatingHeadingRequested = enabled;
    public bool SkatingActive => _skating?.Active == true;
    public string SkatingNotice { get; private set; } = "动作优化已关闭。";
    public void SetSkatingOptimization(bool enabled) => _skatingRequested = enabled;
    private CameraAspectController _aspect;
    private CameraSceneController _scene;
    private CameraRecordingController _recording;
    private long _cave;
    private byte[] _jump;
    private bool _mayBeInstalled, _everInstalled, _disposed;
    private uint _lastApplied, _zoomGeneration;
    private bool _wideEnabled, _smoothEnabled;
    private int _smoothStrength;
    private int _smoothRate;
    private long _zoomClock;
    private bool _motionPaused;
    private CameraMotion _motion = CameraMotion.Default;
    private uint _motionGeneration, _lastMotionApplied;
    private uint _movementGeneration, _lastMovementApplied;
    private uint _focusGeneration, _lastFocusApplied;
    private long _focusScene;
    private long _lastState, _ownerContext, _ownerPlayer;
    internal const float MaximumDegrees = 130;
    internal static readonly float WideExtensionRadians = (MaximumDegrees - 90f) * (MathF.PI / 180f);
    internal static readonly float NativeCoefficient = BitConverter.Int32BitsToSingle(unchecked((int)0xBFBCFF8B));
    // The original game curve is PI/2 + coefficient * its smoothed zoom [0,1].
    internal static float ExtendedFov(float nativeFov, float zoom) => nativeFov + WideExtensionRadians * (1f - zoom);
    internal static float ZoomFov(float zoom) => ExtendedFov(MathF.FusedMultiplyAdd(NativeCoefficient, zoom, MathF.PI / 2), zoom);
    internal static bool ReadbackMatches(float beforeZoom, float output, float afterZoom)
    {
        if (!float.IsFinite(beforeZoom) || !float.IsFinite(afterZoom) || !float.IsFinite(output)
            || beforeZoom is < 0 or > 1 || afterZoom is < 0 or > 1) return false;
        float before = ZoomFov(beforeZoom), after = ZoomFov(afterZoom);
        return output >= MathF.Min(before, after) - 0.0001f && output <= MathF.Max(before, after) + 0.0001f;
    }
    public void Inject(CancellationToken cancellation)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(CameraController));
        cancellation.ThrowIfCancellationRequested();
        using var process = Process.GetProcessById(target.ProcessId);
        target.Require(process);
        cancellation.ThrowIfCancellationRequested();
        Compatibility = CameraCompatibilityChecker.Check(target, cancellation);
        Compatibility.RequirePassed();
        cancellation.ThrowIfCancellationRequested();
        _memory ??= new ActivityMemory(target.ProcessId, target);
        _drone ??= new CameraDroneGate(_memory.Read, _memory.Write, _memory.ModuleBase);
        long site = _memory.ModuleBase + CameraHookCode.Site;
        if (!_memory.Read(site, CameraHookCode.Original.Length).SequenceEqual(CameraHookCode.Original))
            throw new InvalidDataException("相机指令校验失败，可能已被其他工具修改");
        // Validate the surrounding calculation too, without requiring a camera pose.
        byte[] prefix = Convert.FromHexString("488B8688000000488B4010C5FA108634010000");
        if (!_memory.Read(_memory.ModuleBase + 0x19392D8, prefix.Length).SequenceEqual(prefix))
            throw new InvalidDataException("原版相机视野计算未通过校验");
        if (_memory.Float(_memory.ModuleBase + 0x246DBB0) != NativeCoefficient
            || _memory.Float(_memory.ModuleBase + 0x22BA85C) != MathF.PI / 2)
            throw new InvalidDataException("原版变焦范围常量未通过校验");
        // Hook, mutable state and the larger shared zoom/motion helper occupy
        // separate pages. Only executable pages receive execute permission.
        _cave = _memory.AllocateNear(site, CameraHookCode.AllocationBytes - 4096);
        byte[] hook = CameraHookCode.Build(_cave + 4096, _memory.ModuleBase + _layout.ContextGlobal,
            _memory.ModuleBase + _layout.ContextVtable, _memory.ModuleBase + _layout.PlayerVtable,
            site + CameraHookCode.Original.Length, _cave + 8192 + CameraZoomNativeCode.Smooth);
        if (hook.Length > 4096 || CameraZoomNativeCode.Bytes.Length > CameraHookCode.NativeCapacity) throw new InvalidDataException("运镜代码超出执行页");
        _memory.Write(_cave, hook);
        _memory.Write(_cave + 8192, CameraZoomNativeCode.Bytes);
        _memory.Write(_cave + 4096, new byte[4096]);
        _shots = new CameraShotProtocol(_memory.Read,_memory.Write,_cave+4096,_memory.ModuleBase);
        _routes = new CameraRouteProtocol(_memory.Read,_memory.Write,_cave+4096,_memory.ModuleBase);
        _memory.MakeExecutable(_cave, 4096);
        _memory.MakeExecutable(_cave + 8192, CameraHookCode.NativeCapacity);
        _jump = CameraHookCode.Jump(site, _cave);
        cancellation.ThrowIfCancellationRequested();
        // Retain ownership even if the protection/cache/readback step fails.
        _mayBeInstalled = _everInstalled = true;
        _memory.Patch(site, CameraHookCode.Original, _jump);
    }
    public CameraStatus Update(bool enableWideAngle = false, bool enableDrone = false, CameraAspect aspect = CameraAspect.Native,
        bool enableRecording = false, int recordingFps = CameraRecordingRates.Default,
        bool enableGameFps = false, int gameFps = CameraRecordingRates.Default,
        CameraFilter filter = CameraFilter.None, int filterStrength = CameraFilters.DefaultStrength, bool detachDrone = false, CameraProfessional professional = null, CameraPhotoQuality quality = null, CameraZoom zoomSettings = null, CameraMotion motionSettings = null,
        bool extendRecording = false, int recordingHours = CameraRecordingDurations.DefaultHours)
    {
        _droneAvailable = false;
        if (_memory == null || !_mayBeInstalled) throw new InvalidOperationException("相机尚未注入");
        if (_memory.HasExited) throw new InvalidOperationException("游戏已退出，请重新选择进程");
        if (!_memory.Read(_memory.ModuleBase + CameraHookCode.Site, _jump.Length).SequenceEqual(_jump))
            throw new InvalidDataException("相机注入指令已变化，已停止续期");
        try
        {
            zoomSettings = CameraZoom.Validate(zoomSettings);
            motionSettings = CameraMotion.Validate(motionSettings);
            professional = CameraProfessional.Validate(professional);
            quality = CameraPhotoQuality.Validate(quality);
            if (professional.Enabled && !CameraFilters.IsSpecial(filter)) filter = CameraFilter.None;
            bool photoEffects = professional.PhotoAdjustments || professional.HasEffect;
            int strength = CameraFilters.Effective(filter, filterStrength);
            var actor = LocalActorResolver.Resolve(_memory, _layout);
            long manager = _memory.Pointer(actor.Context + 0x878);
            long active = BitConverter.ToInt64(_memory.Read(manager + 0x70, 8));
            bool localCamera = active >= 0x10000 && _memory.Byte(active + 0x64) == 1
                && _memory.Pointer(active + 0x48) == actor.Player;
            byte mode = localCamera ? _memory.Byte(active + 0x38) : (byte)0;
            // All native photo modes share aspect handling. The existing zoom
            // hook is verified only for handheld/drone's update calculation.
            bool inCamera = mode is >= 1 and <= 4, inDrone = mode == 4, wideCamera = mode is 1 or 4;
            _droneOwnershipReader ??= new(_memory.Read, _memory.ModuleBase);
            var droneOwnership = _droneOwnershipReader.Read(actor.Context, actor.Player);
            if(!inDrone)_shots?.Disarm();
            if(!inDrone || detachDrone || _ownerContext!=0 && (_ownerContext!=actor.Context || _ownerPlayer!=actor.Player))_routes?.Disarm();
            if (LocalActorResolver.Resolve(_memory, _layout) != actor) throw new InvalidDataException("角色正在切换");
            try {
                if (_skatingRequested) _skating ??= new CameraSkatingController(_memory);
                _skating?.Update(_skatingRequested, actor.Context, actor.Player, _skatingHeadingRequested, _skatingUprightRequested);
                SkatingNotice = _skating?.Notice ?? "动作优化已关闭。";
            } catch (Exception ex) { _skating?.Disarm(); SkatingNotice = "滑冰背手暂缓：" + ex.Message; }
            string rotationError = null;
            try
            {
                if (_rotationSettings.Enabled) _rotation ??= new CameraRotationController(_memory, target.ProcessId);
                if (_rotationSettings.FpvFlight) {
                    long field = actor.Player + 0x40;
                    long animation = _memory.Pointer(field + (((uint)field >> 9) & 0x18));
                    if (_memory.Pointer(animation + 0x53F8) != actor.Player)
                        throw new InvalidDataException("穿越机人物动画归属不匹配");
                    _memory.Read(animation + 0x80, 48);
                    if (LocalActorResolver.Resolve(_memory, _layout) != actor)
                        throw new InvalidDataException("穿越机人物正在切换");
                }
                _rotation?.SetSecondaryScope(_secondaryScope);
                _rotation?.Update(_rotationSettings, actor.Context, actor.Player);
            }
            catch (Exception ex) { _rotation?.Disarm(); rotationError = ex.Message; }
            string recordingMessage = null, recordingError = null;
            try
            {
                if (enableRecording || enableGameFps) _recording ??= new CameraRecordingController(_memory);
                recordingMessage = _recording?.Update(enableGameFps || enableRecording, enableGameFps ? gameFps : recordingFps, actor.Context, actor.Player, enableGameFps, gameFps, extendRecording, recordingHours);
            }
            catch (Exception ex) { _recording?.Disarm(); recordingError = ex.Message; }
            string droneError = null;
            try
            {
                if (enableDrone) _drone.Enable();
                else _drone.Restore(inDrone);
                _droneAvailable = droneOwnership == CameraDroneOwnership.Owned || enableDrone && _drone.Enabled;
                if (_droneAvailable && detachDrone) _droneDetach ??= new CameraDroneDetachController(_memory);
                _droneDetach?.Update(_droneAvailable && detachDrone, actor.Context, actor.Player);
            }
            catch (Exception ex) { _droneAvailable = droneOwnership == CameraDroneOwnership.Owned; _droneDetach?.Disarm(); droneError = ex.Message; }
            string poseError = null;
            try
            {
                if (_droneAvailable && _dronePoseRequested) _dronePose ??= new CameraDronePoseController(_memory);
                _dronePose?.Update(_droneAvailable && _dronePoseRequested, actor.Context, actor.Player);
            }
            catch (Exception ex) { _dronePose?.Disarm(); poseError = ex.Message; }
            string iconHideError = null;
            try
            {
                if (_iconHideRequested) _iconHide ??= new CameraIconHideController(_memory);
                _iconHide?.Update(_iconHideRequested, actor.Context, actor.Player);
            }
            catch (Exception ex) { _iconHide?.Disarm(); iconHideError = ex.Message; }
            if (!_droneAvailable)
            {
                _shots?.Disarm(); _routes?.Disarm();
                motionSettings = motionSettings with { FixedPoint = false, HighlightTarget = false };
            }
            long subjectSelection=UpdateSubject(inCamera);
            string aspectError = null;
            (int Width, int Height) frame = default;
            try
            {
                if (aspect != CameraAspect.Native || strength > 0 || professional.Active || quality.Enabled || subjectSelection!=0) _aspect ??= new CameraAspectController(_memory);
                if (_aspect != null) frame = _aspect.Update(aspect, actor.Context, actor.Player, inCamera, strength > 0 || photoEffects || subjectSelection!=0, quality.Enabled, quality.RenderPercent);
            }
            catch (Exception ex) { _aspect?.Disarm(); aspectError = ex.Message; }
            string sceneError = null;
            try
            {
                long routeMarker=PublishRouteMarker(actor,active,inDrone&&_droneDetach?.Enabled!=true);
                bool visual=routeMarker!=0&&_visualRoute?.Points.Length>0&&(_visualPath||_visualCameras)
                    &&_visualRoute.Points[0].Map==CameraShotProtocol.Map(_memory.Read,_memory.ModuleBase);
                bool highlight = motionSettings.FixedPoint && motionSettings.HighlightTarget && inDrone && _droneDetach?.Enabled != true;
                highlight|=routeMarker!=0;
                if ((aspect != CameraAspect.Native || strength > 0 || professional.Active || quality.Enabled || highlight || subjectSelection!=0) && inCamera) _scene ??= new CameraSceneController(_memory, target.ImagePath);
                _scene?.Update(aspectError == null ? aspect : CameraAspect.Native, actor.Context, actor.Player, inCamera,
                    aspectError == null ? strength : 0, _aspect?.PhotoMailbox ?? 0, filter, aspectError == null ? professional : CameraProfessional.Default, aspectError == null ? quality : CameraPhotoQuality.Default,
                    routeMarker!=0?routeMarker:highlight?_cave+4096:0,routeMarker!=0?_routeMarkerSeeThrough:motionSettings.TargetSeeThrough,
                    visual,routeMarker!=0?_routeMarkerTarget!=null:motionSettings.HighlightTarget,subjectSelection,_subjectRequest.Color,_subjectRequest.Outline);
                _scene?.PublishVisuals(visual&&subjectSelection==0?_visualRoute:null,_visualPath,_visualCameras);
                SubjectActive=subjectSelection!=0&&_scene?.CurrentApplied==true;
            }
            catch (Exception ex) { _scene?.Disarm(); sceneError = ex.Message; if(_subjectRequest.Enabled){_subject?.Disarm();SubjectRejected=true;SubjectActive=false;SubjectNotice="纯色背景合成失败："+ex.Message;} }
            bool confirmed = false;
            uint applied = BitConverter.ToUInt32(_memory.Read(_cave + 4108, 4));
            if ((enableWideAngle || zoomSettings.Enabled) && wideCamera && active == _lastState && applied != _lastApplied && enableWideAngle == _wideEnabled && zoomSettings.Enabled == _smoothEnabled)
            {
                long node = _memory.Pointer(_memory.Pointer(active + 0x88) + 0x10);
                byte[] snapshot = _memory.Read(_cave + 4128, 24);
                int sequence = BitConverter.ToInt32(snapshot, 16);
                float native = BitConverter.ToSingle(snapshot, 8), output = BitConverter.ToSingle(snapshot, 12);
                float zoom = BitConverter.ToSingle(snapshot, 20);
                float expected = native + (enableWideAngle ? WideExtensionRadians * (1 - zoom) : 0);
                float beforeZoom = _memory.Float(active + 0x134);
                float currentOutput = _memory.Float(node + 0x150);
                float afterZoom = _memory.Float(active + 0x134);
                float smoothValue = zoomSettings.Enabled ? _memory.Float(_cave + 4192) : 0;
                confirmed = (sequence & 1) == 0
                    && BitConverter.ToInt64(snapshot) == node && float.IsFinite(zoom) && zoom is >= 0 and <= 1
                    && float.IsFinite(output) && (zoomSettings.Enabled
                        ? output >= 0.0625f && output <= MathF.PI && MathF.Abs(currentOutput - output) < 0.00001f
                            && MathF.Abs(output - smoothValue) < 0.00001f && _memory.Pointer(_cave + 4176) == node
                            && _memory.Pointer(_cave + 4184) == active
                            && _memory.Int32(_cave + 4204) == 1 && _memory.Int32(_cave + 4212) == _zoomGeneration
                        : MathF.Abs(output - expected) < 0.00001f && ReadbackMatches(beforeZoom, currentOutput, afterZoom))
                    && _memory.Int32(_cave + 4144) == sequence;
            }
            _lastApplied = applied; _lastState = wideCamera ? active : 0;
            // Publish ownership only when it changes. Normal renewal is one aligned
            // write, so no game frame can observe a deliberately disarmed interval.
            bool ownerChanged = actor.Context != _ownerContext || actor.Player != _ownerPlayer;
            // A fixed world point may survive a recorder pause, but must not
            // survive leaving drone mode. Some native modes stop calling the
            // FOV hook entirely, so expire a captured target at the validated
            // control poll too rather than relying on a future rejected frame.
            if (ownerChanged || !inDrone || _focusScene != actor.Position)
                InvalidateFocus();
            if (ownerChanged)
            {
                _memory.Write(_cave + 4096, BitConverter.GetBytes(0));
                _memory.Write(_cave + 4112, BitConverter.GetBytes(actor.Context).Concat(BitConverter.GetBytes(actor.Player)).ToArray());
            }
            if (LocalActorResolver.Resolve(_memory, _layout) != actor) throw new InvalidDataException("角色正在切换");
            _ownerContext = actor.Context; _ownerPlayer = actor.Player;
            bool motionPaused = _droneDetach?.Enabled == true;
            // Keep requested controls armed while native pose updates are held.
            // Resume is consumed by the game thread, which resets damping but
            // preserves a still-valid world target instead of recapturing it.
            if (ownerChanged || _motionPaused != motionPaused)
                _memory.Write(_cave + 4216, BitConverter.GetBytes(motionPaused ? 1 : _motionPaused && !ownerChanged ? 2 : 0));
            _motionPaused = motionPaused;
            if(_playerData!=0&&(ownerChanged||!inDrone||motionPaused))_memory.Write(_playerData+OrbitOffset,BitConverter.GetBytes(2));
            CameraMotion nativeMotion = motionSettings;
            if(!inDrone || motionPaused || !_droneAvailable || !nativeMotion.Follow || nativeMotion.FollowActor?.Uid==null)
                nativeMotion=nativeMotion with{Follow=false,FollowActor=null};
            if(nativeMotion.FixedPoint&&nativeMotion.FocusTarget is {} explicitTarget
                &&explicitTarget.Map!=CameraShotProtocol.Map(_memory.Read,_memory.ModuleBase))
                nativeMotion=nativeMotion with{FixedPoint=false};
            bool playerRequested = _playerRequest.Owner != CameraPlayerTrackOwner.None;
            bool lensRequested=nativeMotion.Follow && nativeMotion.LockLens;
            if (lensRequested || nativeMotion.Cinematic || nativeMotion.Breathing || nativeMotion.FixedPoint || playerRequested)
                foreach (long poseSite in new long[] { 0x1938675, 0x1938CFD, 0x1939125 })
                    if (!_memory.Read(_memory.ModuleBase + poseSite, 8).SequenceEqual(Convert.FromHexString("C578299040010000")))
                        throw new InvalidDataException("原生镜头朝向写入校验失败");
            if (nativeMotion.Follow || nativeMotion.SmoothMovement || nativeMotion.FixedPoint || playerRequested)
                foreach (long positionSite in new long[] { 0x1938358, 0x193868C, 0x1938CEA, 0x1939112 })
                    if (!_memory.Read(_memory.ModuleBase + positionSite, 8).SequenceEqual(Convert.FromHexString("C5F8298030010000")))
                        throw new InvalidDataException("原生镜头位置写入校验失败");
            if (lensRequested || nativeMotion.FixedPoint || _motion.FixedPoint || playerRequested || _playerData != 0)
            {
                // Fixed-point release also updates the native yaw/pitch target,
                // damped value and velocity. Pin their actual producer stores.
                foreach (var (site, bytes) in new[] {
                    (0x1937FED, "C5F8298E20010000"), (0x19380E1, "C5F8299610010000"),
                    (0x19380F3, "C5F8298600010000") })
                    if (!_memory.Read(_memory.ModuleBase + site, 8).SequenceEqual(Convert.FromHexString(bytes)))
                        throw new InvalidDataException("原生镜头角度交接校验失败");
            }
            if ((zoomSettings.Enabled || nativeMotion.Active || playerRequested) && _zoomClock == 0)
            {
                long clock = _memory.ResolvePerformanceCounter();
                _memory.Write(_cave + 4160, BitConverter.GetBytes(clock));
                _memory.Write(_cave + 4224, BitConverter.GetBytes(Stopwatch.Frequency));
                _zoomClock = clock;
            }
            if (ownerChanged || _wideEnabled != enableWideAngle || _smoothEnabled != zoomSettings.Enabled)
                _memory.Write(_cave + 4208, BitConverter.GetBytes(++_zoomGeneration));
            if (_wideEnabled != enableWideAngle)
                _memory.Write(_cave + 4100, BitConverter.GetBytes(enableWideAngle ? WideExtensionRadians : 0));
            if (_smoothStrength != zoomSettings.Strength || _smoothRate != zoomSettings.Rate)
                _memory.Write(_cave + 4156, BitConverter.GetBytes(zoomSettings.SmoothSeconds));
            if (_smoothEnabled != zoomSettings.Enabled)
                _memory.Write(_cave + 4152, BitConverter.GetBytes(zoomSettings.Enabled ? 1 : 0));
            _wideEnabled = enableWideAngle; _smoothEnabled = zoomSettings.Enabled; _smoothStrength = zoomSettings.Strength;
            _smoothRate = zoomSettings.Rate;
            long follow=_cave+4096+3968;
            bool refreshModel=nativeMotion.Follow && nativeMotion.NeedsHeading && (!_motion.NeedsHeading || _memory.Int32(follow+48)==1);
            if (ownerChanged || _motion != nativeMotion || _focusScene != actor.Position || refreshModel)
            {
                // Strength/rhythm edits keep the trajectory and breathing phase.
                // Toggling cinematic mode and changing ownership start afresh.
                if (ownerChanged || _motion.Cinematic != nativeMotion.Cinematic)
                    _motionGeneration++;
                byte[] configuration = BitConverter.GetBytes(nativeMotion.Cinematic ? 1 : 0)
                    .Concat(BitConverter.GetBytes(nativeMotion.SmoothSeconds))
                    .Concat(BitConverter.GetBytes(nativeMotion.Breathing ? 1 : 0))
                    .Concat(BitConverter.GetBytes(nativeMotion.Amplitude))
                    .Concat(BitConverter.GetBytes(nativeMotion.Frequency))
                    .Concat(BitConverter.GetBytes(_motionGeneration)).ToArray();
                _memory.Write(_cave + 4232, configuration);
                if (ownerChanged || _motion.SmoothMovement != nativeMotion.SmoothMovement)
                    _movementGeneration++;
                byte[] movementConfiguration = BitConverter.GetBytes(nativeMotion.SmoothMovement ? 1 : 0)
                    .Concat(BitConverter.GetBytes(nativeMotion.MovementSeconds))
                    .Concat(BitConverter.GetBytes(_movementGeneration)).ToArray();
                _memory.Write(_cave + 4360, movementConfiguration);
                bool rebind=refreshModel || ownerChanged || _focusScene!=actor.Position || _motion.Follow!=nativeMotion.Follow
                    || _motion.FollowActor?.Uid!=nativeMotion.FollowActor?.Uid || _motion.FollowActor?.Target!=nativeMotion.FollowActor?.Target;
                // 独立更新缓动时长，拖动滑块时不重置构图或跟随速度。
                if(nativeMotion.Follow && (rebind || _motion.FollowSmoothness!=nativeMotion.FollowSmoothness))
                    _memory.Write(follow+68,BitConverter.GetBytes(nativeMotion.FollowSmoothness));
                if(rebind || _motion.FollowMode!=nativeMotion.FollowMode || _motion.FollowFlags!=nativeMotion.FollowFlags)
                {
                    if(rebind)
                    {
                        _memory.Write(follow,BitConverter.GetBytes(0));
                        _followCommand=0;
                        if(nativeMotion.Follow)
                        {
                            try { BindFollowActor(follow,nativeMotion,actor.Context,actor.Player,actor.Position); }
                            catch(InvalidDataException) { nativeMotion=nativeMotion with{Follow=false,FollowActor=null}; }
                        }
                    }
                    if(nativeMotion.Follow)
                    {
                        _followCommand=(_followGeneration<<5)|nativeMotion.FollowFlags|(nativeMotion.FollowMode==CameraFocusMode.Soft?2u:1u);
                        _memory.Write(follow,BitConverter.GetBytes(_followCommand));
                    }
                }
                bool focusRequestChanged = _motion.FixedPoint != nativeMotion.FixedPoint
                    || _motion.FocusDistance != nativeMotion.FocusDistance || _motion.FocusRevision != nativeMotion.FocusRevision
                    || _motion.FocusTarget != nativeMotion.FocusTarget;
                if (focusRequestChanged) _focusGeneration++;
                if (ownerChanged || focusRequestChanged || _focusScene != actor.Position || _motion.FocusMode != nativeMotion.FocusMode)
                {
                    // Publish this optional config busy, then arm last so a
                    // game frame cannot capture a half-published world point.
                    _memory.Write(_cave + 4488, BitConverter.GetBytes(-1));
                    _memory.Write(_cave + 4220, BitConverter.GetBytes((int)nativeMotion.FocusMode));
                    _memory.Write(_cave + 4492, BitConverter.GetBytes((float)nativeMotion.FocusDistance)
                        .Concat(BitConverter.GetBytes(_focusGeneration)).ToArray());
                    _memory.Write(_cave + 4504, BitConverter.GetBytes(actor.Position));
                    var target=nativeMotion.FocusTarget;
                    _memory.Write(_cave+4624,BitConverter.GetBytes(target?.X??0).Concat(BitConverter.GetBytes(target?.Y??0)).Concat(BitConverter.GetBytes(target?.Z??0)).ToArray());
                    _memory.Write(_cave + 4488, BitConverter.GetBytes(nativeMotion.FixedPoint ? target==null?1:2 : 0));
                    _focusScene = actor.Position;
                }
                _motion = nativeMotion;
            }
            bool playerFrames = PublishPlayerTracking(actor.Context,actor.Player,actor.Position,inDrone,_droneAvailable,motionPaused);
            bool motionConfirmed = !motionPaused && (nativeMotion.Cinematic || nativeMotion.Breathing) && wideCamera && MotionReadback(active);
            bool movementConfirmed = !motionPaused && nativeMotion.SmoothMovement && wideCamera && MovementReadback(active);
            CameraFocusStatus focusStatus = !motionSettings.FixedPoint ? CameraFocusStatus.Off : motionPaused ? CameraFocusStatus.Paused
                : FocusReadback(active, actor.Position, inDrone);
            bool focusHandoff = !nativeMotion.FixedPoint && _memory.Int32(_cave + 4500) is 1 or 3;
            _memory.Write(_cave + 4096, BitConverter.GetBytes((enableWideAngle || zoomSettings.Enabled || nativeMotion.Active || focusHandoff || playerFrames || _shots?.Active==true || _routes?.Active==true) && wideCamera ? 120 : 0));
            string message = confirmed && enableWideAngle ? "已注入 · 广角上限 130°，请使用游戏内变焦"
                : enableWideAngle && wideCamera ? "已注入 · 正在核对游戏内变焦输出…"
                : inDrone ? "已注入 · 正在使用游戏原生无人机"
                : inCamera ? "已注入 · 正在使用游戏原生相机"
                : enableWideAngle ? "已注入 · 超广角已开启，等待进入游戏相机取景" : "已注入 · 超广角未开启";
            try {
                bool flying=inDrone&&_droneAvailable&&!detachDrone;
                UpdateFlight(flying?new FlightOwner(active,actor.Context,actor.Player):null);
                if(flying&&_flightPercent!=100)message+=" · 飞行速度 "+_flightPercent+"%";
            }catch(Exception speedError){message+=" · 移速未生效："+speedError.Message;}
            if (zoomSettings.Enabled) message += " · 鼠标变焦平滑 " + zoomSettings.Strength + "% / 速率 " + zoomSettings.Rate + "%" + (motionPaused ? "，机位锁定期间暂停" : !wideCamera ? "，等待手持／无人机取景（实验）" : confirmed ? "，原生变焦已应用（实验）" : "，正在核对输出…");
            string motionNotice = motionPaused ? "，机位锁定期间暂停" : nativeMotion.FixedPoint && inDrone ? "，固定点注视接管朝向"
                : !wideCamera ? "，等待手持／无人机取景（实验）"
                : motionConfirmed ? "，已应用（实验）" : "，正在核对朝向…";
            if (motionSettings.Cinematic) message += " · 电影模式转向 " + motionSettings.Smoothness + "% / 速率 " + motionSettings.CinematicRate + "%" + motionNotice;
            if (motionSettings.Breathing) message += " · 呼吸感晃动 " + motionSettings.BreathStrength + "% / " + motionSettings.BreathsPerMinute + " 次/分" + motionNotice;
            if (motionSettings.SmoothMovement) message += " · 平滑移动 " + motionSettings.MovementStrength + "% / 速率 " + motionSettings.MovementRate + "%"
                + (motionPaused ? "，机位锁定期间暂停" : !wideCamera ? "，等待手持／无人机取景（实验）"
                    : movementConfirmed ? "，已应用（实验）" : "，正在核对位置…");
            if (motionSettings.FixedPoint) message += " · 无人机固定点注视 / "
                + (nativeMotion.FocusMode == CameraFocusMode.Soft ? "柔和跟随" : "严格锁定") + "（实验）"
                + (focusStatus == CameraFocusStatus.Paused ? "，机位锁定期间暂停" : focusStatus == CameraFocusStatus.NeedsReset ? "，请重新定点"
                    : !inDrone ? "，等待无人机取景" : focusStatus == CameraFocusStatus.Active ? "，正在注视固定点"
                    : focusStatus == CameraFocusStatus.NearTarget ? "，已到目标附近，保持上次朝向" : "，等待有效机位读回…");
            if (motionSettings.FixedPoint && motionSettings.HighlightTarget) message += sceneError != null ? " · 目标点高亮暂缓：" + sceneError
                : " · 目标点高亮已开启，仅显示有效无人机定点";
            if (droneError != null) message += " · 无人机更新失败：" + droneError;
            else if (_drone.Enabled) message += enableDrone ? " · 无人机已启用" : " · 无人机待关闭，请先在游戏内退出无人机";
            if (_droneDetach?.Enabled == true) message += " · 无人机机位已锁定（实验），关闭子项恢复飞行操控";
            else if (_droneAvailable && detachDrone && droneError == null) message += " · 等待进入无人机后锁定机位（实验）";
            if (poseError != null) message += " · 无人机姿势修复暂缓：" + poseError;
            else if (_dronePoseRequested) message += _dronePose?.Enabled == true ? " · 无人机姿势修复已应用（实验）" : " · 无人机姿势修复等待本地无人机取景（实验）";
            if (iconHideError != null) message += " · 图标隐藏修复暂缓：" + iconHideError;
            else if (_iconHideRequested) message += _iconHide?.Enabled == true ? " · 图标隐藏修复已就绪，跟随原生隐藏状态" : " · 图标隐藏修复等待原生录像图标绘制";
            if (droneOwnership == CameraDroneOwnership.Owned) message += " · 当前账号已拥有无人机";
            else if (droneOwnership == CameraDroneOwnership.Unknown) message += " · 无人机拥有状态待确认";
            if (aspectError != null) message += " · 拍摄比例暂缓：" + aspectError;
            else if (aspect != CameraAspect.Native) message += " · 成片居中裁切 " + CameraAspects.Name(aspect) + (inCamera ? "" : "，等待取景");
            if (sceneError != null) message += " · 取景遮罩暂缓：" + sceneError;
            else if (aspectError == null && inCamera && aspect != CameraAspect.Native) message += _scene?.AdjustmentNotice != null ? " · 遮罩保持上一设置" : _scene?.CurrentApplied == true ? " · 原生场景框外模糊" : " · 正在准备取景遮罩…";
            if (filter != CameraFilter.None)
                message += $" · {CameraFilters.Name(filter)} {filterStrength}%" + (strength == 0 ? "（原始画面）"
                    : aspectError != null || sceneError != null ? "，滤镜暂缓"
                    : !inCamera ? "，等待取景" : _scene?.AdjustmentNotice != null ? "，新设置未应用" : _scene?.CurrentApplied == true ? "，取景与照片生效" : "，正在准备滤镜…");
            if (quality.Enabled) message += " · 高清照片（渲染 " + quality.RenderPercent / 100.0 + "× / JPEG 100 / 细节 " + quality.Detail + "%" + (quality.SceneResolution ? " / 完整场景采样" : "") + "）" + (aspectError != null || sceneError != null ? "暂缓" : !inCamera ? "等待取景" : _scene?.AdjustmentNotice != null ? "，细节保持上一设置" : "（实验）");
            if (professional.Active) message += (professional.Enabled ? " · 专业功能" : " · 构图线") + (sceneError != null || aspectError != null ? "暂缓" : !inCamera ? "等待取景" : _scene?.AdjustmentNotice != null ? "保持上一设置" : _scene?.CurrentApplied == true ? "已应用（实验）" : "准备中…");
            if (_scene?.AdjustmentNotice != null && inCamera) message += " · " + _scene.AdjustmentNotice;
            if (recordingError != null) message += " · 录像增强暂缓：" + recordingError;
            else if (recordingMessage != null) message += " · " + recordingMessage;
            if(_shots?.Active==true)message+=" · 虚拟机位已应用";
            bool following=nativeMotion.Follow && wideCamera && FollowReadback(active);
            if(motionSettings.Follow)message+=following?" · 跟随拍摄已生效":!inDrone||motionPaused?" · 跟随拍摄等待无人机可用":motionSettings.NeedsHeading?" · 跟随拍摄等待演员及模型朝向确认":" · 跟随拍摄等待演员确认";
            bool rotationApplied = false;
            if(rotationError!=null)message+=" · 镜头旋转暂缓："+rotationError;
            else if(_rotationSettings.Enabled)message+=" · "+_rotation.Status(out rotationApplied)+(_rotationSettings.Smooth?"（平滑）":"");
            return new(true, inCamera, message, frame.Width > 0 ? aspect : CameraAspect.Native, frame.Width, frame.Height, inDrone, focusStatus,
                new(enableWideAngle && confirmed, droneError == null && _drone.Enabled,
                    droneError == null && _droneDetach?.Enabled == true && inDrone,
                    rotationApplied, rotationApplied && _rotationSettings.Smooth, _dronePose?.Enabled == true, _iconHide?.Enabled == true,following), droneOwnership);
        }
        catch (Exception ex)
        {
            _droneAvailable = false;
            DisarmPlayers();
            _shots?.Disarm();
            _routes?.Disarm();
            _rotation?.Disarm();
            if(_cave!=0)DisableRouteMarker(_cave+4096+CameraRouteMarker.Offset);
            _memory.Write(_cave + 4096, BitConverter.GetBytes(0));
            _aspect?.Disarm();
            _scene?.Disarm();
            _subject?.Disarm();
            _recording?.Disarm();
            _droneDetach?.Disarm();
            _dronePose?.Disarm();
            _iconHide?.Disarm();
            _skating?.Disarm();
            if(_flight.Pending){
                try {UpdateFlight(null);}catch(Exception failure){return new(true,false,"更新暂缓，移速待恢复："+failure.Message);}
            }
            return new(true, false, "已注入 · 更新暂缓：" + ex.Message);
        }
    }
    private bool MotionReadback(long active)
    {
        byte[] state = _memory.Read(_cave + 4232, 128);
        uint applied = BitConverter.ToUInt32(state, 64);
        bool advanced = applied != _lastMotionApplied; _lastMotionApplied = applied;
        if (!advanced || BitConverter.ToInt32(state, 52) != 1
            || BitConverter.ToUInt32(state, 56) != _motionGeneration || (BitConverter.ToInt32(state, 60) & 1) != 0
            || BitConverter.ToInt64(state, 40) != active) return false;
        long node = _memory.Pointer(_memory.Pointer(active + 0x88) + 0x10);
        if (BitConverter.ToInt64(state, 32) != node) return false;
        byte[] actual = _memory.Read(node + 0x140, 12);
        float length = 0;
        for (int i = 0; i < 3; i++)
        {
            float output = BitConverter.ToSingle(state, 96 + i * 4);
            float current = BitConverter.ToSingle(actual, i * 4);
            if (!float.IsFinite(output) || !float.IsFinite(current) || MathF.Abs(output - current) > 0.00001f) return false;
            length += output * output;
        }
        return length is > 0.99f and < 1.01f && _memory.Int32(_cave + 4292) == BitConverter.ToInt32(state, 60);
    }
    private void InvalidateFocus()
    {
        int status = _memory.Int32(_cave + 4500);
        if (status is 1 or 3)
        {
            _memory.Write(_cave + 4608, BitConverter.GetBytes(3));
            _memory.Write(_cave + 4500, BitConverter.GetBytes(2));
        }
    }
    private uint _followGeneration, _followCommand;
    private bool FollowReadback(long camera)
    {
        var data=_memory.Read(_cave+4096+3968,56);
        long age=Stopwatch.GetTimestamp()-BitConverter.ToInt64(data,40);
        return BitConverter.ToUInt32(data,4)==_followCommand && BitConverter.ToInt64(data,24)==camera
            && BitConverter.ToUInt32(data,52)==1 && age>=0 && age<Stopwatch.Frequency/2;
    }
    private bool MovementReadback(long active)
    {
        byte[] state = _memory.Read(_cave + 4360, 128);
        uint applied = BitConverter.ToUInt32(state, 52);
        bool advanced = applied != _lastMovementApplied; _lastMovementApplied = applied;
        if (!advanced || BitConverter.ToInt32(state, 12) != 1
            || BitConverter.ToUInt32(state, 44) != _movementGeneration || (BitConverter.ToInt32(state, 48) & 1) != 0
            || BitConverter.ToInt64(state, 32) != active) return false;
        long node = _memory.Pointer(_memory.Pointer(active + 0x88) + 0x10);
        if (BitConverter.ToInt64(state, 24) != node) return false;
        byte[] actual = _memory.Read(node + 0x130, 12);
        for (int i = 0; i < 3; i++)
        {
            float output = BitConverter.ToSingle(state, 116 + i * 4);
            float current = BitConverter.ToSingle(actual, i * 4);
            if (!float.IsFinite(output) || !float.IsFinite(current) || MathF.Abs(output - current) > 0.00001f) return false;
        }
        return _memory.Int32(_cave + 4408) == BitConverter.ToInt32(state, 48);
    }
    private CameraFocusStatus FocusReadback(long active,long scene,bool inDrone)
    {
        byte[] state = _memory.Read(_cave + 4488, 120);
        uint sequence = BitConverter.ToUInt32(state, 76);
        if ((sequence & 1) != 0 || BitConverter.ToUInt32(state, 72) != _focusGeneration) return CameraFocusStatus.Waiting;
        int status = BitConverter.ToInt32(state, 12);
        if (status == 2) return CameraFocusStatus.NeedsReset;
        if (!inDrone || status is not (1 or 3) || BitConverter.ToInt64(state, 32) != active
            || BitConverter.ToInt64(state, 40) != _ownerContext || BitConverter.ToInt64(state, 48) != _ownerPlayer
            || BitConverter.ToInt64(state, 56) != scene) return CameraFocusStatus.Waiting;
        uint applied = BitConverter.ToUInt32(state, 80);
        bool advanced = applied != _lastFocusApplied; _lastFocusApplied = applied;
        long node = _memory.Pointer(_memory.Pointer(active + 0x88) + 0x10);
        if (!advanced || BitConverter.ToInt64(state, 24) != node) return CameraFocusStatus.Waiting;
        byte[] actual = _memory.Read(node + 0x140, 12);
        float length=0;
        for (int i=0;i<3;i++)
        {
            float output=BitConverter.ToSingle(state,108+i*4),current=BitConverter.ToSingle(actual,i*4);
            if (!float.IsFinite(output)||!float.IsFinite(current)||MathF.Abs(output-current)>0.00001f) return CameraFocusStatus.Waiting;
            length+=output*output;
        }
        return length is > 0.99f and < 1.01f && _memory.Int32(_cave+4564)==sequence
            ? status==3 ? CameraFocusStatus.NearTarget : CameraFocusStatus.Active : CameraFocusStatus.Waiting;
    }
    public void Dispose()
    {
        if (_disposed) return;
        if (_memory != null && !_memory.HasExited)
        {
            _subject?.Disarm();
            DisarmPlayers();
            _rotation?.Disarm();
            if(_cave!=0)DisableRouteMarker(_cave+4096+CameraRouteMarker.Offset);
            if (_cave != 0) _memory.Write(_cave + 4096, BitConverter.GetBytes(0));
            _shots?.Disarm();
            _routes?.Disarm();
            _aspect?.Disarm();
            _scene?.Disarm();
            _recording?.Disarm();
            _droneDetach?.Disarm();
            _dronePose?.Disarm();
            _iconHide?.Disarm();
            UpdateFlight(null);
            _iconHide?.Restore();
            _skating?.Disarm();
            _skating?.Restore();
            _dronePose?.Restore();
            _droneDetach?.Restore();
            _recording?.Restore();
            if (_drone?.Enabled == true)
            {
                var actor = LocalActorResolver.Resolve(_memory, _layout);
                long manager = _memory.Pointer(actor.Context + 0x878);
                long active = BitConverter.ToInt64(_memory.Read(manager + 0x70, 8));
                bool inDrone = active >= 0x10000 && _memory.Byte(active + 0x64) == 1
                    && _memory.Pointer(active + 0x48) == actor.Player && _memory.Byte(active + 0x38) == 4;
                if (!_drone.Restore(inDrone))
                    throw new InvalidOperationException("请先在游戏内退出无人机，再关闭注入或退出工具");
            }
            if (_mayBeInstalled)
            {
                long site = _memory.ModuleBase + CameraHookCode.Site;
                if (!_memory.Read(site, CameraHookCode.Original.Length).SequenceEqual(CameraHookCode.Original))
                    _memory.Patch(site, _jump, CameraHookCode.Original);
                _mayBeInstalled = false;
            }
            _aspect?.Restore();
            _scene?.Restore();
            _subject?.Dispose();
            _rotation?.Restore();
            // Already-entered trampolines may still return after the detour is removed.
            // Leave their inert pages until process exit, as with the other Core hooks.
            if (_cave != 0 && !_everInstalled) _memory.FreeUninstalled(_cave);
        }
        _memory?.Dispose(); _disposed = true;
    }
    // Read-only sampling runs independently of the update loop. It never renews
    // a heartbeat or changes camera state, even when the game is unresponsive.
    internal object ReadDiagnostics()
    {
        if (_memory == null || _cave == 0) return null;
        byte[] state = _memory.Read(_cave + 4096, 512);
        object nativeCamera;
        try
        {
            var actor = LocalActorResolver.Resolve(_memory, _layout);
            long active = _memory.Pointer(_memory.Pointer(actor.Context + 0x878) + 0x70);
            bool local = _memory.Pointer(active + 0x48) == actor.Player && _memory.Byte(active + 0x64) == 1;
            nativeCamera = new { Active = active, Local = local, Mode = _memory.Byte(active + 0x38),
                Recording = _memory.Byte(_memory.Pointer(actor.Context + 0x78) + 0x2F18),
                Angles = local ? Convert.ToHexString(_memory.Read(active + 0x100, 48)) : null };
            if (LocalActorResolver.Resolve(_memory, _layout) != actor) nativeCamera = new { ReadError = "角色正在切换" };
        }
        catch (Exception ex) { nativeCamera = new { ReadError = ex.Message }; }
        return new { Module = _memory.ModuleBase, Cave = _cave,
            HookState = Convert.ToHexString(state), FocusLossReason = _memory.Int32(_cave + 4608),
            ShotRequest = Convert.ToHexString(_memory.Read(_cave + 4096 + CameraShotProtocol.RequestOffset,16)),
            ShotRig = Convert.ToHexString(_memory.Read(_cave + 4096 + CameraShotProtocol.RigOffset,88)),
            Route = _routes?.Read(),
            DronePose = _dronePose?.ReadDiagnostics(), IconHide = _iconHide?.ReadDiagnostics(), Skating = _skating?.ReadDiagnostics(), Recording = _recording?.ReadDiagnostics(), Camera = nativeCamera, Scene = _scene?.ReadDiagnostics(), Rotation = _rotation?.ReadDiagnostics(),
            PlayerTracking = new { Owner=_playerRequest.Owner, _playerRequest.Height, _playerRequest.Soft, PlayerTrackingNotice,
                State=_playerData==0?null:Convert.ToHexString(_memory.Read(_playerData+128,56)) } };
    }
}

