using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Pulsewall.Audio;
using Pulsewall.Core;
using Pulsewall.Media;
using Pulsewall.Settings;
using Pulsewall.SystemIntegration;
using Pulsewall.Wallpaper;

namespace Pulsewall;

/// <summary>
/// Wires audio → analyzer → visualizer, media session → card, tray → settings,
/// full-screen watcher → auto-pause, and keeps every monitor's window in step.
/// </summary>
public sealed class AppController : IDisposable
{
    readonly string _settingsPath = AppSettings.DefaultPath;
    readonly SpectrumAnalyzer _analyzer = new();
    readonly BarSmoother _smoother = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    AppSettings _settings = new();
    AudioService? _audio;
    NowPlayingService? _nowPlaying;
    DesktopHost? _host;
    TrayIcon? _tray;
    FullscreenWatcher? _fullscreen;
    SettingsWindow? _settingsWindow;
    DispatcherTimer? _wakeTimer, _saveTimer;
    TrackInfo? _track;
    float[] _raw = [];
    bool _rendering, _lastAutostart;
    int _frames;
    double _lastFrame;

    static Box BoxOf(WallpaperWindow w) =>
        new(w.MonitorBounds.Left, w.MonitorBounds.Top, w.MonitorBounds.Right, w.MonitorBounds.Bottom);

    List<Box> CoveredMonitors() => (_host?.Windows ?? []).Select(BoxOf).ToList();

    /// <summary>Monitor hidden behind a full-screen app (only counts when auto-pause is on).</summary>
    Box? HiddenMonitor => _settings.AutoPauseFullscreen ? _fullscreen?.FullscreenMonitor : null;

    bool IsHidden(WallpaperWindow w) => HiddenMonitor is { } m && BoxOf(w) == m;

    /// <summary>Paused by the user, or every covered monitor is behind a full-screen app.</summary>
    bool EffectivelyPaused => _settings.Paused || Fullscreen.AllCoveredHidden(HiddenMonitor, CoveredMonitors());

    public void Start()
    {
        _settings = AppSettings.Load(_settingsPath);
        _settings.Screens = ScreenChoice.Upgrade(System.Windows.Forms.Screen.AllScreens
            .Select(x => new ScreenChoice.Screen(x.DeviceName, x.Primary, x.Bounds.Left, x.Bounds.Top)).ToList(), _settings.Screens);
        // The registry is the truth for autostart (the user may have changed it in Task Manager).
        _settings.StartWithWindows = Autostart.IsEnabled();
        _lastAutostart = _settings.StartWithWindows;
        Autostart.RefreshPathIfEnabled();

        _host = new DesktopHost((bounds, virt, work) =>
        {
            var w = new WallpaperWindow(bounds, virt, work);
            w.ApplySettings(_settings);
            w.SetTrack(_track);
            return w;
        }, _settings.Screens, _settings.Monitors);
        _host.Start();

        _audio = new AudioService(_analyzer);

        _nowPlaying = new NowPlayingService(Application.Current.Dispatcher);
        _nowPlaying.TrackChanged += t =>
        {
            _track = t;
            ForEachWindow(w => w.SetTrack(t));
        };
        _ = _nowPlaying.StartAsync();

        _fullscreen = new FullscreenWatcher(CoveredMonitors);
        _fullscreen.Changed += ApplyPauseState;
        if (_settings.AutoPauseFullscreen) _fullscreen.Start();

        _tray = new TrayIcon(OpenSettings, OnTrayToggle, () => Application.Current.Shutdown(), Current);

        // Rendering only runs while there is sound (or bars are still falling), so idle CPU is ~0.
        _wakeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _wakeTimer.Tick += (_, _) =>
        {
            if (!_rendering && !EffectivelyPaused && _analyzer.HasRecentAudio) StartRendering();
        };
        _wakeTimer.Start();

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };

