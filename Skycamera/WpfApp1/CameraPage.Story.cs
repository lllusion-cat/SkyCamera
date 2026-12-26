#nullable enable
using System.Threading;
using InfiniteEnergy.Camera;
namespace WpfApp1;

public partial class CameraPage
{
    private sealed record StoryRequest(StoryBoard Board, string Scope, string Map, int Time);
    internal StoryBoard? Story=>_workspace?.Board;
    internal string StoryMessage=>_workspace?.StoryError is {Length:>0} error ? error : Routes.Notice;
    internal bool CanEditStory=>Routes.CanEdit && _workspace is {StoryError.Length:0, StoryStore:not null};
    internal bool CanRecordStory=>CanEditStory && Routes.CanCapture && SpatialPreview.Pose!=null;
    internal bool CanUndoStory=>CanEditStory && _workspace!.StoryUndo.Count!=0;
    internal bool CanRedoStory=>CanEditStory && _workspace!.StoryRedo.Count!=0;
    private static void LoadStory(Workspace w)
    {
        try {
            w.StoryStore=new(w.RouteStore!.StoryPath);
            w.Board=w.StoryStore.Load();
        } catch(Exception ex) { w.StoryError="分镜读取失败，已保护原文件："+ex.Message; }
    }
    private static void SaveStory(Workspace w, StoryBoard next, bool history=true)
    {
        w.StoryStore!.Save(next);
        if(history){w.StoryUndo.Add(w.Board);if(w.StoryUndo.Count>60)w.StoryUndo.RemoveAt(0);w.StoryRedo.Clear();}
        w.Board=next;w.RouteNotice="分镜已保存。";
    }
    internal void ChangeStory(StoryBoard expected,StoryBoard next,bool select=false)
    {
        if(_workspace is not {} w||!CanEditStory||!ReferenceEquals(w.Board,expected)||ReferenceEquals(next,expected))return;
        try { SaveStory(w,next,!select); } catch(Exception ex){w.RouteNotice="未保存分镜："+ex.Message;} Refresh();
    }
    internal void StoryHistory(bool redo)
    {
        if(_workspace is not {} w||!CanEditStory)return;
        var from=redo?w.StoryRedo:w.StoryUndo;var to=redo?w.StoryUndo:w.StoryRedo;
        if(from.Count==0)return;
        try{var old=w.Board;SaveStory(w,from[^1],false);from.RemoveAt(from.Count-1);to.Add(old);}
        catch(Exception ex){w.RouteNotice=ex.Message;}Refresh();
    }
    internal void RunStory(StoryBoard expected,int ms,bool? playAll)
    {
        if(_workspace is not {} w||!ReferenceEquals(expected,w.Board)||!CanRecordStory||SpatialPreview.Pose is not {} pose)return;
        var request=new StoryRequest(expected,SpatialPreview.Scope,pose.Map,ms);
        if(playAll.HasValue){
            try { QueueRoute(3,0,expected.Bake(playAll.Value,pose.Map),request); }
            catch(Exception ex){w.RouteNotice=ex.Message;Refresh();}return;
        }
        w.RouteBusy=true;w.RouteNotice="正在读取当前机位…";
        Interlocked.Exchange(ref w.PendingRoute,new(9,"",CameraRoute.Empty,0,Story:request)); Refresh();
    }
    private void RequireStory(Workspace w,StoryRequest request,string map)
    {
        if(_stopping||w.Stopping||!ReferenceEquals(_workspace,w)||!ReferenceEquals(w.Board,request.Board)||
            SpatialPreview.Scope!=request.Scope||SpatialPreview.Pose?.Map!=request.Map||request.Map!=map||!w.InDrone||w.DroneDetachRequested)
            throw new InvalidOperationException("账号、地图或机位已变化，请确认当前场景后重试。");
    }
}
