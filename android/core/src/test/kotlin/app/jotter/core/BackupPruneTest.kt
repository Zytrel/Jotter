package app.jotter.core

import java.time.LocalDateTime
import java.time.ZoneOffset
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class BackupPruneTest {
    private fun ms(y: Int, m: Int, d: Int) = LocalDateTime.of(y, m, d, 12, 0).toInstant(ZoneOffset.UTC).toEpochMilli()
    private val now = ms(2026, 12, 7)

    @Test fun cutoffPerUnit() {
        assertEquals(ms(2026, 11, 7), BackupPrune.cutoffMillis(30, "days", now))
        assertEquals(ms(2026, 11, 23), BackupPrune.cutoffMillis(2, "weeks", now))
        assertEquals(ms(2026, 9, 7), BackupPrune.cutoffMillis(3, "months", now))
        assertEquals(ms(2026, 11, 30), BackupPrune.cutoffMillis(7, "bogus", now))   // unknown unit = days
    }

    @Test fun unusableValuesNeverPrune() {
        assertNull(BackupPrune.cutoffMillis(0, "days", now))
        assertNull(BackupPrune.cutoffMillis(-5, "days", now))
        assertNull(BackupPrune.cutoffMillis(Int.MAX_VALUE, "months", now))
        assertFalse(BackupPrune.isOld(1, 0, "days", now))
    }

    @Test fun isOldComparesCopyTime() {
        assertTrue(BackupPrune.isOld(ms(2026, 9, 1), 90, "days", now))
        assertFalse(BackupPrune.isOld(ms(2026, 11, 1), 90, "days", now))
        assertFalse(BackupPrune.isOld(0, 1, "days", now))   // unknown time is kept
    }
}
