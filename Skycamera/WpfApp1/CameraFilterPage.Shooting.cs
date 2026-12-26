#nullable enable
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy.Camera;
namespace WpfApp1;
public partial class CameraFilterPage
{
    private HistogramSession? _histogram;
    private void RefreshEffectsAndHistogram(bool canEdit)
    {
        var pro = _session.Professional;
        UpdateButton(EffectSwitch, canEdit, pro.ShootingEffect != CameraFilter.None);
        EffectPicker.IsEnabled = canEdit;
        EffectPicker.SelectedIndex = _session.SelectedEffect == CameraFilter.FishEye ? 1 : 0;
        EffectStrengthSlider.IsEnabled = canEdit;
        EffectStrengthSlider.Value = pro.EffectStrength;
        EffectStrengthText.Text = pro.EffectStrength + "%";
        EffectDescription.Text = CameraFilters.Description(_session.SelectedEffect);
        if (!ReferenceEquals(_histogram, _session.Histogram)) {
            if (_histogram != null) { _histogram.Changed -= RefreshHistogram; _histogram.SetDisplayed(false); }
            _histogram = _session.Histogram;
            if (_histogram != null) { _histogram.Changed += RefreshHistogram; _histogram.SetDisplayed(true); }
        }
        HistogramSwitch.IsEnabled = _histogram != null;
        RefreshHistogram();
    }
    private void RefreshHistogram()
    {
        bool wasUpdating = _updating; _updating = true;
        HistogramSwitch.IsChecked = _histogram?.Enabled == true;
        HistogramSwitch.IsActive = _histogram?.Enabled == true;
        HistogramFloating.IsChecked = _histogram?.Floating == true;
        HistogramFloating.IsEnabled = _histogram?.Enabled == true;
        HistogramChart.Visibility = _histogram?.Enabled == true ? Visibility.Visible : Visibility.Collapsed;
        HistogramChart.Values = _histogram?.Values;
        HistogramStatus.Text = _histogram?.Status ?? "选择游戏账号后可显示亮度 / RGB 直方图。";
        _updating = wasUpdating;
    }
    private void MeteringClicked(object sender, RoutedEventArgs e)
    {
        if (!_updating && sender is RadioButton { Tag: string value } && ProfessionalControls.IsEnabled)
            _session.SetProfessional(_session.Professional with { Metering = (CameraMetering)int.Parse(value) });
    }
    private void EffectToggled(object sender, RoutedEventArgs e)
    { if (!_updating) _session.SetShootingEffect(EffectSwitch.IsChecked == true ? _session.SelectedEffect : CameraFilter.None); }
    private void EffectChanged(object sender, SelectionChangedEventArgs e)
    { if (!_updating && EffectPicker.SelectedIndex >= 0) _session.SetShootingEffect(EffectPicker.SelectedIndex == 1 ? CameraFilter.FishEye : CameraFilter.Impact); }
    private void EffectStrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (!_updating) _session.SetProfessional(_session.Professional with { EffectStrength = (int)Math.Round(e.NewValue) }); }
    private void HistogramToggled(object sender, RoutedEventArgs e)
    { if (!_updating) _histogram?.SetEnabled(HistogramSwitch.IsChecked == true); }
    private void HistogramFloatingChanged(object sender, RoutedEventArgs e)
    { if (!_updating) _histogram?.SetFloating(HistogramFloating.IsChecked == true); }
}
