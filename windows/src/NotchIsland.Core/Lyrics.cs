using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NotchIsland.Core;

public sealed record LyricLine(int Id, double Time, string Text);

public sealed record Lyrics(IReadOnlyList<LyricLine> Synced, IReadOnlyList<string> Plain, bool Instrumental)
{
    public bool IsSynced => Synced.Count > 0;
}

/// <summary>The song playing now, as the media service reports it.</summary>
public sealed record Track(string Title, string Artist, string Album, double Duration)
{
    public string Key => $"{Title}|{Artist}|{Album}";
}

/// <summary>Parser for LRC, the common synced-lyrics format: "[01:23.45] line of text".</summary>
public static partial class Lrc
{
    [GeneratedRegex(@"\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]")]
    private static partial Regex TimeTag();

    public static List<LyricLine> Parse(string text)
    {
        var offset = 0.0;
        var entries = new List<(double Time, string Text)>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("[offset:", StringComparison.OrdinalIgnoreCase))
            {
                var digits = line[8..].TrimEnd(']').Trim();
                offset = double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) ? ms / 1000 : 0;
                continue;
            }
            var matches = TimeTag().Matches(line);
            if (matches.Count == 0) continue;
            var last = matches[^1];
            var lyric = line[(last.Index + last.Length)..].Trim();
            foreach (Match match in matches)
            {
                if (double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes)
                    && double.TryParse(match.Groups[2].Value.Replace(':', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
                {
                    entries.Add((minutes * 60 + seconds, lyric));
                }
            }
        }
        // A positive LRC offset means the lyrics should appear earlier. OrderBy is stable.
        return entries
            .OrderBy(e => e.Time)
            .Select((e, i) => new LyricLine(i, Math.Max(0, e.Time - offset), e.Text))
            .ToList();
    }

    /// <summary>Index of the line being sung at <paramref name="time"/>, or null before the first line.</summary>
    public static int? Index(double time, IReadOnlyList<LyricLine> lines)
    {
        if (lines.Count == 0 || time < lines[0].Time) return null;
        int low = 0, high = lines.Count - 1;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (lines[mid].Time <= time) low = mid; else high = mid - 1;
        }
        return low;
    }
}

/// <summary>LRCLIB: free, open lyrics database with synced lyrics. No key needed. https://lrclib.net</summary>
public static partial class LrcLib
{
    public sealed record Record(int? Id, string? TrackName, string? ArtistName, string? AlbumName, double? Duration,
                                bool? Instrumental, string? PlainLyrics, string? SyncedLyrics);

    /// <summary>LRCLIB asks clients to identify themselves.</summary>
    public const string UserAgent = "NotchIsland/0.1 (open-source notch app for Windows)";
    private const string Base = "https://lrclib.net/api/";

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static Uri GetUrl(Track track)
    {
        var query = new List<string> { Q("track_name", track.Title), Q("artist_name", track.Artist) };
        if (track.Album.Length > 0) query.Add(Q("album_name", track.Album));
        if (track.Duration > 0) query.Add(Q("duration", ((int)Math.Round(track.Duration)).ToString(CultureInfo.InvariantCulture)));
        return new Uri(Base + "get?" + string.Join("&", query));
    }

    public static Uri SearchUrl(string title, string artist) =>
        new(Base + "search?" + Q("track_name", title) + "&" + Q("artist_name", artist));

    private static string Q(string name, string value) => name + "=" + Uri.EscapeDataString(value);

    [GeneratedRegex(@"\s*[\(\[](feat\.?|ft\.?|with|remaster|live|radio edit)[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Extras();

    /// <summary>"Song - Remastered 2011" and "Song (feat. X)" become "Song", for a looser search.</summary>
    public static string CleanTitle(string title)
    {
        var dash = title.IndexOf(" - ", StringComparison.Ordinal);
        var result = dash >= 0 ? title[..dash] : title;
        return Extras().Replace(result, "").Trim();
    }

    /// <summary>"Artist A, Artist B" becomes "Artist A".</summary>
    public static string PrimaryArtist(string artist)
    {
        var result = artist;
        foreach (var separator in new[] { ", ", " & ", " feat. ", " x " })
        {
            var index = result.IndexOf(separator, StringComparison.Ordinal);
            if (index >= 0) result = result[..index];
        }
        return result.Trim();
    }

    public static Lyrics? FromRecord(Record record)
    {
        var synced = Lrc.Parse(record.SyncedLyrics ?? "");
        var plain = (record.PlainLyrics ?? "").Split('\n').Select(l => l.Trim()).ToList();
        var hasPlain = plain.Any(l => l.Length > 0);
        var instrumental = record.Instrumental ?? false;
        if (synced.Count == 0 && !hasPlain && !instrumental) return null;
        return new Lyrics(synced, hasPlain ? plain : new List<string>(), instrumental);
    }

    /// <summary>Prefers synced lyrics whose duration matches the song.</summary>
    public static Record? Best(IReadOnlyList<Record> records, double duration)
    {
        bool Matches(Record r, double within) => duration <= 0 || r.Duration is null || Math.Abs(r.Duration.Value - duration) <= within;
        var synced = records.Where(r => !string.IsNullOrEmpty(r.SyncedLyrics)).ToList();
        return synced.FirstOrDefault(r => Matches(r, 3))
            ?? synced.FirstOrDefault(r => Matches(r, 10))
            ?? records.FirstOrDefault(r => !string.IsNullOrEmpty(r.PlainLyrics) && Matches(r, 10));
    }

    public static Record? ParseRecord(string json) => JsonSerializer.Deserialize<Record>(json, Options);
    public static List<Record> ParseRecords(string json) => JsonSerializer.Deserialize<List<Record>>(json, Options) ?? new();

    public enum Outcome { Found, NotFound, Failed }

    /// <summary>Looks the song up exactly, then with a looser search.</summary>
    public static async Task<(Outcome Outcome, Lyrics? Lyrics)> FetchAsync(HttpClient http, Track track, CancellationToken token = default)
    {
        try
        {
            var exact = await GetAsync(http, GetUrl(track), token);
            if (exact is not null && ParseRecord(exact) is { } record && FromRecord(record) is { } found)
                return (Outcome.Found, found);
            var search = await GetAsync(http, SearchUrl(CleanTitle(track.Title), PrimaryArtist(track.Artist)), token);
            var records = search is null ? new List<Record>() : ParseRecords(search);
            if (Best(records, track.Duration) is { } best && FromRecord(best) is { } lyrics)
                return (Outcome.Found, lyrics);
            return (Outcome.NotFound, null);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            return (Outcome.Failed, null);
        }
    }

    /// <summary>Returns null for 404 (no lyrics), throws for other failures.</summary>
    private static async Task<string?> GetAsync(HttpClient http, Uri url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        using var response = await http.SendAsync(request, token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(token);
    }
}
