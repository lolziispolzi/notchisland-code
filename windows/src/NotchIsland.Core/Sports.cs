using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NotchIsland.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SportsLeague
{
    Nfl, Nba, Wnba, Mlb, Nhl,
    Mls, PremierLeague, LaLiga, Bundesliga, SerieA, Ligue1, ChampionsLeague,
    Championship, Eredivisie, PrimeiraLiga, ScottishPremiership, SaudiProLeague, LigaMX, Brasileirao,
    CollegeFootball, CollegeBasketball,
}

public static class SportsLeagueInfo
{
    public static string Title(this SportsLeague league) => league switch
    {
        SportsLeague.Nfl => "NFL",
        SportsLeague.Nba => "NBA",
        SportsLeague.Wnba => "WNBA",
        SportsLeague.Mlb => "MLB",
        SportsLeague.Nhl => "NHL",
        SportsLeague.Mls => "MLS",
        SportsLeague.PremierLeague => "Premier League",
        SportsLeague.LaLiga => "La Liga",
        SportsLeague.Bundesliga => "Bundesliga",
        SportsLeague.SerieA => "Serie A",
        SportsLeague.Ligue1 => "Ligue 1",
        SportsLeague.ChampionsLeague => "Champions League",
        SportsLeague.Championship => "EFL Championship",
        SportsLeague.Eredivisie => "Eredivisie",
        SportsLeague.PrimeiraLiga => "Primeira Liga",
        SportsLeague.ScottishPremiership => "Scottish Premiership",
        SportsLeague.SaudiProLeague => "Saudi Pro League",
        SportsLeague.LigaMX => "Liga MX",
        SportsLeague.Brasileirao => "Brasileirão",
        SportsLeague.CollegeFootball => "College Football",
        _ => "College Basketball",
    };

    public static string SportName(this SportsLeague league) => league switch
    {
        SportsLeague.Nfl or SportsLeague.CollegeFootball => "Football",
        SportsLeague.Nba or SportsLeague.Wnba or SportsLeague.CollegeBasketball => "Basketball",
        SportsLeague.Mlb => "Baseball",
        SportsLeague.Nhl => "Hockey",
        _ => "Soccer",
    };

    /// <summary>ESPN path: "{sport}/{league}".</summary>
    public static string Path(this SportsLeague league) => league switch
    {
        SportsLeague.Nfl => "football/nfl",
        SportsLeague.Nba => "basketball/nba",
        SportsLeague.Wnba => "basketball/wnba",
        SportsLeague.Mlb => "baseball/mlb",
        SportsLeague.Nhl => "hockey/nhl",
        SportsLeague.Mls => "soccer/usa.1",
        SportsLeague.PremierLeague => "soccer/eng.1",
        SportsLeague.LaLiga => "soccer/esp.1",
        SportsLeague.Bundesliga => "soccer/ger.1",
        SportsLeague.SerieA => "soccer/ita.1",
        SportsLeague.Ligue1 => "soccer/fra.1",
        SportsLeague.ChampionsLeague => "soccer/uefa.champions",
        SportsLeague.Championship => "soccer/eng.2",
        SportsLeague.Eredivisie => "soccer/ned.1",
        SportsLeague.PrimeiraLiga => "soccer/por.1",
        SportsLeague.ScottishPremiership => "soccer/sco.1",
        SportsLeague.SaudiProLeague => "soccer/ksa.1",
        SportsLeague.LigaMX => "soccer/mex.1",
        SportsLeague.Brasileirao => "soccer/bra.1",
        SportsLeague.CollegeFootball => "football/college-football",
        _ => "basketball/mens-college-basketball",
    };

    public static bool IsSoccer(this SportsLeague league) => league.Path().StartsWith("soccer/", StringComparison.Ordinal);

    public static string Emoji(this SportsLeague league) => league.SportName() switch
    {
        "Football" => "🏈",
        "Basketball" => "🏀",
        "Baseball" => "⚾",
        "Hockey" => "🏒",
        _ => "⚽",
    };
}

public sealed record SavedTeam
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Abbreviation { get; init; } = "";
    public string? LogoUrl { get; init; }
    /// <summary>The league the team was found in.</summary>
    public SportsLeague? League { get; init; }

    [JsonIgnore] public string ShortLabel => string.IsNullOrEmpty(Abbreviation) ? Name : Abbreviation;
    /// <summary>Unique across leagues: the same number can mean different teams in different sports.</summary>
    [JsonIgnore] public string SearchKey => $"{League}/{Id}";
    [JsonIgnore] public string LeagueTitle => League?.Title() ?? "";
}

public sealed record TeamSide(SavedTeam Team, string? Score, bool IsHome);

public enum GameState { Pre, Live, Post }

public sealed record Game
{
    public required string Id { get; init; }
    public required DateTimeOffset Date { get; init; }
    public required GameState State { get; init; }
    /// <summary>ESPN's short status, e.g. "Final", "Q3 5:12", "7:30 PM ET".</summary>
    public string Detail { get; init; } = "";
    public required TeamSide Home { get; init; }
    public required TeamSide Away { get; init; }
    /// <summary>Competition name, e.g. "Premier League". Null when ESPN doesn't say.</summary>
    public string? Competition { get; init; }