        ApplyPauseState();
        if (Environment.GetEnvironmentVariable("PULSEWALL_DIAG") == "1") StartDiagnostics();
    }

    void ForEachWindow(Action<WallpaperWindow> action)
    {
        if (_host == null) return;
        foreach (var w in _host.Windows) action(w);
    }

    void StartRendering()
    {
        if (_rendering) return;
        _rendering = true;
        _lastFrame = _clock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering += OnFrame;
    }

    void StopRendering()
    {
        if (!_rendering) return;
        _rendering = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        _frames++;
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)(now - _lastFrame);
        _lastFrame = now;

        if (_raw.Length != _settings.BarCount) _raw = new float[_settings.BarCount];
        _analyzer.Compute(_raw, _settings.Sensitivity);
        _smoother.Update(_raw, dt);
        double bass = Bass(_smoother.Levels);
        ForEachWindow(w =>
        {
            if (IsHidden(w)) return;
            w.Visualizer.SetFrame(_smoother.Levels, _smoother.Peaks);
            w.Pulse(bass);
        });

        if (_smoother.IsAtRest && !_analyzer.HasRecentAudio) StopRendering();
    }

    /// <summary>Average of the lowest eighth of the bands.</summary>
    static double Bass(float[] levels)
    {
        int n = Math.Max(1, levels.Length / 8);
        double sum = 0;
        for (int i = 0; i < n && i < levels.Length; i++) sum += levels[i];
        return sum / n;
    }

    /// <summary>Starts or stops capture and drawing to match user pause + full-screen state.</summary>
    void ApplyPauseState()
    {
        // The backdrop keeps drifting while only the visualizer is paused, but not behind a full-screen app.
        ForEachWindow(w => w.SetBackdropRunning(!IsHidden(w)));
        if (EffectivelyPaused)
        {
            _audio?.Stop();
            StopRendering();
            ForEachWindow(w => w.Visualizer.SetFrame([], []));
        }
        else
        {
            _audio?.Start();
            // A monitor behind a full-screen app gets an empty frame and is skipped until it's visible again.
            ForEachWindow(w =>
            {
                if (IsHidden(w)) w.Visualizer.SetFrame([], []);
            });
        }
    }

    public void OpenSettings()
    {
        if (_settingsWindow != null)
        {
            BringToFront(_settingsWindow);
            return;
        }
        _settingsWindow = new SettingsWindow(_settings, OnSettingsChanged);
        _settingsWindow.Closed += (_, _) => { _settingsWindow = null; Save(); };
        _settingsWindow.Show();
        BringToFront(_settingsWindow);
    }

    /// <summary>Windows won't let a background app take focus; briefly going topmost still puts it in front.</summary>
    static void BringToFront(Window w)
    {
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Topmost = true;
        w.Activate();
        w.Topmost = false;

        // Windows may still refuse (another app has focus). Borrow that app's input queue for a moment,
        // which is allowed to move focus, then let go.
        var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        var fg = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || fg == hwnd) return;
        uint fgThread = GetWindowThreadProcessId(fg, IntPtr.Zero), me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        try
        {
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(me, fgThread, false);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr pid);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    bool Current(TrayToggle t) => t switch
    {
        TrayToggle.Clock => _settings.ShowClock,
        TrayToggle.NowPlaying => _settings.ShowNowPlaying,
        _ => _settings.Paused,
    };

    void OnTrayToggle(TrayToggle t, bool on)
    {
        switch (t)
        {
            case TrayToggle.Clock: _settings.ShowClock = on; break;
            case TrayToggle.NowPlaying: _settings.ShowNowPlaying = on; break;
            default: _settings.Paused = on; break;
        }
        OnSettingsChanged();
        _settingsWindow?.Reload();
    }

    void OnSettingsChanged()
    {
        _settings.Clamp();
        _host?.SetScreens(_settings.Screens, _settings.Monitors); // rebuilds windows if it changed
        ForEachWindow(w => w.ApplySettings(_settings));
        foreach (var t in Enum.GetValues<TrayToggle>()) _tray?.Sync(t, Current(t));

        if (_settings.StartWithWindows != _lastAutostart)
        {
            Autostart.Set(_settings.StartWithWindows);
            _lastAutostart = _settings.StartWithWindows;
        }

        if (_settings.AutoPauseFullscreen) _fullscreen?.Start();
        else _fullscreen?.Stop();

        ApplyPauseState();
        _saveTimer?.Stop();
        _saveTimer?.Start();
    }

    void Save()
    {
        try { _settings.Save(_settingsPath); }
        catch (Exception ex) { Log.Write($"Saving settings failed: {ex.Message}"); }
    }

    void StartDiagnostics()
    {
        Log.Write($"diag renderTier={RenderCapability.Tier >> 16} cores={Environment.ProcessorCount}");
        var diag = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        diag.Tick += (_, _) =>
        {
            var windows = _host?.Windows ?? [];
            string sizes = string.Join(" ", windows.Select(w =>
                $"[{w.MonitorBounds.Width}x{w.MonitorBounds.Height}@{w.MonitorBounds.X},{w.MonitorBounds.Y} vis={w.Visualizer.ActualWidth:0}x{w.Visualizer.ActualHeight:0}{(IsHidden(w) ? " HIDDEN" : "")}]"));
            Log.Write($"diag rendering={_rendering} paused={EffectivelyPaused} " +
                      $"recentAudio={_analyzer.HasRecentAudio} peak={_analyzer.RecentPeak:0.000} " +
                      $"bars={(_smoother.Levels.Length > 0 ? _smoother.Levels.Max() : 0):0.00} frames={_frames} style={_settings.Style} {sizes}");
            _frames = 0;
        };
        diag.Start();
    }

    public void Dispose()
    {
        StopRendering();
        _wakeTimer?.Stop();
        if (_saveTimer?.IsEnabled == true) { _saveTimer.Stop(); Save(); }
        _settingsWindow?.Close();
        _fullscreen?.Dispose();
        _audio?.Dispose();
        _nowPlaying?.Dispose();
        _host?.Dispose();
        _tray?.Dispose();
    }
}
