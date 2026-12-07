#nullable enable
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraPage
{
    internal readonly record struct RouteHistoryState(bool CanUndo,bool CanRedo,string UndoLabel,string RedoLabel);
    internal RouteHistoryState RouteHistory=>new(Routes.CanEdit&&_workspace!.RouteHistory.CanUndo,
        Routes.CanEdit&&_workspace!.RouteHistory.CanRedo,_workspace?.RouteHistory.UndoLabel??"",_workspace?.RouteHistory.RedoLabel??"");
    private static bool SameRouteLibrary(CameraRouteLibrary a,CameraRouteLibrary b)=>a.Selected==b.Selected&&a.Tracks.Length==b.Tracks.Length
        &&a.Tracks.Zip(b.Tracks).All(pair=>pair.First.Id==pair.Second.Id&&pair.First.Name==pair.Second.Name
            &&pair.First.SelectedPoint==pair.Second.SelectedPoint&&pair.First.Route.Target==pair.Second.Route.Target
            &&pair.First.Route.Points.SequenceEqual(pair.Second.Route.Points));
    internal void BeginRouteEditGroup(object source)
    {
        if(_workspace is not {} w||!Routes.CanEdit)return;
        if(!ReferenceEquals(w.RouteEditSource,source)){w.RouteEditSource=source;w.RouteEditGroup=new object();}
    }
    internal void EndRouteEditGroup()
    {foreach(var w in _workspaces.Values){w.RouteEditSource=null;w.RouteEditGroup=null;}}
    private static void SaveRouteLibraryEdit(Workspace w,CameraRouteLibrary changed,string label,object? group=null)
    {
        var before=RememberTrackSelection(w);
        w.RouteStore!.SaveLibrary(changed);
        // 磁盘成功后才推进历史；不把失败、校验错误或刷新写入撤销栈。
        w.RouteHistory.Record(before,changed,label,group);w.RouteLibrary=changed;
    }
    internal bool UndoRouteEdit()=>MoveRouteHistory(false);
    internal bool RedoRouteEdit()=>MoveRouteHistory(true);
    private bool MoveRouteHistory(bool redo)
    {
        var w=_workspace;if(w==null||!Routes.CanEdit)return false;
        EndRouteEditGroup();
        string label=redo?w.RouteHistory.RedoLabel:w.RouteHistory.UndoLabel;
        bool moved=false;
        try{
            void Save(CameraRouteLibrary library){w.RouteStore!.SaveLibrary(library);w.RouteLibrary=library;LoadTrackSelection(w);}
            moved=redo?w.RouteHistory.Redo(Save):w.RouteHistory.Undo(Save);
            if(moved){w.RouteHistoryRevision++;w.RouteNotice=(redo?"已重做：":"已撤销：")+label+"。";
                SkyCameraDebug.Record("route.history",new{w.Target,Redo=redo,Label=label});}
        }catch(Exception ex){w.RouteNotice=(redo?"重做":"撤销")+"未完成，保留记录可重试："+ex.Message;}
        Refresh();return moved;
    }
    internal long RouteHistoryRevision=>_workspace?.RouteHistoryRevision??0;
}
