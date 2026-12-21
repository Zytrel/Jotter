package app.jotter.core

/** One section of RELEASENOTES.md: a version (or "Unreleased"), its date if given, and its entries. */
data class ReleaseEntry(val version: String, val date: String?, val items: List<String>)

/**
 * Reads the small subset of Markdown that RELEASENOTES.md uses: "## 1.2.3 (2026-12-20)" starts a release, "- text" is an entry.
 * Everything else (the title, intro lines, blank lines) is skipped. Same rules as Jotter.Core's ReleaseNotes on the desktop.
 */
object ReleaseNotes {
    private val heading = Regex("""^##\s+(.+?)(?:\s+\((\d{4}-\d{2}-\d{2})\))?\s*$""")

    fun parse(markdown: String): List<ReleaseEntry> {
        val releases = mutableListOf<ReleaseEntry>()
        var version: String? = null
        var date: String? = null
        var items = mutableListOf<String>()
        fun flush() {
            version?.let { if (items.isNotEmpty()) releases += ReleaseEntry(it, date, items) }
        }
        for (raw in markdown.lineSequence()) {
            val line = raw.trimEnd()
            val match = heading.matchEntire(line)
            when {
                match != null -> {
                    flush()
                    version = match.groupValues[1].trim()
                    date = match.groupValues[2].ifEmpty { null }
                    items = mutableListOf()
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
