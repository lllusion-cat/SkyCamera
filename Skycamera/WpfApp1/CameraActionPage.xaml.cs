#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InfiniteEnergy;

namespace WpfApp1;

public partial class CameraActionPage : Page
{
    private readonly CameraPage _session;
    private bool _updating;
    private GameProcessIdentity? _optionsTarget;
    internal CameraActionPage(CameraPage session)
    {
        _session = session;
        InitializeComponent();
        PageScrolling.Attach((ScrollViewer)Content);
        PageScrolling.Attach(SkatingOptionsScroll);
        _session.StateChanged += Refresh;
        Refresh();
    }
    private void Refresh()
    {
        _updating = true;
        try
        {
            if (SkatingOptionsPopup.IsOpen && _optionsTarget != _session.CurrentTarget) SkatingOptionsPopup.IsOpen = false;
            var state = _session.ActionOptimization;
            FpvSwitch.IsEnabled = false;
            FpvSwitch.IsChecked = false;
            FpvSwitch.IsActive = false;
            SkatingSwitch.IsEnabled = state.CanEdit;
            SkatingSwitch.IsChecked = state.Requested;
            SkatingSwitch.IsActive = state.Active;
            HeadingSwitch.IsEnabled = state.CanEdit && state.Requested;
            HeadingSwitch.IsChecked = state.HeadingRequested;
            HeadingSwitch.IsActive = state.HeadingActive;
            HeadingStatusText.Text = state.HeadingActive ? "人物朝向已固定。"
                : state.HeadingRequested ? "等待背手动作生效，随后固定当前朝向。" : "开启后固定背手人物的当前朝向；滑行方向仍由你控制。";
            UprightSwitch.IsEnabled = state.CanEdit && state.Requested;
            UprightSwitch.IsChecked = state.UprightRequested;
            UprightSwitch.IsActive = state.UprightActive;
            UprightStatusText.Text = state.UprightActive ? "人物身体已保持竖直。"
                : state.UprightRequested ? "等待背手动作生效，随后保持身体竖直。" : "开启后抑制滑行倾斜，转弯时保持身体竖直。";
            StatusText.Text = state.Notice;
        }
        finally { _updating = false; }
    }
    private void SkatingOptionsClick(object sender, RoutedEventArgs e)
    {
        if (SkatingOptionsPopup.IsOpen) { SkatingOptionsPopup.IsOpen = false; return; }
        _optionsTarget = _session.CurrentTarget;
        SkatingOptionsPopup.PlacementTarget = SkatingTile;
        SkatingOptionsCard.Width = Math.Min(380, Math.Max(240, ActualWidth - 56));
        SkatingOptionsScroll.MaxHeight = Math.Min(420, Math.Max(160, Window.GetWindow(this)?.ActualHeight - 140 ?? 420));
        SkatingOptionsScroll.ScrollToTop();
        SkatingOptionsPopup.IsOpen = true;
        System.Windows.Automation.AutomationProperties.SetHelpText(SkatingOptionsButton, "配置菜单已展开；点击外部收起");
    }
    private void SkatingOptionsClosed(object? sender, EventArgs e)
        => System.Windows.Automation.AutomationProperties.SetHelpText(SkatingOptionsButton, "配置菜单已收起");
    private void SkatingOptionsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        SkatingOptionsPopup.IsOpen = false; SkatingOptionsButton.Focus(); e.Handled = true;
    }
    private void ActionVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    { if (!IsVisible && SkatingOptionsPopup != null) SkatingOptionsPopup.IsOpen = false; }
    private void FpvChanged(object sender, RoutedEventArgs e)
    { if (!_updating) _session.SetFpvFlight(FpvSwitch.IsChecked == true); }
    private void UprightChanged(object sender, RoutedEventArgs e)
    {
        if (!_updating) _session.SetSkatingUpright(UprightSwitch.IsChecked == true);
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
