#nullable enable
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public sealed class ToneCurveEditor : FrameworkElement
{
    private CameraProfessional _settings = CameraProfessional.Default;
    private int _channel, _selected = -1, _originSelection;
    private Point _dragStart;
    private CameraCurvePoint _dragPoint;
    private string? _hint;
    private object? _scope;
    private bool _editing;
    private CameraProfessional _editOrigin = CameraProfessional.Default;
    internal event Action<CameraToneCurve>? CurveChanged;
    internal CameraToneCurve Curve => _channel switch { 1 => _settings.RedCurve, 2 => _settings.GreenCurve, 3 => _settings.BlueCurve, _ => _settings.MasterCurve };
    internal bool IsEditing => _editing;
    internal void Show(CameraProfessional settings, int channel, object? scope = null)
    {
        channel = Math.Clamp(channel, 0, 3);
        if (_editing)
        {
            // Account/status polling must not overwrite an uncommitted mouse
            // preview. A different account or settings snapshot cancels it.
            if (_editOrigin == settings && _channel == channel && ReferenceEquals(_scope, scope)) return;
            CancelEdit();
        }
        if (_settings == settings && _channel == channel && ReferenceEquals(_scope, scope)) return;
        if (_channel != channel || !ReferenceEquals(_scope, scope)) _selected = -1;
        _settings = settings; _channel = channel; _scope = scope;
        if (_selected >= Curve.Count) _selected = -1;
        _hint = null; InvalidateVisual();
    }
    public ToneCurveEditor()
    {
        Focusable = true; Cursor = Cursors.Cross; MinHeight = 220;
        IsEnabledChanged += (_, _) => { if (!IsEnabled) CancelEdit(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) CancelEdit(); };
    }
    private Rect Plot => new(32, 12, Math.Max(1, ActualWidth - 48), Math.Max(1, ActualHeight - 44));
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc); var r = Plot;
        var foreground = TryFindResource("TextFillColorPrimaryBrush") as Brush ?? Brushes.White;
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(55, 128, 128, 128)), 1);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(15, 128, 128, 128)), grid, r);
        for (int i = 1; i < 4; i++)
        {
            dc.DrawLine(grid, new(r.X + r.Width * i / 4, r.Y), new(r.X + r.Width * i / 4, r.Bottom));
            dc.DrawLine(grid, new(r.X, r.Y + r.Height * i / 4), new(r.Right, r.Y + r.Height * i / 4));
        }
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(80, 128, 128, 128)), 1) { DashStyle = DashStyles.Dash }, r.BottomLeft, r.TopRight);
        var curves = new[] { _settings.MasterCurve, _settings.RedCurve, _settings.GreenCurve, _settings.BlueCurve };
        Brush[] colors = { foreground, new SolidColorBrush(Color.FromRgb(235, 87, 91)), new SolidColorBrush(Color.FromRgb(62, 190, 111)), new SolidColorBrush(Color.FromRgb(65, 153, 245)) };
        foreach (int channel in Enumerable.Range(0, 4).Where(c => c != _channel).Append(_channel))
        {
            // Compute the coefficients once per curve, not for each of the
            // 257 rendered samples on every mouse packet.
            var segments = curves[channel].Segments();
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                for (int i = 0; i <= 256; i++)
                {
                    var p = new Point(r.X + r.Width * i / 256, r.Bottom - CameraToneCurve.Evaluate(i / 256f, segments) * r.Height);
                    if (i == 0) path.BeginFigure(p, false, false); else path.LineTo(p, true, false);
                }
            }
            dc.PushOpacity(channel == _channel ? 1 : .35); dc.DrawGeometry(null, new Pen(colors[channel], channel == _channel ? 2.5 : 1.2), geometry); dc.Pop();
        }
        var points = Curve.Points;
        for (int i = 0; i < points.Length; i++)
        {
            var p = new Point(r.X + r.Width * points[i].X / 1000, r.Bottom - r.Height * points[i].Y / 1000);
            dc.DrawEllipse(colors[_channel], new Pen(foreground, i == _selected ? 2 : 1), p, i == _selected ? 6 : 4.5, i == _selected ? 6 : 4.5);
        }
        void Label(string text, double x, double y) => dc.DrawText(new FormattedText(text, CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 11, foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip), new(x, y));
        Label("0", r.X - 16, r.Bottom - 8); Label("1", r.X - 16, r.Top - 7);
        Label("输入 · 暗部 → 亮部", r.X, r.Bottom + 8);
        Label(_hint ?? (_selected >= 0 ? $"{points[_selected].X / 10d:0.#}% → {points[_selected].Y / 10d:0.#}%" : $"{points.Length} / {CameraToneCurve.MaxPoints} 点"), Math.Max(r.X, r.Right - (_hint == null ? 116 : 310)), r.Bottom + 8);
    }
    internal void MoveSelected(int x, int y)
    {
        if (_selected < 0 || _selected >= Curve.Count) return;
        var next = Curve.Move(_selected, x, y);
        SetCurve(next);
    }
    private void SetCurve(CameraToneCurve next)
    {
        if (next == Curve) return;
        _settings = _channel switch { 1 => _settings with { RedCurve = next }, 2 => _settings with { GreenCurve = next }, 3 => _settings with { BlueCurve = next }, _ => _settings with { MasterCurve = next } };
        InvalidateVisual(); if (!_editing) CurveChanged?.Invoke(next);
    }
    internal bool BeginDrag(Point p)
    {
        if (!IsEnabled || !double.IsFinite(p.X) || !double.IsFinite(p.Y)) return false;
        var r = Plot; if (!r.Contains(p)) return false;
        CancelEdit(); _hint = null; var points = Curve.Points;
        double Distance(Point a, Point b) => (a - b).LengthSquared;
        Point Screen(double x, double y) => new(r.X + r.Width * x, r.Bottom - r.Height * y);
        int nearest = Enumerable.Range(0, points.Length).MinBy(i => Distance(p, Screen(points[i].X / 1000d, points[i].Y / 1000d)));
        _originSelection = _selected; _editOrigin = _settings;
        if (Distance(p, Screen(points[nearest].X / 1000d, points[nearest].Y / 1000d)) <= 100) _selected = nearest;
        else
        {
            // Project onto the rendered polyline, including steep sections. A
            // blank plot click only deselects; it must not teleport a knot.
            var segments = Curve.Segments(); Point best = default; double distance = double.MaxValue;
            var a = Screen(0, CameraToneCurve.Evaluate(0, segments));
            for (int i = 1; i <= 512; i++)
            {
                var b = Screen(i / 512d, CameraToneCurve.Evaluate(i / 512f, segments)); var v = b - a;
                var q = a + v * Math.Clamp(Vector.Multiply(p - a, v) / v.LengthSquared, 0, 1);
                double d = Distance(p, q); if (d < distance) { best = q; distance = d; } a = b;
            }
            if (distance > 64) { _selected = -1; InvalidateVisual(); return false; }
            int x = Math.Clamp((int)Math.Round((best.X - r.X) / r.Width * 1000), 1, 999);
            var next = Curve;
            try { next = Curve.Insert(x, (int)Math.Round(Curve.Evaluate(x / 1000f) * 1000), out nearest); }
            catch (InvalidOperationException) { _hint = "已达 32 点上限，选点后按 Del 删除"; InvalidateVisual(); return false; }
            _selected = nearest; _editing = true; SetCurve(next);
        }
        _editing = true; _dragStart = p; _dragPoint = Curve.Points[_selected]; InvalidateVisual(); return true;
    }
    internal void DragTo(Point p)
    {
        if (!_editing || !double.IsFinite(p.X) || !double.IsFinite(p.Y)) return;
        var r = Plot;
        MoveSelected((int)Math.Round(Math.Clamp(_dragPoint.X + (p.X - _dragStart.X) / r.Width * 1000, 0, 1000)),
            (int)Math.Round(Math.Clamp(_dragPoint.Y - (p.Y - _dragStart.Y) / r.Height * 1000, 0, 1000)));
    }
    internal void EndDrag(Point p)
    {
        if (!_editing) return;
        DragTo(p); var next = Curve;
        var original = _channel switch { 1 => _editOrigin.RedCurve, 2 => _editOrigin.GreenCurve, 3 => _editOrigin.BlueCurve, _ => _editOrigin.MasterCurve };
        _editing = false;
        if (next != original) CurveChanged?.Invoke(next);
    }
    internal void CancelEdit()
    {
        if (!_editing) return;
        _editing = false; _settings = _editOrigin; _selected = _originSelection; InvalidateVisual();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e); if (!IsEnabled) return;
        Focus();
        if (BeginDrag(e.GetPosition(this))) { if (!CaptureMouse()) CancelEdit(); e.Handled = true; }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    { base.OnMouseMove(e); if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) { DragTo(e.GetPosition(this)); e.Handled = true; } }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    { base.OnMouseLeftButtonUp(e); if (IsMouseCaptured) { EndDrag(e.GetPosition(this)); ReleaseMouseCapture(); e.Handled = true; } }
    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); CancelEdit(); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && _editing) { CancelEdit(); e.Handled = true; return; }
        if (_editing || !IsEnabled) return;
        if (e.Key is Key.PageUp or Key.PageDown)
        { _selected = Math.Clamp(_selected + (e.Key == Key.PageUp ? 1 : -1), 0, Curve.Count - 1); InvalidateVisual(); e.Handled = true; return; }
        if (_selected < 0 || _selected >= Curve.Count) return;
        if (e.Key == Key.Delete)
        {
            if (_selected > 0 && _selected < Curve.Count - 1)
            { var next = Curve.Remove(_selected); _selected = -1; SetCurve(next); }
            e.Handled = true; return;
        }
        var p = Curve.Points[_selected]; int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 50 : 10;
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        { MoveSelected(p.X + (e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0), p.Y + (e.Key == Key.Down ? -step : e.Key == Key.Up ? step : 0)); e.Handled = true; }
    }
}
