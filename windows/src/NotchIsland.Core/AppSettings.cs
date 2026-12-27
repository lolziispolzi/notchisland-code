using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NotchIsland.Core;

/// <summary>
/// User preferences, saved as JSON in %APPDATA%\NotchIsland\settings.json whenever one changes.
/// Mirrors the Mac app's settings so both versions behave the same.
/// </summary>
public partial class AppSettings : ObservableObject
{
    [ObservableProperty] private bool _openOnHover = true;
    [ObservableProperty] private double _hoverDelay = 0.1;
    [ObservableProperty] private bool _showLiveActivities = true;
    [ObservableProperty] private bool _showBattery = true;
    [ObservableProperty] private bool _showTrayIcon = true;
    [ObservableProperty] private bool _glossyIsland = true;
    [ObservableProperty] private bool _islandAboveFullScreen = true;
    [ObservableProperty] private DisplayChoice _displayChoice = DisplayChoice.Primary;
    [ObservableProperty] private IslandSize _islandSize = IslandSize.Compact;
    [ObservableProperty] private List<WidgetKind> _widgetOrder = Enum.GetValues<WidgetKind>().ToList();
    [ObservableProperty] private List<WidgetKind> _hiddenWidgets = WidgetKindInfo.HiddenByDefault.ToList();
    /// <summary>Widgets that need Windows Hello (face, fingerprint or PIN) before they open.</summary>
    [ObservableProperty] private List<WidgetKind> _lockedWidgets = new();
    [ObservableProperty] private IslandTheme _theme = IslandTheme.Black;
    [ObservableProperty] private List<IslandShortcut> _shortcuts = new();

    [ObservableProperty] private TemperatureUnit _temperatureUnit = TemperatureUnitInfo.LocaleDefault(System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName);
    [ObservableProperty] private bool _useCurrentLocation = true;
    [ObservableProperty] private WeatherLocation? _manualLocation;

    [ObservableProperty] private SavedTeam? _favoriteTeam;

    [ObservableProperty] private int _eventHeadsUpMinutes = 10;
    [ObservableProperty] private int _newEventAlertMinutes = 10;
    /// <summary>iCal (.ics) links of calendars to show: Outlook, Google and iCloud all offer one.</summary>
    [ObservableProperty] private List<string> _calendarFeeds = new();

    [ObservableProperty] private List<string> _customDropFolders = new();
    [ObservableProperty] private bool _removeAfterCopy;

    [ObservableProperty] private bool _lyricsEnabled = true;
    [ObservableProperty] private bool _lyricsUnderIsland = true;
    [ObservableProperty] private double _lyricsOffset;
    [ObservableProperty] private DesktopLyricsStyle _desktopLyricsStyle = DesktopLyricsStyle.CoverAndLyrics;
    [ObservableProperty] private bool _desktopLyricsTint = true;
    [ObservableProperty] private LyricsTextSize _desktopLyricsSize = LyricsTextSize.Medium;

    [ObservableProperty] private bool _edgeGlowEnabled;
    [ObservableProperty] private bool _edgeGlowReactsToAudio;

    [ObservableProperty] private int _focusMinutes = 25;
    [ObservableProperty] private int _breakMinutes = 5;
    [ObservableProperty] private int _timerMinutes = 5;
    /// <summary>Show a flash on the island when your team scores.</summary>
    [ObservableProperty] private bool _scoreAlerts = true;
    [ObservableProperty] private bool _translateLyrics;
    [ObservableProperty] private string _translationLanguage = System.Globalization.CultureInfo.CurrentUICulture.EnglishName.Split(' ')[0];
    /// <summary>Show volume and brightness changes on the island.</summary>
    [ObservableProperty] private bool _volumeHud = true;
    [ObservableProperty] private bool _clipboardHistory = true;
    /// <summary>Ctrl+Shift+Space starts and stops dictation anywhere.</summary>
    [ObservableProperty] private bool _dictationHotkey = true;
    /// <summary>Download and install new versions on their own; otherwise ask first.</summary>
    [ObservableProperty] private bool _autoUpdate = true;
    /// <summary>Let paired phones see and control this PC. Off until you turn it on.</summary>
    [ObservableProperty] private bool _remoteAccess;
    /// <summary>Identifies this PC's room on the relay. Made the first time Remote Access is used.</summary>
    [ObservableProperty] private string _remoteLaptopId = "";

