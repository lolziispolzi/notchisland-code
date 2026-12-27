package io.github.notchisland.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.time.Instant
import java.time.LocalDateTime
import java.util.Locale

class LyricsTest {
    @Test
    fun parsesLrcWithOffsetAndRepeatedTags() {
        val lines = Lrc.parse("[offset:+500]\n[00:01.00]Hello\n[00:05.50][00:20.00]Chorus\n[ar:Someone]\n[00:10]Middle")
        assertEquals(listOf("Hello", "Chorus", "Middle", "Chorus"), lines.map { it.text })
        assertEquals(0.5, lines[0].time, 0.001)
        assertEquals(9.5, lines[2].time, 0.001)
        assertEquals(listOf(0, 1, 2, 3), lines.map { it.id })
    }

    @Test
    fun findsTheLineBeingSung() {
        val lines = Lrc.parse("[00:01.00]A\n[00:03.00]B\n[00:07.00]C")
        assertNull(Lrc.index(0.5, lines))
        assertEquals(0, Lrc.index(1.0, lines))
        assertEquals(1, Lrc.index(6.9, lines))
        assertEquals(2, Lrc.index(100.0, lines))
    }

    @Test
    fun cleansTitlesAndArtists() {
        assertEquals("Yesterday", LrcLib.cleanTitle("Yesterday - Remastered 2009"))
        assertEquals("Song", LrcLib.cleanTitle("Song (feat. Someone)"))
        assertEquals("Joji", LrcLib.primaryArtist("Joji, Giveon"))
    }

    @Test
    fun prefersSyncedLyricsWithMatchingDuration() {
        val records = listOf(
            LrcLib.Record(1, duration = 200.0, plainLyrics = "plain"),
            LrcLib.Record(2, duration = 260.0, plainLyrics = "plain", syncedLyrics = "[00:01]far"),
            LrcLib.Record(3, duration = 181.0, plainLyrics = "plain", syncedLyrics = "[00:01]close"),
        )
        assertEquals(3, LrcLib.best(records, 180.0)?.id)
        assertNull(LrcLib.fromRecord(LrcLib.Record(4, plainLyrics = " \n ")))
        assertTrue(LrcLib.fromRecord(LrcLib.Record(5, instrumental = true))!!.instrumental)
    }

    @Test
    fun fetchFallsBackToSearch() {
        val track = Track("Piece of You (feat. Giveon)", "Joji, Giveon", "", 215.0)
        val (outcome, lyrics) = LrcLib.fetch(track) { url ->
            if (url.contains("/get?")) null
            else """[{"id":9,"duration":215,"syncedLyrics":"[00:01.00]Yeah"}]"""
        }
        assertEquals(LrcLib.Outcome.Found, outcome)
        assertEquals("Yeah", lyrics!!.synced[0].text)
        assertTrue(LrcLib.getUrl(track).contains("artist_name=Joji%2C%20Giveon"))
        assertEquals(LrcLib.Outcome.Failed, LrcLib.fetch(track) { throw java.io.IOException() }.first)
    }

    @Test
    fun constellationLightsWordsOverTheLine() {
        val lines = Lrc.parse("[00:10.00]one two three four\n[00:14.00]next")
        assertEquals("one", ConstellationFrame.make(lines, 10.1)!!.currentWord)
        assertEquals(4, ConstellationFrame.make(lines, 13.5)!!.visibleCount)
        val points = ConstellationLayout.points(5, 7, 620.0, 240.0)
        assertEquals(points, ConstellationLayout.points(5, 7, 620.0, 240.0))
        assertTrue(points.all { it.first in 0.0..620.0 && it.second in 0.0..240.0 })
    }
}

class SportsTest {
    private val teams = """
        {"sports":[{"leagues":[{"teams":[
          {"team":{"id":"83","displayName":"Barcelona","abbreviation":"BAR","logos":[{"href":"https://a/bar.png"}]}},
          {"team":{"id":1,"displayName":"Arsenal","abbreviation":"ARS","logo":"https://a/ars.png"}}
        ]}]}]}
    """.trimIndent()

