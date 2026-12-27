package io.github.notchisland.core

import com.anthropic.client.okhttp.AnthropicOkHttpClient
import kotlinx.serialization.Serializable
import kotlinx.serialization.Transient
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonPrimitive
import java.util.UUID
import kotlin.math.ceil
import kotlin.math.floor
import kotlin.math.max
import kotlin.math.roundToInt

// MARK: - Themes

@Serializable
enum class IslandTheme(val title: String) {
    Black("Black"), Album("Album color"), Midnight("Midnight"), Graphite("Graphite"), Aurora("Aurora"), Sunset("Sunset");

    /** Top and bottom ARGB colors of the island's gradient. Album uses the artwork's color. */
    fun colors(albumArgb: Int? = null): Pair<Int, Int> = when (this) {
        Album -> 0xFF000000.toInt() to darken(albumArgb ?: 0xFF30D158.toInt(), 0.45)
        Midnight -> 0xFF05070F.toInt() to 0xFF14204A.toInt()
        Graphite -> 0xFF141416.toInt() to 0xFF34343A.toInt()
        Aurora -> 0xFF03100D.toInt() to 0xFF0E4A3C.toInt()
        Sunset -> 0xFF120608.toInt() to 0xFF5A1F2A.toInt()
        Black -> 0xFF000000.toInt() to 0xFF000000.toInt()
    }

    companion object {
        /** Mixes a color toward black, so text stays readable on it. */
        fun darken(argb: Int, amount: Double): Int {
            fun d(shift: Int) = ((argb shr shift and 0xFF) * (1 - amount)).roundToInt().coerceIn(0, 255)
            return (0xFF shl 24) or (d(16) shl 16) or (d(8) shl 8) or d(0)
        }
    }
}

// MARK: - Shortcuts

/** A button in the Shortcuts widget: opens a website, a link (spotify:, tel:…) or an app. */
@Serializable
data class IslandShortcut(
    val id: String = UUID.randomUUID().toString(),
    val name: String = "",
    /** A URL, or "app:<package name>" for an installed app. */
    val target: String = "",
) {
    @Transient val isApp: Boolean = target.startsWith("app:")
    @Transient val isWeb: Boolean = target.startsWith("http://", true) || target.startsWith("https://", true)

    companion object {
        /** "example.com" becomes "https://example.com", so a typed address works. */
        fun normalizeTarget(target: String): String {
            val t = target.trim()
            if (t.isEmpty()) return t
            if (Regex("^[a-zA-Z][a-zA-Z0-9+.-]*:").containsMatchIn(t)) return t
            return if ('.' in t && ' ' !in t) "https://$t" else t
        }

        /** A name from the target when none is given: the site's host. */
        fun defaultName(target: String): String {
            val host = Regex("^[a-zA-Z][a-zA-Z0-9+.-]*://([^/:?#]+)").find(target)?.groupValues?.get(1)
            if (host != null) return host.removePrefix("www.")
            return target.substringAfter("app:").substringAfterLast('.').replaceFirstChar { it.uppercase() }
        }
    }
}

// MARK: - Calendar meeting links

object MeetingLink {
    private val pattern = Regex(
        """https://[A-Za-z0-9.-]*(zoom\.us/(j|my|s|w)/|meet\.google\.com/|teams\.microsoft\.com/l/meetup-join/|teams\.live\.com/meet/|webex\.com/(meet|join)/|[a-z0-9-]+\.webex\.com/|whereby\.com/|meet\.jit\.si/|chime\.aws/)[^\s<>"')\]]*""",
        RegexOption.IGNORE_CASE,
    )

    /** The first video-call link (Zoom, Meet, Teams, Webex, Whereby, Jitsi, Chime) in the given texts. */
    fun find(vararg texts: String?): String? {
        for (text in texts) {
            if (text.isNullOrEmpty()) continue
            pattern.find(text)?.let { return it.value.trimEnd('.', ',', ';') }
        }
        return null
    }

    /** "Zoom", "Meet", "Teams"… for the button. */
    fun serviceName(url: String): String {
        val lower = url.lowercase()
        return when {
            "zoom.us" in lower -> "Zoom"
            "meet.google" in lower -> "Meet"
            "teams." in lower -> "Teams"
            "webex" in lower -> "Webex"
            "whereby" in lower -> "Whereby"
            "jit.si" in lower -> "Jitsi"
            else -> "Call"
        }
    }
}

// MARK: - Timer, stopwatch and focus

@Serializable
enum class TimerMode { Timer, Stopwatch, Focus }

