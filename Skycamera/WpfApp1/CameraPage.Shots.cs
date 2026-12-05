#nullable enable
using System.Windows;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraPage
{
    private sealed record ShotOperation(int Kind, string Name, CameraShot? Shot, CameraShotLook Look);
    internal Func<GameProcessIdentity, CameraShotStore> CreateShotStore = target => new(target);
    internal readonly record struct ShotsState(CameraShot[] Items, Guid? Selected, string Name, bool CanManage,
        bool CanOperate, bool Busy, string Notice);
    internal ShotsState Shots => new(_workspace?.Shots ?? Array.Empty<CameraShot>(), _workspace?.SelectedShot,
        _workspace?.ShotName ?? "", _workspace != null && !_stopping && !_workspace.Stopping && !_workspace.ShotBusy && !_workspace.RouteBusy && !RouteActive && !OrbitOccupies(_workspace) && _workspace.ShotLoadError.Length == 0,
        CanUseDrone && !RouteActive && _workspace != null && !OrbitOccupies(_workspace) && _workspace?.InDrone == true && !_workspace.DroneDetachRequested && _workspace.Controller is ICameraRigController,
        _workspace?.ShotBusy == true,
        _workspace == null ? "请先选择游戏进程。" : _workspace.ShotLoadError.Length != 0 ? _workspace.ShotLoadError
        : _workspace.ShotBusy ? "正在等待无人机帧确认…" : _workspace.DroneDetachRequested ? "请先关闭“锁定无人机”，再记录或切换机位。"
        : !_workspace.InDrone ? "请开启注入并进入无人机取景；仅无人机可记录、切换和恢复原生机位。" : _workspace.ShotNotice);
    internal void SelectShot(Guid? id)
    {
        if (_workspace == null || _workspace.ShotBusy) return;
        _workspace.SelectedShot = id;
        if (_workspace.Shots.FirstOrDefault(s => s.Id == id) is { } shot) _workspace.ShotName = shot.Name;
        if (_workspace.SecondaryShot != null)
        {
            _workspace.SecondaryShot = _workspace.Shots.FirstOrDefault(s => s.Id == id);
            _workspace.SecondaryImage = null;
            _workspace.SecondaryNotice = "正在更换副机位预览…";
        }
        Refresh();
    }
    internal void SetShotName(string name) { if (_workspace != null && !_workspace.ShotBusy) _workspace.ShotName = name; }
    internal void RecordShot() => QueueShot(1);
    internal void SwitchShot() => QueueShot(2);
    internal void ResetShot() => QueueShot(3);
    private void QueueShot(int kind)
    {
        if (!Shots.CanOperate || (kind != 3 && !Shots.CanManage) || _workspace == null) return;
        var w = _workspace;
        try
        {
            string name = kind == 1 ? CameraShot.UniqueName(w.ShotName, w.Shots) : "";
            var shot = w.Shots.FirstOrDefault(s => s.Id == w.SelectedShot);
            if (kind == 2 && shot == null) return;
            if (kind == 1 && w.Shots.Length >= 256) throw new InvalidOperationException("最多记录 256 个机位，请先删除不需要的机位");
            w.ShotBusy = true;
            Interlocked.Exchange(ref w.PendingShot, new(kind, name, shot, kind == 2 ? shot!.Look : CurrentLook(w)));
        }
        catch (Exception ex) { w.ShotNotice = ex.Message; }
        Refresh();
    }
    internal void RenameShot() => EditShots(false);
    internal void DeleteShot() => EditShots(true);
    private void EditShots(bool delete)
    {
        if (!Shots.CanManage || _workspace == null) return;
        var w = _workspace;
        try
        {
            var shot = w.Shots.FirstOrDefault(s => s.Id == w.SelectedShot);
            if (shot == null) return;
            var changed = delete ? w.Shots.Where(s => s.Id != shot.Id).ToArray()
                : w.Shots.Select(s => s.Id == shot.Id ? s with { Name = CameraShot.UniqueName(w.ShotName, w.Shots, shot.Id) } : s).ToArray();
            w.ShotStore!.Save(changed); w.Shots = changed;
            if (!delete) w.ShotName = changed.First(s => s.Id == shot.Id).Name;
            if (delete) w.SelectedShot = null;
            if (w.SecondaryShot?.Id == shot.Id)
            {
                w.SecondaryShot = delete ? null : changed.First(s => s.Id == shot.Id);
                w.SecondaryImage = null;
            }
            w.ShotNotice = delete ? "机位已删除。" : "机位已重命名。";
        }
        catch (Exception ex) { w.ShotNotice = "机位未更改：" + ex.Message; }
        Refresh();
    }
    private static CameraShotLook CurrentLook(Workspace w) => new(w.WideAngleRequested, w.AspectRequested,
        w.FilterRequested, w.FilterStrength, w.Professional, w.Quality);
    private CameraStatus UpdateController(Workspace w, CameraShotLook look)
    {
        if(w.Controller is ICameraSkatingController skating) {
            skating.SetSkatingOptimization(w.SkatingRequested);
            skating.SetSkatingHeadingLock(w.SkatingRequested && w.SkatingHeadingRequested);
            skating.SetSkatingUpright(w.SkatingRequested && w.SkatingUprightRequested);
        }
        if(w.Controller is ICameraDronePoseController pose)pose.SetDronePoseRepair(w.DronePoseRequested);
        if(w.Controller is ICameraSubjectController subject)subject.SetSubject(w.SubjectRequest);
        if(w.Controller is ICameraPlayerTrackingController players)players.SetPlayerTracking(w.PlayerRequest);
        if(w.Controller is ICameraRouteVisualController visuals){
            var orbit=OrbitTarget(w);
            if(w.OrbitProgress.Active&&orbit!=null)orbit=orbit with{X=w.OrbitProgress.X,Y=w.OrbitProgress.Y,Z=w.OrbitProgress.Z};
            var preview=orbit==null?CameraRoute.Empty:w.OrbitPreview?.Target==orbit?w.OrbitPreview:w.OrbitPreview=w.Orbit.Preview(orbit);
            bool manual=w.OrbitProgress.Active||w.ManualPreviewVisible&&!w.RouteProgress.Active;
            visuals.SetRouteVisuals(manual?preview:w.Route,manual?w.ShowManualRoute:w.ShowWorldRoute,manual?w.ShowManualCameras:w.ShowWorldCameras);
        }
        SkyCameraDebug.Changed($"request:{w.Target.ProcessId}:{w.Target.CreatedFileTime}", "camera.request", new {
            w.Target, Look = look, Drone = w.DroneRequested, DroneLocked = w.DroneDetachRequested, DronePoseRepair = w.DronePoseRequested, Skating = w.SkatingRequested, SkatingHeading = w.SkatingHeadingRequested, SkatingUpright = w.SkatingUprightRequested,
            Recording = w.RecordingRequested, w.RecordingFps, GameFpsEnabled = w.GameFpsRequested, w.GameFps,
            w.Zoom, w.Motion, w.Orbit, Rotation=w.Rotation with { Keys=_rotationKeys }, w.RouteTargetHighlight, w.RouteTargetSeeThrough, RouteTarget = w.Route.Target,
            w.ShowWorldRoute, w.ShowWorldCameras, w.ShowManualRoute, w.ShowManualCameras,
            PlayerTracking=new {w.PlayerRequest.Owner,w.PlayerRequest.Height,w.PlayerRequest.Soft,Slot=w.PlayerRequest.Player?.Slot} });
        if(w.Controller is ICameraRouteMarkerController marker)marker.SetRouteMarker(w.RouteTargetHighlight?(ReferenceEquals(w.RouteTargetDraftRoute,w.Route)?w.RouteTargetDraft:w.Route.Target):null,w.RouteTargetSeeThrough);
        if(w.Controller is ICameraRotationController rotation)rotation.SetRotation(w.Rotation with { Keys=_rotationKeys, Enabled=w.Rotation.Enabled&&!w.RouteProgress.Active&&!w.RouteStarting });
        var motion=w.Motion;
        if(motion.FixedPoint&&w.InDrone&&!w.DroneDetachRequested&&w.FocusDraft is {} draft
            &&ReferenceEquals(w.FocusDraftOrigin,w.FocusPoint)&&draft.Map==w.SpatialPose?.Map)
            motion=motion with{FocusTarget=draft};
        var result = w.Controller!.Update(
        enableWideAngle: look.WideAngle, enableDrone: w.DroneRequested, aspect: look.Aspect,
        enableRecording: w.RecordingRequested, recordingFps: w.RecordingFps, enableGameFps: w.GameFpsRequested, gameFps: w.GameFps,
        filter: look.Filter, filterStrength: look.FilterStrength, detachDrone: w.DroneDetachRequested,
        professional: look.Professional, quality: look.Quality, zoomSettings: w.Zoom, motionSettings: motion);
        SkyCameraDebug.Changed($"result:{w.Target.ProcessId}:{w.Target.CreatedFileTime}", "camera.game-result", new { w.Target, Result = result });
        return result;
    }
    private static void ObserveWorkspace(Workspace w) => SkyCameraDebug.Changed($"workspace:{w.Target.ProcessId}:{w.Target.CreatedFileTime}",
        "camera.workspace", new { w.Target, w.Running, w.Injected, w.InCamera, w.InDrone, w.Stopping, w.Status, w.ActivationError,
            w.RestorationFailed, w.Features, w.Focus, w.DroneOwnership, w.ShotBusy, w.ShotNotice, w.ShotLoadError,
            w.RouteBusy, w.RouteNotice, w.RouteLoadError, w.RouteProgress, w.SelectedShot, w.SelectedRoute,
            w.OrbitEnabled,w.OrbitBusy,w.OrbitProgress,w.OrbitNotice,
            w.MonitorEnabled, w.MonitorNotice, w.SecondaryNotice, w.SecondaryFailed });
    private async Task ExecuteShotAsync(Workspace w, ShotOperation op, CameraStatus status, CancellationToken token)
    {
        SkyCameraDebug.Record("shot.execute", new { w.Target, Operation = op });
        try
        {
            token.ThrowIfCancellationRequested();
            if (!status.Injected || !status.DroneAvailable || !status.InDrone || w.DroneDetachRequested || w.Controller is not ICameraRigController rig)
                throw new InvalidOperationException("已离开无人机取景或开启机位锁定，操作已取消");
            CameraRigCapture? capture = null;
            if (op.Kind == 1) capture = rig.CaptureRig(token);
            else if (op.Kind == 2) rig.SwitchRig(new(op.Shot!.Map, op.Shot.Pose), token);
            else rig.ResetRig(token);
            token.ThrowIfCancellationRequested();
            await Dispatcher.InvokeAsync(() =>
            {
                if (op.Kind == 1)
                {
                    var shot = new CameraShot(Guid.NewGuid(), op.Name, capture!.Map, capture.Pose, op.Look);
                    var changed = w.Shots.Append(shot).ToArray();
                    w.ShotStore!.Save(changed); w.Shots = changed; w.SelectedShot = shot.Id; w.ShotName = shot.Name;
                    w.ShotNotice = "已记录“" + shot.Name + "”，可继续移动无人机记录其他机位。";
                }
                else
                {
                    if (op.Kind == 2)
                    {
                        w.WideAngleRequested = op.Look.WideAngle; w.AspectRequested = op.Look.Aspect;
                        w.FilterRequested = op.Look.Filter; w.FilterStrength = op.Look.FilterStrength;
                        w.Professional = op.Look.Professional; w.Quality = op.Look.Quality;
                    }
                    // Preserve the recalled angle rather than allowing the old world target to turn it.
                    w.Motion = w.Motion with { FixedPoint = false }; w.Focus = CameraFocusStatus.Off;
                    w.ShotNotice = op.Kind == 2 ? "已切换到“" + op.Shot!.Name + "”；固定点注视已关闭，可在新机位重新开启。" : "已恢复原生无人机位置与操控。";
                }
            });
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { SkyCameraDebug.Exception("shot.failed", ex, w.Target); await Dispatcher.InvokeAsync(() => w.ShotNotice = "操作未完成：" + ex.Message); }
        finally { await Dispatcher.InvokeAsync(() => { w.ShotBusy = false; Refresh(); }); }
    }
}
