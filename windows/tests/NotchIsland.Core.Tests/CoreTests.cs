using System.Globalization;
using NotchIsland.Core;

namespace NotchIsland.Core.Tests;

public class LyricsTests
{
    [Fact]
    public void ParsesLrcWithOffsetAndRepeatedTags()
    {
        var lines = Lrc.Parse("[offset:+500]\n[00:01.00]Hello\n[00:05.50][00:20.00]Chorus\n[ar:Someone]\n[00:10]Middle");
        Assert.Equal(new[] { "Hello", "Chorus", "Middle", "Chorus" }, lines.Select(l => l.Text));
        Assert.Equal(0.5, lines[0].Time, 3);
        Assert.Equal(5.0, lines[1].Time, 3);
        Assert.Equal(9.5, lines[2].Time, 3);
        Assert.Equal(Enumerable.Range(0, 4), lines.Select(l => l.Id));
    }

    [Fact]
    public void FindsTheLineBeingSung()
    {
        var lines = Lrc.Parse("[00:01.00]A\n[00:03.00]B\n[00:07.00]C");
        Assert.Null(Lrc.Index(0.5, lines));
        Assert.Equal(0, Lrc.Index(1, lines));
        Assert.Equal(1, Lrc.Index(6.9, lines));
        Assert.Equal(2, Lrc.Index(100, lines));
        Assert.Null(Lrc.Index(5, new List<LyricLine>()));
    }

    [Fact]
    public void CleansTitlesAndArtistsForSearch()
    {
        Assert.Equal("Yesterday", LrcLib.CleanTitle("Yesterday - Remastered 2009"));
        Assert.Equal("Song", LrcLib.CleanTitle("Song (feat. Someone)"));
        Assert.Equal("Song", LrcLib.CleanTitle("Song [Live]"));
        Assert.Equal("Joji", LrcLib.PrimaryArtist("Joji, Giveon"));
        Assert.Equal("A", LrcLib.PrimaryArtist("A & B"));
    }

    [Fact]
    public void PrefersSyncedLyricsWithMatchingDuration()
    {
        var records = new List<LrcLib.Record>
        {
            new(1, "x", "y", null, 200, false, "plain", null),
            new(2, "x", "y", null, 260, false, "plain", "[00:01]far"),
            new(3, "x", "y", null, 181, false, "plain", "[00:01]close"),
        };
        Assert.Equal(3, LrcLib.Best(records, 180)?.Id);
        Assert.Equal(1, LrcLib.Best(records.Take(1).ToList(), 195)?.Id);
        Assert.Null(LrcLib.FromRecord(new LrcLib.Record(4, null, null, null, null, false, " \n ", "")));
        Assert.True(LrcLib.FromRecord(new LrcLib.Record(5, null, null, null, null, true, null, null))!.Instrumental);
    }

    [Fact]
    public void BuildsEscapedUrls()
    {
        var url = LrcLib.GetUrl(new Track("Piece of You", "Joji & Giveon", "", 215.4)).AbsoluteUri;
        Assert.Contains("track_name=Piece%20of%20You", url);
        Assert.Contains("artist_name=Joji%20%26%20Giveon", url);
        Assert.Contains("duration=215", url);
        Assert.DoesNotContain("album_name", url);
    }
}

public class SportsTests
{
    private const string Teams = """
        {"sports":[{"leagues":[{"teams":[
          {"team":{"id":"83","displayName":"Barcelona","abbreviation":"BAR","logos":[{"href":"https://a/bar.png"}]}},
          {"team":{"id":1,"displayName":"Arsenal","abbreviation":"ARS","logo":"https://a/ars.png"}}
        ]}]}]}
        """;

    private const string Schedule = """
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
        """;

    [Fact]
    public void ParsesTeamsWithStringOrNumberIds()
    {
        var teams = Espn.Teams(Teams, SportsLeague.LaLiga);
        Assert.Equal(new[] { "Arsenal", "Barcelona" }, teams.Select(t => t.Name));
        Assert.Equal("1", teams[0].Id);
        Assert.Equal("https://a/bar.png", teams[1].LogoUrl);
        Assert.All(teams, t => Assert.Equal(SportsLeague.LaLiga, t.League));
    }

    [Fact]
    public void ParsesGamesScoresAndResults()
    {
        var games = Espn.Games(Schedule);
        Assert.Equal(2, games.Count);
        var final = games[0];
        Assert.Equal(GameState.Post, final.State);
        Assert.Equal("2", final.Home.Score);
        Assert.Equal("1", final.Away.Score);
        Assert.Equal("W", final.Result("83"));
        Assert.Equal("L", final.Result("90"));
        Assert.Equal("LALIGA", final.Competition);
        Assert.Equal(new DateTimeOffset(2026, 11, 29, 23, 15, 0, TimeSpan.Zero), final.Date);
        Assert.Equal("ATM", games[1].Home.Team.Abbreviation);
        Assert.Null(games[1].Result("83"));
    }

