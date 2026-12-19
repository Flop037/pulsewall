using System.Windows;
using System.Windows.Media;

namespace Pulsewall.Render;

/// <summary>Helpers for drawing with a list of 1–5 colours.</summary>
public static class Palettes
{
    public static Color[] Parse(IReadOnlyList<string> hex)
    {
        var colors = hex.Select(h => (Color)ColorConverter.ConvertFromString(h)).ToArray();
        return colors.Length > 0 ? colors : [Colors.OrangeRed];
    }

    /// <summary>The colour at t (0..1), blending evenly between neighbouring colours.</summary>
    public static Color Sample(Color[] colors, double t)
    {
        if (colors.Length == 1) return colors[0];
        double x = Math.Clamp(t, 0, 1) * (colors.Length - 1);
        int i = Math.Min((int)x, colors.Length - 2);
        return Lerp(colors[i], colors[i + 1], x - i);
    }

    /// <summary>Left-to-right gradient through all the colours.</summary>
    public static LinearGradientBrush Horizontal(Color[] colors, byte alpha)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        for (int i = 0; i < colors.Length; i++)
            b.GradientStops.Add(new GradientStop(WithAlpha(colors[i], alpha), colors.Length == 1 ? 0 : (double)i / (colors.Length - 1)));
        if (colors.Length == 1) b.GradientStops.Add(new GradientStop(WithAlpha(colors[0], alpha), 1));
        return b;
    }

    public static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    public static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
}