enum class FocusPhase { Work, Break }

/**
 * The timer widget's state. Pure: every change returns a new state, and the time left is
 * computed from the clock (milliseconds), so it stays right while the phone sleeps.
 */
data class TimerState(
    val mode: TimerMode = TimerMode.Timer,
    val running: Boolean = false,
    /** Length of the current countdown in seconds (Timer and Focus). */
    val duration: Double = 300.0,
    val startedAt: Long? = null,
    /** Seconds counted before the current run (pauses). */
    val banked: Double = 0.0,
    val phase: FocusPhase = FocusPhase.Work,
    val sessions: Int = 0,
) {
    val countsDown: Boolean get() = mode != TimerMode.Stopwatch
    val isIdle: Boolean get() = !running && banked == 0.0

    fun elapsed(now: Long): Double = banked + if (running && startedAt != null) max(0.0, (now - startedAt) / 1000.0) else 0.0
    fun remaining(now: Long): Double = max(0.0, duration - elapsed(now))
    fun progress(now: Long): Double = if (countsDown && duration > 0) (elapsed(now) / duration).coerceIn(0.0, 1.0) else 0.0

    /** Time left for countdowns, time elapsed for the stopwatch. */
    fun display(now: Long): String = TimeFormat.clock(if (countsDown) ceil(remaining(now)) else floor(elapsed(now)))

    fun start(now: Long) = if (running) this else copy(running = true, startedAt = now)
    fun pause(now: Long) = if (running) copy(running = false, banked = elapsed(now), startedAt = null) else this
    fun reset() = copy(running = false, banked = 0.0, startedAt = null, phase = FocusPhase.Work)

    fun withMode(mode: TimerMode, timerMinutes: Int, focusMinutes: Int) = TimerState(
        mode = mode,
        duration = (if (mode == TimerMode.Focus) focusMinutes else timerMinutes) * 60.0,
        sessions = sessions,
    )

    fun withMinutes(minutes: Int) = if (isIdle && countsDown) copy(duration = minutes.coerceIn(1, 600) * 60.0) else this

    /**
     * Called on every tick. When a countdown reaches zero it returns what finished; Focus
     * then switches between work and break and keeps going.
     */
    fun tick(now: Long, focusMinutes: Int, breakMinutes: Int): Pair<TimerState, String?> {
        if (!running || !countsDown || remaining(now) > 0) return this to null
        if (mode == TimerMode.Timer) return reset() to "Time's up"
        return if (phase == FocusPhase.Work) {
            copy(phase = FocusPhase.Break, duration = breakMinutes * 60.0, banked = 0.0, startedAt = now, sessions = sessions + 1) to
                "Focus done: take a break"
        } else {
            copy(phase = FocusPhase.Work, duration = focusMinutes * 60.0, banked = 0.0, startedAt = now) to "Break's over: back to it"
        }
    }
}

// MARK: - Score alerts

object ScoreAlert {
    /** What to flash when a followed game changes: a score, kick-off or the final result. */
    fun detect(before: Game?, after: Game?): String? {
        if (before == null || after == null || before.id != after.id) return null
        fun line(g: Game) = "${g.away.team.shortLabel} ${g.away.score ?: "0"} – ${g.home.score ?: "0"} ${g.home.team.shortLabel}"
        if (before.state == GameState.Pre && after.state == GameState.Live) return "Kick-off · " + line(after)
        if (before.state != GameState.Post && after.state == GameState.Post) return "Final · " + line(after)
        if (after.state == GameState.Live && (before.home.score != after.home.score || before.away.score != after.away.score)) {
            val homeUp = (after.home.score?.toDoubleOrNull() ?: 0.0) > (before.home.score?.toDoubleOrNull() ?: 0.0)
            val scorer = if (homeUp) after.home.team.shortLabel else after.away.team.shortLabel
            return "$scorer scores! · " + line(after)
        }
        return null
    }
}

// MARK: - Claude

class ClaudeException(message: String) : Exception(message)

/** A turn in the Ask Claude conversation. */
data class ChatTurn(val fromUser: Boolean, val text: String)

/**
 * Ask Claude and lyrics translation, through the official Anthropic SDK with your own API key.
 * Uses Claude Opus 5.5 with server-side fallbacks, so a declined request is re-served by
 * another model instead of failing. Blocking: call from a background thread.
 */
object ClaudeAssistant {
    const val MODEL = "claude-opus-5-5"
    const val FALLBACK_BETA = "server-side-fallback-2026-07-01"