    [Fact]
    public void FeaturesLiveThenRecentThenNext()
    {
        var games = Espn.Games(Schedule);
        var soonAfter = new DateTimeOffset(2026, 11, 30, 2, 0, 0, TimeSpan.Zero);
        Assert.Equal("1", SportsSnapshot.Make(games, soonAfter).Featured?.Id);
        var dayAfter = soonAfter.AddDays(1);
        var snapshot = SportsSnapshot.Make(games, dayAfter);
        Assert.Equal("2", snapshot.Featured?.Id);
        Assert.Single(snapshot.Recent);
        var live = games[1] with { State = GameState.Live };
        Assert.Equal("2", SportsSnapshot.Make(new[] { games[0], live }, soonAfter).Featured?.Id);
    }

    [Fact]
    public void SearchRanksExactThenPrefixThenWord()
    {
        var teams = new[]
        {
            new SavedTeam { Id = "1", Name = "Los Angeles Lakers", Abbreviation = "LAL" },
            new SavedTeam { Id = "2", Name = "Lakeland FC", Abbreviation = "LFC" },
            new SavedTeam { Id = "3", Name = "Arsenal", Abbreviation = "ARS" },
        };
        Assert.Equal(new[] { "2", "1" }, Espn.Search("lake", teams).Select(t => t.Id));
        Assert.Equal("3", Espn.Search("ars", teams).Single().Id);
        Assert.Empty(Espn.Search("  ", teams));
    }

    [Fact]
    public void MergeKeepsDomesticLeagueForClubsInEurope()
    {
        var merged = Espn.Merge(new[]
        {
            new SavedTeam { Id = "83", Name = "Barcelona", League = SportsLeague.ChampionsLeague },
            new SavedTeam { Id = "83", Name = "Barcelona", League = SportsLeague.LaLiga },
            new SavedTeam { Id = "83", Name = "Some NBA team", League = SportsLeague.Nba },
        });
        Assert.Equal(2, merged.Count);
        Assert.Equal(SportsLeague.LaLiga, merged.Single(t => t.Name == "Barcelona").League);
    }

    [Fact]
    public void SoccerUsesTheAllCompetitionsSchedule()
    {
        var urls = Espn.ScheduleUrls(SportsLeague.PremierLeague, "359");
        Assert.Equal("https://site.api.espn.com/apis/site/v2/sports/soccer/all/teams/359/schedule", urls[0].AbsoluteUri);
        Assert.EndsWith("?fixture=true", urls[1].AbsoluteUri);
        Assert.EndsWith("?seasontype=3", Espn.ScheduleUrls(SportsLeague.Nba, "13")[1].AbsoluteUri);
    }
}

public class WeatherTests
{
    [Fact]
    public void ParsesForecast()
    {
        const string json = """
            {"current":{"temperature_2m":26.4,"apparent_temperature":32,"weather_code":3,"is_day":1,"wind_speed_10m":2,"relative_humidity_2m":89.4},
             "daily":{"time":["2026-11-27","2026-11-28"],"weather_code":[61,3],"temperature_2m_max":[30,31],
                      "temperature_2m_min":[25,24],"precipitation_probability_max":[100,null]}}
            """;
        var snapshot = OpenMeteo.Snapshot(json, "Subang Jaya", TemperatureUnit.Celsius);
        Assert.Equal(3, snapshot.Code);
        Assert.Equal(89, snapshot.Humidity);
        Assert.True(snapshot.IsDay);
        Assert.Equal(2, snapshot.Days.Count);
        Assert.Equal(100, snapshot.Days[0].PrecipitationChance);
        Assert.Null(snapshot.Days[1].PrecipitationChance);
        Assert.Equal("26°", Temperature.Format(snapshot.Temperature));
        Assert.Equal("Overcast", WeatherCode.Description(3));
    }

    [Fact]
    public void UrlsUseInvariantNumbers()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var url = OpenMeteo.ForecastUrl(3.0738, 101.5183, TemperatureUnit.Fahrenheit).AbsoluteUri;
            Assert.Contains("latitude=3.0738", url);
            Assert.Contains("temperature_unit=fahrenheit", url);
            Assert.Contains("wind_speed_unit=mph", url);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ParsesGeocodingResults()
    {
        var places = OpenMeteo.Locations("""{"results":[{"name":"London","latitude":51.5,"longitude":-0.12,"country":"United Kingdom","admin1":"England"}]}""");
        Assert.Equal("London, England, United Kingdom", places.Single().Label);
        Assert.Empty(OpenMeteo.Locations("{}"));
    }
}