    private val schedule = """
        {"events":[
          {"id":"1","date":"2026-11-29T23:15Z","league":{"abbreviation":"LALIGA"},
           "competitions":[{"competitors":[
             {"homeAway":"home","team":{"id":"83","displayName":"Barcelona","abbreviation":"BAR"},"score":{"value":2,"displayValue":"2"}},
             {"homeAway":"away","team":{"id":"90","displayName":"Deportivo","abbreviation":"DEP"},"score":"1"}],
             "status":{"type":{"state":"post","shortDetail":"FT"}}}]},
          {"id":"2","date":"2026-12-04T04:30Z",
           "competitions":[{"competitors":[
             {"homeAway":"away","team":{"id":"83","displayName":"Barcelona","abbreviation":"BAR"}},
             {"homeAway":"home","team":{"id":"91","displayName":"Atletico","abbreviation":"ATM"}}],
             "status":{"type":{"state":"pre","shortDetail":"Thu 4:30 AM"}}}]}
        ]}
    """.trimIndent()

    @Test
    fun parsesTeams() {
        val parsed = Espn.teams(teams, SportsLeague.LaLiga)
        assertEquals(listOf("Arsenal", "Barcelona"), parsed.map { it.name })
        assertEquals("1", parsed[0].id)
        assertEquals("https://a/bar.png", parsed[1].logoUrl)
        assertTrue(parsed.all { it.league == SportsLeague.LaLiga })
    }

    @Test
    fun parsesGamesAndResults() {
        val games = Espn.games(schedule)
        assertEquals(2, games.size)
        assertEquals("2", games[0].home.score)
        assertEquals("1", games[0].away.score)
        assertEquals("W", games[0].result("83"))
        assertEquals("L", games[0].result("90"))
        assertEquals(Instant.parse("2026-11-29T23:15:00Z"), games[0].date)
        assertEquals("LALIGA", games[0].competition)
        assertNull(games[1].result("83"))
    }

    @Test
    fun featuresRecentThenNext() {
        val games = Espn.games(schedule)
        val soonAfter = Instant.parse("2026-11-30T02:00:00Z")
        assertEquals("1", SportsSnapshot.make(games, soonAfter).featured?.id)
        assertEquals("2", SportsSnapshot.make(games, soonAfter.plusSeconds(86_400)).featured?.id)
        val live = games[1].copy(state = GameState.Live)
        assertEquals("2", SportsSnapshot.make(listOf(games[0], live), soonAfter).featured?.id)
    }

    @Test
    fun searchAndMerge() {
        val list = listOf(
            SavedTeam("1", "Los Angeles Lakers", "LAL"),
            SavedTeam("2", "Lakeland FC", "LFC"),
            SavedTeam("3", "Arsenal", "ARS"),
        )
        assertEquals(listOf("2", "1"), Espn.search("lake", list).map { it.id })
        assertEquals("3", Espn.search("ars", list).single().id)
        val merged = Espn.merge(listOf(
            SavedTeam("83", "Barcelona", league = SportsLeague.ChampionsLeague),
            SavedTeam("83", "Barcelona", league = SportsLeague.LaLiga),
        ))
        assertEquals(SportsLeague.LaLiga, merged.single().league)
        assertTrue(Espn.scheduleUrls(SportsLeague.PremierLeague, "359")[0].endsWith("soccer/all/teams/359/schedule"))
    }
}

class WeatherTest {
    @Test
    fun parsesForecastAndPlaces() {
        val json = """
            {"current":{"temperature_2m":26.4,"apparent_temperature":32,"weather_code":3,"is_day":1,"wind_speed_10m":2,"relative_humidity_2m":89.4},
             "daily":{"time":["2026-11-27","2026-11-28"],"weather_code":[61,3],"temperature_2m_max":[30,31],
                      "temperature_2m_min":[25,24],"precipitation_probability_max":[100,null]}}
        """.trimIndent()
        val s = OpenMeteo.snapshot(json, "Subang Jaya", TemperatureUnit.Celsius)
        assertEquals(89, s.humidity)
        assertTrue(s.isDay)
        assertEquals(100, s.days[0].precipitationChance)
        assertNull(s.days[1].precipitationChance)
        assertEquals("26°", Temperature.format(s.temperature))
        val places = OpenMeteo.locations("""{"results":[{"name":"London","latitude":51.5,"longitude":-0.12,"country":"United Kingdom","admin1":"England"}]}""")
        assertEquals("London, England, United Kingdom", places.single().label)
        val previous = Locale.getDefault()
        Locale.setDefault(Locale.GERMANY)
        try {
            assertTrue(OpenMeteo.forecastUrl(3.0738, 101.5, TemperatureUnit.Fahrenheit).contains("latitude=3.0738"))
        } finally {
            Locale.setDefault(previous)
        }
    }
}

