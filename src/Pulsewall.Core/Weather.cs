using System.Globalization;
using System.Text.Json;

namespace Pulsewall.Core;

public sealed record WeatherDay(DateTime Date, int Code, double Max, double Min);

public sealed record WeatherNow(double Temperature, int Code, double Wind, bool IsDay, IReadOnlyList<WeatherDay> Days);

public sealed record GeoPlace(string Name, double Latitude, double Longitude);

/// <summary>
/// Reads Open-Meteo's free weather and place-search answers (no account, no key). See open-meteo.com.
/// </summary>
public static class Weather
{
    public static string SearchUrl(string name) =>
        "https://geocoding-api.open-meteo.com/v1/search?count=1&format=json&name=" + Uri.EscapeDataString(name.Trim());

    public static string ForecastUrl(double lat, double lon) =>
        "https://api.open-meteo.com/v1/forecast?latitude=" + lat.ToString("0.####", CultureInfo.InvariantCulture) +
        "&longitude=" + lon.ToString("0.####", CultureInfo.InvariantCulture) +
        "&current=temperature_2m,weather_code,wind_speed_10m,is_day" +
        "&daily=weather_code,temperature_2m_max,temperature_2m_min&forecast_days=4&timezone=auto";

    public static GeoPlace? ParsePlace(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return null;
        var r = results[0];
        string name = r.GetProperty("name").GetString() ?? "";
        if (r.TryGetProperty("country", out var country) && country.GetString() is { Length: > 0 } c) name += ", " + c;
        return new GeoPlace(name, r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble());
    }

    public static WeatherNow ParseForecast(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var cur = doc.RootElement.GetProperty("current");
        var daily = doc.RootElement.GetProperty("daily");
        var dates = daily.GetProperty("time").EnumerateArray().ToList();
        var codes = daily.GetProperty("weather_code").EnumerateArray().ToList();
        var max = daily.GetProperty("temperature_2m_max").EnumerateArray().ToList();
        var min = daily.GetProperty("temperature_2m_min").EnumerateArray().ToList();
        var days = new List<WeatherDay>();
        for (int i = 0; i < dates.Count; i++)
            days.Add(new WeatherDay(DateTime.ParseExact(dates[i].GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                codes[i].GetInt32(), max[i].GetDouble(), min[i].GetDouble()));
        return new WeatherNow(
            cur.GetProperty("temperature_2m").GetDouble(),
            cur.GetProperty("weather_code").GetInt32(),
            cur.GetProperty("wind_speed_10m").GetDouble(),
            !cur.TryGetProperty("is_day", out var d) || d.GetInt32() == 1,
            days);
    }

    /// <summary>WMO weather code → short description.</summary>
    public static string Describe(int code) => code switch
    {
        0 => "Clear",
        1 => "Mostly clear",
        2 => "Partly cloudy",
        3 => "Cloudy",
        45 or 48 => "Fog",
        51 or 53 or 55 => "Drizzle",
        56 or 57 => "Freezing drizzle",
        61 or 63 => "Rain",
        65 => "Heavy rain",
        66 or 67 => "Freezing rain",
        71 or 73 => "Snow",
        75 => "Heavy snow",
        77 => "Snow grains",
        80 or 81 => "Showers",
        82 => "Heavy showers",
        85 or 86 => "Snow showers",
        95 => "Thunderstorm",
        96 or 99 => "Thunderstorm, hail",
        _ => "—",
    };

    /// <summary>WMO weather code → Segoe Fluent Icons glyph.</summary>
    /// <summary>
    /// Weather symbol from the "Segoe UI Symbol" font (Windows 10 and 11). The Segoe icon fonts
    /// lack most weather glyphs, so they showed as empty boxes.
    /// </summary>
    public static string Glyph(int code, bool isDay) => code switch
    {
        0 or 1 => isDay ? "\u2600" : "\U0001F319",      // sun / crescent moon
        2 => isDay ? "\u26C5" : "\u2601",               // sun behind cloud / cloud
        3 => "\u2601",                                    // cloud
        45 or 48 => "\U0001F32B",                         // fog
        >= 51 and <= 67 or >= 80 and <= 82 => "\U0001F327", // rain
        >= 71 and <= 77 or 85 or 86 => "\U0001F328",     // snow
        >= 95 => "\u26C8",                                // thunder
        _ => "\u2601",
    };

    public const string GlyphFont = "Segoe UI Symbol";
}
