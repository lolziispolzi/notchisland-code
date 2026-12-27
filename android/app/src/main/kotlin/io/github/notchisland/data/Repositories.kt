package io.github.notchisland.data

import android.Manifest
import android.annotation.SuppressLint
import android.content.BroadcastReceiver
import android.content.ContentUris
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.location.Geocoder
import android.location.Location
import android.location.LocationManager
import android.net.Uri
import android.os.BatteryManager
import android.os.Build
import android.os.Environment
import android.provider.CalendarContract
import android.provider.MediaStore
import android.provider.OpenableColumns
import android.webkit.MimeTypeMap
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import io.github.notchisland.core.CalendarEvent
import io.github.notchisland.core.CalendarLogic
import io.github.notchisland.core.ChatTurn
import io.github.notchisland.core.ClaudeAssistant
import io.github.notchisland.core.ClaudeException
import io.github.notchisland.core.MeetingLink
import io.github.notchisland.core.ScoreAlert
import io.github.notchisland.core.TimerMode
import io.github.notchisland.core.TimerState
import io.github.notchisland.core.Espn
import io.github.notchisland.core.Game
import io.github.notchisland.core.GameState
import io.github.notchisland.core.LoadState
import io.github.notchisland.core.LrcLib
import io.github.notchisland.core.Lrc
import io.github.notchisland.core.LyricLine
import io.github.notchisland.core.Lyrics
import io.github.notchisland.core.Note
import io.github.notchisland.core.NoteColor
import io.github.notchisland.core.NotesLogic
import io.github.notchisland.core.OpenMeteo
import io.github.notchisland.core.SavedTeam
import io.github.notchisland.core.ShelfLogic
import io.github.notchisland.core.SportsLeague
import io.github.notchisland.core.SportsSnapshot
import io.github.notchisland.core.Track
import io.github.notchisland.core.WeatherLocation
import io.github.notchisland.core.WeatherSnapshot
import io.github.notchisland.core.WidgetKind
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.json.Json
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId
import kotlin.coroutines.resume

/** Small HTTP helper. Returns null for 404 and throws for other failures. */
object Http {
    suspend fun get(url: String, headers: Map<String, String> = emptyMap()): String? = withContext(Dispatchers.IO) {
        val connection = URL(url).openConnection() as HttpURLConnection
        try {
            connection.connectTimeout = 15_000
            connection.readTimeout = 20_000
            connection.setRequestProperty("User-Agent", "NotchIsland/0.1 (Android)")
            headers.forEach { (k, v) -> connection.setRequestProperty(k, v) }
            when (val code = connection.responseCode) {
                404 -> null
                in 200..299 -> connection.inputStream.bufferedReader().use { it.readText() }
                else -> throw IOException("HTTP $code")
            }
        } finally {
            connection.disconnect()
        }
    }

    /** POST JSON; returns (status, body). */
    suspend fun postJson(url: String, body: String, headers: Map<String, String>): Pair<Int, String> = withContext(Dispatchers.IO) {
        val connection = URL(url).openConnection() as HttpURLConnection
        try {
            connection.requestMethod = "POST"
            connection.doOutput = true
            connection.connectTimeout = 15_000
            connection.readTimeout = 120_000
            connection.setRequestProperty("content-type", "application/json")
            headers.forEach { (k, v) -> connection.setRequestProperty(k, v) }
            connection.outputStream.use { it.write(body.toByteArray()) }
            val code = connection.responseCode
            val stream = if (code in 200..299) connection.inputStream else connection.errorStream
            code to (stream?.bufferedReader()?.use { it.readText() } ?: "")
        } finally {
            connection.disconnect()
        }
    }
}

// MARK: - Lyrics

data class LyricsState(
    val lyrics: Lyrics? = null,
    val load: LoadState = LoadState.Idle,
    val notFound: Boolean = false,
    /** Claude's translation of each line, when translation is on. */
    val translations: List<String>? = null,
    val translationError: String? = null,
)