class EverydayTest {
    private val now = LocalDateTime.of(2026, 11, 30, 9, 0)

    @Test
    fun headsUpAndLabels() {
        val events = listOf(
            CalendarEvent(1, "All day", now.toLocalDate().atStartOfDay(), now.plusDays(1), true),
            CalendarEvent(2, "Soon", now.plusMinutes(8), now.plusMinutes(38), false),
            CalendarEvent(3, "Later", now.plusHours(2), now.plusHours(3), false),
        )
        assertEquals(2L, CalendarLogic.headsUp(events, now, 10)?.id)
        assertNull(CalendarLogic.headsUp(events, now, 5))
        assertEquals("in 8m", RelativeTime.countdown(now.plusSeconds(450), now))
        assertEquals("now", RelativeTime.countdown(now, now))
        assertEquals("Today · 3:00 PM", RelativeTime.eventLabel(now.withHour(15), false, now, Locale.US))
        assertEquals("Tomorrow · All day", RelativeTime.eventLabel(now.plusDays(1), true, now, Locale.US))
        assertEquals(LocalDateTime.of(2026, 11, 30, 10, 0), CalendarLogic.nextHour(now.plusMinutes(5)))
    }

    @Test
    fun notesAndShelf() {
        val a = Note(text = "  \nShopping list\nmilk", updatedAt = 1)
        val b = Note(updatedAt = 2)
        assertEquals("Shopping list", a.title)
        assertEquals("New Note", b.title)
        assertEquals(listOf(b.id, a.id), NotesLogic.sorted(listOf(a, b)).map { it.id })
        assertEquals(listOf(a.id, b.id), NotesLogic.sorted(listOf(a.copy(isPinned = true), b)).map { it.id })
        val taken = setOf("report.pdf", "report 2.pdf")
        assertEquals("report 3.pdf", ShelfLogic.uniqueName("report.pdf") { it in taken })
        assertEquals("3 items", ShelfLogic.countLabel(3))
    }

    @Test
    fun misc() {
        assertEquals(ClosedActivity.LiveScore, ClosedActivity.pick(null, true, true, true, true, true, true, true))
        assertEquals(ClosedActivity.Charging, ClosedActivity.pick(ClosedActivity.Charging, false, false, false, false, false, false, false))
        assertEquals(ClosedActivity.None, ClosedActivity.pick(null, false, true, true, true, true, true, true))
        assertEquals("1:02:03", TimeFormat.clock(3723.0))
        assertEquals(0.4, AudioMath.normalized(0.0316), 0.01)
        assertFalse(AudioMath.isBeat(0.6, 0.4, 0.1))
        assertTrue(GlowPulse.intensity(0.0, 0.0) > GlowPulse.intensity(null, 0.0))
        assertEquals(LockScreenMode.Cover, LockScreenMode.Compact.next)
        assertEquals(LockScreenMode.Compact, LockScreenMode.Lyrics.next)
        val red = ArtworkPalette.accent(IntArray(16) { 0xFFCC2020.toInt() })!!
        assertTrue((red shr 16 and 0xff) > (red and 0xff))
    }
}

class WallpaperTest {
    @Test
    fun recipesAreRepaired() {
        val recipe = WallpaperDesigner.sanitized(WallpaperRecipe(" ", "neon", "spiral", listOf("#123456"), listOf("nope")))
        assertEquals("light", recipe.theme)
        assertEquals("mesh", recipe.style)
        assertEquals(listOf("#123456", "#123456"), recipe.background)
        assertEquals(2, recipe.colors.size)
        assertEquals("My Wallpaper", recipe.name)
    }

