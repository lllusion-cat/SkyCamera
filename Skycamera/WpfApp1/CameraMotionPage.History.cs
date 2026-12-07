#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfApp1;

public partial class CameraMotionPage
{
    private long _routeHistoryRevision=-1;
    private void InitializeRouteHistory()
    {
        FrameworkElement[] controls=[RouteDurationInput,RouteHoldInput,RouteXInput,RouteYInput,RouteZInput,
            RouteYawSlider,RoutePitchSlider,RouteRollSlider,RouteZoomSlider,RouteBlurSlider,RouteBrightnessSlider,
            RouteTargetDistance,(Slider)RoutePlayersPanel.FindName("HeightSlider")];
        foreach(var control in controls){
            control.GotKeyboardFocus+=(_,_)=>{if(!_updating)_session.BeginRouteEditGroup(control);};
            control.LostKeyboardFocus+=(_,_)=>_session.EndRouteEditGroup();
            control.PreviewMouseLeftButtonDown+=(_,_)=>{if(!_updating)_session.BeginRouteEditGroup(control);};
            control.AddHandler(Mouse.PreviewMouseUpEvent,new MouseButtonEventHandler((_,_)=>_session.EndRouteEditGroup()),true);
            control.LostMouseCapture+=(_,_)=>_session.EndRouteEditGroup();
        }
        PreviewKeyDown+=(_,e)=>HandleRouteHistoryKey(e);
    }
    private void RouteUndoClicked(object sender,RoutedEventArgs e)=>_session.UndoRouteEdit();
    private void RouteRedoClicked(object sender,RoutedEventArgs e)=>_session.RedoRouteEdit();
    internal bool HandleRouteHistoryKey(KeyEventArgs e)
    {
        if(e.Handled||!ApplyRouteHistoryShortcut(e.Key,Keyboard.Modifiers,e.IsRepeat,Keyboard.FocusedElement as TextBox))return false;
        e.Handled=true;return true;
    }
    internal bool ApplyRouteHistoryShortcut(Key key,ModifierKeys modifiers,bool repeat=false,TextBox? input=null)
    {
        if(KeyframePageButton.IsChecked!=true)return false;
        bool undo=key==Key.Z&&modifiers==ModifierKeys.Control;
        bool redo=key==Key.Y&&modifiers==ModifierKeys.Control||key==Key.Z&&modifiers==(ModifierKeys.Control|ModifierKeys.Shift);
        if(!undo&&!redo)return false;
        // 尚未提交的名称、目标坐标和无效数值输入保留文本框原生撤销。
        if(input!=null&&(!new[]{RouteDurationInput,RouteHoldInput,RouteXInput,RouteYInput,RouteZInput}.Contains(input)
            ||_routeInputErrors.ContainsKey(input)))return false;
        if(!repeat){if(redo)_session.RedoRouteEdit();else _session.UndoRouteEdit();}
        return true;
    }
    private void RefreshRouteHistory()
    {
        var history=_session.RouteHistory;
        RouteUndoButton.IsEnabled=history.CanUndo;RouteRedoButton.IsEnabled=history.CanRedo;
        RouteUndoButton.ToolTip=history.CanUndo?"撤销："+history.UndoLabel+"（Ctrl+Z）":"暂无可撤销的编辑（Ctrl+Z）";
        RouteRedoButton.ToolTip=history.CanRedo?"重做："+history.RedoLabel+"（Ctrl+Y / Ctrl+Shift+Z）":"暂无可重做的编辑（Ctrl+Y）";
        if(_editingRouteTarget!=_session.CurrentTarget)_session.EndRouteEditGroup();
        if(_routeHistoryRevision!=_session.RouteHistoryRevision){
            ClearRouteInputErrors();_editingRoutePoint=null;_routeHistoryRevision=_session.RouteHistoryRevision;
        }
    }
}