/** Finds lyrics for the current song (LRCLIB) and tracks which line is being sung. */
class LyricsRepository(
    private val context: Context,
    private val scope: CoroutineScope,
    private val settings: SettingsStore,
    private val media: MediaRepository,
) {
    private val translationCache = HashMap<String, List<String>>()
    private var translateJob: Job? = null
    private val state = MutableStateFlow(LyricsState())
    val flow: StateFlow<LyricsState> = state.asStateFlow()
    private val cache = HashMap<String, Lyrics>()
    private val missing = HashSet<String>()
    private var currentKey: String? = null
    private var job: Job? = null

    init {
        scope.launch {
            media.flow.map { it.track }.distinctUntilChanged().collect { load(it) }
        }
        scope.launch {
            settings.flow.map { it.lyricsEnabled }.distinctUntilChanged().collect {
                currentKey = null
                load(media.value.track)
            }
        }
        scope.launch {
            settings.flow.map { it.translateLyrics to it.translationLanguage }.distinctUntilChanged().collect { translate() }
        }
        scope.launch {
            flow.map { it.lyrics }.distinctUntilChanged().collect { translate() }
        }
    }

    /** Asks Claude for a translation of the whole song once, then shows it under each line. */
    private fun translate() {
        translateJob?.cancel()
        val lyrics = state.value.lyrics
        val language = settings.value.translationLanguage.trim()
        val key = currentKey
        if (state.value.translations != null || state.value.translationError != null) {
            state.value = state.value.copy(translations = null, translationError = null)
        }
        if (!settings.value.translateLyrics || lyrics == null || language.isEmpty() || key == null) return
        val lines = if (lyrics.isSynced) lyrics.synced.map { it.text } else lyrics.plain
        if (lines.isEmpty()) return
        val cacheKey = "$key|$language"
        translationCache[cacheKey]?.let {
            state.value = state.value.copy(translations = it)
            return
        }
        val apiKey = ApiKeyStore.load(context)
        if (apiKey == null) {
            state.value = state.value.copy(translationError = "Add your Anthropic API key in NotchIsland's Claude settings to translate lyrics.")
            return
        }
        translateJob = scope.launch {
            val result = runCatching { withContext(Dispatchers.IO) { ClaudeAssistant.translate(apiKey, lines, language) } }
            if (currentKey != key) return@launch
            result.onSuccess {
                if (translationCache.size > 100) translationCache.clear()
                translationCache[cacheKey] = it
                state.value = state.value.copy(translations = it)
            }.onFailure { e ->
                if (e is kotlinx.coroutines.CancellationException) return@onFailure
                state.value = state.value.copy(translationError = (e as? ClaudeException)?.message ?: "Couldn't translate this song.")
            }
        }
    }

    /** Index of the line being sung now, after the user's timing offset. */
    fun currentIndex(elapsed: Double): Int? {
        val lines = state.value.lyrics?.synced ?: return null
        return Lrc.index(elapsed + settings.value.lyricsOffset, lines)
    }

    fun currentLine(elapsed: Double): LyricLine? = currentIndex(elapsed)?.let { state.value.lyrics?.synced?.get(it) }

    fun retry() {
        currentKey = null
        load(media.value.track)
    }

    private fun load(track: Track?) {
        if (!settings.value.lyricsEnabled || track == null || track.title.isEmpty()) {
            job?.cancel()
            currentKey = null
            state.value = LyricsState()
            return
        }
        val key = track.key
        if (key == currentKey) return
        job?.cancel()
        currentKey = key
        val cached = cache[key]
        if (cached != null || key in missing) {
            state.value = LyricsState(cached, LoadState.Idle, cached == null)
            return
        }
        state.value = LyricsState(load = LoadState.Loading)
        job = scope.launch {
            val (outcome, lyrics) = withContext(Dispatchers.IO) {
                LrcLib.fetch(track) { url -> kotlinx.coroutines.runBlocking { Http.get(url, mapOf("User-Agent" to LrcLib.USER_AGENT)) } }
            }
            if (currentKey != key) return@launch
            state.value = when (outcome) {
                LrcLib.Outcome.Found -> {
                    if (cache.size > 200) cache.clear()
                    cache[key] = lyrics!!
                    LyricsState(lyrics)
                }
                LrcLib.Outcome.NotFound -> {
                    missing += key
                    LyricsState(notFound = true)
                }
                LrcLib.Outcome.Failed -> LyricsState(load = LoadState.Failed("Couldn't load lyrics."))
            }
        }
    }
}

// MARK: - Weather

