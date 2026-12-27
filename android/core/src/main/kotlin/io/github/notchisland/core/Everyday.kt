package io.github.notchisland.core

import kotlinx.serialization.Serializable
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import java.util.Locale
import java.util.UUID
import kotlin.math.ceil

// MARK: - Calendar

data class CalendarEvent(
    val id: Long,
    val title: String,
    val start: LocalDateTime,
    val end: LocalDateTime,
    val isAllDay: Boolean,
    val location: String? = null,
    /** ARGB color of the event's calendar. */
    val color: Int = 0xFFFF9F0A.toInt(),
    /** Zoom, Meet, Teams or Webex link found in the event, for a Join button. */
    val meetingUrl: String? = null,
)

object RelativeTime {
    /** "now", "in 8m", "in 2h". */
    fun countdown(start: LocalDateTime, now: LocalDateTime): String {
        val minutes = ceil(java.time.Duration.between(now, start).toMillis() / 60_000.0).toInt()
        return when {
            minutes <= 0 -> "now"
            minutes < 60 -> "in ${minutes}m"
            else -> "in ${minutes / 60}h"
        }
    }

    /** "Today · 3:00 PM", "Tomorrow · All day", "Thu · 9:30 AM". */
    fun eventLabel(start: LocalDateTime, isAllDay: Boolean, now: LocalDateTime, locale: Locale = Locale.getDefault()): String {
        val day = when (start.toLocalDate()) {
            now.toLocalDate() -> "Today"
            now.toLocalDate().plusDays(1) -> "Tomorrow"
            else -> start.format(DateTimeFormatter.ofPattern("EEE", locale))
        }
        // Newer locale data puts a narrow no-break space before AM/PM; use a plain space.
        val time = if (isAllDay) "All day"
        else start.format(DateTimeFormatter.ofLocalizedTime(FormatStyle.SHORT).withLocale(locale)).replace(' ', ' ')
        return "$day · $time"
    }
}

object CalendarLogic {
    /** The first timed event that starts within [leadMinutes] from now. */
    fun headsUp(events: List<CalendarEvent>, now: LocalDateTime, leadMinutes: Int): CalendarEvent? =
        events.filter { !it.isAllDay && it.start.isAfter(now) && !it.start.isAfter(now.plusMinutes(leadMinutes.toLong())) }
            .minByOrNull { it.start }

    /** Events that haven't ended, soonest first. */
    fun upcoming(events: List<CalendarEvent>, now: LocalDateTime): List<CalendarEvent> =
        events.filter { it.end.isAfter(now) }.sortedWith(compareBy({ it.start }, { it.title }))

    /** The next whole hour, for a new event's default start. */
    fun nextHour(now: LocalDateTime): LocalDateTime = now.withMinute(0).withSecond(0).withNano(0).plusHours(1)
}

// MARK: - Notes

@Serializable
enum class NoteColor(val argb: Long) {
    Yellow(0xFFFFD640), Pink(0xFFFF7399), Blue(0xFF59A6FF), Green(0xFF66D980), Purple(0xFFB380FF)
}

@Serializable
data class Note(
    val id: String = UUID.randomUUID().toString(),
    val text: String = "",
    val color: NoteColor = NoteColor.Yellow,
    /** Pinned notes are "important": they stay at the top of the list. */
    val isPinned: Boolean = false,
    val updatedAt: Long = System.currentTimeMillis(),
) {
    /** First non-empty line, shortened. */
    val title: String
        get() {
            val line = text.split('\n').map { it.trim() }.firstOrNull { it.isNotEmpty() } ?: return "New Note"
            return if (line.length > 40) line.take(40) + "…" else line
        }
}

object NotesLogic {
    /** Pinned first, then most recently edited. */
    fun sorted(notes: List<Note>): List<Note> =
        notes.sortedWith(compareByDescending<Note> { it.isPinned }.thenByDescending { it.updatedAt })
}

// MARK: - Drop zone

object ShelfLogic {
    /** "report.pdf" becomes "report 2.pdf", "report 3.pdf", … if the name is taken. */
    fun uniqueName(name: String, exists: (String) -> Boolean): String {
        if (!exists(name)) return name
        val dot = name.lastIndexOf('.')
        val stem = if (dot > 0) name.substring(0, dot) else name
        val ext = if (dot > 0) name.substring(dot) else ""
        var n = 2
        while (exists("$stem $n$ext")) n++
        return "$stem $n$ext"
    }

    fun countLabel(count: Int) = if (count == 1) "1 item" else "$count items"
}