public class CalendarTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 9, 0, 0);

    [Fact]
    public void ParsesFoldedEscapedEvents()
    {
        const string ics = "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:abc\r\nSUMMARY:Team sync\\, weekly\r\n" +
                           "DTSTART:20261130T100000\r\nDTEND:20261130T103000\r\nLOCATION:Room\r\n  4\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var e = Ics.Parse(ics, Now.Date, Now.Date.AddDays(8)).Single();
        Assert.Equal("Team sync, weekly", e.Title);
        Assert.Equal("Room 4", e.Location);
        Assert.Equal(new DateTime(2026, 11, 30, 10, 0, 0), e.Start);
        Assert.Equal(TimeSpan.FromMinutes(30), e.End - e.Start);
    }

    [Fact]
    public void ParsesAllDayAndUtcEvents()
    {
        const string ics = "BEGIN:VEVENT\nSUMMARY:Holiday\nDTSTART;VALUE=DATE:20261201\nEND:VEVENT\n" +
                           "BEGIN:VEVENT\nSUMMARY:Call\nDTSTART:20261201T150000Z\nDURATION:PT1H\nEND:VEVENT\n";
        var events = Ics.Parse(ics, Now.Date, Now.Date.AddDays(8));
        var holiday = events.Single(e => e.Title == "Holiday");
        Assert.True(holiday.IsAllDay);
        Assert.Equal(TimeSpan.FromDays(1), holiday.End - holiday.Start);
        var call = events.Single(e => e.Title == "Call");
        Assert.Equal(new DateTime(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc).ToLocalTime(), call.Start);
        Assert.Equal(TimeSpan.FromHours(1), call.End - call.Start);
    }

    [Fact]
    public void ExpandsWeeklyRulesWithExceptions()
    {
        const string ics = "BEGIN:VEVENT\nSUMMARY:Gym\nDTSTART:20261102T070000\nDTEND:20261102T080000\n" +
                           "RRULE:FREQ=WEEKLY;BYDAY=MO,WE\nEXDATE:20261202T070000\nEND:VEVENT\n";
        var events = Ics.Parse(ics, Now.Date, Now.Date.AddDays(8));
        Assert.Equal(new[] { new DateTime(2026, 11, 30, 7, 0, 0), new DateTime(2026, 12, 7, 7, 0, 0) }, events.Select(e => e.Start));
    }

    [Fact]
    public void StopsAtCountAndUntil()
    {
        var daily = Ics.Occurrences(new DateTime(2026, 11, 28, 9, 0, 0), "FREQ=DAILY;COUNT=4", Now.Date, Now.Date.AddDays(8)).ToList();
        Assert.Equal(2, daily.Count);
        var until = Ics.Occurrences(new DateTime(2026, 11, 28, 9, 0, 0), "FREQ=DAILY;UNTIL=20261201T235959Z", Now.Date, Now.Date.AddDays(8)).ToList();
        Assert.Equal(new DateTime(2026, 12, 1, 9, 0, 0), until.Last());
    }

    [Fact]
    public void SkipsCancelledEvents()
    {
        const string ics = "BEGIN:VEVENT\nSUMMARY:Gone\nSTATUS:CANCELLED\nDTSTART:20261201T100000\nEND:VEVENT\n";
        Assert.Empty(Ics.Parse(ics, Now.Date, Now.Date.AddDays(8)));
    }

    [Fact]
    public void HeadsUpPicksTheNextTimedEventInsideTheWindow()
    {
        var events = new[]
        {
            new CalendarEvent { Id = "a", Title = "All day", Start = Now.Date, End = Now.Date.AddDays(1), IsAllDay = true },
            new CalendarEvent { Id = "b", Title = "Soon", Start = Now.AddMinutes(8), End = Now.AddMinutes(38) },
            new CalendarEvent { Id = "c", Title = "Later", Start = Now.AddHours(2), End = Now.AddHours(3) },
        };
        Assert.Equal("b", CalendarLogic.HeadsUp(events, Now, TimeSpan.FromMinutes(10))?.Id);
        Assert.Null(CalendarLogic.HeadsUp(events, Now, TimeSpan.FromMinutes(5)));
        Assert.Equal(new[] { "a", "b", "c" }, CalendarLogic.Upcoming(events, Now).Select(e => e.Id));
    }

    [Fact]
    public void FormatsRelativeTimes()
    {
        Assert.Equal("now", RelativeTime.Countdown(Now, Now));
        Assert.Equal("in 8m", RelativeTime.Countdown(Now.AddMinutes(7.5), Now));
        Assert.Equal("in 2h", RelativeTime.Countdown(Now.AddMinutes(150), Now));
        var culture = new CultureInfo("en-US");
        Assert.Equal("Today · 3:00 PM", RelativeTime.EventLabel(Now.Date.AddHours(15), false, Now, culture));
        Assert.Equal("Tomorrow · All day", RelativeTime.EventLabel(Now.Date.AddDays(1), true, Now, culture));
        Assert.Equal(new DateTime(2026, 11, 30, 10, 0, 0), CalendarLogic.NextHour(Now.AddMinutes(5)));
    }

    [Fact]
    public void LocalEventsPersist()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var store = new LocalEventStore(path);
            var e = store.Add("Dentist", Now.AddDays(1), TimeSpan.FromHours(1), 10);
            var reloaded = new LocalEventStore(path);
            Assert.Equal("Dentist", reloaded.Events.Single().Title);
            Assert.True(reloaded.Events.Single().IsLocal);
            reloaded.Remove(e.Id);
            Assert.Empty(new LocalEventStore(path).Events);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class SettingsAndNotesTests
{
    [Fact]
    public void TourShowsOnlyOnNewInstalls()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var settings = AppSettings.Load(path);
            Assert.False(settings.TourSeen);
            // Closing the app halfway through the tour shows it again next time.
            settings.SetVisible(WidgetKind.Sports, false);
            Assert.False(AppSettings.Load(path).TourSeen);
            settings.TourSeen = true;
            Assert.True(AppSettings.Load(path).TourSeen);
            // A file from before the tour existed, and a damaged one.
            File.WriteAllText(path, "{ \"IslandSize\": \"Large\" }");
            Assert.True(AppSettings.Load(path).TourSeen);
            File.WriteAllText(path, "{ nope");
            Assert.True(AppSettings.Load(path).TourSeen);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SettingsSaveAndRepair()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var settings = AppSettings.Load(path);
            settings.IslandSize = IslandSize.Large;
            settings.SetVisible(WidgetKind.Sports, false);
            settings.Move(WidgetKind.Notes, -1);
            settings.FavoriteTeam = new SavedTeam { Id = "83", Name = "Barcelona", League = SportsLeague.LaLiga };

            var reloaded = AppSettings.Load(path);
            Assert.Equal(IslandSize.Large, reloaded.IslandSize);
            Assert.False(reloaded.IsVisible(WidgetKind.Sports));
            Assert.Equal(WidgetKind.Notes, reloaded.WidgetOrder[4]);
            Assert.Equal(SportsLeague.LaLiga, reloaded.FavoriteTeam?.League);
            Assert.DoesNotContain(WidgetKind.Sports, reloaded.VisibleWidgets);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LastWidgetCannotBeHiddenAndMissingWidgetsComeBack()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, """{"WidgetOrder":["Notes","Media"],"HiddenWidgets":["Media"]}""");
            var settings = AppSettings.Load(path);
            Assert.Equal(Enum.GetValues<WidgetKind>().Length, settings.WidgetOrder.Count);
            Assert.Equal(WidgetKind.Notes, settings.WidgetOrder[0]);
            // Widgets the file didn't know about come back; the newer optional ones start hidden.
            Assert.Contains(WidgetKind.Timer, settings.VisibleWidgets);
            Assert.DoesNotContain(WidgetKind.Mirror, settings.VisibleWidgets);
            foreach (var widget in Enum.GetValues<WidgetKind>()) settings.SetVisible(widget, false);
            Assert.Single(settings.VisibleWidgets);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void BrokenSettingsFileFallsBackToDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, "{ not json");
            Assert.Equal(IslandSize.Compact, AppSettings.Load(path).IslandSize);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void NotesKeepPinnedFirstAndPersist()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var store = new NotesStore(path);
            var first = store.Add();
            store.UpdateText(first.Id, "  \nShopping list\nmilk");
            var second = store.Add();
            store.TogglePin(first.Id);
            Assert.Equal(first.Id, store.Notes[0].Id);
            Assert.Equal("Shopping list", store.Notes[0].Title);
            Assert.Equal("New Note", store.Find(second.Id)!.Title);

            var reloaded = new NotesStore(path);
            Assert.Equal(2, reloaded.Notes.Count);
            reloaded.Delete(first.Id);
            Assert.Single(new NotesStore(path).Notes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ShelfNamesNeverOverwrite()
    {
        var taken = new HashSet<string> { Path.Combine("dest", "report.pdf"), Path.Combine("dest", "report 2.pdf") };
        Assert.Equal(Path.Combine("dest", "report 3.pdf"), ShelfLogic.UniqueDestination(Path.Combine("src", "report.pdf"), "dest", taken.Contains));
        Assert.Equal("1 item", ShelfLogic.CountLabel(1));
        Assert.Equal("3 items", ShelfLogic.CountLabel(3));
    }
}