    public TeamSide? Side(string teamId) => Home.Team.Id == teamId ? Home : Away.Team.Id == teamId ? Away : null;
    public TeamSide? Opponent(string teamId) => Home.Team.Id == teamId ? Away : Away.Team.Id == teamId ? Home : null;

    /// <summary>"W", "L" or "D" for a finished game, from the given team's point of view.</summary>
    public string? Result(string teamId)
    {
        if (State != GameState.Post) return null;
        if (!double.TryParse(Side(teamId)?.Score, NumberStyles.Float, CultureInfo.InvariantCulture, out var mine)) return null;
        if (!double.TryParse(Opponent(teamId)?.Score, NumberStyles.Float, CultureInfo.InvariantCulture, out var theirs)) return null;
        return mine > theirs ? "W" : mine < theirs ? "L" : "D";
    }
}

public sealed record SportsSnapshot(Game? Featured, IReadOnlyList<Game> Upcoming, IReadOnlyList<Game> Recent)
{
    public static SportsSnapshot Make(IEnumerable<Game> games, DateTimeOffset now)
    {
        var sorted = games.OrderBy(g => g.Date).ToList();
        var featured = PickFeatured(sorted, now);
        var upcoming = sorted.Where(g => g.State == GameState.Pre && g.Date > now && g.Id != featured?.Id).Take(3).ToList();
        var recent = sorted.Where(g => g.State == GameState.Post && g.Id != featured?.Id).Reverse().Take(3).ToList();
        return new SportsSnapshot(featured, upcoming, recent);
    }

    /// <summary>The game to show big: live, else a result from the last 12 hours, else the next game.</summary>
    public static Game? PickFeatured(IReadOnlyList<Game> sorted, DateTimeOffset now)
    {
        var live = sorted.FirstOrDefault(g => g.State == GameState.Live);
        if (live is not null) return live;
        var recent = sorted.LastOrDefault(g => g.State == GameState.Post && (now - g.Date).TotalHours < 12);
        if (recent is not null) return recent;
        var next = sorted.FirstOrDefault(g => g.State == GameState.Pre && g.Date > now.AddHours(-3));
        if (next is not null) return next;
        return sorted.LastOrDefault(g => g.State == GameState.Post);
    }
}

/// <summary>ESPN's public site API. Unofficial and undocumented, but needs no key.</summary>
public static class Espn
{
    public const string Base = "https://site.api.espn.com/apis/site/v2/sports/";

    public static Uri TeamsUrl(SportsLeague league) => new(Base + league.Path() + "/teams?limit=1000");

    /// <summary>
    /// Every schedule a team's games can be in. Soccer clubs play in several competitions;
    /// ESPN's "all" endpoint lists them for one club: results by default, fixtures with
    /// fixture=true. Other sports have one league plus the playoffs (season type 3).
    /// </summary>
    public static IReadOnlyList<Uri> ScheduleUrls(SportsLeague league, string teamId)
    {
        if (league.IsSoccer())
        {
            var all = Base + $"soccer/all/teams/{teamId}/schedule";
            return new[] { new Uri(all), new Uri(all + "?fixture=true") };
        }
        var path = Base + league.Path() + $"/teams/{teamId}/schedule";
        return new[] { new Uri(path), new Uri(path + "?seasontype=3") };
    }

