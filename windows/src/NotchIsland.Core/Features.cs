using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Anthropic;
using Anthropic.Models.Beta.Messages;

namespace NotchIsland.Core;

// MARK: - Themes

public enum IslandTheme { Black, Album, Midnight, Graphite, Aurora, Sunset }

public static class IslandThemeInfo
{
    public static string Title(this IslandTheme theme) => theme switch
    {
        IslandTheme.Black => "Black",
        IslandTheme.Album => "Album color",
        IslandTheme.Midnight => "Midnight",
        IslandTheme.Graphite => "Graphite",
        IslandTheme.Aurora => "Aurora",
        _ => "Sunset",
    };

    /// <summary>Top and bottom colors of the island's gradient ("#RRGGBB"). Album uses the artwork's color.</summary>
    public static (string Top, string Bottom) Colors(this IslandTheme theme, string? albumHex = null) => theme switch
    {
        IslandTheme.Album => ("#000000", Darken(albumHex ?? "#30D158", 0.45)),
        IslandTheme.Midnight => ("#05070F", "#14204A"),
        IslandTheme.Graphite => ("#141416", "#34343A"),
        IslandTheme.Aurora => ("#03100D", "#0E4A3C"),
        IslandTheme.Sunset => ("#120608", "#5A1F2A"),
        _ => ("#000000", "#000000"),
    };

    /// <summary>Mixes a color toward black, so text stays readable on it.</summary>
    public static string Darken(string hex, double amount)
    {
        var c = HexColor.Parse(hex) ?? (48, 209, 88);
        byte D(byte v) => (byte)Math.Round(v * (1 - amount));
        return $"#{D(c.R):X2}{D(c.G):X2}{D(c.B):X2}";
    }
}

// MARK: - Shortcuts

/// <summary>A button in the Shortcuts widget: opens a website, an app or a file.</summary>
public sealed record IslandShortcut
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = "";
    /// <summary>A URL ("https://…", "spotify:", "mailto:…") or a path to an app or file.</summary>
    public string Target { get; init; } = "";

    [JsonIgnore] public bool IsWeb => Target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || Target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>"example.com" becomes "https://example.com", so a typed address works.</summary>
    public static string NormalizeTarget(string target)
    {
        var t = target.Trim();
        if (t.Length == 0) return t;
        if (Regex.IsMatch(t, @"^[a-zA-Z][a-zA-Z0-9+.-]*:")) return t; // already has a scheme or drive letter
        if (t.StartsWith('\\') || t.StartsWith('/')) return t;
        return t.Contains('.') && !t.Contains(' ') ? "https://" + t : t;
    }

    /// <summary>A name from the target when none is given: the site or the file name.</summary>
    public static string DefaultName(string target)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
            return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        // Split on both separators, so a Windows path reads the same on any OS.
        var file = target.TrimEnd('\\', '/').Split('\\', '/').Last();
        var dot = file.LastIndexOf('.');
        var name = dot > 0 ? file[..dot] : file;
        return name.Length > 0 ? name : target;
    }
}

// MARK: - Calendar meeting links

