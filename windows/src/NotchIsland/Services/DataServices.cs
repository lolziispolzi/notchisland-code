using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NotchIsland.Core;

namespace NotchIsland.Services;

public static class Http
{
    /// <summary>One client for the whole app, as .NET recommends.</summary>
    public static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NotchIsland/0.1 (Windows)");
        return client;
    }
}

/// <summary>Finds lyrics for the current song and tracks which line is being sung.</summary>
public sealed partial class LyricsService : ObservableObject
{
    [ObservableProperty] private Lyrics? _lyrics;
    [ObservableProperty] private LoadState _state = LoadState.IdleState;
    [ObservableProperty] private bool _notFound;
    /// <summary>Claude's translation of each lyric line, when translation is on.</summary>
    [ObservableProperty] private IReadOnlyList<string>? _translations;
    [ObservableProperty] private string? _translationError;

    private readonly AppSettings _settings;
    private readonly MediaService _media;
    private readonly Dictionary<string, IReadOnlyList<string>> _translationCache = new();
    private CancellationTokenSource? _translate;
    private readonly Dictionary<string, Lyrics> _cache = new();
    private readonly HashSet<string> _missing = new();
    private readonly DispatcherTimer _resync;
    private string? _currentKey;
    private CancellationTokenSource? _load;

