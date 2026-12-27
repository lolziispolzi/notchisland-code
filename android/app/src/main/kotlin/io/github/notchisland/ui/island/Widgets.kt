package io.github.notchisland.ui.island

import android.content.Intent
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.StickyNote2
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Apps
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Face
import androidx.compose.material.icons.rounded.Timer
import androidx.compose.material.icons.rounded.CalendarMonth
import androidx.compose.material.icons.rounded.ChevronLeft
import androidx.compose.material.icons.rounded.ChevronRight
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Cloud
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.FormatQuote
import androidx.compose.material.icons.rounded.MoveToInbox
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.Pause
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.PushPin
import androidx.compose.material.icons.rounded.Repeat
import androidx.compose.material.icons.rounded.Share
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material.icons.rounded.SkipPrevious
import androidx.compose.material.icons.rounded.SportsSoccer
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.blur
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import coil.compose.AsyncImage
import io.github.notchisland.core.GameState
import io.github.notchisland.core.MeetingLink
import io.github.notchisland.core.Lyrics
import io.github.notchisland.core.NoteColor
import io.github.notchisland.core.RelativeTime
import io.github.notchisland.core.ShelfLogic
import io.github.notchisland.core.Temperature
import io.github.notchisland.core.TimeFormat
import io.github.notchisland.core.WeatherCode
import io.github.notchisland.core.WidgetKind
import io.github.notchisland.core.errorMessage
import io.github.notchisland.data.NotchGraph
import io.github.notchisland.overlay.IslandController
import io.github.notchisland.overlay.IslandUiState
import io.github.notchisland.ui.PickerActivity
import java.time.LocalDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import java.time.format.TextStyle as DayStyle
import java.util.Locale
import kotlin.math.abs
import kotlin.math.roundToInt

val WidgetKind.icon: ImageVector
    get() = when (this) {
        WidgetKind.Media -> Icons.Rounded.MusicNote
        WidgetKind.Weather -> Icons.Rounded.Cloud
        WidgetKind.Calendar -> Icons.Rounded.CalendarMonth
        WidgetKind.Sports -> Icons.Rounded.SportsSoccer
        WidgetKind.Drop -> Icons.Rounded.MoveToInbox
        WidgetKind.Notes -> Icons.AutoMirrored.Rounded.StickyNote2
        WidgetKind.Timer -> Icons.Rounded.Timer
        WidgetKind.Shortcuts -> Icons.Rounded.Apps
        WidgetKind.Ask -> Icons.Rounded.AutoAwesome
        WidgetKind.Mirror -> Icons.Rounded.Face
    }

private fun shortTime(time: LocalDateTime): String =
    time.format(DateTimeFormatter.ofLocalizedTime(FormatStyle.SHORT)).replace(' ', ' ')

// MARK: - Now playing

