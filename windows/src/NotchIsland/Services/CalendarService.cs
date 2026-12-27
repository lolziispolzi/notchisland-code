using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NotchIsland.Core;

namespace NotchIsland.Services;

/// <summary>
/// Calendar for Windows: events made in NotchIsland plus any calendars added by link (.ics).
/// Raises a heads-up on the island shortly before each event, and an alert for local
/// events that ask for one.
/// </summary>
public sealed partial class CalendarService : ObservableObject
{
    /// <summary>Events that haven't ended, from today through the next 7 days.</summary>
    [ObservableProperty] private List<CalendarEvent> _events = new();
    /// <summary>The next event, while it is inside the heads-up window.</summary>
    [ObservableProperty] private CalendarEvent? _headsUp;
    [ObservableProperty] private string? _feedError;
    [ObservableProperty] private bool _isLoading;

    /// <summary>Shows a desktop notification: title, message.</summary>
    public Action<string, string>? Notify { get; set; }

    private readonly AppSettings _settings;
    private readonly LocalEventStore _local;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly HashSet<string> _alerted = new();
    private List<CalendarEvent> _feedEvents = new();
    private DateTime _lastFeedLoad = DateTime.MinValue;

    public CalendarService(AppSettings settings, string localPath)
    {
        _settings = settings;
        _local = new LocalEventStore(localPath);
        _local.Prune(DateTime.Now);
        _tick.Tick += (_, _) => OnTick();
        _tick.Start();
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.CalendarFeeds)) ReloadFeeds();
            if (e.PropertyName == nameof(AppSettings.EventHeadsUpMinutes)) Rebuild();
        };
        ReloadFeeds();
    }

    public void RefreshIfStale()
    {
        if (DateTime.Now - _lastFeedLoad > TimeSpan.FromMinutes(15)) ReloadFeeds();
        else Rebuild();
    }

    public CalendarEvent Add(string title, DateTime start, TimeSpan duration, int alertMinutes)
    {
        var e = _local.Add(title, start, duration, alertMinutes);
        Rebuild();
        return e;
    }

    public void Remove(CalendarEvent e)
    {
        if (!e.IsLocal) return;
        _local.Remove(e.Id);
        Rebuild();
    }

    public async void ReloadFeeds()
    {
        var feeds = _settings.CalendarFeeds.Where(f => f.Trim().Length > 0).ToList();
        if (feeds.Count == 0)
        {
            _feedEvents = new();
            FeedError = null;
            Rebuild();
            return;
        }
        IsLoading = true;
        var now = DateTime.Now;
        var errors = new List<string>();
        var all = new List<CalendarEvent>();
        for (var i = 0; i < feeds.Count; i++)
        {
            try
            {
                // Outlook and iCloud share links as webcal://, which is plain HTTPS.
                var url = feeds[i].Trim();
                if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[9..];
                var text = await Http.Client.GetStringAsync(url);
                all.AddRange(Ics.Parse(text, now.Date, now.Date.AddDays(8),
                                       CalendarLogic.FeedColors[i % CalendarLogic.FeedColors.Length], $"feed{i}:"));
            }
            catch (Exception)
            {
                errors.Add($"Calendar {i + 1} couldn't be loaded.");
            }
        }
        _feedEvents = all;
        _lastFeedLoad = DateTime.Now;
        FeedError = errors.Count == 0 ? null : string.Join(" ", errors);
        IsLoading = false;
        Rebuild();
    }

    private void Rebuild()
    {
        var now = DateTime.Now;
        Events = CalendarLogic.Upcoming(_local.Events.Concat(_feedEvents), now);
        var lead = TimeSpan.FromMinutes(_settings.EventHeadsUpMinutes);
        HeadsUp = lead > TimeSpan.Zero ? CalendarLogic.HeadsUp(Events, now, lead) : null;
    }

    private void OnTick()
    {
        var now = DateTime.Now;
        if (now - _lastFeedLoad > TimeSpan.FromMinutes(30) && _settings.CalendarFeeds.Count > 0)
        {
            ReloadFeeds();
            return;
        }
        Rebuild();
        // Alerts for local events, once each.
        foreach (var e in _local.Events)
        {
            if (e.AlertMinutes <= 0 || _alerted.Contains(e.Id)) continue;
            var alertAt = e.Start.AddMinutes(-e.AlertMinutes);
            if (now >= alertAt && now < e.Start)
            {
                _alerted.Add(e.Id);
                Notify?.Invoke(e.Title, RelativeTime.EventLabel(e.Start, e.IsAllDay, now));
            }
        }
    }
}
