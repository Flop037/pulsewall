using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Pulsewall.Audio;
using Pulsewall.Core;
using Pulsewall.Media;
using Pulsewall.Settings;
using Pulsewall.Wallpaper;

namespace Pulsewall;

/// <summary>Wires audio → analyzer → bars, media session → card, tray → settings.</summary>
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
    SettingsWindow? _settingsWindow;
    DispatcherTimer? _wakeTimer, _saveTimer;
    TrackInfo? _track;
    float[] _raw = [];
    bool _rendering;
    int _frames;
    double _lastFrame;

    public void Start()
    {
        _settings = AppSettings.Load(_settingsPath);
        var dispatcher = Application.Current.Dispatcher;

        _host = new DesktopHost(() =>
        {
            var w = new WallpaperWindow();
            w.ApplySettings(_settings);
            w.SetTrack(_track);
            return w;
        });
        _host.Start();

        _audio = new AudioService(_analyzer);
        if (!_settings.Paused) _audio.Start();

        _nowPlaying = new NowPlayingService(dispatcher);
        _nowPlaying.TrackChanged += t =>
        {
            _track = t;
            _host?.Window?.SetTrack(t);
        };
        _ = _nowPlaying.StartAsync();

        _tray = new TrayIcon(OpenSettings, SetPaused, () => Application.Current.Shutdown(), _settings.Paused);

        // Rendering only runs while there is sound (or bars are still falling), so idle CPU is ~0.
        _wakeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _wakeTimer.Tick += (_, _) =>
        {
            if (!_rendering && !_settings.Paused && _analyzer.HasRecentAudio) StartRendering();
        };
        _wakeTimer.Start();

        if (Environment.GetEnvironmentVariable("PULSEWALL_DIAG") == "1")
        {
            Log.Write($"diag renderTier={RenderCapability.Tier >> 16} cores={Environment.ProcessorCount}");
            var diag = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            diag.Tick += (_, _) =>
            {
                var w = _host?.Window;
                Log.Write($"diag rendering={_rendering} recentAudio={_analyzer.HasRecentAudio} samples={_analyzer.SamplesReceived} " +
                          $"peak={_analyzer.RecentPeak:0.0000} raw={(_raw.Length > 0 ? _raw.Max() : 0):0.00} " +
                          $"bars={(_smoother.Levels.Length > 0 ? _smoother.Levels.Max() : 0):0.00} frames={_frames} " +
                          $"win={w?.ActualWidth:0}x{w?.ActualHeight:0} vis={w?.Bars.ActualWidth:0}x{w?.Bars.ActualHeight:0}");
                _frames = 0;
            };
            diag.Start();
        }

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };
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
        _host?.Window?.Bars.SetFrame(_smoother.Levels, _smoother.Peaks);

        if (_smoother.IsAtRest && !_analyzer.HasRecentAudio) StopRendering();
    }

    void OpenSettings()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(_settings, OnSettingsChanged);
        _settingsWindow.Closed += (_, _) => { _settingsWindow = null; Save(); };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    void SetPaused(bool paused)
    {
        if (_settings.Paused == paused) return;
        _settings.Paused = paused;
        OnSettingsChanged();
        _settingsWindow?.SyncPaused(paused);
    }

    void OnSettingsChanged()
    {
        _settings.Clamp();
        _host?.Window?.ApplySettings(_settings);
        _tray?.SetPaused(_settings.Paused);
        if (_settings.Paused)
        {
            _audio?.Stop();
            StopRendering();
            _host?.Window?.Bars.SetFrame([], []);
        }
        else
        {
            _audio?.Start();
        }
        _saveTimer?.Stop();
        _saveTimer?.Start();
    }

    void Save()
    {
        try { _settings.Save(_settingsPath); }
        catch (Exception ex) { Log.Write($"Saving settings failed: {ex.Message}"); }
    }

    public void Dispose()
    {
        StopRendering();
        _wakeTimer?.Stop();
        if (_saveTimer?.IsEnabled == true) { _saveTimer.Stop(); Save(); }
        _settingsWindow?.Close();
        _audio?.Dispose();
        _nowPlaying?.Dispose();
        _host?.Dispose();
        _tray?.Dispose();
    }
}
