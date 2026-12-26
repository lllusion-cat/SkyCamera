#nullable enable
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraPage
{
    internal Func<CameraActorRoster> CreateActorRoster=()=>new();
    internal CameraPlayerRow[] ScenePlayerRows=>_workspace?.Players.Rows??[];
    internal (CameraActorItem[] Items,bool Ready,string Notice) ActorState=>
        (_workspace?.Actors.Items??[],_workspace?.Actors.Ready??false,
         _workspace?.Actors.Notice??"请先选择游戏进程并开启注入，演员列表将自动同步。");
    internal string? FollowUid=>_workspace?.FollowUid;
    internal void SelectFollowActor(string uid)
    {
        if(_workspace is not {} w || !MotionControls.CanEdit || !w.Actors.Items.Any(a=>a.Present && a.Uid==uid))return;
        w.FollowUid=uid;
        SyncFollowActor(w);
        Refresh();
    }
    private static void SyncFollowActor(Workspace w)
    {
        // 默认沿用自己；明确选择后只认这个 UID，离场时暂停，禁止按旧槽位顶替。
        w.FollowUid??=w.Actors.Items.FirstOrDefault(a=>a.Entry?.IsLocal==true)?.Uid;
        var actor=w.Actors.Items.FirstOrDefault(a=>a.Uid==w.FollowUid)?.Entry;
        if(w.FollowActor?.Uid==actor?.Uid && w.FollowActor?.Target==actor?.Target)return;
        w.FollowActor=actor;
        w.Features=w.Features with{Follow=false};
    }
    internal bool EditActor(string uid,string? name=null,bool? starred=null,bool? routeVisible=null,bool? manualVisible=null)
    {
        if(_workspace is not {} w)return false;
        bool saved=w.Actors.Update(uid,name,starred,routeVisible,manualVisible);
        if(saved){w.Players.UseActorRows(w.Actors.Rows);PublishPlayerRequest(w);}
        Refresh();return saved;
    }
    internal readonly record struct PlayerPanelState(bool CanEdit,CameraPlayerRow[] Rows,CameraPlayerTrackChoice Choice,
        bool Enabled,bool Active,string Notice);
    internal PlayerPanelState PlayerPanel(CameraPlayerTrackOwner owner)
    {
        var w=_workspace;
        if(owner==CameraPlayerTrackOwner.Route){
            var point=w?.Route.Points.FirstOrDefault(p=>p.Id==w.SelectedRoute);
            var choice=point==null?new CameraPlayerTrackChoice():new(point.PlayerIdentity,point.PlayerBody,point.PlayerHeight,point.Aim==CameraRouteAim.Soft);
            var row=w?.Players.Rows.FirstOrDefault(r=>r.Entry.SessionIdentity==choice.Identity);
            return new(Routes.CanEdit&&point!=null,w?.Players.Rows??Array.Empty<CameraPlayerRow>(),choice,
                point?.TargetKind==CameraRouteLook.Player,false,point==null?"请先记录并选择关键帧，演员列表自动同步。"
                    :row==null?(ScenePlayerUid.Normalize(choice.Identity) is {} uid
                        ?$"已保留 UID …{uid[^8..]}；当前列表未找到目标，等待演员返回后再播放。"
                        :"本帧尚未选择有效演员；请从自动同步的列表中选择。"):$"本帧人物：{row.Name} · 按 UID 锁定，仅本帧出发段使用。");
        }
        return new(CanUseDrone&&w?.Controller is ICameraPlayerTrackingController,w?.Players.Rows??Array.Empty<CameraPlayerRow>(),
            w?.Players.Choice(owner)??new(),w?.Players.Owner==owner,
            w?.Players.Owner==owner&&w.PlayerTrackingActive,
            w?.PlayerNotice??"请先开启注入，演员列表将自动同步。");
    }
    internal void FetchPlayers()
    {
        if(_workspace==null||!GameFrameRate.CanEdit)return;
        Interlocked.Exchange(ref _workspace.FetchPlayersRequested,1);
        _workspace.PlayerNotice="正在获取当前场景人物…";Refresh();
    }
    private void PublishPlayerRequest(Workspace w)=>w.PlayerRequest=w.Players.Request;
    internal (bool Route,bool Manual,CameraPlayerRow[] Rows,CameraPlayerRow[] ManualRows,string Scope,CameraSpatialPose? Pose,string Notice) SpatialPreview =>
        (_workspace?.RoutePreviewPlayers??false,_workspace?.ManualPreviewPlayers??false,
         _workspace?.Actors.Filter(true)??[],_workspace?.Actors.Filter(false)??[],
         $"{_workspace?.Target.ProcessId}:{_workspace?.Target.CreatedFileTime}:{_workspace?.Players.SceneKey}",
         _workspace?.SpatialPose,_workspace?.SpatialNotice??"请先选择游戏进程并开启注入。");
    internal void SetPreviewPlayers(bool route,bool enabled)
    {
        if(_workspace is not {} w)return;
        if(route)w.RoutePreviewPlayers=enabled;else w.ManualPreviewPlayers=enabled;
        if(enabled)Interlocked.Exchange(ref w.NextPlayerRead,0);
        Refresh();
    }
    internal void SetManualPreviewVisible(bool visible)
    {
        // Visibility affects only read-only preview sampling, never motion tasks.
        foreach(var w in _workspaces.Values)w.ManualPreviewVisible=ReferenceEquals(w,_workspace)&&visible;
    }
    internal void SetActorsPreviewVisible(bool visible)
    {
        foreach(var w in _workspaces.Values)w.ActorsPreviewVisible=ReferenceEquals(w,_workspace)&&visible;
    }
    internal void SelectPlayer(CameraPlayerTrackOwner owner,string? identity)
    {
        if(_workspace==null||!PlayerPanel(owner).CanEdit)return;
        if(owner==CameraPlayerTrackOwner.Route){
            if(!_workspace.Players.Rows.Any(r=>r.Entry.SessionIdentity==identity))identity=null;
            EditRoutePoint(p=>p with{PlayerIdentity=identity});return;
        }
        _workspace.Players.Select(owner,identity);PublishPlayerRequest(_workspace);Refresh();
    }
    internal void ConfigurePlayer(CameraPlayerTrackOwner owner,CameraPlayerBody body,float height,bool soft)
    {
        if(_workspace==null||!PlayerPanel(owner).CanEdit)return;
        if(owner==CameraPlayerTrackOwner.Route){
            EditRoutePoint(p=>p with{PlayerBody=body,PlayerHeight=height});return;
        }
        _workspace.Players.Configure(owner,body,height,soft);PublishPlayerRequest(_workspace);Refresh();
    }
    internal void EnablePlayer(CameraPlayerTrackOwner owner,bool enabled)
    {
        var w=_workspace;if(w==null||!PlayerPanel(owner).CanEdit)return;
        if(owner==CameraPlayerTrackOwner.Route)return; // Route targets belong to keyframes, not a global switch.
        if(enabled&&owner==CameraPlayerTrackOwner.Motion&&(w.RouteProgress.Active||w.RouteStarting))
        {w.PlayerNotice="请先停止轨迹，再开启手动运镜人物追踪。";Refresh();return;}
        if(w.Players.Enable(owner,enabled))
        {
            if(enabled){w.Motion=w.Motion with{FixedPoint=false,LockLens=w.Motion.LockLens && !w.Motion.Follow};w.Focus=CameraFocusStatus.Off;}
            PublishPlayerRequest(w);
            w.PlayerNotice=enabled?"人物追踪已开启；另一面板的追踪已关闭。":"人物追踪已关闭。";
        }
        else w.PlayerNotice="请从演员列表中选择一名当前场景人物。";
        Refresh();
    }
    internal void RenamePlayer(CameraPlayerTrackOwner owner,string name)
    {
        var w=_workspace;if(w==null||!PlayerPanel(owner).CanEdit)return;
        try{var uid=PlayerPanel(owner).Choice.Identity!;
            if(ScenePlayerUid.Normalize(uid)!=null)EditActor(uid,name);
            else w.Players.Rename(uid,name);}
        catch(Exception ex){w.PlayerNotice=ex.Message;}
        Refresh();
    }
    private async Task PollPlayersAsync(Workspace w,CancellationToken token)
    {
        if((w.ManualPreviewVisible||w.ActorsPreviewVisible||w.OrbitProgress.Active)&&w.Controller is ICameraSpatialPreviewController spatial)
        {
            CameraSpatialPose? pose=null;string notice;
            try{pose=spatial.ReadSpatialPose(token);notice="青色相机：当前无人机 · 环绕机位显示四个等分点 · 右键旋转 · 中键平移 · 滚轮缩放";}
            catch(OperationCanceledException){throw;}
            catch(Exception ex){notice=ex.Message;}
            var request=w.Motion;CameraRouteTarget? focus=null;
            if(pose!=null&&request.FixedPoint&&w.Controller is ICameraFocusTargetController focusController){
                try{focus=focusController.ReadFocusTarget(token);}catch(OperationCanceledException){throw;}catch(Exception){ }
            }
            await Dispatcher.InvokeAsync(()=>{w.SpatialPose=pose;w.SpatialNotice=notice;
                if(ReferenceEquals(w.Motion,request)){
                    if(pose==null||!request.FixedPoint||w.Focus==CameraFocusStatus.NeedsReset)w.FocusPoint=null;
                    else if(w.FocusDraft==null&&focus!=null&&focus.Map==pose.Map&&(request.FocusTarget==null||request.FocusTarget==focus)&&w.FocusPoint!=focus)w.FocusPoint=focus;
                    else if(w.FocusPoint?.Map!=pose.Map)w.FocusPoint=null;
                }
                Refresh();});
        }
        if(w.Controller is not ICameraPlayerTrackingController controller)return;
        bool fetch=Interlocked.Exchange(ref w.FetchPlayersRequested,0)!=0;
        bool displaying=w.RoutePreviewPlayers||w.ManualPreviewPlayers||w.ActorsPreviewVisible;
        // 唯一采集入口：账号工作线程持续同步演员，两个运镜系统不再各自获取。
        if(fetch || Environment.TickCount64>=w.NextPlayerRead)
        {
            if(fetch)w.PlayerListRequested=true;
            w.NextPlayerRead=Environment.TickCount64+(displaying?100:500);
            ScenePlayerSnapshot snapshot;
            try{snapshot=controller.ReadScenePlayers(token);}
            catch(OperationCanceledException){throw;}
            catch(Exception ex){snapshot=ScenePlayerSnapshot.Unavailable("人物列表暂不可用："+ex.Message);}
            await Dispatcher.InvokeAsync(()=>{
                w.Actors.Apply(snapshot);SyncFollowActor(w);w.Players.Apply(snapshot,w.Actors.Rows);ValidateSubjectRoster(w,snapshot);PublishPlayerRequest(w);
                // 真实 UID 离场仍保存绑定，下次按 UID 重新解析当前对象。
                // 旧会话键继续清理，不能把槽位／临时键保存为稳定身份。
                if(snapshot.Available){
                    var present=w.Players.Rows.Select(r=>r.Entry.SessionIdentity).ToHashSet(StringComparer.Ordinal);
                    bool Departed(CameraRoutePoint p)=>p.PlayerIdentity!=null&&ScenePlayerUid.Normalize(p.PlayerIdentity)==null&&!present.Contains(p.PlayerIdentity);
                    CameraRoute ClearDeparted(CameraRoute route)=>route.Points.Any(Departed)
                        ?route with{Points=route.Points.Select(p=>Departed(p)?p with{PlayerIdentity=null}:p).ToArray()}:route;
                    if(w.RouteLibrary.Tracks.Any(t=>t.Route.Points.Any(Departed)))
                        w.RouteLibrary=w.RouteLibrary with{Tracks=w.RouteLibrary.Tracks.Select(t=>t with{Route=ClearDeparted(t.Route)}).ToArray()};
                    w.RouteHistory.Transform(library=>library.Tracks.Any(t=>t.Route.Points.Any(Departed))
                        ?library with{Tracks=library.Tracks.Select(t=>t with{Route=ClearDeparted(t.Route)}).ToArray()}:library);
                }
                w.PlayerNotice=snapshot.Available?$"当前场景 {snapshot.Players.Length} 人 · 来自演员列表，按 UID 自动同步。":snapshot.Status;
                Refresh();
            });
        }
        if(w.PlayerRequest.Owner!=CameraPlayerTrackOwner.None)
            await Dispatcher.InvokeAsync(()=>{w.PlayerNotice=controller.PlayerTrackingNotice;w.PlayerTrackingActive=controller.PlayerTrackingActive;Refresh();});
        else await Dispatcher.InvokeAsync(()=>{w.PlayerTrackingActive=false;});
    }
}