public class MiscTests
{
    [Fact]
    public void ClosedActivityPriority()
    {
        Assert.Equal(ClosedActivity.Charging, ClosedActivityInfo.Pick(ClosedActivity.Charging, false, true, true, true, true, true, true));
        Assert.Equal(ClosedActivity.LiveScore, ClosedActivityInfo.Pick(null, true, true, true, true, true, true, true));
        Assert.Equal(ClosedActivity.UpcomingEvent, ClosedActivityInfo.Pick(null, true, false, true, true, true, true, true));
        Assert.Equal(ClosedActivity.NowPlaying, ClosedActivityInfo.Pick(null, true, true, false, true, false, true, true));
        Assert.Equal(ClosedActivity.None, ClosedActivityInfo.Pick(null, false, true, true, true, true, true, true));
    }

    [Fact]
    public void FormatsClockTimes()
    {
        Assert.Equal("0:00", TimeFormat.Clock(double.NaN));
        Assert.Equal("3:05", TimeFormat.Clock(185.9));
        Assert.Equal("1:02:03", TimeFormat.Clock(3723));
    }

    [Fact]
    public void AudioLevelsAndBeats()
    {
        Assert.Equal(1, AudioMath.Normalized(1), 4);
        Assert.Equal(0, AudioMath.Normalized(0), 4);
        Assert.Equal(0.4, AudioMath.Normalized(0.0316), 2);
        Assert.True(AudioMath.IsBeat(0.6, 0.4, 0.5));
        Assert.False(AudioMath.IsBeat(0.6, 0.4, 0.1));
    }

