package app.jotter.core

import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class ChangelogTest {
    @Test
    fun readsReleasesDatesAndEntries() {
        val md = """
            # Changelog

            Intro text.

            ## Unreleased

            - New thing
              that wraps.

            ## 1.0.0-Alpha1 (2026-12-06)

            - First
            * Second

            ## 0.9 (2026-01-01)
        """.trimIndent()
        val releases = Changelog.parse(md)
        assertEquals(2, releases.size)
        assertEquals("Unreleased", releases[0].version)
        assertNull(releases[0].date)
        assertEquals(listOf("New thing that wraps."), releases[0].items)
        assertEquals("1.0.0-Alpha1", releases[1].version)
        assertEquals("2026-12-06", releases[1].date)
        assertEquals(listOf("First", "Second"), releases[1].items)
    }

    @Test
    fun repositoryChangelogParses() {
        val file = generateSequence(File("").absoluteFile) { it.parentFile }.map { File(it, "CHANGELOG.md") }.firstOrNull { it.isFile } ?: return
        val releases = Changelog.parse(file.readText())
        assertTrue(releases.isNotEmpty())
        assertTrue(releases.all { it.items.isNotEmpty() })
    }
}
