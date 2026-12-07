using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using MediaSession = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace Flint.Media;

public sealed class MediaWatcher
{
    private readonly Dispatcher _dispatcher;
    private SessionManager? _manager;
    private MediaSession? _session;
    private TimeSpan _positionAnchor;
    private DateTimeOffset _anchorTime;
    private int _refreshToken;

    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Source { get; private set; } = "";
    public BitmapImage? Artwork { get; private set; }
    public bool IsPlaying { get; private set; }
    public TimeSpan Duration { get; private set; }
    public bool CanSeek { get; private set; }

    public bool HasTrack => !string.IsNullOrEmpty(Title);

    public event Action? Changed;

    public MediaWatcher(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public async Task StartAsync()
    {
        try
        {
            _manager = await SessionManager.RequestAsync();
        }
        catch (Exception)
        {
            return;
        }
        _manager.CurrentSessionChanged += (_, _) => _dispatcher.BeginInvoke(AttachCurrent);
        _manager.SessionsChanged += (_, _) => _dispatcher.BeginInvoke(AttachCurrent);
        AttachCurrent();
    }

    public TimeSpan PositionAt(DateTimeOffset now)
    {
        var position = _positionAnchor;
        if (IsPlaying)
            position += now - _anchorTime;
        if (Duration > TimeSpan.Zero && position > Duration)
            position = Duration;
        return position < TimeSpan.Zero ? TimeSpan.Zero : position;
    }

    public async void TogglePlayPause()
    {
        if (_session != null)
            await _session.TryTogglePlayPauseAsync();
    }

    public async void Next()
    {
        if (_session != null)
            await _session.TrySkipNextAsync();
    }

    public async void Previous()
    {
        if (_session != null)
            await _session.TrySkipPreviousAsync();
    }

    public async void Seek(TimeSpan position)
    {
        if (_session == null || !CanSeek)
            return;
        _positionAnchor = position;
        _anchorTime = DateTimeOffset.Now;
        Changed?.Invoke();
        await _session.TryChangePlaybackPositionAsync(position.Ticks);
    }

    private MediaSession? PickSession()
    {
        if (_manager == null)
            return null;
        var current = _manager.GetCurrentSession();
        if (IsSessionPlaying(current))
            return current;

        // Windows sometimes keeps a paused browser tab as "current" while another app is playing.
        foreach (var candidate in _manager.GetSessions())
        {
            if (IsSessionPlaying(candidate))
                return candidate;
        }
        return current;
    }

    private static bool IsSessionPlaying(MediaSession? session)
    {
        try
        {
            return session?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void AttachCurrent()
    {
        var next = PickSession();
        if (!ReferenceEquals(next, _session))
        {
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }
            _session = next;
            if (_session != null)
            {
                _session.MediaPropertiesChanged += OnMediaPropertiesChanged;
                _session.PlaybackInfoChanged += OnPlaybackInfoChanged;
                _session.TimelinePropertiesChanged += OnTimelineChanged;
            }
        }
        _ = RefreshAllAsync();
    }

    private void OnMediaPropertiesChanged(MediaSession sender, MediaPropertiesChangedEventArgs args) =>
        _dispatcher.BeginInvoke(() => _ = RefreshAllAsync());

    private void OnPlaybackInfoChanged(MediaSession sender, PlaybackInfoChangedEventArgs args) =>
        _dispatcher.BeginInvoke(() =>
        {
            if (!IsSessionPlaying(_session))
            {
                var playing = PickSession();
                if (!ReferenceEquals(playing, _session) && IsSessionPlaying(playing))
                {
                    AttachCurrent();
                    return;
                }
            }
            RefreshPlayback();
            RefreshTimeline();
            Changed?.Invoke();
        });

    private void OnTimelineChanged(MediaSession sender, TimelinePropertiesChangedEventArgs args) =>
        _dispatcher.BeginInvoke(() =>
        {
            RefreshTimeline();
            Changed?.Invoke();
        });

    private async Task RefreshAllAsync()
    {
        var token = ++_refreshToken;
        var session = _session;
        if (session == null)
        {
            Title = Artist = Source = "";
            Artwork = null;
            IsPlaying = false;
            Duration = TimeSpan.Zero;
            Changed?.Invoke();
            return;
        }

        GlobalSystemMediaTransportControlsSessionMediaProperties? props = null;
        try
        {
            props = await session.TryGetMediaPropertiesAsync();
        }
        catch (Exception)
        {
        }
        if (token != _refreshToken)
            return;

        Title = props?.Title ?? "";
        Artist = props?.Artist ?? "";
        if (string.IsNullOrEmpty(Artist))
            Artist = props?.AlbumArtist ?? "";
        Source = FriendlySource(session.SourceAppUserModelId);
        Artwork = props?.Thumbnail != null ? await LoadArtworkAsync(props.Thumbnail) : null;
        if (token != _refreshToken)
            return;

        RefreshPlayback();
        RefreshTimeline();
        Changed?.Invoke();
    }

    private void RefreshPlayback()
    {
        try
        {
            var info = _session?.GetPlaybackInfo();
            IsPlaying = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            CanSeek = info?.Controls.IsPlaybackPositionEnabled ?? false;
        }
        catch (Exception)
        {
            IsPlaying = false;
        }
    }

    private void RefreshTimeline()
    {
        try
        {
            var timeline = _session?.GetTimelineProperties();
            if (timeline == null)
                return;
            Duration = timeline.EndTime - timeline.StartTime;
            _positionAnchor = timeline.Position;
            // LastUpdatedTime is zero for players that never report it, so fall back to now.
            _anchorTime = timeline.LastUpdatedTime.Year > 2000 ? timeline.LastUpdatedTime : DateTimeOffset.Now;
        }
        catch (Exception)
        {
        }
    }

    private static async Task<BitmapImage?> LoadArtworkAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var winStream = await reference.OpenReadAsync();
            using var stream = winStream.AsStreamForRead();
            var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            buffer.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 160;
            image.StreamSource = buffer;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string FriendlySource(string appId)
    {
        var id = appId.ToLowerInvariant();
        if (id.Contains("spotify")) return "Spotify";
        if (id.Contains("applemusic") || id.Contains("itunes")) return "Apple Music";
        if (id.Contains("zunemusic") || id.Contains("mediaplayer")) return "Media Player";
        if (id.Contains("chrome")) return "Chrome";
        if (id.Contains("msedge")) return "Edge";
        if (id.Contains("firefox")) return "Firefox";
        if (id.Contains("opera")) return "Opera";
        if (id.Contains("brave")) return "Brave";
        if (id.Contains("vlc")) return "VLC";
        if (id.Contains("tidal")) return "TIDAL";
        if (id.Contains("deezer")) return "Deezer";
        var name = Path.GetFileNameWithoutExtension(appId.Split('!')[0]);
        return string.IsNullOrEmpty(name) ? "" : char.ToUpperInvariant(name[0]) + name[1..];
    }
}
