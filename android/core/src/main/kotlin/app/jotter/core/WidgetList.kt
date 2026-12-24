package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import java.time.DayOfWeek
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.temporal.TemporalAdjusters

/** One recording as the list widget on the home screen shows it. */
data class WidgetNote(
    val key: String,
    val title: String,
    /** When it was recorded, epoch millis. */
    val at: Long,
    /** Null until it has been read from the file. */
    val durationMs: Long?,
    val unread: Boolean,
    val starred: Boolean,
    /** The start of the transcript on one line; empty when there is none or no widget shows it. */
    val snippet: String = "",
)

/** How the list widget lays out a recording. */
enum class WidgetLayout(val id: String) {
    /** One line: title and time, without headings. */
    Compact("compact"),
    /** As in the app: headings by day, title, time and duration below. */
    App("app"),
    /** Headings by day, title and the start of the transcript. */
    Transcript("transcript");

    companion object {
        fun fromId(id: String?) = entries.firstOrNull { it.id == id } ?: App
    }
}

/** The headings of the list, as in the app: by how long ago a recording was made. */
enum class DayGroup { Today, Yesterday, Week, Month, Year, Older }

/**
 * What the list widget needs that is not Android: the list as it is kept for the widget (the widget never reads the audio
 * folder itself, and never asks Google Drive), the rows it shows, and the line of transcript under a title.
 */
object WidgetList {
    sealed interface Row {
        data class Heading(val group: DayGroup) : Row
        data class Item(val note: WidgetNote, val group: DayGroup) : Row
    }

    /** How much of a transcript is kept for the line under the title. */
    const val SNIPPET_LENGTH = 140

    /** Below this height (dp) the layout of the app has no room: the widget shows the compact rows instead. */
    const val COMPACT_BELOW_DP = 200

    /** The layout a widget of this height really shows. */
    fun effectiveLayout(chosen: WidgetLayout, heightDp: Int): WidgetLayout =
        if (chosen == WidgetLayout.App && heightDp in 1 until COMPACT_BELOW_DP) WidgetLayout.Compact else chosen

    /** Same rule as the list in the app (and Jotter.Core NoteGroups on the desktop). */
    fun dayGroup(day: LocalDate, today: LocalDate, firstDayOfWeek: DayOfWeek): DayGroup = when {
        !day.isBefore(today) -> DayGroup.Today
        day == today.minusDays(1) -> DayGroup.Yesterday
        !day.isBefore(today.with(TemporalAdjusters.previousOrSame(firstDayOfWeek))) -> DayGroup.Week
        day.year != today.year -> DayGroup.Older
        day.month == today.month -> DayGroup.Month
        else -> DayGroup.Year
    }

    /** Newest first; with [headings] a heading goes before the first recording of each group. */
    fun rows(notes: List<WidgetNote>, zone: ZoneId, today: LocalDate, firstDayOfWeek: DayOfWeek, headings: Boolean): List<Row> {
        val out = ArrayList<Row>(notes.size + 6)
        var last: DayGroup? = null
        for (note in notes.sortedByDescending { it.at }) {
            val group = dayGroup(Instant.ofEpochMilli(note.at).atZone(zone).toLocalDate(), today, firstDayOfWeek)
            if (headings && group != last) out += Row.Heading(group)
            last = group
            out += Row.Item(note, group)
        }
        return out
    }

    /** The start of a transcript on one line: line breaks and runs of blanks become one blank. */
    fun snippet(transcript: String): String {
        val line = transcript.trim().replace(Regex("""\s+"""), " ").trimEnd('\uFFFD')
        return if (line.length <= SNIPPET_LENGTH) line else line.take(SNIPPET_LENGTH).trimEnd() + "…"
    }

    fun encode(notes: List<WidgetNote>): String = JsonArray(notes.map { n ->
        JsonObject(buildMap<String, JsonElement> {
            put("key", JsonPrimitive(n.key))
            put("title", JsonPrimitive(n.title))
            put("at", JsonPrimitive(n.at))
            n.durationMs?.let { put("ms", JsonPrimitive(it)) }
            if (n.unread) put("unread", JsonPrimitive(true))
            if (n.starred) put("star", JsonPrimitive(true))
            if (n.snippet.isNotEmpty()) put("text", JsonPrimitive(n.snippet))
        })
    }).toString()

    /** Empty for a missing or damaged file: the widget then shows no recordings until the app writes the list again. */
    fun decode(text: String?): List<WidgetNote> {
        if (text.isNullOrBlank()) return emptyList()
        return try {
            Json.parseToJsonElement(text).jsonArray.mapNotNull { e ->
                val o = e.jsonObject
                val key = o["key"]?.jsonPrimitive?.contentOrNull ?: return@mapNotNull null
                WidgetNote(
                    key = key,
                    title = o["title"]?.jsonPrimitive?.contentOrNull ?: key,
                    at = o["at"]?.jsonPrimitive?.longOrNull ?: 0L,
                    durationMs = o["ms"]?.jsonPrimitive?.longOrNull,
                    unread = o["unread"]?.jsonPrimitive?.booleanOrNull == true,
                    starred = o["star"]?.jsonPrimitive?.booleanOrNull == true,
                    snippet = o["text"]?.jsonPrimitive?.contentOrNull.orEmpty(),
                )
            }
        } catch (e: Exception) {
            emptyList()
        }
    }
}
