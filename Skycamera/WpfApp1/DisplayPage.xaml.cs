#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class DisplayPage : Page
{
    private void ResetDisplayClicked(object sender, RoutedEventArgs e)
    {
        try { _session.ResetUserConfig(CameraConfigArea.Display); ResetNoticeText.Text = _session.ConfigNotice; }
        catch (Exception ex) { ResetNoticeText.Text = ex.Message; }
    }
    private readonly CameraPage _session;
    private bool _updating = true;
    private string _selectedOptions = "PhotoScene";
    private GameProcessIdentity? _optionsTarget;
    internal DisplayPage(CameraPage session)
    {
        _session = session;
        InitializeComponent();
        PageScrolling.Attach((ScrollViewer)Content);
        // Both cached pages share one account owner; navigation never acquires or releases controllers.
        _session.StateChanged += Refresh;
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
            var quality = _session.PhotoQuality;
            PhotoSceneSwitch.IsEnabled = state.CanEdit;
            PhotoSceneSwitch.IsChecked = quality.Enabled && quality.SceneResolution;
            PhotoSceneSwitch.IsActive = state.CanEdit && quality.Enabled && quality.SceneResolution;
            PhotoSceneResolutionPicker.IsEnabled = state.CanEdit && quality.Enabled && quality.SceneResolution;
            PhotoSceneResolutionPicker.SelectedIndex = Array.IndexOf(CameraPhotoQuality.RenderPercents, quality.RenderPercent);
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
    private void PhotoSceneChanged(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        bool enabled = PhotoSceneSwitch.IsChecked == true;
        var quality = _session.PhotoQuality;
        _session.SetPhotoQuality(quality with { Enabled = enabled || quality.Enabled, SceneResolution = enabled });
    }
    private void PhotoSceneResolutionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && PhotoSceneResolutionPicker.IsEnabled && PhotoSceneResolutionPicker.SelectedIndex >= 0)
            _session.SetPhotoQuality(_session.PhotoQuality with { RenderPercent = CameraPhotoQuality.RenderPercents[PhotoSceneResolutionPicker.SelectedIndex] });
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
