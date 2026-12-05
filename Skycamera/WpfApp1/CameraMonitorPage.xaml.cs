#nullable enable
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraMonitorPage : Page
{
    private readonly CameraPage _session;
    private bool _updating=true;
    private CameraShot[]? _shots;
    internal sealed record ShotChoice(Guid Id, string Label);
    internal CameraMonitorPage(CameraPage session)
    {
        _session=session;InitializeComponent();PageScrolling.Attach((ScrollViewer)Content);
        _session.StateChanged+=Refresh;Refresh();
    }
    private void Refresh()
    {
        _updating=true;
        try{
            var shots = _session.Shots;
            if (!ReferenceEquals(_shots, shots.Items))
            {
                _shots = shots.Items;
                var repeated = shots.Items.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
                ShotPicker.ItemsSource = shots.Items.Select((s, i) => new ShotChoice(s.Id,
                    repeated.Contains(s.Name) ? $"{s.Name} · 列表第 {i + 1} 位" : s.Name)).ToArray();
            }
            ShotPicker.SelectedValue = shots.Selected;
            if (ShotNameInput.Text != shots.Name) ShotNameInput.Text = shots.Name;
            ShotNameInput.IsEnabled = shots.CanManage;
            ShotPicker.IsEnabled = shots.CanManage;
            ShotRecordButton.IsEnabled = shots.CanManage && shots.CanOperate;
            ShotSwitchButton.IsEnabled = shots.CanOperate && shots.CanManage && ShotPicker.SelectedItem != null;
            ShotResetButton.IsEnabled = shots.CanOperate;
            ShotRenameButton.IsEnabled = ShotDeleteButton.IsEnabled = shots.CanManage && ShotPicker.SelectedItem != null;
            ShotStatusText.Text = shots.Notice;
            ShotDetailsText.Text = shots.Items.FirstOrDefault(s => s.Id == shots.Selected) is CameraShot selected
                ? $"{selected.Map} · 位置 ({selected.Pose.X:0.#}, {selected.Pose.Y:0.#}, {selected.Pose.Z:0.#}) · 视野 {selected.Pose.FieldOfView * 180 / MathF.PI:0.#}° · 模糊 {selected.Pose.Blur:P0} · 亮度 {selected.Pose.Brightness:P0}"
                : $"已记录 {shots.Items.Length} / 256 个机位。";
            var secondary = _session.Secondary;
            SecondarySwitch.IsEnabled = secondary.Enabled || secondary.CanStart;
            SecondarySwitch.IsChecked = secondary.Enabled;
            SecondaryImage.Source = secondary.Image;
            SecondaryPlaceholder.Visibility = secondary.Image == null ? Visibility.Visible : Visibility.Collapsed;
            SecondaryStatusText.Text = secondary.Notice;
        }finally{_updating=false;}
    }
    private void SecondaryChanged(object sender,RoutedEventArgs e)
    {if(!_updating)_session.SetSecondaryEnabled(SecondarySwitch.IsChecked==true);}
    private void ShotNameChanged(object sender, TextChangedEventArgs e) { if (!_updating) _session.SetShotName(ShotNameInput.Text); }
    private void ShotSelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_updating) _session.SelectShot(ShotPicker.SelectedValue is Guid id ? id : null); }
    private void ShotRecordClicked(object sender, RoutedEventArgs e) => _session.RecordShot();
    private void ShotSwitchClicked(object sender, RoutedEventArgs e) => _session.SwitchShot();
    private void ShotResetClicked(object sender, RoutedEventArgs e) => _session.ResetShot();
    private void ShotRenameClicked(object sender, RoutedEventArgs e) => _session.RenameShot();
    private void ShotDeleteClicked(object sender, RoutedEventArgs e) => _session.DeleteShot();
}