public static partial class MeetingLink
{
    [GeneratedRegex(@"https://[A-Za-z0-9.-]*(zoom\.us/(j|my|s|w)/|meet\.google\.com/|teams\.microsoft\.com/l/meetup-join/|teams\.live\.com/meet/|webex\.com/(meet|join)/|[a-z0-9-]+\.webex\.com/|whereby\.com/|meet\.jit\.si/|chime\.aws/)[^\s<>""')\]]*", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();

    /// <summary>The first video-call link (Zoom, Meet, Teams, Webex, Whereby, Jitsi, Chime) in the given texts.</summary>
    public static string? Find(params string?[] texts)
    {
        foreach (var text in texts)
        {
            if (string.IsNullOrEmpty(text)) continue;
            var match = Pattern().Match(text);
            if (match.Success) return match.Value.TrimEnd('.', ',', ';');
        }
        return null;
    }

    /// <summary>"Zoom", "Google Meet", "Teams"… for the button.</summary>
    public static string ServiceName(string url)
    {
        var lower = url.ToLowerInvariant();
        if (lower.Contains("zoom.us")) return "Zoom";
        if (lower.Contains("meet.google")) return "Meet";
        if (lower.Contains("teams.")) return "Teams";
        if (lower.Contains("webex")) return "Webex";
        if (lower.Contains("whereby")) return "Whereby";
        if (lower.Contains("jit.si")) return "Jitsi";
        return "Call";
    }
}

// MARK: - Timer, stopwatch and focus

public enum TimerMode { Timer, Stopwatch, Focus }

public enum FocusPhase { Work, Break }

/// <summary>
/// The timer widget's state. Pure: every change returns a new state, and the time left is
/// computed from the clock, so it stays right while the app is busy or the PC sleeps.
/// </summary>
public sealed record TimerState
{
    public TimerMode Mode { get; init; } = TimerMode.Timer;
    public bool Running { get; init; }
    /// <summary>Length of the current countdown in seconds (Timer and Focus).</summary>
    public double Duration { get; init; } = 300;
    /// <summary>When the current run started (only while running).</summary>
    public DateTime? StartedAt { get; init; }
    /// <summary>Time counted before the current run (pauses).</summary>
    public double Banked { get; init; }
    public FocusPhase Phase { get; init; } = FocusPhase.Work;
    /// <summary>Completed focus sessions today.</summary>
    public int Sessions { get; init; }

    public bool CountsDown => Mode != TimerMode.Stopwatch;

    public double Elapsed(DateTime now) => Banked + (Running && StartedAt is { } s ? Math.Max(0, (now - s).TotalSeconds) : 0);
    public double Remaining(DateTime now) => Math.Max(0, Duration - Elapsed(now));
    public double Progress(DateTime now) => CountsDown && Duration > 0 ? Math.Clamp(Elapsed(now) / Duration, 0, 1) : 0;
    public bool IsIdle => !Running && Banked == 0;

    /// <summary>What to show: time left for countdowns, time elapsed for the stopwatch.</summary>
    public string Display(DateTime now)
    {
        var seconds = CountsDown ? Math.Ceiling(Remaining(now)) : Math.Floor(Elapsed(now));
        return TimeFormat.Clock(seconds);
    }

    public TimerState Start(DateTime now) => Running ? this : this with { Running = true, StartedAt = now };
    public TimerState Pause(DateTime now) => Running ? this with { Running = false, Banked = Elapsed(now), StartedAt = null } : this;
    public TimerState Reset() => this with { Running = false, Banked = 0, StartedAt = null, Phase = FocusPhase.Work };

    public TimerState WithMode(TimerMode mode, int timerMinutes, int focusMinutes) => new()
    {
        Mode = mode,
        Duration = mode == TimerMode.Focus ? focusMinutes * 60 : timerMinutes * 60,
        Sessions = Sessions,
    };

    public TimerState WithMinutes(int minutes) => IsIdle && CountsDown ? this with { Duration = Math.Clamp(minutes, 1, 600) * 60 } : this;

    /// <summary>
    /// Called on every tick. When a countdown reaches zero it returns what finished; Focus
    /// then switches between work and break and keeps going.
    /// </summary>
    public (TimerState Next, string? Finished) Tick(DateTime now, int focusMinutes, int breakMinutes)
    {
        if (!Running || !CountsDown || Remaining(now) > 0) return (this, null);
        if (Mode == TimerMode.Timer) return (Reset(), "Time's up");
        if (Phase == FocusPhase.Work)
        {
            return (this with { Phase = FocusPhase.Break, Duration = breakMinutes * 60, Banked = 0, StartedAt = now, Sessions = Sessions + 1 },
                    "Focus done: take a break");
        }
        return (this with { Phase = FocusPhase.Work, Duration = focusMinutes * 60, Banked = 0, StartedAt = now }, "Break's over: back to it");
    }
}

// MARK: - Score alerts

public static class ScoreAlert
{
    /// <summary>
    /// What to flash when a followed game changes: a score, kick-off or the final result.
    /// Null when nothing worth showing changed.
    /// </summary>
    public static string? Detect(Game? before, Game? after)
    {
        if (before is null || after is null || before.Id != after.Id) return null;
        string Line(Game g) => $"{g.Away.Team.ShortLabel} {g.Away.Score ?? "0"} – {g.Home.Score ?? "0"} {g.Home.Team.ShortLabel}";
        if (before.State == GameState.Pre && after.State == GameState.Live) return "Kick-off · " + Line(after);
        if (before.State != GameState.Post && after.State == GameState.Post) return "Final · " + Line(after);
        if (after.State == GameState.Live && (before.Home.Score != after.Home.Score || before.Away.Score != after.Away.Score))
        {
            var homeUp = double.TryParse(after.Home.Score, out var h) && double.TryParse(before.Home.Score ?? "0", out var hb) && h > hb;
            var scorer = homeUp ? after.Home.Team.ShortLabel : after.Away.Team.ShortLabel;
            return $"{scorer} scores! · " + Line(after);
        }
        return null;
    }
}

// MARK: - Clipboard history

public sealed record ClipboardEntry(string Id, string? Text, byte[]? ImagePng, DateTime CopiedAt)
{
    public string Preview => Text is { } t ? (t.Length > 120 ? t[..120].Replace('\n', ' ') + "…" : t.Replace('\n', ' ')) : "Image";
}

/// <summary>The last things you copied, newest first. Kept in memory only, never saved.</summary>
public sealed class ClipboardHistory
{
    public const int Capacity = 25;
    private readonly List<ClipboardEntry> _items = new();
    public IReadOnlyList<ClipboardEntry> Items => _items;

    /// <summary>Adds a copy. Copying the same text again moves it to the top instead of repeating it.</summary>
    public bool Add(string? text, byte[]? imagePng, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(text) && imagePng is null) return false;
        if (text is not null)
        {
            if (_items.Count > 0 && _items[0].Text == text) return false;
            _items.RemoveAll(e => e.Text == text);
        }
        _items.Insert(0, new ClipboardEntry(Guid.NewGuid().ToString("N"), text, imagePng, now));
        if (_items.Count > Capacity) _items.RemoveRange(Capacity, _items.Count - Capacity);
        return true;
    }

    public void Remove(string id) => _items.RemoveAll(e => e.Id == id);
    public void Clear() => _items.Clear();
}

// MARK: - System monitor

public static class SystemFormat
{
    /// <summary>"1.2 MB/s", "350 KB/s".</summary>
    public static string Rate(double bytesPerSecond)
    {
        string[] units = { "B/s", "KB/s", "MB/s", "GB/s" };
        var value = Math.Max(0, bytesPerSecond);
        var unit = 0;
        while (value >= 1000 && unit < units.Length - 1) { value /= 1024; unit++; }
        return unit == 0 ? $"{value:0} {units[unit]}" : $"{value:0.#} {units[unit]}";
    }