    private const val ASK_SYSTEM =
        "You are Claude, answering inside NotchIsland, a small panel at the top of the user's phone screen. " +
            "Keep answers short and direct: a few sentences or a short list. Use plain text, no Markdown headings or tables."

    private fun client(apiKey: String) = AnthropicOkHttpClient.builder().apiKey(apiKey).build()

    fun ask(apiKey: String, conversation: List<ChatTurn>): String {
        if (apiKey.isBlank()) throw ClaudeException("Add your Anthropic API key in NotchIsland's Claude settings first.")
        val params = com.anthropic.models.beta.messages.MessageCreateParams.builder()
            .model(MODEL)
            .maxTokens(16000L)
            .addBeta(FALLBACK_BETA)
            .fallbacksDefault()
            .system(ASK_SYSTEM)
            .outputConfig(com.anthropic.models.beta.messages.BetaOutputConfig.builder()
                .effort(com.anthropic.models.beta.messages.BetaOutputConfig.Effort.LOW).build())
        for (turn in conversation.takeLast(20)) {
            if (turn.fromUser) params.addUserMessage(turn.text) else params.addAssistantMessage(turn.text)
        }
        val response = client(apiKey).beta().messages().create(params.build())
        if (response.stopReason().orElse(null) == com.anthropic.models.beta.messages.BetaStopReason.REFUSAL) throw ClaudeException("Claude declined to answer that one.")
        val text = response.content().mapNotNull { block -> block.text().map { it.text() }.orElse(null) }.joinToString("\n").trim()
        return text.ifEmpty { throw ClaudeException("Claude's reply was empty. Try again.") }
    }

    /** Translates lyric lines into [language], one output line per input line. */
    fun translate(apiKey: String, lines: List<String>, language: String): List<String> {
        if (apiKey.isBlank()) throw ClaudeException("Add your Anthropic API key in NotchIsland's Claude settings first.")
        val schema = com.anthropic.models.beta.messages.BetaJsonOutputFormat.Schema.builder()
            .putAdditionalProperty("type", com.anthropic.core.JsonValue.from("object"))
            .putAdditionalProperty("properties", com.anthropic.core.JsonValue.from(
                mapOf("translations" to mapOf("type" to "array", "items" to mapOf("type" to "string")))))
            .putAdditionalProperty("required", com.anthropic.core.JsonValue.from(listOf("translations")))
            .putAdditionalProperty("additionalProperties", com.anthropic.core.JsonValue.from(false))
            .build()
        val numbered = lines.mapIndexed { i, l -> "${i + 1}. $l" }.joinToString("\n")
        val params = com.anthropic.models.beta.messages.MessageCreateParams.builder()
            .model(MODEL)
            .maxTokens(16000L)
            .addBeta(FALLBACK_BETA)
            .fallbacksDefault()
            .system(
                "Translate song lyrics into $language. Return exactly one translation per numbered input line, in order, " +
                    "without the numbers. Keep the meaning and tone; don't explain. If a line is already in that language, " +
                    "or is a sound like \"♪\" or \"oh\", return it unchanged. An empty line stays empty.",
            )
            .outputConfig(com.anthropic.models.beta.messages.BetaOutputConfig.builder()
                .effort(com.anthropic.models.beta.messages.BetaOutputConfig.Effort.LOW)
                .format(com.anthropic.models.beta.messages.BetaJsonOutputFormat.builder().schema(schema).build())
                .build())
            .addUserMessage(numbered)
            .build()
        val response = client(apiKey).beta().messages().create(params)
        if (response.stopReason().orElse(null) == com.anthropic.models.beta.messages.BetaStopReason.REFUSAL) throw ClaudeException("Claude declined to translate this song.")
        val text = response.content().firstNotNullOfOrNull { block -> block.text().map { it.text() }.orElse(null) }
            ?: throw ClaudeException("Claude's reply couldn't be read.")
        return alignTranslations(text, lines.size)
    }

    private val json = Json { ignoreUnknownKeys = true }

    /** Reads {"translations": [...]} and pads or trims it to the number of lines. */
    fun alignTranslations(text: String, count: Int): List<String> {
        val result = try {
            (json.parseToJsonElement(text) as JsonObject)["translations"]!!.jsonArray.map { it.jsonPrimitive.content }.toMutableList()
        } catch (e: Exception) {
            throw ClaudeException("Claude's translation couldn't be read.")
        }
        while (result.size < count) result += ""
        return result.take(count)
    }
}
