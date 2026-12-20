using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Pulsewall.Core;

namespace Pulsewall.Render;

/// <summary>
/// Draws the current frame. Three styles, each with its own shapes:
///  Bars â€“ rounded, square, LED blocks, thin lines or dots, optionally mirrored around the middle;
///  Ring â€“ spokes, dots or a smooth "bloom" outline around a circle, bass at the top;
///  Wave â€“ a filled curve, a line, or a mirrored ribbon.
/// Colours fade from the palette's first colour (bass) to its second (treble).
/// The window sizes and places this element per style, so WPF only redraws that region each frame.
/// </summary>
public sealed class VisualizerView : FrameworkElement
{
    float[] _levels = [];
    float[] _peaks = [];
    Look _look = new(VisualizerStyle.Bars, BarShape.Rounded, RingShape.Spokes, WaveShape.Filled,
        [Color.FromRgb(0xFF, 0x6B, 0x35), Color.FromRgb(0xFF, 0xC1, 0x5E)], 0.32, false, true, false);

    // Per-band brushes and pens, rebuilt only when the look or band count changes.
    Brush[] _fill = [], _solid = [];
    Pen[] _spoke = [];
    Brush? _waveStroke, _waveFill, _orbCore;
    Brush[] _orbLayers = [];
    Brush[] _ridgeFill = [];
    Pen? _orbEdge, _centrePen;
    // Mountains: slower-falling copies of the levels for the ridges behind.
    float[] _mid = [], _far = [];
    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    /// <summary>Seconds for the animated styles. The demo renderer swaps it for video time.</summary>
    public static Func<double> Now { get; set; } = () => Clock.Elapsed.TotalSeconds;
    Pen? _wavePen, _basePen;
    int _builtFor = -1;
    double _builtThickness = -1;

    /// <summary>Everything that decides how a frame looks.</summary>
    public readonly record struct Look(
        VisualizerStyle Style, BarShape Bars, RingShape Ring, WaveShape Wave,
        Color[] Colors, double Spacing, bool Mirror, bool Peaks, bool Glow)
    {
        public Color From => Colors[0];
        public Color To => Colors[^1];
        /// <summary>The colour at position t (0..1) along all the colours.</summary>
        public Color At(double t) => Palettes.Sample(Colors, t);

        public bool Equals(Look o) =>
            Style == o.Style && Bars == o.Bars && Ring == o.Ring && Wave == o.Wave && Colors.SequenceEqual(o.Colors)
            && Spacing == o.Spacing && Mirror == o.Mirror && Peaks == o.Peaks && Glow == o.Glow;

        public override int GetHashCode() => HashCode.Combine(Style, Bars, Ring, Wave, Colors.Length, Spacing, Mirror, Glow);
    }

    public VisualizerView()
    {
        IsHitTestVisible = false;
    }

    public VisualizerStyle Mode => _look.Style;

    public void Apply(Look look)
    {
        if (look == _look) return;
        _look = look;
        _builtFor = -1;
        Effect = look.Glow
            ? new DropShadowEffect { BlurRadius = 22, ShadowDepth = 0, Opacity = 0.85, Color = look.From, RenderingBias = RenderingBias.Performance }
            : null;
        InvalidateVisual();
    }

    /// <summary>Look built from saved settings.</summary>
    public static Look LookOf(AppSettings s) =>
        new(s.Style, s.BarShape, s.RingShape, s.WaveShape, Palettes.Parse(s.Colors), s.Spacing, s.Mirror, s.ShowPeaks, s.Glow);

    public void SetFrame(float[] levels, float[] peaks)
    {
        _levels = levels;
        _peaks = peaks;
        if (_look.Style == VisualizerStyle.Mountains)
        {
            if (_mid.Length != levels.Length) { _mid = new float[levels.Length]; _far = new float[levels.Length]; }
            for (int i = 0; i < levels.Length; i++)
            {
                _mid[i] = Math.Max(levels[i], _mid[i] * 0.975f);
                _far[i] = Math.Max(levels[i], _far[i] * 0.99f);
            }
        }
        InvalidateVisual();
    }

    static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    /// <summary>Colour of band <paramref name="i"/> of <paramref name="n"/> (bass â†’ treble).</summary>
    Color BandColor(int i, int n) => _look.At(n <= 1 ? 0 : (double)i / (n - 1));

