using System.Net.Http;
using Pulsewall.Core;

namespace Pulsewall.Widgets;

/// <summary>
/// Downloads for the connected widgets (calendar and weather), shared by every screen so each address is
/// fetched once per refresh. Results are cached in memory; a failed fetch keeps the last good answer.
/// </summary>
public static class Feeds
{
    static readonly HttpClient Http = CreateClient();
    static readonly Dictionary<string, Entry> Cache = [];

    sealed class Entry
    {
        public DateTime Fetched = DateTime.MinValue;
        public string? Body;
        public string? Error;
        public Task? Running;
    }

    /// <summary>Raised on the UI thread when any download finishes.</summary>
    public static event Action? Updated;

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Pulsewall/1.0");
        return c;
    }

    /// <summary>The last downloaded text for the address (or null), starting a new download if it is older than <paramref name="maxAge"/>.</summary>
    public static (string? Body, string? Error) Get(string url, TimeSpan maxAge)
    {
        if (!Cache.TryGetValue(url, out var e)) Cache[url] = e = new Entry();
        if (e.Running == null && DateTime.Now - e.Fetched > maxAge)
            e.Running = FetchAsync(url, e);
        return (e.Body, e.Error);
    }

    static async Task FetchAsync(string url, Entry e)
    {
        try
        {
            e.Body = await Http.GetStringAsync(url);
            e.Error = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            // Don't write the address to the log: a calendar's secret link works like a password.
            Log.Write($"Widget download failed ({new Uri(url).Host}): {ex.Message}");
            e.Error = ex is HttpRequestException { StatusCode: not null } h ? $"The address answered {(int)h.StatusCode!}" : "Can't reach it right now";
        }
        finally
        {
            e.Fetched = DateTime.Now;
            e.Running = null;
        }
        Updated?.Invoke(); // the await resumes on the UI thread
    }

    /// <summary>Looks up a place for the weather widget. Used once, from Settings.</summary>
    public static async Task<GeoPlace?> FindPlaceAsync(string name)
    {
        var json = await Http.GetStringAsync(Weather.SearchUrl(name));
        return Weather.ParsePlace(json);
    }

    /// <summary>Accepts https and webcal addresses; webcal is the same thing over https.</summary>
    public static string? CalendarUrl(string text)
    {
        var t = text.Trim();
        if (t.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) t = "https://" + t[9..];
        return Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u.ToString() : null;
    }
}
