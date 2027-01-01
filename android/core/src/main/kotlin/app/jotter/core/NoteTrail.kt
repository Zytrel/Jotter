package app.jotter.core

import java.util.concurrent.ConcurrentHashMap

/** The names notes had and have, so that an open note is followed when its files are renamed and only closed when it is gone. */
class NoteTrail {
    private val names = ConcurrentHashMap<Pair<String, String>, String>()

    /** Publish before the move so a concurrent listing can follow it. A refused move must leave no alias behind. */
    fun rename(folder: String, from: String, to: String, move: () -> Boolean): Boolean {
        if (from == to) return move()
        val key = folder to from
        names[key] = to
        var moved = false
        try {
            moved = move()
            return moved
        } finally {
            if (!moved) names.remove(key, to)
        }
    }

    /**
     * The name under which [name] is among [now]; null when the note is gone. [before]: the names listed until then, for a
     * rename nobody told about (made while the app was closed).
     */
    fun find(name: String, before: Collection<String>, now: Collection<String>, folder: String = ""): String? {
        val seen = mutableSetOf<String>()
        var at: String? = name
        while (at != null && seen.add(at)) {
            if (at in now) return at.takeIf { it == name || it !in before }
            at = names[folder to at]
        }
        return NoteNaming.renamedTo(name, before, now)
    }

    /** A slow edit or transcription may finish after the files were replaced. A rename can change the audio time. */
    data class Version(val name: String, val size: Long, val modified: Long, val transcript: String) {
        fun sameAudio(now: Version) = size == now.size && (name != now.name || modified == now.modified)
        fun canCommit(now: Version) = sameAudio(now) && transcript == now.transcript

        /**
         * Whether a title that a service wrote from the words [sent] still belongs to the note: it has the name it had, and its
         * transcript ([current], null when it cannot be read) says the same. The words decide, not the time and size of the files:
         * an edit of the same length can keep those, and a sync or an audio edit writes them anew without changing a word.
         */
        fun canApplyTitle(now: Version, sent: String, current: String?) = name == now.name && sent == current
    }
}
