package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class DrivePollsTest {
    @Test fun theDefaultsAreOnOfferAndAnythingElseCountsAsTheDefault() {
        assertTrue(DrivePolls.OPEN_DEFAULT in DrivePolls.OPEN && DrivePolls.BACKGROUND_DEFAULT in DrivePolls.BACKGROUND)
        assertEquals(listOf(10, 0, 2, 2), listOf(10, 0, 7, -1).map(DrivePolls::open))
        assertEquals(listOf(180, 0, 30, 30), listOf(180, 0, 5, 2).map(DrivePolls::background))
        // Android does not run periodic work more often than every 15 minutes.
        assertTrue(DrivePolls.BACKGROUND.all { it == 0 || it >= 15 })
    }
}
