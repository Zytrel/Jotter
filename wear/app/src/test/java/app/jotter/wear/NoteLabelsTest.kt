package app.jotter.wear

import org.junit.Assert.assertEquals
import org.junit.Test
import java.time.DayOfWeek
import java.time.LocalDate

class NoteLabelsTest {
    @Test
    fun daysAreWordedByDistance() {
        val today = LocalDate.of(2026, 1, 1)
        assertEquals(NoteDay.TODAY, noteDay(today, today))
        assertEquals(NoteDay.YESTERDAY, noteDay(LocalDate.of(2025, 12, 31), today))
        assertEquals(NoteDay.EARLIER, noteDay(LocalDate.of(2025, 12, 30), today))
        assertEquals(NoteDay.THIS_YEAR, noteDay(LocalDate.of(2026, 3, 1), LocalDate.of(2026, 12, 22)))
    }

    @Test
    fun lengthsHaveNoLeadingZero() {
        assertEquals("0:48", formatLength(48_900))
        assertEquals("12:05", formatLength(725_000))
        assertEquals("1:00:00", formatLength(3_600_000))
    }

    @Test
    fun theListIsGroupedLikeThePhone() {
        val today = LocalDate.of(2026, 12, 23)   // a Wednesday
        fun group(d: LocalDate) = noteGroup(d, today, DayOfWeek.MONDAY)
        assertEquals(NoteGroup.TODAY, group(today))
        assertEquals(NoteGroup.YESTERDAY, group(today.minusDays(1)))
        assertEquals(NoteGroup.WEEK, group(LocalDate.of(2026, 12, 21)))
        assertEquals(NoteGroup.MONTH, group(LocalDate.of(2026, 12, 20)))
        assertEquals(NoteGroup.YEAR, group(LocalDate.of(2026, 1, 5)))
        assertEquals(NoteGroup.OLDER, group(LocalDate.of(2025, 12, 31)))
    }
}
