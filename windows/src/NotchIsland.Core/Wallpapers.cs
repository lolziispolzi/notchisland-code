using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace NotchIsland.Core;

public enum WallpaperCategory { Mine, Art, Places, Graphic }

public static class WallpaperCategoryInfo
{
    public static string Title(this WallpaperCategory category) => category switch
    {
        WallpaperCategory.Mine => "Your wallpapers",
        WallpaperCategory.Art => "Wall art",
        WallpaperCategory.Places => "Places",
        _ => "Graphic designs",
    };
}

/// <summary>One entry of the built-in library (Packaging/Wallpapers/catalog.json) or a user's own wallpaper.</summary>
public sealed record WallpaperItem
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    /// <summary>"light" or "dark".</summary>
    [JsonPropertyName("theme")] public string Theme { get; init; } = "light";
    [JsonPropertyName("category")] public string? Category { get; init; }
    /// <summary>Path relative to the library folder.</summary>
    [JsonPropertyName("file")] public string File { get; init; } = "";
    [JsonPropertyName("thumb")] public string? Thumb { get; init; }
    [JsonPropertyName("credit")] public string? Credit { get; init; }
    [JsonPropertyName("source")] public string? Source { get; init; }
    /// <summary>True for wallpapers the user imported or designed with Claude.</summary>
    [JsonPropertyName("custom")] public bool Custom { get; init; }
    [JsonPropertyName("generated")] public bool Generated { get; init; }

    [JsonIgnore]
    public WallpaperCategory Kind => Custom ? WallpaperCategory.Mine : Category switch
    {
        "art" => WallpaperCategory.Art,
        "places" => WallpaperCategory.Places,
        _ => WallpaperCategory.Graphic,
    };
}

public static class WallpaperCatalog
{
    public static List<WallpaperItem> Parse(string json) =>
        JsonSerializer.Deserialize<List<WallpaperItem>>(json) ?? new();

    public static string Serialize(IEnumerable<WallpaperItem> items) =>
        JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Items of one theme grouped by category: yours first, then art, places and graphics.</summary>
    public static List<(WallpaperCategory Category, List<WallpaperItem> Items)> Sections(IEnumerable<WallpaperItem> items, string theme) =>
        items.Where(i => i.Custom || i.Theme == theme)
             .GroupBy(i => i.Kind)
             .OrderBy(g => g.Key)
             .Select(g => (g.Key, g.ToList()))
             .ToList();
}

/// <summary>A wallpaper design: Claude picks the style and colors, the app paints it.</summary>
public sealed record WallpaperRecipe
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    /// <summary>"light" or "dark".</summary>
    [JsonPropertyName("theme")] public string Theme { get; init; } = "light";
    /// <summary>"mesh", "waves", "ribbons", "hills" or "arcs".</summary>
    [JsonPropertyName("style")] public string Style { get; init; } = "mesh";
    /// <summary>Two hex colors: top, then bottom.</summary>
    [JsonPropertyName("background")] public List<string> Background { get; init; } = new();
    /// <summary>Three to five hex colors, back to front.</summary>
    [JsonPropertyName("colors")] public List<string> Colors { get; init; } = new();
    [JsonPropertyName("description")] public string Description { get; init; } = "";
}

public sealed class WallpaperDesignerException(string message) : Exception(message);

/// <summary>
/// Asks Claude to design a wallpaper from a description, over the Messages API with
/// structured outputs, so the reply always matches the recipe schema. Same request as the Mac app.
/// </summary>
public static class WallpaperDesigner
{
    public static readonly Uri Endpoint = new("https://api.anthropic.com/v1/messages");
    public const string Model = "claude-opus-5-5";
    public const string ApiVersion = "2026-10-21";
    /// <summary>Lets the API retry on another model if a safety check declines the request.</summary>
    public const string FallbackBeta = "server-side-fallback-2026-07-01";
    public static readonly string[] Styles = { "mesh", "waves", "ribbons", "hills", "arcs" };

    public const string SystemPrompt = """
        You design desktop wallpapers for a computer. The app paints your design in one of five styles:
        - mesh: large, soft, blended color glows over the background
        - waves: stacked wavy bands from the middle of the screen down
        - ribbons: two or three smooth glowing ribbons across the screen
        - hills: layered hill silhouettes in the lower half, like a calm landscape
        - arcs: concentric rings spreading from a corner
        Pick the style and colors that best fit the request. Colors are #RRGGBB.
        background: exactly two colors, top then bottom. colors: three to five colors, from back to front.
        Light wallpapers keep the background light and soft. Dark wallpapers keep it deep but not pure black,
        so icons and window shadows stay readable. Favor harmonious, calm palettes over loud ones.
        name: two or three words. description: one short sentence about the mood.
        """;