    /// <summary>"7.8 GB".</summary>
    public static string Size(double bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        var value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.#} {units[unit]}";
    }

    /// <summary>CPU use between two (idle, total) samples, 0…1.</summary>
    public static double CpuUsage(ulong idleBefore, ulong totalBefore, ulong idleAfter, ulong totalAfter)
    {
        var total = (double)(totalAfter - totalBefore);
        if (total <= 0) return 0;
        return Math.Clamp(1 - (idleAfter - idleBefore) / total, 0, 1);
    }
}

// MARK: - Claude

public sealed class ClaudeException(string message) : Exception(message);

/// <summary>A turn in the Ask Claude conversation.</summary>
public sealed record ChatTurn(bool FromUser, string Text);

/// <summary>
/// Ask Claude and lyrics translation, through the official Anthropic SDK with your own API key.
/// Uses Claude Opus 5.5 with server-side fallbacks, so a declined request is re-served by
/// another model instead of failing.
/// </summary>
public static class ClaudeAssistant
{
    public const string Model = "claude-opus-5-5";
    public const string FallbackBeta = "server-side-fallback-2026-07-01";

    private const string AskSystem =
        "You are Claude, answering inside NotchIsland, a small panel at the top of the user's screen. " +
        "Keep answers short and direct: a few sentences or a short list. Use plain text, no Markdown headings or tables.";

