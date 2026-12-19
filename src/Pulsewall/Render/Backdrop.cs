using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Pulsewall.Core;

namespace Pulsewall.Render;

/// <summary>
/// Pulsewall's own animated background, in several calm styles on a flat dark (or light) base:
///  Glow – three large, very soft glows in the palette colours drifting slowly;
///  Aurora – wide soft bands of light swaying near the top;
///  Gradient – a slow wash between the palette colours;
///  Dust – fine specks rising slowly;
///  Solid – just the base, no motion.
/// Shapes are rendered once into cached textures and then only moved at a low frame rate, so it stays cheap.
/// </summary>
public sealed class Backdrop : Grid
{
    readonly Canvas _canvas = new() { ClipToBounds = true };
    readonly Rectangle _vignette = new() { IsHitTestVisible = false };
    readonly List<ScaleTransform> _breathers = [];
    readonly List<AnimationClock> _clocks = [];
    Color[] _colors = [Colors.OrangeRed, Colors.Orange];
    Color _from => _colors[0];
    Color _to => _colors[^1];
    AppTheme _theme = AppTheme.Dark;
    BackdropStyle _style = BackdropStyle.Glow;
    double _motion = 1, _pulse;
    bool _running = true, _built;

    public Backdrop()
    {
        IsHitTestVisible = false;
        Children.Add(_canvas);
        Children.Add(_vignette);
        SizeChanged += (_, _) => Rebuild();
    }

    public void Apply(Color[] colors, AppTheme theme, double motion, BackdropStyle style = BackdropStyle.Glow)
    {
        if (_built && colors.SequenceEqual(_colors) && theme == _theme && style == _style && Math.Abs(motion - _motion) < 0.001) return;
        _colors = colors.Length > 0 ? colors : [Colors.OrangeRed];
        _theme = theme;
        _motion = motion;
        _style = style;
        Rebuild();
    }

    /// <summary>Colour at t (0..1) along the palette.</summary>
    Color At(double t) => Palettes.Sample(_colors, t);

    /// <summary>Stops the drift while nothing can see it (paused, or a full-screen app covers it).</summary>
    public void SetRunning(bool running)
    {
        if (_running == running) return;
        _running = running;
        foreach (var c in _clocks)
        {
            if (running) c.Controller?.Resume();
            else c.Controller?.Pause();
        }
    }

    /// <summary>Bass level 0..1 from the analyzer; the backdrop breathes with it.</summary>
    public void Pulse(double level)
    {
        // Rise fast, fall slowly, and keep it subtle.
        _pulse = level > _pulse ? _pulse + (level - _pulse) * 0.5 : _pulse * 0.92;
        double s = 1 + _pulse * 0.08;
        foreach (var b in _breathers) b.ScaleX = b.ScaleY = s;
        if (_style is BackdropStyle.Dust or BackdropStyle.Gradient) _canvas.Opacity = 0.8 + 0.2 * _pulse;
    }

    bool Dark => _theme == AppTheme.Dark;

    void Rebuild()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        _built = true;

        var top = Dark ? Color.FromRgb(0x0B, 0x0B, 0x10) : Color.FromRgb(0xF4, 0xF2, 0xED);
        var bottom = Dark ? Color.FromRgb(0x06, 0x06, 0x09) : Color.FromRgb(0xE8, 0xE5, 0xDE);
        Background = Frozen(new LinearGradientBrush(top, bottom, 90));

        // Edges a touch darker (or warmer on light) to frame the screen. Fade from the same colour at
        // zero alpha: WPF's "Transparent" is transparent white and would leave a grey haze.
        var edge = Dark ? Color.FromArgb(0x99, 0, 0, 0) : Color.FromArgb(0x1A, 0x40, 0x30, 0x20);
        _vignette.Fill = Frozen(new RadialGradientBrush(
            new GradientStopCollection { new(Color.FromArgb(0, edge.R, edge.G, edge.B), 0.55), new(edge, 1.0) })
        { RadiusX = 0.75, RadiusY = 0.75 });

        foreach (var c in _clocks) c.Controller?.Stop();
        _clocks.Clear();
        _breathers.Clear();
        _canvas.Children.Clear();
        _canvas.Opacity = 1;

