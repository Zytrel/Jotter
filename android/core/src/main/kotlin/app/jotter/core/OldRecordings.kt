package app.jotter.core

import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId

/**
 * The setting "Delete old recordings" as the devices share it: a property of the Drive folder. [at] is when the user last
 * changed it (Unix milliseconds, 0 = never changed on this device); between devices the last change wins, so switching it
 * off travels too. Jotter.Core OldRule does the same.
 */
data class OldRule(val on: Boolean, val value: Int, val unit: String, val at: Long) {
    fun encode() = listOf(if (on) "1" else "0", value, unit, at).joinToString("|")

    enum class Step { None, Push, Adopt }

    /** Reuse only the last successful check of this rule in this folder. */
    class Cache {
        private var folder: String? = null
        private var verified: OldRule? = null

        fun check(remote: RemoteDrive, folderId: String, local: OldRule, driveChanged: Boolean): OldRule? {
            if (!driveChanged && folderId == folder && verified == local) return local
            verified = null // A failed or unreadable refresh must revoke the previous permission to delete.
            folder = folderId
            verified = sync(remote, folderId, local)
            return verified
        }
    }

    companion object {
        /** The property of the Drive folder that holds the rule. */
        const val PROPERTY = "jotterDeleteOld"

        private val digits = Regex("[0-9]+")

        /** Null for anything that is not a rule this version understands; such a value is never acted on. */
        fun decode(text: String?): OldRule? {
            val p = text?.split('|') ?: return null
            if (p.size != 4 || p[0] !in listOf("0", "1") || !digits.matches(p[1]) || !digits.matches(p[3])) return null
            val value = p[1].toIntOrNull() ?: return null
            val at = p[3].toLongOrNull() ?: return null
            if (!OldRecordings.isValid(value, p[2]) || at <= 0) return null
            return OldRule(p[0] == "1", value, p[2], at)
        }

        /**
         * What a sync does: the newer change wins. A device where the setting was never touched (a new installation, the
         * default "off") never writes over what the others share.
         */
        fun decide(local: OldRule, remote: OldRule?): Step = when {
            local.at <= 0 -> if (remote == null) Step.None else Step.Adopt
            remote == null -> Step.Push
            local.at > remote.at -> Step.Push
            remote.at > local.at -> Step.Adopt
            else -> Step.None
        }

        /**
         * Brings the rule of this device and the one on the Drive folder together and returns the rule that counts now.
         * Null when Drive holds a value this version cannot read (a newer app wrote it): it is left alone, and the caller
         * deletes nothing.
         */
        fun sync(remote: RemoteDrive, folderId: String, local: OldRule): OldRule? {
            val text = remote.property(folderId, PROPERTY)
            val there = decode(text)
            if (!text.isNullOrEmpty() && there == null) return null
            return when (decide(local, there)) {
                Step.Push -> { remote.setProperty(folderId, PROPERTY, local.encode()); local }
                Step.Adopt -> there
                Step.None -> local
            }
        }
    }
}

/**
 * Optional clean-up of old recordings (off by default; mirrors the Windows app). The age is the recording date fixed
 * on Drive ([RecordedDate]), else the recording time in the name (a sync or a rename changes the file's time); only a name
 * without one falls back to the file's time. Starred recordings always stay; whether a recording has its transcript or title yet makes no difference. Pure rules, no file access.
 */
object OldRecordings {
    const val DAYS = "days"
    const val WEEKS = "weeks"
    const val MONTHS = "months"
    const val YEARS = "years"
    val UNITS = listOf(DAYS, WEEKS, MONTHS, YEARS)

    /** The longest period is 3 years, the shortest 1 day. */
    fun maxValue(unit: String) = when (unit) { DAYS -> 1095; WEEKS -> 156; MONTHS -> 36; YEARS -> 3; else -> 0 }

    fun isValid(value: Int, unit: String) = value >= 1 && value <= maxValue(unit)

    /** The value brought into the allowed range for its unit. */
    fun clamp(value: Int, unit: String) = value.coerceIn(1, maxOf(1, maxValue(unit)))

    /** Recordings made before this moment are old. Null when the period is not usable: nothing is old then. */
    fun cutoff(value: Int, unit: String, now: LocalDateTime): LocalDateTime? = if (!isValid(value, unit)) null else when (unit) {
        WEEKS -> now.minusWeeks(value.toLong())
        MONTHS -> now.minusMonths(value.toLong())
        YEARS -> now.minusYears(value.toLong())
        else -> now.minusDays(value.toLong())
    }

    /** True when the first period deletes more than the second (it is shorter). */
    fun isShorter(value: Int, unit: String, thanValue: Int, thanUnit: String, now: LocalDateTime): Boolean {
        val a = cutoff(value, unit, now) ?: return false
        val b = cutoff(thanValue, thanUnit, now) ?: return true
        return a.isAfter(b)
    }

    /**
     * When the recording was made, for its age: the date fixed on Drive ([stored]), else the time in its name, else the time of
     * its file; null when none is known. A later date in the name beats the fixed one: a recording that shows a recent date is
     * never deleted as old.
     */
    fun recordedAt(name: String, fileMillis: Long, zone: ZoneId = ZoneId.systemDefault(), stored: LocalDateTime? = null): LocalDateTime? {
        val named = NoteNaming.recordedAt(name)
        if (stored != null) return if (named != null && named.isAfter(stored)) named else stored
        return named ?: if (fileMillis > 0) LocalDateTime.ofInstant(Instant.ofEpochMilli(fileMillis), zone) else null
    }

    /**
     * For a clean-up with Google Drive: the recordings (by name) with a file that Drive does not have as it is here: it could
     * not go up yet, or it changed since the last sync. They stay until they are there, so whatever a clean-up removes can
     * still be found in the trash of Drive. Files the sync does not carry are not asked about.
     */
    fun notOnDrive(files: List<LocalFile>, known: Collection<SyncEntry>): Set<String> {
        val byName = known.groupBy { it.name.lowercase() }
        return files
            .filter { it.name.substringAfterLast('.', "").lowercase() in DriveSyncRules.EXTENSIONS }
            .filter { f -> byName[f.name.lowercase()].orEmpty().none { !it.localChanged(f) } }
            .mapTo(sortedSetOf(String.CASE_INSENSITIVE_ORDER)) { it.name.substringBeforeLast('.') }
    }

    /** One recording of the folder, as the clean-up needs it. [stored]: the date fixed on Drive (see [RecordedDate.byNote]). */
    data class Entry(val name: String, val fileMillis: Long, val stored: LocalDateTime? = null)

    /** [old]: the recordings to remove, by name. [starred]: how many old ones stay because they are starred. */
    data class Found(val old: List<String>, val starred: Int)

    /**
     * The recordings that are older than [cutoff], also those that have no transcript or title yet. Left out: starred ones
     * (counted) and whatever [skip] names (a note that is open, what Drive does not have yet).
     */
    fun find(notes: List<Entry>, cutoff: LocalDateTime, isStarred: (String) -> Boolean, zone: ZoneId = ZoneId.systemDefault(), skip: (String) -> Boolean = { false }): Found {
        val old = ArrayList<String>()
        var starred = 0
        for (note in notes) {
            val recorded = recordedAt(note.name, note.fileMillis, zone, note.stored) ?: continue
            if (!recorded.isBefore(cutoff)) continue
            if (isStarred(note.name)) { starred++; continue }
            if (skip(note.name)) continue
            old += note.name
        }
        return Found(old, starred)
    }
}
