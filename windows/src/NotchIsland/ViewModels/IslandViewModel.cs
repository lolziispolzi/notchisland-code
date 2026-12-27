using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NotchIsland.Core;
using NotchIsland.Services;

namespace NotchIsland.ViewModels;

/// <summary>Everything the island, desktop lyrics and edge glow show, in one place.</summary>
public sealed partial class IslandViewModel : ObservableObject
{
    public AppSettings Settings { get; }
    public MediaService Media { get; }
    public LyricsService Lyrics { get; }
    public WeatherService Weather { get; }
    public SportsService Sports { get; }
    public CalendarService Calendar { get; }
    public ShelfService Shelf { get; }
    public NotesStore Notes { get; }
    public BatteryService Battery { get; }
    public AudioLevelMonitor Audio { get; } = new();
    public WallpaperService Wallpapers { get; }
    public MessageWindow Messages { get; }
    public TimerService Timer { get; }
    public ClipboardService Clipboard { get; }
    public SystemMonitorService SystemMonitor { get; } = new();
    public HudService Hud { get; }
    public DictationService Dictation { get; }
    public MirrorService Mirror { get; }
    public UpdateService Updater { get; }
    public RemoteAccessService Remote { get; }

    /// <summary>Locked widgets were unlocked with Windows Hello since the island opened.</summary>
    [ObservableProperty] private bool _isUnlocked;
    [ObservableProperty] private string? _unlockError;
    [ObservableProperty] private string _hudGlyph = Glyphs.Volume;
    [ObservableProperty] private double _hudLevel;
    [ObservableProperty] private string _scoreAlertText = "";
    /// <summary>Shown on the closed island for a few seconds when a timer ends.</summary>
    [ObservableProperty] private string? _timerMessage;

    /// <summary>The Ask Claude conversation, kept until NotchIsland quits.</summary>
    public System.Collections.ObjectModel.ObservableCollection<ChatTurn> Conversation { get; } = new();
    [ObservableProperty] private bool _askBusy;
    [ObservableProperty] private string? _askError;
    private CancellationTokenSource? _ask;

    /// <summary>Shows a notification from the tray icon: (title, text).</summary>
    public Action<string, string> Notify { get; set; } = (_, _) => { };

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private WidgetKind _tab;
    /// <summary>The customize bar is showing.</summary>
    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private bool _isDropTargeted;
    /// <summary>The Music tab shows lyrics instead of the full player.</summary>
    [ObservableProperty] private bool _mediaShowsLyrics;
    /// <summary>A text field in the island has the keyboard: stay open.</summary>
    [ObservableProperty] private bool _wantsKeyboard;
    /// <summary>Updated four times a second while something time-based is visible.</summary>
    [ObservableProperty] private DateTime _now = DateTime.Now;

    [ObservableProperty] private ClosedActivity? _transientActivity;

    public Action OpenSettings { get; set; } = () => { };

    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _transientTimer = new();

