using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Pulsewall.Settings;

/// <summary>
/// A colour picker: a saturation/brightness square, a hue strip and a row of quick swatches.
/// Raises <see cref="ColorChanged"/> while the user drags.
/// </summary>
public sealed class ColorPicker : StackPanel
{
    const double SquareW = 260, SquareH = 150, HueH = 14;

    static readonly string[] Swatches =
    [
        "#FF3B30", "#FF6B35", "#FF9F0A", "#F9C80E", "#B5E48C", "#3DDC97", "#00F5D4", "#00BBF9",
        "#2E86DE", "#5E5CE6", "#9B5DE5", "#F15BB5", "#FF5F6D", "#FFFFFF", "#A0A0A8", "#2B2B30",
    ];

    readonly Rectangle _hueFill = new() { Width = SquareW, Height = SquareH };
    readonly Ellipse _svThumb = new() { Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
    readonly Rectangle _hueThumb = new() { Width = 6, Height = HueH + 6, Stroke = Brushes.White, StrokeThickness = 2, RadiusX = 2, RadiusY = 2, IsHitTestVisible = false };
    readonly Canvas _square = new() { Width = SquareW, Height = SquareH, ClipToBounds = true, Cursor = Cursors.Cross };
    readonly Canvas _hue = new() { Width = SquareW, Height = HueH + 6, Cursor = Cursors.Hand };
    double _h, _s = 1, _v = 1;
    bool _silent;

    public event Action<Color>? ColorChanged;

    public ColorPicker()
    {
        Orientation = Orientation.Vertical;

        // Square: the hue, washed to white on the left and to black at the bottom.
        _square.Children.Add(_hueFill);
        _square.Children.Add(new Rectangle
        {
            Width = SquareW, Height = SquareH, IsHitTestVisible = false,
            Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0),
        });
        _square.Children.Add(new Rectangle
        {
            Width = SquareW, Height = SquareH, IsHitTestVisible = false,
            Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90),
        });
        _square.Children.Add(_svThumb);
        _square.Clip = new RectangleGeometry(new Rect(0, 0, SquareW, SquareH), 8, 8);
        Children.Add(_square);

        // Hue strip.
        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(FromHsv(i * 60, 1, 1), i / 6.0));
        var strip = new Rectangle { Width = SquareW, Height = HueH, RadiusX = 7, RadiusY = 7, Fill = rainbow };
        Canvas.SetTop(strip, 3);
        _hue.Children.Add(strip);
        _hue.Children.Add(_hueThumb);
        _hue.Margin = new Thickness(0, 12, 0, 12);
        Children.Add(_hue);

        // Quick swatches.
        var row = new WrapPanel { Width = SquareW + 20 };
        foreach (var hex in Swatches)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 7, 7),
                Background = new SolidColorBrush(c), Cursor = Cursors.Hand, ToolTip = hex,
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderThickness = new Thickness(1),
            };
            b.MouseLeftButtonDown += (_, _) => { Color = c; ColorChanged?.Invoke(c); };
            row.Children.Add(b);
        }
        Children.Add(row);

        Drag(_square, p =>
        {
            _s = Math.Clamp(p.X / SquareW, 0, 1);
            _v = 1 - Math.Clamp(p.Y / SquareH, 0, 1);
        });
        Drag(_hue, p => _h = Math.Clamp(p.X / SquareW, 0, 1) * 360);
        Update();
    }

    public Color Color
    {
        get => FromHsv(_h, _s, _v);
        set
        {
            _silent = true;
            (_h, _s, _v) = ToHsv(value, _h);
            Update();
            _silent = false;
        }
    }

    void Drag(FrameworkElement area, Action<Point> apply)
    {
        void Move(MouseEventArgs e)
        {
            apply(e.GetPosition(area));
            Update();
            if (!_silent) ColorChanged?.Invoke(Color);
        }
        area.MouseLeftButtonDown += (_, e) => { area.CaptureMouse(); Move(e); };
        area.MouseMove += (_, e) => { if (area.IsMouseCaptured) Move(e); };
        area.MouseLeftButtonUp += (_, _) => area.ReleaseMouseCapture();
    }

    void Update()
    {
        _hueFill.Fill = new SolidColorBrush(FromHsv(_h, 1, 1));
        Canvas.SetLeft(_svThumb, _s * SquareW - 7);
        Canvas.SetTop(_svThumb, (1 - _v) * SquareH - 7);
        Canvas.SetLeft(_hueThumb, _h / 360 * SquareW - 3);
    }

    public static Color FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = (int)(h / 60) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    /// <summary>To hue/saturation/value; greys keep the previous hue so the strip doesn't jump.</summary>
    public static (double H, double S, double V) ToHsv(Color c, double fallbackHue = 0)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = fallbackHue;
        if (d > 0)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }
        return (h, max == 0 ? 0 : d / max, max);
    }
}