    public static async Task<string> AskAsync(string apiKey, IReadOnlyList<ChatTurn> conversation, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new ClaudeException("Add your Anthropic API key in Settings › Claude first.");
        var client = new AnthropicClient { ApiKey = apiKey };
        var messages = new List<BetaMessageParam>();
        foreach (var turn in conversation.TakeLast(20))
        {
            messages.Add(turn.FromUser ? new BetaUserMessageParam { Content = turn.Text } : new BetaAssistantMessageParam { Content = turn.Text });
        }
        var response = await client.Beta.Messages.Create(new MessageCreateParams
        {
            Model = Model,
            MaxTokens = 16000,
            Betas = [FallbackBeta],
            Fallbacks = new Default(),
            System = AskSystem,
            OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
            Messages = messages,
        }, token);
        if (response.StopReason == "refusal") throw new ClaudeException("Claude declined to answer that one.");
        var text = string.Join("\n", response.Content.Select(b => b.TryPickText(out var t) ? t.Text : null).Where(t => t is not null));
        return text.Trim().Length > 0 ? text.Trim() : throw new ClaudeException("Claude's reply was empty. Try again.");
    }

    /// <summary>Translates lyric lines into <paramref name="language"/>, one output line per input line.</summary>
    public static async Task<List<string>> TranslateAsync(string apiKey, IReadOnlyList<string> lines, string language, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new ClaudeException("Add your Anthropic API key in Settings › Claude first.");
        var client = new AnthropicClient { ApiKey = apiKey };
        var schema = new Dictionary<string, JsonElement>
        {
            ["type"] = JsonSerializer.SerializeToElement("object"),
            ["properties"] = JsonSerializer.SerializeToElement(new Dictionary<string, object>
            {
                ["translations"] = new Dictionary<string, object> { ["type"] = "array", ["items"] = new Dictionary<string, string> { ["type"] = "string" } },
            }),
            ["required"] = JsonSerializer.SerializeToElement(new[] { "translations" }),
            ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
        };
        var numbered = string.Join("\n", lines.Select((l, i) => $"{i + 1}. {l}"));
        var response = await client.Beta.Messages.Create(new MessageCreateParams
        {
            Model = Model,
            MaxTokens = 16000,
            Betas = [FallbackBeta],
            Fallbacks = new Default(),
            System = $"Translate song lyrics into {language}. Return exactly one translation per numbered input line, in order, " +
                     "without the numbers. Keep the meaning and tone; don't explain. If a line is already in that language, " +
                     "or is a sound like \"♪\" or \"oh\", return it unchanged. An empty line stays empty.",
            OutputConfig = new BetaOutputConfig
            {
                Effort = Effort.Low,
                Format = new BetaJsonOutputFormat { Schema = schema },
            },
            Messages = [new BetaUserMessageParam { Content = numbered }],
        }, token);
        if (response.StopReason == "refusal") throw new ClaudeException("Claude declined to translate this song.");
        var text = response.Content.Select(b => b.TryPickText(out var t) ? t.Text : null).FirstOrDefault(t => t is not null)
                   ?? throw new ClaudeException("Claude's reply couldn't be read.");
        return AlignTranslations(text, lines.Count);
    }

    /// <summary>Reads {"translations": [...]} and pads or trims it to the number of lines.</summary>
    public static List<string> AlignTranslations(string json, int count)
    {
        List<string> result;
        try
        {
            using var doc = JsonDocument.Parse(json);
            result = doc.RootElement.GetProperty("translations").EnumerateArray().Select(e => e.GetString() ?? "").ToList();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new ClaudeException("Claude's translation couldn't be read.");
        }
        while (result.Count < count) result.Add("");
        return result.Take(count).ToList();
    }
}