    public IslandViewModel(AppSettings settings, Dispatcher dispatcher)
    {
        Settings = settings;
        Media = new MediaService(dispatcher);
        Lyrics = new LyricsService(settings, Media);
        Weather = new WeatherService(settings);
        Sports = new SportsService(settings);
        Calendar = new CalendarService(settings, Path.Combine(App.DataFolder, "events.json"));
        Shelf = new ShelfService(settings, Path.Combine(App.DataFolder, "shelf.json"));
        Notes = new NotesStore(Path.Combine(App.DataFolder, "notes.json"));
        Battery = new BatteryService();
        Wallpapers = new WallpaperService(settings);
        Messages = new MessageWindow();
        Timer = new TimerService(settings);
        Clipboard = new ClipboardService(settings, Messages);
        Hud = new HudService(dispatcher);
        Dictation = new DictationService(settings, Messages);
        Mirror = new MirrorService(dispatcher);
        Remote = new RemoteAccessService(settings);
        Updater = new UpdateService(settings) { CanRestartNow = () => !IsOpen && !Timer.State.Running && !Dictation.IsListening };
        _tab = settings.VisibleWidgets.FirstOrDefault();
        _visibleWidgets = settings.VisibleWidgets;

        Battery.PluggedIn = () =>
        {
            if (Settings.ShowLiveActivities && Settings.ShowBattery) Flash(ClosedActivity.Charging);
        };
        _transientTimer.Tick += (_, _) =>
        {
            _transientTimer.Stop();
            TransientActivity = null;
        };
        _clock.Tick += (_, _) =>
        {
            Now = DateTime.Now;
            Timer.Tick(Now);
        };
        _clock.Start();

        Timer.Finished = message =>
        {
            TimerMessage = message;
            Flash(ClosedActivity.Timer, 6);
            Notify("Timer", message);
        };
        Sports.Alert = message =>
        {
            ScoreAlertText = message;
            if (!IsOpen) Flash(ClosedActivity.ScoreAlert, 6);
        };
        Hud.Changed = (glyph, level) =>
        {
            if (IsOpen) return;
            HudGlyph = glyph;
            HudLevel = level;
            Flash(ClosedActivity.Hud, 1.6);
        };
        Hud.SetEnabled(settings.VolumeHud);
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.VolumeHud)) Hud.SetEnabled(settings.VolumeHud);
            if (e.PropertyName is nameof(AppSettings.LockedWidgets) or nameof(AppSettings.Theme)) RaiseDerived();
        };

        // Recompute derived values when any source changes.
        foreach (var source in new INotifyPropertyChanged[] { settings, Media, Lyrics, Sports, Calendar, Battery, Weather, Shelf, Timer, Dictation, Remote })
        {
            source.PropertyChanged += (_, _) => RaiseDerived();
        }
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.HiddenWidgets) or nameof(AppSettings.WidgetOrder))
            {
                VisibleWidgets = settings.VisibleWidgets;
                EnsureVisibleTab();
                // The tab list was rebuilt: re-announce the selection so it stays highlighted.
                OnPropertyChanged(nameof(Tab));
            }
        };
        Notes.Changed += () => OnPropertyChanged(nameof(Notes));
    }

    public async Task StartAsync() => await Media.StartAsync();

    // MARK: - Derived state

    public ClosedActivity ClosedActivity => IsOpen ? ClosedActivity.None : ClosedActivityInfo.Pick(
        TransientActivity, Settings.ShowLiveActivities,
        Shows(WidgetKind.Sports), Sports.Snapshot?.Featured?.State == GameState.Live,
        Shows(WidgetKind.Calendar), Calendar.HeadsUp is not null,
        Shows(WidgetKind.Media), Media.IsPlaying && Media.Track is not null,
        Shows(WidgetKind.Timer) && Timer.State.Running, Dictation.IsListening, Remote.ConnectedPhone is not null);

    /// <summary>Visible and not locked: a locked widget never shows on the closed island.</summary>
    private bool Shows(WidgetKind widget) => Settings.IsVisible(widget) && !Settings.LockedWidgets.Contains(widget);

    public bool IsLocked(WidgetKind widget) => Settings.LockedWidgets.Contains(widget) && !IsUnlocked;
    /// <summary>The selected widget is locked: show the unlock screen instead.</summary>
    public bool TabIsLocked => IsLocked(Tab);

    /// <summary>The closed timer: the time left, or the message when it just finished.</summary>
    public string TimerClosedText => TransientActivity == ClosedActivity.Timer && TimerMessage is { } message ? message : Timer.State.Display(Now);
    public string TimerGlyph => Timer.State.Mode == TimerMode.Focus ? (Timer.State.Phase == FocusPhase.Work ? "\uE7C1" : "\uEC32") : Glyphs.Timer;

    /// <summary>The island's fill: black, or the chosen theme's gradient.</summary>
    public System.Windows.Media.Brush IslandBackground
    {
        get
        {
            var accent = Media.AccentColor;
            var (top, bottom) = Settings.Theme.Colors(Settings.Theme == IslandTheme.Album && Media.Track is not null
                ? $"#{accent.R:X2}{accent.G:X2}{accent.B:X2}" : "#000000");
            if (top == bottom) return Frozen(new System.Windows.Media.SolidColorBrush(Hex(top)));
            return Frozen(new System.Windows.Media.LinearGradientBrush(Hex(top), Hex(bottom), 90));
        }
    }

    private static System.Windows.Media.Color Hex(string hex)
    {
        var c = HexColor.Parse(hex) ?? (0, 0, 0);
        return System.Windows.Media.Color.FromRgb(c.R, c.G, c.B);
    }

    /// <summary>While music plays, the closed island grows a row with the sung line.</summary>
    public bool ShowsClosedLyrics =>
        ClosedActivity == ClosedActivity.NowPlaying && Settings.LyricsEnabled && Settings.LyricsUnderIsland
        && Lyrics.Lyrics is { IsSynced: true };

    /// <summary>The idle pill, before any live activity.</summary>
    public const double PillWidth = 150;
    public const double PillHeight = 10;
    public const double ActivityHeight = 32;
    public const double ClosedLyricsHeight = 24;
    public const double EditBarHeight = 84;
    /// <summary>Gap above the island, between it and the top of the screen.</summary>
    public const double TopGap = 6;

    public double ClosedWidth
    {
        get
        {
            var activity = ClosedActivity;
            if (activity == ClosedActivity.None) return PillWidth;
            var width = 120 + activity.SideWidth() * 2;
            return ShowsClosedLyrics ? Math.Max(width, 360) : width;
        }
    }

    public double ClosedHeight => ClosedActivity == ClosedActivity.None ? PillHeight
        : ActivityHeight + (ShowsClosedLyrics ? ClosedLyricsHeight : 0);

    public double OpenWidth => Settings.IslandSize.OpenSize().Width;
    public double OpenHeight => Settings.IslandSize.OpenSize().Height + (IsEditing ? EditBarHeight : 0);

    public double IslandWidth => IsOpen ? OpenWidth : ClosedWidth;
    public double IslandHeight => IsOpen ? OpenHeight : ClosedHeight;

    /// <summary>The largest the island gets: the window is sized for this so it never resizes.</summary>
    public static (double Width, double Height) MaxSize =>
        (IslandSize.Large.OpenSize().Width + 40, IslandSize.Large.OpenSize().Height + EditBarHeight + TopGap + 30);

    public double Elapsed => Media.ElapsedAt(Now);
    public int? CurrentLyricIndex => Lyrics.CurrentIndex(Elapsed);
    public string? CurrentLyricText => Lyrics.CurrentLine(Elapsed)?.Text is { } text ? (text.Length == 0 ? "♪" : text) : null;

    /// <summary>Rebuilt only when widgets are shown, hidden or reordered, so the selected tab stays highlighted.</summary>
    [ObservableProperty] private IReadOnlyList<WidgetKind> _visibleWidgets = Array.Empty<WidgetKind>();

    public bool ShowsGloss => IsOpen && Settings.GlossyIsland;

    public System.Windows.Media.Brush AccentBrush => Frozen(new System.Windows.Media.SolidColorBrush(Media.AccentColor));

    /// <summary>A faint reflection of the album's color at the bottom of the open island.</summary>
    public System.Windows.Media.Brush? GlossTintBrush => Media.IsPlaying
        ? Frozen(new System.Windows.Media.RadialGradientBrush(
            System.Windows.Media.Color.FromArgb(41, Media.AccentColor.R, Media.AccentColor.G, Media.AccentColor.B),
            System.Windows.Media.Colors.Transparent) { Center = new(0.5, 1), GradientOrigin = new(0.5, 1), RadiusX = 0.45, RadiusY = 0.9 })
        : null;

    public string LiveScoreLeft => Sports.Snapshot?.Featured is { } g ? $"{g.Away.Team.ShortLabel} {g.Away.Score ?? "0"}" : "";
    public string LiveScoreRight => Sports.Snapshot?.Featured is { } g ? $"{g.Home.Score ?? "0"} {g.Home.Team.ShortLabel}" : "";
    public string HeadsUpCountdown => Calendar.HeadsUp is { } e ? RelativeTime.Countdown(e.Start, Now) : "";

    public bool ShowsBattery => Settings.ShowBattery && Battery.HasBattery;
    public string BatteryGlyph => Battery.IsCharging ? Glyphs.Lightning : BatteryLevelGlyph(Battery.Percent ?? 0);
    public System.Windows.Media.Brush BatteryBrush => Frozen(new System.Windows.Media.SolidColorBrush(
        Battery.IsLow ? System.Windows.Media.Color.FromRgb(0xFF, 0x45, 0x3A)
        : Battery.IsCharging ? System.Windows.Media.Color.FromRgb(0x30, 0xD1, 0x58)
        : System.Windows.Media.Colors.White));

    /// <summary>Battery0 … Battery10 glyphs in Segoe MDL2 / Fluent Icons (E850–E85A).</summary>
    private static string BatteryLevelGlyph(int percent) =>
        ((char)(0xE850 + Math.Clamp((int)Math.Round(percent / 10.0), 0, 10))).ToString();

    private static T Frozen<T>(T freezable) where T : System.Windows.Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    partial void OnNowChanged(DateTime value)
    {
        OnPropertyChanged(nameof(Elapsed));
        OnPropertyChanged(nameof(CurrentLyricIndex));
        OnPropertyChanged(nameof(CurrentLyricText));
        OnPropertyChanged(nameof(HeadsUpCountdown));
        if (Timer.State.Running || ClosedActivity == ClosedActivity.Timer) OnPropertyChanged(nameof(TimerClosedText));
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (value) WillOpen(); else DidClose();
        RaiseDerived();
    }

    partial void OnIsEditingChanged(bool value) => RaiseDerived();
    partial void OnTabChanged(WidgetKind value) => UpdateActiveWidgets();
    partial void OnIsUnlockedChanged(bool value) => RaiseDerived();
    partial void OnTransientActivityChanged(ClosedActivity? value) => RaiseDerived();

    private void RaiseDerived()
    {
        OnPropertyChanged(nameof(ClosedActivity));
        OnPropertyChanged(nameof(ShowsClosedLyrics));
        OnPropertyChanged(nameof(ClosedWidth));
        OnPropertyChanged(nameof(ClosedHeight));
        OnPropertyChanged(nameof(OpenWidth));
        OnPropertyChanged(nameof(OpenHeight));
        OnPropertyChanged(nameof(IslandWidth));
        OnPropertyChanged(nameof(IslandHeight));
        OnPropertyChanged(nameof(ShowsGloss));
        OnPropertyChanged(nameof(AccentBrush));
        OnPropertyChanged(nameof(GlossTintBrush));
        OnPropertyChanged(nameof(LiveScoreLeft));
        OnPropertyChanged(nameof(LiveScoreRight));
        OnPropertyChanged(nameof(ShowsBattery));
        OnPropertyChanged(nameof(BatteryGlyph));
        OnPropertyChanged(nameof(BatteryBrush));
        OnPropertyChanged(nameof(TabIsLocked));
        OnPropertyChanged(nameof(TimerClosedText));
        OnPropertyChanged(nameof(TimerGlyph));
        OnPropertyChanged(nameof(IslandBackground));
        UpdateActiveWidgets();
    }

    /// <summary>The camera and the system monitor only run while their widget is on screen.</summary>
    private void UpdateActiveWidgets()
    {
        var showing = IsOpen && !TabIsLocked;
        SystemMonitor.SetActive(showing && Tab == WidgetKind.System);
        var mirror = showing && Tab == WidgetKind.Mirror;
        Mirror.SetActive(mirror);
    }

    // MARK: - Actions

    /// <summary>Shows a closed activity for a few seconds, e.g. "Charging".</summary>
    public void Flash(ClosedActivity activity, double seconds = 3)
    {
        TransientActivity = activity;
        _transientTimer.Stop();
        _transientTimer.Interval = TimeSpan.FromSeconds(seconds);
        _transientTimer.Start();
    }

    [RelayCommand]
    private void SelectTab(WidgetKind tab) => Tab = tab;

    [RelayCommand]
    private void ToggleEditing() => IsEditing = !IsEditing;

    [RelayCommand]
    private void ShowSettings() => OpenSettings();

    private void WillOpen()
    {
        EnsureVisibleTab();
        Battery.Refresh();
        if (Settings.IsVisible(WidgetKind.Weather)) Weather.RefreshIfStale();
        if (Settings.IsVisible(WidgetKind.Sports)) Sports.RefreshIfStale();
        if (Settings.IsVisible(WidgetKind.Calendar)) Calendar.RefreshIfStale();
    }

    private void DidClose()
    {
        IsEditing = false;
        WantsKeyboard = false;
        // Locked widgets lock again every time the island closes.
        IsUnlocked = false;
        UnlockError = null;
    }

    /// <summary>Asks for Windows Hello, then shows the locked widgets until the island closes.</summary>
    public async Task UnlockAsync(IntPtr window)
    {
        UnlockError = null;
        var error = await HelloLock.VerifyAsync(window, "Unlock NotchIsland");
        if (error is null) IsUnlocked = true;
        else if (error.Length > 0) UnlockError = error;
    }

    public async void Ask(string question)
    {
        question = question.Trim();
        if (question.Length == 0 || AskBusy) return;
        AskError = null;
        Conversation.Add(new ChatTurn(true, question));
        AskBusy = true;
        var cancel = _ask = new CancellationTokenSource();
        try
        {
            var key = ApiKeyStore.Load() ?? "";
            var turns = Conversation.ToList();
            var answer = await Task.Run(() => ClaudeAssistant.AskAsync(key, turns, cancel.Token));
            if (!cancel.IsCancellationRequested) Conversation.Add(new ChatTurn(false, answer));
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            AskError = e is ClaudeException ? e.Message : "Couldn't reach Claude. Check your connection.";
            // Take the question back out, so a retry doesn't send it twice.
            if (Conversation.LastOrDefault() is { FromUser: true } last) Conversation.Remove(last);
        }
        catch (Exception)
        {
        }
        finally
        {
            if (_ask == cancel) AskBusy = false;
        }
    }

    public void ClearConversation()
    {
        _ask?.Cancel();
        AskBusy = false;
        AskError = null;
        Conversation.Clear();
    }

    private void EnsureVisibleTab()
    {
        if (!Settings.IsVisible(Tab)) Tab = Settings.VisibleWidgets.FirstOrDefault();
    }
}
