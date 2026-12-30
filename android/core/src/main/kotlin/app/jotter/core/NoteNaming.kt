package app.jotter.core

import java.time.LocalDateTime
import java.time.format.DateTimeFormatter

/**
 * File names like "2026-12-03 0505 (2) - Title.m4a". The first recording of a minute has no counter. Until December 2026 the
 * time carried an "h" ("0505h"); such names are still read everywhere and lose the "h" when the note gets a new title.
 * Port of Jotter.Core NoteNaming.
 */
object NoteNaming {
    private val done = Regex("""^\d{4}-\d{2}-\d{2} \d{4}h?( \(\d+\))? - .+$""")
    private val legacy = Regex("""^\d{4}-\d{2}-\d{2} (\d{4}h?|\d{2}-\d{2})( \(\d+\))? .+$""")
    private val placeholder = Regex("""^(neue )?(recording|aufnahme|voice|sprachaufnahme)( \d+)?$""", RegexOption.IGNORE_CASE)
    private val recorded = Regex("""(\d{4})-(\d{2})-(\d{2})[ _T](\d{2})[-.:](\d{2})""")
    private val current = Regex("""^(\d{4})-(\d{2})-(\d{2}) (\d{2})(\d{2})h?(?: \((\d+)\))?(?:(?: - | ).*)?$""")
    private val titlePart = Regex("""^\d{4}-\d{2}-\d{2} (?:\d{4}h?|\d{2}-\d{2})(?: \(\d+\))?(?: - | )(.+)$""")
    private val prefixFormat = DateTimeFormatter.ofPattern("yyyy-MM-dd HHmm")

    private val counterPart = Regex("""^ \((\d+)\)( .*)?$""")

    private val untitled = Regex("""^\d{4}-\d{2}-\d{2} \d{4}h?( \(\d+\))?$""")

    fun isAlreadyNamed(nameWithoutExtension: String): Boolean {
        if (untitled.matches(nameWithoutExtension)) return false
        if (done.matches(nameWithoutExtension)) return true
        return legacy.matches(nameWithoutExtension) && !placeholder.matches(titleOf(nameWithoutExtension).trim())
    }

    /** Recording time from names like "Recording 2026-12-05 15-52"; null when the name has none. */
    fun timeFromFileName(nameWithoutExtension: String): LocalDateTime? {
        val m = recorded.find(nameWithoutExtension) ?: return currentTime(nameWithoutExtension)
        return try {
            val g = m.groupValues
            LocalDateTime.of(g[1].toInt(), g[2].toInt(), g[3].toInt(), g[4].toInt(), g[5].toInt())
        } catch (e: java.time.DateTimeException) {
            null
        }
    }

    /** Recording time of a name in the current format or with a recorder timestamp; null when the name has none. */
    fun recordedAt(nameWithoutExtension: String): LocalDateTime? =
        currentTime(nameWithoutExtension) ?: timeFromFileName(nameWithoutExtension)

    private fun currentTime(name: String): LocalDateTime? {
        val g = current.find(name)?.groupValues ?: return null
        return try {
            LocalDateTime.of(g[1].toInt(), g[2].toInt(), g[3].toInt(), g[4].toInt(), g[5].toInt())
        } catch (e: java.time.DateTimeException) {
            null
        }
    }

    /** Name of a not yet titled recording: "2026-12-11 1930", with " (2)" ... when the minute is taken. Same scheme as the Windows app. */
    fun placeholderName(t: LocalDateTime, existing: Collection<String>): String {
        val c = nextCounter(t, existing)
        return prefix(t) + if (c <= 1) "" else " ($c)"
    }

    fun prefix(t: LocalDateTime): String = t.format(prefixFormat)

    fun build(t: LocalDateTime, counter: Int, title: String): String {
        val c = if (counter <= 1) "" else " ($counter)"
        return "${prefix(t)}$c - ${sanitizeTitle(title)}"
    }

