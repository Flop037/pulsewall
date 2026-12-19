using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Pulsewall.Core;

namespace Pulsewall.Widgets;

/// <summary>
/// Desktop clock in three styles, using fonts that ship with Windows.
/// Ticks exactly on the minute (or second for Mono), so it costs nothing in between.
/// </summary>
public partial class ClockWidget : UserControl
{
    readonly DispatcherTimer _timer = new();
    ClockStyle _style = ClockStyle.Stacked;
    bool _use24h = true;

    public ClockWidget()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => Tick();
        Unloaded += (_, _) => _timer.Stop();
        Apply(ClockStyle.Stacked, true);
    }

    public void Apply(ClockStyle style, bool use24h)
    {
        _style = style;
        _use24h = use24h;
        switch (style)
        {
            case ClockStyle.Minimal:
                SetFont(TimeText, "Bahnschrift", 72, FontWeights.SemiBold, 0);
                break;
            case ClockStyle.Mono:
                SetFont(TimeText, "Cascadia Mono, Consolas", 54, FontWeights.Normal, 0);
                SetFont(DateText, "Cascadia Mono, Consolas", 16, FontWeights.Normal, 0);
                break;
            default:
                SetFont(TimeText, "Segoe UI Variable Display Light, Segoe UI Light", 120, FontWeights.Light, -2);
                SetFont(DateText, "Segoe UI Variable Display, Segoe UI", 22, FontWeights.SemiBold, 1);
                break;
        }
        SuffixText.FontFamily = TimeText.FontFamily;
        SuffixText.FontSize = TimeText.FontSize * 0.3;
        SuffixText.Margin = new Thickness(8, 0, 0, TimeText.FontSize * 0.18);
        if (IsLoaded) Tick();
    }

    /// <summary>Aligns text to the side of the screen the clock sits on.</summary>
    public void Align(HorizontalAlignment side)
    {
        TimeRow.HorizontalAlignment = side;
        DateText.HorizontalAlignment = side;
        DateText.TextAlignment = side switch
        {
            HorizontalAlignment.Right => TextAlignment.Right,
            HorizontalAlignment.Center => TextAlignment.Center,
            _ => TextAlignment.Left,
        };
    }

    static void SetFont(TextBlock t, string family, double size, FontWeight weight, double tracking)
    {
        t.FontFamily = new FontFamily(family);
        t.FontSize = size;
        t.FontWeight = weight;
        // WPF has no letter-spacing; a light negative margin on large numerals looks tighter.
        t.Margin = new Thickness(0, 0, 0, tracking < 0 ? -size * 0.08 : 0);
    }

    void Tick()
    {
        var now = DateTime.Now;
        var culture = CultureInfo.CurrentCulture;
        TimeText.Text = ClockFormat.Time(now, _style, _use24h, culture);
        SuffixText.Text = ClockFormat.Suffix(now, _use24h, culture);
        SuffixText.Visibility = SuffixText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        string date = ClockFormat.Date(now, _style, culture);
        DateText.Text = _style == ClockStyle.Stacked ? date.ToUpper(culture) : date;
        DateText.Visibility = date.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        _timer.Stop();
        _timer.Interval = ClockFormat.UntilNextTick(now, _style);
        _timer.Start();
    }
}
