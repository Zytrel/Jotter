package app.jotter.core

/**
 * The star of a note: starred notes are never deleted, neither by hand nor by a clean-up. [at] is when it was last set or
 * removed (Unix milliseconds); between devices the last change wins, so removing a star travels too. Jotter.Core Star does
 * the same.
 */
data class Star(val on: Boolean, val at: Long) {
    fun encode() = (if (on) "1|" else "0|") + at

    enum class Step { None, Push, Adopt }

    companion object {
        /** The Drive property of a note's recording (of the transcript for a note without one). */
        const val PROPERTY = "jotterStar"

        private val digits = Regex("[0-9]+")

        fun decode(text: String?): Star? {
            val p = text?.split('|') ?: return null
            if (p.size != 2 || p[0] !in listOf("0", "1") || !digits.matches(p[1])) return null
            return Star(p[0] == "1", p[1].toLongOrNull() ?: return null)
        }

        /** What a sync does for one note: the newer change wins. */
        fun decide(local: Star?, remote: Star?): Step = when {
            local == null -> if (remote == null) Step.None else Step.Adopt
            remote == null -> if (local.on) Step.Push else Step.None
            local.at > remote.at -> Step.Push
            remote.at > local.at -> Step.Adopt
            else -> Step.None
        }
    }
}

/** Where a device remembers which notes are starred, by note name (without extension, case does not matter). */
interface StarStore {
    fun get(name: String): Star?
    fun put(name: String, star: Star)
    /** The note has a new name. */
    fun move(oldName: String, newName: String)

    fun isStarred(name: String) = get(name)?.on == true

    /** The user sets or removes a star; it counts as newer than what was known here. */
    fun set(name: String, on: Boolean) = put(name, Star(on, maxOf(System.currentTimeMillis(), (get(name)?.at ?: 0) + 1)))
}

/** Shares the stars through Drive. Call after the file sync, with its listing. True when a star here changed. */
fun StarStore.sync(remote: RemoteDrive, listing: List<RemoteFile>): Boolean {
    var changed = false
    val notes = listing.filter { !it.isFolder && DriveSyncRules.isSupported(it.name) }.groupBy { it.name.substringBeforeLast('.').lowercase() }
    for ((_, files) in notes) {
        val name = files.first().name.substringBeforeLast('.')
        val local = get(name)
        val there = files.mapNotNull { Star.decode(it.star) }.maxByOrNull { it.at }
        when (Star.decide(local, there)) {
            Star.Step.Push -> remote.setStar(files.sortedBy { NoteIds.isTranscript(it.name) }.first().id, local!!.encode())
            Star.Step.Adopt -> {
                if (there!!.on != isStarred(name)) changed = true
                put(name, there)
            }
            Star.Step.None -> {}
        }
    }
    return changed
}