    void EnsureBrushes(int n)
    {
        if (_builtFor == n) return;
        _builtFor = n;
        _builtThickness = -1;
        _fill = new Brush[n];
        _solid = new Brush[n];
        for (int i = 0; i < n; i++)
        {
            var c = BandColor(i, n);
            _fill[i] = Frozen(new LinearGradientBrush(c, WithAlpha(c, 0x50), new Point(0, 0), new Point(0, 1)));
            _solid[i] = Frozen(new SolidColorBrush(WithAlpha(c, 0xEE)));
        }
        _waveStroke = Frozen(Palettes.Horizontal(_look.Colors, 0xFF));
        _waveFill = Frozen(Palettes.Horizontal(_look.Colors, 0x80));
        _wavePen = Frozen(new Pen(_waveStroke, _look.Wave == WaveShape.Line ? 4 : 2.5) { LineJoin = PenLineJoin.Round });
        _basePen = Frozen(new Pen(new SolidColorBrush(WithAlpha(_look.From, 0x40)), 1.5));

        var mixed = _look.At(0.5);
        Brush Layer(Color inner, Color outer, byte a) => Frozen(new RadialGradientBrush(new GradientStopCollection
        {
            new(WithAlpha(inner, a), 0.0), new(WithAlpha(outer, (byte)(a * 0.7)), 0.75), new(WithAlpha(outer, (byte)(a * 0.25)), 1.0),
        }));
        _orbLayers = [Layer(_look.To, _look.From, 0x55), Layer(mixed, _look.To, 0x70), Layer(_look.From, mixed, 0x90)];
        _orbCore = Frozen(new RadialGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0xF0, 255, 255, 255), 0), new(WithAlpha(Lerp(_look.From, Colors.White, 0.5), 0x90), 0.4), new(WithAlpha(_look.From, 0), 1),
        }));
        _orbEdge = Frozen(new Pen(new SolidColorBrush(WithAlpha(_look.To, 0x70)), 1.5));
        _centrePen = Frozen(new Pen(new SolidColorBrush(WithAlpha(_look.From, 0x30)), 1));
        _ridgeFill =
        [
            Frozen(new LinearGradientBrush(WithAlpha(_look.To, 0x50), WithAlpha(_look.To, 0x05), 90)),
            Frozen(new LinearGradientBrush(WithAlpha(_look.At(0.5), 0x80), WithAlpha(_look.From, 0x10), 90)),
            Frozen(new LinearGradientBrush(WithAlpha(_look.From, 0xE0), WithAlpha(_look.From, 0x30), 90)),
        ];
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_levels.Length == 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
        EnsureBrushes(_levels.Length);
        switch (_look.Style)
        {
            case VisualizerStyle.Ring: RenderRing(dc); break;
            case VisualizerStyle.Wave: RenderWave(dc); break;
            case VisualizerStyle.Orb: RenderOrb(dc); break;
            case VisualizerStyle.Orbit: RenderOrbit(dc); break;
            case VisualizerStyle.Mountains: RenderMountains(dc); break;
            case VisualizerStyle.Strings: RenderStrings(dc); break;
            default: RenderBars(dc); break;
        }
    }

    // ---------------- Bars ----------------

    void RenderBars(DrawingContext dc)
    {
        int n = _levels.Length;
        double w = ActualWidth, h = ActualHeight;
        double side = w * 0.04;
        double slot = (w - 2 * side) / n;
        double barW = Math.Max(1, slot * (1 - _look.Spacing));
        const double capH = 3, capGap = 4;
        double usable = h - (_look.Peaks ? capH + capGap : 0);

        for (int k = 0; k < n; k++)
        {
            // Mirrored: bass in the middle, highs out at both edges (each band shown twice at half width).
            int band = _look.Mirror ? MirrorBand(k, n) : k;
            double x = side + k * slot + (slot - barW) / 2;
            double bh = Math.Max(_levels[band] * usable, 0);
            DrawBar(dc, band, n, x, barW, h, bh);

            if (_look.Peaks && band < _peaks.Length && _peaks[band] > 0.01f && _look.Bars is not (BarShape.Lines or BarShape.Dots))
            {
                double py = h - _peaks[band] * usable - capGap - capH;
                dc.DrawRectangle(_solid[band], null, new Rect(x, Math.Max(0, py), barW, capH));
            }
        }
    }

    static int MirrorBand(int k, int n)
    {
        int half = n / 2;
        int fromCentre = k < half ? half - 1 - k : k - half;
        return Math.Min(n - 1, fromCentre * 2);
    }

    void DrawBar(DrawingContext dc, int band, int n, double x, double barW, double h, double bh)
    {
        switch (_look.Bars)
        {
            case BarShape.Square:
                if (bh >= 1) dc.DrawRectangle(_solid[band], null, new Rect(x, h - bh, barW, bh));
                break;

            case BarShape.Blocks:
            {
                double seg = Math.Clamp(barW * 0.55, 3, 12), gap = Math.Max(2, seg * 0.45);
                int count = (int)(bh / (seg + gap));
                for (int j = 0; j < count; j++)
                    dc.DrawRectangle(_solid[band], null, new Rect(x, h - (j + 1) * (seg + gap) + gap, barW, seg));
                break;
            }

            case BarShape.Lines:
            {
                double lw = Math.Clamp(barW * 0.3, 1.5, 4);
                if (bh >= 1) dc.DrawRoundedRectangle(_fill[band], null, new Rect(x + (barW - lw) / 2, h - bh, lw, bh), lw / 2, lw / 2);
                break;
            }

            case BarShape.Dots:
            {
                double r = Math.Clamp(barW / 2, 1.5, 7), step = r * 2 + Math.Max(2, r * 0.8);
                int count = (int)(bh / step);
                for (int j = 0; j < count; j++)
                    dc.DrawEllipse(_solid[band], null, new Point(x + barW / 2, h - r - j * step), r, r);
                break;
            }

            default: // Rounded
            {
                double radius = Math.Min(barW / 2, 4);
                if (bh >= 1) dc.DrawRoundedRectangle(_fill[band], null, new Rect(x, h - bh, barW, bh), radius, radius);
                break;
            }
        }
    }

    // ---------------- Ring ----------------

    void RenderRing(DrawingContext dc)
    {
        int n = _levels.Length;
        double size = Math.Min(ActualWidth, ActualHeight);
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double outer = size / 2;
        double inner = outer * 0.52;
        double reach = outer - inner - 2;
        // Spoke width: a share of the inner circumference per spoke (2n spokes in total).
        double thickness = Math.Clamp(Math.PI * 2 * inner / (2 * n) * (1 - _look.Spacing) * 0.8, 1.5, 12);
        if (Math.Abs(_builtThickness - thickness) > 0.01)
        {
            _builtThickness = thickness;
            _spoke = new Pen[n];
            for (int i = 0; i < n; i++)
                _spoke[i] = Frozen(new Pen(_solid[i], thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        }

        // Faint base circle so the ring reads as a shape even when quiet.
        dc.DrawEllipse(null, _basePen, c, inner - thickness, inner - thickness);

        if (_look.Ring == RingShape.Bloom)
        {
            RenderBloom(dc, c, inner, reach);
            return;
        }

        for (int k = 0; k < n; k++)
        {
            double len = Math.Max(_levels[k] * reach, 0.5);
            double t = (k + 0.5) / n * Math.PI; // 0..Ï€ from the top down each side
            for (int sideSign = -1; sideSign <= 1; sideSign += 2)
            {
                double angle = -Math.PI / 2 + sideSign * t;
                double cos = Math.Cos(angle), sin = Math.Sin(angle);
                if (_look.Ring == RingShape.Dots)
                {
                    double r = thickness * 0.6 + _levels[k] * thickness * 0.5;
                    dc.DrawEllipse(_solid[k], null, new Point(c.X + cos * (inner + len), c.Y + sin * (inner + len)), r, r);
                }
                else
                {
                    dc.DrawLine(_spoke[k],
                        new Point(c.X + cos * inner, c.Y + sin * inner),
                        new Point(c.X + cos * (inner + len), c.Y + sin * (inner + len)));
                }
            }
        }
    }

    /// <summary>A smooth closed outline around the circle, pushed out by the levels.</summary>
    void RenderBloom(DrawingContext dc, Point c, double inner, double reach)
    {
        int n = _levels.Length;
        var pts = new Point[2 * n];
        for (int k = 0; k < n; k++)
        {
            double r = inner + 2 + _levels[k] * reach;
            double t = (k + 0.5) / n * Math.PI;
            // Right side goes down from the top, left side comes back up, so the outline is continuous.
            pts[k] = Polar(c, r, -Math.PI / 2 + t);
            pts[2 * n - 1 - k] = Polar(c, r, -Math.PI / 2 - t);
        }
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(pts[0], true, true);
            AddSmoothCurve(ctx, pts, closed: true);
        }
        g.Freeze();
        dc.DrawGeometry(_waveFill, _wavePen, g);
    }

    static Point Polar(Point c, double r, double angle) => new(c.X + Math.Cos(angle) * r, c.Y + Math.Sin(angle) * r);

    // ---------------- Wave ----------------

    void RenderWave(DrawingContext dc)
    {
        int n = _levels.Length;
        double w = ActualWidth, h = ActualHeight;
        double side = w * 0.04;
        double slot = (w - 2 * side) / Math.Max(1, n - 1);
        bool mirrored = _look.Wave == WaveShape.Mirrored, isLine = _look.Wave == WaveShape.Line;
        // Mirrored and Line sit across the middle; Filled rises from the bottom.
        double baseline = mirrored || isLine ? h / 2 : h - 2;
        double usable = mirrored || isLine ? h * 0.46 : h * 0.92;

        var top = new Point[n];
        for (int i = 0; i < n; i++)
        {
            // Line swings up and down around the centre, like an oscilloscope trace.
            double sign = isLine && i % 2 == 1 ? -1 : 1;
            top[i] = new Point(side + i * slot, baseline - sign * _levels[i] * usable);
        }

        if (mirrored)
        {
            var bottom = top.Select(p => new Point(p.X, 2 * baseline - p.Y)).Reverse().ToArray();
            var ribbon = new StreamGeometry();
            using (var g = ribbon.Open())
            {
                g.BeginFigure(top[0], true, true);
                AddSmoothCurve(g, top, closed: false);
                g.LineTo(bottom[0], true, true);
                AddSmoothCurve(g, bottom, closed: false);
            }
            ribbon.Freeze();
            dc.DrawGeometry(_waveFill, _wavePen, ribbon);
            return;
        }

        if (_look.Wave == WaveShape.Filled)
        {
            var fill = new StreamGeometry();
            using (var g = fill.Open())
            {
                g.BeginFigure(new Point(side, h), true, true);
                g.LineTo(top[0], false, false);
                AddSmoothCurve(g, top, closed: false);
                g.LineTo(new Point(top[^1].X, h), false, false);
            }
            fill.Freeze();
            dc.DrawGeometry(_waveFill, null, fill);
        }

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(top[0], false, false);
            AddSmoothCurve(g, top, closed: false);
        }
        line.Freeze();
        dc.DrawGeometry(null, _wavePen, line);
    }

    // ---------------- Orb ----------------

    double Average(double from, double to)
    {
        int n = _levels.Length, a = (int)(n * from), b = Math.Max(a + 1, (int)(n * to));
        double sum = 0;
        for (int i = a; i < b && i < n; i++) sum += _levels[i];
        return sum / (b - a);
    }

    /// <summary>
    /// A soft liquid blob: three translucent layers, each a smooth closed shape that bulges where its slice of
    /// the spectrum is loud and slowly turns, with a small bright core that brightens with the bass.
    /// </summary>
    // Orb state: a slow bass average to spot hits against, the hit envelope, the spin, and shockwave rings.
    double _orbBassAvg, _orbKick, _orbSwell, _orbSpin, _orbEnergy, _orbLastT;
    double _orbMids, _orbHighs;

    static void Ease(ref double value, double target, double dt, double up, double down) =>
        value += (target - value) * Math.Min(1, dt * (target > value ? up : down));
    readonly List<(double Born, double Strength)> _orbWaves = [];

    void RenderOrb(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight), max = size / 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double t = Now();
        double dt = Math.Clamp(t - _orbLastT, 0, 0.1);
        _orbLastT = t;

        double bass = Average(0, 0.1), mids = Average(0.1, 0.5), highs = Average(0.5, 1);
        double energy = bass * 0.5 + mids * 0.35 + highs * 0.15;

        // A hit is the bass jumping above its recent average: snap up at once, fall back quickly.
        double hit = Math.Max(0, bass - _orbBassAvg * 1.05);
        _orbBassAvg += (bass - _orbBassAvg) * Math.Min(1, dt * 3);
        double kickBefore = _orbKick;
        _orbKick = Math.Max(_orbKick * Math.Pow(0.02, dt), Math.Min(1, hit * 3.2));
        if (_orbKick > 0.35 && kickBefore < 0.25) _orbWaves.Add((t, _orbKick));
        // The swell rises with each hit and sinks back gently, like a heartbeat.
        _orbSwell = Math.Max(_orbKick, _orbSwell * Math.Pow(0.12, dt));
        // Loud passages turn a little faster, but always slowly: a drift, not a spin.
        _orbEnergy += (energy - _orbEnergy) * Math.Min(1, dt * 1.5);
        _orbSpin += dt * (0.04 + _orbEnergy * 0.22);

        // Shockwave rings for strong hits.
        _orbWaves.RemoveAll(w => t - w.Born > 0.9);
        foreach (var (born, strength) in _orbWaves)
        {
            double age = (t - born) / 0.9;
            double r = max * (0.35 + 0.6 * age);
            var pen = new Pen(new SolidColorBrush(WithAlpha(_look.At(age), (byte)(200 * strength * (1 - age)))), 2 + 4 * (1 - age));
            pen.Freeze();
            dc.DrawEllipse(null, pen, c, Math.Min(r, max - 1), Math.Min(r, max - 1));
        }

        double swell = 1 + _orbSwell * 0.24;
        // Smoothed bands: rise quickly, settle slowly, so the shape breathes instead of twitching.
        Ease(ref _orbMids, mids, dt, 6, 1.5);
        Ease(ref _orbHighs, highs, dt, 6, 1.5);
        const int pts = 48;
        for (int layer = 0; layer < 3; layer++)
        {
            double baseR = max * (0.44 - layer * 0.1) * swell + max * 0.12 * Math.Pow(_orbEnergy, 0.8);
            // A round body with two soft lobes (2 and 3 per turn). The music sets how deep they are; their
            // angle only drifts, so nothing jumps around the outline.
            double drift = _orbSpin * (layer % 2 == 0 ? 1 : -0.7) + layer * 1.3;
            double a2 = max * (0.015 + 0.07 * _orbMids);
            double a3 = max * (0.01 + 0.05 * _orbSwell + 0.03 * _orbHighs);
            double breathe = Math.Sin(t * 0.6 + layer * 2.1) * max * 0.012;
            var points = new Point[pts];
            for (int k = 0; k < pts; k++)
            {
                double th = k * 2 * Math.PI / pts;
                double r = baseR + breathe
                    + a2 * Math.Sin(2 * th + drift + Math.Sin(t * 0.23 + layer) * 0.6)
                    + a3 * Math.Sin(3 * th - drift * 0.8 + layer * 2.0);
                points[k] = Polar(c, Math.Min(r, max - 2), th);
            }
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(points[0], true, true);
                AddSmoothCurve(ctx, points, closed: true);
            }
            g.Freeze();
            dc.PushOpacity(0.75 + 0.25 * Math.Min(1, _orbEnergy * 2 + _orbKick));
            dc.DrawGeometry(_orbLayers[layer], layer == 0 ? _orbEdge : null, g);
            dc.Pop();
        }

        // The core flashes on every hit.
        double core = max * (0.09 + 0.05 * bass + 0.12 * _orbKick);
        dc.PushOpacity(Math.Min(1, 0.45 + 0.3 * bass + 0.6 * _orbKick));
        dc.DrawEllipse(_orbCore, null, c, core, core);
        dc.Pop();
    }

    // ---------------- Orbit ----------------

    /// <summary>Concentric arcs, one per slice of the spectrum, that lengthen with their level and slowly rotate.</summary>
    void RenderOrbit(DrawingContext dc)
    {
        const int rings = 7;
        int n = _levels.Length;
        double size = Math.Min(ActualWidth, ActualHeight), max = size / 2 - 6;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double inner = max * 0.28, step = (max - inner) / rings;
        double t = Now();
        for (int j = 0; j < rings; j++)
        {
            double level = Average((double)j / rings, (double)(j + 1) / rings);
            double radius = inner + step * (j + 0.5);
            double sweep = 25 + level * 300;
            double start = (j % 2 == 0 ? 1 : -1) * t * (14 + j * 5) + j * 47;
            var color = BandColor(j * n / rings, n);
            var pen = new Pen(new SolidColorBrush(WithAlpha(color, (byte)(90 + 165 * level))),
                Math.Max(1.5, step * (1 - _look.Spacing) * (0.35 + 0.65 * level)))
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            dc.DrawEllipse(null, _basePen, c, radius, radius);
            dc.DrawGeometry(null, pen, Arc(c, radius, start, sweep));
        }
    }

    static StreamGeometry Arc(Point c, double r, double startDeg, double sweepDeg)
    {
        double a0 = startDeg * Math.PI / 180, a1 = (startDeg + sweepDeg) * Math.PI / 180;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(Polar(c, r, a0), false, false);
            ctx.ArcTo(Polar(c, r, a1), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, true);
        }
        g.Freeze();
        return g;
    }

    // ---------------- Mountains ----------------

    /// <summary>Three layered ridges: the live levels in front, slower-falling echoes behind.</summary>
    void RenderMountains(DrawingContext dc)
    {
        int n = _levels.Length;
        if (_mid.Length != n) return;
        double w = ActualWidth, h = ActualHeight, side = w * 0.02;
        double slot = (w - 2 * side) / Math.Max(1, n - 1);
        float[][] layers = [_far, _mid, _levels];
        double[] scale = [1.0, 0.93, 0.86];
        for (int l = 0; l < 3; l++)
        {
            var pts = new Point[n];
            for (int i = 0; i < n; i++) pts[i] = new Point(side + i * slot, h - layers[l][i] * h * scale[l]);
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(0, h), true, true);
                ctx.LineTo(new Point(0, pts[0].Y), false, false);
                ctx.LineTo(pts[0], false, false);
                AddSmoothCurve(ctx, pts, closed: false);
                ctx.LineTo(new Point(w, pts[^1].Y), false, false);
                ctx.LineTo(new Point(w, h), false, false);
            }
            g.Freeze();
            dc.DrawGeometry(_ridgeFill[l], null, g);
        }
    }

    // ---------------- Strings ----------------

    /// <summary>Thin lines growing up and down from a centre line, like a recorded waveform.</summary>
    void RenderStrings(DrawingContext dc)
    {
        int n = _levels.Length;
        double w = ActualWidth, h = ActualHeight, side = w * 0.04, mid = h / 2;
        double slot = (w - 2 * side) / n;
        double lw = Math.Clamp(slot * (1 - _look.Spacing), 1.5, 14);
        dc.DrawLine(_centrePen, new Point(side, mid), new Point(w - side, mid));
        for (int k = 0; k < n; k++)
        {
            int band = _look.Mirror ? MirrorBand(k, n) : k;
            double half = Math.Max(_levels[band] * (h / 2 - 2), lw / 2);
            double x = side + k * slot + (slot - lw) / 2;
            dc.DrawRoundedRectangle(_solid[band], null, new Rect(x, mid - half, lw, half * 2), lw / 2, lw / 2);
        }
    }

    /// <summary>Catmull-Rom spline through the points, as cubic BÃ©ziers (wrapping around when closed).</summary>
    static void AddSmoothCurve(StreamGeometryContext g, Point[] p, bool closed)
    {
        int n = p.Length;
        int segments = closed ? n : n - 1;
        Point At(int i) => closed ? p[((i % n) + n) % n] : p[Math.Clamp(i, 0, n - 1)];
        for (int i = 0; i < segments; i++)
        {
            Point p0 = At(i - 1), p1 = At(i), p2 = At(i + 1), p3 = At(i + 2);
            var c1 = new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6);
            var c2 = new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6);
            g.BezierTo(c1, c2, p2, true, true);
        }
    }
}
