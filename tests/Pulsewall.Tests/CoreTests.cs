using Pulsewall.Core;

namespace Pulsewall.Tests;

public class FftTests
{
    [Fact]
    public void PureSine_PeaksAtItsBin()
    {
        const int n = 1024, bin = 37;
        var re = new float[n];
        var im = new float[n];
        for (int i = 0; i < n; i++) re[i] = MathF.Sin(2 * MathF.PI * bin * i / n);
        Fft.Transform(re, im);

        int best = 0;
        float bestMag = 0;
        for (int k = 0; k < n / 2; k++)
        {
            float m = MathF.Sqrt(re[k] * re[k] + im[k] * im[k]);
            if (m > bestMag) { bestMag = m; best = k; }
        }
        Assert.Equal(bin, best);
        Assert.InRange(bestMag, n / 2f * 0.99f, n / 2f * 1.01f);
    }

    [Fact]
    public void RejectsNonPowerOfTwo() =>
        Assert.Throws<ArgumentException>(() => Fft.Transform(new float[100], new float[100]));
}

public class BandMapperTests
{
    [Theory]
    [InlineData(16, 44100)]
    [InlineData(64, 48000)]
    [InlineData(160, 48000)]
    public void Edges_AreIncreasingAndInRange(int bands, int rate)
    {
        var e = BandMapper.BandEdges(bands, 2048, rate);
        Assert.Equal(bands + 1, e.Length);
        for (int i = 1; i < e.Length; i++) Assert.True(e[i] >= e[i - 1]);
        Assert.All(e, x => Assert.InRange(x, 1, 1024));
    }

    [Fact]
    public void Map_TakesPeakPerBand()
    {
        var mags = new float[16];
        mags[5] = 0.7f;
        var edges = new[] { 1, 4, 8, 16 };
        var bands = new float[3];
        BandMapper.Map(mags, edges, bands);
        Assert.Equal([0f, 0.7f, 0f], bands);
    }
}

public class SpectrumAnalyzerTests
{
    static SpectrumAnalyzer WithSine(double hz, float amp, int rate = 48000)
    {
        var a = new SpectrumAnalyzer { SampleRate = rate, Clock = () => 1000 };
        var buf = new float[SpectrumAnalyzer.FftSize];
        for (int i = 0; i < buf.Length; i++) buf[i] = amp * (float)Math.Sin(2 * Math.PI * hz * i / rate);
        a.AddSamples(buf);
        return a;
    }

    [Fact]
    public void Sine_LightsUpTheMatchingBand()
    {
        var a = WithSine(1000, 0.5f);
        var levels = new float[64];
        a.Compute(levels);

        var edges = BandMapper.BandEdges(64, SpectrumAnalyzer.FftSize, 48000);
        int expected = Enumerable.Range(0, 64).First(b =>
            BandMapper.CenterHz(edges, b, SpectrumAnalyzer.FftSize, 48000) >= 1000) ;
        int loudest = Array.IndexOf(levels, levels.Max());
        Assert.InRange(loudest, expected - 1, expected);
        Assert.True(levels[loudest] > 0.8f);
        Assert.True(levels[5] < 0.2f, "low bands should stay quiet for a 1 kHz tone");
    }

    [Fact]
    public void StaleAudio_GivesSilence()
    {
        long now = 1000;
        var a = new SpectrumAnalyzer { Clock = () => now };
        a.AddSamples(Enumerable.Repeat(0.8f, 4096).ToArray());
        now += 1000; // a second without samples
        var levels = new float[32];
        a.Compute(levels);
        Assert.All(levels, l => Assert.Equal(0f, l));
        Assert.False(a.HasRecentAudio);
    }

    [Fact]
    public void Sensitivity_RaisesLevels()
    {
        var quiet = new float[32];
        var loud = new float[32];
        WithSine(500, 0.01f).Compute(quiet, 1.0);
        WithSine(500, 0.01f).Compute(loud, 3.0);
        Assert.True(loud.Max() > quiet.Max());
    }
}

