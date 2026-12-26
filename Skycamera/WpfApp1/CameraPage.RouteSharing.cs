#nullable enable
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraPage
{
    internal CameraRouteExportSettings RouteExportSettings=new();
    internal Guid[] MissingRoutePlayers=>_workspace is {} w?w.Route.Points.Where(p=>p.TargetKind==CameraRouteLook.Player
        &&(string.IsNullOrWhiteSpace(p.PlayerIdentity)||!w.Players.Rows.Any(r=>r.Entry.SessionIdentity==p.PlayerIdentity))).Select(p=>p.Id).ToArray():[];
    internal CameraRouteScript? CreateRouteScript()
    {
        var w=_workspace;if(w==null||!Routes.CanEdit)return null;
        return CameraRouteScript.Create(RememberTrackSelection(w).Current,AppInformation.Version,w.RouteTargetHighlight,w.RouteTargetSeeThrough,w.RouteTargetDistance);
    }
    internal bool ImportRouteScript(GameProcessIdentity expected,CameraRouteScript script)
    {
        var w=_workspace;if(w==null||w.Target!=expected||!Routes.CanEdit)return false;
        try{
            script.Validate(AppInformation.Version);
            if(script.IsRelative){
                if(!Routes.CanCapture){w.RouteNotice="导入相对轨迹前请先进入无人机取景并解除机位锁定。";Refresh();return false;}
                w.RouteBusy=true;w.RouteNotice="正在读取当前无人机位置…";
                Interlocked.Exchange(ref w.PendingRoute,new(8,"相对轨迹",w.Route,0,Script:script));
                Refresh();return true;
            }
            var library=RememberTrackSelection(w);
            if(library.Tracks.Length>=CameraRouteLibrary.MaximumTracks)throw new InvalidOperationException("最多保存 32 条轨迹，请先删除一条再导入。");
            var ids=script.Track.Route.Points.ToDictionary(p=>p.Id,_=>Guid.NewGuid());
            var route=script.Track.Route with{Points=script.Track.Route.Points.Select(p=>p with{Id=ids[p.Id],PlayerIdentity=null}).ToArray()};
            var track=new CameraRouteTrack(Guid.NewGuid(),library.AvailableName(script.Track.Name),route,
                script.Track.SelectedPoint is {} selected?ids[selected]:null);
            var changed=library with{Tracks=library.Tracks.Append(track).ToArray(),Selected=track.Id};
            EndRouteEditGroup();SaveRouteLibraryEdit(w,changed,"导入轨迹");LoadTrackSelection(w);
            w.RouteTargetHighlight=script.ShowTargetMarker;w.RouteTargetSeeThrough=script.TargetSeeThrough;w.RouteTargetDistance=script.TargetDistance;
            w.RouteNotice="已导入为独立轨迹“"+track.Name+"”。"+(route.Points.Any(p=>p.TargetKind==CameraRouteLook.Player)?"请先补齐红色关键帧的追踪人物。":"请进入对应地图的无人机取景后试播。");
            SkyCameraDebug.Record("route.script-imported",new{w.Target,script.CreatedWithVersion,track.Name});
            Refresh();return true;
        }catch(Exception ex){w.RouteNotice="未导入脚本："+ex.Message;Refresh();return false;}
    }
    internal void RouteSharingNotice(GameProcessIdentity expected,string notice)
    {if(_workspace is {} w&&w.Target==expected){w.RouteNotice=notice;Refresh();}}
}
