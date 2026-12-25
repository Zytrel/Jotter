package app.jotter.core

import java.time.LocalDateTime
import java.time.format.DateTimeFormatter

/**
 * The recording date of a note as it is fixed on Drive: a property of its recording (of the transcript for a note without one),
 * written with the first upload and never changed afterwards. A name can be changed by hand and a file's time moves with every
 * sync; this stays. The value is the time of day where it was recorded, like the time in a name, so that every device shows the
 * same whatever its time zone. Same format and rules as the Windows app (RecordedDate.cs).
 */
object RecordedDate {
    const val PROPERTY = "jotterRecorded"

    /**
     * How many notes from before this property existed get theirs in one sync (two small requests each). The next syncs go on, so
     * a large folder is through after a while without a burst of requests.
     */
    const val PER_SYNC = 20

    private val FORMAT = DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm", java.util.Locale.ROOT)
    private val SHAPE = Regex("[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}")

    /** No phone or watch recorded anything before: such a time comes from a clock that was not set. */
    private val EARLIEST = LocalDateTime.of(2000, 1, 1, 0, 0)

    fun encode(recorded: LocalDateTime): String = recorded.format(FORMAT)

    /** Null for anything that is no date this version understands: the note is then treated as if it had none. */
    fun decode(text: String?): LocalDateTime? {
        if (text == null || !SHAPE.matches(text)) return null
        return try { LocalDateTime.parse(text).takeUnless { it.isBefore(EARLIEST) } } catch (e: java.time.DateTimeException) { null }
    }

    /**
     * The value to fix for a file, or null when nothing reliable is known (then nothing is written). The date in the name counts.
     * A recording without one takes [changed], the time its file had on the device that uploaded it: never before the recording,
     * unlike the time of a downloaded file the same for every device. A transcript's own time says nothing about the recording.
     * A date before 2000, or after [latest] (the upload; a day is allowed for time zones), is not believed.
     */
    fun toFix(file: String, changed: LocalDateTime?, latest: LocalDateTime): String? {
        val recorded = NoteNaming.recordedAt(file.substringBeforeLast('.')) ?: changed.takeUnless { NoteIds.isTranscript(file) } ?: return null
        return if (recorded.isBefore(EARLIEST) || recorded.isAfter(latest.plusDays(1))) null else encode(recorded)
    }

    /** The dates the last sync saw on Drive, by note name in lower case. A recording's date counts before its transcript's. */
    fun byNote(known: Collection<SyncEntry>): Map<String, LocalDateTime> {
        val dates = HashMap<String, LocalDateTime>()
        for (e in known.sortedBy { NoteIds.isTranscript(it.name) }) decode(e.recorded)?.let { dates.putIfAbsent(e.name.substringBeforeLast('.').lowercase(), it) }
        return dates
    }
}
