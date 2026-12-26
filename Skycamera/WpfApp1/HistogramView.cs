#nullable enable
using System.Windows;
using System.Windows.Media;

namespace WpfApp1;

public sealed class HistogramView : FrameworkElement
{
    private int[][]? _values;
    internal int[][]? Values { get => _values; set { _values = value; InvalidateVisual(); } }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(210, 16, 22, 28)), null, new Rect(RenderSize), 7, 7);
        double w = Math.Max(1, ActualWidth - 16), h = Math.Max(1, ActualHeight - 16);
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), 1);
        for (int i = 1; i < 4; i++) dc.DrawLine(grid, new Point(8 + w * i / 4, 8), new Point(8 + w * i / 4, 8 + h));
        if (_values == null) return;
        int max = Math.Max(1, _values.SelectMany(x => x).Max());
        Color[] colors = { Colors.White, Colors.Salmon, Colors.LightGreen, Colors.DeepSkyBlue };
        for (int c = 3; c >= 0; c--) {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open()) {
                path.BeginFigure(new Point(8, 8 + h), false, false);
                for (int i = 0; i < 256; i++) path.LineTo(new Point(8 + w * i / 255, 8 + h * (1 - (double)_values[c][i] / max)), true, false);
            }
            geometry.Freeze(); dc.DrawGeometry(null, new Pen(new SolidColorBrush(colors[c]), c == 0 ? 1.4 : .85), geometry);
        }
    }
}
