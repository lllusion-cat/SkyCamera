#nullable enable
using InfiniteEnergy.Camera;
using System.Windows.Input;

namespace WpfApp1;

internal sealed record CameraHotkeyAction(string Id, string Group, string Name, Func<bool> Invoke,
    CameraKeyChord? DefaultChord=null, bool NativeHeld=false);

internal sealed class CameraHotkeyManager
{
    private readonly CameraHotkeyStore _store;
    private Dictionary<string, CameraKeyChord> _bindings;
    private string? _loadError;
    internal IReadOnlyDictionary<string, CameraKeyChord> Bindings => _bindings;
    internal CameraHotkeyAction[] Actions { get; }
    internal string Error => _loadError??_store.Error;
    internal event Action? Changed;
    internal CameraKeyChord? Effective(string id) => _bindings.GetValueOrDefault(id)??Actions.FirstOrDefault(a=>a.Id==id)?.DefaultChord;
    internal CameraHotkeyManager(CameraHotkeyStore store, CameraHotkeyAction[] actions)
    {
        _store=store; Actions=actions; _bindings=store.Load();
        // 已移除的单账号机位不应继续占用按键。加载时不改写用户文件。
        foreach (var id in new[] { "ShotRecordButton", "ShotRenameButton", "ShotDeleteButton", "ShotSwitchButton",
            "ShotResetButton", "ShotPicker.Next", "ShotPicker.Previous" })
            _bindings.Remove(id);
        try{ValidateEffective(_bindings);}
        catch(InvalidOperationException ex){_loadError=ex.Message;_bindings=new(StringComparer.Ordinal);}
    }
    internal void Set(string id, CameraKeyChord? chord)
    {
        if (!Actions.Any(a=>a.Id==id)) throw new InvalidOperationException("未知快捷键功能。");
        if(_loadError!=null)throw new InvalidOperationException("原有快捷键存在冲突，未覆盖文件；请先全部清空后重新设置。"+_loadError);
        chord?.Validate();
        var duplicate=_bindings.FirstOrDefault(p=>p.Key!=id && p.Value==chord);
        if (chord!=null && duplicate.Key!=null)
            throw new InvalidOperationException("快捷键已用于“"+(Actions.FirstOrDefault(a=>a.Id==duplicate.Key)?.Name??duplicate.Key)+"”。");
        var next=new Dictionary<string,CameraKeyChord>(_bindings,StringComparer.Ordinal);
        if(chord==null)next.Remove(id);else next[id]=chord;
        ValidateEffective(next);
        _store.Save(next);_bindings=next;Changed?.Invoke();
    }
    private void ValidateEffective(IReadOnlyDictionary<string,CameraKeyChord> next)
    {
        var effective=Actions.Select(a=>new { Action=a, Chord=next.GetValueOrDefault(a.Id)??a.DefaultChord }).Where(x=>x.Chord!=null).ToArray();
        var conflict=effective.GroupBy(x=>x.Chord).FirstOrDefault(g=>g.Count()>1);
        if(conflict!=null)throw new InvalidOperationException("快捷键与“"+string.Join("、",conflict.Select(x=>x.Action.Name))+"”的有效按键冲突，请先修改或清除冲突绑定。");
    }
    internal void Clear()
    { _store.Save(new Dictionary<string,CameraKeyChord>());_bindings=new(StringComparer.Ordinal);_loadError=null;Changed?.Invoke(); }
    internal bool Execute(CameraKeyChord chord)
    {
        var binding=_bindings.FirstOrDefault(p=>p.Value==chord);
        var action=Actions.FirstOrDefault(a=>a.Id==binding.Key);
        if(action==null||action.NativeHeld)return false;
        bool invoked=action.Invoke();
        SkyCameraDebug.Record("hotkey.action",new { Action=action.Id, Invoked=invoked });
        return invoked;
    }
    internal static string Label(CameraKeyChord? chord)
    {
        if(chord==null)return "未设置";
        var key=KeyInterop.KeyFromVirtualKey(chord.Key);
        return ((chord.Modifiers&1)!=0?"Ctrl + ":"")+((chord.Modifiers&2)!=0?"Alt + ":"")
            +((chord.Modifiers&4)!=0?"Shift + ":"")+new KeyConverter().ConvertToString(key);
    }
    internal static CameraKeyChord FromKey(Key key,ModifierKeys modifiers)
        =>new(KeyInterop.VirtualKeyFromKey(key),((modifiers&ModifierKeys.Control)!=0?1:0)
            |((modifiers&ModifierKeys.Alt)!=0?2:0)|((modifiers&ModifierKeys.Shift)!=0?4:0));
}
