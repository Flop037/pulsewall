using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pulsewall.Core;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace Pulsewall.Media;

public enum MediaCommand { Previous, PlayPause, Next }

public sealed record TrackInfo(string Title, string Artist, BitmapSource? Cover, bool IsPlaying, string SourceApp);

/// <summary>
/// Reads "now playing" from Windows' own media session (the same data as the volume flyout),
/// so Spotify, browsers, VLC etc. work with no accounts or per-app integrations.
/// </summary>
public sealed class NowPlayingService : IDisposable
{
    readonly Dispatcher _dispatcher;
    SessionManager? _manager;
    Session? _session;
    int _version;
    bool _disposed;
    string _lastKey = "";
    long _keySince;
    string _recheckKey = "";
    BitmapSource? _lastCover;

    /// <summary>Raised on the UI thread. Null means nothing is playing.</summary>
    public event Action<TrackInfo?>? TrackChanged;

    public NowPlayingService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        Instance = this;
    }

    /// <summary>The running service, for the music player widget's buttons.</summary>
    public static NowPlayingService? Instance { get; private set; }

    /// <summary>Asks the app that's playing to go back, play/pause or skip. Returns false if nothing answered.</summary>
    public async Task<bool> SendAsync(MediaCommand command)
    {
        var session = _session ?? _manager?.GetCurrentSession();
        if (session == null) return false;
        try
        {
            return command switch
            {
                MediaCommand.Previous => await session.TrySkipPreviousAsync(),
                MediaCommand.Next => await session.TrySkipNextAsync(),
                _ => await session.TryTogglePlayPauseAsync(),
            };
        }
        catch (Exception ex)
        {
            Log.Write($"Media command {command} failed: {ex.Message}");
            return false;
        }
    }

    public async Task StartAsync()
    {
        try
        {
            _manager = await SessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) => _ = SwitchSessionAsync();
            await SwitchSessionAsync();
        }
        catch (Exception ex)
        {
            Log.Write($"Media session unavailable: {ex.Message}");
        }
    }

    async Task SwitchSessionAsync()
    {
        if (_disposed || _manager == null) return;
        if (_session != null)
        {
            _session.MediaPropertiesChanged -= OnMediaChanged;
            _session.PlaybackInfoChanged -= OnPlaybackChanged;
        }
        _session = _manager.GetCurrentSession();
        if (_session != null)
        {
            _session.MediaPropertiesChanged += OnMediaChanged;
            _session.PlaybackInfoChanged += OnPlaybackChanged;
        }
        await RefreshAsync();
    }

    void OnMediaChanged(Session s, MediaPropertiesChangedEventArgs e) => _ = RefreshAsync();
    void OnPlaybackChanged(Session s, PlaybackInfoChangedEventArgs e) => _ = RefreshAsync();

    async Task RefreshAsync()
    {
        int version = Interlocked.Increment(ref _version);
        // Skipping fires a burst of events, and apps publish the new cover a moment after the new title.
        // Wait for the burst to settle so only the last refresh shows (no flicker between two covers).
        await Task.Delay(250);
        if (version != Volatile.Read(ref _version) || _disposed) return;
        TrackInfo? info = null;
        try
        {
            var session = _session;
            if (session != null)
            {
                var status = session.GetPlaybackInfo()?.PlaybackStatus;
                bool playing = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                bool paused = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;
                if (playing || paused)
                {
                    var props = await session.TryGetMediaPropertiesAsync();
                    if (props != null && !string.IsNullOrWhiteSpace(props.Title))
                    {
                        string artist = string.IsNullOrWhiteSpace(props.Artist) ? props.AlbumArtist ?? "" : props.Artist;
                        string key = $"{session.SourceAppUserModelId}|{props.Title}|{artist}";
                        BitmapSource? cover;
                        bool fresh = Environment.TickCount64 - _keySince < 2500;
                        if (key == _lastKey && _lastCover != null && !fresh)
                            cover = _lastCover; // same track, only play/pause changed
                        else
                        {
                            if (key != _recheckKey)
                            {
                                _recheckKey = key;
                                _keySince = Environment.TickCount64;
                                // Look again shortly, in case the app was still showing the previous cover.
                                _ = Task.Delay(1200).ContinueWith(_ => RefreshAsync(), TaskScheduler.Default);
                            }
                            cover = await LoadCoverAsync(props.Thumbnail);
                            // Some apps publish the cover a moment after the title; don't cache a miss.
                            _lastKey = cover != null ? key : "";
                            _lastCover = cover;
                        }
                        info = new TrackInfo(props.Title, artist, cover, playing, session.SourceAppUserModelId ?? "");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Now playing refresh failed: {ex.Message}");
        }

        if (version != Volatile.Read(ref _version) || _disposed) return; // a newer refresh won
        await _dispatcher.InvokeAsync(() => TrackChanged?.Invoke(info));
    }

    static async Task<BitmapSource?> LoadCoverAsync(Windows.Storage.Streams.IRandomAccessStreamReference? thumb)
    {
        if (thumb == null) return null;
        try
        {
            using var ras = await thumb.OpenReadAsync();
            using var src = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await src.CopyToAsync(ms);
            ms.Position = 0;
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.DecodePixelWidth = 256;
            img.EndInit();
            img.Freeze(); // safe to hand to the UI thread
            return img;
        }
        catch (Exception ex)
        {
            Log.Write($"Cover art failed: {ex.Message}");
            return null;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_session != null)
        {
            _session.MediaPropertiesChanged -= OnMediaChanged;
            _session.PlaybackInfoChanged -= OnPlaybackChanged;
        }
    }
}
