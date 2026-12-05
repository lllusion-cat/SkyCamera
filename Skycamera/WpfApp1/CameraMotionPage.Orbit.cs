#nullable enable
using System.Windows;
using System.Windows.Input;
using InfiniteEnergy.Camera;
namespace WpfApp1;
public partial class CameraMotionPage
{
    private Wpf.Ui.Controls.NumberBox? _orbitWheelInput;
    private int _orbitWheelDelta;

    private void OrbitMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not Wpf.Ui.Controls.NumberBox input || !input.IsEnabled) return;
        e.Handled = true;
        if (_orbitWheelInput != input || Math.Sign(_orbitWheelDelta) != Math.Sign(e.Delta))
            _orbitWheelDelta = 0;
        _orbitWheelInput = input;
        _orbitWheelDelta += e.Delta;
        int steps = _orbitWheelDelta / Mouse.MouseWheelDeltaForOneLine;
        _orbitWheelDelta %= Mouse.MouseWheelDeltaForOneLine;
        if (steps != 0 && input.Value is double value && double.IsFinite(value))
            input.Value = Math.Clamp(Math.Round(value + steps * input.SmallChange, 1), input.Minimum, input.Maximum);
    }

    private void RefreshOrbit()
    {
        var s=_session.OrbitControls;
        OrbitSwitch.IsEnabled=!s.Busy&&(s.Enabled||s.CanEnable||s.CanStop);
        OrbitSwitch.IsChecked=s.Enabled;OrbitSwitch.IsActive=s.Enabled;
        OrbitParameters.IsEnabled=s.Enabled&&!s.CanStop&&_session.CurrentTarget!=null;
        if(!OrbitRadiusInput.IsKeyboardFocusWithin||!OrbitParameters.IsEnabled)OrbitRadiusInput.Value=s.Settings.Radius;
        if(!OrbitSpeedInput.IsKeyboardFocusWithin||!OrbitParameters.IsEnabled)OrbitSpeedInput.Value=s.Settings.Speed;
        if(!OrbitTiltInput.IsKeyboardFocusWithin||!OrbitParameters.IsEnabled)OrbitTiltInput.Value=s.Settings.Tilt;
        OrbitReverse.IsChecked=s.Settings.Reverse;
        OrbitPeriodText.Text=$"当前一圈约 {360/s.Settings.Speed:0.0} 秒";
        OrbitStartButton.IsEnabled=s.CanStart;OrbitStopButton.IsEnabled=s.CanStop&&!s.Busy;
        OrbitNoticeText.Text=OrbitStateText.Text=s.Notice;
    }
    private void OrbitToggled(object sender,RoutedEventArgs e){if(!_updating)_session.SetOrbitEnabled(OrbitSwitch.IsChecked==true);}
    private void OrbitStartClicked(object sender,RoutedEventArgs e)=>_session.QueueOrbit(true);
    private void OrbitStopClicked(object sender,RoutedEventArgs e)=>_session.QueueOrbit(false);
    private void OrbitValueChanged(object sender,Wpf.Ui.Controls.NumberBoxValueChangedEventArgs e)=>ApplyOrbit();
    private void OrbitDirectionChanged(object sender,RoutedEventArgs e)=>ApplyOrbit();
    private void ApplyOrbit()
    {
        if(!_updating&&OrbitRadiusInput.Value is double radius&&OrbitSpeedInput.Value is double speed&&OrbitTiltInput.Value is double tilt
            &&double.IsFinite(radius)&&double.IsFinite(speed)&&double.IsFinite(tilt))
            _session.SetOrbit(new((float)radius,(float)speed,(float)tilt,OrbitReverse.IsChecked==true));
    }
}