data class WeatherState(val snapshot: WeatherSnapshot? = null, val load: LoadState = LoadState.Idle, val needsLocation: Boolean = false)

/** Forecast for your location or the city picked in Settings (Open-Meteo). Refreshes when stale. */
class WeatherRepository(private val context: Context, private val scope: CoroutineScope, private val settings: SettingsStore) {
    private val state = MutableStateFlow(WeatherState())
    val flow: StateFlow<WeatherState> = state.asStateFlow()
    private var lastFetch = 0L

    init {
        scope.launch {
            settings.flow.map { Triple(it.temperatureUnit, it.useCurrentLocation, it.manualLocation) }
                .distinctUntilChanged().collect {
                    lastFetch = 0
                    if (state.value.snapshot != null || state.value.needsLocation) refresh()
                }
        }
    }

    fun refreshIfStale() {
        if (System.currentTimeMillis() - lastFetch < 15 * 60_000) return
        refresh()
    }

    fun refresh() {
        if (state.value.load == LoadState.Loading) return
        state.value = state.value.copy(load = LoadState.Loading)
        scope.launch {
            val location = resolveLocation()
            if (location == null) {
                state.value = WeatherState(needsLocation = true)
                return@launch
            }
            try {
                val unit = settings.value.temperatureUnit
                val text = Http.get(OpenMeteo.forecastUrl(location.latitude, location.longitude, unit)) ?: throw IOException()
                state.value = WeatherState(OpenMeteo.snapshot(text, location.name, unit))
                lastFetch = System.currentTimeMillis()
            } catch (e: Exception) {
                state.value = state.value.copy(load = LoadState.Failed("Couldn't load the weather."))
            }
        }
    }

    suspend fun search(query: String): List<WeatherLocation> {
        val trimmed = query.trim()
        if (trimmed.isEmpty()) return emptyList()
        return OpenMeteo.locations(Http.get(OpenMeteo.geocodingUrl(trimmed)) ?: return emptyList())
    }

    val hasLocationPermission: Boolean
        get() = ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_COARSE_LOCATION) == PackageManager.PERMISSION_GRANTED

    private suspend fun resolveLocation(): WeatherLocation? {
        if (settings.value.useCurrentLocation && hasLocationPermission) {
            currentLocation()?.let { here ->
                val name = placeName(here) ?: "Current Location"
                return WeatherLocation(name, null, here.latitude, here.longitude)
            }
        }
        return settings.value.manualLocation
    }

    @SuppressLint("MissingPermission")
    private suspend fun currentLocation(): Location? {
        val manager = context.getSystemService(LocationManager::class.java) ?: return null
        val providers = listOf(LocationManager.NETWORK_PROVIDER, LocationManager.GPS_PROVIDER, LocationManager.PASSIVE_PROVIDER)
            .filter { runCatching { manager.isProviderEnabled(it) }.getOrDefault(false) }
        // A recent fix is plenty for weather.
        providers.mapNotNull { runCatching { manager.getLastKnownLocation(it) }.getOrNull() }
            .maxByOrNull { it.time }
            ?.takeIf { System.currentTimeMillis() - it.time < 60 * 60_000 }
            ?.let { return it }
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R || providers.isEmpty()) return null
        return withTimeoutOrNull(15_000) {
            suspendCancellableCoroutine { continuation ->
                manager.getCurrentLocation(providers.first(), null, context.mainExecutor) { continuation.resume(it) }
            }
        }
    }

    private suspend fun placeName(location: Location): String? = withContext(Dispatchers.IO) {
        runCatching {
            @Suppress("DEPRECATION")
            Geocoder(context).getFromLocation(location.latitude, location.longitude, 1)?.firstOrNull()
                ?.let { it.locality ?: it.subAdminArea ?: it.adminArea }
        }.getOrNull()
    }
}

// MARK: - Sports

data class SportsState(
    val snapshot: SportsSnapshot? = null,
    val load: LoadState = LoadState.Idle,
    val allTeams: List<SavedTeam> = emptyList(),
    val teamsLoad: LoadState = LoadState.Idle,
)

/** Follows your team across every competition (ESPN). Refreshes on open, every minute while live. */
class SportsRepository(private val scope: CoroutineScope, private val settings: SettingsStore) {
    private val state = MutableStateFlow(SportsState())
    val flow: StateFlow<SportsState> = state.asStateFlow()

