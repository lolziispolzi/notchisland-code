using System.Text.Json;

namespace NotchIsland.Core;

/// <summary>A release on the public downloads page.</summary>
public sealed record AvailableUpdate(string Version, string Notes, IReadOnlyDictionary<string, string> Assets, string PageUrl);

/// <summary>
/// Finds newer versions on the public downloads repository, the same place people download
/// NotchIsland from. Uses GitHub's public API: no account or key.
/// </summary>
public static class Updates
{
    public const string Repository = "lolziispolzi/notchisland-releases";
    public const string LatestUrl = $"https://api.github.com/repos/{Repository}/releases/latest";

    /// <summary>Reads GitHub's "latest release" reply. Null if it can't be read.</summary>
    public static AvailableUpdate? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean()) return null;
            if (root.TryGetProperty("prerelease", out var pre) && pre.GetBoolean()) return null;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            var assets = new Dictionary<string, string>();
            if (root.TryGetProperty("assets", out var list))
            {
                foreach (var asset in list.EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString();
                    var url = asset.GetProperty("browser_download_url").GetString();
                    if (name is not null && url is not null) assets[name] = url;
                }
            }
            var notes = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
            var page = root.TryGetProperty("html_url", out var html) ? html.GetString() ?? "" : "";
            return new AvailableUpdate(tag.TrimStart('v', 'V'), notes, assets, page);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>"1.0.10" is newer than "1.0.9". Anything that isn't a version is never newer.</summary>
    public static bool IsNewer(string candidate, string current)
    {
        var a = Numbers(candidate);
        var b = Numbers(current);
        if (a is null || b is null) return false;
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    private static int[]? Numbers(string version)
    {
        var core = version.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        var parts = core.Split('.');
        var result = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out result[i])) return null;
        }
        return result.Length == 0 ? null : result;
    }

    /// <summary>The Windows download for this PC: "x64", "arm64" or "x86".</summary>
    public static string? WindowsAsset(AvailableUpdate update, string architecture) =>
        update.Assets.Keys.FirstOrDefault(n => n.Equals($"NotchIsland-Windows-{update.Version}-win-{architecture}.zip", StringComparison.OrdinalIgnoreCase));

    /// <summary>Checks at most this often.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);
}
