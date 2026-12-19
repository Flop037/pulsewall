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
}
