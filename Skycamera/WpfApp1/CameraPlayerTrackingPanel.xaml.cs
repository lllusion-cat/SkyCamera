#nullable enable
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraPlayerTrackingPanel : UserControl
{
    private CameraPage? _session;
    private CameraPlayerTrackOwner _owner;
    private bool _updating=true;
    private string? _selected;
    private InfiniteEnergy.GameProcessIdentity? _target;
    internal CameraPlayerTrackingPanel(CameraPage session,CameraPlayerTrackOwner owner) : this() => Connect(session,owner);
    public CameraPlayerTrackingPanel(){InitializeComponent();}
    internal void Connect(CameraPage session,CameraPlayerTrackOwner owner)
    { _session=session;_owner=owner;Refresh(); }
    internal void Refresh()
    {
        if(_session==null)return;
        _updating=true;
        try
        {
            bool editor=_owner==CameraPlayerTrackOwner.Route;
            FollowPicker.Visibility=TrackButton.Visibility=editor?Visibility.Collapsed:Visibility.Visible;
            HelpText.Text=editor?"仅配置当前关键帧的出发段，修改后自动保存。0 为脚部基准，可按体型微调；人物离场或重启后需重新选择。"
                :"与关键帧运镜共用人物列表；播放轨迹时关闭手动追踪。0 为脚部基准，可按体型微调；临时名称随离场清除。";
            var s=_session.PlayerPanel(_owner);
            bool selectChanged=_selected!=s.Choice.Identity || _target!=_session.CurrentTarget;
            _target=_session.CurrentTarget;
            if(!ReferenceEquals(PlayerPicker.ItemsSource,s.Rows))PlayerPicker.ItemsSource=s.Rows;
            PlayerPicker.SelectedItem=s.Rows.FirstOrDefault(r=>r.Entry.SessionIdentity==s.Choice.Identity);
            _selected=s.Choice.Identity;
            var selected=s.Rows.FirstOrDefault(r=>r.Entry.SessionIdentity==_selected);
            if(selectChanged || !AliasInput.IsKeyboardFocusWithin)AliasInput.Text=selected?.Name??"";
            FetchButton.IsEnabled=s.CanEdit;PlayerPicker.IsEnabled=s.CanEdit;
            RenameButton.IsEnabled=AliasInput.IsEnabled=s.CanEdit&&selected!=null;
            HeightSlider.Maximum=CameraPlayerGeometry.HeightFromFeet(CameraPlayerGeometry.MaximumHeight);
            HeightSlider.Value=CameraPlayerGeometry.HeightFromFeet(s.Choice.Height);HeightSlider.IsEnabled=s.CanEdit;
            HeightText.Text=$"注视高度 · 距脚部 {HeightSlider.Value:0.00} 游戏单位";
            FollowPicker.SelectedIndex=s.Choice.Soft?1:0;FollowPicker.IsEnabled=s.CanEdit;
            TrackButton.IsChecked=s.Enabled;TrackButton.IsEnabled=s.CanEdit&&(selected!=null||s.Enabled);
            TrackButton.IsActive=s.Active;
            NoticeText.Text=s.Notice;
        }
        finally{_updating=false;}
    }
    private void FetchClicked(object sender,RoutedEventArgs e)=>_session?.FetchPlayers();
    private void RenameClicked(object sender,RoutedEventArgs e)=>_session?.RenamePlayer(_owner,AliasInput.Text);
    private void PlayerChanged(object sender,SelectionChangedEventArgs e)
    {if(!_updating)_session?.SelectPlayer(_owner,(PlayerPicker.SelectedItem as CameraPlayerRow)?.Entry.SessionIdentity);}
    private void FollowChanged(object sender,SelectionChangedEventArgs e)=>Configure();
    private void HeightChanged(object sender,RoutedPropertyChangedEventArgs<double> e)=>Configure();
    private void Configure()
    {
        if(!_updating&&_session!=null)
            _session.ConfigurePlayer(_owner,_session.PlayerPanel(_owner).Choice.Body,
                CameraPlayerGeometry.HeightFromActor(HeightSlider.Value),FollowPicker.SelectedIndex==1);
    }
    private void TrackChanged(object sender,RoutedEventArgs e)
    {if(!_updating)_session?.EnablePlayer(_owner,TrackButton.IsChecked==true);}
}
