package app.jotter.core

import java.util.concurrent.ConcurrentHashMap

/** The names notes had and have, so that an open note is followed when its files are renamed and only closed when it is gone. */
class NoteTrail {
    private val names = ConcurrentHashMap<String, String>()

    /** Call before the files are renamed: whoever lists the folder right after must know. A rename that then fails does no harm. */
    fun renamed(from: String, to: String) {
        if (from != to) names[from] = to
    }

    /**
     * The name under which [name] is among [now]; null when the note is gone. [before]: the names listed until then, for a
     * rename nobody told about (made while the app was closed).
     */
    fun find(name: String, before: Collection<String>, now: Collection<String>): String? {
        val seen = mutableSetOf<String>()
        var at: String? = name
        while (at != null && seen.add(at)) {
            if (at in now) return at
            at = names[at]
        }
        return NoteNaming.renamedTo(name, before, now)
    }
}