    /** Called with "HOM scores! · …", kick-off and final whistle for the followed game. */
    var onAlert: ((String) -> Unit)? = null
    private var lastFetch = 0L
    private var followUp: Job? = null

    init {
        scope.launch {
            settings.flow.map { it.favoriteTeam }.distinctUntilChanged().collect {
                state.value = state.value.copy(snapshot = null)
                lastFetch = 0
                if (it != null) refresh()
            }
        }
    }

    fun refreshIfStale() {
        val maxAge = if (state.value.snapshot?.featured?.state == GameState.Live) 60_000 else 300_000
        if (System.currentTimeMillis() - lastFetch < maxAge) return
        refresh()
    }

    fun refresh() {
        val team = settings.value.favoriteTeam ?: return
        if (state.value.load == LoadState.Loading) return
        state.value = state.value.copy(load = LoadState.Loading)
        scope.launch {
            try {
                val league = team.league ?: SportsLeague.Nba
                val games = fetchGames(league, team.id)
                if (settings.value.favoriteTeam?.id == team.id) {
                    val before = state.value.snapshot?.featured
                    state.value = state.value.copy(snapshot = SportsSnapshot.make(games, Instant.now()), load = LoadState.Idle)
                    if (settings.value.scoreAlerts) ScoreAlert.detect(before, state.value.snapshot?.featured)?.let { onAlert?.invoke(it) }
                    lastFetch = System.currentTimeMillis()
                }
            } catch (e: Exception) {
                state.value = state.value.copy(load = LoadState.Failed("Couldn't load scores."))
            }
            scheduleFollowUp()
        }
    }

    /** Loads every league's teams once, for search. */
    fun loadAllTeams() {
        if (state.value.allTeams.isNotEmpty() || state.value.teamsLoad == LoadState.Loading) return
        state.value = state.value.copy(teamsLoad = LoadState.Loading)
        scope.launch {
            val lists = SportsLeague.entries.map { league ->
                async { runCatching { Espn.teams(Http.get(Espn.teamsUrl(league)) ?: "{}", league) }.getOrDefault(emptyList()) }
            }.awaitAll()
            val merged = Espn.merge(lists.flatten())
            state.value = state.value.copy(
                allTeams = merged,
                teamsLoad = if (merged.isEmpty()) LoadState.Failed("Couldn't load teams.") else LoadState.Idle,
            )
        }
    }

    fun search(query: String): List<SavedTeam> = Espn.search(query, state.value.allTeams)

    private suspend fun fetchGames(league: SportsLeague, teamId: String): List<Game> {
        val games = mutableListOf<Game>()
        var anySucceeded = false
        for (url in Espn.scheduleUrls(league, teamId)) {
            val text = runCatching { Http.get(url) }.getOrNull() ?: continue
            games += runCatching { Espn.games(text) }.getOrNull() ?: continue
            anySucceeded = true
        }
        if (!anySucceeded) throw IOException("No schedule loaded")
        // Games without a competition name are in the team's own league.
        return Espn.deduplicated(games).map { if (it.competition == null) it.copy(competition = league.title) else it }
    }

    private fun scheduleFollowUp() {
        followUp?.cancel()
        if (!settings.value.isVisible(WidgetKind.Sports)) return
        val game = state.value.snapshot?.featured ?: return
        val delayMillis = when (game.state) {
            GameState.Live -> 60_000L
            GameState.Pre -> {
                val until = game.date.toEpochMilli() - System.currentTimeMillis()
                if (until in -3_600_000L..86_400_000L) until.coerceAtLeast(0) + 30_000 else return
            }
            GameState.Post -> return
        }
        followUp = scope.launch {
            delay(delayMillis)
            refresh()
        }
    }
}

// MARK: - Calendar

data class CalendarState(val events: List<CalendarEvent> = emptyList(), val headsUp: CalendarEvent? = null, val hasAccess: Boolean = false)

/** Your phone's calendars (Google, Outlook, Samsung…) through Android's calendar provider. */
class CalendarRepository(private val context: Context, private val scope: CoroutineScope, private val settings: SettingsStore) {
    private val state = MutableStateFlow(CalendarState())
    val flow: StateFlow<CalendarState> = state.asStateFlow()