@Composable
fun MediaWidget(graph: NotchGraph, controller: IslandController, ui: IslandUiState) {
    val media by graph.media.flow.collectAsStateWithLifecycle()
    val lyrics by graph.lyrics.flow.collectAsStateWithLifecycle()
    val settings by graph.settings.flow.collectAsStateWithLifecycle()
    val now by rememberNow(250)
    val track = media.track

    if (!graph.media.hasAccess) {
        WidgetMessage("🎵", "Allow notification access", "NotchIsland needs it to see what's playing.", "Open Settings") {
            graph.app.startActivity(Intent(android.provider.Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        }
        return
    }

    if (ui.mediaShowsLyrics && track != null) {
        Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.width(110.dp)) {
                Artwork(media.artwork, 52.dp, 10.dp, Modifier.clickable { controller.setMediaShowsLyrics(false) })
                Text(track.title, color = Color.White, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, maxLines = 1,
                    overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 6.dp))
                Text(track.artist, color = Secondary, fontSize = 11.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Row {
                    ControlButton(Icons.Rounded.SkipPrevious, 20) { graph.media.previous() }
                    ControlButton(if (media.isPlaying) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, 24) { graph.media.playPause() }
                    ControlButton(Icons.Rounded.SkipNext, 20) { graph.media.next() }
                }
            }
            Box(Modifier.weight(1f).fillMaxHeight().padding(start = 10.dp), contentAlignment = Alignment.Center) {
                val current = graph.lyrics.currentIndex(media.elapsed(now))
                val status = lyricsStatus(lyrics.load.errorMessage, lyrics.load == io.github.notchisland.core.LoadState.Loading, lyrics.notFound, lyrics.lyrics)
                if (status != null) Text(status, color = Secondary, fontSize = 13.sp)
                else SyncedLyrics(lyrics.lyrics, current, 15f, centered = false, modifier = Modifier.fillMaxSize(), translations = lyrics.translations)
            }
        }
        return
    }

    Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
        Artwork(media.artwork, 78.dp, 14.dp, Modifier.clickable { graph.media.openPlayer() })
        Column(Modifier.weight(1f).padding(start = 12.dp)) {
            if (track == null) {
                Text("Nothing playing", color = Color.White, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                Text("Play something in Spotify or any music app.", color = Tertiary, fontSize = 12.sp)
                Pill("Open Spotify", Modifier.padding(top = 8.dp)) { graph.media.openPlayer() }
            } else {
                Text(track.title, color = Color.White, fontSize = 15.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text("${track.artist} · ${media.appName}", color = Secondary, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                SeekBar(media.elapsed(now), track.duration, enabled = media.canSeek, Modifier.padding(vertical = 4.dp)) { graph.media.seek(it) }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    if (media.canShuffle) ControlButton(Icons.Rounded.Shuffle, 16, active = media.shuffle) { graph.media.toggleShuffle() }
                    ControlButton(Icons.Rounded.SkipPrevious, 24) { graph.media.previous() }
                    ControlButton(if (media.isPlaying) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, 32) { graph.media.playPause() }
                    ControlButton(Icons.Rounded.SkipNext, 24) { graph.media.next() }
                    if (media.canShuffle) ControlButton(Icons.Rounded.Repeat, 16, active = media.repeating) { graph.media.toggleRepeat() }
                    if (settings.lyricsEnabled) ControlButton(Icons.Rounded.FormatQuote, 18) { controller.setMediaShowsLyrics(true) }
                }
            }
        }
        // Clock
        val time = LocalDateTime.now()
        Column(horizontalAlignment = Alignment.End) {
            Text(shortTime(time).substringBefore(' '), color = Color.White, fontSize = 28.sp, fontWeight = FontWeight.SemiBold)
            Text(time.format(DateTimeFormatter.ofPattern("EEE d MMM", Locale.getDefault())), color = Secondary, fontSize = 11.sp)
        }
    }
}

fun lyricsStatus(error: String?, loading: Boolean, notFound: Boolean, lyrics: Lyrics?): String? = when {
    loading -> "Finding lyrics…"
    error != null -> error
    notFound -> "No lyrics for this song."
    lyrics != null && lyrics.instrumental && !lyrics.isSynced && lyrics.plain.isEmpty() -> "Instrumental ♪"
    lyrics == null -> "No lyrics yet."
    else -> null
}

@Composable
fun ControlButton(icon: ImageVector, size: Int, active: Boolean? = null, onClick: () -> Unit) {
    Box(Modifier.size((size + 14).dp).clip(CircleShape).clickable(onClick = onClick), contentAlignment = Alignment.Center) {
        Icon(icon, null, tint = if (active == false) Color.White.copy(0.4f) else Color.White, modifier = Modifier.size(size.dp))
    }
}

/** Song progress with elapsed and total time. Drag to seek. */
@Composable
fun SeekBar(elapsed: Double, duration: Double, enabled: Boolean, modifier: Modifier = Modifier, onSeek: (Double) -> Unit) {
    var drag by remember { mutableStateOf<Float?>(null) }
    var width by remember { mutableStateOf(1) }
    val fraction = drag ?: if (duration > 0) (elapsed / duration).toFloat().coerceIn(0f, 1f) else 0f
    Row(modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Text(TimeFormat.clock(drag?.let { it * duration } ?: elapsed), color = Secondary, fontSize = 10.sp, modifier = Modifier.width(34.dp))
        Box(
            Modifier.weight(1f).height(16.dp).onSizeChanged { width = it.width.coerceAtLeast(1) }
                .pointerInput(enabled, duration) {
                    if (!enabled || duration <= 0) return@pointerInput
                    detectHorizontalDragGestures(
                        onDragStart = { drag = (it.x / width).coerceIn(0f, 1f) },
                        onHorizontalDrag = { change, _ -> drag = (change.position.x / width).coerceIn(0f, 1f) },
                        onDragEnd = { drag?.let { onSeek(it * duration) }; drag = null },
                        onDragCancel = { drag = null },
                    )
                }
                .pointerInput(enabled, duration) {
                    if (!enabled || duration <= 0) return@pointerInput
                    detectTapGestures { onSeek((it.x / width).coerceIn(0f, 1f) * duration) }
                },
            contentAlignment = Alignment.CenterStart,
        ) {
            val barHeight = if (drag != null) 6.dp else 4.dp
            Box(Modifier.fillMaxWidth().height(barHeight).clip(CircleShape).background(Color.White.copy(0.2f)))
            Box(Modifier.fillMaxWidth(fraction).height(barHeight).clip(CircleShape).background(Color.White))
        }
        Text(TimeFormat.clock(duration), color = Secondary, fontSize = 10.sp, textAlign = TextAlign.End, modifier = Modifier.width(34.dp))
    }
}

/** Synced lyrics that keep the current line in the middle; nearby lines fade and blur. */
@Composable
fun SyncedLyrics(
    lyrics: Lyrics?,
    current: Int?,
    lineSize: Float,
    centered: Boolean,
    modifier: Modifier = Modifier,
    color: Color = Color.White,
    /** A translation for each line, shown smaller underneath it. */
    translations: List<String>? = null,
) {
    if (lyrics == null) return
    val lines = if (lyrics.isSynced) lyrics.synced.map { it.text.ifEmpty { "♪" } } else lyrics.plain
    val density = LocalDensity.current
    var boxHeight by remember { mutableStateOf(0) }
    val lineHeights = remember(lyrics) { mutableMapOf<Int, Pair<Int, Int>>() }
    val target = if (lyrics.isSynced && current != null) {
        lineHeights[current]?.let { (top, height) -> boxHeight / 2f - (top + height / 2f) } ?: 0f
    } else 0f
    val offset by animateFloatAsState(target, label = "lyrics")

    Box(modifier.onSizeChanged { boxHeight = it.height }.clip(RoundedCornerShape(0.dp))) {
        Column(Modifier.fillMaxWidth().offset { IntOffset(0, offset.roundToInt()) }) {
            lines.forEachIndexed { index, text ->
                val distance = if (lyrics.isSynced && current != null) abs(index - current) else 0
                val translation = translations?.getOrNull(index)?.trim().orEmpty()
                Text(
                    if (translation.isEmpty() || translation.equals(text.trim(), ignoreCase = true)) AnnotatedString(text)
                    else buildAnnotatedString {
                        append(text)
                        append("\n")
                        withStyle(SpanStyle(fontSize = (lineSize * 0.72f).sp, fontWeight = FontWeight.Normal, color = color.copy(alpha = 0.7f))) {
                            append(translation)
                        }
                    },
                    color = color,
                    fontSize = lineSize.sp,
                    fontWeight = if (index == current) FontWeight.Bold else FontWeight.SemiBold,
                    textAlign = if (centered) TextAlign.Center else TextAlign.Start,
                    modifier = Modifier.fillMaxWidth()
                        // Measured with its spacing, so lines stack up to the right offset.
                        .onSizeChanged { lineHeights[index] = (lineHeights[index - 1]?.let { it.first + it.second } ?: 0) to it.height }
                        .padding(bottom = (lineSize * 0.45f).dp)
                        .alpha(if (!lyrics.isSynced) 0.85f else if (index == current) 1f else (0.5f - distance * 0.1f).coerceAtLeast(0.12f))
                        .then(if (distance >= 2) Modifier.blur(with(density) { (distance - 1).coerceAtMost(3).toDp() }) else Modifier),
                )
            }
        }
    }
}

// MARK: - Weather

@Composable
fun WeatherWidget(graph: NotchGraph, onOpenSettings: () -> Unit) {
    val weather by graph.weather.flow.collectAsStateWithLifecycle()
    val s = weather.snapshot
    when {
        s != null -> Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("📍 ${s.locationName}", color = Secondary, fontSize = 12.sp, fontWeight = FontWeight.SemiBold, maxLines = 1)
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(WeatherCode.emoji(s.code, s.isDay), fontSize = 28.sp)
                    Text(Temperature.format(s.temperature), color = Color.White, fontSize = 38.sp, fontWeight = FontWeight.SemiBold,
                        modifier = Modifier.padding(start = 6.dp))
                }
                Text(WeatherCode.description(s.code), color = Color.White.copy(0.85f), fontSize = 12.sp)
                Text("Feels ${Temperature.format(s.feelsLike)} · ${s.humidity}% · ${s.windSpeed.roundToInt()} ${s.unit.windLabel}",
                    color = Tertiary, fontSize = 11.sp)
            }
            s.days.take(4).forEachIndexed { i, day ->
                Column(Modifier.width(40.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                    Text(if (i == 0) "Today" else day.date.dayOfWeek.getDisplayName(DayStyle.SHORT, Locale.getDefault()),
                        color = Secondary, fontSize = 10.sp)
                    Text(WeatherCode.emoji(day.code), fontSize = 15.sp, modifier = Modifier.padding(vertical = 2.dp))
                    Text(Temperature.format(day.high), color = Color.White, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
                    Text(Temperature.format(day.low), color = Tertiary, fontSize = 11.sp)
                    day.precipitationChance?.takeIf { it >= 20 }?.let { Text("$it%", color = Color(0xFF64D2FF), fontSize = 9.sp) }
                }
            }
        }
        weather.needsLocation -> WidgetMessage("📍", "No location", "Allow location, or pick a city in Settings.", "Open Settings", onOpenSettings)
        weather.load.errorMessage != null -> WidgetMessage("⚠️", weather.load.errorMessage!!, button = "Try Again") { graph.weather.refresh() }
        else -> WidgetMessage("⛅", "Loading the weather…")
    }
}

