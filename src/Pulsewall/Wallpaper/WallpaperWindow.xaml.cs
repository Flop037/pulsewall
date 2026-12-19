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

/// <summary>One per covered monitor. Repaints that monitor's wallpaper and draws the visualizer and widgets on top.</summary>
public partial class WallpaperWindow : Window
{
    const double Edge = 56;

    // Negative margin cancels the clock's inner 24px padding (room for its shadow in the cached texture).
    readonly ClockWidget _clock = new() { Margin = new Thickness(-24, -24, -24, -6) };
    readonly NowPlayingCard _card = new() { Margin = new Thickness(0, 0, 0, 18) };
    AppSettings _settings = new();
    Drawing.Rectangle _bounds, _virtual, _workArea;
    MonitorWallpaper? _wallpaper;
    BitmapSource? _image;
    Size _imagePixels;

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

        LoadWallpaper();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Closed += (_, _) => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SizeChanged += (_, _) => Relayout();
        DpiChanged += (_, _) => Relayout();
    }

    void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.Desktop)
            Dispatcher.InvokeAsync(LoadWallpaper);
    }

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        Visualizer.Mode = settings.Style;
        Visualizer.BarColor = (Color)ColorConverter.ConvertFromString(settings.BarColor);
        Visualizer.Visibility = settings.Paused ? Visibility.Hidden : Visibility.Visible;

        _clock.Apply(settings.ClockStyle, settings.Use24Hour);
        _card.Enabled = settings.ShowNowPlaying;

        foreach (var slot in Slots()) slot.Children.Clear();
        if (settings.ShowClock) SlotFor(settings.ClockCorner).Children.Add(_clock);
        // The card is always in the tree so it can fade in and out.
        SlotFor(settings.NowPlayingCorner).Children.Add(_card);
        _clock.Align(AlignmentFor(settings.ClockCorner));
        Relayout();
    }

    public void SetTrack(TrackInfo? track) => _card.Show(track);

    IEnumerable<StackPanel> Slots() => [TopLeftSlot, TopRightSlot, BottomLeftSlot, BottomRightSlot, CenterSlot];

    StackPanel SlotFor(Corner c) => c switch
    {
        Corner.TopRight => TopRightSlot,
        Corner.BottomLeft => BottomLeftSlot,
        Corner.BottomRight => BottomRightSlot,
        Corner.Center => CenterSlot,
        _ => TopLeftSlot,
    };

    static HorizontalAlignment AlignmentFor(Corner c) => c switch
    {
        Corner.TopRight or Corner.BottomRight => HorizontalAlignment.Right,
        Corner.Center => HorizontalAlignment.Center,
        _ => HorizontalAlignment.Left,
    };

    double Scale => VisualTreeHelper.GetDpi(this).DpiScaleY;

    void Relayout()
    {
        double s = Scale;
        double w = ActualWidth > 0 ? ActualWidth : _bounds.Width / s;
        double h = ActualHeight > 0 ? ActualHeight : _bounds.Height / s;
        // Keep everything above the taskbar on this monitor.
        double reserved = Math.Max(0, _bounds.Bottom - _workArea.Bottom) / s;
        double size = h * _settings.HeightPercent / 100.0;
        double bottomClear;

        if (_settings.Style == VisualizerStyle.Ring)
        {
            double d = Math.Clamp(size * 2, 160, Math.Min(w, h - reserved) * 0.9);
            Visualizer.Width = d;
            Visualizer.Height = d;
            Visualizer.HorizontalAlignment = HorizontalAlignment.Center;
            Visualizer.VerticalAlignment = VerticalAlignment.Center;
            Visualizer.Margin = new Thickness(0, 0, 0, reserved);
            bottomClear = reserved + Edge;
        }
        else
        {
            Visualizer.Width = double.NaN;
            Visualizer.Height = size;
            Visualizer.HorizontalAlignment = HorizontalAlignment.Stretch;
            Visualizer.VerticalAlignment = VerticalAlignment.Bottom;
            Visualizer.Margin = new Thickness(0, 0, 0, reserved);
            bottomClear = reserved + size + 24;
        }

        TopLeftSlot.Margin = TopRightSlot.Margin = new Thickness(Edge);
        BottomLeftSlot.Margin = BottomRightSlot.Margin = new Thickness(Edge, Edge, Edge, bottomClear);
        CenterSlot.Margin = new Thickness(0, 0, 0, reserved);

        LayoutBackground(w, h, s);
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
