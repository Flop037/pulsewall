using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulsewall.Core;
using Pulsewall.Media;

namespace Pulsewall.Widgets;

/// <summary>The music player widget: song, cover and previous / play-pause / next buttons.</summary>
public sealed class PlayerWindow : PinnedWindow
{
    readonly Border _coverFrame = new() { Width = 76, Height = 76, CornerRadius = new CornerRadius(10) };
    readonly Image _cover = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
    readonly TextBlock _artist = new() { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 8) };
    readonly Button _prev, _play, _next;
    TrackInfo? _track;

    public PlayerWindow()
    {
        Title = "Pulsewall player";
        _coverFrame.Clip = new RectangleGeometry(new Rect(0, 0, 76, 76), 10, 10);
        _coverFrame.Child = _cover;
        _prev = IconButton("\uE892", "Previous", MediaCommand.Previous, 34);
        _play = IconButton("\uE768", "Play / pause", MediaCommand.PlayPause, 42);
        _next = IconButton("\uE893", "Next", MediaCommand.Next, 34);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { _prev, _play, _next } };
        var text = new StackPanel { Width = 230, Margin = new Thickness(14, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist, buttons } };
        Card.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _coverFrame, text } };
    }

    public void Apply(AppTheme theme, Color accent)
    {
        bool dark = theme == AppTheme.Dark;
        var ink = dark ? Colors.White : Color.FromRgb(0x1C, 0x1B, 0x22);
        Card.Background = Brush(CardColor(dark));
        _coverFrame.Background = Brush(Color.FromArgb(0x33, ink.R, ink.G, ink.B));
        _title.Foreground = Brush(ink);
        _artist.Foreground = Brush(Color.FromArgb(0xB0, ink.R, ink.G, ink.B));
        foreach (var b in new[] { _prev, _next }) b.Foreground = Brush(Color.FromArgb(0xDD, ink.R, ink.G, ink.B));
        _play.Foreground = Brush(Readable(accent));
        _play.Background = Brush(accent);
        SetTrack(_track);
    }

    public void SetTrack(TrackInfo? track)
    {
        // Same song and the cover isn't loaded yet: keep the one showing instead of blanking it.
        if (track is { Cover: null } && _track is { Cover: not null } && track.Title == _track.Title && track.Artist == _track.Artist)
            track = track with { Cover = _track.Cover };
        _track = track;
        _title.Text = track?.Title ?? "Nothing playing";
        _artist.Text = track?.Artist ?? "Play something in Spotify, a browser or any player";
        _cover.Source = track?.Cover;
        ((TextBlock)_play.Content).Text = track?.IsPlaying == true ? "\uE769" : "\uE768";
        _prev.IsEnabled = _next.IsEnabled = _play.IsEnabled = track != null;
        _prev.Opacity = _next.Opacity = _play.Opacity = track != null ? 1 : 0.4;
    }

    Button IconButton(string glyph, string tip, MediaCommand command, double size)
    {
        var b = FlatButton(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size * 0.42 },
                           tip, size, radius: 100);
        b.Click += async (_, _) =>
        {
            if (NowPlayingService.Instance is { } service) await service.SendAsync(command);
        };
        return b;
    }
}
