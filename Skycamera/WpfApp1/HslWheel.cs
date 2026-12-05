#nullable enable
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfApp1;

public enum HslWheelKind { Hue, Saturation, Lightness }

// A signed adjustment dial, not an absolute color picker. Keep the existing
// HSL meanings/ranges and publish one setting per completed mouse gesture.
public sealed class HslWheel : RangeBase
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(HslWheelKind), typeof(HslWheel),
        new FrameworkPropertyMetadata(HslWheelKind.Hue, FrameworkPropertyMetadataOptions.AffectsRender));
    public HslWheelKind Kind { get => (HslWheelKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    private bool _editing;
    private double _preview, _origin;
    private object? _scope;
    private DrawingGroup? _ring;
    private (Size Size, HslWheelKind Kind) _ringKey;
    internal bool IsEditing => _editing;
    internal double DisplayValue => _editing ? _preview : Value;
    internal event Action? PreviewChanged;
    public HslWheel()
    {
        Focusable = true; Cursor = Cursors.Hand;
        IsEnabledChanged += (_, _) => { if (!IsEnabled) CancelEdit(); InvalidateVisual(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) CancelEdit(); };
    }
    internal void Show(double value, object? scope)
    {
        if (_editing && (_origin != value || !ReferenceEquals(scope, _scope))) CancelEdit();
        _scope = scope;
        if (Value != value) SetCurrentValue(ValueProperty, value);
    }
    private Point Center => new(ActualWidth / 2, ActualHeight / 2);
    private double Radius => Math.Max(1, Math.Min(ActualWidth, ActualHeight) / 2 - 16);
    private double Sweep => Kind == HslWheelKind.Hue ? 360 : 270;
    private double Angle(double value) => (value - Minimum) / (Maximum - Minimum) * Sweep - Sweep / 2;
    private Point At(double angle, double radius)
    { double radians = angle * Math.PI / 180; return Center + new Vector(Math.Sin(radians) * radius, -Math.Cos(radians) * radius); }
    private static Color ColorAt(double hue, double saturation, double lightness)
    {
        hue = (hue % 360 + 360) % 360;
        double c = (1 - Math.Abs(2 * lightness - 1)) * saturation, x = c * (1 - Math.Abs(hue / 60 % 2 - 1)), m = lightness - c / 2;
        var (r,g,b) = hue switch { < 60 => (c,x,0d), < 120 => (x,c,0d), < 180 => (0d,c,x), < 240 => (0d,x,c), < 300 => (x,0d,c), _ => (c,0d,x) };
        return Color.FromRgb((byte)Math.Round((r+m)*255), (byte)Math.Round((g+m)*255), (byte)Math.Round((b+m)*255));
    }
    private DrawingGroup Ring()
    {
        var key = (RenderSize, Kind); if (_ring != null && key == _ringKey) return _ring;
        var ring = new DrawingGroup();
        using (var dc = ring.Open())
        {
            int steps = (int)Sweep;
            for (int i = 0; i < steps; i++)
            {
                double start = i - Sweep / 2, end = start + 1.4, t = (i + .5) / steps;
                var color = Kind switch { HslWheelKind.Hue => ColorAt(start, .9, .52), HslWheelKind.Saturation => ColorAt(20, t, .55), _ => ColorAt(0, 0, t) };
                var geometry = new StreamGeometry(); using (var path = geometry.Open())
                {
                    path.BeginFigure(At(start, Radius-7), true, true);
                    path.LineTo(At(start, Radius+7), true, false); path.LineTo(At(end, Radius+7), true, false); path.LineTo(At(end, Radius-7), true, false);
                }
                dc.DrawGeometry(new SolidColorBrush(color), null, geometry);
            }
        }
        ring.Freeze(); _ring = ring; _ringKey = key; return ring;
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var foreground = TryFindResource("TextFillColorPrimaryBrush") as Brush ?? Brushes.Black;
        var background = TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush ?? Brushes.White;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.PushOpacity(IsEnabled ? 1 : .35); dc.DrawDrawing(Ring());
        // Neutral tick and radial pointer remain legible over every hue.
        dc.DrawLine(new Pen(foreground, 1.5), At(0, Radius+10), At(0, Radius+15));
        double angle = Angle(DisplayValue);
        dc.DrawLine(new Pen(foreground, 2.5), At(angle, Radius-29), At(angle, Radius-14));
        dc.DrawEllipse(background, new Pen(foreground, 2), At(angle, Radius), 6, 6);
        if (IsKeyboardFocused) dc.DrawEllipse(null, new Pen(foreground, 1) { DashStyle=DashStyles.Dot }, Center, Radius-11, Radius-11);
        dc.Pop();
    }
    protected override void OnValueChanged(double oldValue, double newValue)
    { if (_editing) CancelEdit(); InvalidateVisual(); base.OnValueChanged(oldValue, newValue); }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); InvalidateVisual(); }
    internal bool BeginDrag(Point point)
    {
        if (!IsEnabled || !double.IsFinite(point.X) || !double.IsFinite(point.Y) || Math.Abs((point-Center).Length-Radius)>19) return false;
        CancelEdit(); _origin=Value; _preview=Value; _editing=true; DragTo(point); return true;
    }
    internal void DragTo(Point point)
    {
        if (!_editing || !double.IsFinite(point.X) || !double.IsFinite(point.Y)) return;
        var v=point-Center; if (v.Length<12) return;
        double angle = Math.Atan2(v.X,-v.Y)*180/Math.PI;
        // Clamp the bottom gap of the partial dials to the nearest endpoint.
        angle=Math.Clamp(angle,-Sweep/2,Sweep/2);
        _preview=Math.Round(Minimum+(angle+Sweep/2)/Sweep*(Maximum-Minimum));
        InvalidateVisual(); PreviewChanged?.Invoke();
    }
    internal void EndDrag(Point point)
    {
        if (!_editing) return;
        DragTo(point); double next=_preview; _editing=false;
        SetCurrentValue(ValueProperty,next); InvalidateVisual(); PreviewChanged?.Invoke();
    }
    internal void CancelEdit()
    {
        if (!_editing) return;
        _editing=false; InvalidateVisual(); PreviewChanged?.Invoke();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e); if (!IsEnabled) return; Focus();
        if (e.ClickCount==2) { CancelEdit(); SetCurrentValue(ValueProperty,0d); e.Handled=true; return; }
        if (BeginDrag(e.GetPosition(this))) { if (!CaptureMouse()) CancelEdit(); e.Handled=true; }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    { base.OnMouseMove(e); if (IsMouseCaptured && e.LeftButton==MouseButtonState.Pressed) { DragTo(e.GetPosition(this)); e.Handled=true; } }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    { base.OnMouseLeftButtonUp(e); if (IsMouseCaptured) { EndDrag(e.GetPosition(this)); ReleaseMouseCapture(); e.Handled=true; } }
    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); CancelEdit(); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e); if (!IsEnabled) return;
        if (e.Key==Key.Escape && _editing) { CancelEdit(); e.Handled=true; return; }
        if (_editing) return;
        if (e.Key==Key.Home) { SetCurrentValue(ValueProperty,0d); e.Handled=true; }
        else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            double step=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?10:1;
            SetCurrentValue(ValueProperty,Math.Clamp(Value+(e.Key is Key.Right or Key.Up ? step : -step),Minimum,Maximum)); e.Handled=true;
        }
    }
}