    private fun usedCounters(t: LocalDateTime, existing: Collection<String>): Set<Int> {
        val p = prefix(t)
        val used = mutableSetOf<Int>()
        for (n in existing) {
            if (!n.startsWith(p)) continue
            val rest = n.substring(p.length).removePrefix("h")   // a name in the former format takes its counter just the same
            val m = counterPart.find(rest)   // also "(2) Title" of the former scheme without " - "
            if (m != null) used.add(m.groupValues[1].toInt())
            else if (rest.isEmpty() || rest.startsWith(" - ") || rest.startsWith(" ")) used.add(1)
        }
        return used
    }

    /** Next free counter for this minute (1 = no counter shown). */
    fun nextCounter(t: LocalDateTime, existing: Collection<String>): Int {
        val used = usedCounters(t, existing)
        var i = 1
        while (i in used) i++
        return i
    }

    /**
     * The new name of an existing note whose title changed: keeps time and counter when the name is already in the
     * current format, otherwise takes the time from the name or [fallbackTime] and the next free counter.
     */
    fun renamedFor(oldName: String, title: String, otherNames: Collection<String>, fallbackTime: LocalDateTime): String {
        val m = current.find(oldName)
        if (m != null) {
            try {
                val g = m.groupValues
                val t = LocalDateTime.of(g[1].toInt(), g[2].toInt(), g[3].toInt(), g[4].toInt(), g[5].toInt())
                val counter = if (g[6].isNotEmpty()) g[6].toInt() else 1
                if (counter !in usedCounters(t, otherNames)) return build(t, counter, title)
                return build(t, nextCounter(t, otherNames), title)
            } catch (e: java.time.DateTimeException) {
                // not a real date: fall through
            }
        }
        val whenAt = timeFromFileName(oldName) ?: fallbackTime
        return build(whenAt, nextCounter(whenAt, otherNames), title)
    }

    private val minute = Regex("""^(\d{4}-\d{2}-\d{2}) (\d{4})h?(?: \((\d+)\))?(?: .*)?$""")

    /**
     * What stays the same when a recording gets its title ("2026-12-21 0503" and "2026-12-21 0503 - Title" both give
     * "2026-12-21 0503 1"): date, time and counter. Null for names that do not start with a recording time.
     */
    fun recordingKey(nameWithoutExtension: String): String? {
        val g = minute.find(nameWithoutExtension)?.groupValues ?: return null
        return "${g[1]} ${g[2]} ${g[3].ifEmpty { "1" }}"
    }

    /**
     * The name a note has now when something else renamed it between two looks at the folder: its old name is gone, and exactly
     * one note has its date, time and counter, one that was not there before. Null in every other case: still there, deleted, a
     * name without a time, or more than one that fits.
     */
    fun renamedTo(name: String, before: Collection<String>, now: Collection<String>): String? {
        val key = recordingKey(name) ?: return null
        if (name in now || name !in before) return null
        return now.filter { recordingKey(it) == key }.singleOrNull()?.takeIf { it !in before }
    }

    /** A recording listed as [listed] got a title of its own since, by hand or on another device: that one stays. */
    fun titledSince(listed: String, now: String): Boolean = now != listed && isAlreadyNamed(now)

    /** The title of a named note ("2026-12-03 0505 (2) - Title" gives "Title"); the whole name if it has no date part. */
    fun titleOf(nameWithoutExtension: String): String =
        titlePart.find(nameWithoutExtension)?.groupValues?.get(1) ?: nameWithoutExtension

    fun sanitizeTitle(title: String): String {
        val bad = "<>:\"/\\|?*"
        val sb = StringBuilder()
        for (ch in title.trim()) sb.append(if (ch in bad) ' ' else ch)
        var s = sb.toString().replace(Regex("""\s+"""), " ").trim().trimEnd('.')
        if (s.length > 70) s = s.substring(0, 70).trimEnd()
        return if (s.isEmpty()) "Note" else s
    }
}
