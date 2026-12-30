package app.jotter.core

/** Audio and text are paired by stem, ignoring case. Reserve or reject that stem as a whole. */
class NoteTransfer(private val audioExtensions: Set<String>) {
    private fun stem(name: String) = name.substringBeforeLast('.').lowercase()
    private fun audio(name: String) = name.substringAfterLast('.', "").lowercase() in audioExtensions
    private fun part(name: String) = audio(name) || name.endsWith(".txt", true)

    /** A move into app storage keeps the original names. Leave a conflicting note entirely in the source.
     * A verified partial copy can be completed. Unrelated text in the root stays where it is.
     * [move] gets the files of one note together, the transcript first. Returns the names that stay. */
    fun visit(source: List<String>, target: Collection<String>, includeOther: Boolean, same: (String) -> Boolean, move: (List<String>) -> Unit): List<String> {
        val there = target.filter(::part).groupBy(::stem)
        val groups = source.filter(::part).groupBy(::stem)
        val left = mutableListOf<String>()
        for ((key, files) in groups) {
            if (!includeOther && files.none(::audio)) continue
            val existing = there[key].orEmpty()
            if (files.distinctBy { it.lowercase() }.size != files.size ||
                existing.any { it !in files || !same(it) }) {
                left += files
            } else {
                // Act now, before verifying potentially many more recordings.
                move(files.sortedBy(::audio)) // the transcript first
            }
        }
        if (includeOther) for (name in source.filterNot(::part)) {
            if (name in target && !same(name)) left += name else move(listOf(name))
        }
        return left
    }

    /** Trash and restore may choose a new name, shared by both files even when only one name is taken. */
    fun freeBase(base: String, target: Collection<String>): String {
        val taken = target.asSequence().filter(::part).mapTo(hashSetOf(), ::stem)
        var name = base
        var i = 2
        while (name.lowercase() in taken) name = "$base (${i++})"
        return name
    }

    /**
     * The parts of a note that go to the trash one at a time (a deletion that comes from Drive): the first takes a free stem,
     * the other one follows it. One object serves one sync.
     */
    inner class Pairs {
        private val given = HashMap<String, String>()

        /** The name for [name] among [target]; [source] is what the folder still holds, [name] included. */
        fun nameFor(name: String, source: Collection<String>, target: Collection<String>): String {
            if (!part(name)) return free(name, target)
            val base = name.substringBeforeLast('.')
            val ending = name.substring(base.length)
            given.remove(stem(name))?.let { follow -> if (target.none { it.equals(follow + ending, true) }) return follow + ending }
            // Nothing else of this note is here: its other part, if there was one, went before under this name.
            if (source.none { it != name && part(it) && stem(it) == stem(name) }) return free(name, target)
            val chosen = freeBase(base, target)
            given[stem(name)] = chosen
            return chosen + ending
        }
    }

    /** A free name for a single file. */
    fun free(name: String, target: Collection<String>): String {
        val base = name.substringBeforeLast('.')
        val ending = name.substring(base.length)
        val taken = target.mapTo(hashSetOf()) { it.lowercase() }
        var next = name
        var i = 2
        while (next.lowercase() in taken) next = "$base (${i++})$ending"
        return next
    }
}
