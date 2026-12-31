package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class DriveRetryTest {
    @Test fun `without a network the next one starts the sync`() {
        assertEquals(0, DriveRetry.waitMinutes(online = false, failures = 0, again = false))
        assertEquals(0, DriveRetry.waitMinutes(online = false, failures = 50, again = false))
    }

    @Test fun `a try that finds no network after all waits a moment`() {
        assertEquals(1, DriveRetry.waitMinutes(online = false, failures = 0, again = true))
    }

    @Test fun `with a network the waits grow and end`() {
        assertEquals(2, DriveRetry.waitMinutes(online = true, failures = 1, again = false))
        assertEquals(5, DriveRetry.waitMinutes(online = true, failures = 2, again = true))
        assertEquals(60, DriveRetry.waitMinutes(online = true, failures = CloudFailure.MAX_ATTEMPTS - 1, again = true))
        assertNull(DriveRetry.waitMinutes(online = true, failures = CloudFailure.MAX_ATTEMPTS, again = true))
    }
}
