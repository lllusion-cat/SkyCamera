using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task OrbitUi()
    {
        var window=new MainWindow(preview:true);window.Show();await Task.Delay(100);
        var session=(await VisiblePage<CameraPage>(window));
        var account=new GameProcessIdentity(44901,12345,"Sky","C:/orbit-ui/Sky.exe","");
        var native=new FakeCamera{InCamera=true,InDrone=true,ObservedFocus=new("CandleSpace",12,34,106)};
        session.CreateController=_=>native;session.AcquireLease=_=>new FakeLease();session.Select(account);
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        navigation.Navigate(typeof(CameraMotionPage));await Task.Delay(100);
        var page=(await VisiblePage<CameraMotionPage>(window));
        ((RadioButton)page.FindName("ManualPageButton")).IsChecked=true;
        var toggle=(FeatureStateButton)page.FindName("OrbitSwitch");
        var start=(Button)page.FindName("OrbitStartButton");var stop=(Button)page.FindName("OrbitStopButton");
        Check(!toggle.IsEnabled&&!start.IsEnabled&&!stop.IsEnabled,"orbit defaults stopped and cannot start before injection");
        ((FeatureStateButton)session.FindName("InjectionSwitch")).IsChecked=true;await Wait(()=>session.CanUseDrone);
        Check(!start.IsEnabled,"a drone alone cannot orbit without an active target");
        session.SetMotion(session.MotionControls.Settings with{FixedPoint=true});
        await Wait(()=>toggle.IsEnabled);
        Check(!session.OrbitControls.Enabled&&!session.OrbitControls.CanStart,"a valid target unlocks the feature without enabling or moving it");
        toggle.IsChecked=true;
        Check(session.OrbitControls.Enabled&&session.OrbitControls.CanStart&&native.OrbitStarts==0,
            "enabling orbit arms configuration without starting camera movement");
        ((Button)page.FindName("OrbitOptionsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(50);
        var popup=(Popup)page.FindName("MotionOptionsPopup");
        Check(popup.IsOpen&&page.FindName("OrbitOptions") is FrameworkElement{IsVisible:true},"orbit uses the existing dismissible tile configuration menu");
        var radius=(Wpf.Ui.Controls.NumberBox)page.FindName("OrbitRadiusInput");
        var speed=(Wpf.Ui.Controls.NumberBox)page.FindName("OrbitSpeedInput");
        var tilt=(Wpf.Ui.Controls.NumberBox)page.FindName("OrbitTiltInput");
        radius.Value=25;speed.Value=20;tilt.Value=60;
        radius.Text="25.5";
        void InputKey(Key key,System.Windows.RoutedEvent routed)=>radius.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(radius),0,key){RoutedEvent=routed});
        InputKey(Key.Enter,Keyboard.PreviewKeyDownEvent);InputKey(Key.Enter,Keyboard.PreviewKeyUpEvent);
        Check(session.OrbitControls.Settings.Radius==25.5f,"typed numeric input commits on Enter through the real number-box event");
        var increment=All<ButtonBase>(radius).Single(b=>b.Name=="PART_InlineIncrementButton");
        var decrement=All<ButtonBase>(radius).Single(b=>b.Name=="PART_InlineDecrementButton");
        radius.Focus();window.UpdateLayout();
        var upPosition=increment.TranslatePoint(new Point(),radius);
        var downPosition=decrement.TranslatePoint(new Point(),radius);
        Check(increment.IsVisible&&decrement.IsVisible&&Math.Abs(upPosition.X-downPosition.X)<1
            &&upPosition.Y<downPosition.Y&&upPosition.X>radius.ActualWidth/2,
            "numeric spinner keeps two independent arrows vertically stacked on the right while editing");
        increment.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(Math.Abs(session.OrbitControls.Settings.Radius-25.6f)<.0001,"number-box increment button publishes the configured tenth-unit step");
        decrement.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(Math.Abs(session.OrbitControls.Settings.Radius-25.5f)<.0001,"number-box decrement button reverses the fine adjustment");radius.Value=25;
        Check(session.OrbitControls.Settings==new CameraOrbit(25,20,60),"orbit configuration applies radius, angular speed and full tilt without moving the drone");
        radius.Value=null;
        Check(session.OrbitControls.Settings.Radius==25,"clearing a numeric draft cannot publish a missing radius");radius.Value=25;
        Check(radius.SmallChange==.1&&speed.SmallChange==.1&&tilt.SmallChange==1
            &&radius.SpinButtonPlacementMode==Wpf.Ui.Controls.NumberBoxSpinButtonPlacementMode.Inline,
            "orbit uses persistent numeric spin controls with precise radius, speed and tilt increments");
        MouseWheelEventArgs Wheel(UIElement source,int delta)
        {
            var e=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta){RoutedEvent=Mouse.PreviewMouseWheelEvent};
            source.RaiseEvent(e);return e;
        }
        Check(Wheel(All<TextBox>(radius).First(),120).Handled&&Math.Abs(session.OrbitControls.Settings.Radius-25.1f)<.0001,
            "wheel over the inner numeric editor applies a tenth-unit step and consumes page scrolling");
        Wheel(speed,-240);Wheel(tilt,-120);
        Check(Math.Abs(session.OrbitControls.Settings.Speed-19.8f)<.0001&&session.OrbitControls.Settings.Tilt==59,
            "wheel follows each numeric field step and direction including multiple notches");
        radius.Value=25;Wheel(radius,60);
        Check(session.OrbitControls.Settings.Radius==25,"high-resolution wheel waits for a complete notch");
        Wheel(radius,60);
        Check(Math.Abs(session.OrbitControls.Settings.Radius-25.1f)<.0001,"high-resolution wheel accumulates partial notches");
        radius.Value=200;Wheel(radius,120);tilt.Value=-60;Wheel(tilt,-120);
        Check(radius.Value==200&&tilt.Value==-60,"wheel adjustment respects numeric bounds");
        radius.Value=25;speed.Value=20;tilt.Value=60;
        Render((FrameworkElement)page.FindName("MotionOptionsCard"),"orbit-spinner-editable-light");
        ((CheckBox)page.FindName("ManualShowWorldRoute")).IsChecked=true;
        ((CheckBox)page.FindName("ManualShowWorldCameras")).IsChecked=true;
        await Wait(()=>native.VisualPath&&native.VisualCameras&&native.VisualRoute.Points.Length==17);
        Check(CameraRouteVisuals.Build(native.VisualRoute,false,true).Count(l=>l.Kind==CameraStationModel.ModelKind)==4,
            "manual orbit publishes four camera models while preserving the complete path preview");
        Check(session.RouteVisualSettings==(false,false),"manual orbit world overlays are independent of keyframe world overlay choices");
        start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Wait(()=>native.OrbitStarts==1&&!session.OrbitControls.Busy);
        Check(native.OrbitThread!=Environment.CurrentManagedThreadId&&session.OrbitControls.CanStop&&!session.Routes.CanCapture&&!session.Shots.CanOperate,
            "orbit starts on its account worker and excludes conflicting route and shot controls");
        Check(toggle.IsChecked==true&&toggle.IsActive&&!((FrameworkElement)page.FindName("OrbitParameters")).IsEnabled,
            "active orbit shows a green tile and freezes parameters until stop");
        Wheel(radius,120);
        Check(session.OrbitControls.Settings.Radius==25,"wheel cannot modify locked parameters during orbit movement");
        Render((FrameworkElement)page.FindName("MotionOptionsCard"),"orbit-options-light");
        popup.IsOpen=false;Render(window,"orbit-manual-preview-light");
        navigation.Navigate(typeof(DisplayPage));await Task.Delay(80);
        Check(session.OrbitControls.CanStop&&native.OrbitStops==0,"page navigation preserves the account orbit lifecycle");
        navigation.Navigate(typeof(CameraMotionPage));await Task.Delay(80);
        session.Select(account with{ProcessId=44902});
        Check(!session.OrbitControls.Enabled&&!session.OrbitControls.CanStop&&native.OrbitProgress.Active,"switching account hides the previous account orbit without stopping it");
        session.Select(account);await Task.Delay(60);stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Wait(()=>native.OrbitStops==1&&!session.OrbitControls.CanStop);
        Check(session.MotionControls.Settings.FixedPoint&&session.OrbitControls.Settings.Radius==25,"stop preserves the target and preferred orbit parameters");
        Check(session.OrbitControls.Enabled&&toggle.IsChecked==true&&toggle.IsActive
            &&((FrameworkElement)page.FindName("OrbitParameters")).IsEnabled&&session.OrbitControls.CanStart,
            "stopping movement keeps the feature green and enabled with editable parameters");
        radius.Value=26;speed.Value=21;tilt.Value=30;
        Check(session.OrbitControls.Settings==new CameraOrbit(26,21,30)&&native.OrbitStarts==1,
            "editing stopped orbit parameters neither disables the feature nor restarts movement");
        ThemeSettings.Set(ThemeChoice.Dark);window.Width=window.MinWidth;window.Height=window.MinHeight;
        ((Button)page.FindName("OrbitOptionsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(80);
        Render((FrameworkElement)page.FindName("MotionOptionsCard"),"orbit-options-small-dark");
        Check(radius.ActualWidth>130&&radius.ActualHeight<=40
            &&radius.TranslatePoint(new Point(),page.FindName("OrbitParameters") as UIElement).Y
                <tilt.TranslatePoint(new Point(),page.FindName("OrbitParameters") as UIElement).Y,
            "three aligned numeric rows remain compact and readable in a small dark window");
        popup.IsOpen=false;Render(window,"orbit-manual-preview-small-dark");
        start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Wait(()=>native.OrbitStarts==2);
        toggle.IsChecked=false;await Wait(()=>native.OrbitStops==2&&!session.OrbitControls.CanStop);
        Check(!session.OrbitControls.Enabled&&!toggle.IsActive&&!start.IsEnabled,
            "turning the feature off explicitly stops movement and disables starting");
        toggle.IsChecked=true;start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Wait(()=>native.OrbitStarts==3);
        ((FeatureStateButton)session.FindName("DroneDetachSwitch")).IsChecked=true;
        await Wait(()=>!session.OrbitControls.CanStop);
        Check(!session.OrbitControls.CanStart,"locking the drone stops orbit and does not silently rearm it");
        window.Close();await Wait(()=>!window.IsVisible);Check(native.Disposed,"closing releases the original account controller after orbit");
        ThemeSettings.Set(ThemeChoice.Light);
    }
}