    public static JsonObject RequestBody(string prompt) => new()
    {
        ["model"] = Model,
        ["max_tokens"] = 16000,
        ["system"] = SystemPrompt,
        ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = prompt }),
        ["output_config"] = new JsonObject
        {
            ["effort"] = "low",
            ["format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["schema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["name"] = new JsonObject { ["type"] = "string" },
                        ["theme"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("light", "dark") },
                        ["style"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(Styles.Select(s => (JsonNode?)s).ToArray()) },
                        ["background"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
                        ["colors"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
                        ["description"] = new JsonObject { ["type"] = "string" },
                    },
                    ["required"] = new JsonArray("name", "theme", "style", "background", "colors", "description"),
                    ["additionalProperties"] = false,
                },
            },
        },
        ["fallbacks"] = "default",
    };

    public static async Task<WallpaperRecipe> DesignAsync(HttpClient http, string prompt, string apiKey, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new WallpaperDesignerException("Add your Anthropic API key first.");
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new StringContent(RequestBody(prompt).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", ApiVersion);
        request.Headers.Add("anthropic-beta", FallbackBeta);
        using var response = await http.SendAsync(request, token);
        var body = await response.Content.ReadAsStringAsync(token);
        if (!response.IsSuccessStatusCode)
        {
            string message;
            try { message = JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>() ?? "Unknown error"; }
            catch (JsonException) { message = "Unknown error"; }
            throw new WallpaperDesignerException($"The Claude API returned {(int)response.StatusCode}: {message}");
        }
        return ParseResponse(body);
    }

    /// <summary>Reads the recipe from a Messages API response.</summary>
    public static WallpaperRecipe ParseResponse(string body)
    {
        JsonNode? json;
        try { json = JsonNode.Parse(body); }
        catch (JsonException) { throw new WallpaperDesignerException("Claude's reply couldn't be read. Try again."); }
        if (json?["stop_reason"]?.GetValue<string>() == "refusal")
            throw new WallpaperDesignerException("Claude declined to design that one. Try describing it differently.");
        // Thinking blocks may come first; the recipe is in the text block.
        var text = json?["content"]?.AsArray()
            .FirstOrDefault(b => b?["type"]?.GetValue<string>() == "text")?["text"]?.GetValue<string>();
        WallpaperRecipe? recipe = null;
        try { recipe = text is null ? null : JsonSerializer.Deserialize<WallpaperRecipe>(text); }
        catch (JsonException) { }
        if (recipe is null) throw new WallpaperDesignerException("Claude's reply couldn't be read. Try again.");
        return Sanitized(recipe);
    }

    /// <summary>Repairs anything the painter can't use: unknown style, bad hex, wrong color counts.</summary>
    public static WallpaperRecipe Sanitized(WallpaperRecipe recipe)
    {
        var dark = recipe.Theme == "dark";
        var background = recipe.Background.Where(h => HexColor.Parse(h) is not null).ToList();
        if (background.Count == 0) background = dark ? new() { "#141a33", "#1f2547" } : new() { "#f6f2ff", "#eef4ff" };
        if (background.Count == 1) background.Add(background[0]);
        var colors = recipe.Colors.Where(h => HexColor.Parse(h) is not null).ToList();
        if (colors.Count < 2) colors.AddRange(dark ? new[] { "#3b4ba8", "#7a4fd8" } : new[] { "#c8d8ff", "#e6c8ff" });
        return recipe with
        {
            Theme = dark ? "dark" : "light",
            Style = Styles.Contains(recipe.Style) ? recipe.Style : "mesh",
            Background = background.Take(2).ToList(),
            Colors = colors.Take(6).ToList(),
            Name = string.IsNullOrWhiteSpace(recipe.Name) ? "My Wallpaper" : recipe.Name,
        };
    }
}

public static class HexColor
{
    /// <summary>"#RRGGBB" (or without "#") to RGB bytes.</summary>
    public static (byte R, byte G, byte B)? Parse(string hex)
    {
        var text = hex.Trim().TrimStart('#');
        if (text.Length != 6 || !uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)) return null;
        return ((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    public static (byte R, byte G, byte B) Mix(string a, string b, double t)
    {
        var x = Parse(a) ?? (128, 128, 128);
        var y = Parse(b) ?? (128, 128, 128);
        byte Lerp(byte p, byte q) => (byte)Math.Round(p + (q - p) * t);
        return (Lerp(x.R, y.R), Lerp(x.G, y.G), Lerp(x.B, y.B));
    }
}

/// <summary>Deterministic random numbers, so a recipe always paints the same picture.</summary>
public struct SeededRandom
{
    private ulong _state;

    public SeededRandom(ulong seed) => _state = seed | 1;

    public double Next(double low, double high)
    {
        unchecked { _state = _state * 6_364_136_223_846_793_005UL + 1_442_695_040_888_963_407UL; }
        var unit = (_state >> 11) / (double)(1UL << 53);
        return low + (high - low) * unit;
    }

    /// <summary>FNV-1a: stable across launches, unlike GetHashCode.</summary>
    public static ulong StableHash(string text)
    {
        var hash = 0xcbf29ce484222325UL;
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            hash ^= b;
            unchecked { hash *= 0x100000001b3UL; }
        }
        return hash;
    }
}