    [Fact]
    public void WallpaperRecipesAreRepaired()
    {
        var recipe = WallpaperDesigner.Sanitized(new WallpaperRecipe
        {
            Name = " ", Theme = "neon", Style = "spiral", Background = new() { "#123456" }, Colors = new() { "nope" },
        });
        Assert.Equal("light", recipe.Theme);
        Assert.Equal("mesh", recipe.Style);
        Assert.Equal(new[] { "#123456", "#123456" }, recipe.Background);
        Assert.Equal(2, recipe.Colors.Count);
        Assert.Equal("My Wallpaper", recipe.Name);
    }

    [Fact]
    public void ReadsTheRecipeFromTheTextBlock()
    {
        const string body = """
            {"stop_reason":"end_turn","content":[{"type":"thinking","thinking":"..."},
             {"type":"text","text":"{\"name\":\"Calm Dawn\",\"theme\":\"light\",\"style\":\"hills\",\"background\":[\"#fff0e0\",\"#e0e8ff\"],\"colors\":[\"#f0c0a0\",\"#c0a0e0\",\"#a0b0f0\"],\"description\":\"Soft.\"}"}]}
            """;
        var recipe = WallpaperDesigner.ParseResponse(body);
        Assert.Equal("Calm Dawn", recipe.Name);
        Assert.Equal("hills", recipe.Style);
        Assert.Throws<WallpaperDesignerException>(() => WallpaperDesigner.ParseResponse("""{"stop_reason":"refusal","content":[]}"""));
    }

    [Fact]
    public void RequestMatchesTheMacApp()
    {
        var body = WallpaperDesigner.RequestBody("sunset").ToJsonString();
        Assert.Contains("\"model\":\"claude-opus-5-5\"", body);
        Assert.Contains("\"fallbacks\":\"default\"", body);
        Assert.Contains("\"json_schema\"", body);
    }

    [Fact]
    public void SeededRandomIsDeterministic()
    {
        var a = new SeededRandom(SeededRandom.StableHash("Calm Dawnhills"));
        var b = new SeededRandom(SeededRandom.StableHash("Calm Dawnhills"));
        for (var i = 0; i < 5; i++) Assert.Equal(a.Next(0, 1), b.Next(0, 1));
        Assert.Equal(0xcbf29ce484222325UL, SeededRandom.StableHash(""));
        Assert.Equal((byte)0x12, HexColor.Parse("#123456")!.Value.R);
        Assert.Null(HexColor.Parse("#12345"));
    }

    [Fact]
    public void ReadsTheBundledWallpaperCatalog()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../../../Packaging/Wallpapers/catalog.json");
        var items = WallpaperCatalog.Parse(File.ReadAllText(path));
        Assert.Equal(30, items.Count);
        var sections = WallpaperCatalog.Sections(items, "light");
        Assert.Equal(15, sections.Sum(s => s.Items.Count));
        Assert.Contains(sections, s => s.Category == WallpaperCategory.Art);
    }
}

public class VisualTests
{
    [Fact]
    public void ConstellationLightsWordsOverTheLine()
    {
        var lines = Lrc.Parse("[00:10.00]one two three four\n[00:14.00]next");
        Assert.Null(ConstellationFrame.Make(lines, 5));
        var start = ConstellationFrame.Make(lines, 10.1)!;
        Assert.Equal(1, start.VisibleCount);
        Assert.Equal("one", start.CurrentWord);
        var late = ConstellationFrame.Make(lines, 13.5)!;
        Assert.Equal(4, late.VisibleCount);
        Assert.Equal("four", late.CurrentWord);
    }

    [Fact]
    public void ConstellationLayoutIsStableAndInside()
    {
        var a = ConstellationLayout.Points(5, 7, 620, 240);
        Assert.Equal(a, ConstellationLayout.Points(5, 7, 620, 240));
        Assert.All(a, p => Assert.InRange(p.X, 0, 620));
        Assert.All(a, p => Assert.InRange(p.Y, 0, 240));
    }

    [Fact]
    public void GlowFlashesOnNewLines()
    {
        Assert.True(GlowPulse.Intensity(0, 0) > GlowPulse.Intensity(null, 0));
        Assert.InRange(GlowPulse.Intensity(null, 3), 0.3, 0.45);
        Assert.Equal(1, GlowPulse.AudioIntensity(1, 0), 3);
    }
}

