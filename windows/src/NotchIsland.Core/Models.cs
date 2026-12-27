namespace NotchIsland.Core;

/// <summary>The widgets the island can show. Each one is a tab while the island is open.</summary>
public enum WidgetKind { Media, Weather, Calendar, Sports, Drop, Notes, Timer, Shortcuts, Ask, Mirror, Clipboard, System, Dictation }

public static class WidgetKindInfo
{
    public static string Title(this WidgetKind kind) => kind switch
    {
        WidgetKind.Media => "Now Playing",
        WidgetKind.Weather => "Weather",
        WidgetKind.Calendar => "Calendar",
        WidgetKind.Sports => "Sports",
        WidgetKind.Drop => "Drop Zone",
        WidgetKind.Notes => "Notes",
        WidgetKind.Timer => "Timer & Focus",
        WidgetKind.Shortcuts => "Shortcuts",
        WidgetKind.Ask => "Ask Claude",
        WidgetKind.Mirror => "Mirror",
        WidgetKind.Clipboard => "Clipboard",
        WidgetKind.System => "System",
        _ => "Dictation",
    };

    /// <summary>Widgets added after the first release start hidden, except Timer; turn them on in the customize bar.</summary>
    public static readonly WidgetKind[] HiddenByDefault =
        { WidgetKind.Shortcuts, WidgetKind.Ask, WidgetKind.Mirror, WidgetKind.Clipboard, WidgetKind.System, WidgetKind.Dictation };

    /// <summary>Short label for the customize bar.</summary>
    public static string ShortTitle(this WidgetKind kind) => kind switch
    {
        WidgetKind.Media => "Music",
        WidgetKind.Drop => "Drop",
        WidgetKind.Timer => "Timer",
        WidgetKind.Ask => "Claude",
        _ => kind.Title(),
    };

    /// <summary>Glyph in the Segoe Fluent Icons / Segoe MDL2 Assets font.</summary>
    public static string Glyph(this WidgetKind kind) => kind switch
    {
        WidgetKind.Media => Glyphs.MusicNote,
        WidgetKind.Weather => Glyphs.PartlyCloudy,
        WidgetKind.Calendar => Glyphs.Calendar,
        WidgetKind.Sports => Glyphs.Trophy,
        WidgetKind.Drop => Glyphs.Download,
        WidgetKind.Notes => Glyphs.Note,
        WidgetKind.Timer => Glyphs.Timer,
        WidgetKind.Shortcuts => Glyphs.Shortcuts,
        WidgetKind.Ask => Glyphs.Chat,
        WidgetKind.Mirror => Glyphs.Camera,
        WidgetKind.Clipboard => Glyphs.Paste,
        WidgetKind.System => Glyphs.Speed,
        _ => Glyphs.Microphone,
    };
}

public enum IslandSize { Compact, Regular, Large }

public static class IslandSizeInfo
{
    public static (double Width, double Height) OpenSize(this IslandSize size) => size switch
    {
        IslandSize.Compact => (560, 190),
        IslandSize.Regular => (640, 210),
        _ => (720, 250),
    };
}

public enum TemperatureUnit { Celsius, Fahrenheit }

public static class TemperatureUnitInfo
{
    public static string ApiValue(this TemperatureUnit unit) => unit == TemperatureUnit.Celsius ? "celsius" : "fahrenheit";
    public static string WindUnit(this TemperatureUnit unit) => unit == TemperatureUnit.Celsius ? "kmh" : "mph";
    public static string WindLabel(this TemperatureUnit unit) => unit == TemperatureUnit.Celsius ? "km/h" : "mph";

    /// <summary>Fahrenheit in the regions that use it, Celsius elsewhere.</summary>
    public static TemperatureUnit LocaleDefault(string regionCode) =>
        regionCode is "US" or "LR" or "MM" or "BS" or "BZ" or "KY" or "PW" ? TemperatureUnit.Fahrenheit : TemperatureUnit.Celsius;
}

public enum DesktopLyricsStyle
{
    Off,
    /// <summary>Cover, title and progress on the left, scrolling lyrics on the right.</summary>
    CoverAndLyrics,
    /// <summary>Big centered lyrics.</summary>
    BigLyrics,
    /// <summary>One line near the bottom of the screen.</summary>
    BottomLine,
    /// <summary>Words light up as stars joined into a constellation.</summary>
    Stars,
}

public static class DesktopLyricsStyleInfo
{
    public static string Title(this DesktopLyricsStyle style) => style switch
    {
        DesktopLyricsStyle.Off => "Off",
        DesktopLyricsStyle.CoverAndLyrics => "Cover and lyrics",
        DesktopLyricsStyle.BigLyrics => "Big lyrics",
        DesktopLyricsStyle.BottomLine => "Bottom line",
        _ => "Stars",
    };
}

public enum LyricsTextSize { Small, Medium, Large }

public static class LyricsTextSizeInfo
{
    public static double Scale(this LyricsTextSize size) => size switch
    {
        LyricsTextSize.Small => 0.8,
        LyricsTextSize.Medium => 1,
        _ => 1.3,
    };
}

public enum DisplayChoice
{
    /// <summary>The display Windows calls primary.</summary>
    Primary,
    /// <summary>Whichever display the pointer was on when NotchIsland started or the setting changed.</summary>
    Pointer,
}

/// <summary>What the island shows while closed, in priority order.</summary>
public enum ClosedActivity { None, Charging, LiveScore, UpcomingEvent, NowPlaying, Timer, ScoreAlert, Hud, Dictation, Remote }

