using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NotchIsland.Core;

public sealed record CalendarEvent
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required DateTime Start { get; init; }
    public required DateTime End { get; init; }
    public bool IsAllDay { get; init; }
    public string? Location { get; init; }
    /// <summary>"#RRGGBB". Local events use the accent color; each calendar feed gets its own.</summary>
    public string Color { get; init; } = "#FF9F0A";
    /// <summary>Events from a calendar link can't be edited or deleted here.</summary>
    public bool IsLocal { get; init; }
    /// <summary>Minutes before the start to show an alert, or 0 for none. Local events only.</summary>
    public int AlertMinutes { get; init; }
    /// <summary>Zoom, Meet, Teams or Webex link found in the event, for a Join button.</summary>
    public string? MeetingUrl { get; init; }
}

public static class RelativeTime
{
    /// <summary>"now", "in 8m", "in 2h".</summary>
    public static string Countdown(DateTime start, DateTime now)
    {
        var minutes = (int)Math.Ceiling((start - now).TotalMinutes);
        if (minutes <= 0) return "now";
        if (minutes < 60) return $"in {minutes}m";
        return $"in {minutes / 60}h";
    }

    /// <summary>"Today · 3:00 PM", "Tomorrow · All day", "Thu · 9:30 AM".</summary>
    public static string EventLabel(DateTime start, bool isAllDay, DateTime now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var day = start.Date == now.Date ? "Today"
            : start.Date == now.Date.AddDays(1) ? "Tomorrow"
            : start.ToString("ddd", culture);
        // Newer ICU versions put a narrow no-break space before AM/PM; use a plain space.
        var time = isAllDay ? "All day" : start.ToString(culture.DateTimeFormat.ShortTimePattern, culture).Replace('\u202F', ' ');
        return $"{day} · {time}";
    }
}

public static class CalendarLogic
{
    /// <summary>The first timed event that starts within <paramref name="lead"/> from now.</summary>
    public static CalendarEvent? HeadsUp(IEnumerable<CalendarEvent> events, DateTime now, TimeSpan lead) =>
        events.Where(e => !e.IsAllDay && e.Start > now && e.Start - now <= lead).OrderBy(e => e.Start).FirstOrDefault();

    /// <summary>Events that haven't ended, from today through the next 7 days, soonest first.</summary>
    public static List<CalendarEvent> Upcoming(IEnumerable<CalendarEvent> events, DateTime now) =>
        events.Where(e => e.End > now && e.Start < now.Date.AddDays(8))
              .OrderBy(e => e.Start).ThenBy(e => e.Title, StringComparer.CurrentCulture)
              .ToList();

    /// <summary>The next whole hour, for a new event's default start.</summary>
    public static DateTime NextHour(DateTime now) => now.Date.AddHours(now.Hour + 1);

    /// <summary>Colors for calendar links, in order.</summary>
    public static readonly string[] FeedColors = { "#0A84FF", "#30D158", "#BF5AF2", "#FF375F", "#64D2FF", "#FFD60A" };
}

/// <summary>Events made in NotchIsland, saved as JSON next to the settings.</summary>
public sealed class LocalEventStore
{
    private readonly string _path;
    public List<CalendarEvent> Events { get; private set; } = new();

    public LocalEventStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                Events = JsonSerializer.Deserialize<List<CalendarEvent>>(File.ReadAllText(path), AppSettings.JsonOptions) ?? new();
        }
        catch (Exception)
        {
            Events = new();
        }
    }

    public CalendarEvent Add(string title, DateTime start, TimeSpan duration, int alertMinutes, string? location = null)
    {
        var e = new CalendarEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = title,
            Start = start,
            End = start + duration,
            AlertMinutes = alertMinutes,
            Location = location,
            IsLocal = true,
        };
        Events.Add(e);
        Save();
        return e;
    }

    public void Remove(string id)
    {
        Events.RemoveAll(e => e.Id == id);
        Save();
    }

    /// <summary>Drops events that ended more than a month ago.</summary>
    public void Prune(DateTime now)
    {
        if (Events.RemoveAll(e => e.End < now.AddDays(-30)) > 0) Save();
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(Events, AppSettings.JsonOptions));
    }
}

