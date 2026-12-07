using System;
using System.IO;
using InfiniteEnergy.Camera;

internal static class CameraEditHistoryChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var history=new CameraEditHistory<int>((a,b)=>a==b,2);int value=0;var group=new object();
        history.Record(0,1,"value",group);history.Record(1,2,"value",group);
        check(history.Undo(v=>value=v)&&value==0&&!history.CanUndo&&history.CanRedo,"a continuous edit group undoes in one step");
        check(history.Redo(v=>value=v)&&value==2,"redo restores the complete grouped edit");
        try{history.Undo(_=>throw new IOException("write failed"));throw new Exception("expected write failure");}catch(IOException){}
        check(history.CanUndo&&!history.CanRedo,"failed history persistence leaves undo and redo stacks unchanged");
        history.Undo(v=>value=v);history.Record(0,3,"branch");
        check(!history.CanRedo&&history.UndoLabel=="branch","a new edit after undo discards redo history");
        history.Record(3,3,"no-op");check(history.UndoLabel=="branch","no-op edits do not create history");
        history.Record(3,4,"four");history.Record(4,5,"five");
        history.Undo(v=>value=v);history.Undo(v=>value=v);
        check(value==3&&!history.CanUndo,"history capacity drops only the oldest entries");
        var reversal=new CameraEditHistory<int>((a,b)=>a==b);
        reversal.Record(0,1,"drag",group);reversal.Record(1,0,"drag",group);
        check(!reversal.CanUndo&&!reversal.CanRedo,"dragging back to the starting value leaves no redundant undo entry");
        var identities=new CameraEditHistory<string>((a,b)=>a==b);
        identities.Record("actor:1","actor:2","binding");identities.Undo(_=>{});
        identities.Transform(s=>s.Replace("actor:","departed:"));string result="";identities.Redo(s=>result=s);
        check(result=="departed:2","identity invalidation also sanitizes redo snapshots");
        identities.Transform(_=>"none");check(!identities.CanUndo&&!identities.CanRedo,"invalidated changes that become identical are removed");
    }
}