    public LyricsService(AppSettings settings, MediaService media)
    {
        _settings = settings;
        _media = media;
        // While synced lyrics play, re-read the player position every 15 seconds,
        // so seeks made in the player app don't leave the lyrics out of sync.
        _resync = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _resync.Tick += (_, _) => _media.RefreshPosition();

        media.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MediaService.Track)) Load(media.Track);
            if (e.PropertyName == nameof(MediaService.IsPlaying)) UpdateResync();
        };
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.LyricsEnabled))
            {
                _currentKey = null;
                Load(media.Track);
            }
            if (e.PropertyName is nameof(AppSettings.TranslateLyrics) or nameof(AppSettings.TranslationLanguage)) Translate();
        };
    }

    partial void OnLyricsChanged(Lyrics? value) => Translate();

    /// <summary>Asks Claude for a translation of the whole song once, then shows it under each line.</summary>
    private async void Translate()
    {
        _translate?.Cancel();
        Translations = null;
        TranslationError = null;
        var lyrics = Lyrics;
        var language = _settings.TranslationLanguage.Trim();
        if (!_settings.TranslateLyrics || lyrics is null || language.Length == 0 || _currentKey is not { } key) return;
        var lines = lyrics.IsSynced ? lyrics.Synced.Select(l => l.Text).ToList() : lyrics.Plain.ToList();
        if (lines.Count == 0) return;
        var cacheKey = key + "|" + language;
        if (_translationCache.TryGetValue(cacheKey, out var cached))
        {
            Translations = cached;
            return;
        }
        if (ApiKeyStore.Load() is not { } apiKey)
        {
            TranslationError = "Add your Anthropic API key in Settings › Claude to translate lyrics.";
            return;
        }
        var cancel = _translate = new CancellationTokenSource();
        try
        {
            var result = await Task.Run(() => ClaudeAssistant.TranslateAsync(apiKey, lines, language, cancel.Token));
            if (cancel.IsCancellationRequested || _currentKey != key) return;
            if (_translationCache.Count > 100) _translationCache.Clear();
            _translationCache[cacheKey] = result;
            Translations = result;
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            TranslationError = e is ClaudeException ? e.Message : "Couldn't translate this song.";
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Index of the line being sung now, after the user's timing offset.</summary>
    public int? CurrentIndex(double elapsed) =>
        Lyrics is { IsSynced: true } lyrics ? Lrc.Index(elapsed + _settings.LyricsOffset, lyrics.Synced) : null;

    public LyricLine? CurrentLine(double elapsed) =>
        CurrentIndex(elapsed) is { } index ? Lyrics!.Synced[index] : null;

    public void Retry()
    {
        _currentKey = null;
        Load(_media.Track);
    }

    private async void Load(Track? track)
    {
        if (!_settings.LyricsEnabled || track is null || track.Title.Length == 0)
        {
            _load?.Cancel();
            _currentKey = null;
            Lyrics = null;
            NotFound = false;
            State = LoadState.IdleState;
            UpdateResync();
            return;
        }
        var key = track.Key;
        if (key == _currentKey) return;
        _load?.Cancel();
        _currentKey = key;
        Lyrics = _cache.GetValueOrDefault(key);
        NotFound = _missing.Contains(key);
        if (Lyrics is not null || NotFound)
        {
            State = LoadState.IdleState;
            UpdateResync();
            return;
        }

        State = LoadState.LoadingState;
        var cancel = _load = new CancellationTokenSource();
        var (outcome, found) = await LrcLib.FetchAsync(Http.Client, track, cancel.Token);
        if (cancel.IsCancellationRequested || _currentKey != key) return;
        switch (outcome)
        {
            case LrcLib.Outcome.Found:
                if (_cache.Count > 200) _cache.Clear();
                _cache[key] = found!;
                Lyrics = found;
                State = LoadState.IdleState;
                break;
            case LrcLib.Outcome.NotFound:
                _missing.Add(key);
                NotFound = true;
                State = LoadState.IdleState;
                break;
            default:
                State = new LoadState.Failed("Couldn't load lyrics.");
                break;
        }
        UpdateResync();
    }

    private void UpdateResync() => _resync.IsEnabled = Lyrics is { IsSynced: true } && _media.IsPlaying;
}

/// <summary>Forecast for the current location or the city picked in Settings. Refreshes when stale.</summary>
public sealed partial class WeatherService : ObservableObject
{
    [ObservableProperty] private WeatherSnapshot? _snapshot;
    [ObservableProperty] private LoadState _state = LoadState.IdleState;
    /// <summary>No location: current location is off or unavailable, and no city is set.</summary>
    [ObservableProperty] private bool _needsLocation;

    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(15);

    private readonly AppSettings _settings;
    private DateTime? _lastFetch;

    public WeatherService(AppSettings settings)
    {
        _settings = settings;
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.TemperatureUnit) or nameof(AppSettings.UseCurrentLocation) or nameof(AppSettings.ManualLocation))
            {
                _lastFetch = null;
                if (Snapshot is not null || NeedsLocation) Refresh();
            }
        };
    }

    public void RefreshIfStale()
    {
        if (_lastFetch is { } last && DateTime.Now - last < StaleAfter) return;
        Refresh();
    }

    public async void Refresh()
    {
        if (State.IsLoading) return;
        State = LoadState.LoadingState;
        var location = await ResolveLocationAsync();
        if (location is null)
        {
            NeedsLocation = true;
            State = LoadState.IdleState;
            return;
        }
        NeedsLocation = false;
        try
        {
            var unit = _settings.TemperatureUnit;
            var json = await Http.Client.GetStringAsync(OpenMeteo.ForecastUrl(location.Latitude, location.Longitude, unit));
            Snapshot = OpenMeteo.Snapshot(json, location.Name, unit);
            _lastFetch = DateTime.Now;
            State = LoadState.IdleState;
        }
        catch (Exception)
        {
            State = new LoadState.Failed("Couldn't load the weather.");
        }
    }

    public static async Task<List<WeatherLocation>> SearchAsync(string query)
    {
        var trimmed = query.Trim();
        if (trimmed.Length == 0) return new();
        return OpenMeteo.Locations(await Http.Client.GetStringAsync(OpenMeteo.GeocodingUrl(trimmed)));
    }

    private async Task<WeatherLocation?> ResolveLocationAsync()
    {
        if (_settings.UseCurrentLocation && await CurrentLocationAsync() is { } here) return here;
        return _settings.ManualLocation;
    }

    /// <summary>Asks Windows location services. Null when they are off or not allowed for desktop apps.</summary>
    private static async Task<WeatherLocation?> CurrentLocationAsync()
    {
        try
        {
            var access = await global::Windows.Devices.Geolocation.Geolocator.RequestAccessAsync();
            if (access != global::Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed) return null;
            var locator = new global::Windows.Devices.Geolocation.Geolocator
            {
                DesiredAccuracy = global::Windows.Devices.Geolocation.PositionAccuracy.Default,
            };
            var position = await locator.GetGeopositionAsync(TimeSpan.FromMinutes(30), TimeSpan.FromSeconds(15));
            var point = position.Coordinate.Point.Position;
            var name = await PlaceNameAsync(point.Latitude, point.Longitude) ?? "Current Location";
            return new WeatherLocation(name, null, point.Latitude, point.Longitude);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>City name for coordinates, from BigDataCloud's free reverse-geocoding endpoint.</summary>
    private static async Task<string?> PlaceNameAsync(double latitude, double longitude)
    {
        try
        {
            var url = FormattableString.Invariant(
                $"https://api.bigdatacloud.net/data/reverse-geocode-client?latitude={latitude:0.####}&longitude={longitude:0.####}&localityLanguage=en");
            using var doc = JsonDocument.Parse(await Http.Client.GetStringAsync(url));
            foreach (var key in new[] { "city", "locality", "principalSubdivision" })
            {
                if (doc.RootElement.TryGetProperty(key, out var v) && v.GetString() is { Length: > 0 } text) return text;
            }
        }
        catch (Exception)
        {
        }
        return null;
    }
}

/// <summary>
/// Follows the favorite team across every competition. Refreshes when the island opens,
/// every minute while a game is live, and once when the next game starts.
/// </summary>
public sealed partial class SportsService : ObservableObject
{
    [ObservableProperty] private SportsSnapshot? _snapshot;
    [ObservableProperty] private LoadState _state = LoadState.IdleState;
    /// <summary>Teams of every supported league, for searching in Settings.</summary>
    [ObservableProperty] private List<SavedTeam> _allTeams = new();
    [ObservableProperty] private LoadState _teamsState = LoadState.IdleState;

    private readonly AppSettings _settings;
    private readonly DispatcherTimer _followUp = new();
    private DateTime? _lastFetch;

    /// <summary>Called with "HOM scores! · …", kick-off and final whistle for the followed game.</summary>
    public Action<string>? Alert { get; set; }

    partial void OnSnapshotChanged(SportsSnapshot? oldValue, SportsSnapshot? newValue)
    {
        if (!_settings.ScoreAlerts) return;
        if (ScoreAlert.Detect(oldValue?.Featured, newValue?.Featured) is { } message) Alert?.Invoke(message);
    }

    public SportsService(AppSettings settings)
    {
        _settings = settings;
        _followUp.Tick += (_, _) =>
        {
            _followUp.Stop();
            Refresh();
        };
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.FavoriteTeam))
            {
                Snapshot = null;
                _lastFetch = null;
                Refresh();
            }
        };
        // Load at launch so a live game can show on the island right away.
        if (settings.FavoriteTeam is not null && settings.IsVisible(WidgetKind.Sports)) Refresh();
    }

    public void RefreshIfStale()
    {
        var maxAge = Snapshot?.Featured?.State == GameState.Live ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(5);
        if (_lastFetch is { } last && DateTime.Now - last < maxAge) return;
        Refresh();
    }

    public async void Refresh()
    {
        if (State.IsLoading) return;
        if (_settings.FavoriteTeam is not { } team)
        {
            Snapshot = null;
            _followUp.Stop();
            return;
        }
        var league = team.League ?? SportsLeague.Nba;
        State = LoadState.LoadingState;
        try
        {
            var games = await FetchGamesAsync(league, team.Id);
            if (_settings.FavoriteTeam?.Id == team.Id)
            {
                Snapshot = SportsSnapshot.Make(games, DateTimeOffset.Now);
                _lastFetch = DateTime.Now;
            }
            State = LoadState.IdleState;
        }
        catch (Exception)
        {
            State = new LoadState.Failed("Couldn't load scores.");
        }
        ScheduleFollowUp();
    }

    /// <summary>Loads the team lists of every league once, for search.</summary>
    public async void LoadAllTeams()
    {
        if (AllTeams.Count > 0 || TeamsState.IsLoading) return;
        TeamsState = LoadState.LoadingState;
        var lists = await Task.WhenAll(Enum.GetValues<SportsLeague>().Select(async league =>
        {
            try { return Espn.Teams(await Http.Client.GetStringAsync(Espn.TeamsUrl(league)), league); }
            catch (Exception) { return new List<SavedTeam>(); }
        }));
        AllTeams = Espn.Merge(lists.SelectMany(l => l));
        TeamsState = AllTeams.Count == 0 ? new LoadState.Failed("Couldn't load teams.") : LoadState.IdleState;
    }

    public List<SavedTeam> Search(string query) => Espn.Search(query, AllTeams);

    private static async Task<List<Game>> FetchGamesAsync(SportsLeague league, string teamId)
    {
        var games = new List<Game>();
        var anySucceeded = false;
        foreach (var url in Espn.ScheduleUrls(league, teamId))
        {
            try
            {
                using var response = await Http.Client.GetAsync(url);
                if (!response.IsSuccessStatusCode) continue;
                games.AddRange(Espn.Games(await response.Content.ReadAsStringAsync()));
                anySucceeded = true;
            }
            catch (Exception)
            {
            }
        }
        if (!anySucceeded) throw new HttpRequestException("No schedule loaded.");
        // Games without a competition name are in the team's own league.
        return Espn.Deduplicated(games).Select(g => g.Competition is null ? g with { Competition = league.Title() } : g).ToList();
    }

    private void ScheduleFollowUp()
    {
        _followUp.Stop();
        if (!_settings.IsVisible(WidgetKind.Sports) || Snapshot?.Featured is not { } game) return;
        switch (game.State)
        {
            case GameState.Live:
                _followUp.Interval = TimeSpan.FromMinutes(1);
                _followUp.Start();
                break;
            case GameState.Pre:
                var delay = game.Date - DateTimeOffset.Now;
                if (delay < TimeSpan.FromHours(24) && delay > TimeSpan.FromHours(-1))
                {
                    _followUp.Interval = TimeSpan.FromSeconds(Math.Max(delay.TotalSeconds, 0) + 30);
                    _followUp.Start();
                }
                break;
        }
    }
}
