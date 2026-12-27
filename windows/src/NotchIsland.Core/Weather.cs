using System.Globalization;
using System.Text.Json;

namespace NotchIsland.Core;

public sealed record WeatherLocation(string Name, string? Detail, double Latitude, double Longitude)
{
    public string Label => Detail is null ? Name : $"{Name}, {Detail}";
}

public sealed record WeatherDay(DateTime Date, int Code, double High, double Low, int? PrecipitationChance);

public sealed record WeatherSnapshot(
    string LocationName, TemperatureUnit Unit, double Temperature, double FeelsLike, int Code, bool IsDay,
    int Humidity, double WindSpeed, IReadOnlyList<WeatherDay> Days);

/// <summary>WMO weather interpretation codes, as returned by Open-Meteo.</summary>
public static class WeatherCode
{
    /// <summary>A colour emoji for the condition (shown with Segoe UI Emoji).</summary>
    public static string Emoji(int code, bool isDay = true) => code switch
    {
        0 => isDay ? "☀️" : "🌙",
        1 or 2 => isDay ? "⛅" : "☁️",
        3 => "☁️",
        45 or 48 => "🌫️",
        >= 51 and <= 57 => "🌦️",
        65 or 82 => "🌧️",
        (>= 61 and <= 67) or 80 or 81 => "🌧️",
        (>= 71 and <= 77) or 85 or 86 => "🌨️",
        >= 95 and <= 99 => "⛈️",
        _ => "☁️",
    };

    public static string Description(int code) => code switch
    {
        0 => "Clear",
        1 => "Mostly clear",
        2 => "Partly cloudy",
        3 => "Overcast",
        45 or 48 => "Fog",
        >= 51 and <= 55 => "Drizzle",
        56 or 57 => "Freezing drizzle",
        61 or 63 => "Rain",
        65 => "Heavy rain",
        66 or 67 => "Freezing rain",
        (>= 71 and <= 75) or 77 => "Snow",
        >= 80 and <= 82 => "Showers",
        85 or 86 => "Snow showers",
        95 => "Thunderstorm",
        96 or 99 => "Thunderstorm with hail",
        _ => "Unknown",
    };
}

public static class Temperature
{
    /// <summary>"21°"</summary>
    public static string Format(double value) => $"{(int)Math.Round(value, MidpointRounding.AwayFromZero)}°";
}

/// <summary>Open-Meteo: free weather API, no key needed. https://open-meteo.com</summary>
public static class OpenMeteo
{
    public static Uri ForecastUrl(double latitude, double longitude, TemperatureUnit unit)
    {
        string F(double v) => v.ToString("0.0000", CultureInfo.InvariantCulture);
        return new Uri("https://api.open-meteo.com/v1/forecast"
            + $"?latitude={F(latitude)}&longitude={F(longitude)}"
            + "&current=temperature_2m,apparent_temperature,weather_code,is_day,wind_speed_10m,relative_humidity_2m"
            + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max"
            + "&forecast_days=5&timezone=auto"
            + $"&temperature_unit={unit.ApiValue()}&wind_speed_unit={unit.WindUnit()}");
    }

    public static Uri GeocodingUrl(string query) =>
        new("https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString(query) + "&count=8&language=en&format=json");

    public static WeatherSnapshot Snapshot(string json, string locationName, TemperatureUnit unit)
    {
        using var doc = JsonDocument.Parse(json);
        var current = doc.RootElement.GetProperty("current");
        var daily = doc.RootElement.GetProperty("daily");

        var times = daily.GetProperty("time").EnumerateArray().Select(t => t.GetString()).ToList();
        var codes = daily.GetProperty("weather_code").EnumerateArray().Select(c => c.GetInt32()).ToList();
        var highs = daily.GetProperty("temperature_2m_max").EnumerateArray().Select(c => c.GetDouble()).ToList();
        var lows = daily.GetProperty("temperature_2m_min").EnumerateArray().Select(c => c.GetDouble()).ToList();
        var chances = daily.TryGetProperty("precipitation_probability_max", out var p) && p.ValueKind == JsonValueKind.Array
            ? p.EnumerateArray().Select(c => c.ValueKind == JsonValueKind.Number ? (double?)c.GetDouble() : null).ToList()
            : new List<double?>();

        var days = new List<WeatherDay>();
        for (var i = 0; i < times.Count; i++)
        {
            if (i >= codes.Count || i >= highs.Count || i >= lows.Count) break;
            if (!DateTime.TryParseExact(times[i], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            var chance = i < chances.Count && chances[i] is { } c ? (int?)Math.Round(c) : null;
            days.Add(new WeatherDay(date, codes[i], highs[i], lows[i], chance));
        }

        return new WeatherSnapshot(
            locationName, unit,
            current.GetProperty("temperature_2m").GetDouble(),
            current.GetProperty("apparent_temperature").GetDouble(),
            current.GetProperty("weather_code").GetInt32(),
            current.GetProperty("is_day").GetInt32() != 0,
            (int)Math.Round(current.GetProperty("relative_humidity_2m").GetDouble()),
            current.GetProperty("wind_speed_10m").GetDouble(),
            days);
    }

    public static List<WeatherLocation> Locations(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var result = new List<WeatherLocation>();
        if (!doc.RootElement.TryGetProperty("results", out var results)) return result;
        foreach (var r in results.EnumerateArray())
        {
            string? Str(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var detail = string.Join(", ", new[] { Str("admin1"), Str("country") }.Where(s => !string.IsNullOrEmpty(s)));
            result.Add(new WeatherLocation(Str("name") ?? "?", detail.Length == 0 ? null : detail,
                                           r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble()));
        }
        return result;
    }
}
