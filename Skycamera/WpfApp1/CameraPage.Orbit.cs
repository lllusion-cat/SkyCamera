#nullable enable
using System.Numerics;
using System.Threading;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraPage
{
    private static bool OrbitOccupies(Workspace w)=>w.OrbitBusy||w.OrbitProgress.Active||Volatile.Read(ref w.PendingOrbit)!=0;
    private static CameraRouteTarget? OrbitTarget(Workspace w)
    {
        if(w.PlayerRequest is {Owner:CameraPlayerTrackOwner.Motion,Player:{Target:{}} player} request)
            return new(player.Target.MapKey,player.X,player.Y+request.Height,player.Z);
        return w.Motion.FixedPoint?w.FocusDraft??w.FocusPoint??w.Motion.FocusTarget:null;
    }
    private bool CanStartOrbit(Workspace w)=>CanUseDrone&&w.InDrone&&!w.DroneDetachRequested&&!w.ShotBusy&&!w.RouteBusy
        &&!w.RouteStarting&&!w.RouteProgress.Active&&!OrbitOccupies(w)&&w.Controller is ICameraOrbitController
        &&OrbitTarget(w)!=null&&(w.PlayerRequest.Owner==CameraPlayerTrackOwner.Motion?w.PlayerTrackingActive:w.Focus is CameraFocusStatus.Active or CameraFocusStatus.NearTarget);
    internal (CameraOrbit Settings,bool Enabled,bool CanEnable,bool CanStart,bool CanStop,bool Busy,string Notice) OrbitControls=>_workspace is {} w
        ?(w.Orbit,w.OrbitEnabled,CanStartOrbit(w),w.OrbitEnabled&&CanStartOrbit(w),OrbitOccupies(w),w.OrbitBusy,w.OrbitNotice)
        :(new(),false,false,false,false,false,"请先开启相机注入并进入无人机。");
    internal void SetOrbitEnabled(bool enabled)
    {
        if(_workspace is not {} w||w.OrbitBusy||enabled&&!CanStartOrbit(w)&&!OrbitOccupies(w))return;
        w.OrbitEnabled=enabled;
        SkyCameraDebug.Record("orbit.enabled",new{w.Target,Enabled=enabled});
        if(!enabled&&OrbitOccupies(w)){QueueOrbit(false);return;}
        w.OrbitNotice=enabled?"定距环绕已开启，可配置参数；点击开始运动后才会移动。":"定距环绕已关闭。";
        Refresh();
    }
    internal void SetOrbit(CameraOrbit settings)
    {if(_workspace is not {} w||OrbitOccupies(w))return;try{settings.Validate();w.Orbit=settings;w.OrbitPreview=null;}catch(Exception ex){w.OrbitNotice=ex.Message;}Refresh();}
    internal void QueueOrbit(bool start)
    {
        if(_workspace is not {} w||w.OrbitBusy||start&&(!w.OrbitEnabled||!CanStartOrbit(w))||!start&&!OrbitOccupies(w))return;
        w.OrbitBusy=true;Interlocked.Exchange(ref w.PendingOrbit,start?1:2);w.OrbitNotice=start?"正在确认环绕目标与无人机状态…":"正在停止环绕并交回操控…";Refresh();
    }
    private async Task PollOrbitAsync(Workspace w,CancellationToken token)
    {
        if(w.Controller is not ICameraOrbitController controller)return;
        int command=Interlocked.Exchange(ref w.PendingOrbit,0);
        try{
            if(command==1){
                var target=OrbitTarget(w)??throw new InvalidOperationException("注视目标已失效。");
                if(!w.InDrone||w.DroneDetachRequested||w.RouteProgress.Active||w.RouteStarting||w.ShotBusy||w.RouteBusy)
                    throw new InvalidOperationException("请停止其他机位操作，进入无人机并关闭锁定无人机。");
                controller.StartOrbit(w.Orbit,target,w.PlayerRequest.Owner==CameraPlayerTrackOwner.Motion,
                    w.PlayerRequest.Owner==CameraPlayerTrackOwner.Motion?w.PlayerRequest.Soft:w.Motion.FocusMode==CameraFocusMode.Soft,token);
                SkyCameraDebug.Record("orbit.started",new{w.Target,w.Orbit,target});
            }else if(command==2){controller.StopOrbit(token);SkyCameraDebug.Record("orbit.stopped",w.Target);}
            var progress=controller.ReadOrbit();
            await Dispatcher.InvokeAsync(()=>{
                w.OrbitProgress=progress;
                if(progress.Active)w.OrbitNotice=$"正在环绕 · 半径 {w.Orbit.Radius:0.0} · {w.Orbit.Speed:0.0}°/秒 · 倾斜 {w.Orbit.Tilt:0.0}°";
                else if(progress.Status==3)w.OrbitNotice="环绕运动已停止：目标、无人机或地图状态发生变化；可修改参数，确认目标后重新开始。";
                else if(command==2)w.OrbitNotice=w.OrbitEnabled?"环绕运动已停止，保持当前机位；功能仍开启，可修改参数后重新开始。":"定距环绕已关闭，保持当前机位并交回原生操控。";
            });
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){
            SkyCameraDebug.Exception("orbit.failed",ex,w.Target);
            CameraOrbitProgress? stopped=null;
            try{controller.StopOrbit(token);stopped=controller.ReadOrbit();}
            catch(OperationCanceledException){throw;}
            catch(Exception stopError){SkyCameraDebug.Exception("orbit.stop-unconfirmed",stopError,w.Target);}
            await Dispatcher.InvokeAsync(()=>{
                // Never make conflicting controls available merely because a
                // read failed while the native camera may still be moving.
                w.OrbitProgress=stopped??(command==1?new(1):w.OrbitProgress);
                w.OrbitNotice=(w.OrbitProgress.Active?"停止尚未确认，请保持无人机取景后点击停止：":"环绕已停止：")+ex.Message;
            });
        }finally{await Dispatcher.InvokeAsync(()=>{if(command!=0)w.OrbitBusy=false;Refresh();});}
    }
    internal CameraRoute ManualOrbitPreview
    {
        get{
            if(_workspace is not {OrbitEnabled:true} w)return CameraRoute.Empty;
            var target=OrbitTarget(w);
            if(w.OrbitProgress.Active&&target!=null)target=target with{X=w.OrbitProgress.X,Y=w.OrbitProgress.Y,Z=w.OrbitProgress.Z};
            if(target==null){w.OrbitPreview=null;return CameraRoute.Empty;}
            if(w.OrbitPreview?.Target!=target)w.OrbitPreview=w.Orbit.Preview(target);
            return w.OrbitPreview;
        }
    }
    internal (bool Path,bool Cameras) ManualVisualSettings=>(_workspace?.ShowManualRoute==true,_workspace?.ShowManualCameras==true);
    internal void SetManualVisuals(bool path,bool cameras)
    {if(_workspace is not {} w)return;w.ShowManualRoute=path;w.ShowManualCameras=cameras;Refresh();}
}
