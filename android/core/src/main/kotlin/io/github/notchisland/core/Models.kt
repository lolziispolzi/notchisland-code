package io.github.notchisland.core

import kotlinx.serialization.Serializable
import kotlin.math.abs
import kotlin.math.floor
import kotlin.math.log10
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin

/** The widgets the island can show. Each one is a tab while the island is open. */
@Serializable
enum class WidgetKind(val title: String, val shortTitle: String) {
    Media("Now Playing", "Music"),
    Weather("Weather", "Weather"),
    Calendar("Calendar", "Calendar"),
    Sports("Sports", "Sports"),
    Drop("Drop Zone", "Drop"),
    Notes("Notes", "Notes"),
    Timer("Timer & Focus", "Timer"),
    Shortcuts("Shortcuts", "Shortcuts"),
    Ask("Ask Claude", "Claude"),
    Mirror("Mirror", "Mirror");

    companion object {
        /** Widgets added after the first release start hidden, except Timer; turn them on in the customize bar. */
        val hiddenByDefault: Set<WidgetKind> = setOf(Shortcuts, Ask, Mirror)
    }
}

@Serializable
enum class IslandSize(val title: String, val openWidthDp: Int, val openHeightDp: Int) {
    Compact("Compact", 340, 200),
    Regular("Regular", 360, 230),
    Large("Large", 380, 270),
}

@Serializable
enum class TemperatureUnit(val apiValue: String, val windUnit: String, val windLabel: String) {
    Celsius("celsius", "kmh", "km/h"),
    Fahrenheit("fahrenheit", "mph", "mph");

    companion object {
        /** Fahrenheit in the regions that use it, Celsius elsewhere. */
        fun localeDefault(region: String): TemperatureUnit =
            if (region in setOf("US", "LR", "MM", "BS", "BZ", "KY", "PW")) Fahrenheit else Celsius
    }
}

@Serializable
enum class LyricsStyle(val title: String) {
    Off("Off"),
    CoverAndLyrics("Cover and lyrics"),
    BigLyrics("Big lyrics"),
    BottomLine("Bottom line"),
    Stars("Stars"),
}

@Serializable
enum class LyricsTextSize(val title: String, val scale: Float) {
    Small("Small", 0.8f),
    Medium("Medium", 1f),
    Large("Large", 1.3f),
}

/** What the lock-screen player shows; tapping the cover steps through them. */
@Serializable
enum class LockScreenMode { Compact, Cover, Lyrics;

    val next: LockScreenMode get() = entries[(ordinal + 1) % entries.size]
}

/** What the island shows while closed, in priority order. */
enum class ClosedActivity(val sideWidthDp: Int) {
    None(0),
    Charging(56),
    LiveScore(64),
    UpcomingEvent(76),
    NowPlaying(36),
    Timer(56),
    ScoreAlert(96);

    companion object {
        /** Picks what the closed island shows. A flashed activity (like "Charging") wins. */
        fun pick(
            transient: ClosedActivity?,
            liveActivitiesOn: Boolean,
            sportsVisible: Boolean, gameIsLive: Boolean,
            calendarVisible: Boolean, hasHeadsUp: Boolean,
            mediaVisible: Boolean, isPlaying: Boolean,
            timerRunning: Boolean = false,
        ): ClosedActivity = when {
            transient != null -> transient
            // You started it yourself, so it shows even with live activities off.
            timerRunning -> Timer
            !liveActivitiesOn -> None
            sportsVisible && gameIsLive -> LiveScore
            calendarVisible && hasHeadsUp -> UpcomingEvent
            mediaVisible && isPlaying -> NowPlaying
            else -> None
        }
    }
}

/** A load that can be idle, in progress, or failed with a message. */
sealed interface LoadState {
    data object Idle : LoadState
    data object Loading : LoadState
    data class Failed(val message: String) : LoadState
}

val LoadState.errorMessage: String? get() = (this as? LoadState.Failed)?.message

