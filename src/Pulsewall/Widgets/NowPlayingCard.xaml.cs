using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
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
