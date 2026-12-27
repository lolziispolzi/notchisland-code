package io.github.notchisland.ui.island

import android.content.Context
import android.os.SystemClock
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Bolt
import androidx.compose.material.icons.rounded.EmojiEvents
import androidx.compose.material.icons.rounded.Timer
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material.icons.rounded.Tune
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.produceState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.notchisland.core.ClosedActivity
import io.github.notchisland.core.IslandTheme
import io.github.notchisland.core.RelativeTime
import io.github.notchisland.core.WidgetKind
import io.github.notchisland.data.AppSettings
import io.github.notchisland.data.NotchGraph
import io.github.notchisland.overlay.CameraCutout
import io.github.notchisland.overlay.IslandController
import io.github.notchisland.overlay.IslandUiState
import kotlinx.coroutines.delay
import java.time.LocalDateTime
import kotlin.math.max
import kotlin.math.roundToInt

/** Sizes and positions of the island, shared by the window and the drawing. */
object IslandMetrics {
    const val PILL_WIDTH = 96
    const val CLOSED_LYRICS_HEIGHT = 24
    const val EDIT_BAR_HEIGHT = 84

    data class WindowSize(val width: Int, val height: Int, val x: Int, val y: Int, val focusable: Boolean)

    /** Where the camera is: the pill's top and height, and its centre's offset from the screen centre (dp). */
    data class Geometry(val topDp: Float, val heightDp: Float, val centerOffsetDp: Float, val screenWidthDp: Float)

    fun geometry(context: Context, settings: AppSettings): Geometry {
        val metrics = context.resources.displayMetrics
        val density = metrics.density
        val screenWidth = metrics.widthPixels / density
        val cutout = CameraCutout.rect(context)
        val (top, height, offset) = if (cutout != null && cutout.width() < metrics.widthPixels / 2) {
            val cutoutHeight = cutout.height() / density
            // Around the camera, but never taller than a status bar pill should be.
            val pillHeight = (cutoutHeight + 8f).coerceIn(28f, 36f)
            val centerY = cutout.exactCenterY() / density
            Triple((centerY - pillHeight / 2).coerceAtLeast(2f), pillHeight, cutout.exactCenterX() / density - screenWidth / 2)
        } else {
            // No camera cutout (or a wide notch): a pill just below the top edge.
            Triple(6f, 30f, 0f)
        }
        return Geometry(top + settings.islandOffsetY, height, offset + settings.islandOffsetX, screenWidth)
    }

    fun closedSize(activity: ClosedActivity, showsLyrics: Boolean, geometry: Geometry): Pair<Float, Float> {
        var width = (PILL_WIDTH + activity.sideWidthDp * 2).toFloat()
        var height = geometry.heightDp
        if (showsLyrics) {
            width = max(width, 290f)
            height += CLOSED_LYRICS_HEIGHT
        }
        return width to height
    }

    fun openSize(ui: IslandUiState, settings: AppSettings, geometry: Geometry): Pair<Float, Float> {
        val width = minOf(settings.islandSize.openWidthDp.toFloat(), geometry.screenWidthDp - 16)
        val height = settings.islandSize.openHeightDp + if (ui.isEditing) EDIT_BAR_HEIGHT else 0
        return width to height.toFloat()
    }

    fun showsClosedLyrics(activity: ClosedActivity, settings: AppSettings, synced: Boolean) =
        activity == ClosedActivity.NowPlaying && settings.lyricsEnabled && settings.lyricsUnderIsland && synced

    fun windowSize(context: Context, ui: IslandUiState, activity: ClosedActivity, settings: AppSettings, synced: Boolean): WindowSize {
        val density = context.resources.displayMetrics.density
        val geometry = geometry(context, settings)
        val (w, h) = if (ui.isOpen) openSize(ui, settings, geometry)
        else closedSize(activity, showsClosedLyrics(activity, settings, synced), geometry)
        // Keep an open panel on screen even when the camera is near a corner.
        val limit = (geometry.screenWidthDp - w) / 2
        val offset = geometry.centerOffsetDp.coerceIn(-limit, limit)
        return WindowSize(
            width = (w * density).roundToInt(),
            height = ((h + 24) * density).roundToInt(), // room for the shadow
            x = (offset * density).roundToInt(),
            y = (geometry.topDp * density).roundToInt(),
            focusable = ui.isOpen,
        )
    }
}