public class FeatureTests
{
    private static Game MakeGame(GameState state, string? home, string? away, string id = "g1") => new()
    {
        Id = id,
        Date = DateTimeOffset.UnixEpoch,
        State = state,
        Home = new TeamSide(new SavedTeam { Id = "1", Name = "Home", Abbreviation = "HOM" }, home, true),
        Away = new TeamSide(new SavedTeam { Id = "2", Name = "Away", Abbreviation = "AWY" }, away, false),
    };

    [Fact]
    public void ClosedActivityShowsTimerAndDictationEvenWithLiveActivitiesOff()
    {
        Assert.Equal(ClosedActivity.Timer, ClosedActivityInfo.Pick(null, false, true, true, true, true, true, true, timerRunning: true));
        Assert.Equal(ClosedActivity.Dictation, ClosedActivityInfo.Pick(null, true, true, true, true, true, true, true, true, true));
        Assert.Equal(ClosedActivity.ScoreAlert, ClosedActivityInfo.Pick(ClosedActivity.ScoreAlert, true, true, true, true, true, true, true, true, true));
    }

    [Fact]
    public void FindsMeetingLinks()
    {
        Assert.Equal("https://us02web.zoom.us/j/123456789?pwd=abc", MeetingLink.Find(null, "Join: https://us02web.zoom.us/j/123456789?pwd=abc."));
        Assert.Equal("https://meet.google.com/abc-defg-hij", MeetingLink.Find("Room 4", "<https://meet.google.com/abc-defg-hij>"));
        Assert.StartsWith("https://teams.microsoft.com/l/meetup-join/", MeetingLink.Find("Click https://teams.microsoft.com/l/meetup-join/19%3ameeting_x/0?context=y here"));
        Assert.Null(MeetingLink.Find("https://example.com/j/123", "no link"));
        Assert.Equal("Zoom", MeetingLink.ServiceName("https://zoom.us/j/1"));
        Assert.Equal("Meet", MeetingLink.ServiceName("https://meet.google.com/x"));
        Assert.Equal("Teams", MeetingLink.ServiceName("https://teams.live.com/meet/1"));
    }

    [Fact]
    public void CalendarEventsGetMeetingLinksFromTheDescription()
    {
        var ics = "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:1\r\nSUMMARY:Standup\r\nDTSTART:20300101T090000Z\r\nDTEND:20300101T091500Z\r\n" +
                  "DESCRIPTION:Join here\\nhttps://meet.google.com/abc-defg-hij\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var events = Ics.Parse(ics, new DateTime(2029, 12, 31), new DateTime(2030, 1, 2));
        Assert.Equal("https://meet.google.com/abc-defg-hij", Assert.Single(events).MeetingUrl);
    }

    [Fact]
    public void TimerCountsDownPausesAndFinishes()
    {
        var t0 = new DateTime(2030, 1, 1, 12, 0, 0);
        var timer = new TimerState().WithMinutes(1).Start(t0);
        Assert.Equal("0:30", timer.Display(t0.AddSeconds(30)));
        timer = timer.Pause(t0.AddSeconds(30));
        Assert.Equal("0:30", timer.Display(t0.AddMinutes(10)));
        timer = timer.Start(t0.AddMinutes(10));
        Assert.Null(timer.Tick(t0.AddMinutes(10).AddSeconds(29), 25, 5).Finished);
        var (done, message) = timer.Tick(t0.AddMinutes(10).AddSeconds(30), 25, 5);
        Assert.Equal("Time's up", message);
        Assert.True(done.IsIdle);
    }

    [Fact]
    public void FocusAlternatesWorkAndBreak()
    {
        var t0 = new DateTime(2030, 1, 1, 12, 0, 0);
        var focus = new TimerState().WithMode(TimerMode.Focus, 5, 25).Start(t0);
        Assert.Equal(25 * 60, focus.Duration);
        var (onBreak, message) = focus.Tick(t0.AddMinutes(25), 25, 5);
        Assert.NotNull(message);
        Assert.Equal(FocusPhase.Break, onBreak.Phase);
        Assert.Equal(1, onBreak.Sessions);
        Assert.Equal("5:00", onBreak.Display(t0.AddMinutes(25)));
        var (working, _) = onBreak.Tick(t0.AddMinutes(30), 25, 5);
        Assert.Equal(FocusPhase.Work, working.Phase);
        Assert.True(working.Running);
    }

    [Fact]
    public void StopwatchCountsUp()
    {
        var t0 = new DateTime(2030, 1, 1, 12, 0, 0);
        var watch = new TimerState().WithMode(TimerMode.Stopwatch, 5, 25).Start(t0);
        Assert.Equal("1:05", watch.Display(t0.AddSeconds(65.7)));
        Assert.Null(watch.Tick(t0.AddHours(5), 25, 5).Finished);
    }

