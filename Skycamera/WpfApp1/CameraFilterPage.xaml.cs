#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraFilterPage : Page
{
    private readonly CameraPage _session;
    private bool _updating = true;
    internal static readonly CameraFilter[] FilterChoices = Enum.GetValues<CameraFilter>().Where(f => !CameraFilters.IsSpecial(f)).ToArray();
    private string _selectedOptions = "Aspect";
    private GameProcessIdentity? _optionsTarget;
    private ImageRepairViewModel? _repairModel;
    internal CameraFilterPage(CameraPage session)
    {
        _session = session; InitializeComponent();
        RepairTilePicker.ItemsSource = new[] { 128, 256, 512 };
        PageScrolling.Attach((ScrollViewer)Content);
        PageScrolling.Attach(FilterOptionsScroll);
        CurveEditor.CurveChanged += ApplyCurve;
        HueWheel.PreviewChanged += UpdateHslReadouts;
        HslSaturationWheel.PreviewChanged += UpdateHslReadouts;
        HslLightnessWheel.PreviewChanged += UpdateHslReadouts;
        _session.StateChanged += Refresh; Refresh();
    }
    private void Refresh()
    {
        _updating = true;
        try
        {
            var state = _session.PhotoFilter;
            if (FilterOptionsPopup.IsOpen && _optionsTarget != _session.CurrentTarget) FilterOptionsPopup.IsOpen = false;
            UpdateButton(AspectSwitch, state.CanEdit, _session.PhotoAspect != CameraAspect.Native);
            UpdateButton(FilterSwitch, state.CanEdit && !_session.Professional.Enabled, state.Filter != CameraFilter.None);
            FilterSwitch.ToolTip = _session.Professional.Enabled ? "专业功能已启用，拍摄滤镜暂不可用；关闭专业功能后恢复原选择。" : "启用拍摄滤镜";
            RefreshEffectsAndHistogram(state.CanEdit);
            UpdateButton(GuidesSwitch, state.CanEdit, _session.Professional.Guides != CameraGuides.None);
            GuidesPicker.IsEnabled = state.CanEdit;
            AspectPicker.IsEnabled = state.CanEdit;
            AspectPicker.SelectedIndex = (int)_session.PhotoAspect;
            FilterPicker.IsEnabled = state.CanEdit && !_session.Professional.Enabled;
            FilterPicker.SelectedIndex = Array.IndexOf(FilterChoices, state.Filter);
            StrengthSlider.IsEnabled = FilterPicker.IsEnabled && state.Filter != CameraFilter.None;
            if (StrengthSlider.Value != state.Strength) StrengthSlider.Value = state.Strength;
            StrengthText.Text = $"{state.Strength}%";
            FilterDescription.Text = CameraFilters.Description(state.Filter)
                + (state.Filter == CameraFilter.None ? "" : "0% 保留原始画面，100% 呈现完整效果。");
            var pro = _session.Professional;
            ProfessionalSwitch.IsEnabled = state.CanEdit;
            ProfessionalSwitch.IsChecked = pro.Enabled;
            ProfessionalControls.IsEnabled = state.CanEdit && pro.Enabled;
            foreach (var button in new[] { MeteringManual, MeteringMatrix, MeteringCenter, MeteringSpot })
                button.IsEnabled = ProfessionalControls.IsEnabled;
            TemperatureSlider.Value = pro.Temperature;
            TemperatureText.Text = $"{pro.Temperature} K";
            TintSlider.Value = pro.Tint;
            TintText.Text = pro.Tint.ToString("+0;-0;0");
            ExposureSlider.Value = pro.ExposureThirds;
            ExposureText.Text = (pro.ExposureThirds / 3d).ToString("+0.00;-0.00;0") + " EV";
            ContrastSlider.Value = pro.Contrast;
            ContrastText.Text = pro.Contrast.ToString("+0;-0;0");
            IsoPicker.SelectedIndex = Array.IndexOf(CameraProfessional.IsoValues, pro.Iso);
            ShutterPicker.SelectedIndex = Array.IndexOf(CameraProfessional.ShutterValues, pro.Shutter);
            IsoSlider.Value = IsoPicker.SelectedIndex;
            ShutterSlider.Value = ShutterPicker.SelectedIndex;
            new[] { MeteringManual, MeteringMatrix, MeteringCenter, MeteringSpot }[(int)pro.Metering].IsChecked = true;
            GuidesPicker.SelectedIndex = (int)pro.Guides;
            HueWheel.Show(pro.HueDegrees, _session.CurrentTarget);
            HslSaturationWheel.Show(pro.HslSaturation, _session.CurrentTarget);
            HslLightnessWheel.Show(pro.HslLightness, _session.CurrentTarget);
            UpdateHslReadouts();
            CurveEditor.Show(pro, Math.Max(0, CurveChannelPicker.SelectedIndex), _session.CurrentTarget);
            if (!ReferenceEquals(_repairModel, _session.ImageRepair)) {
                if (_repairModel != null) _repairModel.PropertyChanged -= RepairStateChanged;
                _repairModel = _session.ImageRepair;
                _repairModel.PropertyChanged += RepairStateChanged;
                PhotoQualityOptions.DataContext = _repairModel;
                RepairResultPanel.DataContext = _repairModel;
            }
            UpdateButton(PhotoQualitySwitch, _session.CurrentTarget != null, _repairModel.Enabled);
            StatusText.Text = state.Status;
        }
        finally { _updating = false; }
    }
    private void AspectChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && AspectPicker.IsEnabled && AspectPicker.SelectedIndex >= 0)
            _session.SetPhotoAspect((CameraAspect)AspectPicker.SelectedIndex);
    }
    private void RepairStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    { if (e.PropertyName == nameof(ImageRepairViewModel.Enabled)) Refresh(); }
    private async void PhotoQualityToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        var repair = _session.ImageRepair;
        try { await repair.SetEnabledAsync(PhotoQualitySwitch.IsChecked == true, _session.CurrentPhotoDirectory()); }
        catch (Exception ex) { System.Windows.MessageBox.Show(Window.GetWindow(this), ex.Message, "AI 照片修复"); }
        Refresh();
    }
    private async void RepairPhotoClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "选择游戏原生截图", Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp" };
        var repair = _session.ImageRepair;
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await repair.RepairAsync(dialog.FileName);
    }
    private void CancelRepairClick(object sender, RoutedEventArgs e) => _session.ImageRepair.Cancel();
    private void OpenRepairResultClick(object sender, RoutedEventArgs e) => OpenRepairOutput(false);
    private void OpenRepairFolderClick(object sender, RoutedEventArgs e) => OpenRepairOutput(true);
    private void OpenRepairOutput(bool folder)
    {
        string path = _session.ImageRepair.OutputPath;
        if (!System.IO.File.Exists(path)) {
            System.Windows.MessageBox.Show(Window.GetWindow(this), "当前账号尚无修复结果，请先拍摄新照片或选择截图修复。", "AI照片修复"); return;
        }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder ? System.IO.Path.GetDirectoryName(path)! : path) { UseShellExecute = true }); }
        catch (Exception ex) { System.Windows.MessageBox.Show(Window.GetWindow(this), ex.Message, "打开修复结果"); }
    }
    private void ProfessionalChanged(object sender, RoutedEventArgs e)
    {
        if (!_updating) _session.SetProfessional(_session.Professional with { Enabled = ProfessionalSwitch.IsChecked == true });
    }
    private void ProfessionalValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => SaveProfessional();
    private void ProfessionalSelectionChanged(object sender, SelectionChangedEventArgs e) => SaveProfessional();
    private void ProfessionalIndexedValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !ProfessionalControls.IsEnabled) return;
        // Discrete slider positions map only to the existing validated ISO/shutter
        // choices. Updating the selector follows the same save path as its menu.
        if (sender == IsoSlider) IsoPicker.SelectedIndex = (int)Math.Round(e.NewValue);
        else if (sender == ShutterSlider) ShutterPicker.SelectedIndex = (int)Math.Round(e.NewValue);
    }
    private void SaveProfessional()
    {
        if (_updating || !ProfessionalControls.IsEnabled || IsoPicker.SelectedIndex < 0 || ShutterPicker.SelectedIndex < 0) return;
        _session.SetProfessional(_session.Professional with
        {
            Enabled = true, Temperature = (int)(Math.Round(TemperatureSlider.Value / 100) * 100),
            Tint = (int)(Math.Round(TintSlider.Value / 5) * 5), ExposureThirds = (int)Math.Round(ExposureSlider.Value),
            Contrast = (int)Math.Round(ContrastSlider.Value),
            HueDegrees = (int)Math.Round(HueWheel.Value), HslSaturation = (int)Math.Round(HslSaturationWheel.Value),
            HslLightness = (int)Math.Round(HslLightnessWheel.Value),
            Iso = CameraProfessional.IsoValues[IsoPicker.SelectedIndex], Shutter = CameraProfessional.ShutterValues[ShutterPicker.SelectedIndex],
            Metering = _session.Professional.Metering
        });
    }
    private void UpdateHslReadouts()
    {
        HueText.Text = HueWheel.DisplayValue.ToString("+0;-0;0") + "°";
        HslSaturationText.Text = HslSaturationWheel.DisplayValue.ToString("+0;-0;0") + "%";
        HslLightnessText.Text = HslLightnessWheel.DisplayValue.ToString("+0;-0;0") + "%";
    }
    private void CurveChannelChanged(object sender, SelectionChangedEventArgs e)
    { if (!_updating && CurveEditor != null) CurveEditor.Show(_session.Professional, CurveChannelPicker.SelectedIndex, _session.CurrentTarget); }
    private void ApplyCurve(CameraToneCurve curve)
    {
        if (_updating || !ProfessionalControls.IsEnabled) return;
        var pro = _session.Professional;
        _session.SetProfessional(CurveChannelPicker.SelectedIndex switch
        { 1 => pro with { RedCurve = curve }, 2 => pro with { GreenCurve = curve }, 3 => pro with { BlueCurve = curve }, _ => pro with { MasterCurve = curve } });
    }
    private void FilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && FilterPicker.SelectedIndex >= 0) _session.SetPhotoFilter(FilterChoices[FilterPicker.SelectedIndex]);
    }
    private void StrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updating) _session.SetFilterStrength((int)Math.Round(e.NewValue));
    }
    private static void UpdateButton(FeatureStateButton button, bool canEdit, bool enabled)
    { button.IsEnabled = canEdit; button.IsChecked = enabled; button.IsActive = canEdit && enabled; }
    private void AspectToggled(object sender, RoutedEventArgs e)
    { if (!_updating) _session.SetPhotoAspectEnabled(AspectSwitch.IsChecked == true); }
    private void FilterToggled(object sender, RoutedEventArgs e)
    { if (!_updating) _session.SetPhotoFilterEnabled(FilterSwitch.IsChecked == true); }
    private void GuidesToggled(object sender, RoutedEventArgs e)
    { if (!_updating) _session.SetGuidesEnabled(GuidesSwitch.IsChecked == true); }
    private void GuidesChanged(object sender, SelectionChangedEventArgs e)
    { if (!_updating && GuidesPicker.IsEnabled && GuidesPicker.SelectedIndex >= 0) _session.SetGuides((CameraGuides)GuidesPicker.SelectedIndex); }
    private void FilterOptionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string feature } || feature is not ("Aspect" or "Filter" or "Effect" or "PhotoQuality" or "Guides")) return;
        if (FilterOptionsPopup.IsOpen && _selectedOptions == feature) { FilterOptionsPopup.IsOpen = false; return; }
        FilterOptionsPopup.IsOpen = false;
        _selectedOptions = feature; _optionsTarget = _session.CurrentTarget;
        FilterOptionsPopup.PlacementTarget = (UIElement)FindName(feature + "Tile");
        FilterOptionsCard.Width = Math.Min(380, Math.Max(240, ActualWidth - 56));
        foreach (string key in new[] { "Aspect", "Filter", "Effect", "PhotoQuality", "Guides" })
            ((StackPanel)FindName(key + "Options")).Visibility = key == feature ? Visibility.Visible : Visibility.Collapsed;
        FilterOptionsScroll.ScrollToTop(); FilterOptionsPopup.IsOpen = true;
        System.Windows.Automation.AutomationProperties.SetHelpText((Button)sender, "配置菜单已展开；点击外部收起");
    }
    private void FilterOptionsClosed(object? sender, EventArgs e)
    {
        foreach (string key in new[] { "Aspect", "Filter", "Effect", "PhotoQuality", "Guides" })
            System.Windows.Automation.AutomationProperties.SetHelpText((Button)FindName(key + "OptionsButton"), "配置菜单已收起");
    }
    private void FilterOptionsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        FilterOptionsPopup.IsOpen = false;
        ((Button)FindName(_selectedOptions + "OptionsButton")).Focus(); e.Handled = true;
    }
    private void FilterVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    { if (!IsVisible && FilterOptionsPopup != null) FilterOptionsPopup.IsOpen = false; }
}
