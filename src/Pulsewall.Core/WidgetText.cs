namespace Pulsewall.Core;

/// <summary>Text and layout maths for the extra widgets, kept here so it can be tested.</summary>
public static class WidgetText
{
    /// <summary>"12 d 04:12", "04:12:09" under a day, or "Now" once it has passed.</summary>
    public static string Countdown(DateTime now, DateTime target)
    {
        var left = target - now;
        if (left <= TimeSpan.Zero) return "Now";
        return left.TotalDays >= 1
            ? $"{(int)left.TotalDays} d {left.Hours:00}:{left.Minutes:00}"
            : $"{left.Hours:00}:{left.Minutes:00}:{left.Seconds:00}";
    }

    /// <summary>
    /// The month as 6 weeks × 7 days of day numbers (0 = outside the month),
    /// with weeks starting on <paramref name="firstDay"/>.
    /// </summary>
    public static int[,] MonthGrid(int year, int month, DayOfWeek firstDay)
    {
        var grid = new int[6, 7];
        int offset = ((int)new DateTime(year, month, 1).DayOfWeek - (int)firstDay + 7) % 7;
        int days = DateTime.DaysInMonth(year, month);
        for (int d = 1; d <= days; d++)
        {
            int cell = offset + d - 1;
            grid[cell / 7, cell % 7] = d;
        }
        return grid;
    }

    /// <summary>Share of time the CPU was busy between two GetSystemTimes samples (idle, kernel+idle, user).</summary>
    public static double CpuBusy(ulong idle0, ulong kernel0, ulong user0, ulong idle1, ulong kernel1, ulong user1)
    {
        ulong total = (kernel1 - kernel0) + (user1 - user0); // kernel time includes idle
        if (total == 0) return 0;
        return Math.Clamp(1 - (double)(idle1 - idle0) / total, 0, 1);
    }

    /// <summary>Live values a custom widget's text can show.</summary>
    public sealed record Values(DateTime Now, bool Use24h, string Song = "", string Artist = "",
                                double Cpu = 0, double RamUsedGb = 0, double RamTotalGb = 0, double? Battery = null);

    /// <summary>Tokens and what they mean, for the editor's help and insert buttons.</summary>
    public static readonly (string Token, string Meaning)[] Tokens =
    [
        ("{time}", "time, like 14:05"), ("{seconds}", "time with seconds"), ("{date}", "19 December 2026"),
        ("{weekday}", "Saturday"), ("{day}", "19"), ("{month}", "December"), ("{year}", "2026"),
        ("{song}", "song title"), ("{artist}", "artist"), ("{cpu}", "CPU use"), ("{ram}", "RAM used"),
        ("{battery}", "battery level"), ("{greeting}", "Good morning / afternoon / evening"),
    ];

    /// <summary>Replaces {tokens} in a custom widget's text; unknown ones are left as typed.</summary>
    public static string Expand(string template, Values v, System.Globalization.CultureInfo? culture = null)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains('{')) return template;
        culture ??= System.Globalization.CultureInfo.CurrentCulture;
        string time = v.Now.ToString(v.Use24h ? "HH:mm" : "h:mm tt", culture);
        string seconds = v.Now.ToString(v.Use24h ? "HH:mm:ss" : "h:mm:ss tt", culture);
        string Title(string x) => culture.TextInfo.ToTitleCase(x);
        return template
            .Replace("{time}", time)
            .Replace("{seconds}", seconds)
            .Replace("{date}", v.Now.ToString("d MMMM yyyy", culture))
            .Replace("{weekday}", Title(v.Now.ToString("dddd", culture)))
            .Replace("{day}", v.Now.Day.ToString(culture))
            .Replace("{month}", Title(v.Now.ToString("MMMM", culture)))
            .Replace("{year}", v.Now.Year.ToString(culture))
            .Replace("{song}", v.Song.Length > 0 ? v.Song : "Nothing playing")
            .Replace("{artist}", v.Artist)
            .Replace("{cpu}", $"{v.Cpu * 100:0}%")
            .Replace("{ram}", v.RamTotalGb > 0 ? $"{v.RamUsedGb:0.0} / {v.RamTotalGb:0} GB" : "")
            .Replace("{battery}", v.Battery is { } b ? $"{b * 100:0}%" : "no battery")
            .Replace("{greeting}", v.Now.Hour switch { < 5 => "Good night", < 12 => "Good morning", < 18 => "Good afternoon", _ => "Good evening" });
    }
}