    [Fact]
    public void DetectsScoreChanges()
    {
        Assert.StartsWith("Kick-off", ScoreAlert.Detect(MakeGame(GameState.Pre, null, null), MakeGame(GameState.Live, "0", "0")));
        Assert.Equal("HOM scores! · AWY 0 – 1 HOM", ScoreAlert.Detect(MakeGame(GameState.Live, "0", "0"), MakeGame(GameState.Live, "1", "0")));
        Assert.StartsWith("AWY scores!", ScoreAlert.Detect(MakeGame(GameState.Live, "1", "0"), MakeGame(GameState.Live, "1", "1")));
        Assert.StartsWith("Final", ScoreAlert.Detect(MakeGame(GameState.Live, "1", "1"), MakeGame(GameState.Post, "1", "1")));
        Assert.Null(ScoreAlert.Detect(MakeGame(GameState.Live, "1", "1"), MakeGame(GameState.Live, "1", "1")));
        Assert.Null(ScoreAlert.Detect(MakeGame(GameState.Live, "0", "0"), MakeGame(GameState.Live, "1", "0", "other")));
    }

    [Fact]
    public void ClipboardHistoryDedupesAndCaps()
    {
        var history = new ClipboardHistory();
        var now = DateTime.Now;
        Assert.True(history.Add("a", null, now));
        Assert.False(history.Add("a", null, now));
        Assert.False(history.Add("  ", null, now));
        history.Add("b", null, now);
        history.Add("a", null, now);
        Assert.Equal(new[] { "a", "b" }, history.Items.Select(i => i.Text));
        for (var i = 0; i < 40; i++) history.Add("x" + i, null, now);
        Assert.Equal(ClipboardHistory.Capacity, history.Items.Count);
        Assert.Equal("x39", history.Items[0].Text);
    }

    [Fact]
    public void FormatsSystemNumbers()
    {
        Assert.Equal("512 B/s", SystemFormat.Rate(512));
        Assert.Equal("1.5 MB/s", SystemFormat.Rate(1.5 * 1024 * 1024));
        Assert.Equal("7.8 GB", SystemFormat.Size(7.8 * 1024 * 1024 * 1024));
        Assert.Equal(0.75, SystemFormat.CpuUsage(100, 1000, 125, 1100), 3);
        Assert.Equal(0, SystemFormat.CpuUsage(1, 1, 1, 1));
    }

    [Fact]
    public void ShortcutsNormalizeTargets()
    {
        Assert.Equal("https://github.com", IslandShortcut.NormalizeTarget(" github.com "));
        Assert.Equal("spotify:", IslandShortcut.NormalizeTarget("spotify:"));
        Assert.Equal(@"C:\Windows\notepad.exe", IslandShortcut.NormalizeTarget(@"C:\Windows\notepad.exe"));
        Assert.Equal("github.com", IslandShortcut.DefaultName("https://www.github.com/x"));
        Assert.Equal("notepad", IslandShortcut.DefaultName(@"C:\Windows\notepad.exe"));
    }

    [Fact]
    public void ThemesHaveColors()
    {
        foreach (var theme in Enum.GetValues<IslandTheme>())
        {
            var (top, bottom) = theme.Colors("#FF0000");
            Assert.NotNull(HexColor.Parse(top));
            Assert.NotNull(HexColor.Parse(bottom));
        }
        Assert.Equal("#800000", IslandThemeInfo.Darken("#FF0000", 0.5));
    }

    [Fact]
    public void AlignsTranslations()
    {
        Assert.Equal(new[] { "hola", "" }, ClaudeAssistant.AlignTranslations("""{"translations":["hola"]}""", 2));
        Assert.Equal(new[] { "a" }, ClaudeAssistant.AlignTranslations("""{"translations":["a","b"]}""", 1));
        Assert.Throws<ClaudeException>(() => ClaudeAssistant.AlignTranslations("nope", 1));
    }

    [Fact]
    public async Task AskWithoutKeyExplainsWhatToDo()
    {
        var error = await Assert.ThrowsAsync<ClaudeException>(() => ClaudeAssistant.AskAsync("", new[] { new ChatTurn(true, "hi") }));
        Assert.Contains("API key", error.Message);
    }
}

public class UpdateTests
{
    private const string Reply = """
    {"tag_name":"v1.0.3","html_url":"https://github.com/x/y/releases/tag/v1.0.3","draft":false,"prerelease":false,"body":"### Fixed\n- Things",
     "assets":[{"name":"NotchIsland-Windows-1.0.3-win-x64.zip","browser_download_url":"https://example.com/x64.zip"},
               {"name":"NotchIsland-Windows-1.0.3-win-arm64.zip","browser_download_url":"https://example.com/arm64.zip"},
               {"name":"NotchIsland-1.0.3.dmg","browser_download_url":"https://example.com/mac.dmg"}]}
    """;

    [Fact]
    public void ReadsTheLatestRelease()
    {
        var update = Updates.Parse(Reply)!;
        Assert.Equal("1.0.3", update.Version);
        Assert.Contains("Things", update.Notes);
        Assert.Equal("NotchIsland-Windows-1.0.3-win-arm64.zip", Updates.WindowsAsset(update, "arm64"));
        Assert.Null(Updates.WindowsAsset(update, "x86"));
        Assert.Null(Updates.Parse("not json"));
        Assert.Null(Updates.Parse("""{"tag_name":"v2","draft":true}"""));
    }

