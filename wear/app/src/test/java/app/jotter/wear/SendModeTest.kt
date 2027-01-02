package app.jotter.wear

import org.junit.Assert.assertEquals
import org.junit.Test

class SendModeTest {
    @Test fun automaticRequestsLeaveManualRetriesAloneWhenAutoSyncIsOff() {
        for (force in listOf(false, true)) {
            assertEquals(SendMode.Skip, SendMode.forRequest(autoSync = false, manual = false, force, attempt = 0))
        }
        assertEquals(SendMode.Force, SendMode.forRequest(autoSync = false, manual = true, force = true, attempt = 0))
        assertEquals(SendMode.Normal, SendMode.forRequest(autoSync = false, manual = true, force = true, attempt = 1))
    }

    @Test fun retriesObserveTheAckWindowEvenAfterAForcedSend() {
        for (manual in listOf(false, true)) {
            assertEquals(SendMode.Force, SendMode.forRequest(true, manual, force = true, attempt = 0))
            assertEquals(SendMode.Normal, SendMode.forRequest(true, manual, force = true, attempt = 1))
        }
        assertEquals(SendMode.Normal, SendMode.forRequest(true, manual = false, force = false, attempt = 0))
    }
}
