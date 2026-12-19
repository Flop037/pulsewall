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