    private var watching = false

    init {
        scope.launch {
            while (true) {
                reload()
                delay(60_000)
            }
        }
        watchForChanges()
    }

    /**
     * Reloads when an event changes. Android refuses (and would stop the app) until calendar
     * access is allowed, so this waits for it; reload() tries again once it's granted.
     */
    private fun watchForChanges() {
        if (watching || !hasAccess) return
        watching = runCatching {
            context.contentResolver.registerContentObserver(CalendarContract.Events.CONTENT_URI, true,
                object : android.database.ContentObserver(android.os.Handler(android.os.Looper.getMainLooper())) {
                    override fun onChange(selfChange: Boolean) = reload()
                })
        }.isSuccess
    }

    val hasAccess: Boolean
        get() = ContextCompat.checkSelfPermission(context, Manifest.permission.READ_CALENDAR) == PackageManager.PERMISSION_GRANTED

    fun reload() {
        if (!hasAccess) {
            state.value = CalendarState()
            return
        }
        watchForChanges()
        scope.launch {
            val events = withContext(Dispatchers.IO) { runCatching { query() }.getOrDefault(emptyList()) }
            val now = LocalDateTime.now()
            val upcoming = CalendarLogic.upcoming(events, now)
            state.value = CalendarState(upcoming, CalendarLogic.headsUp(upcoming, now, settings.value.eventHeadsUpMinutes), true)
        }
    }

    /** Events from now through the next 7 days, from every calendar on the phone. */
    private fun query(): List<CalendarEvent> {
        val start = System.currentTimeMillis() - 24 * 3600_000L
        val end = System.currentTimeMillis() + 8 * 24 * 3600_000L
        val uri = CalendarContract.Instances.CONTENT_URI.buildUpon().also {
            ContentUris.appendId(it, start)
            ContentUris.appendId(it, end)
        }.build()
        val projection = arrayOf(
            CalendarContract.Instances.EVENT_ID,
            CalendarContract.Instances.TITLE,
            CalendarContract.Instances.BEGIN,
            CalendarContract.Instances.END,
            CalendarContract.Instances.ALL_DAY,
            CalendarContract.Instances.EVENT_LOCATION,
            CalendarContract.Instances.DISPLAY_COLOR,
            CalendarContract.Instances.DESCRIPTION,
        )
        val result = mutableListOf<CalendarEvent>()
        context.contentResolver.query(uri, projection, null, null, CalendarContract.Instances.BEGIN + " ASC")?.use { c ->
            while (c.moveToNext()) {
                val allDay = c.getInt(4) == 1
                // All-day events are stored in UTC midnight.
                val zone = if (allDay) ZoneId.of("UTC") else ZoneId.systemDefault()
                result += CalendarEvent(
                    id = c.getLong(0),
                    title = c.getString(1) ?: "Untitled",
                    start = LocalDateTime.ofInstant(Instant.ofEpochMilli(c.getLong(2)), zone),
                    end = LocalDateTime.ofInstant(Instant.ofEpochMilli(c.getLong(3)), zone),
                    isAllDay = allDay,
                    location = c.getString(5)?.takeIf { it.isNotBlank() },
                    color = if (c.isNull(6)) 0xFFFF9F0A.toInt() else c.getInt(6),
                    meetingUrl = MeetingLink.find(c.getString(5), c.getString(7)),
                )
            }
        }
        return result
    }

    /** Opens the phone's calendar app on a new event starting at the next whole hour. */
    fun newEvent() {
        val start = CalendarLogic.nextHour(LocalDateTime.now()).atZone(ZoneId.systemDefault()).toInstant().toEpochMilli()
        val intent = Intent(Intent.ACTION_INSERT, CalendarContract.Events.CONTENT_URI)
            .putExtra(CalendarContract.EXTRA_EVENT_BEGIN_TIME, start)
            .putExtra(CalendarContract.EXTRA_EVENT_END_TIME, start + 3600_000L)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        runCatching { context.startActivity(intent) }
    }

    fun open(event: CalendarEvent) {
        val intent = Intent(Intent.ACTION_VIEW, ContentUris.withAppendedId(CalendarContract.Events.CONTENT_URI, event.id))
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        runCatching { context.startActivity(intent) }
    }
}

