using System.Globalization;

namespace Pulsewall.Core;

/// <summary>What each clock style shows. Kept free of UI code so it can be tested.</summary>
public static class ClockFormat
{
    public static string Time(DateTime now, ClockStyle style, bool use24h, CultureInfo culture)
    {
        bool seconds = style == ClockStyle.Mono;
        string pattern = use24h
            ? (seconds ? "HH:mm:ss" : "HH:mm")
            : (seconds ? "h:mm:ss" : "h:mm");
        return now.ToString(pattern, culture);
    }

    /// <summary>AM/PM marker for 12-hour mode, otherwise empty.</summary>
    public static string Suffix(DateTime now, bool use24h, CultureInfo culture) =>
        use24h ? "" : now.ToString("tt", culture);

    /// <summary>Date line, e.g. "sobota, 19 grudnia" in Polish. Minimal shows none.</summary>
    public static string Date(DateTime now, ClockStyle style, CultureInfo culture) => style switch
    {
        ClockStyle.Minimal => "",
        ClockStyle.Mono => now.ToString("yyyy-MM-dd ddd", culture),
        _ => now.ToString("dddd, d MMMM", culture),
    };

    /// <summary>How long until the visible text can next change.</summary>
    public static TimeSpan UntilNextTick(DateTime now, ClockStyle style)
    {
        if (style == ClockStyle.Mono) return TimeSpan.FromMilliseconds(1000 - now.Millisecond + 5);
        return TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond) + TimeSpan.FromMilliseconds(5);
    }
}
