#nullable enable
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraMotionPage
{
    private object? _coordinateAccount;
    private CameraRoute? _coordinateRoute;
    private CameraRouteTarget? _coordinateFocus;
    private string? _coordinateScope;
    private TextBox[] TargetInputs(bool manual)=>manual
        ?[FocusTargetXInput,FocusTargetYInput,FocusTargetZInput]
        :[RouteTargetXInput,RouteTargetYInput,RouteTargetZInput];
    private void RefreshTargetCoordinates()
    {
        bool accountChanged=!Equals(_coordinateAccount,_session.CurrentTarget);
        var route=_session.Routes.Route;var focus=_session.ManualFocusPoint;
        void Fill(bool manual,CameraRouteTarget? target,bool changed,bool enabled)
        {
            var inputs=TargetInputs(manual);
            bool editing=inputs.Any(input=>input.IsKeyboardFocused);
            if(accountChanged||changed||!editing){
                var values=new[]{target?.X,target?.Y,target?.Z};
                for(int i=0;i<inputs.Length;i++){
                    inputs[i].Text=values[i]?.ToString("R")??"";
                    inputs[i].ClearValue(Control.BorderBrushProperty);inputs[i].ToolTip=null;
                }
            }
            foreach(var input in inputs)input.IsEnabled=enabled;
        }
        Fill(false,_session.RouteFocusPreview,!ReferenceEquals(_coordinateRoute,route),_session.Routes.CanEdit
            &&(route.Target!=null||_session.Routes.Selected!=null));
        Fill(true,_session.ManualFocusPreview,!ReferenceEquals(_coordinateFocus,focus)||_coordinateScope!=_session.SpatialPreview.Scope,
            _session.CanEditManualFocus&&_session.SpatialPreview.Pose!=null);
        _coordinateAccount=_session.CurrentTarget;_coordinateRoute=route;_coordinateFocus=focus;
        _coordinateScope=_session.SpatialPreview.Scope;
    }
    private void TargetCoordinateKeyDown(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Enter)return;
        CommitTargetCoordinates((TextBox)sender);e.Handled=true;
    }
    private void TargetCoordinateLostFocus(object sender,KeyboardFocusChangedEventArgs e)
    {if(!_updating)CommitTargetCoordinates((TextBox)sender);}
    private void CommitTargetCoordinates(TextBox source)
    {
        if(_updating||!source.IsEnabled||!Equals(_coordinateAccount,_session.CurrentTarget))return;
        bool manual=TargetInputs(true).Contains(source);
        if(manual&&(_coordinateScope!=_session.SpatialPreview.Scope||!ReferenceEquals(_coordinateFocus,_session.ManualFocusPoint)))return;
        if(!manual&&!ReferenceEquals(_coordinateRoute,_session.Routes.Route))return;
        var inputs=TargetInputs(manual);var values=new float[3];bool valid=true;
        for(int i=0;i<3;i++){
            bool ok=float.TryParse(inputs[i].Text,out values[i])&&float.IsFinite(values[i])&&Math.Abs(values[i])<=1e6f;
            if(ok){inputs[i].ClearValue(Control.BorderBrushProperty);inputs[i].ToolTip=null;}
            else{valid=false;inputs[i].BorderBrush=new SolidColorBrush(Color.FromRgb(209,73,73));inputs[i].ToolTip="请输入 ±1000000 内的有效坐标，三个坐标完整后应用。";}
        }
        if(!valid)return;
        var position=new Vector3(values[0],values[1],values[2]);
        var current=manual?_coordinateFocus:_coordinateRoute?.Target;
        if(current?.Position==position)return;
        if(manual)_session.SetManualFocusPoint(position,_coordinateFocus);
        else if(_coordinateRoute!=null)_session.SetRouteTargetCoordinates(_coordinateRoute,position);
    }
}