// MARK: - Notes

data class NotesState(val notes: List<Note> = emptyList(), val selectedId: String? = null) {
    val selected: Note? get() = notes.firstOrNull { it.id == selectedId }
}

/** Sticky notes, saved as JSON in the app's private files. Notes never leave the phone. */
class NotesRepository(private val file: File) {
    private val json = Json { ignoreUnknownKeys = true }
    private val state = MutableStateFlow(load())
    val flow: StateFlow<NotesState> = state.asStateFlow()

    private fun load(): NotesState {
        val notes = runCatching { json.decodeFromString(ListSerializer(Note.serializer()), file.readText()) }.getOrDefault(emptyList())
        val sorted = NotesLogic.sorted(notes)
        return NotesState(sorted, sorted.firstOrNull()?.id)
    }

    fun add(): Note {
        val note = Note()
        val notes = state.value.notes.toMutableList()
        notes.add(notes.count { it.isPinned }, note)
        save(NotesState(notes, note.id))
        return note
    }

    fun select(id: String) {
        state.value = state.value.copy(selectedId = id)
    }

    fun updateText(id: String, text: String) = update(id, resort = false) { it.copy(text = text, updatedAt = System.currentTimeMillis()) }
    fun setColor(id: String, color: NoteColor) = update(id, resort = false) { it.copy(color = color) }
    fun togglePin(id: String) = update(id, resort = true) { it.copy(isPinned = !it.isPinned) }

    fun delete(id: String) {
        val notes = state.value.notes
        val index = notes.indexOfFirst { it.id == id }
        if (index < 0) return
        val remaining = notes.filterNot { it.id == id }
        val selected = if (state.value.selectedId == id) remaining.getOrNull(index.coerceAtMost(remaining.size - 1))?.id else state.value.selectedId
        save(NotesState(remaining, selected))
    }

    private fun update(id: String, resort: Boolean, change: (Note) -> Note) {
        var notes = state.value.notes.map { if (it.id == id) change(it) else it }
        if (resort) notes = NotesLogic.sorted(notes)
        save(state.value.copy(notes = notes))
    }

    private fun save(next: NotesState) {
        state.value = next
        runCatching {
            file.parentFile?.mkdirs()
            file.writeText(json.encodeToString(ListSerializer(Note.serializer()), next.notes))
        }
    }
}

// MARK: - Battery

data class BatteryState(val percent: Int? = null, val isCharging: Boolean = false) {
    val isLow: Boolean get() = (percent ?: 100) <= 20 && !isCharging
}

class BatteryRepository(context: Context) {
    private val state = MutableStateFlow(BatteryState())
    val flow: StateFlow<BatteryState> = state.asStateFlow()
    /** Called when the charger is plugged in. */
    var onPluggedIn: () -> Unit = {}

    private val receiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) = read(intent)
    }

    init {
        ContextCompat.registerReceiver(context, receiver, IntentFilter(Intent.ACTION_BATTERY_CHANGED), ContextCompat.RECEIVER_NOT_EXPORTED)
            ?.let(::read)
    }

    private fun read(intent: Intent) {
        val level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1)
        val scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, 100)
        val status = intent.getIntExtra(BatteryManager.EXTRA_STATUS, -1)
        val charging = status == BatteryManager.BATTERY_STATUS_CHARGING || status == BatteryManager.BATTERY_STATUS_FULL
        val wasCharging = state.value.isCharging
        state.value = BatteryState(if (level >= 0) level * 100 / scale.coerceAtLeast(1) else null, charging)
        if (charging && !wasCharging && state.value.percent != null) onPluggedIn()
    }
}

// MARK: - Drop zone

data class ShelfItem(val file: File) {
    val name: String get() = file.name
    val mimeType: String
        get() = MimeTypeMap.getSingleton().getMimeTypeFromExtension(file.extension.lowercase()) ?: "application/octet-stream"
}

data class ShelfState(val items: List<ShelfItem> = emptyList(), val busy: Boolean = false, val message: String? = null)

/**
 * The drop zone: files shared to NotchIsland (or picked from the island) wait here until
 * you share, open or save them. Android shares files as temporary links, so they're copied in.
 */
