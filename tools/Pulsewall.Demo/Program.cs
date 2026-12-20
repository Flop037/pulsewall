// Pulsewall demo renderer: plays a made-up beat through the real visualizer, backdrop and widgets
// off-screen (a hidden window that is never shown), and writes a video plus screenshots.
//   dotnet run --project tools/Pulsewall.Demo -- <output folder> <path to ffmpeg.exe>
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pulsewall.Core;
using Pulsewall.Media;
using Pulsewall.Render;
using Pulsewall.Wallpaper;
using Drawing = System.Drawing;

namespace Pulsewall.Demo;

static class Program
{
    const int W = 1920, H = 1080, Fps = 60, Rate = 48000;

    [STAThread]
    static int Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : "demo-out";
        string ffmpeg = args.Length > 1 ? args[1] : "ffmpeg";
        Directory.CreateDirectory(outDir);
        // English dates for an English-speaking audience, whatever this PC's language is.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage("en-GB")));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int code = 0;
        app.Startup += async (_, _) =>
        {
            try { await Run(outDir, ffmpeg); }
            catch (Exception ex) { Console.Error.WriteLine(ex); code = 1; }
            app.Shutdown();
        };
        app.Run();
        return code;
    }

    record Scene(double Start, string Shot, Action<AppSettings> Setup);

    static List<WidgetItem> _orbWidgets = [];

    static Scene[] Scenes()
    {
        static AppSettings Base(AppSettings s, string[] colors, BackdropStyle backdrop)
        {
            s.Colors = [.. colors];
            s.BackdropColors = [.. colors];
            s.BackdropStyle = backdrop;
            s.Background = BackgroundMode.Animated;
            s.Theme = AppTheme.Dark;
            s.ShowNowPlaying = false;
            s.ShowClock = true;
            s.Use24Hour = true;
            return s;
        }
        return
        [
            new(0, "bars", s =>
            {
                Base(s, ["#00F5D4", "#9B5DE5", "#F15BB5"], BackdropStyle.Aurora);
                s.Style = VisualizerStyle.Bars; s.BarCount = 72; s.HeightPercent = 30;
                s.ClockStyle = ClockStyle.Stacked; s.ClockPos = new(0.04, 0.07);
                s.ShowNowPlaying = true; s.CardPos = new(0.96, 0.07);
            }),
            new(6, "ring", s =>
            {
                Base(s, ["#7B2FF7", "#FF5F6D", "#FFC371"], BackdropStyle.Glow);
                s.Style = VisualizerStyle.Ring; s.RingShape = RingShape.Spokes; s.BarCount = 64; s.HeightPercent = 26;
                s.RingPos = new(0.5, 0.5);
                s.ClockStyle = ClockStyle.Minimal; s.ClockPos = new(0.5, 0.5);
            }),
            new(12, "orb", s =>
            {
                Base(s, ["#9B5DE5", "#F15BB5"], BackdropStyle.Dust);
                s.Style = VisualizerStyle.Orb; s.HeightPercent = 30; s.RingPos = new(0.62, 0.5);
                s.ClockStyle = ClockStyle.Stacked; s.ClockPos = new(0.05, 0.08);
                s.Extras = _orbWidgets;
            }),
            new(18, "mountains", s =>
            {
                Base(s, ["#3DDC97", "#00BBF9", "#9B5DE5"], BackdropStyle.Aurora);
                s.Style = VisualizerStyle.Mountains; s.BarCount = 64; s.HeightPercent = 34;
                s.ClockStyle = ClockStyle.Stacked; s.ClockPos = new(0.5, 0.1); // no seconds: the render runs slower than real time
            }),
            new(24, "strings", s =>
            {
                Base(s, ["#FFD60A", "#FF7B00", "#E5383B"], BackdropStyle.Gradient);
                s.Style = VisualizerStyle.Strings; s.BarCount = 64; s.HeightPercent = 30;
                s.ClockStyle = ClockStyle.Minimal; s.ClockPos = new(0.04, 0.07);
                s.ShowNowPlaying = true; s.CardPos = new(0.96, 0.07);
            }),
        ];
    }

    const double Length = 30;

    static async Task Run(string outDir, string ffmpeg)
    {
        var mono = Beat.Make(Length, Rate);
        string wav = Path.Combine(outDir, "beat.wav");
        Beat.WriteWav(wav, mono, Rate);

        _orbWidgets =
        [
            new() { Kind = WidgetKind.Weather, Place = "London, United Kingdom", Latitude = 51.5085, Longitude = -0.1257, Pos = new(0.05, 0.34) },
            new() { Kind = WidgetKind.Countdown, Text = "New Year", Target = new DateTime(DateTime.Now.Year + 1, 1, 1), Pos = new(0.05, 0.57) },
            new() { Kind = WidgetKind.Calendar, Pos = new(0.05, 0.94) },
        ];

        var bounds = new Drawing.Rectangle(0, 0, W, H);
        var win = new WallpaperWindow(bounds, bounds, bounds);
        var root = (FrameworkElement)win.Content;
        win.Content = null;
        var stage = new Border { Width = W, Height = H, Background = Brushes.Black, Child = root };

        // A hidden window gives the widgets a real presentation source (so Loaded and layout run) without showing anything.
        var source = new HwndSource(new HwndSourceParameters("Pulsewall demo")
        {
            Width = W, Height = H, PositionX = -32000, PositionY = -32000,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, not WS_VISIBLE
            ExtendedWindowStyle = 0x80 | 0x08000000,  // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
        }) { RootVisual = stage };

        var track = new TrackInfo("Night Drive", "Pulsewall demo beat", Cover(), true, "Demo");
        win.SetTrack(track);

        // Warm up the weather widget: apply the scene that has it and give the fetch a few seconds.
        Apply(win, Scenes()[2]);
        for (int i = 0; i < 80; i++) await Task.Delay(50);

        var analyzer = new SpectrumAnalyzer { SampleRate = Rate };
        long fakeMs = 0;
        analyzer.Clock = () => fakeMs;
        var smoother = new BarSmoother();

        var proc = Process.Start(new ProcessStartInfo(ffmpeg,
            $"-y -loglevel error -f rawvideo -pix_fmt bgra -s {W}x{H} -r {Fps} -i - -i \"{wav}\" " +
            $"-c:v libx264 -preset slow -crf 18 -pix_fmt yuv420p -c:a aac -b:a 192k -shortest -movflags +faststart \"{Path.Combine(outDir, string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PULSEWALL_DEMO_ONLY")) ? "pulsewall-demo.mp4" : "only.mp4")}\"")
        { RedirectStandardInput = true, UseShellExecute = false })!;
        var input = proc.StandardInput.BaseStream;

        var scenes = Scenes();
        // PULSEWALL_DEMO_ONLY=orb renders just that scene, for 8 seconds, to check how one style moves.
        var only = Environment.GetEnvironmentVariable("PULSEWALL_DEMO_ONLY");
        if (!string.IsNullOrEmpty(only)) scenes = [scenes.First(x => x.Shot == only) with { Start = 0 }];
        int sceneIndex = -1, fed = 0;
        float[] raw = [];
        var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        var pixels = new byte[W * H * 4];
        var clocks = new List<(AnimationClock Clock, TimeSpan Start)>();
        double sceneStart = 0;
        int frames = (int)((string.IsNullOrEmpty(only) ? Length : 8) * Fps);

        for (int f = 0; f < frames; f++)
        {
            double t = (double)f / Fps;
            int next = Array.FindLastIndex(scenes, s => s.Start <= t);
            if (next != sceneIndex)
            {
                sceneIndex = next;
                sceneStart = t;
                Apply(win, scenes[next]);
                raw = new float[win.Visualizer.Mode is VisualizerStyle.Orb ? 64 : CurrentBars];
                await Task.Yield();
                clocks = BackdropClocks(root);
            }

            // Feed the audio up to this frame, exactly like the live capture does.
            int until = Math.Min(mono.Length, (int)(t * Rate));
            if (until > fed) { fakeMs = (long)(t * 1000); analyzer.AddSamples(mono.AsSpan(fed, until - fed)); fed = until; }
            analyzer.Compute(raw, 1.0);
            smoother.Update(raw, 1f / Fps);
            VisualizerView.Now = () => t;
            win.Visualizer.SetFrame(smoother.Levels, smoother.Peaks);
            win.Pulse(Bass(smoother.Levels));
            foreach (var (clock, start) in clocks)
                clock.Controller?.SeekAlignedToLastTick(start + TimeSpan.FromSeconds(t - sceneStart), TimeSeekOrigin.BeginTime);

            await Dispatcher.Yield(DispatcherPriority.Background);
            stage.UpdateLayout();
            rtb.Clear();
            rtb.Render(stage);
            rtb.CopyPixels(pixels, W * 4, 0);
            input.Write(pixels);

            // A screenshot from each scene, on a kick, 3.5 s in.
            if (Math.Abs(t - (scenes[sceneIndex].Start + 3.5)) < 0.5 / Fps)
                SavePng(rtb, Path.Combine(outDir, $"pulsewall-{scenes[sceneIndex].Shot}.png"));
            if (f % Fps == 0) Console.WriteLine($"{t:0}s  max bar {(smoother.Levels.Length > 0 ? smoother.Levels.Max() : 0):0.00}");
        }
        input.Close();
        proc.WaitForExit();
        source.Dispose();
        win.Close();
        Console.WriteLine(proc.ExitCode == 0 ? "done" : $"ffmpeg failed ({proc.ExitCode})");
    }

    static int CurrentBars = 64;

    static void Apply(WallpaperWindow win, Scene scene)
    {
        var s = new AppSettings();
        scene.Setup(s);
        CurrentBars = s.BarCount;
        win.ApplySettings(s);
        win.SetBackdropRunning(false); // its clocks are moved by hand to video time
    }

    static List<(AnimationClock, TimeSpan)> BackdropClocks(DependencyObject root)
    {
        var backdrop = Find<Backdrop>(root)!;
        var field = typeof(Backdrop).GetField("_clocks", BindingFlags.NonPublic | BindingFlags.Instance)!;
        return ((List<AnimationClock>)field.GetValue(backdrop)!).Select(c => (c, c.CurrentTime ?? TimeSpan.Zero)).ToList();
    }

    static T? Find<T>(DependencyObject d) where T : DependencyObject
    {
        if (d is T hit) return hit;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (Find<T>(VisualTreeHelper.GetChild(d, i)) is { } found) return found;
        return null;
    }

    static double Bass(float[] levels)
    {
        int n = Math.Max(1, levels.Length / 8);
        double sum = 0;
        for (int i = 0; i < n && i < levels.Length; i++) sum += levels[i];
        return sum / n;
    }

    static BitmapSource Cover()
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x7B, 0x2F, 0xF7), Color.FromRgb(0xFF, 0x5F, 0x6D), 45), null, new Rect(0, 0, 300, 300));
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 255, 255, 255)), 10);
            for (int i = 0; i < 9; i++)
            {
                double h = 40 + 150 * Math.Abs(Math.Sin(i * 1.3));
                dc.DrawLine(pen, new Point(50 + i * 25, 230), new Point(50 + i * 25, 230 - h));
            }
        }
        var bmp = new RenderTargetBitmap(300, 300, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        return bmp;
    }

    static void SavePng(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}

