package app.jotter.wear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class SendTrackerTest {
    private var now = 1_000_000L
    private val tracker = SendTracker { now }
    private fun warnIn() = tracker.state.value.warnInMs(now)

    @Test
    fun noWarningBeforeThePhoneHadTimeToAnswer() {
        tracker.sending()
        assertNull(warnIn())
        tracker.sent(pending = 1)
        assertEquals(SendState.ACK_TIMEOUT_MS, warnIn())
        tracker.acknowledged(pending = 0)
        assertEquals(SendStatus.IDLE, tracker.state.value.status)
        assertNull(warnIn())
    }

    @Test
    fun warnsWhenThePhoneNeverAnswers_alsoWhileSendingAgain() {
        tracker.sending()
        tracker.sent(pending = 1)
        now += SendState.ACK_TIMEOUT_MS
        assertEquals(0L, warnIn())
        tracker.sending()
        assertEquals(0L, warnIn())
        tracker.sent(pending = 1)
        assertEquals(0L, warnIn())
    }

    @Test
    fun anAckStartsTheWaitForTheOtherNotesOver() {
        tracker.sent(pending = 2)
        now += SendState.ACK_TIMEOUT_MS
        tracker.acknowledged(pending = 1)
        assertEquals(SendState.ACK_TIMEOUT_MS, warnIn())
    }

    @Test
    fun allConfirmedDuringThePassLeavesNothingOpen() {
        tracker.sending()
        tracker.acknowledged(pending = 0)
        tracker.sent(pending = 0)
        assertEquals(SendState(), tracker.state.value)
    }

    @Test
    fun anUnreachablePhoneDropsTheOpenConfirmation() {
        tracker.sent(pending = 1)
        now += SendState.ACK_TIMEOUT_MS
        tracker.unreachable()
        assertNull(warnIn())
        tracker.sending()
        tracker.sent(pending = 1)
        assertEquals(SendState.ACK_TIMEOUT_MS, warnIn())
    }
}