object TimeFormat {
    /** "3:05" or "1:02:03". */
    fun clock(seconds: Double): String {
        if (!seconds.isFinite() || seconds <= 0) return "0:00"
        val total = floor(seconds).toInt()
        val hours = total / 3600
        val minutes = total % 3600 / 60
        val secs = total % 60
        return if (hours > 0) "%d:%02d:%02d".format(hours, minutes, secs) else "%d:%02d".format(minutes, secs)
    }
}

object AudioMath {
    /** Maps -50 dB…0 dB to 0…1. */
    fun normalized(rms: Double): Double {
        val decibels = 20 * log10(max(rms, 1e-6))
        return ((decibels + 50) / 50).coerceIn(0.0, 1.0)
    }

    /** A beat is a jump well above the recent average, at most ~3.5 per second. */
    fun isBeat(value: Double, average: Double, secondsSinceLastBeat: Double): Boolean =
        value > average + 0.08 && secondsSinceLastBeat > 0.28
}

object GlowPulse {
    /** Brightness without audio: a slow breath, plus a flash when a new lyric line starts. */
    fun intensity(sinceLineStart: Double?, time: Double): Double {
        val breath = 0.5 + 0.5 * sin(time * 1.6)
        val flash = sinceLineStart?.let { max(0.0, 1 - it / 0.8) } ?: 0.0
        return min(1.0, 0.3 + 0.15 * breath + 0.55 * flash)
    }

    /** Brightness with audio: loudness, plus a kick on each beat. */
    fun audioIntensity(level: Double, sinceBeat: Double): Double =
        min(1.0, 0.2 + 0.6 * level + 0.3 * max(0.0, 1 - sinceBeat / 0.25))
}

/** Picks a vivid accent from album art pixels (ARGB ints), for the glow and tints. */
object ArtworkPalette {
    fun accent(pixels: IntArray): Int? {
        if (pixels.isEmpty()) return null
        var r = 0.0
        var g = 0.0
        var b = 0.0
        var weight = 0.0
        for (p in pixels) {
            val pr = (p shr 16 and 0xff) / 255.0
            val pg = (p shr 8 and 0xff) / 255.0
            val pb = (p and 0xff) / 255.0
            val mx = max(pr, max(pg, pb))
            val mn = min(pr, min(pg, pb))
            val saturation = if (mx <= 0) 0.0 else (mx - mn) / mx
            // Favor colorful, not-too-dark pixels.
            val w = 0.05 + saturation * saturation * mx
            r += pr * w; g += pg * w; b += pb * w; weight += w
        }
        if (weight <= 0) return null
        return vivid(r / weight, g / weight, b / weight)
    }

    /** Raises brightness and saturation so the color reads on black. */
    private fun vivid(r: Double, g: Double, b: Double): Int {
        val mx = max(r, max(g, b))
        val mn = min(r, min(g, b))
        if (mx <= 0.001) return 0xFFFFFFFF.toInt()
        val d = mx - mn
        var h = when {
            d <= 0 -> 0.0
            mx == r -> ((g - b) / d) % 6
            mx == g -> (b - r) / d + 2
            else -> (r - g) / d + 4
        } * 60
        if (h < 0) h += 360
        val s = (d / mx * 1.25).coerceIn(0.35, 1.0)
        val v = (mx * 1.35).coerceIn(0.75, 1.0)
        val c = v * s
        val x = c * (1 - abs(h / 60 % 2 - 1))
        val m = v - c
        val (rr, gg, bb) = when {
            h < 60 -> Triple(c, x, 0.0)
            h < 120 -> Triple(x, c, 0.0)
            h < 180 -> Triple(0.0, c, x)
            h < 240 -> Triple(0.0, x, c)
            h < 300 -> Triple(x, 0.0, c)
            else -> Triple(c, 0.0, x)
        }
        fun byte(value: Double) = ((value + m) * 255).toInt().coerceIn(0, 255)
        return (0xFF shl 24) or (byte(rr) shl 16) or (byte(gg) shl 8) or byte(bb)
    }
}