/// <summary>
/// Reads iCalendar (.ics) files, the format behind the "secret address" or "publish"
/// links that Outlook, Google Calendar and iCloud offer. Handles time zones, all-day
/// events and the common repeat rules (daily, weekly, monthly, yearly).
/// </summary>
public static class Ics
{
    public static List<CalendarEvent> Parse(string text, DateTime windowStart, DateTime windowEnd,
                                            string color = "#0A84FF", string idPrefix = "")
    {
        var result = new List<CalendarEvent>();
        Dictionary<string, List<(string Params, string Value)>>? current = null;
        foreach (var line in Unfold(text))
        {
            if (line == "BEGIN:VEVENT") { current = new(); continue; }
            if (line == "END:VEVENT")
            {
                if (current is not null) result.AddRange(Expand(current, windowStart, windowEnd, color, idPrefix));
                current = null;
                continue;
            }
            if (current is null) continue;
            var colon = FindValueColon(line);
            if (colon < 0) continue;
            var head = line[..colon];
            var value = line[(colon + 1)..];
            var semi = head.IndexOf(';');
            var name = (semi >= 0 ? head[..semi] : head).ToUpperInvariant();
            var parameters = semi >= 0 ? head[(semi + 1)..] : "";
            if (!current.TryGetValue(name, out var list)) current[name] = list = new();
            list.Add((parameters, value));
        }
        return result.OrderBy(e => e.Start).ToList();
    }