public static class ClosedActivityInfo
{
    /// <summary>Extra width added on each side of the closed pill.</summary>
    public static double SideWidth(this ClosedActivity activity) => activity switch
    {
        ClosedActivity.NowPlaying => 40,
        ClosedActivity.Charging => 64,
        ClosedActivity.LiveScore => 70,
        ClosedActivity.UpcomingEvent => 84,
        ClosedActivity.Timer => 64,
        ClosedActivity.ScoreAlert => 110,
        ClosedActivity.Hud => 70,
        ClosedActivity.Dictation => 80,
        ClosedActivity.Remote => 80,
        _ => 0,
    };

    /// <summary>Picks what the closed island shows. A flashed activity (like "Charging") wins.</summary>
    public static ClosedActivity Pick(ClosedActivity? transient, bool liveActivitiesOn,
                                      bool sportsVisible, bool gameIsLive,
                                      bool calendarVisible, bool hasHeadsUp,
                                      bool mediaVisible, bool isPlaying,
                                      bool timerRunning = false, bool dictating = false, bool remoteConnected = false)
    {
        if (transient is { } flashed) return flashed;
        // A phone using this PC always shows, so you know.
        if (remoteConnected) return ClosedActivity.Remote;
        // You started these yourself, so they show even with live activities off.
        if (dictating) return ClosedActivity.Dictation;
        if (timerRunning) return ClosedActivity.Timer;
        if (!liveActivitiesOn) return ClosedActivity.None;
        if (sportsVisible && gameIsLive) return ClosedActivity.LiveScore;
        if (calendarVisible && hasHeadsUp) return ClosedActivity.UpcomingEvent;
        if (mediaVisible && isPlaying) return ClosedActivity.NowPlaying;
        return ClosedActivity.None;
    }
}

/// <summary>Glyphs from Segoe Fluent Icons (Windows 11) and Segoe MDL2 Assets (Windows 10).</summary>
public static class Glyphs
{
    public const string Timer = "\uE916";
    public const string Shortcuts = "\uE8A9";
    public const string Chat = "\uE8BD";
    public const string Camera = "\uE722";
    public const string Paste = "\uE77F";
    public const string Speed = "\uEC4A";
    public const string Microphone = "\uE720";
    public const string Send = "\uE724";
    public const string Volume = "\uE767";
    public const string Brightness = "\uE706";
    public const string Stop = "\uE71A";
    public const string Unlock = "\uE785";
    public const string Theme = "\uE790";
    public const string Link = "\uE71B";
    public const string Globe = "\uE774";
    public const string Stopwatch = "\uE916";
    public const string MusicNote = "\uEC4F";
    public const string PartlyCloudy = "\uE753";
    public const string Calendar = "\uE787";
    public const string Trophy = "\uE7FC";
    public const string Download = "\uE896";
    public const string Note = "\uE70B";
    public const string Play = "\uE768";
    public const string Pause = "\uE769";
    public const string Previous = "\uE892";
    public const string Next = "\uE893";
    public const string Shuffle = "\uE8B1";
    public const string Repeat = "\uE8EE";
    public const string Lyrics = "\uE720";
    public const string Settings = "\uE713";
    public const string Customize = "\uE771";
    public const string Add = "\uE710";
    public const string Delete = "\uE74D";
    public const string Pin = "\uE718";
    public const string Unpin = "\uE77A";
    public const string Copy = "\uE8C8";
    public const string Share = "\uE72D";
    public const string Folder = "\uE8B7";
    public const string FolderOpen = "\uE838";
    public const string Location = "\uE81D";
    public const string Warning = "\uE7BA";
    public const string Lightning = "\uE945";
    public const string ChevronLeft = "\uE76B";
    public const string ChevronRight = "\uE76C";
    public const string Clear = "\uE894";
    public const string Refresh = "\uE72C";
    public const string Key = "\uE192";
    public const string Lock = "\uE72E";
    public const string Phone = "\uE8EA";
}

/// <summary>A load that can be idle, in progress, or failed with a message.</summary>
public abstract record LoadState
{
    public sealed record Idle : LoadState;
    public sealed record Loading : LoadState;
    public sealed record Failed(string Message) : LoadState;

    public static readonly LoadState IdleState = new Idle();
    public static readonly LoadState LoadingState = new Loading();

    public bool IsLoading => this is Loading;
    public string? ErrorMessage => (this as Failed)?.Message;
}

public static class TimeFormat
{
    /// <summary>"3:05" or "1:02:03".</summary>
    public static string Clock(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0) return "0:00";
        var total = (int)Math.Floor(seconds);
        var hours = total / 3600;
        var minutes = total % 3600 / 60;
        var secs = total % 60;
        return hours > 0 ? $"{hours}:{minutes:00}:{secs:00}" : $"{minutes}:{secs:00}";
    }
}

public static class AudioMath
{
    /// <summary>Maps -50 dB…0 dB to 0…1.</summary>
    public static double Normalized(double rms)
    {
        var decibels = 20 * Math.Log10(Math.Max(rms, 1e-6));
        return Math.Clamp((decibels + 50) / 50, 0, 1);
    }

    /// <summary>A beat is a jump well above the recent average, at most ~3.5 per second.</summary>
    public static bool IsBeat(double value, double average, double secondsSinceLastBeat) =>
        value > average + 0.08 && secondsSinceLastBeat > 0.28;
}
