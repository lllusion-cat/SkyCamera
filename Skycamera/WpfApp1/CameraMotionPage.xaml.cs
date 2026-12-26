#nullable enable
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraMotionPage : Page
{
    internal Task StopVideoAsync() => VideoPanel.ViewModel.StopAsync();
    private readonly CameraPage _session;
    private bool _updating = true;
    internal CameraMotionPage(CameraPage session)
    {
        _session = session;
        InitializeComponent();
        VideoPanel.ViewModel.CurrentInstallation = () => _session.CurrentTarget?.ImagePath;
        InitializeRouteHistory();
        RouteList.ItemContainerGenerator.StatusChanged+=(_,_)=>RefreshRouteSharing();
        MotionPlayersPanel.Connect(_session,CameraPlayerTrackOwner.Motion);
        RoutePlayersPanel.Connect(_session,CameraPlayerTrackOwner.Route);
        ActorsPanel.Connect(_session); StoryPanel.Connect(_session);
        RoutePreview.PointSelected += id => _session.SelectRoutePoint(id);
        RoutePreview.PositionCommitted += (route,id,position) => {
            _session.EndRouteEditGroup();_session.TryEditRoutePoint(route,id,
                p => p with { Pose=p.Pose with { X=position.X,Y=position.Y,Z=position.Z } });
        };
        RoutePreview.TargetCommitted += (route,position) => {_session.EndRouteEditGroup();_session.TryEditRouteTarget(route,position);};
        RoutePreview.TargetPreviewed += (route,position) => _session.PreviewRouteTarget(route,position);
        ManualPreview.TargetCommitted += (route,position) => {
            if(ReferenceEquals(route,_manualTargetRoute)&&_manualTargetScope==_session.SpatialPreview.Scope)
                _session.SetManualFocusPoint(position,route.Target);
        };
        ManualPreview.TargetPreviewed += (route,position) => {
            if(route.Target!=null&&(position==null||ReferenceEquals(route,_manualTargetRoute)&&_manualTargetScope==_session.SpatialPreview.Scope))
                _session.PreviewManualFocusPoint(route.Target,position);
        };
        PageScrolling.Attach(RouteLibraryScroll);
        PageScrolling.Attach(RouteInspectorScroll);
        PageScrolling.Attach(MotionFeatureScroll);
        PageScrolling.Attach(MotionOptionsScroll);
        SizeChanged += (_, _) => UpdateMotionLayout();
        _session.StateChanged += Refresh;
        ManualPreview.IsSpatialPreview=true;
        Refresh();
    }
    private void Refresh()
    {
        _updating = true;
        try
        {
            if (MotionOptionsPopup.IsOpen && _optionsTarget != _session.CurrentTarget)
                MotionOptionsPopup.IsOpen = false;
            RefreshRoutes();
            RefreshPreviews();
            RefreshOrbit();
            RefreshTargetCoordinates();
            MotionPlayersPanel.Refresh();RoutePlayersPanel.Refresh();
            var players=_session.PlayerPanel(CameraPlayerTrackOwner.Motion);
            PlayersSwitch.IsChecked=players.Enabled;PlayersSwitch.IsActive=players.Active;
            PlayersSwitch.IsEnabled=players.CanEdit&&(players.Choice.Identity!=null||players.Enabled);
            var state = _session.GameFrameRate;
            var zoom = _session.SmoothZoom;
            var motion = _session.MotionControls;
            RefreshFollowActors(motion.CanEdit);
            FollowSwitch.IsChecked=motion.Settings.Follow;
            FollowSwitch.IsEnabled=motion.CanEdit && (_session.CanUseDrone || motion.Settings.Follow);
            FollowSwitch.IsActive=motion.Settings.Follow && _session.FollowApplied;
            FollowModePicker.SelectedIndex=(int)motion.Settings.FollowMode;
            FollowModePicker.IsEnabled=motion.CanEdit;
            FollowSmoothnessSlider.Value=motion.Settings.FollowSmoothness;
            FollowSmoothnessSlider.IsEnabled=motion.CanEdit;
            FollowSmoothnessText.Text=$"{motion.Settings.FollowSmoothness}%";
            FollowPositionSwitch.IsChecked=motion.Settings.RelativePosition;
            FollowLensSwitch.IsChecked=motion.Settings.LockLens;
            FollowPositionSwitch.IsEnabled=FollowLensSwitch.IsEnabled=motion.CanEdit;
            FollowLensPicker.SelectedIndex=(int)motion.Settings.LensMode;
            FollowLensPicker.IsEnabled=motion.CanEdit && motion.Settings.LockLens;
            FollowLensHint.Text=!motion.Settings.LockLens?"关闭时可自由调整镜头朝向。":
                motion.Settings.LensMode==FollowLensMode.Relative?"镜头随演员转身，保留原来的左右偏角和俯仰角。":"镜头始终朝向锁定时的世界方向，演员转身也不改变。";
            FocusSwitch.IsChecked = motion.Settings.FixedPoint;
            FocusSwitch.IsEnabled = motion.CanEdit && _session.CanUseDrone;
            FocusModePicker.SelectedIndex = (int)motion.Settings.FocusMode;
            FocusModePicker.IsEnabled = motion.CanEdit && _session.CanUseDrone && motion.Settings.FixedPoint;
            FocusModeDescription.Text = motion.Settings.FocusMode == CameraFocusMode.Soft
                ? "朝向带少量缓动；快速移动时允许目标短暂偏离取景中心，停稳后自然回正。切换模式保留同一目标。"
                : "目标始终保持在取景中心，移动时即时校正朝向。切换模式保留同一目标。";
            FocusDistanceSlider.Value = Math.Clamp(_session.ManualFocusDistance,.1f,200);
            FocusDistanceSlider.IsEnabled = motion.CanEdit && _session.CanUseDrone;
            FocusDistanceText.Text = _session.ManualFocusDistance.ToString("0.0") + " 游戏单位";
            FocusDistanceSlider.ToolTip="当前无人机至目标的空间距离；滑杆调节范围 0.1～200，超出范围仍显示实际距离。";
            FocusRetargetButton.IsEnabled = _session.CanRetarget;
            FocusHighlightSwitch.IsChecked = motion.Settings.HighlightTarget;
            FocusHighlightSwitch.IsEnabled = motion.CanEdit && _session.CanUseDrone && motion.Settings.FixedPoint;
            FocusSeeThroughSwitch.IsChecked = motion.Settings.TargetSeeThrough;
            FocusSeeThroughSwitch.IsEnabled = motion.CanEdit && _session.CanUseDrone && motion.Settings.FixedPoint && motion.Settings.HighlightTarget;
            FocusStatusText.Text = _session.FocusNotice;
            MovementSwitch.IsChecked = motion.Settings.SmoothMovement;
            MovementSwitch.IsEnabled = motion.CanEdit;
            MovementStrengthSlider.Value = motion.Settings.MovementStrength;
            MovementStrengthSlider.IsEnabled = motion.CanEdit && motion.Settings.SmoothMovement;
            MovementStrengthText.Text = motion.Settings.MovementStrength + "%";
            MovementRateSlider.Value = motion.Settings.MovementRate;
            MovementRateSlider.IsEnabled = motion.CanEdit && motion.Settings.SmoothMovement;
            MovementRateText.Text = motion.Settings.MovementRate + "%";
            CinematicSwitch.IsChecked = motion.Settings.Cinematic;
            CinematicSwitch.IsEnabled = motion.CanEdit;
            CinematicStrengthSlider.Value = motion.Settings.Smoothness;
            CinematicStrengthSlider.IsEnabled = motion.CanEdit && motion.Settings.Cinematic;
            CinematicStrengthText.Text = motion.Settings.Smoothness + "%";
            CinematicRateSlider.Value = motion.Settings.CinematicRate;
            CinematicRateSlider.IsEnabled = motion.CanEdit && motion.Settings.Cinematic;
            CinematicRateText.Text = motion.Settings.CinematicRate + "%";
            BreathingSwitch.IsChecked = motion.Settings.Breathing;
            BreathingSwitch.IsEnabled = motion.CanEdit;
            BreathStrengthSlider.Value = motion.Settings.BreathStrength;
            BreathStrengthSlider.IsEnabled = motion.CanEdit && motion.Settings.Breathing;
            BreathStrengthText.Text = motion.Settings.BreathStrength + "%";
            BreathRateSlider.Value = motion.Settings.BreathsPerMinute;
            BreathRateSlider.IsEnabled = motion.CanEdit && motion.Settings.Breathing;
            BreathRateText.Text = motion.Settings.BreathsPerMinute + " 次/分";
            SmoothZoomSwitch.IsChecked = zoom.Settings.Enabled;
            SmoothZoomSwitch.IsEnabled = zoom.CanEdit;
            SmoothZoomStrengthSlider.Value = zoom.Settings.Strength;
            SmoothZoomStrengthSlider.IsEnabled = zoom.CanEdit && zoom.Settings.Enabled;
            SmoothZoomStrengthText.Text = zoom.Settings.Strength + "%";
            SmoothZoomRateSlider.Value = zoom.Settings.Rate;
            SmoothZoomRateSlider.IsEnabled = zoom.CanEdit && zoom.Settings.Enabled;
            SmoothZoomRateText.Text = zoom.Settings.Rate + "%";
            FocusSwitch.IsActive = motion.CanEdit && _session.CanUseDrone && motion.Settings.FixedPoint;
            MovementSwitch.IsActive = motion.CanEdit && motion.Settings.SmoothMovement;
            CinematicSwitch.IsActive = motion.CanEdit && motion.Settings.Cinematic;
            BreathingSwitch.IsActive = motion.CanEdit && motion.Settings.Breathing;
            SmoothZoomSwitch.IsActive = zoom.CanEdit && zoom.Settings.Enabled;
            FocusHighlightSwitch.IsActive = FocusHighlightSwitch.IsEnabled && motion.Settings.HighlightTarget;
            FocusSeeThroughSwitch.IsActive = FocusSeeThroughSwitch.IsEnabled && motion.Settings.TargetSeeThrough;
            StatusText.Text = state.Status;
        }
        finally { _updating = false; }
    }
    private void PlayersChanged(object sender,RoutedEventArgs e)
    {if(!_updating)_session.EnablePlayer(CameraPlayerTrackOwner.Motion,PlayersSwitch.IsChecked==true);}
    private void FocusChanged(object sender,RoutedEventArgs e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { FixedPoint = FocusSwitch.IsChecked == true }); }
    private sealed record FollowOption(string Uid,string Label);
    private void RefreshFollowActors(bool canEdit)
    {
        var uid=_session.FollowUid;
        var choices=_session.ActorState.Items.Where(a=>a.Present).Select(a=>new FollowOption(a.Uid,
            $"{(a.Starred?"★ ":"")}{a.Name}{(a.Entry.IsLocal && a.Name!="自己"?"（自己）":"")} · …{a.Uid[^8..]}")).ToArray();
        // 位置每帧变化不应打断打开中的下拉框。
        if(FollowActorPicker.ItemsSource is not FollowOption[] old || !old.SequenceEqual(choices))
            FollowActorPicker.ItemsSource=choices;
        bool present=choices.Any(item=>item.Uid==uid);
        FollowActorPicker.SelectedValue=present?uid:null;
        FollowActorPicker.ToolTip=uid;
        FollowActorPicker.IsEnabled=canEdit && choices.Length>0;
        FollowActorNotice.Text=uid==null?"等待演员列表同步。":!present?$"演员 …{uid[^8..]} 不在当前场景，等待返回或重新选择。"
            :"来自演员列表，按 UID 跟随。切换演员时保留当前机位。";
    }
    private void FollowActorChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!_updating && FollowActorPicker.SelectedItem is FollowOption option)_session.SelectFollowActor(option.Uid);
    }
    private void FollowChanged(object sender,RoutedEventArgs e)
    { if(!_updating)_session.SetMotion(_session.MotionControls.Settings with{Follow=FollowSwitch.IsChecked==true}); }
    private void FollowLocksChanged(object sender,RoutedEventArgs e)
    {
        if(!_updating)_session.SetMotion(_session.MotionControls.Settings with{
            RelativePosition=FollowPositionSwitch.IsChecked==true,LockLens=FollowLensSwitch.IsChecked==true});
    }
    private void FollowLensChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!_updating && FollowLensPicker.SelectedIndex is 0 or 1)
            _session.SetMotion(_session.MotionControls.Settings with{LensMode=(FollowLensMode)FollowLensPicker.SelectedIndex});
    }
    private void FollowSmoothnessChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(!_updating && FollowSmoothnessSlider?.IsEnabled==true)
            _session.SetMotion(_session.MotionControls.Settings with{FollowSmoothness=(int)Math.Round(e.NewValue)});
    }
    private void FollowModeChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!_updating && FollowModePicker.SelectedIndex is 0 or 1)
            _session.SetMotion(_session.MotionControls.Settings with{FollowMode=(CameraFocusMode)FollowModePicker.SelectedIndex});
    }
    private void FocusModeChanged(object sender,SelectionChangedEventArgs e)
    {
        if (!_updating && FocusModePicker.SelectedIndex is >= 0 and <= 1)
            _session.SetMotion(_session.MotionControls.Settings with { FocusMode = (CameraFocusMode)FocusModePicker.SelectedIndex });
    }
    private void FocusDistanceChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    { if (!_updating) _session.SetFocusDistance((float)Math.Round(FocusDistanceSlider.Value, 1)); }
    private void FocusRetargetClicked(object sender,RoutedEventArgs e)
    { if (!_updating) _session.RetargetFocus(); }
    private void FocusHighlightChanged(object sender,RoutedEventArgs e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { HighlightTarget = FocusHighlightSwitch.IsChecked == true }); }
    private void FocusSeeThroughChanged(object sender,RoutedEventArgs e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { TargetSeeThrough = FocusSeeThroughSwitch.IsChecked == true }); }
    private void SmoothZoomChanged(object sender, RoutedEventArgs e)
    {
        if (!_updating) _session.SetSmoothZoom(_session.SmoothZoom.Settings with { Enabled = SmoothZoomSwitch.IsChecked == true });
    }
    private void CinematicChanged(object sender, RoutedEventArgs e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { Cinematic = CinematicSwitch.IsChecked == true }); }
    private void MovementChanged(object sender, RoutedEventArgs e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { SmoothMovement = MovementSwitch.IsChecked == true }); }
    private void MovementStrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { MovementStrength = (int)MovementStrengthSlider.Value }); }
    private void CinematicStrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { Smoothness = (int)CinematicStrengthSlider.Value }); }
    private void MovementRateChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { MovementRate = (int)MovementRateSlider.Value }); }
    private void CinematicRateChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { CinematicRate = (int)CinematicRateSlider.Value }); }
    private void SmoothZoomRateChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (!_updating) _session.SetSmoothZoom(_session.SmoothZoom.Settings with { Rate = (int)SmoothZoomRateSlider.Value }); }
    private void BreathingChanged(object sender, RoutedEventArgs e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { Breathing = BreathingSwitch.IsChecked == true }); }
    private void BreathStrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { BreathStrength = (int)BreathStrengthSlider.Value }); }
    private void BreathRateChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (!_updating) _session.SetMotion(_session.MotionControls.Settings with { BreathsPerMinute = (int)BreathRateSlider.Value }); }
    private void SmoothZoomStrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updating) _session.SetSmoothZoom(_session.SmoothZoom.Settings with { Strength = (int)SmoothZoomStrengthSlider.Value });
    }
}
