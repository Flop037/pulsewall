using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pulsewall.Core;

/// <summary>Where a widget sits on the screen.</summary>
public enum Corner { TopLeft, TopRight, BottomLeft, BottomRight, Center }

public enum VisualizerStyle { Bars, Ring, Wave }

public enum ClockStyle { Stacked, Minimal, Mono }

public enum MonitorMode { Primary, All }

public sealed class AppSettings
{
    public VisualizerStyle Style { get; set; } = VisualizerStyle.Bars;
    public int BarCount { get; set; } = 64;
    public double Sensitivity { get; set; } = 1.0;
    /// <summary>Size of the visualizer as a share of the screen height, in percent.</summary>
    public double HeightPercent { get; set; } = 26;
    public string BarColor { get; set; } = "#FF6B35";
    public bool ShowNowPlaying { get; set; } = true;
    public Corner NowPlayingCorner { get; set; } = Corner.TopLeft;

    public bool ShowClock { get; set; } = true;
    public ClockStyle ClockStyle { get; set; } = ClockStyle.Stacked;
    public Corner ClockCorner { get; set; } = Corner.TopRight;
    public bool Use24Hour { get; set; } = true;

    public MonitorMode Monitors { get; set; } = MonitorMode.Primary;
    public bool StartWithWindows { get; set; }
    /// <summary>Stop drawing while a full-screen game or video covers the desktop.</summary>
    public bool AutoPauseFullscreen { get; set; } = true;
    public bool Paused { get; set; }

    public static readonly (string Name, string Hex)[] Presets =
    [
        ("Ember", "#FF6B35"),
        ("Tide", "#3DDC97"),
        ("Ultraviolet", "#9B5DE5"),
        ("Frost", "#DCEBFF"),
        ("Signal", "#F9C80E"),
    ];

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulsewall", "settings.json");

    public AppSettings Clamp()
    {
        BarCount = Math.Clamp(BarCount, 8, 160);
        Sensitivity = Math.Clamp(double.IsFinite(Sensitivity) ? Sensitivity : 1, 0.2, 5);
        HeightPercent = Math.Clamp(double.IsFinite(HeightPercent) ? HeightPercent : 26, 5, 90);
        if (!IsHexColor(BarColor)) BarColor = Presets[0].Hex;
        if (!Enum.IsDefined(NowPlayingCorner)) NowPlayingCorner = Corner.TopLeft;
        if (!Enum.IsDefined(ClockCorner)) ClockCorner = Corner.TopRight;
        if (!Enum.IsDefined(Style)) Style = VisualizerStyle.Bars;
        if (!Enum.IsDefined(ClockStyle)) ClockStyle = ClockStyle.Stacked;
        if (!Enum.IsDefined(Monitors)) Monitors = MonitorMode.Primary;
        return this;
    }

    public static bool IsHexColor(string? s) =>
        s is { Length: 7 } && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new()).Clamp();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Write($"Settings unreadable, using defaults: {ex.Message}");
        }
        return new AppSettings();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }
}
