using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pulsewall.Core;

/// <summary>Where a widget sat on the screen in v2 settings files; now only read to migrate old files.</summary>
public enum Corner { TopLeft, TopRight, BottomLeft, BottomRight, Center }

public enum VisualizerStyle { Bars, Ring, Wave, Orb, Orbit, Mountains, Strings }

public static class VisualizerStyles
{
    /// <summary>Styles drawn as a square placed anywhere on the screen; the rest fill a strip along the bottom.</summary>
    public static bool IsCentred(this VisualizerStyle s) => s is VisualizerStyle.Ring or VisualizerStyle.Orb or VisualizerStyle.Orbit;

}

/// <summary>A named snapshot of where every widget sits.</summary>
public sealed class SavedLayout
{
    public string Name { get; set; } = "";
    public WidgetPos? ClockPos { get; set; }
    public WidgetPos? CardPos { get; set; }
    public WidgetPos? RingPos { get; set; }
    /// <summary>Positions of the added widgets, by widget id.</summary>
    public Dictionary<string, WidgetPos> Extras { get; set; } = [];

    public static SavedLayout Capture(string name, AppSettings s) => new()
    {
        Name = name,
        ClockPos = s.ClockPos,
        CardPos = s.CardPos,
        RingPos = s.RingPos,
        Extras = s.Extras.Where(e => e.Pos != null).ToDictionary(e => e.Id, e => e.Pos!),
    };

    /// <summary>Moves the widgets back; widgets added after this layout was saved stay where they are.</summary>
    public void ApplyTo(AppSettings s)
    {
        if (ClockPos != null) s.ClockPos = ClockPos;
        if (CardPos != null) s.CardPos = CardPos;
        if (RingPos != null) s.RingPos = RingPos;
        foreach (var e in s.Extras)
            if (Extras.TryGetValue(e.Id, out var pos)) e.Pos = pos;
    }
}

public enum WidgetKind { Calendar, System, Note, Countdown, Battery, Custom, Player, Launcher, Events, Weather }

/// <summary>An app on the launcher: a name and what to open (an exe, a shortcut, or shell:AppsFolder\id).</summary>
public sealed record LaunchApp(string Name, string Target);

public static class WidgetKinds
{
    /// <summary>Kinds that need clicks, so they live in their own small window instead of on the wallpaper.</summary>
    public static bool IsInteractive(this WidgetKind k) => k is WidgetKind.Player or WidgetKind.Launcher;
}

public enum BlockKind { Text, Image, Line, Space }
public enum BlockFont { Clean, Light, Bold, Mono, Serif }
public enum BlockAlign { Left, Center, Right }

/// <summary>One line of a custom widget. Text can hold tokens like {time} or {song} (see WidgetText.Tokens).</summary>
public sealed class WidgetBlock
{
    public BlockKind Kind { get; set; } = BlockKind.Text;
    public string Text { get; set; } = "";
    public double Size { get; set; } = 20;
    public BlockFont Font { get; set; } = BlockFont.Clean;
    /// <summary>"" = the theme's text colour, "accent" = the visualizer's first colour, or #RRGGBB.</summary>
    public string Color { get; set; } = "";
    /// <summary>Image file for Image blocks.</summary>
    public string Path { get; set; } = "";
}

/// <summary>An extra widget the user added, placed like the clock.</summary>
public sealed class WidgetItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public WidgetKind Kind { get; set; }
    public WidgetPos? Pos { get; set; }
    /// <summary>Note text, or the countdown's title.</summary>
    public string Text { get; set; } = "";
    /// <summary>Countdown target (local time).</summary>
    public DateTime? Target { get; set; }
    /// <summary>For Custom widgets: what it shows, top to bottom.</summary>
    public List<WidgetBlock> Blocks { get; set; } = [];
    public BlockAlign Align { get; set; } = BlockAlign.Left;
    /// <summary>Draw the rounded card behind it (otherwise just text with a soft shadow).</summary>
    public bool Card { get; set; } = true;
    /// <summary>Size, 0.5–2 (1 = normal).</summary>
    public double Scale { get; set; } = 1;
    /// <summary>Launcher: the apps, left to right.</summary>
    public List<LaunchApp> Apps { get; set; } = [];
    /// <summary>Events: the calendar's private iCal (.ics) address. Stays on this PC.</summary>
    public string Url { get; set; } = "";
    /// <summary>Weather: the place as found by the search, with its coordinates.</summary>
    public string Place { get; set; } = "";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    public static string NameOf(WidgetKind k) => k switch
    {
        WidgetKind.System => "System (CPU & RAM)",
        WidgetKind.Custom => "Custom (build your own)",
        WidgetKind.Player => "Music player",
        WidgetKind.Launcher => "App launcher",
        WidgetKind.Events => "Calendar events",
        _ => k.ToString(),
    };
}

