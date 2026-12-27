using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NotchIsland.Core;
using Windows.Media.Control;

namespace NotchIsland.Services;

/// <summary>
/// Now playing from any app that shows in Windows' media flyout: Spotify, browsers, Media
/// Player, and more. Uses the system media transport controls, so no app needs scripting.
/// </summary>
public sealed partial class MediaService : ObservableObject
{
    [ObservableProperty] private Track? _track;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private ImageSource? _artwork;
    [ObservableProperty] private Color _accentColor = Color.FromRgb(0x30, 0xD1, 0x58);
    [ObservableProperty] private bool _shuffle;
    [ObservableProperty] private bool _repeating;
    [ObservableProperty] private bool _canShuffle;
    [ObservableProperty] private bool _canRepeat;
    [ObservableProperty] private string _appName = "";

    private readonly Dispatcher _dispatcher;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private double _position;
    private DateTime _positionTime = DateTime.UtcNow;
    private string? _artworkKey;

    public MediaService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch (Exception)
        {
            return; // Media controls unavailable (very old Windows or a policy blocks them).
        }
        _manager.CurrentSessionChanged += (_, _) => _dispatcher.InvokeAsync(SelectSession);
        _manager.SessionsChanged += (_, _) => _dispatcher.InvokeAsync(SelectSession);
        SelectSession();
    }

    /// <summary>Elapsed seconds at <paramref name="now"/>, estimated between player updates.</summary>
    public double ElapsedAt(DateTime now)
    {
        var elapsed = _position + (IsPlaying ? (now.ToUniversalTime() - _positionTime).TotalSeconds : 0);
        var duration = Track?.Duration ?? 0;
        return duration > 0 ? Math.Clamp(elapsed, 0, duration) : Math.Max(elapsed, 0);
    }

    private void SelectSession()
    {
        if (_manager is null) return;
        var sessions = _manager.GetSessions();
        // Prefer whatever Windows considers current; else a playing session; else any.
        var next = _manager.GetCurrentSession()
                   ?? sessions.FirstOrDefault(s => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                   ?? sessions.FirstOrDefault();
        if (ReferenceEquals(next, _session)) return;

        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            _session.TimelinePropertiesChanged -= OnTimelineChanged;
        }
        _session = next;
        if (_session is null)
        {
            Track = null;
            IsPlaying = false;
            Artwork = null;
            AppName = "";
            return;
        }
        _session.MediaPropertiesChanged += OnMediaPropertiesChanged;
        _session.PlaybackInfoChanged += OnPlaybackInfoChanged;
        _session.TimelinePropertiesChanged += OnTimelineChanged;
        AppName = FriendlyAppName(_session.SourceAppUserModelId);
        _ = RefreshMediaAsync();
        RefreshPlayback();
        RefreshTimeline();
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) =>
        _dispatcher.InvokeAsync(() => RefreshMediaAsync());

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) =>
        _dispatcher.InvokeAsync(RefreshPlayback);

    private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) =>
        _dispatcher.InvokeAsync(RefreshTimeline);

    private async Task RefreshMediaAsync()
    {
        var session = _session;
        if (session is null) return;
        GlobalSystemMediaTransportControlsSessionMediaProperties? props;
        try
        {
            props = await session.TryGetMediaPropertiesAsync();
        }
        catch (Exception)
        {
            return;
        }
        if (props is null || !ReferenceEquals(session, _session)) return;

        var duration = session.GetTimelineProperties() is { } timeline
            ? (timeline.EndTime - timeline.StartTime).TotalSeconds
            : 0;
        var title = props.Title ?? "";
        Track = title.Length == 0 ? null : new Track(title, props.Artist ?? props.AlbumArtist ?? "", props.AlbumTitle ?? "", Math.Max(duration, 0));

        var key = $"{title}|{props.Artist}|{props.AlbumTitle}";
        if (key != _artworkKey)
        {
            _artworkKey = key;
            Artwork = await LoadThumbnailAsync(props);
            if (Artwork is BitmapSource bitmap && ArtworkPalette.Accent(bitmap) is { } accent) AccentColor = accent;
        }
    }

    private static async Task<ImageSource?> LoadThumbnailAsync(GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        if (props.Thumbnail is null) return null;
        try
        {
            using var stream = await props.Thumbnail.OpenReadAsync();
            using var managed = stream.AsStreamForRead();
            var memory = new MemoryStream();
            await managed.CopyToAsync(memory);
            memory.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void RefreshPlayback()
    {
        var info = _session?.GetPlaybackInfo();
        if (info is null) return;
        var wasPlaying = IsPlaying;
        // Keep the estimated position continuous across play/pause.
        var position = ElapsedAt(DateTime.Now);
        IsPlaying = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        if (wasPlaying != IsPlaying)
        {
            _position = position;
            _positionTime = DateTime.UtcNow;
        }
        Shuffle = info.IsShuffleActive ?? false;
        Repeating = info.AutoRepeatMode is { } mode && mode != global::Windows.Media.MediaPlaybackAutoRepeatMode.None;
        CanShuffle = info.Controls.IsShuffleEnabled;
        CanRepeat = info.Controls.IsRepeatEnabled;
    }

    private void RefreshTimeline()
    {
        var timeline = _session?.GetTimelineProperties();
        if (timeline is null) return;
        _position = (timeline.Position - timeline.StartTime).TotalSeconds;
        // LastUpdatedTime says when Position was true; older players leave it unset.
        var updated = timeline.LastUpdatedTime.UtcDateTime;
        _positionTime = updated.Year > 2000 && updated <= DateTime.UtcNow ? updated : DateTime.UtcNow;
        var duration = (timeline.EndTime - timeline.StartTime).TotalSeconds;
        if (Track is { } track && duration > 0 && Math.Abs(track.Duration - duration) > 0.5)
        {
            Track = track with { Duration = duration };
        }
    }

    /// <summary>Asks the player for its position again (after a seek made in the player).</summary>
    public void RefreshPosition() => RefreshTimeline();

    public async void PlayPause() => await Try(s => s.TryTogglePlayPauseAsync());
    public async void Next() => await Try(s => s.TrySkipNextAsync());
    public async void Previous() => await Try(s => s.TrySkipPreviousAsync());

    public async void ToggleShuffle() => await Try(s => s.TryChangeShuffleActiveAsync(!Shuffle));

    public async void ToggleRepeat() => await Try(s => s.TryChangeAutoRepeatModeAsync(
        Repeating ? global::Windows.Media.MediaPlaybackAutoRepeatMode.None : global::Windows.Media.MediaPlaybackAutoRepeatMode.List));

    public async void Seek(double seconds)
    {
        if (_session is null) return;
        var start = _session.GetTimelineProperties()?.StartTime ?? TimeSpan.Zero;
        _position = seconds;
        _positionTime = DateTime.UtcNow;
        await Try(s => s.TryChangePlaybackPositionAsync((start + TimeSpan.FromSeconds(seconds)).Ticks));
    }

    /// <summary>Brings the playing app forward, or opens Spotify when nothing plays.</summary>
    public void OpenPlayer()
    {
        var id = _session?.SourceAppUserModelId ?? "";
        try
        {
            if (id.Length == 0 || id.Contains("spotify", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo("spotify:") { UseShellExecute = true });
            }
            else if (!id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                // Store apps open by their app ID.
                Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{id}") { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo(id) { UseShellExecute = true });
            }
        }
        catch (Exception)
        {
            // Spotify isn't installed: open the web player.
            Process.Start(new ProcessStartInfo("https://open.spotify.com") { UseShellExecute = true });
        }
    }

    private async Task Try(Func<GlobalSystemMediaTransportControlsSession, global::Windows.Foundation.IAsyncOperation<bool>> action)
    {
        if (_session is null) return;
        try { await action(_session); }
        catch (Exception) { }
    }

    /// <summary>"Spotify.exe" → "Spotify", "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic" → "Media Player".</summary>
    public static string FriendlyAppName(string id)
    {
        var lower = id.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("zunemusic") || lower.Contains("mediaplayer")) return "Media Player";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("msedge")) return "Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("applemusic") || lower.Contains("itunes")) return "Apple Music";
        if (lower.Contains("tidal")) return "TIDAL";
        if (lower.Contains("deezer")) return "Deezer";
        if (lower.Contains("vlc")) return "VLC";
        var name = id.Split('!')[0].Split('_')[0];
        name = Path.GetFileNameWithoutExtension(name);
        var dot = name.LastIndexOf('.');
        return dot >= 0 ? name[(dot + 1)..] : name;
    }
}
