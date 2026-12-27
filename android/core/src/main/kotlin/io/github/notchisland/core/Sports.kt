package io.github.notchisland.core

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import java.time.Instant
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter
import kotlin.math.round

@Serializable
enum class SportsLeague(val title: String, val path: String) {
    Nfl("NFL", "football/nfl"),
    Nba("NBA", "basketball/nba"),
    Wnba("WNBA", "basketball/wnba"),
    Mlb("MLB", "baseball/mlb"),
    Nhl("NHL", "hockey/nhl"),
    Mls("MLS", "soccer/usa.1"),
    PremierLeague("Premier League", "soccer/eng.1"),
    LaLiga("La Liga", "soccer/esp.1"),
    Bundesliga("Bundesliga", "soccer/ger.1"),
    SerieA("Serie A", "soccer/ita.1"),
    Ligue1("Ligue 1", "soccer/fra.1"),
    ChampionsLeague("Champions League", "soccer/uefa.champions"),
    Championship("EFL Championship", "soccer/eng.2"),
    Eredivisie("Eredivisie", "soccer/ned.1"),
    PrimeiraLiga("Primeira Liga", "soccer/por.1"),
    ScottishPremiership("Scottish Premiership", "soccer/sco.1"),
    SaudiProLeague("Saudi Pro League", "soccer/ksa.1"),
    LigaMX("Liga MX", "soccer/mex.1"),
    Brasileirao("Brasileirão", "soccer/bra.1"),
    CollegeFootball("College Football", "football/college-football"),
    CollegeBasketball("College Basketball", "basketball/mens-college-basketball");

    val sportName: String
        get() = when (this) {
            Nfl, CollegeFootball -> "Football"
            Nba, Wnba, CollegeBasketball -> "Basketball"
            Mlb -> "Baseball"
            Nhl -> "Hockey"
            else -> "Soccer"
        }

    val isSoccer: Boolean get() = path.startsWith("soccer/")

    val emoji: String
        get() = when (sportName) {
            "Football" -> "🏈"
            "Basketball" -> "🏀"
            "Baseball" -> "⚾"
            "Hockey" -> "🏒"
            else -> "⚽"
        }
}

@Serializable
data class SavedTeam(
    val id: String,
    val name: String,
    val abbreviation: String = "",
    val logoUrl: String? = null,
    /** The league the team was found in. */
    val league: SportsLeague? = null,
) {
    val shortLabel: String get() = abbreviation.ifEmpty { name }
}

data class TeamSide(val team: SavedTeam, val score: String?, val isHome: Boolean)

enum class GameState { Pre, Live, Post }

data class Game(
    val id: String,
    val date: Instant,
    val state: GameState,
    /** ESPN's short status, e.g. "Final", "Q3 5:12", "7:30 PM ET". */
    val detail: String,
    val home: TeamSide,
    val away: TeamSide,
    /** Competition name, e.g. "Premier League". Null when ESPN doesn't say. */
    val competition: String? = null,
) {
    fun side(teamId: String): TeamSide? = when (teamId) {
        home.team.id -> home
        away.team.id -> away
        else -> null
    }

    fun opponent(teamId: String): TeamSide? = when (teamId) {
        home.team.id -> away
        away.team.id -> home
        else -> null
    }

    /** "W", "L" or "D" for a finished game, from the given team's point of view. */
    fun result(teamId: String): String? {
        if (state != GameState.Post) return null
        val mine = side(teamId)?.score?.toDoubleOrNull() ?: return null
        val theirs = opponent(teamId)?.score?.toDoubleOrNull() ?: return null
        return when {
            mine > theirs -> "W"
            mine < theirs -> "L"
            else -> "D"
        }
    }
}

data class SportsSnapshot(val featured: Game?, val upcoming: List<Game>, val recent: List<Game>) {
    companion object {
        fun make(games: List<Game>, now: Instant): SportsSnapshot {
            val sorted = games.sortedBy { it.date }
            val featured = pickFeatured(sorted, now)
            val upcoming = sorted.filter { it.state == GameState.Pre && it.date > now && it.id != featured?.id }.take(3)
            val recent = sorted.filter { it.state == GameState.Post && it.id != featured?.id }.reversed().take(3)
            return SportsSnapshot(featured, upcoming, recent)
        }

        /** The game to show big: live, else a result from the last 12 hours, else the next game. */
        fun pickFeatured(sorted: List<Game>, now: Instant): Game? =
            sorted.firstOrNull { it.state == GameState.Live }
                ?: sorted.lastOrNull { it.state == GameState.Post && now.epochSecond - it.date.epochSecond < 12 * 3600 }
                ?: sorted.firstOrNull { it.state == GameState.Pre && it.date > now.minusSeconds(3 * 3600) }
                ?: sorted.lastOrNull { it.state == GameState.Post }
    }
}

/** ESPN's public site API. Unofficial and undocumented, but needs no key. */
object Espn {
    const val BASE = "https://site.api.espn.com/apis/site/v2/sports/"
    private val json = Json { ignoreUnknownKeys = true }

    fun teamsUrl(league: SportsLeague) = "$BASE${league.path}/teams?limit=1000"

    /**
     * Every schedule a team's games can be in. Soccer clubs play in several competitions;
     * ESPN's "all" endpoint lists them for one club. Other sports: league plus playoffs.
     */
    fun scheduleUrls(league: SportsLeague, teamId: String): List<String> {
        if (league.isSoccer) {
            val all = "${BASE}soccer/all/teams/$teamId/schedule"
            return listOf(all, "$all?fixture=true")
        }
        val path = "$BASE${league.path}/teams/$teamId/schedule"
        return listOf(path, "$path?seasontype=3")
    }

