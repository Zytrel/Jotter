package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals

class BackgroundWaitTest {
    @Test fun `the waits double and stop growing at five hours`() {
        assertEquals(30_000, BackgroundWait.afterFailedRuns(1))
        assertEquals(60_000, BackgroundWait.afterFailedRuns(2))
        assertEquals(5 * 60 * 60_000L, BackgroundWait.afterFailedRuns(30))
        assertEquals(5 * 60 * 60_000L, BackgroundWait.afterFailedRuns(Int.MAX_VALUE))
    }
}
