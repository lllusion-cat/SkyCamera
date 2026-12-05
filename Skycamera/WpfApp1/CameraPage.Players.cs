#nullable enable
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraPage
{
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
                point?.TargetKind==CameraRouteLook.Player,false,point==null?"请先记录并选择关键帧，再获取场景人物。"
                    :row==null?"本帧尚未选择有效人物；请获取当前场景列表后选择。":$"本帧人物：{row.Name} · 仅本帧出发段使用，试播时生效。");
        }
        return new(CanUseDrone&&w?.Controller is ICameraPlayerTrackingController,w?.Players.Rows??Array.Empty<CameraPlayerRow>(),
            w?.Players.Choice(owner)??new(),w?.Players.Owner==owner,
            w?.Players.Owner==owner&&w.PlayerTrackingActive,
            w?.PlayerNotice??"请先开启注入，再点击获取场景人物。");
    }
    internal void FetchPlayers()
    {
        if(_workspace==null||!GameFrameRate.CanEdit)return;
        Interlocked.Exchange(ref _workspace.FetchPlayersRequested,1);
        _workspace.PlayerNotice="正在获取当前场景人物…";Refresh();
    }
    private void PublishPlayerRequest(Workspace w)=>w.PlayerRequest=w.Players.Request;
    internal (bool Route,bool Manual,CameraPlayerRow[] Rows,string Scope,CameraSpatialPose? Pose,string Notice) SpatialPreview =>
        (_workspace?.RoutePreviewPlayers??false,_workspace?.ManualPreviewPlayers??false,
         _workspace?.Players.Rows??Array.Empty<CameraPlayerRow>(),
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
            if(enabled){w.Motion=w.Motion with{FixedPoint=false};w.Focus=CameraFocusStatus.Off;}
            PublishPlayerRequest(w);
            w.PlayerNotice=enabled?"人物追踪已开启；另一面板的追踪已关闭。":"人物追踪已关闭。";
        }
        else w.PlayerNotice="请先获取并选择一名当前场景人物。";
        Refresh();
    }
    internal void RenamePlayer(CameraPlayerTrackOwner owner,string name)
    {
        var w=_workspace;if(w==null||!PlayerPanel(owner).CanEdit)return;
        try{w.Players.Rename(PlayerPanel(owner).Choice.Identity!,name);w.PlayerNotice="临时名称已更新；人物离场后自动移除。";}
        catch(Exception ex){w.PlayerNotice=ex.Message;}
        Refresh();
    }
    private async Task PollPlayersAsync(Workspace w,CancellationToken token)
    {
        if((w.ManualPreviewVisible||w.OrbitProgress.Active)&&w.Controller is ICameraSpatialPreviewController spatial)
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
        bool displaying=w.RoutePreviewPlayers||w.ManualPreviewPlayers;
        bool tracking=w.PlayerRequest.Owner!=CameraPlayerTrackOwner.None
            ||w.RouteProgress.Active&&w.Route.Points.Any(p=>p.TargetKind==CameraRouteLook.Player);
        if(fetch || (w.PlayerListRequested||displaying||tracking)&&Environment.TickCount64>=w.NextPlayerRead)
        {
            if(fetch)w.PlayerListRequested=true;
            w.NextPlayerRead=Environment.TickCount64+(displaying?100:500);
            ScenePlayerSnapshot snapshot;
            try{snapshot=controller.ReadScenePlayers(token);}
            catch(OperationCanceledException){throw;}
            catch(Exception ex){snapshot=ScenePlayerSnapshot.Unavailable("人物列表暂不可用："+ex.Message);}
            await Dispatcher.InvokeAsync(()=>{
                w.Players.Apply(snapshot);ValidateSubjectRoster(w,snapshot);PublishPlayerRequest(w);
                // Bindings are session-only. Departure clears every track's
                // reference, so a returning/reused slot cannot silently rebind.
                if(snapshot.Available){
                    var present=w.Players.Rows.Select(r=>r.Entry.SessionIdentity).ToHashSet(StringComparer.Ordinal);
                    CameraRoute ClearDeparted(CameraRoute route)=>route.Points.Any(p=>p.PlayerIdentity!=null&&!present.Contains(p.PlayerIdentity))
                        ?route with{Points=route.Points.Select(p=>p.PlayerIdentity!=null&&!present.Contains(p.PlayerIdentity)?p with{PlayerIdentity=null}:p).ToArray()}:route;
                    if(w.RouteLibrary.Tracks.Any(t=>t.Route.Points.Any(p=>p.PlayerIdentity!=null&&!present.Contains(p.PlayerIdentity))))
                        w.RouteLibrary=w.RouteLibrary with{Tracks=w.RouteLibrary.Tracks.Select(t=>t with{Route=ClearDeparted(t.Route)}).ToArray()};
                    if(w.DeletedTrack is {} deleted)w.DeletedTrack=(deleted.Track with{Route=ClearDeparted(deleted.Track.Route)},deleted.Index);
                }
                w.PlayerNotice=snapshot.Available?$"当前场景 {snapshot.Players.Length} 人；临时命名仅本次在场有效。":snapshot.Status;
                Refresh();
            });
        }
        if(w.PlayerRequest.Owner!=CameraPlayerTrackOwner.None)
            await Dispatcher.InvokeAsync(()=>{w.PlayerNotice=controller.PlayerTrackingNotice;w.PlayerTrackingActive=controller.PlayerTrackingActive;Refresh();});
        else await Dispatcher.InvokeAsync(()=>{w.PlayerTrackingActive=false;});
    }
}
