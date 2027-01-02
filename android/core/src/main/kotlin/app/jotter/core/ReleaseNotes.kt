package app.jotter.core

/** A group of entries under one "### " heading, such as "New" or "Fixed". [title] is null for entries without one. */
data class ReleaseGroup(val title: String?, val items: List<String>)

/** One section of RELEASENOTES.md: a version (or "Unreleased"), its date if given, and its entries. */
data class ReleaseEntry(val version: String, val date: String?, val groups: List<ReleaseGroup>) {
    /** All entries, in the order of the file. */
    val items: List<String> get() = groups.flatMap { it.items }
}

/**
 * Reads the small subset of Markdown that RELEASENOTES.md uses: "## 1.2.3 (2026-12-20)" starts a release, "### New" a group inside it,
 * "- text" is an entry.
 * Everything else (the title, intro lines, blank lines) is skipped. Same rules as Jotter.Core's ReleaseNotes on the desktop.
 */
object ReleaseNotes {
    private val heading = Regex("""^##\s+(.+?)(?:\s+\((\d{4}-\d{2}-\d{2})\))?\s*$""")

    /**
     * The platforms an entry starts with, as "Windows and Android: …" or "Uhr: …", by their place in the general order:
     * 0 Windows, 1 Linux, 2 Android, 3 watch.
     * Empty when it starts with none, which means it is about all of them.
     */
    fun platforms(item: String): List<Int> {
        if (':' !in item) return emptyList()
        return item.substringBefore(':').split(",", " and ", " und ").map {
            when (it.trim()) {
                "Windows" -> 0
                "Linux" -> 1
                "Android" -> 2
                "Watch", "Uhr", "Wear OS" -> 3
                else -> return emptyList()
            }
        }
    }

    /**
     * The entries of a group as the Android app lists them: those for all platforms, then Android, Windows, Linux, watch. An entry for
     * several platforms stands with the first of them in this order. Groups without a heading keep the order of the file.
     */
    fun forAndroid(group: ReleaseGroup): List<String> {
        if (group.title == null) return group.items
        return group.items.sortedBy { item -> platforms(item).minOfOrNull { if (it == 2) -1 else it } ?: -2 }
    }

    fun parse(markdown: String): List<ReleaseEntry> {
        val releases = mutableListOf<ReleaseEntry>()
        var version: String? = null
        var date: String? = null
        var groups = mutableListOf<ReleaseGroup>()
        var title: String? = null
        var items = mutableListOf<String>()
        fun flushGroup() {
            if (items.isNotEmpty()) groups += ReleaseGroup(title, items)
            items = mutableListOf()
        }
        fun flush() {
            flushGroup()
            version?.let { if (groups.isNotEmpty()) releases += ReleaseEntry(it, date, groups) }
            groups = mutableListOf()
            title = null
        }
        for (raw in markdown.lineSequence()) {
            val line = raw.trimEnd()
            val match = heading.matchEntire(line)
            when {
                match != null -> {
                    flush()
                    version = match.groupValues[1].trim()
                    date = match.groupValues[2].ifEmpty { null }
                }
                version != null && line.startsWith("### ") -> {
                    flushGroup()
                    title = line.substring(4).trim()
                }
                version != null && (line.startsWith("- ") || line.startsWith("* ")) -> items += line.substring(2).trim()
                // A wrapped entry continues on an indented line.
                version != null && items.isNotEmpty() && raw.startsWith("  ") && line.isNotBlank() -> items[items.lastIndex] = items.last() + " " + line.trim()
            }
        }
        flush()
        return releases
    }
}
