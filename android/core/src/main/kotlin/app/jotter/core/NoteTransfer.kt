package app.jotter.core

/** Audio and text are paired by stem, ignoring case. Reserve or reject that stem as a whole. */
class NoteTransfer(private val audioExtensions: Set<String>) {
    private fun stem(name: String) = name.substringBeforeLast('.').lowercase()
    private fun audio(name: String) = name.substringAfterLast('.', "").lowercase() in audioExtensions
    private fun part(name: String) = audio(name) || name.endsWith(".txt", true)

    /** A move into app storage keeps the original names. Leave a conflicting note entirely in the source.
     * A verified partial copy can be completed. Unrelated text in the root stays where it is. */
    fun visit(source: List<String>, target: Collection<String>, includeOther: Boolean, same: (String) -> Boolean, move: (String) -> Unit): Int {
        val there = target.filter(::part).groupBy(::stem)
        val groups = source.filter(::part).groupBy(::stem)
        var left = 0
        for ((key, files) in groups) {
            if (!includeOther && files.none(::audio)) continue
            val existing = there[key].orEmpty()
            if (files.distinctBy { it.lowercase() }.size != files.size ||
                existing.any { it !in files || !same(it) }) {
                left += files.size
            } else {
                // Act now, before verifying potentially many more recordings.
                files.sortedBy(::audio).forEach(move) // the transcript first
            }
        }
        if (includeOther) for (name in source.filterNot(::part)) {
            if (name in target && !same(name)) left++ else move(name)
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
}
