using System.Windows;
using System.Windows.Media;
using Pulsewall.Core;

namespace Pulsewall.Render;

/// <summary>
/// Draws the current frame in one of three styles:
///  Bars – bottom-anchored bars with floating peak caps;
///  Ring – spokes around a circle, mirrored left/right, bass at the top;
///  Wave – a smooth filled curve through the band levels.
/// The window sizes and places this element per style (a strip for Bars/Wave, a square for Ring),
/// so WPF only redraws that region each frame.
/// </summary>
public sealed class VisualizerView : FrameworkElement
{
    float[] _levels = [];
    float[] _peaks = [];
    Color _color = Color.FromRgb(0xFF, 0x6B, 0x35);
    VisualizerStyle _style = VisualizerStyle.Bars;
    Brush? _fadeBrush, _solidBrush, _waveFill;
    Pen? _wavePen, _spokePen, _basePen;

    public VisualizerView()
    {
        IsHitTestVisible = false;
    }

    public VisualizerStyle Mode
    {
        get => _style;
        set { if (_style != value) { _style = value; InvalidateVisual(); } }
    }

    public Color BarColor
    {
        get => _color;
        set
        {
            if (_color == value) return;
            _color = value;
            _fadeBrush = _solidBrush = _waveFill = null;
            _wavePen = _spokePen = _basePen = null;
            InvalidateVisual();
        }
    }

    public void SetFrame(float[] levels, float[] peaks)
    {
        _levels = levels;
        _peaks = peaks;
        InvalidateVisual();
    }

    Color WithAlpha(byte a) => Color.FromArgb(a, _color.R, _color.G, _color.B);

    void EnsureBrushes()
    {
        if (_fadeBrush != null) return;
        var fade = new LinearGradientBrush(_color, WithAlpha(0x55), new Point(0, 0), new Point(0, 1));
        fade.Freeze();
        var solid = new SolidColorBrush(WithAlpha(0xE6));
        solid.Freeze();
        var waveFill = new LinearGradientBrush(WithAlpha(0xB0), WithAlpha(0x10), new Point(0, 0), new Point(0, 1));
        waveFill.Freeze();
        var pen = new Pen(new SolidColorBrush(_color), 2.5) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        _fadeBrush = fade;
        _solidBrush = solid;
        _waveFill = waveFill;
        _wavePen = pen;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_levels.Length == 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
        EnsureBrushes();
        switch (_style)
        {
            case VisualizerStyle.Ring: RenderRing(dc); break;
            case VisualizerStyle.Wave: RenderWave(dc); break;
            default: RenderBars(dc); break;
        }
    }

    void RenderBars(DrawingContext dc)
    {
        int n = _levels.Length;
        double w = ActualWidth, h = ActualHeight;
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
                dc.DrawRoundedRectangle(_fadeBrush, null, new Rect(x, h - bh, barW, bh), radius, radius);

            if (i < _peaks.Length && _peaks[i] > 0.01f)
            {
                double py = h - _peaks[i] * (h - capH - capGap) - capGap - capH;
                dc.DrawRectangle(_solidBrush, null, new Rect(x, Math.Max(0, py), barW, capH));
            }
        }
    }

    void RenderRing(DrawingContext dc)
    {
        int n = _levels.Length;
        double size = Math.Min(ActualWidth, ActualHeight);
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double outer = size / 2;
        double inner = outer * 0.52;
        double reach = outer - inner - 2;
        // Spoke width: a share of the inner circumference per spoke (2n spokes in total).
        double thickness = Math.Clamp(Math.PI * 2 * inner / (2 * n) * 0.55, 1.5, 10);
        if (_spokePen == null || Math.Abs(_spokePen.Thickness - thickness) > 0.01)
        {
            _spokePen = new Pen(_solidBrush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            _spokePen.Freeze();
            _basePen = new Pen(new SolidColorBrush(WithAlpha(0x40)), 1.5);
            _basePen.Freeze();
        }
        var pen = _spokePen;

        // Faint base circle so the ring reads as a shape even when quiet.
        dc.DrawEllipse(null, _basePen, c, inner - thickness, inner - thickness);

        for (int k = 0; k < n; k++)
        {
            double len = Math.Max(_levels[k] * reach, 0.5);
            double t = (k + 0.5) / n * Math.PI; // 0..π from the top down each side
            for (int sideSign = -1; sideSign <= 1; sideSign += 2)
            {
                double angle = -Math.PI / 2 + sideSign * t;
                double cos = Math.Cos(angle), sin = Math.Sin(angle);
                dc.DrawLine(pen,
                    new Point(c.X + cos * inner, c.Y + sin * inner),
                    new Point(c.X + cos * (inner + len), c.Y + sin * (inner + len)));
            }
        }
    }

    void RenderWave(DrawingContext dc)
    {
        int n = _levels.Length;
        double w = ActualWidth, h = ActualHeight;
        double side = w * 0.04;
        double slot = (w - 2 * side) / Math.Max(1, n - 1);
        double usable = h * 0.92;

        var pts = new Point[n];
        for (int i = 0; i < n; i++)
            pts[i] = new Point(side + i * slot, h - 2 - _levels[i] * usable);

        var fill = new StreamGeometry();
        using (var g = fill.Open())
        {
            g.BeginFigure(new Point(side, h), true, true);
            g.LineTo(pts[0], false, false);
            AddSmoothCurve(g, pts);
            g.LineTo(new Point(pts[^1].X, h), false, false);
        }
        fill.Freeze();

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(pts[0], false, false);
            AddSmoothCurve(g, pts);
        }
        line.Freeze();

        dc.DrawGeometry(_waveFill, null, fill);
        dc.DrawGeometry(null, _wavePen, line);
    }

    /// <summary>Catmull-Rom spline through the points, as cubic Béziers.</summary>
    static void AddSmoothCurve(StreamGeometryContext g, Point[] p)
    {
        for (int i = 0; i < p.Length - 1; i++)
        {
            Point p0 = p[Math.Max(i - 1, 0)], p1 = p[i], p2 = p[i + 1], p3 = p[Math.Min(i + 2, p.Length - 1)];
            var c1 = new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6);
            var c2 = new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6);
            g.BezierTo(c1, c2, p2, true, true);
        }
    }
}
