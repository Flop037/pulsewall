using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Pulsewall.Core;
using Pulsewall.Media;

namespace Pulsewall.Widgets;

public partial class NowPlayingCard : UserControl
{
    TrackInfo? _track;
    bool _enabled = true;

    public NowPlayingCard() => InitializeComponent();

    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; Refresh(); }
    }

    public void SetTheme(AppTheme theme)
    {
        bool dark = theme == AppTheme.Dark;
        Panel.Background = Brush(dark ? Color.FromArgb(0x8C, 0x0E, 0x0F, 0x12) : Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
        var ink = dark ? Colors.White : Color.FromRgb(0x1C, 0x1B, 0x22);
        TitleText.Foreground = Brush(ink);
        ArtistText.Foreground = Brush(Color.FromArgb(0xCC, ink.R, ink.G, ink.B));
        Status.Foreground = Brush(Color.FromArgb(0x99, ink.R, ink.G, ink.B));
        CoverFrame.Background = Brush(Color.FromArgb(0x33, ink.R, ink.G, ink.B));
    }

    static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public void Show(TrackInfo? track)
    {
        _track = track;
        if (track != null)
        {
            TitleText.Text = track.Title;
            ArtistText.Text = track.Artist;
            ArtistText.Visibility = string.IsNullOrWhiteSpace(track.Artist) ? Visibility.Collapsed : Visibility.Visible;
            Cover.Source = track.Cover;
            CoverFrame.Visibility = track.Cover != null ? Visibility.Visible : Visibility.Collapsed;
            Status.Text = track.IsPlaying ? "NOW PLAYING" : "PAUSED";
        }
        Refresh();
    }

    void Refresh()
    {
        double target = _enabled && _track != null ? (_track.IsPlaying ? 1.0 : 0.6) : 0.0;
        BeginAnimation(OpacityProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(450))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }
}
