#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraMotionPage
{
    private GameProcessIdentity? _editingRouteTarget;
    private FrameworkElement? _routeEditSource;
    private readonly Dictionary<TextBox,string> _routeInputErrors=new();
    private void SetRouteNumber(TextBox input,string text)
    {
        if(!ReferenceEquals(input,_routeEditSource)&&!_routeInputErrors.ContainsKey(input)&&input.Text!=text)input.Text=text;
    }
    private void SetRouteSlider(Slider slider,double value)
    {if(!ReferenceEquals(slider,_routeEditSource))slider.Value=value;}
    private void ClearRouteInputErrors()
    {
        foreach(var input in _routeInputErrors.Keys)input.ClearValue(Control.BorderBrushProperty);
        _routeInputErrors.Clear();
    }
    private void RefreshRouteEditNotice()
    {
        if(RouteEditNotice==null)return;
        RouteEditNotice.Text=_routeInputErrors.Count>0?string.Join("；",_routeInputErrors.Values.Distinct())+"。保留上次有效值，其余参数仍可修改。"
            :"修改后自动保存到当前关键帧。编辑不会移动游戏镜头，试播或进入该机位时使用。";
    }
    private void AutoEditRoute(FrameworkElement source,Func<CameraRoutePoint,CameraRoutePoint> change)
    {
        if(_updating||!_session.Routes.CanEdit||_session.Routes.Selected is not {} id)return;
        var state=_session.Routes;var point=state.Route.Points.FirstOrDefault(p=>p.Id==id);
        if(point==null)return;
        var changed=change(point);
        if(changed==point){RefreshRouteEditNotice();return;}
        if(source.IsKeyboardFocusWithin||source.IsMouseCaptureWithin)_session.BeginRouteEditGroup(source);
        _routeEditSource=source;
        try{
            if(!_session.TryEditRoutePoint(state.Route,id,_=>changed))RouteEditNotice.Text=_session.Routes.Notice;
        }
        finally{_routeEditSource=null;}
    }
    private void RouteNumberChanged(object sender,TextChangedEventArgs e)
    {
        if(_updating||sender is not TextBox input||!_session.Routes.CanEdit||_session.Routes.Selected==null)return;
        bool duration=ReferenceEquals(input,RouteDurationInput),hold=ReferenceEquals(input,RouteHoldInput);
        bool valid=float.TryParse(input.Text,out float value)&&float.IsFinite(value)
            &&(duration?value is >=.2f and <=600:hold?value is >=0 and <=120:Math.Abs(value)<=1e6f);
        if(!valid){
            _routeInputErrors[input]=duration?"段时长需为 0.2～600 秒":hold?"停留需为 0～120 秒":"位置需为 ±1000000 内的有效数字";
            input.BorderBrush=new SolidColorBrush(Color.FromRgb(209,73,73));RefreshRouteEditNotice();return;
        }
        _routeInputErrors.Remove(input);input.ClearValue(Control.BorderBrushProperty);
        AutoEditRoute(input,p=>duration?p with{Duration=value}:hold?p with{Hold=value}
            :p with{Pose=ReferenceEquals(input,RouteXInput)?p.Pose with{X=value}
                :ReferenceEquals(input,RouteYInput)?p.Pose with{Y=value}:p.Pose with{Z=value}});
    }
    private void RouteOpticsChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(_updating||sender is not Slider slider)return;
        AutoEditRoute(slider,p=>{
            var pose=p.Pose;
            if(ReferenceEquals(slider,RouteYawSlider)||ReferenceEquals(slider,RoutePitchSlider)){
                double yaw=(ReferenceEquals(slider,RouteYawSlider)?e.NewValue:Yaw(pose))*Math.PI/180;
                double pitch=(ReferenceEquals(slider,RoutePitchSlider)?e.NewValue:Pitch(pose))*Math.PI/180;
                pose=pose with{ForwardX=(float)(Math.Sin(yaw)*Math.Cos(pitch)),ForwardY=(float)Math.Sin(pitch),ForwardZ=(float)(Math.Cos(yaw)*Math.Cos(pitch))};
            }else if(ReferenceEquals(slider,RouteRollSlider))pose=pose with{Roll=(float)(e.NewValue*Math.PI/180)};
            else if(ReferenceEquals(slider,RouteZoomSlider)){
                float zoom=(float)(e.NewValue/100);
                pose=pose with{Zoom=zoom,FieldOfView=Math.Clamp(_session.RouteFieldOfView(zoom),.0625f,MathF.PI)};
            }else if(ReferenceEquals(slider,RouteBlurSlider))pose=pose with{Blur=(float)(e.NewValue/100)};
            else pose=pose with{Brightness=(float)(e.NewValue/100)};
            return p with{Pose=pose};
        });
    }
}