// MARK: - Calendar

@Composable
fun CalendarWidget(graph: NotchGraph) {
    val calendar by graph.calendar.flow.collectAsStateWithLifecycle()
    val now = LocalDateTime.now()
    if (!calendar.hasAccess) {
        WidgetMessage("📅", "Allow calendar access", "Open NotchIsland to allow it.", "Open NotchIsland") {
            graph.app.startActivity(Intent(graph.app, io.github.notchisland.ui.MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        }
        return
    }
    Row(Modifier.fillMaxSize()) {
        Column(Modifier.width(96.dp).fillMaxHeight(), verticalArrangement = Arrangement.Center) {
            Text(now.dayOfWeek.getDisplayName(DayStyle.FULL, Locale.getDefault()), color = Color(0xFFFF453A), fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
            Text("${now.dayOfMonth}", color = Color.White, fontSize = 32.sp, fontWeight = FontWeight.SemiBold)
            Pill("+ New", Modifier.padding(top = 6.dp)) { graph.calendar.newEvent() }
        }
        if (calendar.events.isEmpty()) {
            Box(Modifier.weight(1f).fillMaxHeight(), contentAlignment = Alignment.Center) {
                Text("No upcoming events this week.", color = Secondary, fontSize = 12.sp)
            }
        } else {
            LazyColumn(Modifier.weight(1f).fillMaxHeight(), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                items(calendar.events, key = { it.id.toString() + it.start }) { event ->
                    Row(Modifier.fillMaxWidth().clickable { graph.calendar.open(event) }, verticalAlignment = Alignment.CenterVertically) {
                        Box(Modifier.width(4.dp).height(30.dp).clip(RoundedCornerShape(2.dp)).background(Color(event.color)))
                        Column(Modifier.padding(start = 8.dp).weight(1f)) {
                            Text(event.title, color = Color.White, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            val label = RelativeTime.eventLabel(event.start, event.isAllDay, now)
                            Text(event.location?.let { "$label · $it" } ?: label, color = Secondary, fontSize = 11.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        }
                        // Video call link in the event: one tap to join.
                        event.meetingUrl?.let { url ->
                            Box(
                                Modifier.padding(start = 6.dp).clip(RoundedCornerShape(12.dp)).background(Color(0xFF30D158))
                                    .clickable {
                                        runCatching {
                                            graph.app.startActivity(Intent(Intent.ACTION_VIEW, android.net.Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                                        }
                                    }.padding(horizontal = 9.dp, vertical = 4.dp),
                            ) { Text("Join " + MeetingLink.serviceName(url), color = Color.White, fontSize = 11.sp, fontWeight = FontWeight.SemiBold) }
                        }
                    }
                }
            }
        }
    }
}

// MARK: - Sports

@Composable
fun SportsWidget(graph: NotchGraph, onOpenSettings: () -> Unit) {
    val sports by graph.sports.flow.collectAsStateWithLifecycle()
    val settings by graph.settings.flow.collectAsStateWithLifecycle()
    val team = settings.favoriteTeam
    val snapshot = sports.snapshot
    when {
        team == null -> WidgetMessage("🏆", "Pick your team", "Search any team in Settings to follow its games in every competition.", "Open Settings", onOpenSettings)
        snapshot == null && sports.load.errorMessage != null -> WidgetMessage("⚠️", sports.load.errorMessage!!, button = "Try Again") { graph.sports.refresh() }
        snapshot == null -> WidgetMessage(team.league?.emoji ?: "🏆", "Loading scores…")
        snapshot.featured == null && snapshot.upcoming.isEmpty() && snapshot.recent.isEmpty() ->
            WidgetMessage(team.league?.emoji ?: "🏆", "No games for ${team.name}", "Nothing scheduled right now.")
        else -> Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
            snapshot.featured?.let { game ->
                Column(Modifier.width(150.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        TeamBadge(game.away.team.logoUrl, game.away.team.shortLabel)
                        Text(if (game.state == GameState.Pre) "vs" else "${game.away.score ?: "0"}–${game.home.score ?: "0"}",
                            color = Color.White, fontSize = 20.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(horizontal = 6.dp))
                        TeamBadge(game.home.team.logoUrl, game.home.team.shortLabel)
                    }
                    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 4.dp)) {
                        if (game.state == GameState.Live) Box(Modifier.size(6.dp).clip(CircleShape).background(Color(0xFFFF453A)))
                        val local = LocalDateTime.ofInstant(game.date, ZoneId.systemDefault())
                        Text(if (game.state == GameState.Pre) "${local.format(DateTimeFormatter.ofPattern("EEE d MMM", Locale.getDefault()))} · ${shortTime(local)}" else game.detail,
                            color = Color.White, fontSize = 11.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(start = 4.dp))
                    }
                    Text(game.competition ?: "", color = Tertiary, fontSize = 10.sp, maxLines = 1)
                }
            }
            Column(Modifier.weight(1f).padding(start = 10.dp)) {
                if (snapshot.upcoming.isNotEmpty()) Text("UPCOMING", color = Tertiary, fontSize = 9.sp, fontWeight = FontWeight.Bold)
                snapshot.upcoming.take(2).forEach { game ->
                    val opponent = game.opponent(team.id)
                    val local = LocalDateTime.ofInstant(game.date, ZoneId.systemDefault())
                    GameRow((if (opponent?.isHome == true) "at " else "vs ") + (opponent?.team?.shortLabel ?: ""),
                        "${local.format(DateTimeFormatter.ofPattern("EEE", Locale.getDefault()))} ${shortTime(local)}", null)
                }
                if (snapshot.recent.isNotEmpty()) Text("RECENT", color = Tertiary, fontSize = 9.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 4.dp))
                snapshot.recent.take(2).forEach { game ->
                    val opponent = game.opponent(team.id)
                    GameRow((if (opponent?.isHome == true) "at " else "vs ") + (opponent?.team?.shortLabel ?: ""),
                        "${game.side(team.id)?.score ?: "-"}–${opponent?.score ?: "-"}", game.result(team.id))
                }
            }
        }
    }
}

@Composable
private fun TeamBadge(logo: String?, label: String) {
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        AsyncImage(model = logo, contentDescription = label, modifier = Modifier.size(34.dp))
        Text(label, color = Color.White, fontSize = 10.sp, fontWeight = FontWeight.SemiBold)
    }
}

@Composable
private fun GameRow(opponent: String, trailing: String, result: String?) {
    Row(Modifier.fillMaxWidth().padding(vertical = 1.dp), verticalAlignment = Alignment.CenterVertically) {
        if (result != null) Text(result, color = when (result) { "W" -> Color(0xFF30D158); "L" -> Color(0xFFFF453A); else -> Secondary },
            fontSize = 10.sp, fontWeight = FontWeight.Bold, modifier = Modifier.width(16.dp))
        Text(opponent, color = Color.White, fontSize = 12.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, modifier = Modifier.weight(1f))
        Text(trailing, color = Secondary, fontSize = 11.sp)
    }
}

// MARK: - Drop zone

@Composable
fun DropWidget(graph: NotchGraph) {
    val shelf by graph.shelf.flow.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val addFiles = { context.startActivity(PickerActivity.intent(context, PickerActivity.Kind.DropZone)) }
    if (shelf.items.isEmpty()) {
        Column(
            Modifier.fillMaxSize().border(1.5.dp, Color.White.copy(0.3f), RoundedCornerShape(16.dp)),
            horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center,
        ) {
            Icon(Icons.Rounded.MoveToInbox, null, tint = Color.White.copy(0.8f), modifier = Modifier.size(24.dp))
            Text("Your drop zone", color = Color.White, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(top = 4.dp))
            Text("Share any file to NotchIsland, then save or send it on.", color = Secondary, fontSize = 11.sp, textAlign = TextAlign.Center)
            Pill("Add Files…", Modifier.padding(top = 8.dp)) { addFiles() }
        }
        return
    }
    Column(Modifier.fillMaxSize().clip(RoundedCornerShape(16.dp)).background(Color.White.copy(0.05f)).padding(10.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(shelf.message ?: ShelfLogic.countLabel(shelf.items.size), color = if (shelf.message != null) Color(0xFF30D158) else Secondary,
                fontSize = 11.sp, maxLines = 1, modifier = Modifier.weight(1f))
            ControlButton(Icons.Rounded.Add, 16) { addFiles() }
            ControlButton(Icons.Rounded.Share, 16) { graph.shelf.shareAll() }
            ControlButton(Icons.Rounded.Download, 16) { graph.shelf.saveAllToDownloads() }
            ControlButton(Icons.Rounded.Delete, 16) { graph.shelf.clear() }
        }
        LazyRow(Modifier.fillMaxWidth().weight(1f), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            items(shelf.items, key = { it.file.path }) { item ->
                Column(Modifier.width(66.dp).clickable { graph.shelf.open(item) }, horizontalAlignment = Alignment.CenterHorizontally) {
                    Box(Modifier.size(40.dp).clip(RoundedCornerShape(8.dp)).background(Color.White.copy(0.12f)), contentAlignment = Alignment.Center) {
                        if (item.mimeType.startsWith("image/")) AsyncImage(item.file, null, modifier = Modifier.fillMaxSize(),
                            contentScale = androidx.compose.ui.layout.ContentScale.Crop)
                        else Text(item.file.extension.uppercase().take(4).ifEmpty { "FILE" }, color = Color.White, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                    }
                    Text(item.name, color = Color.White, fontSize = 10.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text("Remove", color = Tertiary, fontSize = 9.sp, modifier = Modifier.clickable { graph.shelf.remove(item) })
                }
            }
        }
    }
}

// MARK: - Notes

@Composable
fun NotesWidget(graph: NotchGraph) {
    val notes by graph.notes.flow.collectAsStateWithLifecycle()
    if (notes.notes.isEmpty()) {
        WidgetMessage("📝", "No notes yet", "Jot down something important or a quick note.", "New Note") { graph.notes.add() }
        return
    }
    Row(Modifier.fillMaxSize()) {
        Column(Modifier.width(110.dp).fillMaxHeight()) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("NOTES", color = Tertiary, fontSize = 9.sp, fontWeight = FontWeight.Bold, modifier = Modifier.weight(1f))
                ControlButton(Icons.Rounded.Add, 14) { graph.notes.add() }
            }
            LazyColumn(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                items(notes.notes, key = { it.id }) { note ->
                    Row(
                        Modifier.fillMaxWidth().clip(RoundedCornerShape(6.dp))
                            .background(if (note.id == notes.selectedId) Color.White.copy(0.15f) else Color.Transparent)
                            .clickable { graph.notes.select(note.id) }.padding(horizontal = 6.dp, vertical = 5.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Box(Modifier.size(7.dp).clip(CircleShape).background(Color(note.color.argb)))
                        Text(note.title, color = Color.White, fontSize = 11.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.padding(start = 6.dp).weight(1f))
                        if (note.isPinned) Icon(Icons.Rounded.PushPin, null, tint = Color(0xFFFFD60A), modifier = Modifier.size(10.dp))
                    }
                }
            }
        }
        val note = notes.selected ?: return@Row
        Column(Modifier.weight(1f).padding(start = 10.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                NoteColor.entries.forEach { color ->
                    Box(Modifier.size(22.dp).clickable { graph.notes.setColor(note.id, color) }, contentAlignment = Alignment.Center) {
                        Box(Modifier.size(12.dp).clip(CircleShape).background(Color(color.argb))
                            .then(if (note.color == color) Modifier.border(1.5.dp, Color.White, CircleShape) else Modifier))
                    }
                }
                Spacer(Modifier.weight(1f))
                ControlButton(Icons.Rounded.PushPin, 14, active = note.isPinned) { graph.notes.togglePin(note.id) }
                ControlButton(Icons.Rounded.Delete, 14) { graph.notes.delete(note.id) }
            }
            BasicTextField(
                value = note.text,
                onValueChange = { graph.notes.updateText(note.id, it) },
                textStyle = TextStyle(color = Color.White, fontSize = 14.sp),
                cursorBrush = SolidColor(Color.White),
                modifier = Modifier.fillMaxSize().clip(RoundedCornerShape(10.dp)).background(Color(note.color.argb).copy(alpha = 0.16f))
                    .border(1.dp, Color(note.color.argb).copy(alpha = 0.35f), RoundedCornerShape(10.dp)).padding(8.dp),
            )
        }
    }
}

// MARK: - Customize

/** Show, hide and reorder widgets, and change the island size, without leaving the island. */
@Composable
fun CustomizeBar(graph: NotchGraph, controller: IslandController, modifier: Modifier, onMore: () -> Unit) {
    val settings by graph.settings.flow.collectAsStateWithLifecycle()
    Column(modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(Color.White.copy(0.08f)).padding(8.dp)) {
        Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(5.dp)) {
            settings.widgetOrder.forEachIndexed { index, widget ->
                val visible = settings.isVisible(widget)
                Row(
                    Modifier.clip(RoundedCornerShape(12.dp)).background(Color.White.copy(if (visible) 0.18f else 0.04f)).alpha(if (visible) 1f else 0.5f),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Icon(Icons.Rounded.ChevronLeft, null, tint = Color.White, modifier = Modifier.size(18.dp).clickable(enabled = index > 0) {
                        graph.settings.update { it.moved(widget, -1) }
                    })
                    Row(Modifier.clickable { graph.settings.update { it.withVisible(widget, !visible) } }.padding(vertical = 4.dp),
                        verticalAlignment = Alignment.CenterVertically) {
                        Icon(widget.icon, null, tint = Color.White, modifier = Modifier.size(12.dp))
                        Text(widget.shortTitle, color = Color.White, fontSize = 10.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(start = 3.dp))
                    }
                    Icon(Icons.Rounded.ChevronRight, null, tint = Color.White, modifier = Modifier.size(18.dp)
                        .clickable(enabled = index < settings.widgetOrder.size - 1) { graph.settings.update { it.moved(widget, 1) } })
                }
            }
        }
        Row(Modifier.fillMaxWidth().padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            io.github.notchisland.core.IslandSize.entries.forEach { size ->
                Box(
                    Modifier.padding(end = 4.dp).clip(RoundedCornerShape(10.dp))
                        .background(if (settings.islandSize == size) Color.White.copy(0.2f) else Color.Transparent)
                        .clickable { graph.settings.update { it.copy(islandSize = size) } }.padding(horizontal = 8.dp, vertical = 3.dp),
                ) { Text(size.title.take(1), color = Color.White, fontSize = 11.sp, fontWeight = FontWeight.SemiBold) }
            }
            Text(if (settings.glossyIsland) "✦ Glossy" else "Glossy", color = if (settings.glossyIsland) Color.White else Tertiary, fontSize = 11.sp,
                modifier = Modifier.padding(start = 8.dp).clickable { graph.settings.update { it.copy(glossyIsland = !it.glossyIsland) } })
            Spacer(Modifier.weight(1f))
            Text("More…", color = Secondary, fontSize = 11.sp, modifier = Modifier.clickable(onClick = onMore).padding(end = 10.dp))
            Pill("Done") { controller.setEditing(false) }
        }
    }
}