/// <summary>Look of the animated backdrop.</summary>
public enum BackdropStyle { Glow, Aurora, Gradient, Dust, Solid }

public enum BarShape { Rounded, Square, Blocks, Lines, Dots }

public enum RingShape { Spokes, Dots, Bloom }

public enum WaveShape { Filled, Line, Mirrored }

public enum ClockStyle { Stacked, Minimal, Mono }

public enum MonitorMode { Primary, All }

/// <summary>What fills the screen behind the visualizer.</summary>
public enum BackgroundMode { Animated, Wallpaper }

public enum AppTheme { Dark, Light }

/// <summary>
/// A widget's anchor point as a share of the screen (0..1 on each axis).
/// Near an edge the widget hugs that edge; in the middle third it is centred on the point.
/// </summary>
public sealed record WidgetPos(double X, double Y)
{
    public WidgetPos Clamped() => new(Clamp01(X), Clamp01(Y));

    static double Clamp01(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0.5;

    /// <summary>
    /// The nine spots of the corner picker: row 0..2 (top, middle, bottom), column 0..2 (left, centre, right).
    /// <paramref name="bottomY"/> lets the bottom row sit above a visualizer strip.
    /// </summary>
    public static WidgetPos Preset(int row, int col, double bottomY = 0.95) =>
        new(col switch { 0 => 0.03, 1 => 0.5, _ => 0.97 }, row switch { 0 => 0.05, 1 => 0.5, _ => bottomY });

    public static WidgetPos FromCorner(Corner c) => c switch
    {
        Corner.TopRight => new(0.97, 0.05),
        Corner.BottomLeft => new(0.03, 0.62),
        Corner.BottomRight => new(0.97, 0.62),
        Corner.Center => new(0.5, 0.45),
        _ => new(0.03, 0.05),
    };

    /// <summary>0 = hug the start (left/top), 0.5 = centre on the point, 1 = hug the end.</summary>
    public static double AnchorOf(double v) => v < 1 / 3.0 ? 0 : v > 2 / 3.0 ? 1 : 0.5;

    /// <summary>
    /// The position that puts a widget of size (w, h) with its top-left at (left, top), the inverse of
    /// <see cref="Place"/>: used when the user drags a widget in the layout preview.
    /// </summary>
    public static WidgetPos FromPlacement(double left, double top, double w, double h, double areaW, double areaH)
    {
        static double Axis(double start, double size, double area)
        {
            if (area <= 0) return 0.5;
            double centre = (start + size / 2) / area;
            return centre < 1 / 3.0 ? start / area : centre > 2 / 3.0 ? (start + size) / area : centre;
        }
        return new WidgetPos(Axis(left, w, areaW), Axis(top, h, areaH)).Clamped();
    }

    /// <summary>Top-left corner for a widget of size (w, h) in an area, kept at least <paramref name="margin"/> inside it.</summary>
    public (double Left, double Top) Place(double w, double h, double areaW, double areaH, double margin)
    {
        double left = X * areaW - AnchorOf(X) * w;
        double top = Y * areaH - AnchorOf(Y) * h;
        return (Math.Clamp(left, margin, Math.Max(margin, areaW - w - margin)),
                Math.Clamp(top, margin, Math.Max(margin, areaH - h - margin)));
    }
}

/// <summary>A named pair of colours; the visualizer fades from the first to the second across the spectrum.</summary>
/// <summary>A named set of 1–5 colours. Older files stored just From and To; those still load.</summary>
public sealed class Palette
{
    public const int MaxColors = 5;

    public Palette() { }
    public Palette(string name, params string[] colors) { Name = name; Colors = [.. colors]; }

    public string Name { get; set; } = "";
    public List<string> Colors { get; set; } = [];