    @Test
    fun readsTheRecipeFromTheTextBlock() {
        val body = """
            {"stop_reason":"end_turn","content":[{"type":"thinking","thinking":"..."},
             {"type":"text","text":"{\"name\":\"Calm Dawn\",\"theme\":\"light\",\"style\":\"hills\",\"background\":[\"#fff0e0\",\"#e0e8ff\"],\"colors\":[\"#f0c0a0\",\"#c0a0e0\"],\"description\":\"Soft.\"}"}]}
        """.trimIndent()
        assertEquals("hills", WallpaperDesigner.parseResponse(body).style)
        assertThrows(WallpaperDesignerException::class.java) {
            WallpaperDesigner.parseResponse("""{"stop_reason":"refusal","content":[]}""")
        }
        val request = WallpaperDesigner.requestBody("sunset").toString()
        assertTrue(request.contains("\"model\":\"claude-opus-5-5\""))
        assertTrue(request.contains("\"fallbacks\":\"default\""))
        assertEquals("bad key", WallpaperDesigner.errorMessage("""{"error":{"message":"bad key"}}"""))
    }

    @Test
    fun colorsAndRandom() {
        assertEquals(0xFF123456.toInt(), HexColor.parse("#123456"))
        assertNull(HexColor.parse("#12345"))
        val a = SeededRandom(SeededRandom.stableHash("Calm Dawnhills"))
        val b = SeededRandom(SeededRandom.stableHash("Calm Dawnhills"))
        repeat(5) { assertEquals(a.next(0.0, 1.0), b.next(0.0, 1.0), 0.0) }
        assertEquals(0xcbf29ce484222325UL, SeededRandom.stableHash(""))
    }

    @Test
    fun readsTheBundledCatalog() {
        val file = File("../../Packaging/Wallpapers/catalog.json")
        val items = WallpaperCatalog.parse(file.readText())
        assertEquals(30, items.size)
        val sections = WallpaperCatalog.sections(items, "dark")
        assertEquals(15, sections.sumOf { it.second.size })
    }
}

class FeatureTest {
    private fun game(state: GameState, home: String?, away: String?, id: String = "g1") = Game(
        id = id, date = Instant.EPOCH, state = state, detail = "",
        home = TeamSide(SavedTeam("1", "Home", "HOM"), home, true),
        away = TeamSide(SavedTeam("2", "Away", "AWY"), away, false),
    )

    @Test
    fun timerShowsOnTheClosedIslandEvenWithLiveActivitiesOff() {
        assertEquals(ClosedActivity.Timer, ClosedActivity.pick(null, false, true, true, true, true, true, true, timerRunning = true))
        assertEquals(ClosedActivity.ScoreAlert, ClosedActivity.pick(ClosedActivity.ScoreAlert, true, true, true, true, true, true, true, true))
    }

    @Test
    fun findsMeetingLinks() {
        assertEquals("https://us02web.zoom.us/j/123456789?pwd=abc", MeetingLink.find(null, "Join: https://us02web.zoom.us/j/123456789?pwd=abc."))
        assertEquals("https://meet.google.com/abc-defg-hij", MeetingLink.find("Room 4", "<https://meet.google.com/abc-defg-hij>"))
        assertNull(MeetingLink.find("https://example.com/j/123", "no link"))
        assertEquals("Teams", MeetingLink.serviceName("https://teams.microsoft.com/l/meetup-join/x"))
    }

    @Test
    fun timerCountsDownPausesAndFinishes() {
        val t0 = 1_000_000L
        var timer = TimerState().withMinutes(1).start(t0)
        assertEquals("0:30", timer.display(t0 + 30_000))
        timer = timer.pause(t0 + 30_000)
        assertEquals("0:30", timer.display(t0 + 600_000))
        timer = timer.start(t0 + 600_000)
        assertNull(timer.tick(t0 + 629_000, 25, 5).second)
        val (done, message) = timer.tick(t0 + 630_000, 25, 5)
        assertEquals("Time's up", message)
        assertTrue(done.isIdle)
    }

