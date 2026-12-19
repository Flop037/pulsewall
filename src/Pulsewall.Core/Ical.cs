using System.Globalization;
using System.Text;

namespace Pulsewall.Core;

/// <summary>One upcoming calendar event, in local time.</summary>
public sealed record CalendarEvent(string Title, DateTime Start, bool AllDay);

/// <summary>
/// A small reader for iCalendar (.ics) files, such as Google Calendar's "secret address in iCal format".
/// Handles time zones, all-day events, common repeat rules (daily, weekly with days, monthly, yearly,
/// interval, count, until), excluded dates, moved single instances and cancelled events.
/// </summary>
public static class Ical
{
    sealed class Raw
    {
        public string Uid = "", Summary = "", Rrule = "", Status = "";
        public (DateTime Wall, TimeZoneInfo? Zone, bool Utc, bool AllDay)? Start, RecurrenceId;
        public readonly List<DateTime> ExDates = []; // local times
    }

    /// <summary>The next <paramref name="max"/> events that start (or are still on, for all-day) from <paramref name="now"/> within <paramref name="days"/> days.</summary>
    public static List<CalendarEvent> Upcoming(string ics, DateTime now, int days = 30, int max = 5)
    {
        var events = Parse(ics);
        var until = now.AddDays(days);
        var list = new List<CalendarEvent>();

        // Single instances that were moved or edited replace the matching occurrence of their series.
        var moved = events.Where(e => e.RecurrenceId != null)
                          .Select(e => (e.Uid, Local(e.RecurrenceId!.Value)))
                          .ToHashSet();

        foreach (var e in events)
        {
            if (e.Start == null || e.Status.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase)) continue;
            var start = e.Start.Value;
            string title = e.Summary.Length > 0 ? e.Summary : "(No title)";
            foreach (var wall in Occurrences(start.Wall, e.Rrule, until.AddDays(1)))
            {
                var local = Local((wall, start.Zone, start.Utc, start.AllDay));
                if (local > until) break;
                bool visible = start.AllDay ? local.Date >= now.Date : local >= now;
                if (!visible) continue;
                if (e.RecurrenceId == null && e.Rrule.Length > 0 && moved.Contains((e.Uid, local))) continue;
                if (e.ExDates.Contains(local)) continue;
                list.Add(new CalendarEvent(title, local, start.AllDay));
            }
        }
        return list.OrderBy(x => x.Start).ThenBy(x => x.AllDay ? 0 : 1).Take(max).ToList();
    }

    static List<Raw> Parse(string ics)
    {
        var result = new List<Raw>();
        Raw? cur = null;
        foreach (var line in Unfold(ics))
        {
            if (line == "BEGIN:VEVENT") { cur = new Raw(); continue; }
            if (line == "END:VEVENT") { if (cur != null) result.Add(cur); cur = null; continue; }
            if (cur == null) continue;

            int colon = line.IndexOf(':');
            if (colon < 0) continue;
            string head = line[..colon], value = line[(colon + 1)..];
            var parts = head.Split(';');
            string name = parts[0].ToUpperInvariant();
            string? tzid = parts.Skip(1).FirstOrDefault(p => p.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase))?[5..].Trim('"');
            bool dateOnly = parts.Any(p => p.Equals("VALUE=DATE", StringComparison.OrdinalIgnoreCase));

            switch (name)
            {
                case "UID": cur.Uid = value; break;
                case "SUMMARY": cur.Summary = Unescape(value); break;
                case "STATUS": cur.Status = value; break;
                case "RRULE": cur.Rrule = value; break;
                case "DTSTART": cur.Start = ParseTime(value, tzid, dateOnly); break;
                case "RECURRENCE-ID": cur.RecurrenceId = ParseTime(value, tzid, dateOnly); break;
                case "EXDATE":
                    foreach (var v in value.Split(','))
                        if (ParseTime(v, tzid, dateOnly) is { } t) cur.ExDates.Add(Local(t));
                    break;
            }
        }
        return result;
    }

    static IEnumerable<string> Unfold(string ics)
    {
        var sb = new StringBuilder();
        foreach (var raw in ics.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t')) { sb.Append(raw, 1, raw.Length - 1); continue; }
            if (sb.Length > 0) yield return sb.ToString();
            sb.Clear().Append(raw.TrimEnd('\r'));
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    static string Unescape(string s) =>
        s.Replace("\\n", " ").Replace("\\N", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

    static (DateTime, TimeZoneInfo?, bool, bool)? ParseTime(string v, string? tzid, bool dateOnly)
    {
        v = v.Trim();
        if (dateOnly || v.Length == 8)
            return DateTime.TryParseExact(v[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? (d, null, false, true) : null;
        bool utc = v.EndsWith('Z');
        if (!DateTime.TryParseExact(v.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
            return null;
        TimeZoneInfo? zone = null;
        if (!utc && tzid != null)
        {
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(tzid); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { zone = null; }
        }
        return (t, zone, utc, false);
    }

    /// <summary>Turns a wall-clock time in its zone into this PC's local time.</summary>
    static DateTime Local((DateTime Wall, TimeZoneInfo? Zone, bool Utc, bool AllDay) t)
    {
        if (t.AllDay) return t.Wall.Date;
        if (t.Utc) return DateTime.SpecifyKind(t.Wall, DateTimeKind.Utc).ToLocalTime();
        if (t.Zone == null) return t.Wall; // "floating" time: same clock time everywhere
        var wall = DateTime.SpecifyKind(t.Wall, DateTimeKind.Unspecified);
        if (t.Zone.IsInvalidTime(wall)) wall = wall.AddHours(1); // skipped by a DST change
        return TimeZoneInfo.ConvertTime(wall, t.Zone, TimeZoneInfo.Local);
    }

    static readonly string[] DayCodes = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];

    /// <summary>Wall-clock start times of an event, following its repeat rule, up to <paramref name="until"/>.</summary>
    public static IEnumerable<DateTime> Occurrences(DateTime start, string rrule, DateTime until)
    {
        if (string.IsNullOrWhiteSpace(rrule))
        {
            yield return start;
            yield break;
        }
        var rule = rrule.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                        .ToDictionary(p => p[0].ToUpperInvariant(), p => p[1], StringComparer.OrdinalIgnoreCase);
        string freq = rule.GetValueOrDefault("FREQ", "").ToUpperInvariant();
        int interval = int.TryParse(rule.GetValueOrDefault("INTERVAL"), out var iv) && iv > 0 ? iv : 1;
        int? count = int.TryParse(rule.GetValueOrDefault("COUNT"), out var c) ? c : null;
        DateTime end = until;
        if (rule.TryGetValue("UNTIL", out var u) && ParseTime(u, null, false) is { } ut)
        {
            var untilWall = ut.Item3 ? DateTime.SpecifyKind(ut.Item1, DateTimeKind.Utc).ToLocalTime() : ut.Item1;
            if (ut.Item4) untilWall = untilWall.Date.AddDays(1).AddTicks(-1);
            if (untilWall < end) end = untilWall;
        }
        var byDay = rule.GetValueOrDefault("BYDAY", "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(d => d.Trim().ToUpperInvariant()).ToList();

        int produced = 0;
        for (int step = 0; step < 60000; step++)
        {
            foreach (var t in Period(start, freq, interval * step, byDay))
            {
                if (t < start) continue;
                if (t > end || (count != null && produced >= count)) yield break;
                produced++;
                yield return t;
            }
            if (freq is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY")) yield break;
        }
    }

    /// <summary>The occurrences inside one repeat period (one day, week, month or year after <paramref name="n"/> periods).</summary>
    static IEnumerable<DateTime> Period(DateTime start, string freq, int n, List<string> byDay)
    {
        switch (freq)
        {
            case "DAILY":
                yield return start.AddDays(n);
                break;
            case "WEEKLY":
                if (byDay.Count == 0) { yield return start.AddDays(7 * n); break; }
                // Weeks start on Monday (the iCal default).
                var monday = start.Date.AddDays(-(((int)start.DayOfWeek + 6) % 7)).AddDays(7 * n);
                foreach (var d in byDay.Select(d => Array.IndexOf(DayCodes, d[^2..])).Where(i => i >= 0)
                                       .Select(i => (i + 6) % 7).Order())
                    yield return monday.AddDays(d) + start.TimeOfDay;
                break;
            case "MONTHLY":
                var month = new DateTime(start.Year, start.Month, 1).AddMonths(n);
                if (byDay.Count == 0)
                {
                    if (start.Day <= DateTime.DaysInMonth(month.Year, month.Month))
                        yield return month.AddDays(start.Day - 1) + start.TimeOfDay;
                    break;
                }
                foreach (var spec in byDay)
                    if (NthWeekday(month, spec) is { } day) yield return day + start.TimeOfDay;
                break;
            case "YEARLY":
                int year = start.Year + n;
                if (start.Month != 2 || start.Day != 29 || DateTime.IsLeapYear(year))
                    yield return new DateTime(year, start.Month, start.Day) + start.TimeOfDay;
                break;
            default:
                if (n == 0) yield return start;
                break;
        }
    }

    /// <summary>"2MO" = second Monday, "-1FR" = last Friday of the month.</summary>
    static DateTime? NthWeekday(DateTime month, string spec)
    {
        if (spec.Length < 2) return null;
        int dow = Array.IndexOf(DayCodes, spec[^2..]);
        if (dow < 0) return null;
        int nth = spec.Length > 2 && int.TryParse(spec[..^2], out var k) ? k : 1;
        var days = Enumerable.Range(0, DateTime.DaysInMonth(month.Year, month.Month))
                             .Select(i => month.AddDays(i)).Where(d => (int)d.DayOfWeek == dow).ToList();
        if (nth > 0 && nth <= days.Count) return days[nth - 1];
        if (nth < 0 && -nth <= days.Count) return days[^(-nth)];
        return null;
    }
}
