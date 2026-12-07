using System;
using System.Collections.Generic;

namespace InfiniteEnergy.Camera;

/// <summary>每个工作区独立持有；只在调用方成功保存后推进历史，失败可重试。</summary>
internal sealed class CameraEditHistory<T>
{
    private sealed record Entry(T Before,T After,string Label,object Group);
    private readonly List<Entry> _undo=new(),_redo=new();
    private readonly Func<T,T,bool> _equals;
    private readonly int _capacity;
    internal CameraEditHistory(Func<T,T,bool> equals,int capacity=100)
    {if(capacity<1)throw new ArgumentOutOfRangeException(nameof(capacity));_equals=equals;_capacity=capacity;}
    internal bool CanUndo=>_undo.Count>0;
    internal bool CanRedo=>_redo.Count>0;
    internal string UndoLabel=>CanUndo?_undo[^1].Label:"";
    internal string RedoLabel=>CanRedo?_redo[^1].Label:"";
    internal void Record(T before,T after,string label,object group=null)
    {
        if(_equals(before,after))return;
        bool merge=group!=null&&_redo.Count==0&&CanUndo&&ReferenceEquals(_undo[^1].Group,group)&&_equals(_undo[^1].After,before);
        if(merge){
            var old=_undo[^1];
            if(_equals(old.Before,after))_undo.RemoveAt(_undo.Count-1);
            else _undo[^1]=old with{After=after};
        }else{
            _undo.Add(new(before,after,label,group));
            if(_undo.Count>_capacity)_undo.RemoveAt(0);
        }
        _redo.Clear();
    }
    internal bool Undo(Action<T> save)=>Move(_undo,_redo,save,true);
    internal bool Redo(Action<T> save)=>Move(_redo,_undo,save,false);
    // 会话身份失效同时清理历史快照，撤销也不能重新绑定已离场人物。
    internal void Transform(Func<T,T> change)
    {
        foreach(var list in new[]{_undo,_redo})
            for(int i=list.Count-1;i>=0;i--){
                var entry=list[i];var before=change(entry.Before);var after=change(entry.After);
                if(_equals(before,after))list.RemoveAt(i);else list[i]=entry with{Before=before,After=after};
            }
    }
    private static bool Move(List<Entry> source,List<Entry> destination,Action<T> save,bool undo)
    {
        if(source.Count==0)return false;
        var entry=source[^1];save(undo?entry.Before:entry.After);
        source.RemoveAt(source.Count-1);destination.Add(entry);return true;
    }
}