public class BarSmootherTests
{
    [Fact]
    public void RisesFast_FallsSlowly_PeakHangs()
    {
        var s = new BarSmoother();
        for (int i = 0; i < 10; i++) s.Update([1f], 1 / 60f);
        Assert.True(s.Levels[0] > 0.9f);

        s.Update([0f], 1 / 60f);
        Assert.True(s.Levels[0] > 0.8f, "fall is gradual");
        Assert.True(s.Peaks[0] > 0.99f, "peak holds");

        for (int i = 0; i < 120; i++) s.Update([0f], 1 / 60f);
        Assert.True(s.IsAtRest);
    }
}

public class ClockFormatTests
{
    static readonly System.Globalization.CultureInfo Pl = new("pl-PL");
    static readonly System.Globalization.CultureInfo En = new("en-US");
    static readonly DateTime T = new(2026, 12, 19, 21, 7, 42, 300);

    [Fact]
    public void Time_RespectsStyleAnd24h()
    {
        Assert.Equal("21:07", ClockFormat.Time(T, ClockStyle.Stacked, true, Pl));
        Assert.Equal("21:07:42", ClockFormat.Time(T, ClockStyle.Mono, true, Pl));
        Assert.Equal("9:07", ClockFormat.Time(T, ClockStyle.Minimal, false, En));
        Assert.Equal("PM", ClockFormat.Suffix(T, false, En));
        Assert.Equal("", ClockFormat.Suffix(T, true, En));
    }

    [Fact]
    public void Date_IsLocalised_AndMinimalHasNone()
    {
        Assert.Equal("sobota, 19 grudnia", ClockFormat.Date(T, ClockStyle.Stacked, Pl));
        Assert.Equal("", ClockFormat.Date(T, ClockStyle.Minimal, Pl));
    }

    [Fact]
    public void NextTick_LandsOnTheBoundary()
    {
        Assert.Equal(705, ClockFormat.UntilNextTick(T, ClockStyle.Mono).TotalMilliseconds);
        Assert.Equal(17_705, ClockFormat.UntilNextTick(T, ClockStyle.Stacked).TotalMilliseconds);
    }
}

public class FullscreenTests
{
    static readonly Box Monitor = new(0, 0, 1920, 1080);

    [Fact]
    public void BorderlessWindowCoveringMonitor_IsFullscreen() =>
        Assert.True(Fullscreen.IsFullscreen(1, "UnityWndClass", new Box(0, 0, 1920, 1080), Monitor));

    [Fact]
    public void MaximisedWindowAboveTaskbar_IsNot() =>
        Assert.False(Fullscreen.IsFullscreen(2, "Chrome_WidgetWin_1", new Box(0, 0, 1920, 1032), Monitor));

    [Fact]
    public void Desktop_IsNot() =>
        Assert.False(Fullscreen.IsFullscreen(1, "Progman", new Box(0, 0, 1920, 1080), Monitor));

    [Fact]
    public void FullscreenOnAnUncoveredMonitor_DoesNotPause()
    {
        var left = new Box(-1920, -1, 0, 1079);
        Assert.False(Fullscreen.ShouldPause(5, "Chrome_WidgetWin_1", left, left, [Monitor]));
        Assert.True(Fullscreen.ShouldPause(5, "Chrome_WidgetWin_1", left, left, [Monitor, left]));
    }

    [Fact]
    public void GameOnOneOfTwoMonitors_KeepsTheOtherRunning()
    {
        var left = new Box(-1920, -1, 0, 1079);
        Assert.False(Fullscreen.AllCoveredHidden(left, [Monitor, left]));
        Assert.True(Fullscreen.AllCoveredHidden(Monitor, [Monitor]));
        Assert.False(Fullscreen.AllCoveredHidden(null, [Monitor]));
    }