    /// <summary>Lines folded with a leading space or tab continue the previous line.</summary>
    internal static IEnumerable<string> Unfold(string text)
    {
        var builder = new StringBuilder();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t'))
            {
                builder.Append(raw, 1, raw.Length - 1);
                continue;
            }
            if (builder.Length > 0) yield return builder.ToString();
            builder.Clear().Append(raw);
        }
        if (builder.Length > 0) yield return builder.ToString();
    }

    /// <summary>The colon that ends the property name and parameters (quoted parameters may contain colons).</summary>
    private static int FindValueColon(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) return i;
        }
        return -1;
    }

    internal static string Unescape(string value) =>
        value.Replace("\\n", "\n").Replace("\\N", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

    private static IEnumerable<CalendarEvent> Expand(Dictionary<string, List<(string Params, string Value)>> props,
                                                     DateTime windowStart, DateTime windowEnd, string color, string idPrefix)
    {
        string? Value(string name) => props.TryGetValue(name, out var l) ? l[0].Value : null;
        if (!props.TryGetValue("DTSTART", out var startList)) yield break;
        if (Value("STATUS")?.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase) == true) yield break;
        if (ParseTime(startList[0].Params, startList[0].Value) is not { } start) yield break;

        TimeSpan duration;
        if (props.TryGetValue("DTEND", out var endList) && ParseTime(endList[0].Params, endList[0].Value) is { } end)
            duration = end.Time - start.Time;
        else if (Value("DURATION") is { } d && ParseDuration(d) is { } parsed)
            duration = parsed;
        else
            duration = start.AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
        if (duration < TimeSpan.Zero) duration = TimeSpan.Zero;

        var title = Unescape(Value("SUMMARY") ?? "Untitled");
        var location = Value("LOCATION") is { } loc && loc.Length > 0 ? Unescape(loc) : null;
        var uid = Value("UID") ?? Guid.NewGuid().ToString("N");
        var meeting = MeetingLink.Find(Value("URL"), location, Value("DESCRIPTION") is { } desc ? Unescape(desc) : null,
                                       Value("X-GOOGLE-CONFERENCE"), Value("X-MICROSOFT-SKYPETEAMSMEETINGURL"));

        var excluded = new HashSet<DateTime>();
        if (props.TryGetValue("EXDATE", out var exdates))
        {
            foreach (var (p, v) in exdates)
                foreach (var part in v.Split(','))
                    if (ParseTime(p, part) is { } ex) excluded.Add(ex.Time);
        }

        IEnumerable<DateTime> starts = Value("RRULE") is { } rule
            ? Occurrences(start.Time, rule, windowStart - duration, windowEnd)
            : new[] { start.Time };

        foreach (var s in starts)
        {
            if (excluded.Contains(s)) continue;
            var e = s + duration;
            if (e <= windowStart && !(duration == TimeSpan.Zero && s >= windowStart)) continue;
            if (s >= windowEnd) continue;
            yield return new CalendarEvent
            {
                Id = $"{idPrefix}{uid}@{s:yyyyMMddTHHmm}",
                Title = title,
                Start = s,
                End = e,
                IsAllDay = start.AllDay,
                Location = location,
                Color = color,
                MeetingUrl = meeting,
            };
        }
    }

    /// <summary>Local start times of a repeating event, within the window. Supports FREQ, INTERVAL, COUNT, UNTIL and BYDAY.</summary>
    internal static IEnumerable<DateTime> Occurrences(DateTime first, string rule, DateTime windowStart, DateTime windowEnd)
    {
        var parts = rule.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                        .ToDictionary(p => p[0].ToUpperInvariant(), p => p[1].ToUpperInvariant());
        var freq = parts.GetValueOrDefault("FREQ", "");
        var interval = int.TryParse(parts.GetValueOrDefault("INTERVAL"), out var i) && i > 0 ? i : 1;
        int? count = int.TryParse(parts.GetValueOrDefault("COUNT"), out var c) ? c : null;
        DateTime? until = parts.TryGetValue("UNTIL", out var u) && ParseTime("", u) is { } untilTime ? untilTime.Time : null;
        var byDay = parts.TryGetValue("BYDAY", out var days)
            ? days.Split(',').Select(DayOfWeekFrom).Where(d => d is not null).Select(d => d!.Value).ToHashSet()
            : new HashSet<DayOfWeek>();

        var produced = 0;
        // Safety limit: a daily rule over a few years is well under this.
        for (var step = 0; step < 5000; step++)
        {
            IEnumerable<DateTime> candidates;
            switch (freq)
            {
                case "DAILY":
                    candidates = new[] { first.AddDays((double)step * interval) };
                    break;
                case "WEEKLY":
                    var weekStart = first.AddDays(7.0 * step * interval);
                    candidates = byDay.Count == 0
                        ? new[] { weekStart }
                        : Enumerable.Range(0, 7).Select(offset => weekStart.AddDays(offset - (int)first.DayOfWeek + (int)DayOfWeek.Sunday))
                                    .Where(d => byDay.Contains(d.DayOfWeek) && d >= first);
                    break;
                case "MONTHLY":
                    candidates = new[] { first.AddMonths(step * interval) };
                    break;
                case "YEARLY":
                    candidates = new[] { first.AddYears(step * interval) };
                    break;
                default:
                    candidates = step == 0 ? new[] { first } : Array.Empty<DateTime>();
                    break;
            }
            var any = false;
            foreach (var candidate in candidates.OrderBy(d => d))
            {
                any = true;
                if (until is { } limit && candidate > limit) yield break;
                if (count is { } max && produced >= max) yield break;
                produced++;
                if (candidate >= windowEnd) yield break;
                if (candidate >= windowStart) yield return candidate;
            }
            if (!any && freq is not ("WEEKLY")) yield break;
        }
    }

    private static DayOfWeek? DayOfWeekFrom(string code)
    {
        var day = code.Length >= 2 ? code[^2..] : code;
        return day switch
        {
            "SU" => DayOfWeek.Sunday, "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday,
            "TH" => DayOfWeek.Thursday, "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday, _ => null,
        };
    }

    /// <summary>Parses a DATE or DATE-TIME value to local time. Floating times are taken as local.</summary>
    internal static (DateTime Time, bool AllDay)? ParseTime(string parameters, string value)
    {
        value = value.Trim();
        var isDate = parameters.Contains("VALUE=DATE", StringComparison.OrdinalIgnoreCase)
                     && !parameters.Contains("VALUE=DATE-TIME", StringComparison.OrdinalIgnoreCase)
                     || (value.Length == 8 && !value.Contains('T'));
        if (isDate)
        {
            return DateTime.TryParseExact(value[..Math.Min(8, value.Length)], "yyyyMMdd", CultureInfo.InvariantCulture,
                                          DateTimeStyles.None, out var day)
                ? (day, true) : null;
        }
        var utc = value.EndsWith('Z');
        var text = value.TrimEnd('Z');
        if (!DateTime.TryParseExact(text, new[] { "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm" }, CultureInfo.InvariantCulture,
                                    DateTimeStyles.None, out var time)) return null;
        if (utc) return (DateTime.SpecifyKind(time, DateTimeKind.Utc).ToLocalTime(), false);

        var tzid = parameters.Split(';').Select(p => p.Split('=', 2))
                             .FirstOrDefault(p => p.Length == 2 && p[0].Equals("TZID", StringComparison.OrdinalIgnoreCase))?[1]
                             .Trim('"');
        if (tzid is not null && FindZone(tzid) is { } zone)
        {
            var offset = zone.GetUtcOffset(time);
            return (new DateTimeOffset(time, offset).LocalDateTime, false);
        }
        return (time, false);
    }

    private static TimeZoneInfo? FindZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception) { }
        // Outlook sometimes writes names like "(UTC+01:00) Amsterdam, Berlin…": match the display name.
        return TimeZoneInfo.GetSystemTimeZones().FirstOrDefault(z => z.DisplayName == id || z.StandardName == id);
    }

    /// <summary>"PT1H30M", "P1D", "-PT15M".</summary>
    internal static TimeSpan? ParseDuration(string text)
    {
        try
        {
            var negative = text.StartsWith('-');
            var span = System.Xml.XmlConvert.ToTimeSpan(text.TrimStart('+', '-'));
            return negative ? -span : span;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
