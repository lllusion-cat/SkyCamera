#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraSettingsPage
{
    private CameraHotkeyManager? _hotkeys;
    private readonly Dictionary<string,TextBox> _hotkeyFields=new(StringComparer.Ordinal);
    private readonly Dictionary<Expander,bool> _hotkeyExpanded=new();
    private bool _hotkeySearching;
    internal bool IsCapturingHotkey=>_hotkeyFields.Values.Any(input=>input.IsKeyboardFocusWithin);
    internal void ConnectHotkeys(CameraHotkeyManager manager)
    {
        _hotkeys=manager;HotkeyGroups.Children.Clear();_hotkeyFields.Clear();
        foreach(var group in manager.Actions.GroupBy(a=>a.Group)){
            var panel=new StackPanel { Margin=new Thickness(0,10,0,4) };
            foreach(var action in group){
                var row=new Grid { Margin=new Thickness(0,0,0,8),Tag=action.Group+" "+action.Name };
                row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
                row.ColumnDefinitions.Add(new(){Width=new GridLength(168)});
                row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                var label=new TextBlock { Text=action.Name+(action.DefaultChord==null?"":"\n默认："+CameraHotkeyManager.Label(action.DefaultChord)), TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0) };
                var input=new TextBox { IsReadOnly=true,Tag=action.Id,Margin=new Thickness(0),ToolTip="点击后按下快捷键；Esc 取消，Backspace 清除" };
                System.Windows.Automation.AutomationProperties.SetName(input,action.Name+"快捷键");
                input.GotKeyboardFocus+=(_,_)=>input.Text="按下快捷键…";
                input.LostKeyboardFocus+=(_,_)=>RefreshHotkeyFields();
                input.PreviewKeyDown+=CaptureHotkey;
                var clear=new Button { Content="清除",Padding=new Thickness(7,4,7,4),Margin=new Thickness(6,0,0,0),Tag=action.Id };
                System.Windows.Automation.AutomationProperties.SetName(clear,"清除"+action.Name+"快捷键");
                clear.Click+=(_,_)=>ApplyHotkey(action.Id,null);
                Grid.SetColumn(input,1);Grid.SetColumn(clear,2);
                row.Children.Add(label);row.Children.Add(input);row.Children.Add(clear);panel.Children.Add(row);
                _hotkeyFields.Add(action.Id,input);
            }
            HotkeyGroups.Children.Add(new Expander { Header=group.Key,Content=panel,Margin=new Thickness(0,8,0,0) });
        }
        manager.Changed+=RefreshHotkeyFields;RefreshHotkeyFields();
        FilterHotkeys();
        HotkeyNotice.Text=manager.Error.Length>0?"快捷键读取失败，当前不启用绑定："+manager.Error
            :$"已设置 {manager.Bindings.Count} 项快捷键；未设置的功能仍通过界面操作。";
    }
    private void RefreshHotkeyFields()
    {
        if(_hotkeys==null)return;
        foreach(var pair in _hotkeyFields)
            if(!pair.Value.IsKeyboardFocusWithin)pair.Value.Text=CameraHotkeyManager.Label(_hotkeys.Effective(pair.Key));
    }
    private void HotkeySearchChanged(object sender,TextChangedEventArgs e)=>FilterHotkeys();
    private void FilterHotkeys()
    {
        if(HotkeyGroups==null||HotkeySearch==null||HotkeySearchStatus==null)return;
        string[] terms=HotkeySearch.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        bool searching=terms.Length>0;
        int visible=0,total=0;
        foreach(var group in HotkeyGroups.Children.OfType<Expander>()){
            if(searching&&!_hotkeySearching)_hotkeyExpanded[group]=group.IsExpanded;
            int matches=0;
            foreach(var row in ((StackPanel)group.Content).Children.OfType<Grid>()){
                bool match=terms.All(term=>((string)row.Tag).Contains(term,StringComparison.OrdinalIgnoreCase));
                row.Visibility=match?Visibility.Visible:Visibility.Collapsed;
                total++;if(match){matches++;visible++;}
            }
            group.Visibility=matches>0?Visibility.Visible:Visibility.Collapsed;
            if(searching)group.IsExpanded=matches>0;
            else if(_hotkeySearching&&_hotkeyExpanded.TryGetValue(group,out bool expanded))group.IsExpanded=expanded;
        }
        _hotkeySearching=searching;
        if(!searching)_hotkeyExpanded.Clear();
        HotkeySearchStatus.Text=searching?$"找到 {visible} / {total} 项功能。":$"共 {total} 项功能，可输入名称搜索。";
    }
    private void CaptureHotkey(object sender,KeyEventArgs e)
    {
        e.Handled=true;
        if(e.IsRepeat||sender is not TextBox { Tag:string id } input)return;
        Key key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift)return;
        if(key==Key.Tab){input.MoveFocus(new TraversalRequest((Keyboard.Modifiers&ModifierKeys.Shift)!=0?FocusNavigationDirection.Previous:FocusNavigationDirection.Next));return;}
        if(key==Key.Escape){input.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));HotkeyNotice.Text="已取消录入，保留原有快捷键。";return;}
        if((Keyboard.Modifiers&ModifierKeys.Windows)!=0||key is Key.LWin or Key.RWin){HotkeyNotice.Text="不支持 Windows 系统组合键。";return;}
        bool clear=key==Key.Back&&Keyboard.Modifiers==ModifierKeys.None;
        if(ApplyHotkey(id,clear?null:CameraHotkeyManager.FromKey(key,Keyboard.Modifiers)))
            input.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
    }
    internal bool ApplyHotkey(string id,CameraKeyChord? chord)
    {
        if(_hotkeys==null)return false;
        try{
            _hotkeys.Set(id,chord);
            string name=_hotkeys.Actions.First(a=>a.Id==id).Name;
            var fallback=_hotkeys.Actions.First(a=>a.Id==id).DefaultChord;
            HotkeyNotice.Text=chord==null?fallback==null?$"已清除“{name}”的快捷键。":$"“{name}”已恢复默认：{CameraHotkeyManager.Label(fallback)}。"
                :$"已保存“{name}”：{CameraHotkeyManager.Label(chord)}。";
            return true;
        }
        catch(Exception ex){HotkeyNotice.Text=ex.Message;return false;}
    }
    private void ClearHotkeysClicked(object sender,RoutedEventArgs e)
    {
        if(_hotkeys==null)return;
        try{_hotkeys.Clear();HotkeyNotice.Text="自定义快捷键已清空，已有固定按键的功能已恢复默认。";}
        catch(Exception ex){HotkeyNotice.Text="未清空快捷键："+ex.Message;}
    }
}
