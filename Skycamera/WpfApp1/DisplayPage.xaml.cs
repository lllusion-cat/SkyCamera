#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using Sky.Camera.ReShade;

namespace WpfApp1;
public partial class DisplayPage : Page
{
    private readonly CameraPage _session;
    private bool _updating = true;
    private string _selectedOptions = "PhotoScene";
    private bool _deployBusy;
    private bool _enablePending;
    internal Func<string, bool> ConfirmReShadeInstall = message => MessageBox.Show(message, "安装 ReShade 依赖", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    internal Func<Task<ReShadeDependencies>> InspectReShadeDependencies;
    internal Func<Task<string>> InstallReShadeDependencies;
    private GameProcessIdentity? _deploymentTarget;
    private GameProcessIdentity? _optionsTarget;
    private readonly System.Windows.Threading.DispatcherTimer _reShadeTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    internal DisplayPage(CameraPage session)
    {
        _session = session;
        InspectDlss5Deployment = path => session.Dlss5Service.InspectAsync(path);
        ChangeDlss5Deployment = session.ChangeDlss5Async;
        FetchDlss5Runtime = session.DownloadDlss5RuntimeAsync;
        CheckDlss5Swapper = session.CheckDlss5SwapperAsync;
        ImportDlss5Runtime = session.ImportDlss5RuntimeAsync;
        InspectReShadeDependencies = session.InspectReShadeDependenciesAsync;
        InstallReShadeDependencies = session.InstallReShadeDependenciesAsync;
        InitializeComponent();
        PageScrolling.Attach((ScrollViewer)Content);
        // Both cached pages share one account owner; navigation never acquires or releases controllers.
        _session.StateChanged += Refresh;
        _reShadeTimer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => _reShadeTimer.Start();
        Unloaded += (_, _) => _reShadeTimer.Stop(); // 仅暂停状态绘制，控制器归账号所有并继续运行。
        Refresh();
    }
    private void Refresh()
    {
        _updating = true;
        try
        {
            var subject=_session.SubjectPanel;
            SubjectFetchButton.IsEnabled=subject.CanEdit;
            SubjectPicker.IsEnabled=subject.CanEdit&&!subject.Locked;
            if(!ReferenceEquals(SubjectPicker.ItemsSource,subject.Rows))SubjectPicker.ItemsSource=subject.Rows;
            var selected=subject.SelectedIdentities.ToHashSet(StringComparer.Ordinal);
            foreach(var row in SubjectPicker.SelectedItems.Cast<CameraPlayerRow>().ToArray())
                if(!selected.Contains(row.Entry.SessionIdentity))SubjectPicker.SelectedItems.Remove(row);
            foreach(var row in subject.Rows)
                if(selected.Contains(row.Entry.SessionIdentity)&&!SubjectPicker.SelectedItems.Contains(row))SubjectPicker.SelectedItems.Add(row);
            SubjectLock.IsEnabled=subject.CanEdit&&subject.Selected!=null;
            SubjectLock.IsChecked=subject.Locked;
            SubjectColorPicker.IsEnabled=subject.CanEdit;SubjectColorPicker.SelectedIndex=(int)subject.Color;
            SubjectOutlinePicker.IsEnabled=subject.CanEdit;SubjectOutlinePicker.SelectedIndex=(int)subject.Outline;
            SubjectRenderButton.IsEnabled=subject.CanEdit&&subject.Locked;
            SubjectRenderButton.IsChecked=subject.Enabled;SubjectRenderButton.IsActive=subject.Active;
            SubjectNoticeText.Text=subject.Notice;
            var state = _session.GameFrameRate;
            if (DisplayOptionsPopup.IsOpen && _optionsTarget != _session.CurrentTarget)
                DisplayOptionsPopup.IsOpen = false;
            GameFpsSwitch.IsChecked = state.Enabled;
            GameFpsSwitch.IsEnabled = state.CanEdit;
            GameFpsSwitch.IsActive = state.CanEdit && state.Enabled;
            GameFpsPicker.SelectedIndex = Array.IndexOf(CameraRecordingRates.Values, state.Target);
            GameFpsPicker.IsEnabled = state.CanEdit;
            var recording = _session.RecordingFrameRate;
            RecordingSwitch.IsChecked = recording.Enabled;
            RecordingSwitch.IsEnabled = recording.CanEdit;
            RecordingSwitch.IsActive = recording.CanEdit && recording.Enabled;
            RecordingFpsPicker.SelectedIndex = Array.IndexOf(CameraRecordingRates.Values, recording.Target);
            RecordingFpsPicker.IsEnabled = recording.CanEdit;
            StatusText.Text = state.Status;
            var settings = _session.ReShadeSettings;
            var connection = _session.ReShadeConnection;
            PhotoSceneSwitch.IsEnabled = _session.CurrentTarget != null && !_enablePending;
            PhotoSceneSwitch.IsChecked = settings.Enabled;
            PhotoSceneSwitch.IsActive = connection.Active;
            PhotoSceneSwitch.HasError = settings.Enabled && !connection.Active;
            ReShadeControls.IsEnabled = _session.CurrentTarget != null;
            ReShadePresetPicker.SelectedIndex = settings.PresetIndex;
            ReShadeSharpen.Value = settings.Sharpen;
            ReShadeSaturation.Value = settings.Saturation;
            ReShadeBloom.Value = settings.Bloom;
            ReShadeContrast.Value = settings.Contrast;
            ReShadeGrain.Value = settings.FilmGrain;
            ReShadeCapture.IsChecked = settings.ApplyToCapture;
            ReShadeNotice.Text = connection.Message;
            ReShadeSummary.Text = connection.Message;
            ReShadeDeployButton.IsEnabled = _session.CurrentTarget != null && !_deployBusy && !_session.ReShadeInstalling;
            ReShadeInstallButton.IsEnabled = _session.CurrentTarget != null && !_deployBusy && !_session.ReShadeInstalling && !_enablePending;
            ReShadeCancelInstall.Visibility = _session.ReShadeInstalling && _session.ReShadeInstallation.CanCancel ? Visibility.Visible : Visibility.Collapsed;
            ReShadeInstallStatus.Text = _session.ReShadeInstallation.Message;
            if (_deploymentTarget != _session.CurrentTarget) { ReShadeDeployResult.Text = ""; _deploymentTarget = _session.CurrentTarget; }
            RefreshDlss5();
        }
        finally { _updating = false; }
    }
    private void SubjectFetch(object sender,RoutedEventArgs e){if(!_updating)_session.FetchPlayers();}
    private void SubjectSelected(object sender,SelectionChangedEventArgs e){if(!_updating)_session.SelectSubjects(SubjectPicker.SelectedItems.Cast<CameraPlayerRow>().Select(r=>r.Entry.SessionIdentity).ToArray());}
    private void SubjectLockChanged(object sender,RoutedEventArgs e){if(!_updating)_session.LockSubject(SubjectLock.IsChecked==true);}
    private void SubjectColorChanged(object sender,SelectionChangedEventArgs e){if(!_updating&&SubjectColorPicker.SelectedIndex>=0)_session.SetSubjectColor((CameraSubjectColor)SubjectColorPicker.SelectedIndex);}
    private void SubjectOutlineChanged(object sender,SelectionChangedEventArgs e){if(!_updating&&SubjectOutlinePicker.SelectedIndex>=0)_session.SetSubjectOutline((CameraSubjectOutline)SubjectOutlinePicker.SelectedIndex);}
    private void SubjectRenderChanged(object sender,RoutedEventArgs e){if(!_updating)_session.SetSubjectEnabled(SubjectRenderButton.IsChecked==true);}
    private void RecordingChanged(object sender, RoutedEventArgs e)
    {
        if (!_updating) _session.SetRecordingEnabled(RecordingSwitch.IsChecked == true);
    }
    private void RecordingFpsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && RecordingFpsPicker.SelectedIndex >= 0)
            _session.SetRecordingFrameRate(CameraRecordingRates.Values[RecordingFpsPicker.SelectedIndex]);
    }
    private void GameFpsChanged(object sender, RoutedEventArgs e)
    {
        if (!_updating) _session.SetGameFrameRateEnabled(GameFpsSwitch.IsChecked == true);
    }
    private async void PhotoSceneChanged(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        bool enabled = PhotoSceneSwitch.IsChecked == true;
        var target = _session.CurrentTarget;
        _session.SetReShade(_session.ReShadeSettings with { Enabled = enabled }, ReShadeCommand.Enable);
        if (!enabled || _session.ReShadeConnection.Active) return;
        _enablePending = true;
        try {
            var report = await InspectReShadeDependencies();
            if (_session.CurrentTarget != target || !_session.ReShadeSettings.Enabled) return;
            if (!report.Ready) {
                if (!ConfirmReShadeInstall(BuildInstallPrompt(report))) {
                    _session.SetReShade(_session.ReShadeSettings with { Enabled = false }, ReShadeCommand.Enable); return;
                }
                await InstallReShadeDependencies();
            }
        } catch (OperationCanceledException) { ReShadeDeployResult.Text = "已取消依赖安装。"; }
        catch (Exception ex) { if (_session.CurrentTarget == target) ReShadeDeployResult.Text = "依赖检查 / 安装失败：" + ex.Message; }
        finally { _enablePending = false; Refresh(); }
    }
    private static string BuildInstallPrompt(ReShadeDependencies report) => report.Message
        + "\n\n是否自动下载安装？将从 ReShade 官网和效果库作者的 GitHub 下载固定版本，经 SHA-256 校验后安装 Vulkan 运行库、SweetFX / qUINT、Add-on 和三个预设，并备份现有配置。"
        + "\n安装可能需要 Windows 管理员确认；完成后需要您正常重启游戏。"
        + "\n\n官方完整 Add-on 支持版提示：用于多人游戏可能导致封禁。是否继续安装？";
    private async void ReShadeInstallClick(object sender, RoutedEventArgs e)
    {
        if (_deployBusy || _session.ReShadeInstalling) return;
        _deployBusy = true; var target = _session.CurrentTarget; Refresh();
        try {
            var report = await InspectReShadeDependencies();
            if (_session.CurrentTarget == target && ConfirmReShadeInstall(BuildInstallPrompt(report))) {
                string result = await InstallReShadeDependencies();
                if (_session.CurrentTarget == target) ReShadeDeployResult.Text = result;
            }
        } catch (OperationCanceledException) { if (_session.CurrentTarget == target) ReShadeDeployResult.Text = "已取消依赖安装。"; }
        catch (Exception ex) { if (_session.CurrentTarget == target) ReShadeDeployResult.Text = "安装失败：" + ex.Message; }
        finally { _deployBusy = false; Refresh(); }
    }
    private void ReShadeCancelInstallClick(object sender, RoutedEventArgs e) => _session.CancelReShadeInstallation();
    private async void ReShadeDeployClick(object sender, RoutedEventArgs e)
    {
        if (_deployBusy) return;
        _deployBusy = true;
        var target = _session.CurrentTarget;
        ReShadeDeployButton.IsEnabled = false;
        ReShadeDeployResult.Text = "正在部署 Add-on 与预设…";
        try {
            string result = await _session.DeployReShadeAsync();
            if (_session.CurrentTarget == target) ReShadeDeployResult.Text = result;
        } catch (Exception ex) { if (_session.CurrentTarget == target) ReShadeDeployResult.Text = "部署失败：" + ex.Message; }
        finally { _deployBusy = false; Refresh(); }
    }
    private void ReShadeWebsiteClick(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ReShadeDeployment.OfficialDownloadPage) { UseShellExecute = true }); }
        catch (Exception ex) { ReShadeDeployResult.Text = "无法打开官网：" + ex.Message; }
    }
    private void ReShadePresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && ReShadePresetPicker.SelectedIndex >= 0)
            _session.SetReShade(_session.ReShadeSettings.SelectPreset(ReShadePresetPicker.SelectedIndex), ReShadeCommand.Preset);
    }
    private void ReShadeCaptureChanged(object sender, RoutedEventArgs e)
    {
        if (!_updating) _session.SetReShade(_session.ReShadeSettings with { ApplyToCapture = ReShadeCapture.IsChecked == true });
    }
    private void ReShadeValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating) return;
        var parameter = sender == ReShadeSharpen ? ReShadeParameter.Sharpen : sender == ReShadeSaturation ? ReShadeParameter.Saturation
            : sender == ReShadeBloom ? ReShadeParameter.Bloom : sender == ReShadeContrast ? ReShadeParameter.Contrast : ReShadeParameter.FilmGrain;
        _session.SetReShade(_session.ReShadeSettings with { Sharpen = (float)ReShadeSharpen.Value, Saturation = (float)ReShadeSaturation.Value,
            Bloom = (float)ReShadeBloom.Value, Contrast = (float)ReShadeContrast.Value, FilmGrain = (float)ReShadeGrain.Value }, ReShadeCommand.Parameter, parameter, (float)e.NewValue);
    }
    private void GameFpsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && GameFpsPicker.SelectedIndex >= 0)
            _session.SetGameFrameRate(CameraRecordingRates.Values[GameFpsPicker.SelectedIndex]);
    }
    private void DisplayOptionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string feature } || feature is not ("PhotoScene" or "GameFps" or "Recording")) return;
        if (DisplayOptionsPopup.IsOpen && _selectedOptions == feature)
        {
            DisplayOptionsPopup.IsOpen = false;
            return;
        }
        DisplayOptionsPopup.IsOpen = false;
        _selectedOptions = feature;
        _optionsTarget = _session.CurrentTarget;
        DisplayOptionsPopup.PlacementTarget = feature switch { "PhotoScene" => PhotoSceneTile, "GameFps" => GameFpsTile, _ => RecordingTile };
        DisplayOptionsCard.Width = Math.Min(380, Math.Max(240, ActualWidth - 56));
        PhotoSceneOptions.Visibility = feature == "PhotoScene" ? Visibility.Visible : Visibility.Collapsed;
        GameFpsOptions.Visibility = feature == "GameFps" ? Visibility.Visible : Visibility.Collapsed;
        RecordingOptions.Visibility = feature == "Recording" ? Visibility.Visible : Visibility.Collapsed;
        DisplayOptionsScroll.ScrollToTop();
        DisplayOptionsPopup.IsOpen = true;
        System.Windows.Automation.AutomationProperties.SetHelpText((Button)sender, "配置菜单已展开；点击外部收起");
    }
    private void DisplayOptionsClosed(object? sender, EventArgs e)
    {
        System.Windows.Automation.AutomationProperties.SetHelpText(PhotoSceneOptionsButton, "配置菜单已收起");
        System.Windows.Automation.AutomationProperties.SetHelpText(GameFpsOptionsButton, "配置菜单已收起");
        System.Windows.Automation.AutomationProperties.SetHelpText(RecordingOptionsButton, "配置菜单已收起");
    }
    private void DisplayOptionsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        DisplayOptionsPopup.IsOpen = false;
        (_selectedOptions switch { "PhotoScene" => PhotoSceneOptionsButton, "GameFps" => GameFpsOptionsButton, _ => RecordingOptionsButton }).Focus();
        e.Handled = true;
    }
    private void DisplayVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible && DisplayOptionsPopup != null) DisplayOptionsPopup.IsOpen = false;
    }
}
