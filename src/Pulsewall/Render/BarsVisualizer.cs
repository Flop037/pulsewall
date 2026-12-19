using System.Windows;
using System.Windows.Media;

namespace Pulsewall.Render;

/// <summary>Bottom-anchored bars with a soft fade and floating peak caps.</summary>
public sealed class BarsVisualizer : FrameworkElement
{
    float[] _levels = [];
    float[] _peaks = [];
    Color _color = Color.FromRgb(0xFF, 0x6B, 0x35);
    Brush? _barBrush, _peakBrush;

    public Color BarColor
    {
        get => _color;
        set
        {
            if (_color == value) return;
            _color = value;
            _barBrush = _peakBrush = null;
            InvalidateVisual();
        }
    }

    public void SetFrame(float[] levels, float[] peaks)
    {
        _levels = levels;
        _peaks = peaks;
        InvalidateVisual();
    }

    void EnsureBrushes()
    {
        if (_barBrush != null) return;
        var bar = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        bar.GradientStops.Add(new GradientStop(_color, 0));
        bar.GradientStops.Add(new GradientStop(Color.FromArgb(0x55, _color.R, _color.G, _color.B), 1));
        bar.Freeze();
        var peak = new SolidColorBrush(Color.FromArgb(0xE6, _color.R, _color.G, _color.B));
        peak.Freeze();
        _barBrush = bar;
        _peakBrush = peak;
    }

    protected override void OnRender(DrawingContext dc)
    {
        int n = _levels.Length;
        double w = ActualWidth, h = ActualHeight;
        if (n == 0 || w <= 0 || h <= 0) return;
        EnsureBrushes();

        double side = w * 0.04;
        double slot = (w - 2 * side) / n;
        double barW = Math.Max(1, slot * 0.68);
        double radius = Math.Min(barW / 2, 4);
        const double capH = 3, capGap = 4;

        for (int i = 0; i < n; i++)
        {
            double x = side + i * slot + (slot - barW) / 2;
            double bh = Math.Max(_levels[i] * (h - capH - capGap), 0);
            if (bh >= 1)
                dc.DrawRoundedRectangle(_barBrush, null, new Rect(x, h - bh, barW, bh), radius, radius);

            if (i < _peaks.Length && _peaks[i] > 0.01f)
            {
                double py = h - _peaks[i] * (h - capH - capGap) - capGap - capH;
                dc.DrawRectangle(_peakBrush, null, new Rect(x, Math.Max(0, py), barW, capH));
            }
        }
    }
}