    [JsonPropertyName("From"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyFrom { get; set; }
    [JsonPropertyName("To"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyTo { get; set; }

    /// <summary>Moves old From/To into Colors and drops anything that isn't a colour.</summary>
    public Palette Normalised()
    {
        if ((Colors == null || Colors.Count == 0) && LegacyFrom != null)
            Colors = LegacyTo != null && LegacyTo != LegacyFrom ? [LegacyFrom, LegacyTo] : [LegacyFrom];
        LegacyFrom = LegacyTo = null;
        Colors = AppSettings.CleanColors(Colors);
        return this;
    }

    public bool SameColors(IReadOnlyList<string> other) =>
        Colors.Count == other.Count && Colors.Zip(other).All(p => string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase));
}

public sealed class AppSettings
{
    // --- Visualizer ---
    public VisualizerStyle Style { get; set; } = VisualizerStyle.Bars;
    public BarShape BarShape { get; set; } = BarShape.Rounded;
    public RingShape RingShape { get; set; } = RingShape.Spokes;
    public WaveShape WaveShape { get; set; } = WaveShape.Filled;
    public int BarCount { get; set; } = 64;
    public double Sensitivity { get; set; } = 1.0;
    /// <summary>Size of the visualizer as a share of the screen height, in percent.</summary>
    public double HeightPercent { get; set; } = 26;
    /// <summary>Gap between bars or spokes, as a share of each slot (0.05–0.8).</summary>
    public double Spacing { get; set; } = 0.32;
    /// <summary>Bars: bass in the middle, mirrored out to both sides.</summary>
    public bool Mirror { get; set; }
    public bool ShowPeaks { get; set; } = true;
    public bool Glow { get; set; }

    // --- Colours ---
    /// <summary>Visualizer colours, bass to treble (1–5).</summary>
    public List<string> Colors { get; set; } = [];
    /// <summary>Animated background colours (1–5), separate from the visualizer's.</summary>
    public List<string> BackdropColors { get; set; } = [];
    /// <summary>Kept in step with Colors so older versions can still read the file.</summary>
    public string BarColor { get; set; } = "#FF6B35";
    /// <summary>Second colour of the gradient; empty means one solid colour.</summary>
    public string BarColor2 { get; set; } = "#FFC15E";
    /// <summary>Palettes the user made and saved.</summary>
    public List<Palette> CustomPalettes { get; set; } = [];

    // --- Background ---
    public BackgroundMode Background { get; set; } = BackgroundMode.Animated;
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public BackdropStyle BackdropStyle { get; set; } = BackdropStyle.Glow;
    /// <summary>How fast the animated backdrop drifts: 0 = still, 1 = calm, 2 = lively.</summary>
    public double BackdropMotion { get; set; } = 1;
    /// <summary>The backdrop glows a little brighter with the bass.</summary>
    public bool BackdropReacts { get; set; } = true;

    // --- Widgets ---
    public bool ShowNowPlaying { get; set; } = true;
    public bool ShowClock { get; set; } = true;
    public ClockStyle ClockStyle { get; set; } = ClockStyle.Stacked;
    public bool Use24Hour { get; set; } = true;
    public WidgetPos? ClockPos { get; set; }
    public WidgetPos? CardPos { get; set; }
    /// <summary>Centre of the Ring visualizer.</summary>
    public WidgetPos? RingPos { get; set; }
    /// <summary>Clock and song card size, 0.5–2 (1 = normal).</summary>
    public double ClockScale { get; set; } = 1;
    public double CardScale { get; set; } = 1;
    /// <summary>Extra widgets added by the user.</summary>
    public List<WidgetItem> Extras { get; set; } = [];
    /// <summary>Layouts the user saved by name.</summary>
    public List<SavedLayout> Layouts { get; set; } = [];

    // v2 fields, kept so old files migrate to the positions above.
    public Corner NowPlayingCorner { get; set; } = Corner.TopLeft;
    public Corner ClockCorner { get; set; } = Corner.TopRight;

    // --- Screens & behaviour ---
    public MonitorMode Monitors { get; set; } = MonitorMode.Primary;
    /// <summary>Chosen screens (see <see cref="ScreenChoice"/>); empty means use <see cref="Monitors"/>.</summary>
    public List<string> Screens { get; set; } = [];
    public bool StartWithWindows { get; set; }
    /// <summary>Stop drawing while a full-screen game or video covers the desktop.</summary>
    public bool AutoPauseFullscreen { get; set; } = true;
    public bool Paused { get; set; }

    /// <summary>Y of the corner picker's bottom row: above the bars or wave, or near the bottom for centred styles.</summary>
    [JsonIgnore]
    public double BottomRowY => Style.IsCentred() || MidStrip
        ? 0.95
        : Math.Round(Math.Clamp(1 - StripShare - 0.05, 0.3, 0.95), 3);

    /// <summary>Strings, and the Mirrored and Line waves, run across the middle of the screen instead of along the bottom.</summary>
    [JsonIgnore]
    public bool MidStrip => Style == VisualizerStyle.Strings
                            || (Style == VisualizerStyle.Wave && WaveShape is WaveShape.Mirrored or WaveShape.Line);

    /// <summary>
    /// Height of a strip style as a share of the screen, from the size slider. Bars and Mountains get a
    /// little extra, and middle strips twice as much since they grow both up and down from a centre line.
    /// </summary>
    [JsonIgnore]
    public double StripShare => Math.Min(0.9, HeightPercent / 100 * (MidStrip ? 2.0 : Style switch
    {
        VisualizerStyle.Bars => 1.25,
        VisualizerStyle.Mountains => 1.35,
        _ => 1.0,
    }));

    public static readonly Palette[] Palettes =
    [
        new("Ember", "#FF6B35", "#FFC15E"),
        new("Tide", "#3DDC97", "#2E86DE"),
        new("Ultraviolet", "#9B5DE5", "#F15BB5"),
        new("Frost", "#DCEBFF", "#7FB7FF"),
        new("Signal", "#F9C80E", "#F86624"),
        new("Lagoon", "#00F5D4", "#00BBF9"),
        new("Dusk", "#FF5F6D", "#7B2FF7"),
        new("Moss", "#B5E48C", "#34A0A4"),
        new("Ink", "#F2F2F2", "#8A8A8A"),
        new("Sunset", "#7B2FF7", "#FF5F6D", "#FFC371"),
        new("Neon", "#00F5D4", "#9B5DE5", "#F15BB5"),
        new("Northern", "#3DDC97", "#00BBF9", "#9B5DE5"),
        new("Fire", "#FFD60A", "#FF7B00", "#E5383B", "#6A040F"),
        new("Spectrum", "#FF3B30", "#FF9F0A", "#3DDC97", "#00BBF9", "#9B5DE5"),
    ];

    /// <summary>Widget sizes run from half to double; a missing value (0) means normal.</summary>
    public static double ClampScale(double v) => v <= 0 || !double.IsFinite(v) ? 1 : Math.Round(Math.Clamp(v, 0.5, 2), 2);

    /// <summary>Keeps valid #RRGGBB colours, upper-cased, at most five.</summary>
    public static List<string> CleanColors(IEnumerable<string>? colors) =>
        (colors ?? []).Where(IsHexColor).Select(c => c.ToUpperInvariant()).Take(Palette.MaxColors).ToList();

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
        Spacing = Math.Clamp(double.IsFinite(Spacing) ? Spacing : 0.32, 0.05, 0.8);
        BackdropMotion = Math.Clamp(double.IsFinite(BackdropMotion) ? BackdropMotion : 1, 0, 2);
        if (!IsHexColor(BarColor)) BarColor = Palettes[0].Colors[0];
        BarColor2 ??= "";
        if (BarColor2.Length > 0 && !IsHexColor(BarColor2)) BarColor2 = "";
        // Files from before colour lists: build the list from the old pair.
        Colors = CleanColors(Colors);
        if (Colors.Count == 0) Colors = BarColor2.Length > 0 && BarColor2 != BarColor ? [BarColor, BarColor2] : [BarColor];
        BackdropColors = CleanColors(BackdropColors);
        if (BackdropColors.Count == 0) BackdropColors = [.. Colors];
        BarColor = Colors[0];
        BarColor2 = Colors.Count > 1 ? Colors[^1] : "";
        if (!Enum.IsDefined(NowPlayingCorner)) NowPlayingCorner = Corner.TopLeft;
        if (!Enum.IsDefined(ClockCorner)) ClockCorner = Corner.TopRight;
        if (!Enum.IsDefined(Style)) Style = VisualizerStyle.Bars;
        if (!Enum.IsDefined(BarShape)) BarShape = BarShape.Rounded;
        if (!Enum.IsDefined(RingShape)) RingShape = RingShape.Spokes;
        if (!Enum.IsDefined(WaveShape)) WaveShape = WaveShape.Filled;
        if (!Enum.IsDefined(ClockStyle)) ClockStyle = ClockStyle.Stacked;
        if (!Enum.IsDefined(Monitors)) Monitors = MonitorMode.Primary;
        if (!Enum.IsDefined(Background)) Background = BackgroundMode.Animated;
        if (!Enum.IsDefined(Theme)) Theme = AppTheme.Dark;
        if (!Enum.IsDefined(BackdropStyle)) BackdropStyle = BackdropStyle.Glow;
        ClockPos = (ClockPos ?? WidgetPos.FromCorner(ClockCorner)).Clamped();
        CardPos = (CardPos ?? WidgetPos.FromCorner(NowPlayingCorner)).Clamped();
        RingPos = (RingPos ?? new WidgetPos(0.5, 0.5)).Clamped();
        CustomPalettes = (CustomPalettes ?? []).Where(p => p != null).Select(p => p.Normalised()).Where(p => p.Colors.Count > 0).ToList();
        ClockScale = ClampScale(ClockScale);
        CardScale = ClampScale(CardScale);
        Layouts = (Layouts ?? []).Where(l => l != null && !string.IsNullOrWhiteSpace(l.Name)).ToList();
        foreach (var l in Layouts) l.Extras ??= [];
        Extras = (Extras ?? []).Where(e => e != null && Enum.IsDefined(e.Kind)).ToList();
        for (int i = 0; i < Extras.Count; i++)
        {
            var e = Extras[i];
            e.Id = string.IsNullOrWhiteSpace(e.Id) ? Guid.NewGuid().ToString("N")[..8] : e.Id;
            e.Text ??= "";
            e.Apps = (e.Apps ?? []).Where(a => a != null && !string.IsNullOrWhiteSpace(a.Target)).Take(16).ToList();
            e.Url ??= "";
            e.Scale = ClampScale(e.Scale);
            e.Place ??= "";
            e.Blocks = (e.Blocks ?? []).Where(b => b != null).Take(20).ToList();
            foreach (var b in e.Blocks)
            {
                b.Text ??= "";
                b.Path ??= "";
                b.Color = b.Color is "accent" || IsHexColor(b.Color ?? "") ? b.Color! : "";
                b.Size = Math.Clamp(double.IsFinite(b.Size) ? b.Size : 20, 8, 160);
            }
            // New widgets start in the middle-left, stacked so they don't land on top of each other.
            e.Pos = (e.Pos ?? new WidgetPos(0.03, Math.Min(0.3 + i * 0.12, 0.8))).Clamped();
        }
        Screens = (Screens ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToList();
        return this;
    }

    public static bool IsHexColor(string? s) =>
        s is { Length: 7 } && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                var s = JsonSerializer.Deserialize<AppSettings>(text, Json) ?? new();
                // v2 files had one colour and the Windows wallpaper behind everything: keep their look.
                using var doc = JsonDocument.Parse(text);
                if (!doc.RootElement.TryGetProperty(nameof(BarColor2), out _)) s.BarColor2 = "";
                if (!doc.RootElement.TryGetProperty(nameof(Background), out _)) s.Background = BackgroundMode.Wallpaper;
                return s.Clamp();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Write($"Settings unreadable, using defaults: {ex.Message}");
        }
        return new AppSettings().Clamp();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>
/// Which monitors Pulsewall draws on. Screens are identified by device name, except the main
/// screen, which is stored as "primary" so the choice survives Windows renumbering displays.
/// </summary>
public static class ScreenChoice
{
    public const string Primary = "primary";

    /// <summary>
    /// How a chosen screen is remembered: "primary" for the main screen, otherwise its position
    /// ("at:-1920,0"). Windows renames screens (\\.\DISPLAY4 becomes \\.\DISPLAY8) when USB or
    /// DisplayLink monitors wake up, but they stay where they are on the desk.
    /// </summary>
    public static string IdOf(Screen s) => s.IsPrimary ? Primary : $"at:{s.Left},{s.Top}";

    public readonly record struct Screen(string DeviceName, bool IsPrimary, int Left, int Top);

    /// <summary>Rewrites old device-name choices ("\\.\DISPLAY4") as positions while that screen still exists.</summary>
    public static List<string> Upgrade(IReadOnlyList<Screen> screens, IReadOnlyCollection<string> chosen) =>
        chosen.Select(id => screens.FirstOrDefault(s => !s.IsPrimary && s.DeviceName == id) is { DeviceName: not null } s ? IdOf(s) : id)
              .Distinct().ToList();

    /// <summary>Indexes of the screens to cover; never empty while there is a screen.</summary>
    public static List<int> Select(IReadOnlyList<Screen> screens, IReadOnlyCollection<string> chosen, MonitorMode legacy)
    {
        var all = Enumerable.Range(0, screens.Count);
        List<int> picked = chosen.Count == 0
            ? (legacy == MonitorMode.All ? all.ToList() : all.Where(i => screens[i].IsPrimary).ToList())
            // Older settings stored the device name; still honour it while it exists.
            : all.Where(i => chosen.Contains(IdOf(screens[i])) || (!screens[i].IsPrimary && chosen.Contains(screens[i].DeviceName))).ToList();
        if (picked.Count == 0 && screens.Count > 0)
        {
            int primary = all.FirstOrDefault(i => screens[i].IsPrimary, 0);
            picked.Add(primary);
        }
        return picked;
    }
}