class ShelfRepository(private val context: Context, private val scope: CoroutineScope, private val settings: SettingsStore) {
    private val folder = File(context.filesDir, "shelf").apply { mkdirs() }
    private val state = MutableStateFlow(ShelfState(scan()))
    val flow: StateFlow<ShelfState> = state.asStateFlow()

    private fun scan() = folder.listFiles()?.sortedBy { it.lastModified() }?.map(::ShelfItem) ?: emptyList()

    fun add(uris: List<Uri>) {
        if (uris.isEmpty()) return
        scope.launch {
            withContext(Dispatchers.IO) {
                for (uri in uris) runCatching {
                    val name = ShelfLogic.uniqueName(displayName(uri)) { File(folder, it).exists() }
                    context.contentResolver.openInputStream(uri)?.use { input ->
                        File(folder, name).outputStream().use { input.copyTo(it) }
                    }
                }
            }
            state.value = ShelfState(scan(), message = "Added ${ShelfLogic.countLabel(uris.size)}")
            clearMessageLater()
        }
    }

    private fun displayName(uri: Uri): String {
        context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
            if (c.moveToFirst() && !c.isNull(0)) return c.getString(0)
        }
        return uri.lastPathSegment?.substringAfterLast('/') ?: "file"
    }

    fun remove(item: ShelfItem) {
        item.file.delete()
        state.value = state.value.copy(items = scan())
    }

    fun clear() {
        folder.listFiles()?.forEach { it.delete() }
        state.value = ShelfState()
    }

    private fun uriFor(item: ShelfItem): Uri = FileProvider.getUriForFile(context, "${context.packageName}.files", item.file)

    /** Opens Android's share sheet for every item (Quick Share, Drive, Messages, email…). */
    fun shareAll() {
        val items = state.value.items
        if (items.isEmpty()) return
        val uris = ArrayList(items.map(::uriFor))
        val intent = if (uris.size == 1) {
            Intent(Intent.ACTION_SEND).setType(items[0].mimeType).putExtra(Intent.EXTRA_STREAM, uris[0])
        } else {
            Intent(Intent.ACTION_SEND_MULTIPLE).setType("*/*").putParcelableArrayListExtra(Intent.EXTRA_STREAM, uris)
        }
        intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        context.startActivity(Intent.createChooser(intent, "Share").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_GRANT_READ_URI_PERMISSION))
    }

    fun open(item: ShelfItem) {
        val intent = Intent(Intent.ACTION_VIEW).setDataAndType(uriFor(item), item.mimeType)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        runCatching { context.startActivity(intent) }
    }

    /** Copies every item to Downloads/NotchIsland. */
    fun saveAllToDownloads() {
        val items = state.value.items
        if (items.isEmpty()) return
        scope.launch {
            state.value = state.value.copy(busy = true)
            val saved = withContext(Dispatchers.IO) { items.count { saveToDownloads(it) } }
            if (settings.value.removeAfterSaving) items.forEach { it.file.delete() }
            val failed = items.size - saved
            state.value = ShelfState(scan(), message = if (failed == 0) "Saved ${ShelfLogic.countLabel(saved)} to Downloads" else "${ShelfLogic.countLabel(failed)} couldn't be saved")
            clearMessageLater()
        }
    }

    private fun saveToDownloads(item: ShelfItem): Boolean = runCatching {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            val values = ContentValues().apply {
                put(MediaStore.Downloads.DISPLAY_NAME, item.name)
                put(MediaStore.Downloads.MIME_TYPE, item.mimeType)
                put(MediaStore.Downloads.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/NotchIsland")
            }
            val uri = context.contentResolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values) ?: return false
            context.contentResolver.openOutputStream(uri)?.use { out -> item.file.inputStream().use { it.copyTo(out) } }
            true
        } else {
            // Android 8 and 9 need a storage permission for Downloads: share instead.
            false
        }
    }.getOrDefault(false)

    private fun clearMessageLater() {
        scope.launch {
            delay(3000)
            state.value = state.value.copy(message = null)
        }
    }
}

// MARK: - Timer

/** Timer, stopwatch and focus sessions. Ticks while running; buzzes and notifies when one ends. */
class TimerRepository(private val context: Context, private val scope: CoroutineScope, private val settings: SettingsStore) {
    private val state = MutableStateFlow(TimerState().withMinutes(settings.value.timerMinutes))
    val flow: StateFlow<TimerState> = state.asStateFlow()
    private var ticker: Job? = null

