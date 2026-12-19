using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Pulsewall.Core;

namespace Pulsewall.Render;

/// <summary>
/// Pulsewall's own animated background: a flat base with three large, very soft glows in the
/// palette colours that drift slowly and swell a little with the bass. Each glow is rendered once
/// into a cached texture and then only moved, at a low frame rate, so it stays cheap.
/// </summary>
public sealed class Backdrop : Grid
{
    // Relative size, drift amplitude (share of the screen) and periods (seconds at motion 1) per glow.
    static readonly (double Size, double Ax, double Ay, double Px, double Py, double Cx, double Cy)[] Glows =
    [
        (1.15, 0.16, 0.10, 74, 53, 0.22, 0.30),
        (1.00, 0.14, 0.12, 97, 61, 0.80, 0.70),
        (0.75, 0.20, 0.08, 121, 83, 0.55, 0.15),
    ];

    readonly Canvas _canvas = new() { ClipToBounds = true };
    readonly Rectangle _vignette = new() { IsHitTestVisible = false };
    readonly List<(Ellipse Shape, TranslateTransform Move, ScaleTransform Scale)> _glows = [];
    readonly List<AnimationClock> _clocks = [];
    Color _from = Colors.OrangeRed, _to = Colors.Orange;
    AppTheme _theme = AppTheme.Dark;
    double _motion = 1, _pulse;
    bool _running = true;

    public Backdrop()
    {
        IsHitTestVisible = false;
        Children.Add(_canvas);
        Children.Add(_vignette);
        foreach (var _ in Glows)
        {
            var move = new TranslateTransform();
            var scale = new ScaleTransform(1, 1);
            var shape = new Ellipse
            {
                RenderTransform = new TransformGroup { Children = { scale, move } },
                // Rendered once as a texture; moving it is then nearly free.
                CacheMode = new BitmapCache { RenderAtScale = 0.5 },
            };
            _canvas.Children.Add(shape);
            _glows.Add((shape, move, scale));
        }
        SizeChanged += (_, _) => Rebuild();
    }

    public void Apply(Color from, Color to, AppTheme theme, double motion)
    {
        if (from == _from && to == _to && theme == _theme && Math.Abs(motion - _motion) < 0.001) return;
        _from = from;
        _to = to;
        _theme = theme;
        _motion = motion;
        Rebuild();
    }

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

    /// <summary>Bass level 0..1 from the analyzer; the glows breathe with it.</summary>
    public void Pulse(double level)
    {
        // Rise fast, fall slowly, and keep it subtle.
        _pulse = level > _pulse ? _pulse + (level - _pulse) * 0.5 : _pulse * 0.92;
        double s = 1 + _pulse * 0.08;
        foreach (var g in _glows)
        {
            g.Scale.ScaleX = s;
            g.Scale.ScaleY = s;
        }
    }

    void Rebuild()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        bool dark = _theme == AppTheme.Dark;
        var top = dark ? Color.FromRgb(0x0B, 0x0B, 0x10) : Color.FromRgb(0xF4, 0xF2, 0xED);
        var bottom = dark ? Color.FromRgb(0x06, 0x06, 0x09) : Color.FromRgb(0xE8, 0xE5, 0xDE);
        Background = Frozen(new LinearGradientBrush(top, bottom, 90));

        // Edges a touch darker (or warmer on light) to frame the screen.
        var edge = dark ? Color.FromArgb(0x99, 0, 0, 0) : Color.FromArgb(0x1A, 0x40, 0x30, 0x20);
        _vignette.Fill = Frozen(new RadialGradientBrush(
            new GradientStopCollection { new(Color.FromArgb(0, edge.R, edge.G, edge.B), 0.55), new(edge, 1.0) })
        { RadiusX = 0.75, RadiusY = 0.75 });

        foreach (var c in _clocks) c.Controller?.Stop();
        _clocks.Clear();

        var mid = Blend(_from, _to);
        Color[] colors = [_from, _to, mid];
        byte[] alpha = dark ? [0x48, 0x3C, 0x24] : [0x5C, 0x50, 0x34];
        for (int i = 0; i < _glows.Count; i++)
        {
            var (size, ax, ay, px, py, cx, cy) = Glows[i];
            var (shape, move, scale) = _glows[i];
            double d = h * size;
            shape.Width = shape.Height = d;
            var core = Color.FromArgb(alpha[i], colors[i].R, colors[i].G, colors[i].B);
            shape.Fill = Frozen(new RadialGradientBrush(new GradientStopCollection
            {
                new(core, 0),
                new(Color.FromArgb((byte)(alpha[i] / 3), core.R, core.G, core.B), 0.45),
                new(Color.FromArgb(0, core.R, core.G, core.B), 1),
            }));
            Canvas.SetLeft(shape, w * cx - d / 2);
            Canvas.SetTop(shape, h * cy - d / 2);
            scale.CenterX = scale.CenterY = d / 2;

            move.BeginAnimation(TranslateTransform.XProperty, null);
            move.BeginAnimation(TranslateTransform.YProperty, null);
            move.X = move.Y = 0;
            if (_motion > 0.01)
            {
                Drift(move, TranslateTransform.XProperty, w * ax, px / _motion, i * 0.37);
                Drift(move, TranslateTransform.YProperty, h * ay, py / _motion, i * 0.61);
            }
        }
    }

    void Drift(TranslateTransform target, DependencyProperty prop, double amplitude, double period, double phase)
    {
        var anim = new DoubleAnimation(-amplitude, amplitude, TimeSpan.FromSeconds(period / 2))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            // Start part-way through so the glows don't move in lockstep.
            BeginTime = TimeSpan.FromSeconds(-period * phase),
        };
        // The drift is slow, so 24 fps looks smooth and costs far less than 60.
        Timeline.SetDesiredFrameRate(anim, 24);
        var clock = anim.CreateClock();
        target.ApplyAnimationClock(prop, clock);
        if (!_running) clock.Controller?.Pause();
        _clocks.Add(clock);
    }

    static Color Blend(Color a, Color b) =>
        Color.FromRgb((byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2));

    static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
