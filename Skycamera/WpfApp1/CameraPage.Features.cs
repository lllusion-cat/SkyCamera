#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfApp1;

public partial class CameraPage
{
    private string _selectedFeature = "Rotation";
    internal void ShowFeatureOptions(string feature)
    {
        if (feature != "Rotation" || !IsVisible) return;
        FeatureOptionsPopup.IsOpen = false;
        _selectedFeature = feature;
        FeatureOptionsPopup.PlacementTarget = RotationTile;
        FeatureOptionsCard.Width = Math.Min(380, Math.Max(240, ActualWidth - 56));
        RefreshFeatureOptions();
        FeatureOptionsScroll.ScrollToTop();
        FeatureOptionsPopup.IsOpen = true;
    }
    private void FeatureOptionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string feature }) return;
        if (FeatureOptionsPopup.IsOpen && _selectedFeature == feature)
            FeatureOptionsPopup.IsOpen = false;
        else ShowFeatureOptions(feature);
    }
    private void FeatureOptionsClosed(object? sender, EventArgs e)
    {
        System.Windows.Automation.AutomationProperties.SetHelpText(RotationOptionsButton, "子项菜单已收起");
    }
    private void FeatureOptionsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        FeatureOptionsPopup.IsOpen = false;
        RotationOptionsButton.Focus();
        e.Handled = true;
    }
    private void CameraVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Navigation only dismisses this transient menu; the account worker keeps running.
        if (!IsVisible && FeatureOptionsPopup != null) FeatureOptionsPopup.IsOpen = false;
    }
    private void RefreshFeatureOptions()
    {
        SelectedFeatureTitle.Text = "镜头旋转";
        SelectedFeatureDescription.Text = "平滑旋转与强度配置。";
        RotationOptions.Visibility = Visibility.Visible;
        if (FeatureOptionsPopup.IsOpen)
            System.Windows.Automation.AutomationProperties.SetHelpText(
                RotationOptionsButton, "子项菜单已展开；点击外部收起");
    }
}
