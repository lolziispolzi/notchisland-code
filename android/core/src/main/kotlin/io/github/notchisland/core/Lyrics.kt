package io.github.notchisland.core

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import java.net.URLEncoder
import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.max
import kotlin.math.roundToInt

data class LyricLine(val id: Int, val time: Double, val text: String)

data class Lyrics(val synced: List<LyricLine>, val plain: List<String>, val instrumental: Boolean) {
    val isSynced: Boolean get() = synced.isNotEmpty()
}

/** The song playing now, as the media session reports it. */
data class Track(val title: String, val artist: String, val album: String, val duration: Double) {
    val key: String get() = "$title|$artist|$album"
}

/** Parser for LRC, the common synced-lyrics format: "[01:23.45] line of text". */
object Lrc {
    private val timeTag = Regex("""\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]""")

    fun parse(text: String): List<LyricLine> {
        var offset = 0.0
        val entries = mutableListOf<Pair<Double, String>>()
        for (raw in text.split('\n')) {
            val line = raw.trim()
            if (line.lowercase().startsWith("[offset:")) {
                offset = (line.drop(8).trimEnd(']').trim().toDoubleOrNull() ?: 0.0) / 1000
                continue
            }
            val matches = timeTag.findAll(line).toList()
            if (matches.isEmpty()) continue
            val last = matches.last()
            val lyric = line.substring(last.range.last + 1).trim()
            for (match in matches) {
                val minutes = match.groupValues[1].toDoubleOrNull() ?: continue
                val seconds = match.groupValues[2].replace(':', '.').toDoubleOrNull() ?: continue
                entries += (minutes * 60 + seconds) to lyric
            }
        }
        // A positive LRC offset means the lyrics should appear earlier. sortedBy is stable.
        return entries.sortedBy { it.first }
            .mapIndexed { index, (time, text) -> LyricLine(index, max(0.0, time - offset), text) }
    }

    /** Index of the line being sung at [time], or null before the first line. */
    fun index(time: Double, lines: List<LyricLine>): Int? {
        if (lines.isEmpty() || time < lines[0].time) return null
        var low = 0
        var high = lines.size - 1
        while (low < high) {
            val mid = (low + high + 1) / 2
            if (lines[mid].time <= time) low = mid else high = mid - 1
        }
        return low
    }
}

/** LRCLIB: free, open lyrics database with synced lyrics. No key needed. https://lrclib.net */
object LrcLib {
    @Serializable
    data class Record(
        val id: Int? = null,
        val trackName: String? = null,
        val artistName: String? = null,
        val albumName: String? = null,
        val duration: Double? = null,
        val instrumental: Boolean? = null,
        val plainLyrics: String? = null,
        val syncedLyrics: String? = null,
    )

    /** LRCLIB asks clients to identify themselves. */
    const val USER_AGENT = "NotchIsland/0.1 (open-source island app for Android)"
    private const val BASE = "https://lrclib.net/api/"
    private val json = Json { ignoreUnknownKeys = true }

    private fun q(name: String, value: String) = name + "=" + URLEncoder.encode(value, "UTF-8").replace("+", "%20")

    fun getUrl(track: Track): String {
        val query = mutableListOf(q("track_name", track.title), q("artist_name", track.artist))
        if (track.album.isNotEmpty()) query += q("album_name", track.album)
        if (track.duration > 0) query += q("duration", track.duration.roundToInt().toString())
        return BASE + "get?" + query.joinToString("&")
    }

    fun searchUrl(title: String, artist: String) = BASE + "search?" + q("track_name", title) + "&" + q("artist_name", artist)

    private val extras = Regex("""\s*[(\[](feat\.?|ft\.?|with|remaster|live|radio edit)[^)\]]*[)\]]""", RegexOption.IGNORE_CASE)

    /** "Song - Remastered 2011" and "Song (feat. X)" become "Song", for a looser search. */
    fun cleanTitle(title: String): String = extras.replace(title.substringBefore(" - "), "").trim()

    /** "Artist A, Artist B" becomes "Artist A". */
    fun primaryArtist(artist: String): String {
        var result = artist
        for (separator in listOf(", ", " & ", " feat. ", " x ")) result = result.substringBefore(separator)
        return result.trim()
    }

