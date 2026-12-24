package app.jotter.core

import java.time.DayOfWeek
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.ZoneId
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class WidgetListTest {
    private val zone = ZoneId.of("Europe/Berlin")
    private val today = LocalDate.of(2026, 12, 24)   // a Thursday

    private fun note(key: String, at: LocalDateTime, unread: Boolean = false, starred: Boolean = false, ms: Long? = 1000, text: String = "") =
        WidgetNote(key, "Title of $key", at.atZone(zone).toInstant().toEpochMilli(), ms, unread, starred, text)

    @Test
    fun `the list survives being written and read`() {
        val notes = listOf(
            note("2026-12-24 1420 - Blumen", LocalDateTime.of(2026, 12, 24, 14, 20), unread = true, starred = true, text = "Erde und \"Kästen\""),
            note("2026-12-23 0902", LocalDateTime.of(2026, 12, 23, 9, 2), ms = null),
        )
        assertEquals(notes, WidgetList.decode(WidgetList.encode(notes)))
    }

    @Test
    fun `a missing or damaged list is empty`() {
        assertEquals(emptyList(), WidgetList.decode(null))
        assertEquals(emptyList(), WidgetList.decode(""))
        assertEquals(emptyList(), WidgetList.decode("[{\"key\": "))
        assertEquals(emptyList(), WidgetList.decode("{\"key\":\"a\"}"))
    }

    @Test
    fun `an entry without a key is left out and the rest is kept`() {
        val read = WidgetList.decode("""[{"title":"x"},{"key":"a","at":5}]""")
        assertEquals(listOf(WidgetNote("a", "a", 5, null, unread = false, starred = false)), read)
    }

    @Test
    fun `groups follow the list of the app`() {
        fun group(day: LocalDate) = WidgetList.dayGroup(day, today, DayOfWeek.MONDAY)
        assertEquals(DayGroup.Today, group(today))
        assertEquals(DayGroup.Today, group(today.plusDays(1)))   // a clock that was ahead
        assertEquals(DayGroup.Yesterday, group(LocalDate.of(2026, 12, 23)))
        assertEquals(DayGroup.Week, group(LocalDate.of(2026, 12, 21)))
        assertEquals(DayGroup.Month, group(LocalDate.of(2026, 12, 20)))
        assertEquals(DayGroup.Year, group(LocalDate.of(2026, 11, 30)))
        assertEquals(DayGroup.Older, group(LocalDate.of(2025, 12, 31)))
        // With Sunday as the first day of the week, last Sunday still belongs to this week.
        assertEquals(DayGroup.Week, WidgetList.dayGroup(LocalDate.of(2026, 12, 20), today, DayOfWeek.SUNDAY))
    }

    @Test
    fun `rows are newest first with one heading per group`() {
        val notes = listOf(
            note("old", LocalDateTime.of(2026, 12, 23, 9, 0)),
            note("new", LocalDateTime.of(2026, 12, 24, 14, 0)),
            note("mid", LocalDateTime.of(2026, 12, 24, 8, 0)),
        )
        val rows = WidgetList.rows(notes, zone, today, DayOfWeek.MONDAY, headings = true)
        assertEquals(
            listOf("Today", "new", "mid", "Yesterday", "old"),
            rows.map { if (it is WidgetList.Row.Heading) it.group.name else (it as WidgetList.Row.Item).note.key },
        )
        val plain = WidgetList.rows(notes, zone, today, DayOfWeek.MONDAY, headings = false)
        assertEquals(listOf("new", "mid", "old"), plain.map { (it as WidgetList.Row.Item).note.key })
        assertEquals(DayGroup.Yesterday, (plain[2] as WidgetList.Row.Item).group)
    }

    @Test
    fun `the line of transcript is one line and not too long`() {
        assertEquals("Erde und zwei Kästen", WidgetList.snippet("  Erde und\n\nzwei   Kästen \n"))
        assertEquals("", WidgetList.snippet(" \n"))
        val long = WidgetList.snippet("wort ".repeat(100))
        assertTrue(long.length <= WidgetList.SNIPPET_LENGTH + 1)
        assertTrue(long.endsWith("…"))
        // A transcript that was cut in the middle of a letter while reading does not end in the replacement sign.
        assertEquals("Kaff", WidgetList.snippet("Kaff\uFFFD"))
    }

    @Test
    fun `a low widget shows compact rows instead of the layout of the app`() {
        assertEquals(WidgetLayout.Compact, WidgetList.effectiveLayout(WidgetLayout.App, 150))
        assertEquals(WidgetLayout.App, WidgetList.effectiveLayout(WidgetLayout.App, 260))
        assertEquals(WidgetLayout.App, WidgetList.effectiveLayout(WidgetLayout.App, 0))   // size not known yet
        assertEquals(WidgetLayout.Transcript, WidgetList.effectiveLayout(WidgetLayout.Transcript, 150))
        assertEquals(WidgetLayout.App, WidgetLayout.fromId("nonsense"))
        assertEquals(WidgetLayout.Compact, WidgetLayout.fromId("compact"))
    }
}
