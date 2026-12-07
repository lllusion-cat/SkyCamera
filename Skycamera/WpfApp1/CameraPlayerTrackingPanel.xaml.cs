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
            HelpText.Text=editor?"仅配置当前关键帧的出发段，按 UID 锁定并自动保存。目标离场时不可播放，回来后重新识别；0 为脚部基准。"
                :"与关键帧运镜共用人物列表；播放轨迹时关闭手动追踪。0 为脚部基准，可按体型微调。名单与昵称由演员列表统一管理。";
            var s=_session.PlayerPanel(_owner);
            if(!ReferenceEquals(PlayerPicker.ItemsSource,s.Rows))PlayerPicker.ItemsSource=s.Rows;
            PlayerPicker.SelectedItem=s.Rows.FirstOrDefault(r=>r.Entry.SessionIdentity==s.Choice.Identity);
            _selected=s.Choice.Identity;
            var selected=s.Rows.FirstOrDefault(r=>r.Entry.SessionIdentity==_selected);
            PlayerPicker.IsEnabled=s.CanEdit;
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
