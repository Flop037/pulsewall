using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Pulsewall.Core;
using Pulsewall.Media;
using Pulsewall.Render;

namespace Pulsewall.Wallpaper;

public partial class WallpaperWindow : Window
{
    AppSettings _settings = new();
    double _reservedBottomPx;

    public BarsVisualizer Bars => Visualizer;

    public WallpaperWindow()
    {
        InitializeComponent();
        LoadWallpaper();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Closed += (_, _) => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SizeChanged += (_, _) => Relayout();
    }

    void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.Desktop)
            Dispatcher.InvokeAsync(LoadWallpaper);
    }

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        Visualizer.BarColor = (Color)ColorConverter.ConvertFromString(settings.BarColor);
        NowPlaying.Enabled = settings.ShowNowPlaying;
        Visualizer.Visibility = settings.Paused ? Visibility.Hidden : Visibility.Visible;
        Relayout();
    }

    public void SetTrack(TrackInfo? track) => NowPlaying.Show(track);

    public void SetReservedBottomPixels(double px)
    {
        _reservedBottomPx = Math.Max(0, px);
        Relayout();
    }

    void Relayout()
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        double reserved = _reservedBottomPx / scale;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        double barsHeight = h * _settings.HeightPercent / 100.0;

        Visualizer.Height = barsHeight;
        Visualizer.Margin = new Thickness(0, 0, 0, reserved);

        const double edge = 56;
        bool bottom = _settings.NowPlayingCorner is Corner.BottomLeft or Corner.BottomRight;
        bool right = _settings.NowPlayingCorner is Corner.TopRight or Corner.BottomRight;
        NowPlaying.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        NowPlaying.VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        NowPlaying.Margin = bottom
            ? new Thickness(edge, edge, edge, reserved + barsHeight + 24)
            : new Thickness(edge);
    }

    void LoadWallpaper()
    {
        var path = Native.GetWallpaperPath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            var transcoded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Windows\Themes\TranscodedWallpaper");
            path = File.Exists(transcoded) ? transcoded : "";
        }

        if (path.Length > 0)
        {
            try
            {
                using var fs = File.OpenRead(path);
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = fs;
                // Decode at the monitor's real pixel width: no per-frame rescaling of a huge bitmap.
                img.DecodePixelWidth = System.Windows.Forms.Screen.PrimaryScreen?.Bounds.Width ?? 1920;
                img.EndInit();
                img.Freeze();
                BackgroundImage.Source = img;
                Background = Brushes.Black;
                return;
            }
            catch (Exception ex)
            {
                Log.Write($"Could not read wallpaper '{path}': {ex.Message}");
            }
        }

        // Solid-colour desktop.
        uint c = Native.GetSysColor(Native.COLOR_DESKTOP);
        BackgroundImage.Source = null;
        Background = new SolidColorBrush(Color.FromRgb((byte)(c & 0xFF), (byte)((c >> 8) & 0xFF), (byte)((c >> 16) & 0xFF)));
    }
}
