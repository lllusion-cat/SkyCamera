#nullable enable
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraPage
{
    internal readonly record struct RouteTracksState(CameraRouteTrack[] Items,Guid? Selected,string Name,bool CanEdit,bool CanUndo);
    internal RouteTracksState RouteTracks=>new(_workspace?.RouteLibrary.Tracks??Array.Empty<CameraRouteTrack>(),
        _workspace?.RouteLibrary.Selected,_workspace?.TrackName??"",Routes.CanEdit,_workspace?.DeletedTrack!=null&&Routes.CanEdit);
    private static void LoadTrackSelection(Workspace w)
    {
        w.RouteTargetRay=null;w.RouteTargetDraft=null;w.RouteTargetDraftRoute=null;w.RouteTargetDistance=w.Motion.FocusDistance;
        var track=w.RouteLibrary.Current;w.TrackName=track.Name;
        w.SelectedRoute=track.SelectedPoint??track.Route.Points.FirstOrDefault()?.Id;
        w.RouteName=track.Route.Points.FirstOrDefault(p=>p.Id==w.SelectedRoute)?.Name??"关键帧 1";
        w.RouteProgress=new();
    }
    internal void SetTrackName(string name){if(_workspace!=null&&Routes.CanEdit)_workspace.TrackName=name;}
    private static CameraRouteLibrary RememberTrackSelection(Workspace w)=>w.RouteLibrary with{
        Tracks=w.RouteLibrary.Tracks.Select(t=>t.Id==w.RouteLibrary.Selected?t with{SelectedPoint=w.SelectedRoute}:t).ToArray()};
    internal void SelectRouteTrack(Guid id)
    {
        var w=_workspace;
        if(w==null||!Routes.CanEdit||id==w.RouteLibrary.Selected||!w.RouteLibrary.Tracks.Any(t=>t.Id==id))return;
        try{
            var library=RememberTrackSelection(w) with{Selected=id};w.RouteStore!.SaveLibrary(library);w.RouteLibrary=library;
            LoadTrackSelection(w);w.RouteNotice="已切换到“"+w.TrackName+"”；编辑不会移动游戏镜头。";
        }catch(Exception ex){w.RouteNotice="未切换轨迹："+ex.Message;}Refresh();
    }
    // 1:new, 2:copy, 3:rename, 4:delete, 5:undo last deletion.
    internal void ManageRouteTrack(int action)
    {
        var w=_workspace;if(w==null||!Routes.CanEdit)return;
        try{
            var library=RememberTrackSelection(w);var current=library.Current;var list=library.Tracks.ToList();Guid selected=library.Selected;
            var deleted=w.DeletedTrack;string notice;
            if(action is 1 or 2){
                if(list.Count>=CameraRouteLibrary.MaximumTracks)throw new InvalidOperationException("最多保存 32 条轨迹");
                var route=action==1?CameraRoute.Empty:current.Route with{Points=current.Route.Points.Select(p=>p with{Id=Guid.NewGuid()}).ToArray()};
                string name=library.AvailableName(action==1?"轨迹 "+(list.Count+1):current.Name+" 副本");
                var track=new CameraRouteTrack(Guid.NewGuid(),name,route,route.Points.FirstOrDefault()?.Id);
                list.Insert(list.FindIndex(t=>t.Id==current.Id)+1,track);selected=track.Id;notice=action==1?"已新建空白轨迹，可命名并开始记录。":"已复制整条轨迹，原轨迹保持独立。";
            }else if(action==3){
                string name=CameraShot.ValidName(w.TrackName);
                list[list.FindIndex(t=>t.Id==current.Id)]=current with{Name=name};notice="轨迹已重命名。";
            }else if(action==4){
                if(list.Count<=1)throw new InvalidOperationException("至少保留一条轨迹；可新建轨迹后再删除");
                int index=list.FindIndex(t=>t.Id==current.Id);deleted=(current,index);list.RemoveAt(index);selected=list[Math.Min(index,list.Count-1)].Id;
                notice="轨迹已删除；可点击“撤销删除”恢复。";
            }else if(action==5&&deleted.HasValue){
                if(list.Count>=CameraRouteLibrary.MaximumTracks)throw new InvalidOperationException("轨迹列表已满，无法恢复");
                var track=deleted.Value.Track with{Name=library.AvailableName(deleted.Value.Track.Name)};
                list.Insert(Math.Min(deleted.Value.Index,list.Count),track);selected=track.Id;deleted=null;notice="已恢复删除的轨迹。";
            }else return;
            var changed=new CameraRouteLibrary(list.ToArray(),selected);w.RouteStore!.SaveLibrary(changed);
            SkyCameraDebug.Record("route.library-edited",new{w.Target,Action=action,Library=changed});
            w.RouteLibrary=changed;w.DeletedTrack=deleted;LoadTrackSelection(w);w.RouteNotice=notice;
        }catch(Exception ex){w.RouteNotice="未修改轨迹："+ex.Message;}Refresh();
    }
}
