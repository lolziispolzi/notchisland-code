package io.github.notchisland.ui.overlays

import android.os.SystemClock
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Pause
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material.icons.rounded.SkipPrevious
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameMillis
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.notchisland.core.ConstellationFrame
import io.github.notchisland.core.ConstellationLayout
import io.github.notchisland.core.GlowPulse
import io.github.notchisland.core.LockScreenMode
import io.github.notchisland.core.LyricsStyle
import io.github.notchisland.data.NotchGraph
import io.github.notchisland.ui.island.Artwork
import io.github.notchisland.ui.island.ControlButton
import io.github.notchisland.ui.island.SeekBar
import io.github.notchisland.ui.island.SyncedLyrics
import io.github.notchisland.ui.island.rememberNow

/** Lyrics floating over the home screen, in the same four styles as desktop lyrics on a computer. */
@Composable
fun FloatingLyrics(graph: NotchGraph) {
    val settings by graph.settings.flow.collectAsStateWithLifecycle()
    LyricsInStyle(graph, settings.floatingLyricsStyle, settings.floatingLyricsSize.scale, settings.floatingLyricsTint, Modifier.fillMaxSize())
}

@Composable
fun LyricsInStyle(graph: NotchGraph, style: LyricsStyle, scale: Float, tint: Boolean, modifier: Modifier) {
    val media by graph.media.flow.collectAsStateWithLifecycle()
    val lyrics by graph.lyrics.flow.collectAsStateWithLifecycle()
    val now by rememberNow(if (style == LyricsStyle.Stars) 60 else 200)
    val elapsed = media.elapsed(now)
    val current = graph.lyrics.currentIndex(elapsed)
    val color = if (tint) Color(media.accent) else Color.White

    when (style) {
        LyricsStyle.CoverAndLyrics -> Column(modifier.padding(horizontal = 24.dp, vertical = 90.dp), verticalArrangement = Arrangement.Bottom) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Artwork(media.artwork, (72 * scale).dp, (14 * scale).dp, Modifier.shadow(12.dp, RoundedCornerShape((14 * scale).dp)))
                Column(Modifier.padding(start = 12.dp)) {
                    Text(media.track?.title ?: "", color = Color.White, fontSize = (17 * scale).sp, fontWeight = FontWeight.Bold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(media.track?.artist ?: "", color = Color.White.copy(0.75f), fontSize = (13 * scale).sp, maxLines = 1)
                }
            }
            SyncedLyrics(lyrics.lyrics, current, 22 * scale, centered = false, color = Color.White, translations = lyrics.translations,
                modifier = Modifier.fillMaxWidth().height((220 * scale).dp).padding(top = 12.dp))
        }
        LyricsStyle.BigLyrics -> Box(modifier.padding(24.dp), contentAlignment = Alignment.Center) {
            SyncedLyrics(lyrics.lyrics, current, 30 * scale, centered = true, color = Color.White, translations = lyrics.translations,
                modifier = Modifier.fillMaxWidth().height((420 * scale).dp))
        }
        LyricsStyle.BottomLine -> Box(modifier.padding(bottom = 110.dp, start = 16.dp, end = 16.dp), contentAlignment = Alignment.BottomCenter) {
            val lines = lyrics.lyrics?.synced.orEmpty()
            Column(
                Modifier.clip(RoundedCornerShape((24 * scale).dp)).background(Color(0x96141418)).padding(horizontal = 22.dp, vertical = 12.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) {
                AnimatedContent(current, transitionSpec = { fadeIn() togetherWith fadeOut() }, label = "line") { index ->
                    Text(index?.let { lines.getOrNull(it)?.text?.ifEmpty { "♪" } } ?: "♪", color = color, fontSize = (20 * scale).sp,
                        fontWeight = FontWeight.Bold, textAlign = TextAlign.Center)
                }
                Text((current?.plus(1) ?: 0).let { lines.getOrNull(it)?.text.orEmpty() }, color = Color.White.copy(0.6f),
                    fontSize = (13 * scale).sp, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center)
            }
        }
        LyricsStyle.Stars -> Box(modifier, contentAlignment = Alignment.Center) {
            Stars(graph.lyrics.flow.value.lyrics?.synced.orEmpty().let { ConstellationFrame.make(it, elapsed + settingsOffset(graph)) }, color, scale)
        }
        LyricsStyle.Off -> {}
    }
}

private fun settingsOffset(graph: NotchGraph) = graph.settings.value.lyricsOffset

/** Lyrics as constellations: each sung word lights a star, linked to the last. */
@Composable
private fun Stars(frame: ConstellationFrame?, color: Color, scale: Float) {
    if (frame == null) return
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        val width = 320 * scale
        val height = 170 * scale
        Box(Modifier.size(width.dp, height.dp)) {
            Canvas(Modifier.fillMaxSize()) {
                val points = ConstellationLayout.points(frame.words.size, frame.lineId, size.width.toDouble(), size.height.toDouble())
                val path = Path()
                points.take(frame.visibleCount).forEachIndexed { i, (x, y) ->
                    if (i == 0) path.moveTo(x.toFloat(), y.toFloat()) else path.lineTo(x.toFloat(), y.toFloat())
                }
                drawPath(path, color.copy(alpha = 0.55f), style = Stroke(width = 1.dp.toPx()))
                points.take(frame.visibleCount).forEachIndexed { i, (x, y) ->
                    val current = i == frame.visibleCount - 1
                    val r = (if (current) 6f else 3f) * scale * density
                    drawCircle(color.copy(alpha = 0.35f), radius = r * 2.4f, center = Offset(x.toFloat(), y.toFloat()))
                    drawCircle(if (current) Color.White else color, radius = r, center = Offset(x.toFloat(), y.toFloat()))
                }
            }
        }
        Text(frame.currentWord, color = color, fontSize = (54 * scale).sp, fontWeight = FontWeight.Black, maxLines = 1,
            modifier = Modifier.padding(top = 8.dp))
    }
}