    @Test
    fun focusAlternatesWorkAndBreak() {
        val t0 = 0L
        val focus = TimerState().withMode(TimerMode.Focus, 5, 25).start(t0)
        val (onBreak, message) = focus.tick(25 * 60_000L, 25, 5)
        assertTrue(message != null)
        assertEquals(FocusPhase.Break, onBreak.phase)
        assertEquals(1, onBreak.sessions)
        assertEquals("5:00", onBreak.display(25 * 60_000L))
        assertEquals(FocusPhase.Work, onBreak.tick(30 * 60_000L, 25, 5).first.phase)
    }

    @Test
    fun stopwatchCountsUp() {
        val watch = TimerState().withMode(TimerMode.Stopwatch, 5, 25).start(0)
        assertEquals("1:05", watch.display(65_700))
        assertNull(watch.tick(5 * 3_600_000L, 25, 5).second)
    }

    @Test
    fun detectsScoreChanges() {
        assertTrue(ScoreAlert.detect(game(GameState.Pre, null, null), game(GameState.Live, "0", "0"))!!.startsWith("Kick-off"))
        assertEquals("HOM scores! · AWY 0 – 1 HOM", ScoreAlert.detect(game(GameState.Live, "0", "0"), game(GameState.Live, "1", "0")))
        assertTrue(ScoreAlert.detect(game(GameState.Live, "1", "1"), game(GameState.Post, "1", "1"))!!.startsWith("Final"))
        assertNull(ScoreAlert.detect(game(GameState.Live, "1", "1"), game(GameState.Live, "1", "1")))
        assertNull(ScoreAlert.detect(game(GameState.Live, "0", "0"), game(GameState.Live, "1", "0", "other")))
    }

    @Test
    fun shortcutsNormalizeTargets() {
        assertEquals("https://github.com", IslandShortcut.normalizeTarget(" github.com "))
        assertEquals("spotify:", IslandShortcut.normalizeTarget("spotify:"))
        assertEquals("github.com", IslandShortcut.defaultName("https://www.github.com/x"))
        assertEquals("Maps", IslandShortcut.defaultName("app:com.google.android.apps.maps"))
        assertTrue(IslandShortcut(target = "app:com.x").isApp)
    }

    @Test
    fun themesDarkenTheAlbumColor() {
        assertEquals(0xFF800000.toInt(), IslandTheme.darken(0xFFFF0000.toInt(), 0.5))
        assertEquals(0xFF000000.toInt(), IslandTheme.Black.colors().second)
    }

    @Test
    fun alignsTranslations() {
        assertEquals(listOf("hola", ""), ClaudeAssistant.alignTranslations("""{"translations":["hola"]}""", 2))
        assertEquals(listOf("a"), ClaudeAssistant.alignTranslations("""{"translations":["a","b"]}""", 1))
        assertThrows(ClaudeException::class.java) { ClaudeAssistant.alignTranslations("nope", 1) }
        assertThrows(ClaudeException::class.java) { ClaudeAssistant.ask("", listOf(ChatTurn(true, "hi"))) }
    }
}

class UpdateTest {
    @Test
    fun readsTheLatestRelease() {
        val reply = """{"tag_name":"v1.0.3","html_url":"https://github.com/x/y/releases/tag/v1.0.3","draft":false,"prerelease":false,"body":"Fixed",
            "assets":[{"name":"NotchIsland-Android-1.0.3.apk","browser_download_url":"https://example.com/a.apk"}]}"""
        val update = Updates.parse(reply)!!
        assertEquals("1.0.3", update.version)
        assertEquals("https://example.com/a.apk", update.apkUrl)
        assertNull(Updates.parse("nope"))
        assertNull(Updates.parse("""{"tag_name":"v2","draft":true}"""))
    }

    @Test
    fun comparesVersions() {
        assertTrue(Updates.isNewer("1.0.10", "1.0.9"))
        assertTrue(Updates.isNewer("v1.1", "1.0.9"))
        assertFalse(Updates.isNewer("1.0.2", "1.0.2.0"))
        assertFalse(Updates.isNewer("1.0.1", "1.0.2"))
        assertFalse(Updates.isNewer("latest", "1.0.2"))
    }
}