    [Fact]
    public void ComparesVersions()
    {
        Assert.True(Updates.IsNewer("1.0.10", "1.0.9"));
        Assert.True(Updates.IsNewer("v1.1", "1.0.9"));
        Assert.False(Updates.IsNewer("1.0.2", "1.0.2.0"));
        Assert.False(Updates.IsNewer("1.0.1", "1.0.2"));
        Assert.False(Updates.IsNewer("latest", "1.0.2"));
        Assert.True(Updates.IsNewer("1.0.3", "1.0.2-dev"));
    }
}

public class RemoteProtocolTests
{
    private static readonly byte[] Secret = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
    private static readonly byte[] PhoneId = Enumerable.Range(100, 16).Select(i => (byte)i).ToArray();

    [Fact]
    public void OpensWhatThePhoneAppSealed()
    {
        // Made by remote/public/protocol.js with the same secret and phone id.
        var message = Convert.FromBase64String("ZGVmZ2hpamtsbW5vcHFyc0dro/zA3IUKABikQaK2zf4WjejC2p8baCUlWloju0GPr56zELUWbDMRyfEDPeGaG1r4SSR64QnNYopzicRDjmB4+eqaPJ8=");
        var opened = RemoteProtocol.Open(RemoteProtocol.Key(Secret), message, RemoteProtocol.ToLaptop)!;
        Assert.Equal(RemoteProtocol.TypeJson, opened.Type);
        Assert.Equal(1u, opened.Seq);
        Assert.Equal("hello", opened.Json.GetProperty("t").GetString());
        Assert.Equal("iPhone", opened.Json.GetProperty("name").GetString());
        // The wrong direction or key doesn't open.
        Assert.Null(RemoteProtocol.Open(RemoteProtocol.Key(Secret), message, RemoteProtocol.ToPhone));
        Assert.Null(RemoteProtocol.Open(RemoteProtocol.Key(new byte[32]), message, RemoteProtocol.ToLaptop));
        Assert.Equal("qlDy848h7wYyVL9m29NzPg", RemoteProtocol.RoomId("AAECAwQFBgcICQoLDA0ODw"));
    }

    [Fact]
    public void SealsAndRejectsReplays()
    {
        var key = RemoteProtocol.Key(Secret);
        var session = new RemoteSession();
        var first = RemoteProtocol.Open(key, RemoteProtocol.Seal(key, PhoneId, RemoteProtocol.ToLaptop, 0, session.Token, 5, "{}"u8), RemoteProtocol.ToLaptop)!;
        Assert.True(session.Accept(first));
        Assert.False(session.Accept(first));
        var old = RemoteProtocol.Open(key, RemoteProtocol.Seal(key, PhoneId, RemoteProtocol.ToLaptop, 0, new byte[8], 9, "{}"u8), RemoteProtocol.ToLaptop)!;
        Assert.False(session.Accept(old));
        var chunk = RemoteProtocol.ParseChunk(RemoteProtocol.ChunkPayload(7, 1L << 33, [1, 2, 3]));
        Assert.Equal((7u, 1L << 33), (chunk.Id, chunk.Offset));
        Assert.Equal(new byte[] { 1, 2, 3 }, chunk.Data);
    }

    [Fact]
    public void PairingLinksAndPaths()
    {
        var link = RemoteProtocol.PairingLink("https://relay.example/", "AAECAwQFBgcICQoLDA0ODw", Secret, "Fahim's PC");
        Assert.Matches(@"^https://relay\.example/#pair=AAECAwQFBgcICQoLDA0ODw\.[A-Za-z0-9_-]{43}\.[A-Za-z0-9_-]+$", link);
        Assert.Equal("wss://relay.example/room/qlDy848h7wYyVL9m29NzPg?role=laptop", RemoteProtocol.RoomUrl("https://relay.example", "AAECAwQFBgcICQoLDA0ODw"));
        var home = Path.Combine(Path.GetTempPath(), "home");
        Assert.True(RemoteProtocol.IsInside(home, Path.Combine(home, "Documents", "a.txt"), true));
        Assert.True(RemoteProtocol.IsInside(home, home, true));
        Assert.False(RemoteProtocol.IsInside(home, Path.Combine(home, "..", "other"), true));
        Assert.False(RemoteProtocol.IsInside(home, home + "2", true));
        Assert.Equal("evil.txt", RemoteProtocol.UniqueName(Path.GetTempPath(), "../../evil.txt"));
    }
}

public class RemoteIslandTests
{
    [Fact]
    public void AConnectedPhoneAlwaysShows()
    {
        Assert.Equal(ClosedActivity.Remote, ClosedActivityInfo.Pick(null, false, true, true, true, true, true, true, true, true, remoteConnected: true));
        Assert.Equal(ClosedActivity.Charging, ClosedActivityInfo.Pick(ClosedActivity.Charging, true, false, false, false, false, false, false, remoteConnected: true));
    }
}
