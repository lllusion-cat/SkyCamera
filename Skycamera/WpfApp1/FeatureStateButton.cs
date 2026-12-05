using System.Windows;
using System.Windows.Controls.Primitives;

namespace WpfApp1;

// Keep the feature name, the user's request and native confirmation separate.
public sealed class FeatureStateButton : ToggleButton
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(FeatureStateButton), new PropertyMetadata(false));
    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }
    public static readonly DependencyProperty HasErrorProperty = DependencyProperty.Register(
        nameof(HasError), typeof(bool), typeof(FeatureStateButton), new PropertyMetadata(false));
    public bool HasError
    {
        get => (bool)GetValue(HasErrorProperty);
        set => SetValue(HasErrorProperty, value);
    }
    private static readonly DependencyPropertyKey StateTextKey = DependencyProperty.RegisterReadOnly(
        nameof(StateText), typeof(string), typeof(FeatureStateButton), new PropertyMetadata("点击启用"));
    public static readonly DependencyProperty StateTextProperty = StateTextKey.DependencyProperty;
    public string StateText => (string)GetValue(StateTextProperty);

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != IsCheckedProperty && e.Property != IsActiveProperty
            && e.Property != IsEnabledProperty && e.Property != HasErrorProperty) return;
        SetValue(StateTextKey, HasError ? "未生效 · 查看运行状态"
            : IsActive ? IsChecked == true ? "已生效" : "正在关闭"
            : IsChecked == true ? IsEnabled ? "已开启 · 等待生效" : "已开启 · 暂停中"
            : IsEnabled ? "点击启用" : "暂不可用");
    }
}