    fun teams(text: String, league: SportsLeague? = null): List<SavedTeam> {
        val root = json.parseToJsonElement(text).obj ?: return emptyList()
        val teams = root["sports"].arr?.firstOrNull().obj?.get("leagues").arr?.firstOrNull().obj?.get("teams").arr
            ?: return emptyList()
        return teams.mapNotNull { wrapper -> wrapper.obj?.get("team").obj?.let(::parseTeam)?.copy(league = league) }
            .sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER) { it.name })
    }

    /** Teams whose name or abbreviation matches the query, best matches first. */
    fun search(query: String, teams: List<SavedTeam>, limit: Int = 25): List<SavedTeam> {
        val needle = query.trim().lowercase()
        if (needle.isEmpty()) return emptyList()
        fun rank(team: SavedTeam): Int? {
            val name = team.name.lowercase()
            return when {
                team.abbreviation.lowercase() == needle || name == needle -> 0
                name.startsWith(needle) -> 1
                name.split(' ').any { it.startsWith(needle) } -> 2
                name.contains(needle) -> 3
                else -> null
            }
        }
        return teams.mapNotNull { team -> rank(team)?.let { team to it } }
            .sortedWith(compareBy({ it.second }, { it.first.name }))
            .take(limit)
            .map { it.first }
    }

    /** One list per sport: a club in two of our leagues appears once, under its domestic league. */
    fun merge(teams: List<SavedTeam>): List<SavedTeam> {
        val seen = HashSet<String>()
        return teams.sortedBy { if (it.league == SportsLeague.ChampionsLeague) 1 else 0 }
            .filter { seen.add("${it.league?.sportName}/${it.id}") }
    }

    fun games(text: String): List<Game> {
        val root = json.parseToJsonElement(text).obj ?: return emptyList()
        return root["events"].arr?.mapNotNull { it.obj?.let(::parseGame) } ?: emptyList()
    }

    fun deduplicated(games: List<Game>): List<Game> =
        games.associateBy { it.id }.values.sortedBy { it.date }

    /** ESPN dates look like "2025-10-22T02:00Z" (no seconds) or full ISO 8601. */
    fun parseDate(text: String?): Instant? {
        if (text.isNullOrBlank()) return null
        runCatching { return Instant.parse(text) }
        runCatching { return OffsetDateTime.parse(text, DateTimeFormatter.ISO_OFFSET_DATE_TIME).toInstant() }
        runCatching { return OffsetDateTime.parse(text, DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mmXXX")).toInstant() }
        return null
    }

    private fun parseTeam(team: JsonObject): SavedTeam? {
        val id = team.str("id") ?: return null
        val name = team.str("displayName") ?: team.str("shortDisplayName") ?: team.str("abbreviation") ?: id
        val logo = team.str("logo") ?: team["logos"].arr?.firstOrNull().obj?.str("href")
        return SavedTeam(id = id, name = name, abbreviation = team.str("abbreviation") ?: "", logoUrl = logo)
    }

    private fun parseGame(event: JsonObject): Game? {
        val id = event.str("id") ?: return null
        val comp = event["competitions"].arr?.firstOrNull().obj ?: return null
        val competitors = comp["competitors"].arr?.mapNotNull { it.obj } ?: return null
        if (competitors.size < 2) return null
        val home = competitors.firstOrNull { it.str("homeAway") == "home" } ?: competitors[0]
        val away = competitors.firstOrNull { it.str("homeAway") == "away" } ?: competitors[1]
        val homeTeam = home["team"].obj?.let(::parseTeam) ?: return null
        val awayTeam = away["team"].obj?.let(::parseTeam) ?: return null
        val date = parseDate(comp.str("date") ?: event.str("date")) ?: return null
        val type = comp["status"].obj?.get("type").obj
        val league = event["league"].obj
        return Game(
            id = id,
            date = date,
            state = when (type?.str("state")) {
                "in" -> GameState.Live
                "post" -> GameState.Post
                else -> GameState.Pre
            },
            detail = type?.str("shortDetail") ?: type?.str("detail") ?: "",
            home = TeamSide(homeTeam, score(home), true),
            away = TeamSide(awayTeam, score(away), false),
            competition = league?.str("abbreviation") ?: league?.str("shortName") ?: league?.str("name"),
        )
    }

    /** Scores come as "102" on scoreboards and as {"value": 102, "displayValue": "102"} on schedules. */
    private fun score(competitor: JsonObject): String? {
        val score = competitor["score"] ?: return null
        return when (score) {
            is JsonPrimitive -> if (score.isString) score.content else score.doubleOrNull?.let(::formatNumber)
            is JsonObject -> score.str("displayValue") ?: (score["value"] as? JsonPrimitive)?.doubleOrNull?.let(::formatNumber) ?: ""
            else -> null
        }
    }

    internal fun formatNumber(number: Double): String =
        if (round(number) == number) number.toLong().toString() else number.toString()
}

// Small helpers for reading loosely shaped JSON.
internal val JsonElement?.obj: JsonObject? get() = this as? JsonObject
internal val JsonElement?.arr: JsonArray? get() = this as? JsonArray

/** A string property, or a number written as text (ESPN mixes both for ids). */
internal fun JsonObject.str(name: String): String? {
    val value = this[name] as? JsonPrimitive ?: return null
    if (value is kotlinx.serialization.json.JsonNull) return null
    return value.content
}

internal fun JsonElement.arrayOf(name: String): JsonArray? = (this as? JsonObject)?.get(name)?.let { runCatching { it.jsonArray }.getOrNull() }
internal fun JsonElement.objectOf(name: String): JsonObject? = (this as? JsonObject)?.get(name)?.let { runCatching { it.jsonObject }.getOrNull() }