/** Ticks while on screen, for clocks, progress bars and lyrics. */
@Composable
fun rememberNow(intervalMillis: Long = 250): State<Long> = produceState(SystemClock.elapsedRealtime()) {
    while (true) {
        value = SystemClock.elapsedRealtime()
        delay(intervalMillis)
    }
}

val IslandShape = RoundedCornerShape(32.dp)
val Secondary = Color.White.copy(alpha = 0.6f)
val Tertiary = Color.White.copy(alpha = 0.42f)

/** The island: a black pill around the camera that grows into a panel. */
@Composable
fun Island(graph: NotchGraph, controller: IslandController, onOpenSettings: () -> Unit) {
    val context = LocalContext.current
    val ui by controller.flow.collectAsStateWithLifecycle()
    val activity by controller.closedActivity.collectAsStateWithLifecycle()
    val settings by graph.settings.flow.collectAsStateWithLifecycle()
    val lyrics by graph.lyrics.flow.collectAsStateWithLifecycle()
    val media by graph.media.flow.collectAsStateWithLifecycle()
    val (themeTop, themeBottom) = settings.theme.colors(if (settings.theme == IslandTheme.Album && media.track != null) media.accent else null)
    val islandBrush = Brush.verticalGradient(listOf(Color(themeTop), Color(themeBottom)))

    val geometry = IslandMetrics.geometry(context, settings)
    val showsLyrics = IslandMetrics.showsClosedLyrics(activity, settings, lyrics.lyrics?.isSynced == true)
    val (targetW, targetH) = if (ui.isOpen) IslandMetrics.openSize(ui, settings, geometry)
    else IslandMetrics.closedSize(activity, showsLyrics, geometry)

    val spec = spring<Dp>(dampingRatio = 0.78f, stiffness = Spring.StiffnessMediumLow)
    val width by animateDpAsState(targetW.dp, spec, label = "width")
    val height by animateDpAsState(targetH.dp, spec, label = "height")
    val corner by animateDpAsState(if (ui.isOpen) 32.dp else (geometry.heightDp / 2).dp, spec, label = "corner")

    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.TopCenter) {
        Box(
            Modifier
                .size(width, height)
                .clip(RoundedCornerShape(corner))
                .background(islandBrush)
                .then(
                    if (ui.isOpen && settings.glossyIsland) Modifier.border(
                        1.dp,
                        Brush.verticalGradient(0f to Color.Transparent, 0.5f to Color.White.copy(0.08f), 1f to Color.White.copy(0.28f)),
                        RoundedCornerShape(corner),
                    ) else Modifier,
                )
                .clickable(remember { MutableInteractionSource() }, indication = null, enabled = !ui.isOpen) { controller.open() },
        ) {
            if (ui.isOpen && settings.glossyIsland) Gloss(if (media.isPlaying) Color(media.accent) else null)
            if (ui.isOpen) {
                OpenIsland(graph, controller, ui, settings, onOpenSettings)
            } else {
                ClosedIsland(graph, activity, showsLyrics, geometry.heightDp, ui.message)
            }
        }
    }
}

/** A soft sheen, a diagonal highlight and, while music plays, a faint reflection of the album's color. */
@Composable
private fun Gloss(tint: Color?) {
    Box(Modifier.fillMaxSize().background(Brush.verticalGradient(
        0f to Color.Transparent, 0.12f to Color.White.copy(0.08f), 0.55f to Color.White.copy(0.02f), 0.7f to Color.Transparent)))
    Box(Modifier.fillMaxSize().background(Brush.linearGradient(
        0.3f to Color.Transparent, 0.42f to Color.White.copy(0.05f), 0.54f to Color.Transparent)))
    if (tint != null) {
        Box(Modifier.fillMaxSize().background(Brush.verticalGradient(0.5f to Color.Transparent, 1f to tint.copy(alpha = 0.14f))))
    }
}