    /** Called with "Time's up" and similar when a countdown ends. */
    var onFinished: ((String) -> Unit)? = null

    private fun now() = System.currentTimeMillis()

    fun startPause() {
        state.value = if (state.value.running) state.value.pause(now()) else state.value.start(now())
        updateTicker()
    }

    fun reset() {
        val current = state.value
        state.value = if (current.mode == TimerMode.Focus)
            TimerState().withMode(TimerMode.Focus, settings.value.timerMinutes, settings.value.focusMinutes).copy(sessions = current.sessions)
        else current.reset()
        updateTicker()
    }

    fun setMode(mode: TimerMode) {
        if (mode == state.value.mode) return
        state.value = state.value.withMode(mode, settings.value.timerMinutes, settings.value.focusMinutes)
        updateTicker()
    }

    fun addMinutes(delta: Int) {
        val current = state.value
        if (!current.isIdle || current.mode != TimerMode.Timer) return
        val minutes = ((current.duration / 60).toInt() + delta).coerceIn(1, 600)
        settings.update { it.copy(timerMinutes = minutes) }
        state.value = current.withMinutes(minutes)
    }

    private fun updateTicker() {
        ticker?.cancel()
        if (!state.value.running) return
        ticker = scope.launch {
            while (true) {
                delay(500)
                val (next, message) = state.value.tick(now(), settings.value.focusMinutes, settings.value.breakMinutes)
                if (message != null) {
                    state.value = next
                    finished(message)
                    if (!next.running) break
                }
            }
        }
    }

    private fun finished(message: String) {
        onFinished?.invoke(message)
        runCatching {
            val vibrator = if (Build.VERSION.SDK_INT >= 31) {
                (context.getSystemService(Context.VIBRATOR_MANAGER_SERVICE) as android.os.VibratorManager).defaultVibrator
            } else {
                @Suppress("DEPRECATION") context.getSystemService(Context.VIBRATOR_SERVICE) as android.os.Vibrator
            }
            vibrator.vibrate(android.os.VibrationEffect.createWaveform(longArrayOf(0, 300, 150, 300), -1))
        }
        runCatching {
            val manager = context.getSystemService(Context.NOTIFICATION_SERVICE) as android.app.NotificationManager
            if (Build.VERSION.SDK_INT >= 26) {
                manager.createNotificationChannel(android.app.NotificationChannel("timer", "Timer", android.app.NotificationManager.IMPORTANCE_HIGH))
            }
            val notification = androidx.core.app.NotificationCompat.Builder(context, "timer")
                .setSmallIcon(android.R.drawable.ic_lock_idle_alarm)
                .setContentTitle("NotchIsland timer")
                .setContentText(message)
                .setAutoCancel(true)
                .build()
            manager.notify(4201, notification)
        }
    }
}

// MARK: - Ask Claude

data class AskState(val turns: List<ChatTurn> = emptyList(), val busy: Boolean = false, val error: String? = null)

/** A short conversation with Claude, kept until the app is closed. */
class AskRepository(private val context: Context, private val scope: CoroutineScope) {
    private val state = MutableStateFlow(AskState())
    val flow: StateFlow<AskState> = state.asStateFlow()
    private var job: Job? = null

    fun ask(question: String) {
        val text = question.trim()
        if (text.isEmpty() || state.value.busy) return
        val turns = state.value.turns + ChatTurn(true, text)
        state.value = AskState(turns, busy = true)
        val key = ApiKeyStore.load(context).orEmpty()
        job = scope.launch {
            val result = runCatching { withContext(Dispatchers.IO) { ClaudeAssistant.ask(key, turns) } }
            result.onSuccess { answer ->
                state.value = AskState(turns + ChatTurn(false, answer))
            }.onFailure { e ->
                if (e is kotlinx.coroutines.CancellationException) return@onFailure
                // Take the question back out, so a retry doesn't send it twice.
                state.value = AskState(turns.dropLast(1), error = (e as? ClaudeException)?.message ?: "Couldn't reach Claude. Check your connection.")
            }
        }
    }

    fun clear() {
        job?.cancel()
        state.value = AskState()
    }
}
