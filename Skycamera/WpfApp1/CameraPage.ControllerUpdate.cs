#nullable enable
using System.Windows;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraPage
{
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
        if(w.Controller is ICameraIconHideController icons)icons.SetIconHideRepair(w.IconHideRequested);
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
            w.Target, Look = look, Drone = w.DroneRequested, DroneLocked = w.DroneDetachRequested, DronePoseRepair = w.DronePoseRequested, IconHideRepair = w.IconHideRequested, Skating = w.SkatingRequested, SkatingHeading = w.SkatingHeadingRequested, SkatingUpright = w.SkatingUprightRequested,
            ExtendRecording = w.RecordingDurationRequested, w.RecordingHours, GameFpsEnabled = w.GameFpsRequested, w.GameFps,
            w.Zoom, w.Motion, w.Orbit, Rotation=w.Rotation with { Keys=_rotationKeys }, w.RouteTargetHighlight, w.RouteTargetSeeThrough, RouteTarget = w.Route.Target,
            w.ShowWorldRoute, w.ShowWorldCameras, w.ShowManualRoute, w.ShowManualCameras,
            PlayerTracking=new {w.PlayerRequest.Owner,w.PlayerRequest.Height,w.PlayerRequest.Soft,Slot=w.PlayerRequest.Player?.Slot} });
        if(w.Controller is ICameraRouteMarkerController marker)marker.SetRouteMarker(w.RouteTargetHighlight?(ReferenceEquals(w.RouteTargetDraftRoute,w.Route)?w.RouteTargetDraft:w.Route.Target):null,w.RouteTargetSeeThrough);
        if(w.Controller is ICameraFlightSpeed flight)flight.SetFlightSpeed(w.FlightPercent);
        if(w.Controller is ICameraRotationController rotation)rotation.SetRotation(w.Rotation with { Keys=_rotationKeys, Enabled=w.Rotation.Enabled&&!w.RouteProgress.Active&&!w.RouteStarting,
            FpvFlight=false, ManualInput=w.Rotation.Enabled });
        var motion=w.Motion;
        if(motion.Follow)motion=motion with{FollowActor=w.FollowActor};
        if(motion.FixedPoint&&w.InDrone&&!w.DroneDetachRequested&&w.FocusDraft is {} draft
            &&ReferenceEquals(w.FocusDraftOrigin,w.FocusPoint)&&draft.Map==w.SpatialPose?.Map)
            motion=motion with{FocusTarget=draft};
        var renderProfessional = look.Professional;
        var renderFilter = renderProfessional.Enabled && !CameraFilters.IsSpecial(look.Filter) ? CameraFilter.None : look.Filter;
        // 同一帧使用同一份快照，避免切换时两路拿到不同设置。
        bool optimize = w.GameFpsRequested;
        int fps = w.GameFps;
        var result = w.Controller!.Update(
        enableWideAngle: look.WideAngle, enableDrone: w.DroneRequested, aspect: look.Aspect,
        enableRecording: optimize, recordingFps: fps, enableGameFps: optimize, gameFps: fps,
        filter: renderFilter, filterStrength: look.FilterStrength, detachDrone: w.DroneDetachRequested,
        professional: look.Professional, quality: look.Quality, zoomSettings: w.Zoom, motionSettings: motion,
        extendRecording: optimize && w.RecordingDurationRequested, recordingHours: w.RecordingHours);
        SkyCameraDebug.Changed($"result:{w.Target.ProcessId}:{w.Target.CreatedFileTime}", "camera.game-result", new { w.Target, Result = result });
        return result;
    }
    private static void ObserveWorkspace(Workspace w) => SkyCameraDebug.Changed($"workspace:{w.Target.ProcessId}:{w.Target.CreatedFileTime}",
        "camera.workspace", new { w.Target, w.Running, w.Injected, w.InCamera, w.InDrone, w.Stopping, w.Status, w.ActivationError,
            w.RestorationFailed, w.Features, w.Focus, w.DroneOwnership,
            w.RouteBusy, w.RouteNotice, w.RouteLoadError, w.RouteProgress, w.SelectedRoute,
            w.OrbitEnabled,w.OrbitBusy,w.OrbitProgress,w.OrbitNotice,
            w.MonitorEnabled, w.MonitorNotice });
}
