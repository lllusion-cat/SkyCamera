#nullable enable
using System.Windows;
using System.Windows.Controls;

namespace WpfApp1;

public partial class CameraActionPage : Page
{
    private readonly CameraPage _session;
    private bool _updating;
    internal CameraActionPage(CameraPage session)
    {
        _session = session;
        InitializeComponent();
        PageScrolling.Attach((ScrollViewer)Content);
        _session.StateChanged += Refresh;
        Refresh();
    }
    private void Refresh()
    {
        _updating = true;
        try
        {
            var state = _session.ActionOptimization;
            SkatingSwitch.IsEnabled = state.CanEdit;
            SkatingSwitch.IsChecked = state.Requested;
            SkatingSwitch.IsActive = state.Active;
            HeadingSwitch.IsEnabled = state.CanEdit && state.Requested;
            HeadingSwitch.IsChecked = state.HeadingRequested;
            HeadingSwitch.IsActive = state.HeadingActive;
            HeadingStatusText.Text = state.HeadingActive ? "人物朝向已固定。"
                : state.HeadingRequested ? "等待背手动作生效，随后固定当前朝向。" : "开启后固定背手人物的当前朝向；滑行方向仍由你控制。";
            StatusText.Text = state.Notice;
        }
        finally { _updating = false; }
    }
    private void HeadingChanged(object sender, RoutedEventArgs e)
    {
        if (!_updating) _session.SetSkatingHeadingLock(HeadingSwitch.IsChecked == true);
    }
    private void SkatingChanged(object sender, RoutedEventArgs e)
    {
        if (!_updating) _session.SetSkatingOptimization(SkatingSwitch.IsChecked == true);
    }
}