    public static List<SavedTeam> Teams(string json, SportsLeague? league = null)
    {
        using var doc = JsonDocument.Parse(json);
        var result = new List<SavedTeam>();
        if (doc.RootElement.TryGetProperty("sports", out var sports) && sports.GetArrayLength() > 0
            && sports[0].TryGetProperty("leagues", out var leagues) && leagues.GetArrayLength() > 0
            && leagues[0].TryGetProperty("teams", out var teams))
        {
            foreach (var wrapper in teams.EnumerateArray())
            {
                if (wrapper.TryGetProperty("team", out var team) && ParseTeam(team) is { } saved)
                {
                    result.Add(saved with { League = league });
                }
            }
        }
        return result.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Teams whose name or abbreviation matches the query, best matches first.</summary>
    public static List<SavedTeam> Search(string query, IEnumerable<SavedTeam> teams, int limit = 25)
    {
        var needle = query.Trim().ToLowerInvariant();
        if (needle.Length == 0) return new List<SavedTeam>();
        int? Rank(SavedTeam team)
        {
            var name = team.Name.ToLowerInvariant();
            if (team.Abbreviation.ToLowerInvariant() == needle || name == needle) return 0;
            if (name.StartsWith(needle, StringComparison.Ordinal)) return 1;
            if (name.Split(' ').Any(word => word.StartsWith(needle, StringComparison.Ordinal))) return 2;
            if (name.Contains(needle, StringComparison.Ordinal)) return 3;
            return null;
        }
        return teams
            .Select(team => (team, rank: Rank(team)))
            .Where(x => x.rank is not null)
            .OrderBy(x => x.rank).ThenBy(x => x.team.Name, StringComparer.Ordinal)
            .Take(limit)
            .Select(x => x.team)
            .ToList();
    }

    /// <summary>One list per sport: a club in two of our leagues appears once, under its domestic league.</summary>
    public static List<SavedTeam> Merge(IEnumerable<SavedTeam> teams)
    {
        var seen = new HashSet<string>();
        var merged = new List<SavedTeam>();
        foreach (var team in teams.OrderBy(t => t.League == SportsLeague.ChampionsLeague ? 1 : 0))
        {
            if (seen.Add($"{team.League?.SportName()}/{team.Id}")) merged.Add(team);
        }
        return merged;
    }

    public static List<Game> Games(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var games = new List<Game>();
        if (doc.RootElement.TryGetProperty("events", out var events))
        {
            foreach (var e in events.EnumerateArray())
            {
                if (ParseGame(e) is { } game) games.Add(game);
            }
        }
        return games;
    }

    public static List<Game> Deduplicated(IEnumerable<Game> games)
    {
        var byId = new Dictionary<string, Game>();
        foreach (var game in games) byId[game.Id] = game;
        return byId.Values.OrderBy(g => g.Date).ToList();
    }

    /// <summary>ESPN dates look like "2025-10-22T02:00Z" (no seconds) or full ISO 8601.</summary>
    public static DateTimeOffset? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string[] formats = { "yyyy-MM-dd'T'HH:mmK", "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFK" };
        if (DateTimeOffset.TryParseExact(text, formats, CultureInfo.InvariantCulture,
                                         DateTimeStyles.AssumeUniversal, out var exact)) return exact;
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var any)
            ? any : null;
    }

    private static SavedTeam? ParseTeam(JsonElement team)
    {
        var id = String(team, "id");
        if (id is null) return null;
        var name = String(team, "displayName") ?? String(team, "shortDisplayName") ?? String(team, "abbreviation") ?? id;
        var logo = String(team, "logo");
        if (logo is null && team.TryGetProperty("logos", out var logos) && logos.ValueKind == JsonValueKind.Array
            && logos.GetArrayLength() > 0)
        {
            logo = String(logos[0], "href");
        }
        return new SavedTeam { Id = id, Name = name, Abbreviation = String(team, "abbreviation") ?? "", LogoUrl = logo };
    }

    private static Game? ParseGame(JsonElement e)
    {
        var id = String(e, "id");
        if (id is null || !e.TryGetProperty("competitions", out var comps) || comps.GetArrayLength() == 0) return null;
        var comp = comps[0];
        if (!comp.TryGetProperty("competitors", out var competitors) || competitors.GetArrayLength() < 2) return null;

        var list = competitors.EnumerateArray().ToList();
        var home = list.FirstOrDefault(c => String(c, "homeAway") == "home");
        if (home.ValueKind == JsonValueKind.Undefined) home = list[0];
        var away = list.FirstOrDefault(c => String(c, "homeAway") == "away");
        if (away.ValueKind == JsonValueKind.Undefined) away = list[1];

        if (!home.TryGetProperty("team", out var homeTeamJson) || ParseTeam(homeTeamJson) is not { } homeTeam) return null;
        if (!away.TryGetProperty("team", out var awayTeamJson) || ParseTeam(awayTeamJson) is not { } awayTeam) return null;
        if (ParseDate(String(comp, "date") ?? String(e, "date")) is not { } date) return null;

        string? stateText = null, detail = null;
        if (comp.TryGetProperty("status", out var status) && status.TryGetProperty("type", out var type))
        {
            stateText = String(type, "state");
            detail = String(type, "shortDetail") ?? String(type, "detail");
        }
        string? competition = null;
        if (e.TryGetProperty("league", out var league))
        {
            competition = String(league, "abbreviation") ?? String(league, "shortName") ?? String(league, "name");
        }

        return new Game
        {
            Id = id,
            Date = date,
            State = stateText switch { "in" => GameState.Live, "post" => GameState.Post, _ => GameState.Pre },
            Detail = detail ?? "",
            Home = new TeamSide(homeTeam, Score(home), true),
            Away = new TeamSide(awayTeam, Score(away), false),
            Competition = competition,
        };
    }

    /// <summary>Scores come as "102" on scoreboards and as {"value": 102, "displayValue": "102"} on schedules.</summary>
    private static string? Score(JsonElement competitor)
    {
        if (!competitor.TryGetProperty("score", out var score)) return null;
        switch (score.ValueKind)
        {
            case JsonValueKind.String: return score.GetString();
            case JsonValueKind.Number: return FormatNumber(score.GetDouble());
            case JsonValueKind.Object:
                if (String(score, "displayValue") is { } display) return display;
                if (score.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Number)
                    return FormatNumber(value.GetDouble());
                return "";
            default: return null;
        }
    }

    internal static string FormatNumber(double number) =>
        Math.Round(number) == number ? ((long)number).ToString(CultureInfo.InvariantCulture) : number.ToString(CultureInfo.InvariantCulture);

    /// <summary>A string property, or an integer id written as a number.</summary>
    private static string? String(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }
}
