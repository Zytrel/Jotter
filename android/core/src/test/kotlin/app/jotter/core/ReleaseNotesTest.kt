package app.jotter.core

import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class ReleaseNotesTest {
    @Test
    fun readsReleasesDatesAndEntries() {
        val md = """
            # Release Notes

            Intro text.

            ## Unreleased

            - New thing
              that wraps.

            ## 1.0.0-Alpha1 (2026-12-06)

            - First
            * Second

            ## 0.9 (2026-01-01)
        """.trimIndent()
        val releases = ReleaseNotes.parse(md)
        assertEquals(2, releases.size)
        assertEquals("Unreleased", releases[0].version)
        assertNull(releases[0].date)
        assertEquals(listOf("New thing that wraps."), releases[0].items)
        assertEquals("1.0.0-Alpha1", releases[1].version)
        assertEquals("2026-12-06", releases[1].date)
        assertEquals(listOf("First", "Second"), releases[1].items)
    }

    @Test
    fun readsGroupsAndKeepsEntriesWithoutAHeading() {
        val releases = ReleaseNotes.parse("## 2.0\n### New\n- A\n  wraps\n### Empty\n### Fixed\n- B\n## 1.0\n- C\n")
        assertEquals(listOf("New", "Fixed"), releases[0].groups.map { it.title })
        assertEquals(listOf("A wraps", "B"), releases[0].items)
        assertNull(releases[1].groups.single().title)
    }

    @Test
    fun sortsGroupedEntriesByPlatformWithAndroidFirst() {
        val items = listOf("Watch: w", "Windows: x", "Windows und Android: both", "All: the same", "Linux: l", "Android: a")
        assertEquals(listOf("All: the same", "Windows und Android: both", "Android: a", "Windows: x", "Linux: l", "Watch: w"), ReleaseNotes.forAndroid(ReleaseGroup("Fixed", items)))
        assertEquals(items, ReleaseNotes.forAndroid(ReleaseGroup(null, items)))
    }

    @Test
    fun repositoryReleaseNotesParses() {
        val file = generateSequence(File("").absoluteFile) { it.parentFile }.map { File(it, "RELEASENOTES.md") }.firstOrNull { it.isFile } ?: return
        val releases = ReleaseNotes.parse(file.readText())
        assertTrue(releases.isNotEmpty())
        assertTrue(releases.all { it.items.isNotEmpty() })
        // The German file has the same releases with the same number of entries.
        val german = ReleaseNotes.parse(File(file.parentFile, "RELEASENOTES.de.md").readText())
        assertEquals(releases.map { Triple(it.version, it.date, it.items.size) }, german.map { Triple(it.version, it.date, it.items.size) })
        // Both languages must mark each grouped entry with the same platforms, or the apps would sort them differently.
        fun marks(list: List<ReleaseEntry>) = list.flatMap { it.groups }.filter { it.title != null }.flatMap { it.items }.map { ReleaseNotes.platforms(it) }
        assertEquals(marks(releases), marks(german))
        assertTrue((releases + german).flatMap { it.groups }.all { it.title != null })
        // Same groups too, under the German headings.
        val headings = mapOf("New" to "Neu", "Changed" to "Geändert", "Fixed" to "Behoben")
        assertEquals(
            releases.flatMap { it.groups }.map { g -> g.title?.let { headings[it] ?: "?$it" } to g.items.size },
            german.flatMap { it.groups }.map { it.title to it.items.size },
        )
    }
}