    /// <summary>The first-run tour was finished or closed. Settings from before the tour existed count as seen.</summary>
    [ObservableProperty] private bool _tourSeen;

    [ObservableProperty] private string _wallpaperTheme = "light";
    [ObservableProperty] private string? _currentWallpaperId;
    /// <summary>Also sets the lock screen picture when applying a wallpaper (Windows 10 and 11).</summary>
    [ObservableProperty] private bool _wallpaperAlsoLockScreen;

    [JsonIgnore] public string? FilePath { get; private set; }
    private bool _loading;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Widgets in order, without the hidden ones.</summary>
    [JsonIgnore]
    public IReadOnlyList<WidgetKind> VisibleWidgets => WidgetOrder.Where(w => !HiddenWidgets.Contains(w)).ToList();

    public bool IsVisible(WidgetKind widget) => !HiddenWidgets.Contains(widget);

    /// <summary>Shows or hides a widget. The last visible widget can't be hidden.</summary>
    public void SetVisible(WidgetKind widget, bool visible)
    {
        var hidden = new List<WidgetKind>(HiddenWidgets);
        if (visible)
        {
            hidden.Remove(widget);
        }
        else
        {
            if (VisibleWidgets.Count <= 1 && IsVisible(widget)) return;
            if (!hidden.Contains(widget)) hidden.Add(widget);
        }
        HiddenWidgets = hidden;
    }

    /// <summary>Moves a widget left (-1) or right (+1) in the order.</summary>
    public void Move(WidgetKind widget, int offset)
    {
        var order = new List<WidgetKind>(WidgetOrder);
        var index = order.IndexOf(widget);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= order.Count) return;
        order.RemoveAt(index);
        order.Insert(target, widget);
        WidgetOrder = order;
    }

    partial void OnWidgetOrderChanged(List<WidgetKind> value) => OnPropertyChanged(nameof(VisibleWidgets));
    partial void OnHiddenWidgetsChanged(List<WidgetKind> value) => OnPropertyChanged(nameof(VisibleWidgets));

    public static AppSettings Load(string filePath)
    {
        AppSettings settings;
        try
        {
            var text = File.Exists(filePath) ? File.ReadAllText(filePath) : null;
            settings = text is null ? new AppSettings() : JsonSerializer.Deserialize<AppSettings>(text, JsonOptions) ?? new AppSettings();
            // Someone who used NotchIsland before the tour existed doesn't need it.
            if (text is not null && !text.Contains($"\"{nameof(TourSeen)}\"")) settings.TourSeen = true;
        }
        catch (Exception)
        {
            // A damaged file shouldn't stop the app: start over with defaults.
            settings = new AppSettings { TourSeen = true };
        }
        settings.Repair();
        settings.FilePath = filePath;
        return settings;
    }

    /// <summary>Adds widgets missing from an older settings file and drops unknown ones.</summary>
    internal void Repair()
    {
        _loading = true;
        var all = Enum.GetValues<WidgetKind>();
        var order = WidgetOrder.Where(all.Contains).Distinct().ToList();
        var added = all.Where(w => !order.Contains(w)).ToList();
        order.AddRange(added);
        WidgetOrder = order;
        // Widgets new to this settings file start hidden if they're optional.
        HiddenWidgets = HiddenWidgets.Concat(added.Where(WidgetKindInfo.HiddenByDefault.Contains))
                                     .Where(all.Contains).Distinct().ToList();
        LockedWidgets = LockedWidgets.Where(all.Contains).Distinct().ToList();
        if (HiddenWidgets.Count >= all.Length) HiddenWidgets = new List<WidgetKind>();
        HoverDelay = Math.Clamp(HoverDelay, 0, 1);
        _loading = false;
    }

    public void Save()
    {
        if (FilePath is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (IOException)
        {
            // Try again on the next change.
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!_loading && e.PropertyName is not (nameof(VisibleWidgets) or nameof(FilePath))) Save();
    }
}