/** A line of light around the screen edges, in the album's color, pulsing with the music. */
@Composable
fun EdgeGlow(graph: NotchGraph) {
    val media by graph.media.flow.collectAsStateWithLifecycle()
    var frame by remember { mutableLongStateOf(0L) }
    LaunchedEffect(Unit) {
        while (true) withFrameMillis { frame = it }
    }
    var lastLine by remember { mutableStateOf<Int?>(null) }
    var lineStart by remember { mutableLongStateOf(0L) }

    val settings = graph.settings.value
    val audio = graph.audio
    val intensity = if (settings.edgeGlowReactsToAudio && audio.isRunning) {
        audio.update()
        GlowPulse.audioIntensity(audio.level, (System.currentTimeMillis() - audio.lastBeat) / 1000.0)
    } else {
        val line = graph.lyrics.currentIndex(media.elapsed(SystemClock.elapsedRealtime()))
        if (line != lastLine) {
            lastLine = line
            if (line != null) lineStart = SystemClock.elapsedRealtime()
        }
        val since = if (lineStart == 0L) null else (SystemClock.elapsedRealtime() - lineStart) / 1000.0
        GlowPulse.intensity(since, frame / 1000.0)
    }
    val color = Color(media.accent)
    Canvas(Modifier.fillMaxSize()) {
        val radius = 36.dp.toPx()
        for (layer in 4 downTo 1) {
            val width = layer * 5.dp.toPx()
            drawRoundRect(color.copy(alpha = (0.08f + 0.22f * intensity.toFloat()) / layer), topLeft = Offset(width / 2, width / 2),
                size = Size(size.width - width, size.height - width), cornerRadius = CornerRadius(radius), style = Stroke(width))
        }
        drawRoundRect(color.copy(alpha = 0.35f + 0.65f * intensity.toFloat()), topLeft = Offset(1.5.dp.toPx(), 1.5.dp.toPx()),
            size = Size(size.width - 3.dp.toPx(), size.height - 3.dp.toPx()), cornerRadius = CornerRadius(radius), style = Stroke(3.dp.toPx()))
    }
}

/**
 * The lock-screen player, like Spotify on an iPhone lock screen with lyrics added:
 * tap the cover to step between compact, big cover and lyrics.
 */
@Composable
fun LockScreenPlayer(graph: NotchGraph) {
    val settings by graph.settings.flow.collectAsStateWithLifecycle()
    val media by graph.media.flow.collectAsStateWithLifecycle()
    val now by rememberNow(500)
    val track = media.track ?: return
    val mode = settings.lockScreenMode
    val nextMode = { graph.settings.update { it.copy(lockScreenMode = it.lockScreenMode.next) } }

    Column(
        Modifier.fillMaxWidth().padding(horizontal = 16.dp).clip(RoundedCornerShape(28.dp))
            .background(Color(0xB3141418)).padding(16.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        when (mode) {
            LockScreenMode.Cover -> Artwork(media.artwork, 220.dp, 22.dp,
                Modifier.clickable(remember { MutableInteractionSource() }, null, onClick = nextMode).padding(bottom = 12.dp))
            LockScreenMode.Lyrics -> LyricsInStyle(graph, settings.lockScreenLyricsStyle.takeIf { it != LyricsStyle.Off } ?: LyricsStyle.BigLyrics,
                0.8f, true, Modifier.fillMaxWidth().height(260.dp).clickable(remember { MutableInteractionSource() }, null, onClick = nextMode))
            LockScreenMode.Compact -> {}
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (mode != LockScreenMode.Cover) {
                Artwork(media.artwork, 52.dp, 10.dp, Modifier.clickable(remember { MutableInteractionSource() }, null, onClick = nextMode))
            }
            Column(Modifier.weight(1f).padding(start = if (mode != LockScreenMode.Cover) 12.dp else 0.dp)) {
                Text(track.title, color = Color.White, fontSize = 16.sp, fontWeight = FontWeight.Bold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(track.artist, color = Color.White.copy(0.7f), fontSize = 13.sp, maxLines = 1)
            }
        }
        SeekBar(media.elapsed(now), track.duration, media.canSeek, Modifier.padding(top = 8.dp)) { graph.media.seek(it) }
        Row(horizontalArrangement = Arrangement.spacedBy(18.dp), verticalAlignment = Alignment.CenterVertically) {
            ControlButton(Icons.Rounded.SkipPrevious, 28) { graph.media.previous() }
            ControlButton(if (media.isPlaying) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, 38) { graph.media.playPause() }
            ControlButton(Icons.Rounded.SkipNext, 28) { graph.media.next() }
        }
    }
}
