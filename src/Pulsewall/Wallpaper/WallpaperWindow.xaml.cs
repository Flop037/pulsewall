using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Pulsewall.Core;
using Pulsewall.Media;
using Pulsewall.Render;
using Pulsewall.Widgets;
using Drawing = System.Drawing;

namespace Pulsewall.Wallpaper;

/// <summary>
/// One per covered monitor. Draws Pulsewall's animated backdrop (or a copy of the Windows wallpaper),
/// the visualizer, and the clock and now-playing card at their saved positions.
/// </summary>
public partial class WallpaperWindow : Window
{
    const double Edge = 24;

    // Negative margin cancels the clock's inner 24px padding (room for its shadow in the cached texture).
    readonly ClockWidget _clock = new() { Margin = new Thickness(-24, -24, -24, -6) };
    readonly NowPlayingCard _card = new();
    AppSettings _settings = new();
    Drawing.Rectangle _bounds, _virtual, _workArea;
    MonitorWallpaper? _wallpaper;
    BitmapSource? _image;
    Size _imagePixels;
    bool _wallpaperLoaded;

    public VisualizerView Visualizer => VisualizerElement;
    public Drawing.Rectangle MonitorBounds => _bounds;

    public WallpaperWindow(Drawing.Rectangle bounds, Drawing.Rectangle virtualScreen, Drawing.Rectangle workArea)
    {
        InitializeComponent();
        _bounds = bounds;
        _virtual = virtualScreen;
        _workArea = workArea;
        // The wallpaper never changes per frame: render it once into a cached texture.
        BackgroundLayer.CacheMode = new BitmapCache();
        RenderOptions.SetBitmapScalingMode(BackgroundImage, BitmapScalingMode.HighQuality);
        WidgetLayer.Children.Add(_clock);
        WidgetLayer.Children.Add(_card);

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Closed += (_, _) =>
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            ClosePinned();
        };
        SizeChanged += (_, _) => Relayout();
        DpiChanged += (_, _) => Relayout();
        // Widget sizes change with the time and the track: keep them at their anchor.
        _clock.SizeChanged += (_, _) => PlaceWidgets();
        _card.SizeChanged += (_, _) => PlaceWidgets();
    }

    void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.Desktop && _settings.Background == BackgroundMode.Wallpaper)
            Dispatcher.InvokeAsync(LoadWallpaper);
    }

    /// <summary>Closes the music player and launcher windows that belong to this wallpaper.</summary>
    public void ClosePinned()
    {
        foreach (var p in _players.Values)
        {
            try { p.Close(); } catch { /* already gone */ }
        }
        _players.Clear();
    }

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        var look = VisualizerView.LookOf(settings);
        Visualizer.Apply(look);
        Visualizer.Visibility = settings.Paused ? Visibility.Hidden : Visibility.Visible;

        bool animated = settings.Background == BackgroundMode.Animated;
        BackdropLayer.Visibility = animated ? Visibility.Visible : Visibility.Collapsed;
        BackgroundLayer.Visibility = animated ? Visibility.Collapsed : Visibility.Visible;
        BackdropLayer.Apply(Palettes.Parse(settings.BackdropColors), settings.Theme, settings.BackdropMotion, settings.BackdropStyle);
        BackdropLayer.SetRunning(animated);
        if (!animated && !_wallpaperLoaded) LoadWallpaper();

        _clock.Apply(settings.ClockStyle, settings.Use24Hour);
        _clock.SetTheme(settings.Theme);
        _clock.Visibility = settings.ShowClock ? Visibility.Visible : Visibility.Collapsed;
        _clock.Align(WidgetPos.AnchorOf(settings.ClockPos!.X) switch
        {
            0 => HorizontalAlignment.Left,
            1 => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        });
        _clock.LayoutTransform = Scaled(settings.ClockScale);
        _card.LayoutTransform = Scaled(settings.CardScale);
        _card.SetTheme(settings.Theme);
        _card.Enabled = settings.ShowNowPlaying;
        SyncExtras(settings, look.From);
        Relayout();
    }

    readonly Dictionary<string, ExtraWidget> _extras = [];
    readonly Dictionary<string, PinnedWindow> _players = [];

    static Transform Scaled(double scale) => Math.Abs(scale - 1) < 0.001 ? Transform.Identity : new ScaleTransform(scale, scale);

    /// <summary>Adds, updates and removes the user's extra widgets to match the settings.</summary>
    void SyncExtras(AppSettings settings, Color accent)
    {
        // Widgets that need clicks are separate small windows; everything else is drawn on the wallpaper.
        var pinned = settings.Extras.Where(e => e.Kind.IsInteractive()).ToDictionary(e => e.Id, e => e.Kind);
        foreach (var id in _players.Keys.Where(id => !pinned.ContainsKey(id)).ToList())
        {
            _players[id].Close();
            _players.Remove(id);
        }
        foreach (var item in settings.Extras.Where(e => e.Kind.IsInteractive()))
        {
            if (!_players.TryGetValue(item.Id, out var window))
            {
                window = item.Kind == WidgetKind.Launcher ? new LauncherWindow() : new PlayerWindow();
                window.SizeChanged += (_, _) => PlaceWidgets();
                window.Show();
                _players[item.Id] = window;
            }
            window.SetScale(item.Scale);
            if (window is PlayerWindow player)
            {
                player.Apply(settings.Theme, accent);
                player.SetTrack(_track);
            }
            else if (window is LauncherWindow launcher)
                launcher.Apply(item.Apps, settings.Theme, item.Card);
        }

        var wanted = settings.Extras.Where(e => !e.Kind.IsInteractive()).Select(e => e.Id).ToHashSet();
        foreach (var id in _extras.Keys.Where(id => !wanted.Contains(id)).ToList())
        {
            WidgetLayer.Children.Remove(_extras[id]);
            _extras.Remove(id);
        }
        foreach (var item in settings.Extras.Where(e => !e.Kind.IsInteractive()))
        {
            if (!_extras.TryGetValue(item.Id, out var widget))
            {
                widget = new ExtraWidget();
                widget.SetTrack(_track);
                widget.SizeChanged += (_, _) => PlaceWidgets();
                _extras[item.Id] = widget;
                WidgetLayer.Children.Add(widget);
            }
            widget.Apply(item, settings.Theme, accent, settings.Use24Hour);
            widget.LayoutTransform = Scaled(item.Scale);
        }
    }

    public void SetTrack(TrackInfo? track)
    {
        _track = track;
        _card.Show(track);
        foreach (var w in _extras.Values) w.SetTrack(track);
        foreach (var p in _players.Values.OfType<PlayerWindow>()) p.SetTrack(track);
    }

    TrackInfo? _track;

    /// <summary>Stops the backdrop's drift while a full-screen app hides this monitor.</summary>
    public void SetBackdropRunning(bool running) =>
        BackdropLayer.SetRunning(running && _settings.Background == BackgroundMode.Animated);

    /// <summary>Bass level for the backdrop to breathe with.</summary>
    public void Pulse(double bass)
    {
        if (_settings.BackdropReacts && _settings.Background == BackgroundMode.Animated) BackdropLayer.Pulse(bass);
    }

    double Scale => VisualTreeHelper.GetDpi(this).DpiScaleY;

    /// <summary>Usable height above the taskbar on this monitor, in WPF units.</summary>
    double Reserved => Math.Max(0, _bounds.Bottom - _workArea.Bottom) / Scale;

    void Relayout()
    {
        double s = Scale;
        double w = ActualWidth > 0 ? ActualWidth : _bounds.Width / s;
        double h = ActualHeight > 0 ? ActualHeight : _bounds.Height / s;
        double reserved = Reserved;
        double size = h * _settings.HeightPercent / 100.0;

        if (_settings.Style.IsCentred())
        {
            double usableH = h - reserved;
            double d = Math.Clamp(size * 2, 160, Math.Min(w, usableH) * 0.9);
            var pos = _settings.RingPos ?? new WidgetPos(0.5, 0.5);
            // The ring is centred on its point, but never pushed off the screen.
            double left = Math.Clamp(pos.X * w - d / 2, 0, Math.Max(0, w - d));
            double top = Math.Clamp(pos.Y * usableH - d / 2, 0, Math.Max(0, usableH - d));
            Visualizer.Width = d;
            Visualizer.Height = d;
            Visualizer.HorizontalAlignment = HorizontalAlignment.Left;
            Visualizer.VerticalAlignment = VerticalAlignment.Top;
            Visualizer.Margin = new Thickness(left, top, 0, 0);
        }
        else
        {
            Visualizer.Width = double.NaN;
            Visualizer.Height = h * _settings.StripShare;
            Visualizer.HorizontalAlignment = HorizontalAlignment.Stretch;
            // Strings runs through the middle of the usable area; the other strips sit on the taskbar.
            Visualizer.VerticalAlignment = _settings.MidStrip ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            Visualizer.Margin = new Thickness(0, 0, 0, reserved);
        }

        PlaceWidgets();
        if (_settings.Background == BackgroundMode.Wallpaper) LayoutBackground(w, h, s);
    }

    void PlaceWidgets()
    {
        double w = ActualWidth > 0 ? ActualWidth : _bounds.Width / Scale;
        double h = (ActualHeight > 0 ? ActualHeight : _bounds.Height / Scale) - Reserved;
        Place(_clock, _settings.ClockPos);
        Place(_card, _settings.CardPos);
        foreach (var item in _settings.Extras)
        {
            if (_extras.TryGetValue(item.Id, out var widget)) Place(widget, item.Pos);
            if (_players.TryGetValue(item.Id, out var player) && item.Pos != null && player.ActualWidth > 0)
            {
                // Same placement maths, then turned into screen pixels for the separate window.
                var (left, top) = item.Pos.Place(player.ActualWidth, player.ActualHeight, w, h, Edge);
                double s = Scale;
                player.MoveTo(_bounds.Left + (int)Math.Round(left * s), _bounds.Top + (int)Math.Round(top * s));
            }
        }

        void Place(FrameworkElement e, WidgetPos? pos)
        {
            if (pos == null) return;
            e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = e.DesiredSize; // includes the clock's negative margin
            var (left, top) = pos.Place(size.Width, size.Height, w, h, Edge);
            Canvas.SetLeft(e, left);
            Canvas.SetTop(e, top);
        }
    }

    void LoadWallpaper()
    {
        _wallpaper = DesktopWallpaper.ForMonitor(_bounds);
        _image = null;
        if (_wallpaper.Path.Length > 0)
        {
            try
            {
                (_image, _imagePixels) = Decode(_wallpaper.Path, _wallpaper.Fit == WallpaperFit.Span ? _virtual.Width : _bounds.Width);
            }
            catch (Exception ex)
            {
                Log.Write($"Could not read wallpaper '{_wallpaper.Path}': {ex.Message}");
            }
        }
        Background = new SolidColorBrush(_wallpaper.Background);
        _wallpaperLoaded = true;
        Relayout();
    }

    /// <summary>
    /// Decodes no larger than needed (at most 2× the target width) to keep memory low.
    /// Also returns the original pixel size: Center and Tile show the image 1:1, as Windows does.
    /// </summary>
    static (BitmapSource Image, Size OriginalPixels) Decode(string path, int targetWidth)
    {
        using var fs = File.OpenRead(path);
        var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        var original = new Size(frame.PixelWidth, frame.PixelHeight);
        fs.Position = 0;
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = fs;
        img.DecodePixelWidth = (int)Math.Min(original.Width, Math.Max(targetWidth, 1) * 2);
        img.EndInit();
        img.Freeze();
        return (img, original);
    }

    /// <summary>Reproduces Windows' fit modes so our copy lines up exactly with the real wallpaper.</summary>
    void LayoutBackground(double w, double h, double s)
    {
        BackgroundLayer.Width = w;
        BackgroundLayer.Height = h;
        BackgroundLayer.Background = null;
        BackgroundImage.Visibility = Visibility.Visible;
        if (_image == null || _wallpaper == null)
        {
            BackgroundImage.Source = null;
            return;
        }

        double iw = _imagePixels.Width / s, ih = _imagePixels.Height / s; // image at 1 image pixel = 1 screen pixel
        Rect target;
        switch (_wallpaper.Fit)
        {
            case WallpaperFit.Fit:
            {
                double k = Math.Min(w / iw, h / ih);
                target = Centered(iw * k, ih * k, w, h);
                break;
            }
            case WallpaperFit.Stretch:
                target = new Rect(0, 0, w, h);
                break;
            case WallpaperFit.Center:
                target = Centered(iw, ih, w, h);
                break;
            case WallpaperFit.Tile:
                BackgroundImage.Visibility = Visibility.Collapsed;
                var tile = new ImageBrush(_image)
                {
                    TileMode = TileMode.Tile,
                    ViewportUnits = BrushMappingMode.Absolute,
                    Viewport = new Rect(0, 0, iw, ih),
                    Stretch = Stretch.Fill,
                };
                tile.Freeze();
                BackgroundLayer.Background = tile;
                return;
            case WallpaperFit.Span:
            {
                // One image across the whole virtual screen; show our monitor's slice of it.
                double vw = _virtual.Width / s, vh = _virtual.Height / s;
                double k = Math.Max(vw / iw, vh / ih);
                var full = Centered(iw * k, ih * k, vw, vh);
                full.Offset(-(_bounds.Left - _virtual.Left) / s, -(_bounds.Top - _virtual.Top) / s);
                target = full;
                break;
            }
            default: // Fill
            {
                double k = Math.Max(w / iw, h / ih);
                target = Centered(iw * k, ih * k, w, h);
                break;
            }
        }

        BackgroundImage.Source = _image;
        BackgroundImage.Stretch = Stretch.Fill;
        BackgroundImage.Width = target.Width;
        BackgroundImage.Height = target.Height;
        Canvas.SetLeft(BackgroundImage, target.X);
        Canvas.SetTop(BackgroundImage, target.Y);
    }

    static Rect Centered(double iw, double ih, double w, double h) => new((w - iw) / 2, (h - ih) / 2, iw, ih);
}
