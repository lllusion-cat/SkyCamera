#nullable enable
using System.Threading;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraPage
{
    private sealed record RouteOperation(int Kind,string Name,CameraRoute Route,float Distance,CameraRoutePoint? Point=null,CameraRouteScript? Script=null,StoryRequest? Story=null);
    internal Func<GameProcessIdentity,CameraRouteStore> CreateRouteStore=target=>new(target);
    internal readonly record struct RouteState(CameraRoute Route,Guid? Selected,string Name,bool CanEdit,bool CanCapture,
        bool CanPlay,bool Busy,CameraRouteProgress Progress,string Notice);
    private bool RouteActive=>_workspace?.RouteProgress.Active==true;
    internal bool RouteTargetHighlight=>_workspace?.RouteTargetHighlight==true;
    internal bool RouteTargetSeeThrough=>_workspace?.RouteTargetSeeThrough==true;
    internal CameraRouteTarget? RouteFocusPreview=>_workspace is {} w&&ReferenceEquals(w.RouteTargetDraftRoute,w.Route)?w.RouteTargetDraft??w.Route.Target:_workspace?.Route.Target;
    internal float RouteTargetDistance {
        get{
            var w=_workspace;if(w==null)return 50;
            var target=RouteFocusPreview;
            var anchor=w.Route.Points.FirstOrDefault(p=>p.Id==w.SelectedRoute);
            var pose=anchor?.Map==target?.Map?anchor?.Pose:w.RouteTargetRay?.Map==target?.Map?w.RouteTargetRay?.Pose:null;
            return target!=null&&pose!=null?System.Numerics.Vector3.Distance(target.Position,CameraRoute.V(pose)):w.RouteTargetDistance;
        }
    }
    internal void PreviewRouteTarget(CameraRoute expected,System.Numerics.Vector3? position)
    {
        if(position==null){
            bool changed=false;
            foreach(var workspace in _workspaces.Values)
                if(ReferenceEquals(workspace.RouteTargetDraftRoute,expected)){
                    changed|=workspace.RouteTargetDraft!=null;
                    workspace.RouteTargetDraft=null;workspace.RouteTargetDraftRoute=null;
                }
            if(changed)Refresh();return;
        }
        var w=_workspace;
        if(w==null||!Routes.CanEdit||!ReferenceEquals(w.Route,expected)||expected.Target==null)return;
        var p=position.Value;var target=expected.Target with{X=p.X,Y=p.Y,Z=p.Z};target.Validate();
        w.RouteTargetDraftRoute=expected;w.RouteTargetDraft=target;Refresh();
    }
    internal void AdjustRouteTargetDistance(float distance)
    {
        var w=_workspace;
        if(w==null||!Routes.CanEdit||!float.IsFinite(distance)||distance is < .1f or > 200)return;
        w.RouteTargetDistance=distance;
        if(w.Motion.FocusDistance!=distance)w.Motion=w.Motion with{FocusDistance=distance,FocusTarget=w.FocusPoint??w.Motion.FocusTarget,FocusRevision=unchecked(w.Motion.FocusRevision+1)};
        if(w.Route.Target is not {} target){Refresh();return;}
        var point=w.Route.Points.FirstOrDefault(p=>p.Id==w.SelectedRoute);
        var anchor=point?.Map==target.Map?new CameraRigCapture(point.Map,point.Pose):w.RouteTargetRay;
        if(anchor==null){
            Refresh();return;
        }
        var delta=target.Position-CameraRoute.V(anchor.Pose);
        if(delta.LengthSquared()<.000001f){Refresh();return;}
        delta=System.Numerics.Vector3.Normalize(delta);
        anchor=anchor with{Pose=anchor.Pose with{ForwardX=delta.X,ForwardY=delta.Y,ForwardZ=delta.Z}};
        w.RouteTargetRay=anchor;
        var pose=anchor.Pose;
        TryEditRouteTarget(w.Route,new(pose.X+pose.ForwardX*distance,pose.Y+pose.ForwardY*distance,pose.Z+pose.ForwardZ*distance),preserveRay:true);
    }
    internal bool CanSetRouteMarker=>_workspace!=null&&!_stopping&&!_workspace.Stopping&&!_workspace.RouteBusy&&_workspace.RouteLoadError.Length==0&&_workspace.Route.Target!=null;
    internal void SetRouteMarker(bool show,bool through)
    {
        if(!CanSetRouteMarker)return;
        _workspace!.RouteTargetHighlight=show;_workspace.RouteTargetSeeThrough=through;Refresh();
    }
    internal bool TryEditRouteTarget(CameraRoute expected,System.Numerics.Vector3 position,bool preserveRay=false)
    {
        var w=_workspace;
        if(w==null||!Routes.CanEdit||!ReferenceEquals(w.Route,expected)||expected.Target==null)return false;
        bool saved=false;
        try{SaveRoute(w,expected with{Target=expected.Target with{X=position.X,Y=position.Y,Z=position.Z}},w.SelectedRoute,"调整固定目标位置",w.RouteEditGroup);if(!preserveRay)w.RouteTargetRay=null;saved=true;}
        catch(Exception ex){w.RouteNotice="未修改空间目标："+ex.Message;}
        Refresh();return saved;
    }
    internal bool SetRouteTargetCoordinates(CameraRoute expected,System.Numerics.Vector3 position)
    {
        var w=_workspace;
        if(w==null||!Routes.CanEdit||!ReferenceEquals(w.Route,expected))return false;
        var map=expected.Target?.Map??expected.Points.FirstOrDefault(p=>p.Id==w.SelectedRoute)?.Map;
        if(map==null)return false;
        try{
            var target=new CameraRouteTarget(map,position.X,position.Y,position.Z);target.Validate();
            SaveRoute(w,expected with{Target=target},w.SelectedRoute,"修改固定目标坐标");w.RouteTargetRay=null;Refresh();return true;
        }catch(Exception ex){w.RouteNotice="未修改空间目标："+ex.Message;Refresh();return false;}
    }
    internal float RouteFieldOfView(float zoom)=>_workspace?.WideAngleRequested==true?CameraController.ZoomFov(zoom):MathF.PI/2+CameraController.NativeCoefficient*zoom;
    internal RouteState Routes
    {
        get{
            var w=_workspace;bool edit=w!=null&&!_stopping&&!w.Stopping&&!w.RouteBusy&&!w.RouteProgress.Active&&!OrbitOccupies(w)&&w.RouteLoadError.Length==0;
            bool capture=edit&&CanUseDrone&&w!.InDrone&&!w.DroneDetachRequested&&w.Controller is ICameraRouteController and ICameraRigController;
            return new(w?.Route??CameraRoute.Empty,w?.SelectedRoute,w?.RouteName??"关键帧 1",edit,capture,capture&&w!.Route.Points.Length>=2,
                w?.RouteBusy==true,w?.RouteProgress??new(),w==null?"请先选择游戏进程。":w.RouteLoadError.Length>0?w.RouteLoadError:w.RouteNotice);
        }
    }
    internal void SelectRoutePoint(Guid? id)
    {
        if(_workspace==null||!Routes.CanEdit||id.HasValue&&!_workspace.Route.Points.Any(p=>p.Id==id))return;
        if(_workspace.SelectedRoute!=id)EndRouteEditGroup();
        _workspace.SelectedRoute=id;if(_workspace.Route.Points.FirstOrDefault(p=>p.Id==id) is {} p)_workspace.RouteName=p.Name;Refresh();
    }
    internal void SetRouteName(string name){if(_workspace!=null&&Routes.CanEdit)_workspace.RouteName=name;}
    private void SaveRoute(Workspace w,CameraRoute route,Guid? selection,string label="修改关键帧参数",object? group=null)
    {
        var library=w.RouteLibrary with{Tracks=w.RouteLibrary.Tracks.Select(t=>t.Id==w.RouteLibrary.Selected?t with{Route=route,SelectedPoint=selection}:t).ToArray()};
        SaveRouteLibraryEdit(w,library,label,group);w.SelectedRoute=selection;w.RouteNotice="路线已保存；列表从上到下依次播放。";
        SkyCameraDebug.Record("route.saved", new { w.Target, Route = route, Selected = selection });
    }
    internal void EditRoutePoint(Func<CameraRoutePoint,CameraRoutePoint> edit)
    {
        if(!Routes.CanEdit||_workspace==null)return;var w=_workspace;
        try{var points=w.Route.Points.Select(p=>p.Id==w.SelectedRoute?edit(p):p).ToArray();SaveRoute(w,w.Route with{Points=points},w.SelectedRoute,group:w.RouteEditGroup);}
        catch(Exception ex){w.RouteNotice="未修改路线："+ex.Message;}Refresh();
    }
    // A drag is a transaction against a particular immutable account route.
    // A stale mouse-up must never edit a different selection or workspace.
    internal bool TryEditRoutePoint(CameraRoute expected,Guid id,Func<CameraRoutePoint,CameraRoutePoint> edit)
    {
        var w=_workspace;
        if(w==null||!Routes.CanEdit||!ReferenceEquals(w.Route,expected)||w.SelectedRoute!=id||!w.Route.Points.Any(p=>p.Id==id))return false;
        bool saved=false;
        try{
            var points=w.Route.Points.Select(p=>p.Id==id?edit(p):p).ToArray();
            SaveRoute(w,w.Route with{Points=points},id,group:w.RouteEditGroup);saved=true;
        }catch(Exception ex){w.RouteNotice="未修改路线："+ex.Message;}
        Refresh();return saved;
    }
    internal void RenameRoutePoint()=>EditRoutePoint(p=>p with{Name=CameraShot.ValidName(_workspace!.RouteName)});
    internal void ArrangeRoutePoint(int action)
    {
        if(!Routes.CanEdit||_workspace==null)return;var w=_workspace;
        try{
            var list=w.Route.Points.ToList();int i=list.FindIndex(p=>p.Id==w.SelectedRoute);if(i<0)return;Guid? id=w.SelectedRoute;
            if(action==0){list.RemoveAt(i);id=list.Count>0?list[Math.Min(i,list.Count-1)].Id:null;}
            else if(action==2){var clone=list[i] with{Id=Guid.NewGuid(),Name=list[i].Name.Length<=37?list[i].Name+" 副本":list[i].Name};list.Insert(i+1,clone);id=clone.Id;}
            else {int j=i+action;if(j<0||j>=list.Count)return;(list[i],list[j])=(list[j],list[i]);}
            EndRouteEditGroup();
            SaveRoute(w,w.Route with{Points=list.ToArray(),Target=list.Count==0?null:w.Route.Target},id,
                action==0?"删除关键帧":action==2?"复制关键帧":"调整关键帧顺序");
            if(w.Route.Points.FirstOrDefault(p=>p.Id==id) is {} selected)w.RouteName=selected.Name;
        }catch(Exception ex){w.RouteNotice="未修改路线："+ex.Message;}Refresh();
    }
    internal void SetRouteSegment(string duration,string hold,CameraRoutePath path,CameraRouteEase ease,CameraRouteAim aim)
    {
        if(_workspace==null||!Routes.CanEdit)return;
        if(!float.TryParse(duration,out float seconds)||!float.TryParse(hold,out float pause)){
            _workspace.RouteNotice="请输入有效数字：段时长 0.2～600 秒，停留 0～120 秒。";Refresh();return;}
        EditRoutePoint(p=>p with{Duration=seconds,Hold=pause,Path=path,Ease=ease,Aim=aim});
    }
    internal void QueueRoute(int kind,float distance=0)=>QueueRoute(kind,distance,null,null);
    private void QueueRoute(int kind,float distance,CameraRoute? storyRoute, StoryRequest? story)
    {
        var w=_workspace;if(w==null||w.RouteBusy||_stopping||w.Stopping)return;
        if(kind is <1 or >7)return;
        if((kind<=3||kind==7)&&!Routes.CanCapture)return;
        if(kind is >=4 and <=6&&(!w.RouteProgress.Active||!w.Injected))return;
        try{
            var playback=storyRoute??w.Route;
            string name=kind==1?CameraShot.ValidName(w.RouteName):"";
            if(kind==1&&w.Route.Points.Length>=CameraRoute.MaximumPoints)throw new InvalidOperationException("最多记录 24 个关键帧");
            if(kind==3){
                playback.Validate(true);
                if(playback.Points.Any(p=>p.TargetKind==CameraRouteLook.Player&&!w.Players.Rows.Any(r=>r.Entry.SessionIdentity==p.PlayerIdentity)))
                    throw new InvalidOperationException("关键帧的追踪人物不在当前列表中，请重新获取并选择。");
            }
            var point=kind==7?w.Route.Points.FirstOrDefault(p=>p.Id==w.SelectedRoute):null;
            if(kind==7&&point==null)return;
            w.RouteBusy=true;w.RouteStarting=kind==3;w.RouteNotice="正在等待无人机帧确认…";
            if(kind is 3 or 7){w.Motion=w.Motion with{FixedPoint=false};w.Focus=CameraFocusStatus.Off;
                if(w.Players.Owner==CameraPlayerTrackOwner.Motion){w.Players.Enable(CameraPlayerTrackOwner.Motion,false);PublishPlayerRequest(w);}}
            Interlocked.Exchange(ref w.PendingRoute,new(kind,name,playback,float.IsFinite(distance)&&distance is >=.1f and <=200?distance:w.Motion.FocusDistance,point,Story:story));
        }catch(Exception ex){w.RouteNotice=ex.Message;}Refresh();
    }
    private async Task ExecuteRouteAsync(Workspace w,RouteOperation op,CameraStatus status,CancellationToken token)
    {
        SkyCameraDebug.Record("route.execute", new { w.Target, Operation = op });
        try{
            if(w.Controller is not ICameraRouteController controller||w.Controller is not ICameraRigController rig)throw new InvalidOperationException("当前控制器不支持巡航");
            if(op.Kind!=6&&(!status.Injected||!status.DroneAvailable||!status.InDrone||w.DroneDetachRequested))throw new InvalidOperationException("已离开无人机或启用机位锁定，巡航已取消");
            CameraRigCapture? capture=op.Kind<=2?rig.CaptureRig(token):null;
            if(op.Story is {} request){
                var current=rig.CaptureRig(token);
                await Dispatcher.InvokeAsync(()=>{
                    token.ThrowIfCancellationRequested(); RequireStory(w,request,current.Map);
                    if(op.Kind==9)SaveStory(w,request.Board.Replace(request.Board.Current.Record(request.Time,current)));
                });
                if(op.Kind==9)return;
            }
            if(op.Kind==8){
                var placed=op.Script!.Place(rig.CaptureRig(token));
                await Dispatcher.InvokeAsync(()=>{
                    token.ThrowIfCancellationRequested();
                    if(_workspace!=w){w.RouteNotice="已切换账号，取消导入相对轨迹。";return;}
                    w.RouteBusy=false;
                    if(!Routes.CanCapture)throw new InvalidOperationException("当前机位不可用，请重新导入。");
                    ImportRouteScript(w.Target,placed);
                });
                return;
            }
            if(op.Kind==3){
                // The UI can queue playback between this worker's update and
                // its operation read. Apply the rotation suspension before
                // starting so the first route frame cannot receive both rolls.
                var ready=UpdateController(w,CurrentLook(w));
                if(!ready.Injected||!ready.DroneAvailable||!ready.InDrone)throw new InvalidOperationException("已离开无人机，巡航已取消");
                controller.StartRoute(op.Route,token);
            }
            else if(op.Kind==7){
                var ready=UpdateController(w,CurrentLook(w));
                if(!ready.Injected||!ready.DroneAvailable||!ready.InDrone)throw new InvalidOperationException("已离开无人机，切换机位已取消");
                rig.SwitchRig(new(op.Point!.Map,op.Point.Pose),token);
            }
            else if(op.Kind>=4)controller.RouteCommand(op.Kind-2,token);
            token.ThrowIfCancellationRequested();var progress=controller.ReadRoute();
            await Dispatcher.InvokeAsync(()=>{
                if(op.Kind==1){var p=new CameraRoutePoint(Guid.NewGuid(),op.Name,capture!.Map,capture.Pose);
                    SaveRoute(w,w.Route with{Points=w.Route.Points.Append(p).ToArray()},p.Id,"记录关键帧");w.RouteName="关键帧 "+(w.Route.Points.Length+1);}
                else if(op.Kind==2){var p=capture!.Pose;var target=new CameraRouteTarget(capture.Map,p.X+p.ForwardX*op.Distance,p.Y+p.ForwardY*op.Distance,p.Z+p.ForwardZ*op.Distance);
                    SaveRoute(w,w.Route with{Target=target},w.SelectedRoute,"记录固定目标");w.RouteTargetRay=capture;w.RouteTargetDistance=op.Distance;w.RouteNotice="已将当前视线前方 "+op.Distance.ToString("0.0")+" 单位记录为固定空间目标；可为关键帧选择严格锁定或柔和跟随。";}
                else w.RouteNotice=op.Kind==7?"已进入“"+op.Point!.Name+"”，恢复位置、朝向、旋转、变焦、模糊与亮度。":op.Kind==3?"巡航已开始；使用游戏原生录像按钮录制。":op.Kind==4?"巡航已暂停；再次继续时从当前位置播放。":op.Kind==5?"巡航已继续。":"巡航已停止，保留当前机位并恢复原生飞行。";
                w.RouteProgress=progress;
            });
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){SkyCameraDebug.Exception("route.failed",ex,w.Target);await Dispatcher.InvokeAsync(()=>w.RouteNotice=(op.Kind==8?"未导入相对轨迹：":"巡航操作未完成：")+ex.Message);}
        finally{await Dispatcher.InvokeAsync(()=>{w.RouteBusy=w.RouteStarting=false;Refresh();});}
    }
    private async Task PollRouteAsync(Workspace w)
    {
        if(w.Controller is not ICameraRouteController controller)return;
        try{var progress=controller.ReadRoute();await Dispatcher.InvokeAsync(()=>{
            if(w.RouteProgress.Active&&!progress.Active)w.RouteNotice=progress.Status==3?"巡航已完成，已交回原生飞行，可重新播放。":"巡航已停止；请确认仍在原地图无人机取景。";
            w.RouteProgress=progress;
        });}catch(Exception ex){await Dispatcher.InvokeAsync(()=>w.RouteNotice="巡航状态暂未读回："+ex.Message);}
    }
}