    [Fact]
    public void D3DExclusive_IsFullscreen() =>
        Assert.True(Fullscreen.IsFullscreen(3, null, default, Monitor));
}

public class AppSettingsTests
{
    public AppSettingsTests() =>
        Log.PathName = Path.Combine(Path.GetTempPath(), "pulsewall-test-log.txt"); // keep the real app log clean

    [Fact]
    public void SaveLoad_RoundTrips()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pulsewall-test-{Guid.NewGuid():N}.json");
        try
        {
            var s = new AppSettings { BarCount = 96, BarColor = "#123ABC", NowPlayingCorner = Corner.BottomRight, Sensitivity = 2.5 };
            s.Save(path);
            var back = AppSettings.Load(path);
            Assert.Equal(96, back.BarCount);
            Assert.Equal("#123ABC", back.BarColor);
            Assert.Equal(Corner.BottomRight, back.NowPlayingCorner);
            Assert.Equal(2.5, back.Sensitivity);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Load_BadFile_GivesDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pulsewall-test-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{ not json");
        try { Assert.Equal(64, AppSettings.Load(path).BarCount); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void NewV2Fields_RoundTrip_AndOldFilesGetDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pulsewall-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "BarCount": 40 }"""); // an MVP-era file
            var old = AppSettings.Load(path);
            Assert.Equal(40, old.BarCount);
            Assert.Equal(VisualizerStyle.Bars, old.Style);
            Assert.True(old.ShowClock);
            Assert.True(old.AutoPauseFullscreen);

            old.Style = VisualizerStyle.Ring;
            old.ClockCorner = Corner.Center;
            old.Monitors = MonitorMode.All;
            old.Save(path);
            var back = AppSettings.Load(path);
            Assert.Equal(VisualizerStyle.Ring, back.Style);
            Assert.Equal(Corner.Center, back.ClockCorner);
            Assert.Equal(MonitorMode.All, back.Monitors);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Clamp_FixesNonsense()
    {
        var s = new AppSettings { BarCount = 5000, BarColor = "red", Sensitivity = double.NaN }.Clamp();
        Assert.Equal(160, s.BarCount);
        Assert.Equal("#FF6B35", s.BarColor);
        Assert.Equal(1, s.Sensitivity);
    }
}

public class V3SettingsTests
{
    public V3SettingsTests() =>
        Log.PathName = Path.Combine(Path.GetTempPath(), "pulsewall-test-log.txt");

    [Fact]
    public void V2File_KeepsItsLook_AndGetsPositionsFromCorners()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pulsewall-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "BarColor": "#9B5DE5", "ClockCorner": "TopLeft", "NowPlayingCorner": "BottomRight" }""");
            var s = AppSettings.Load(path);
            Assert.Equal("", s.BarColor2);                       // stays one colour
            Assert.Equal(BackgroundMode.Wallpaper, s.Background); // stays on the Windows wallpaper
            Assert.Equal(WidgetPos.FromCorner(Corner.TopLeft), s.ClockPos);
            Assert.Equal(WidgetPos.FromCorner(Corner.BottomRight), s.CardPos);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void FreshInstall_UsesAnimatedDarkBackdropAndGradient()
    {
        var s = AppSettings.Load(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.json"));
        Assert.Equal(BackgroundMode.Animated, s.Background);
        Assert.Equal(AppTheme.Dark, s.Theme);
        Assert.True(AppSettings.IsHexColor(s.BarColor2));
    }

    [Fact]
    public void V3Fields_RoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pulsewall-test-{Guid.NewGuid():N}.json");
        try
        {
            var s = new AppSettings
            {
                BarShape = BarShape.Blocks, RingShape = RingShape.Bloom, WaveShape = WaveShape.Mirrored,
                Theme = AppTheme.Light, ClockPos = new WidgetPos(0.5, 0.2), Screens = ["primary", @"\\.\DISPLAY2"],
                Mirror = true, Glow = true, BarColor2 = "#00BBF9",
            };
            s.Save(path);
            var back = AppSettings.Load(path);
            Assert.Equal(BarShape.Blocks, back.BarShape);
            Assert.Equal(RingShape.Bloom, back.RingShape);
            Assert.Equal(WaveShape.Mirrored, back.WaveShape);
            Assert.Equal(AppTheme.Light, back.Theme);
            Assert.Equal(new WidgetPos(0.5, 0.2), back.ClockPos);
            Assert.Equal(["primary", @"\\.\DISPLAY2"], back.Screens);
            Assert.True(back.Mirror && back.Glow);
            Assert.Equal("#00BBF9", back.BarColor2);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Clamp_FixesBadPositionsAndSecondColour()
    {
        var s = new AppSettings { ClockPos = new WidgetPos(double.NaN, 7), BarColor2 = "blue", Spacing = 3 }.Clamp();
        Assert.Equal(new WidgetPos(0.5, 1), s.ClockPos);
        Assert.Equal("", s.BarColor2);
        Assert.Equal(0.8, s.Spacing);
    }

    [Theory]
    [InlineData(0.03, 0.05)]  // hugging top-left
    [InlineData(0.97, 0.05)]  // hugging top-right
    [InlineData(0.5, 0.5)]    // centred
    [InlineData(0.9, 0.62)]
    public void Placement_RoundTrips(double x, double y)
    {
        var pos = new WidgetPos(x, y);
        var (left, top) = pos.Place(300, 150, 1920, 1040, 24);
        var back = WidgetPos.FromPlacement(left, top, 300, 150, 1920, 1040);
        var (l2, t2) = back.Place(300, 150, 1920, 1040, 24);
        Assert.Equal(left, l2, 6);
        Assert.Equal(top, t2, 6);
    }

    [Fact]
    public void Place_KeepsWidgetOnScreen()
    {
        var (left, top) = new WidgetPos(1, 1).Place(300, 150, 1920, 1040, 24);
        Assert.Equal(1920 - 300 - 24, left);
        Assert.Equal(1040 - 150 - 24, top);
    }

    static readonly List<ScreenChoice.Screen> TwoScreens = [new(@"\\.\DISPLAY1", false, -1920, 0), new(@"\\.\DISPLAY2", true, 0, 0)];

    [Fact]
    public void ScreenChoice_EmptyFollowsOldMode()
    {
        Assert.Equal([1], ScreenChoice.Select(TwoScreens, [], MonitorMode.Primary));
        Assert.Equal([0, 1], ScreenChoice.Select(TwoScreens, [], MonitorMode.All));
    }

    [Fact]
    public void ScreenChoice_PrimaryIdSurvivesRenumbering()
    {
        List<ScreenChoice.Screen> renumbered = [new(@"\\.\DISPLAY7", true, 0, 0), new(@"\\.\DISPLAY8", false, -1920, 0)];
        Assert.Equal([0], ScreenChoice.Select(renumbered, ["primary"], MonitorMode.All));
    }

    [Fact]
    public void ScreenChoice_SecondScreenOnly_AndFallsBackWhenItIsGone()
    {
        Assert.Equal([0], ScreenChoice.Select(TwoScreens, [@"\\.\DISPLAY1"], MonitorMode.Primary));
        List<ScreenChoice.Screen> unplugged = [new(@"\\.\DISPLAY2", true, 0, 0)];
        Assert.Equal([0], ScreenChoice.Select(unplugged, [@"\\.\DISPLAY1"], MonitorMode.Primary));
    }

    [Fact]
    public void ScreenChoice_SideScreenSurvivesRenaming()
    {
        // Chosen as the left screen; Windows later renames it from DISPLAY1 to DISPLAY8.
        var id = ScreenChoice.IdOf(TwoScreens[0]);
        List<ScreenChoice.Screen> renamed = [new(@"\\.\DISPLAY8", false, -1920, 0), new(@"\\.\DISPLAY9", true, 0, 0)];
        Assert.Equal([0], ScreenChoice.Select(renamed, [id], MonitorMode.Primary));
    }

    [Fact]
    public void ScreenChoice_UpgradesOldDeviceNames()
    {
        Assert.Equal(["at:-1920,0", "primary"], ScreenChoice.Upgrade(TwoScreens, [@"\\.\DISPLAY1", "primary"]));
        Assert.Equal([@"\\.\DISPLAY5"], ScreenChoice.Upgrade(TwoScreens, [@"\\.\DISPLAY5"])); // gone: left alone
    }
}

public class V4Tests
{
    [Fact]
    public void Presets_CoverCornersEdgesAndCentre()
    {
        Assert.Equal(new WidgetPos(0.03, 0.05), WidgetPos.Preset(0, 0));
        Assert.Equal(new WidgetPos(0.5, 0.5), WidgetPos.Preset(1, 1));
        Assert.Equal(new WidgetPos(0.97, 0.7), WidgetPos.Preset(2, 2, 0.7));
    }

    [Fact]
    public void BottomRow_SitsAboveTheBars_ButNotForCentredStyles()
    {
        var s = new AppSettings { Style = VisualizerStyle.Bars, HeightPercent = 26 };
        Assert.Equal(0.625, s.BottomRowY, 3); // bars get 1.25x the slider height
        s.Style = VisualizerStyle.Orb;
        Assert.Equal(0.95, s.BottomRowY);
    }

    [Theory]
    [InlineData(VisualizerStyle.Ring, true)]
    [InlineData(VisualizerStyle.Orb, true)]
    [InlineData(VisualizerStyle.Orbit, true)]
    [InlineData(VisualizerStyle.Mountains, false)]
    [InlineData(VisualizerStyle.Strings, false)]
    public void CentredStyles(VisualizerStyle style, bool centred) => Assert.Equal(centred, style.IsCentred());
}

public class V5Tests
{
    [Fact]
    public void Countdown_Formats()
    {
        var now = new DateTime(2026, 12, 19, 10, 0, 0);
        Assert.Equal("12 d 14:00", WidgetText.Countdown(now, new DateTime(2027, 1, 1)));
        Assert.Equal("01:02:03", WidgetText.Countdown(now, now.AddHours(1).AddMinutes(2).AddSeconds(3)));
        Assert.Equal("Now", WidgetText.Countdown(now, now.AddSeconds(-1)));
    }

    [Fact]
    public void MonthGrid_StartsOnTheRightWeekday()
    {
        // 1 December 2026 is a Tuesday.
        var g = WidgetText.MonthGrid(2026, 12, DayOfWeek.Monday);
        Assert.Equal(0, g[0, 0]);
        Assert.Equal(1, g[0, 1]);
        Assert.Equal(31, g[4, 3]);
    }

    [Fact]
    public void Cpu_Busy() => Assert.Equal(0.75, WidgetText.CpuBusy(0, 0, 0, 25, 60, 40), 3);

    [Fact]
    public void MidStrip_ForStringsAndCentredWaves()
    {
        var s = new AppSettings { Style = VisualizerStyle.Wave, WaveShape = WaveShape.Filled };
        Assert.False(s.MidStrip);
        s.WaveShape = WaveShape.Line;
        Assert.True(s.MidStrip);
        s.Style = VisualizerStyle.Strings;
        Assert.True(s.MidStrip);
        Assert.Equal(0.95, s.BottomRowY);
    }

    [Fact]
    public void Extras_GetIdsAndStackedPositions()
    {
        var s = new AppSettings { Extras = [new WidgetItem { Kind = WidgetKind.Note, Id = "" }, new WidgetItem { Kind = WidgetKind.Calendar }] };
        s.Clamp();
        Assert.False(string.IsNullOrEmpty(s.Extras[0].Id));
        Assert.NotEqual(s.Extras[0].Pos, s.Extras[1].Pos);
    }

    [Fact]
    public void CustomPalettes_RoundTrip()
    {
        var path = Path.GetTempFileName();
        try
        {
            var s = new AppSettings { CustomPalettes = [new Palette("Mine", "#112233", "#445566")] };
            s.Save(path);
            Assert.Equal("Mine", AppSettings.Load(path).CustomPalettes.Single().Name);
        }
        finally { File.Delete(path); }
    }
}


public class SavedLayoutTests
{
    [Fact]
    public void SaveThenLoad_RestoresPositions_AndLeavesNewWidgetsAlone()
    {
        var s = new AppSettings { Extras = [new WidgetItem { Kind = WidgetKind.Note, Id = "a" }] };
        s.Clamp();
        s.ClockPos = new WidgetPos(0.1, 0.1);
        s.Extras[0].Pos = new WidgetPos(0.2, 0.3);
        var saved = SavedLayout.Capture("Work", s);

        s.ClockPos = new WidgetPos(0.9, 0.9);
        s.Extras[0].Pos = new WidgetPos(0.8, 0.8);
        s.Extras.Add(new WidgetItem { Kind = WidgetKind.Battery, Id = "b", Pos = new WidgetPos(0.5, 0.5) });
        saved.ApplyTo(s);

        Assert.Equal(new WidgetPos(0.1, 0.1), s.ClockPos);
        Assert.Equal(new WidgetPos(0.2, 0.3), s.Extras[0].Pos);
        Assert.Equal(new WidgetPos(0.5, 0.5), s.Extras[1].Pos);
    }

    [Fact]
    public void Layouts_SurviveSaveAndLoad()
    {
        var path = Path.GetTempFileName();
        try
        {
            var s = new AppSettings();
            s.Clamp();
            s.Layouts.Add(SavedLayout.Capture("Gaming", s));
            s.Save(path);
            var back = AppSettings.Load(path);
            Assert.Equal("Gaming", back.Layouts.Single().Name);
            Assert.Equal(s.ClockPos, back.Layouts[0].ClockPos);
        }
        finally { File.Delete(path); }
    }
}

public class ColourAndBuilderTests
{
    [Fact]
    public void OldPairOfColours_BecomesALists_AndBackgroundStartsTheSame()
    {
        var s = new AppSettings { BarColor = "#112233", BarColor2 = "#445566" };
        s.Clamp();
        Assert.Equal(["#112233", "#445566"], s.Colors);
        Assert.Equal(s.Colors, s.BackdropColors);
        Assert.NotSame(s.Colors, s.BackdropColors);
    }

    [Fact]
    public void Colours_AreCappedAtFive_AndInvalidOnesDropped()
    {
        var s = new AppSettings { Colors = ["#111111", "nope", "#222222", "#333333", "#444444", "#555555", "#666666"] };
        s.Clamp();
        Assert.Equal(5, s.Colors.Count);
        Assert.DoesNotContain("nope", s.Colors);
    }

    [Fact]
    public void OldCustomPalette_FromTo_StillLoads()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{ "CustomPalettes": [ { "Name": "Old", "From": "#AA0000", "To": "#0000AA" } ] }""");
            var s = AppSettings.Load(path);
            Assert.Equal(["#AA0000", "#0000AA"], s.CustomPalettes.Single().Colors);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Tokens_Expand()
    {
        var v = new WidgetText.Values(new DateTime(2026, 12, 19, 9, 5, 7), true, "Song", "Band", 0.42, 3.25, 16, null);
        var c = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal("09:05 · Song - Band", WidgetText.Expand("{time} · {song} - {artist}", v, c));
        Assert.Equal("CPU 42% no battery Good morning", WidgetText.Expand("CPU {cpu} {battery} {greeting}", v, c));
        Assert.Equal("{unknown}", WidgetText.Expand("{unknown}", v, c));
    }
}

public class ConnectedWidgetTests
{
    const string Ics = """
BEGIN:VCALENDAR
BEGIN:VEVENT
UID:a
DTSTART;TZID=Europe/Berlin:20261221T170000
SUMMARY:Team sync\, room 2
END:VEVENT
BEGIN:VEVENT
UID:b
DTSTART;VALUE=DATE:20261224
SUMMARY:Christmas Eve
END:VEVENT
BEGIN:VEVENT
UID:c
DTSTART;TZID=Europe/Berlin:20261201T080000
RRULE:FREQ=WEEKLY;BYDAY=MO,WE
EXDATE;TZID=Europe/Berlin:20261223T080000
SUMMARY:Gym
END:VEVENT
BEGIN:VEVENT
UID:d
DTSTART:20261220T100000Z
SUMMARY:Cancelled thing
STATUS:CANCELLED
END:VEVENT
BEGIN:VEVENT
UID:e
DTSTART;TZID=Europe/Berlin:20251101T090000
RRULE:FREQ=DAILY;COUNT=3
SUMMARY:Long over
END:VEVENT
END:VCALENDAR
""";

    [Fact]
    public void Ics_UpcomingEvents_InOrder()
    {
        // Compare in Berlin wall time so the test passes on any PC time zone.
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        DateTime W(int d, int h) => TimeZoneInfo.ConvertTime(new DateTime(2026, 12, d, h, 0, 0), tz, TimeZoneInfo.Local);
        var now = W(19, 12);
        var list = Ical.Upcoming(Ics, now, days: 10, max: 10);
        Assert.Equal(["Gym", "Team sync, room 2", "Christmas Eve", "Gym"], list.Select(e => e.Title));
        Assert.Equal(W(21, 8), list[0].Start);          // Monday gym
        Assert.Equal(W(21, 17), list[1].Start);
        Assert.True(list[2].AllDay);
        Assert.Equal(W(28, 8), list[3].Start);          // Wednesday 23rd is excluded
    }

    [Fact]
    public void Ics_MonthlyNthWeekday()
    {
        var occ = Ical.Occurrences(new DateTime(2026, 1, 9, 18, 0, 0), "FREQ=MONTHLY;BYDAY=2FR;COUNT=3", DateTime.MaxValue).ToList();
        Assert.Equal([new DateTime(2026, 1, 9, 18, 0, 0), new DateTime(2026, 2, 13, 18, 0, 0), new DateTime(2026, 3, 13, 18, 0, 0)], occ);
    }

    [Fact]
    public void Weather_ParsesOpenMeteo()
    {
        const string json = """{"current":{"temperature_2m":-1.4,"weather_code":71,"wind_speed_10m":12.5,"is_day":0},"daily":{"time":["2026-12-19","2026-12-20"],"weather_code":[71,3],"temperature_2m_max":[0.5,2.0],"temperature_2m_min":[-3.0,-1.0]}}""";
        var w = Weather.ParseForecast(json);
        Assert.Equal(-1.4, w.Temperature);
        Assert.False(w.IsDay);
        Assert.Equal(2, w.Days.Count);
        Assert.Equal("Snow", Weather.Describe(w.Code));
        var place = Weather.ParsePlace("""{"results":[{"name":"Berlin","latitude":52.52,"longitude":13.41,"country":"Germany"}]}""");
        Assert.Equal("Berlin, Germany", place!.Name);
        Assert.Null(Weather.ParsePlace("""{"generationtime_ms":0.5}"""));
    }

    [Fact]
    public void LauncherAndPlayer_AreInteractive()
    {
        Assert.True(WidgetKind.Launcher.IsInteractive());
        Assert.True(WidgetKind.Player.IsInteractive());
        Assert.False(WidgetKind.Weather.IsInteractive());
    }
}

public class ScaleTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.2, 0.5)]
    [InlineData(1.37, 1.37)]
    [InlineData(5, 2)]
    public void Scale_IsKeptBetweenHalfAndDouble(double input, double expected) => Assert.Equal(expected, AppSettings.ClampScale(input));
}