@Composable
private fun ClosedIsland(graph: NotchGraph, activity: ClosedActivity, showsLyrics: Boolean, pillHeight: Float, message: String?) {
    val timer by graph.timer.flow.collectAsStateWithLifecycle()
    val media by graph.media.flow.collectAsStateWithLifecycle()
    val battery by graph.battery.flow.collectAsStateWithLifecycle()
    val sports by graph.sports.flow.collectAsStateWithLifecycle()
    val calendar by graph.calendar.flow.collectAsStateWithLifecycle()
    val now by rememberNow(if (showsLyrics) 200 else 1000)

    Column(Modifier.fillMaxSize()) {
        Row(
            Modifier.fillMaxWidth().height(pillHeight.dp).padding(horizontal = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            when (activity) {
                ClosedActivity.NowPlaying -> {
                    Artwork(media.artwork, 22.dp, 6.dp)
                    Spacer(Modifier.weight(1f))
                    AudioBars(Color(media.accent))
                }
                ClosedActivity.Charging -> {
                    SmallText("Charging")
                    Spacer(Modifier.weight(1f))
                    SmallText("${battery.percent ?: 0}%", Color(0xFF30D158))
                    Icon(Icons.Rounded.Bolt, null, tint = Color(0xFF30D158), modifier = Modifier.size(14.dp))
                }
                ClosedActivity.LiveScore -> {
                    val game = sports.snapshot?.featured
                    Box(Modifier.size(5.dp).clip(CircleShape).background(Color(0xFFFF453A)))
                    Spacer(Modifier.width(4.dp))
                    SmallText(game?.let { "${it.away.team.shortLabel} ${it.away.score ?: "0"}" } ?: "")
                    Spacer(Modifier.weight(1f))
                    SmallText(game?.let { "${it.home.score ?: "0"} ${it.home.team.shortLabel}" } ?: "")
                }
                ClosedActivity.UpcomingEvent -> {
                    val event = calendar.headsUp
                    Box(Modifier.size(5.dp).clip(CircleShape).background(Color(event?.color ?: 0xFFFF9F0A.toInt())))
                    Spacer(Modifier.width(4.dp))
                    SmallText(event?.title ?: "", modifier = Modifier.weight(1f))
                    SmallText(event?.let { RelativeTime.countdown(it.start, LocalDateTime.now()) } ?: "", Color(0xFFFF9F0A))
                }
                ClosedActivity.Timer -> {
                    val orange = Color(0xFFFF9F0A)
                    Icon(Icons.Rounded.Timer, null, tint = orange, modifier = Modifier.size(14.dp))
                    Spacer(Modifier.weight(1f))
                    SmallText(message ?: timer.display(System.currentTimeMillis().also { now.hashCode() }), orange)
                }
                ClosedActivity.ScoreAlert -> {
                    Icon(Icons.Rounded.EmojiEvents, null, tint = Color(0xFFFFD60A), modifier = Modifier.size(14.dp))
                    Spacer(Modifier.width(6.dp))
                    SmallText(message ?: "", modifier = Modifier.weight(1f))
                }
                ClosedActivity.None -> {}
            }
        }
        if (showsLyrics) {
            val line = graph.lyrics.currentLine(media.elapsed(now))
            Text(
                line?.text?.ifEmpty { "♪" } ?: "♪",
                color = Color.White, fontSize = 12.sp, fontWeight = FontWeight.SemiBold,
                maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = Modifier.fillMaxWidth().padding(horizontal = 14.dp),
                textAlign = androidx.compose.ui.text.style.TextAlign.Center,
            )
        }
    }
}

@Composable
private fun SmallText(text: String, color: Color = Color.White, modifier: Modifier = Modifier) {
    Text(text, color = color, fontSize = 11.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = modifier)
}

/** Animated equalizer bars shown while music plays. */
@Composable
fun AudioBars(color: Color) {
    val now by rememberNow(42)
    val speeds = floatArrayOf(5.1f, 6.7f, 4.3f, 7.9f)
    Row(Modifier.height(14.dp), horizontalArrangement = Arrangement.spacedBy(2.dp), verticalAlignment = Alignment.CenterVertically) {
        val t = now / 1000.0
        speeds.forEachIndexed { i, speed ->
            val fraction = 0.3f + 0.7f * kotlin.math.abs(kotlin.math.sin(t * speed + i)).toFloat()
            Box(Modifier.width(3.dp).height((14 * fraction).dp).clip(RoundedCornerShape(2.dp)).background(color))
        }
    }
}

@Composable
fun Artwork(bitmap: android.graphics.Bitmap?, size: Dp, corner: Dp, modifier: Modifier = Modifier) {
    Box(modifier.size(size).clip(RoundedCornerShape(corner)).background(Color.White.copy(0.1f)), contentAlignment = Alignment.Center) {
        if (bitmap != null) {
            Image(bitmap.asImageBitmap(), null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize())
        } else {
            Icon(Icons.Rounded.MusicNote, null, tint = Tertiary, modifier = Modifier.size(size * 0.4f))
        }
    }
}

@Composable
private fun OpenIsland(
    graph: NotchGraph,
    controller: IslandController,
    ui: IslandUiState,
    settings: AppSettings,
    onOpenSettings: () -> Unit,
) {
    val battery by graph.battery.flow.collectAsStateWithLifecycle()
    Column(Modifier.fillMaxSize().padding(start = 16.dp, end = 16.dp, top = 8.dp, bottom = 14.dp)) {
        // Header: tabs on the left; battery, customize and settings on the right.
        Row(Modifier.fillMaxWidth().height(34.dp), verticalAlignment = Alignment.CenterVertically) {
            // Scrolls sideways when there are more tabs than fit.
            val tabScroll = rememberScrollState()
            val tabWidthPx = with(androidx.compose.ui.platform.LocalDensity.current) { 42.dp.roundToPx() }
            val selectedIndex = settings.visibleWidgets.indexOf(ui.tab)
            // Keep the selected tab in view.
            LaunchedEffect(selectedIndex) {
                if (selectedIndex >= 0) tabScroll.animateScrollTo((selectedIndex - 2).coerceAtLeast(0) * tabWidthPx)
            }
            Row(
                Modifier.weight(1f).horizontalScroll(tabScroll),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                settings.visibleWidgets.forEach { widget ->
                    HeaderButton(widget.icon, widget == ui.tab) { controller.select(widget) }
                }
            }
            if (settings.showBattery && battery.percent != null) {
                Text("${battery.percent}%", color = if (battery.isLow) Color(0xFFFF453A) else Color.White, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
                if (battery.isCharging) Icon(Icons.Rounded.Bolt, null, tint = Color(0xFF30D158), modifier = Modifier.size(14.dp))
                Spacer(Modifier.width(4.dp))
            }
            HeaderButton(Icons.Rounded.Tune, ui.isEditing) { controller.setEditing(!ui.isEditing) }
            HeaderButton(Icons.Rounded.Settings, false, onOpenSettings)
        }
        Box(Modifier.fillMaxWidth().weight(1f).padding(top = 8.dp)) {
            if (ui.tab in settings.lockedWidgets && !ui.isUnlocked) {
                LockedWidget(graph, controller, ui.tab)
            } else when (ui.tab) {
                WidgetKind.Media -> MediaWidget(graph, controller, ui)
                WidgetKind.Weather -> WeatherWidget(graph, onOpenSettings)
                WidgetKind.Calendar -> CalendarWidget(graph)
                WidgetKind.Sports -> SportsWidget(graph, onOpenSettings)
                WidgetKind.Drop -> DropWidget(graph)
                WidgetKind.Notes -> NotesWidget(graph)
                WidgetKind.Timer -> TimerWidget(graph)
                WidgetKind.Shortcuts -> ShortcutsWidget(graph, controller, onOpenSettings)
                WidgetKind.Ask -> AskWidget(graph)
                WidgetKind.Mirror -> MirrorWidget(graph, controller)
            }
        }
        AnimatedVisibility(ui.isEditing, enter = fadeIn(), exit = fadeOut()) {
            CustomizeBar(graph, controller, Modifier.padding(top = 10.dp).height(74.dp), onOpenSettings)
        }
    }
}

@Composable
fun HeaderButton(icon: androidx.compose.ui.graphics.vector.ImageVector, selected: Boolean, onClick: () -> Unit) {
    Box(
        Modifier.size(width = 36.dp, height = 28.dp).clip(RoundedCornerShape(14.dp))
            .background(if (selected) Color.White.copy(0.18f) else Color.Transparent)
            .clickable(onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Icon(icon, null, tint = Color.White, modifier = Modifier.size(17.dp))
    }
}

/** A rounded text button used across the island. */
@Composable
fun Pill(text: String, modifier: Modifier = Modifier, onClick: () -> Unit) {
    Box(
        modifier.clip(RoundedCornerShape(14.dp)).background(Color.White.copy(0.15f)).clickable(onClick = onClick)
            .padding(horizontal = 12.dp, vertical = 6.dp),
    ) {
        Text(text, color = Color.White, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
    }
}

/** Centered icon, title and message, with an optional button. Used for empty and error states. */
@Composable
fun WidgetMessage(icon: String, title: String, message: String? = null, button: String? = null, onClick: () -> Unit = {}) {
    Column(Modifier.fillMaxSize(), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
        Text(icon, fontSize = 22.sp)
        Text(title, color = Color.White, fontSize = 14.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(top = 6.dp))
        if (message != null) Text(message, color = Tertiary, fontSize = 12.sp, textAlign = androidx.compose.ui.text.style.TextAlign.Center)
        if (button != null) Pill(button, Modifier.padding(top = 8.dp), onClick)
    }
}
