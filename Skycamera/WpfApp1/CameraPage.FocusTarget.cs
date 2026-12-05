#nullable enable
using System.Numerics;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraPage
{
    internal CameraRouteTarget? ManualFocusPoint => _workspace?.FocusPoint;
    internal CameraRouteTarget? ManualFocusPreview => _workspace is {} w&&ReferenceEquals(w.FocusDraftOrigin,w.FocusPoint)?w.FocusDraft??w.FocusPoint:ManualFocusPoint;
    internal float ManualFocusDistance => _workspace is {} w&&ManualFocusPreview is {} target&&w.SpatialPose is {} pose&&pose.Map==target.Map
        ?Vector3.Distance(target.Position,ManualPreviewCameraPosition(pose)):MotionControls.Settings.FocusDistance;
    private static Vector3 ManualPreviewCameraPosition(CameraSpatialPose pose)=>new(pose.X,pose.Y,pose.Z);
    internal bool CanEditManualFocus => CanUseDrone&&MotionControls.CanEdit&&_workspace?.InDrone==true&&!_workspace.DroneDetachRequested;
    internal void SetFocusDistance(float distance)
    {
        var w=_workspace;
        if(w==null||!MotionControls.CanEdit||!float.IsFinite(distance)||distance is < .1f or > 200)return;
        if(CanEditManualFocus&&w.FocusPoint is {} target&&w.SpatialPose is {} pose&&pose.Map==target.Map){
            var origin=new Vector3(pose.X,pose.Y,pose.Z);var delta=target.Position-origin;
            if(delta.LengthSquared()<.000001f)return;
            w.RouteTargetDistance=distance;w.Motion=w.Motion with{FocusDistance=distance};
            SetManualFocusPoint(origin+Vector3.Normalize(delta)*distance,target);
        }else AdjustRouteTargetDistance(distance);
    }
    internal void PreviewManualFocusPoint(CameraRouteTarget expected,Vector3? position)
    {
        if(position==null){
            bool changed=false;
            foreach(var w in _workspaces.Values)if(ReferenceEquals(w.FocusDraftOrigin,expected)){
                changed|=w.FocusDraft!=null;w.FocusDraft=null;w.FocusDraftOrigin=null;
            }
            if(changed)Refresh();return;
        }
        var workspace=_workspace;
        if(workspace==null||!CanEditManualFocus||!ReferenceEquals(workspace.FocusPoint,expected)
            ||workspace.SpatialPose?.Map!=expected.Map||!workspace.Motion.FixedPoint)return;
        var p=position.Value;var target=expected with{X=p.X,Y=p.Y,Z=p.Z};target.Validate();
        // Pin the previously captured world point so cancel restores it rather
        // than capturing a new ray from the temporarily turned camera.
        if(workspace.Motion.FocusTarget==null)workspace.Motion=workspace.Motion with{FocusTarget=expected};
        workspace.FocusDraftOrigin=expected;workspace.FocusDraft=target;Refresh();
    }
    internal bool SetManualFocusPoint(Vector3 position,CameraRouteTarget? expected=null)
    {
        var w=_workspace;
        if(w==null||!CanEditManualFocus||w.SpatialPose is not {} pose
            ||expected!=null&&!ReferenceEquals(expected,w.FocusPoint))return false;
        try{
            var target=new CameraRouteTarget(pose.Map,position.X,position.Y,position.Z);target.Validate();
            w.Motion=w.Motion with{FocusTarget=target,FixedPoint=true,FocusRevision=unchecked(w.Motion.FocusRevision+1)};
            w.FocusDraft=null;w.FocusDraftOrigin=null;w.FocusPoint=target;w.Focus=CameraFocusStatus.Waiting;
            w.Players.Enable(w.Players.Owner,false);PublishPlayerRequest(w);Refresh();return true;
        }catch(Exception ex){w.Status="固定点未修改："+ex.Message;Refresh();return false;}
    }
}
