#nullable enable
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraMotionPage
{
    private CameraRoutePoint? _editingRoutePoint;
    private void RefreshRoutes()
    {
        var tracks=_session.RouteTracks;
        if(!ReferenceEquals(RouteTrackPicker.ItemsSource,tracks.Items))RouteTrackPicker.ItemsSource=tracks.Items;
        RouteTrackPicker.SelectedItem=tracks.Items.FirstOrDefault(t=>t.Id==tracks.Selected);
        RouteTrackPicker.IsEnabled=RouteTrackNameInput.IsEnabled=RouteTrackRenameButton.IsEnabled=tracks.CanEdit;
        RouteTrackNewButton.IsEnabled=RouteTrackCopyButton.IsEnabled=tracks.CanEdit&&tracks.Items.Length<CameraRouteLibrary.MaximumTracks;
        RouteTrackDeleteButton.IsEnabled=tracks.CanEdit&&tracks.Items.Length>1;RouteTrackUndoButton.IsEnabled=tracks.CanUndo;
        if(RouteTrackNameInput.Text!=tracks.Name)RouteTrackNameInput.Text=tracks.Name;
        var currentTrack=tracks.Items.FirstOrDefault(t=>t.Id==tracks.Selected);
        RouteTrackDetails.Text=currentTrack==null?"请选择游戏进程。":$"{tracks.Items.Length} / 32 条轨迹 · {currentTrack.Route.Points.Length} 帧 · {currentTrack.Route.TotalSeconds:0.##} 秒 · {currentTrack.Route.Points.FirstOrDefault()?.Map??"尚未记录地图"}";
        var s=_session.Routes;var selected=s.Route.Points.FirstOrDefault(p=>p.Id==s.Selected);
        if(!ReferenceEquals(RouteList.ItemsSource,s.Route.Points))RouteList.ItemsSource=s.Route.Points;
        RouteList.SelectedItem=selected;RouteList.IsEnabled=s.CanEdit;
        RefreshRouteSharing();
        if(RouteNameInput.Text!=s.Name)RouteNameInput.Text=s.Name;
        RouteNameInput.IsEnabled=s.CanEdit;RouteRecordButton.IsEnabled=s.CanCapture;
        RouteEnterButton.IsEnabled=s.CanCapture&&selected!=null;
        RouteRenameButton.IsEnabled=RouteUpButton.IsEnabled=RouteDownButton.IsEnabled=RouteDeleteButton.IsEnabled=RouteDuplicateButton.IsEnabled=s.CanEdit&&selected!=null;
        RouteSettingsPanel.IsEnabled=s.CanEdit&&selected!=null;
        RouteCameraOptions.IsEnabled=s.CanEdit&&selected!=null;
        bool sameSelection=_editingRoutePoint?.Id==selected?.Id&&_editingRouteTarget==_session.CurrentTarget;
        if(!sameSelection)ClearRouteInputErrors();
        // Preserve incomplete numeric input while other fields update immediately.
        bool sameDraft=sameSelection&&_editingRoutePoint is {} old&&selected is {} next&&old.Id==next.Id
            &&old.Pose==next.Pose&&old.Duration==next.Duration&&old.Hold==next.Hold&&old.Path==next.Path
            &&old.Ease==next.Ease&&old.Look==next.Look&&old.Aim==next.Aim;
        if(!sameDraft){
            if(selected is {} point){
                var pose=point.Pose;
                SetRouteNumber(RouteXInput,pose.X.ToString("R"));SetRouteNumber(RouteYInput,pose.Y.ToString("R"));SetRouteNumber(RouteZInput,pose.Z.ToString("R"));
                SetRouteSlider(RouteYawSlider,Yaw(pose));SetRouteSlider(RoutePitchSlider,Pitch(pose));SetRouteSlider(RouteRollSlider,pose.Roll*180.0/Math.PI);
                SetRouteSlider(RouteZoomSlider,pose.Zoom*100.0);SetRouteSlider(RouteBlurSlider,pose.Blur*100.0);SetRouteSlider(RouteBrightnessSlider,pose.Brightness*100.0);
            }
            SetRouteNumber(RouteDurationInput,(selected?.Duration??5).ToString("R"));SetRouteNumber(RouteHoldInput,(selected?.Hold??0).ToString("R"));
            RoutePathPicker.SelectedIndex=(int)(selected?.Path??CameraRoutePath.Curve);RouteEasePicker.SelectedIndex=(int)(selected?.Ease??CameraRouteEase.Smooth);
            RouteTargetPicker.SelectedIndex=(int)(selected?.TargetKind??CameraRouteLook.None);RouteAimPicker.SelectedIndex=selected?.Aim==CameraRouteAim.Soft?1:0;
        }
        _editingRoutePoint=selected;_editingRouteTarget=_session.CurrentTarget;RefreshSegmentControls();RefreshRouteEditNotice();
        int i=Array.IndexOf(s.Route.Points,selected);
        RouteDetailsText.Text=selected==null?$"已记录 {s.Route.Points.Length} / 24 帧 · 预计总时长 {s.Route.TotalSeconds:0.##} 秒"
            :$"第 {i+1} 帧 · {selected.Map} · 视野 {selected.Pose.FieldOfView*180/MathF.PI:0.#}°"
                +(i+1<s.Route.Points.Length?selected.Path==CameraRoutePath.Cut?$" · 保持 {selected.Duration:0.##} 秒后快切下一帧":$" · 下一段平均速度约 {s.Route.Arc(i)[8]/selected.Duration:0.##} 单位/秒":" · 末帧只使用停留和注视设置");
        RouteTargetButton.IsEnabled=s.CanCapture;RouteTargetDistance.IsEnabled=s.CanEdit;
        RouteTargetDistance.Value=Math.Clamp(_session.RouteTargetDistance,.1f,200);
        RouteTargetDistanceText.Text=$"距离：{_session.RouteTargetDistance:0.0} 游戏单位";
        RouteTargetDistance.ToolTip="当前关键帧至目标的空间距离（未选关键帧时使用记录目标的机位）；滑杆调节范围 0.1～200，超出范围仍显示实际距离。";
        RouteTargetHighlightSwitch.IsChecked=_session.RouteTargetHighlight;RouteTargetHighlightSwitch.IsEnabled=_session.CanSetRouteMarker;
        RouteTargetSeeThroughSwitch.IsChecked=_session.RouteTargetSeeThrough;RouteTargetSeeThroughSwitch.IsEnabled=_session.CanSetRouteMarker&&_session.RouteTargetHighlight;
        RouteTargetText.Text=s.Route.Target is {} target?$"已记录固定目标 · {target.Map}；拖动预览中的橙点可修改位置，升降请选“升降高度 Y”。":"尚未记录固定目标；无目标运镜可直接试播。";
        RoutePlayButton.IsEnabled=s.CanPlay;
        RoutePauseButton.IsEnabled=RouteStopButton.IsEnabled=s.Progress.Active&&!s.Busy;
        string pauseLabel=s.Progress.Status==2?"继续":"暂停";
        RoutePauseIcon.Symbol=s.Progress.Status==2?Wpf.Ui.Controls.SymbolRegular.Play24:Wpf.Ui.Controls.SymbolRegular.Pause24;
        RoutePauseButton.ToolTip=pauseLabel;System.Windows.Automation.AutomationProperties.SetName(RoutePauseButton,pauseLabel);
        RouteProgressBar.Value=s.Route.TotalSeconds>0?Math.Clamp(s.Progress.Seconds/s.Route.TotalSeconds,0,1):0;
        RouteProgressText.Text=$"{(s.Progress.Status==1?"播放中":s.Progress.Status==2?"已暂停":"待播放")} · {s.Progress.Seconds:0.0} / {s.Route.TotalSeconds:0.0} 秒";
        RouteStatusText.Text=s.Notice;RoutePreview.Update(s.Route,s.Selected,s.CanEdit,s.Progress);
    }
    private void RouteSegmentModeChanged(object sender,SelectionChangedEventArgs e)
    {
        if(_updating)return;
        RefreshSegmentControls();
        if(sender is not ComboBox picker||picker.SelectedIndex<0)return;
        AutoEditRoute(picker,p=>ReferenceEquals(picker,RoutePathPicker)?p with{Path=(CameraRoutePath)picker.SelectedIndex}
            :ReferenceEquals(picker,RouteEasePicker)?p with{Ease=(CameraRouteEase)picker.SelectedIndex}
            :ReferenceEquals(picker,RouteTargetPicker)?p with{Look=(CameraRouteLook)picker.SelectedIndex,
                Aim=picker.SelectedIndex==0?p.Aim:RouteAimPicker.SelectedIndex==1?CameraRouteAim.Soft:CameraRouteAim.Strict}
            :p with{Aim=picker.SelectedIndex==1?CameraRouteAim.Soft:CameraRouteAim.Strict});
    }
    private void RefreshSegmentControls()
    {
        if(RouteAimPicker==null||RoutePlayersPanel==null||RouteEasePicker==null||RoutePathDescription==null||RouteTargetOptions==null)return;
        RouteAimPicker.IsEnabled=RouteTargetPicker.SelectedIndex is 1 or 2;
        int kind=RouteTargetPicker.SelectedIndex;
        RoutePlayersPanel.Visibility=kind==2?Visibility.Visible:Visibility.Collapsed;
        RouteFixedTargetPanel.Visibility=kind==1?Visibility.Visible:Visibility.Collapsed;
        string heading=kind==1?"空间目标与标记":kind==2?"空间人物追踪":"无";
        if(!Equals(RouteTargetOptions.Header,heading))RouteTargetOptions.IsExpanded=false;
        RouteTargetOptions.Header=heading;
        RouteTargetOptions.IsEnabled=kind is 1 or 2&&_session.Routes.Selected!=null;
        if(!RouteTargetOptions.IsEnabled)RouteTargetOptions.IsExpanded=false;
        RouteEasePicker.IsEnabled=RoutePathPicker.SelectedIndex!=2;
        RoutePathDescription.Text=RoutePathPicker.SelectedIndex==2
            ?"快切：本段时长内保持当前机位，到时直接切到下一帧的位置和镜头参数；本帧停留时间额外计入。目标跟随仍可生效。"
            :"连续运镜建议使用平滑曲线与柔和起停，中间关键帧的停留设为 0 秒。设置停留的帧仍会缓缓停稳。";
    }
    private void RouteNameChanged(object sender,TextChangedEventArgs e)
    {if(!_updating)_session.SetRouteName(RouteNameInput.Text);}
    private void RouteTrackSelectionChanged(object sender,SelectionChangedEventArgs e){if(!_updating&&RouteTrackPicker.SelectedItem is CameraRouteTrack track)_session.SelectRouteTrack(track.Id);}
    private void RouteTrackNameChanged(object sender,TextChangedEventArgs e){if(!_updating)_session.SetTrackName(RouteTrackNameInput.Text);}
    private void RouteTrackNewClicked(object sender,RoutedEventArgs e)=>_session.ManageRouteTrack(1);
    private void RouteTrackCopyClicked(object sender,RoutedEventArgs e)=>_session.ManageRouteTrack(2);
    private void RouteTrackRenameClicked(object sender,RoutedEventArgs e)=>_session.ManageRouteTrack(3);
    private void RouteTrackDeleteClicked(object sender,RoutedEventArgs e)=>_session.ManageRouteTrack(4);
    private void RouteTrackUndoClicked(object sender,RoutedEventArgs e)=>_session.ManageRouteTrack(5);
    private void RouteSelectionChanged(object sender,SelectionChangedEventArgs e){if(!_updating)_session.SelectRoutePoint((RouteList.SelectedItem as CameraRoutePoint)?.Id);}
    private void RouteRecordClicked(object sender,RoutedEventArgs e)=>_session.QueueRoute(1);
    private void RouteEnterClicked(object sender,RoutedEventArgs e)=>_session.QueueRoute(7);
    private void RouteTargetClicked(object sender,RoutedEventArgs e)=>_session.QueueRoute(2,(float)RouteTargetDistance.Value);
    private void RouteTargetDistanceChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    { if(!_updating)_session.AdjustRouteTargetDistance((float)Math.Round(e.NewValue,1)); }
    private void RouteMarkerChanged(object sender,RoutedEventArgs e){if(!_updating)_session.SetRouteMarker(RouteTargetHighlightSwitch.IsChecked==true,RouteTargetSeeThroughSwitch.IsChecked==true);}
    private void RoutePlayClicked(object sender,RoutedEventArgs e)=>_session.QueueRoute(3);
    private void RoutePauseClicked(object sender,RoutedEventArgs e)=>_session.QueueRoute(_session.Routes.Progress.Status==2?5:4);
    private void RouteStopClicked(object sender,RoutedEventArgs e)=>_session.QueueRoute(6);
    private void RouteRenameClicked(object sender,RoutedEventArgs e)=>_session.RenameRoutePoint();
    private void RouteUpClicked(object sender,RoutedEventArgs e)=>_session.ArrangeRoutePoint(-1);
    private void RouteDownClicked(object sender,RoutedEventArgs e)=>_session.ArrangeRoutePoint(1);
    private void RouteDuplicateClicked(object sender,RoutedEventArgs e)=>_session.ArrangeRoutePoint(2);
    private void RouteDeleteClicked(object sender,RoutedEventArgs e)=>_session.ArrangeRoutePoint(0);
    private static double Yaw(CameraRigPose p)=>Math.Atan2(p.ForwardX,p.ForwardZ)*180/Math.PI;
    private static double Pitch(CameraRigPose p)=>Math.Asin(Math.Clamp(p.ForwardY,-1,1))*180/Math.PI;
    private void RouteViewChanged(object sender,SelectionChangedEventArgs e){if(!_updating)RoutePreview.SetView(RouteViewPicker.SelectedIndex);}
    private void RouteMoveChanged(object sender,SelectionChangedEventArgs e)
    {
        if(_updating)return;
        if(RouteMovePicker.SelectedIndex==1&&RouteViewPicker.SelectedIndex==1)RouteViewPicker.SelectedIndex=0;
        RoutePreview.SetMoveMode(RouteMovePicker.SelectedIndex);
    }
    private void RouteFitClicked(object sender,RoutedEventArgs e)=>RoutePreview.Fit();
}