        switch (_style)
        {
            case BackdropStyle.Aurora: BuildAurora(w, h); break;
            case BackdropStyle.Gradient: BuildGradient(w, h); break;
            case BackdropStyle.Dust: BuildDust(w, h); break;
            case BackdropStyle.Solid: break;
            default: BuildGlow(w, h); break;
        }
    }

    // ---------------- Glow ----------------

    // Relative size, drift amplitude (share of the screen) and periods (seconds at motion 1) per glow.
    static readonly (double Size, double Ax, double Ay, double Px, double Py, double Cx, double Cy)[] Glows =
    [
        (1.15, 0.16, 0.10, 74, 53, 0.22, 0.30),
        (1.00, 0.14, 0.12, 97, 61, 0.80, 0.70),
        (0.75, 0.20, 0.08, 121, 83, 0.55, 0.15),
    ];

    void BuildGlow(double w, double h)
    {
        Color[] colors = [At(0), At(1), At(0.5)];
        byte[] alpha = Dark ? [0x48, 0x3C, 0x24] : [0x5C, 0x50, 0x34];
        for (int i = 0; i < Glows.Length; i++)
        {
            var (size, ax, ay, px, py, cx, cy) = Glows[i];
            double d = h * size;
            var move = AddSoftShape(d, d, colors[i], alpha[i], w * cx - d / 2, h * cy - d / 2);
            Drift(move, TranslateTransform.XProperty, w * ax, px, i * 0.37);
            Drift(move, TranslateTransform.YProperty, h * ay, py, i * 0.61);
        }
        AddFaintPatches(w, h, colors);
    }

    // Small, dim patches spread over the rest of the screen so the colour isn't only in the main spots.
    static readonly (double Cx, double Cy, double Size, double Period)[] Patches =
    [
        (0.92, 0.12, 0.55, 88), (0.06, 0.85, 0.60, 103), (0.42, 0.62, 0.50, 131),
        (0.70, 0.40, 0.45, 77), (0.18, 0.55, 0.40, 117), (0.95, 0.90, 0.50, 95),
    ];

    void AddFaintPatches(double w, double h, Color[] colors)
    {
        byte alpha = (byte)(Dark ? 0x1C : 0x26);
        for (int i = 0; i < Patches.Length; i++)
        {
            var (cx, cy, size, period) = Patches[i];
            double d = h * size;
            var move = AddSoftShape(d, d, _colors[i % _colors.Length], alpha, w * cx - d / 2, h * cy - d / 2);
            Drift(move, TranslateTransform.XProperty, w * 0.06, period, i * 0.29);
            Drift(move, TranslateTransform.YProperty, h * 0.05, period * 0.8, i * 0.47);
        }
    }

    // ---------------- Aurora ----------------

    void BuildAurora(double w, double h)
    {
        Color[] colors = [At(0), At(0.5), At(1)];
        byte[] alpha = Dark ? [0x50, 0x40, 0x48] : [0x60, 0x50, 0x58];
        (double Y, double Height, double Period)[] bands = [(0.10, 0.30, 67), (0.22, 0.26, 89), (0.04, 0.22, 113)];
        for (int i = 0; i < bands.Length; i++)
        {
            var (y, bh, period) = bands[i];
            double ew = w * 1.7, eh = h * bh;
            var move = AddSoftShape(ew, eh, colors[i], alpha[i], (w - ew) / 2, h * y, angle: (i - 1) * 6);
            Drift(move, TranslateTransform.XProperty, w * 0.22, period, i * 0.3);
            Drift(move, TranslateTransform.YProperty, h * 0.05, period * 0.7, i * 0.5);
        }
        AddFaintPatches(w, h, colors);
    }

    // ---------------- Gradient ----------------

    void BuildGradient(double w, double h)
    {
        byte a = (byte)(Dark ? 0x55 : 0x66);
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        // Through every colour and back again, with a darker breath in the middle.
        Color[] loop = _colors.Length == 1 ? [_from, _from] : [.. _colors, .. _colors.Reverse().Skip(1)];
        for (int i = 0; i < loop.Length; i++)
        {
            double offset = (double)i / (loop.Length - 1);
            bool middle = Math.Abs(offset - 0.5) < 0.12;
            brush.GradientStops.Add(new GradientStop(WithAlpha(loop[i], middle ? (byte)(a / 2) : a), offset));
        }
        // A sheet twice the screen, slid slowly back and forth so the colours wash across.
        var sheet = new Rectangle { Width = w * 2, Height = h * 2, Fill = Frozen(brush), CacheMode = new BitmapCache { RenderAtScale = 0.25 } };
        var move = new TranslateTransform();
        sheet.RenderTransform = move;
        Canvas.SetLeft(sheet, -w / 2);
        Canvas.SetTop(sheet, -h / 2);
        _canvas.Children.Add(sheet);
        Drift(move, TranslateTransform.XProperty, w * 0.45, 140, 0);
        Drift(move, TranslateTransform.YProperty, h * 0.45, 97, 0.4);
    }

    // ---------------- Dust ----------------

    void BuildDust(double w, double h)
    {
        // Two identical tiles stacked; sliding up by one tile height loops seamlessly.
        var rnd = new Random(7);
        var layer = new Canvas { Width = w, Height = h * 2, CacheMode = new BitmapCache() };
        int count = (int)Math.Clamp(w * h / 22000, 40, 140);
        for (int i = 0; i < count; i++)
        {
            double x = rnd.NextDouble() * w, y = rnd.NextDouble() * h, r = 0.6 + rnd.NextDouble() * 1.8;
            var c = At(rnd.NextDouble());
            byte a = (byte)((Dark ? 60 : 90) + rnd.NextDouble() * (Dark ? 140 : 120));
            var fill = Frozen(new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B)));
            for (int tile = 0; tile < 2; tile++)
            {
                var dot = new Ellipse { Width = r * 2, Height = r * 2, Fill = fill };
                Canvas.SetLeft(dot, x);
                Canvas.SetTop(dot, y + tile * h);
                layer.Children.Add(dot);
            }
        }
        var move = new TranslateTransform();
        layer.RenderTransform = move;
        _canvas.Children.Add(layer);
        if (_motion > 0.01)
        {
            var rise = new DoubleAnimation(0, -h, TimeSpan.FromSeconds(180 / _motion)) { RepeatBehavior = RepeatBehavior.Forever };
            Start(move, TranslateTransform.YProperty, rise);
        }
        // One faint glow so it isn't flat.
        AddSoftShape(h * 1.2, h * 1.2, At(0.5), (byte)(Dark ? 0x28 : 0x30), w * 0.5 - h * 0.6, h * 0.1);
    }

    // ---------------- Helpers ----------------

    /// <summary>Adds a soft radial-gradient ellipse (cached as a texture) and returns its move transform.</summary>
    TranslateTransform AddSoftShape(double ew, double eh, Color color, byte alpha, double left, double top, double angle = 0)
    {
        var core = WithAlpha(color, alpha);
        var shape = new Ellipse
        {
            Width = ew,
            Height = eh,
            Fill = Frozen(new RadialGradientBrush(new GradientStopCollection
            {
                new(core, 0),
                new(WithAlpha(color, (byte)(alpha / 3)), 0.45),
                new(WithAlpha(color, 0), 1),
            })),
            CacheMode = new BitmapCache { RenderAtScale = 0.5 },
        };
        var scale = new ScaleTransform(1, 1, ew / 2, eh / 2);
        var move = new TranslateTransform();
        var group = new TransformGroup();
        if (angle != 0) group.Children.Add(new RotateTransform(angle, ew / 2, eh / 2));
        group.Children.Add(scale);
        group.Children.Add(move);
        shape.RenderTransform = group;
        Canvas.SetLeft(shape, left);
        Canvas.SetTop(shape, top);
        _canvas.Children.Add(shape);
        _breathers.Add(scale);
        return move;
    }

    void Drift(TranslateTransform target, DependencyProperty prop, double amplitude, double period, double phase)
    {
        if (_motion <= 0.01) return;
        period /= _motion;
        var anim = new DoubleAnimation(-amplitude, amplitude, TimeSpan.FromSeconds(period / 2))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            // Start part-way through so the shapes don't move in lockstep.
            BeginTime = TimeSpan.FromSeconds(-period * phase),
        };
        Start(target, prop, anim);
    }

    void Start(Animatable target, DependencyProperty prop, AnimationTimeline anim)
    {
        // The motion is slow, so 24 fps looks smooth and costs far less than 60.
        Timeline.SetDesiredFrameRate(anim, 24);
        var clock = anim.CreateClock();
        target.ApplyAnimationClock(prop, clock);
        if (!_running) clock.Controller?.Pause();
        _clocks.Add(clock);
    }

    static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    static Color Blend(Color a, Color b) => Lerp(a, b, 0.5);

    static Color Lerp(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