/// <summary>A short original electronic loop: kick, clap, hats, bass, pad and an arpeggio, 120 bpm.</summary>
static class Beat
{
    public static float[] Make(double seconds, int rate)
    {
        int n = (int)(seconds * rate);
        var mix = new float[n];
        const double bpm = 120, beat = 60 / bpm, step = beat / 4;
        // Am - F - C - G, one bar each (MIDI root notes).
        int[][] chords = [[57, 60, 64], [53, 57, 60], [48, 52, 55], [55, 59, 62]];
        var rng = new Random(7);
        static double Hz(double midi) => 440 * Math.Pow(2, (midi - 69) / 12);

        double lpNoise = 0, lpPad = 0, lpBass = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / rate;
            double inBeat = t % beat, inStep = t % step;
            int beatNo = (int)(t / beat), stepNo = (int)(t / step), bar = beatNo / 4;
            var chord = chords[bar % 4];
            bool breakdown = t >= 22 && t < 24; // two bars without drums, then back in for the last scene
            double s = 0;

            // Kick on every beat: a falling sine with a short click; everything else ducks under it.
            double duck = 1;
            if (!breakdown)
            {
                double f = 45 + 110 * Math.Exp(-inBeat * 28);
                double phase = 2 * Math.PI * (45 * inBeat + 110 * (1 - Math.Exp(-inBeat * 28)) / 28);
                s += Math.Sin(phase) * Math.Exp(-inBeat * 5.5) * 1.0;
                duck = 0.35 + 0.65 * Math.Min(1, inBeat / 0.22);
                _ = f;
            }

            double noise = rng.NextDouble() * 2 - 1;
            lpNoise += (noise - lpNoise) * 0.25;
            double high = noise - lpNoise;
            if (!breakdown)
            {
                // Clap on 2 and 4.
                if (beatNo % 2 == 1) s += (lpNoise * 1.6 + high * 0.4) * Math.Exp(-inBeat * 16) * 0.55;
                // Hats on every 16th, louder on the off-beat 8th.
                double hatLevel = stepNo % 4 == 2 ? 0.32 : 0.12;
                s += high * Math.Exp(-inStep * 70) * hatLevel;
            }

            // Bass: root on the off-beat 8ths, a few harmonics through a soft filter.
            double inEighth = t % (beat / 2);
            bool offBeat = ((int)(t / (beat / 2))) % 2 == 1;
            if (!breakdown && offBeat)
            {
                double f = Hz(chord[0] - 24), b = 0;
                for (int h = 1; h <= 5; h++) b += Math.Sin(2 * Math.PI * f * h * t) / h;
                lpBass += (b - lpBass) * 0.3;
                s += lpBass * Math.Exp(-inEighth * 6) * 0.5;
            }

            // Pad: the chord, softly, swelling across the bar.
            double pad = 0;
            foreach (var note in chord)
            {
                double f = Hz(note);
                for (int h = 1; h <= 4; h++) pad += Math.Sin(2 * Math.PI * f * h * t * (1 + 0.002 * h)) / (h * 1.5);
            }
            lpPad += (pad - lpPad) * 0.08;
            s += lpPad * 0.09 * duck;

            // Arpeggio: chord notes two octaves up on 16ths.
            int arpNote = chord[stepNo % 3] + 12 + (stepNo % 6 >= 3 ? 12 : 0);
            double af = Hz(arpNote);
            double sq = Math.Sign(Math.Sin(2 * Math.PI * af * t)) * 0.5 + Math.Sin(2 * Math.PI * af * t) * 0.5;
            s += sq * Math.Exp(-inStep * 14) * 0.10 * duck;

            mix[i] = (float)s;
        }

        // Fade in and out a little, soft-clip, and normalise.
        float peak = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / rate;
            double fade = Math.Min(1, Math.Min(t / 0.05, (seconds - t) / 0.8));
            mix[i] = (float)Math.Tanh(mix[i] * 1.3 * fade);
            peak = Math.Max(peak, Math.Abs(mix[i]));
        }
        for (int i = 0; i < n; i++) mix[i] *= 0.85f / peak;
        return mix;
    }

    public static void WriteWav(string path, float[] mono, int rate)
    {
        using var w = new BinaryWriter(File.Create(path));
        int bytes = mono.Length * 2 * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes);
        foreach (var v in mono)
        {
            short sample = (short)Math.Clamp(v * 32767, -32768, 32767);
            w.Write(sample); w.Write(sample);
        }
    }
}