    fun fromRecord(record: Record): Lyrics? {
        val synced = Lrc.parse(record.syncedLyrics ?: "")
        val plain = (record.plainLyrics ?: "").split('\n').map { it.trim() }
        val hasPlain = plain.any { it.isNotEmpty() }
        val instrumental = record.instrumental ?: false
        if (synced.isEmpty() && !hasPlain && !instrumental) return null
        return Lyrics(synced, if (hasPlain) plain else emptyList(), instrumental)
    }

    /** Prefers synced lyrics whose duration matches the song. */
    fun best(records: List<Record>, duration: Double): Record? {
        fun matches(r: Record, within: Double) = duration <= 0 || r.duration == null || abs(r.duration - duration) <= within
        val synced = records.filter { !it.syncedLyrics.isNullOrEmpty() }
        return synced.firstOrNull { matches(it, 3.0) }
            ?: synced.firstOrNull { matches(it, 10.0) }
            ?: records.firstOrNull { !it.plainLyrics.isNullOrEmpty() && matches(it, 10.0) }
    }

    fun parseRecord(text: String): Record = json.decodeFromString(Record.serializer(), text)
    fun parseRecords(text: String): List<Record> = json.decodeFromString(text)

    enum class Outcome { Found, NotFound, Failed }

    /**
     * Looks the song up exactly, then with a looser search. [get] fetches a URL and
     * returns the body, or null for 404; it throws for other failures.
     */
    fun fetch(track: Track, get: (String) -> String?): Pair<Outcome, Lyrics?> = try {
        val exact = get(getUrl(track))?.let { parseRecord(it) }?.let(::fromRecord)
        if (exact != null) {
            Outcome.Found to exact
        } else {
            val records = get(searchUrl(cleanTitle(track.title), primaryArtist(track.artist)))?.let(::parseRecords) ?: emptyList()
            val lyrics = best(records, track.duration)?.let(::fromRecord)
            if (lyrics != null) Outcome.Found to lyrics else Outcome.NotFound to null
        }
    } catch (e: Exception) {
        Outcome.Failed to null
    }
}

/** The state of one frame of the Stars lyrics style: which line, how many words are lit. */
data class ConstellationFrame(val lineId: Int, val words: List<String>, val visibleCount: Int, val currentWord: String) {
    companion object {
        /** LRC times whole lines, so words are spread evenly over 85% of the line. */
        fun make(lines: List<LyricLine>, elapsed: Double): ConstellationFrame? {
            val index = Lrc.index(elapsed, lines) ?: return null
            val line = lines[index]
            val words = line.text.split(' ').filter { it.isNotEmpty() }
            if (words.isEmpty()) return ConstellationFrame(line.id, emptyList(), 0, "♪")
            val end = if (index + 1 < lines.size) lines[index + 1].time else line.time + 4
            val duration = max(end - line.time, 0.5)
            val progress = ((elapsed - line.time) / (duration * 0.85)).coerceIn(0.0, 1.0)
            val visible = ceil(progress * words.size).toInt().coerceIn(1, words.size)
            return ConstellationFrame(line.id, words, visible, words[visible - 1])
        }
    }
}

object ConstellationLayout {
    /** Places the stars of a line. Deterministic per line, so a line keeps its shape. */
    fun points(count: Int, seed: Int, width: Double, height: Double): List<Pair<Double, Double>> {
        if (count <= 0) return emptyList()
        var state = (seed.toLong() * 2_654_435_761L + 1_013_904_223L).toULong() or 1UL
        fun random(): Double {
            state = state * 6_364_136_223_846_793_005UL + 1_442_695_040_888_963_407UL
            return (state shr 11).toDouble() / (1UL shl 53).toDouble()
        }
        return (0 until count).map { i ->
            val base = if (count == 1) 0.5 else i.toDouble() / (count - 1)
            val x = (0.08 + 0.84 * base + (random() - 0.5) * 0.08) * width
            val y = (0.15 + 0.7 * random()) * height
            x to y
        }
    }
}
