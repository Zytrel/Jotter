package app.jotter.wear

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class PassGateTest {
    @Test
    fun withoutARunningPassTheCallerStartsOne() {
        assertFalse(PassGate().askAgain())
    }

    @Test
    fun aRunningPassTakesTheNewRecordingAlongInOneMoreRound() {
        val gate = PassGate()
        gate.begin()
        assertTrue(gate.askAgain())
        assertTrue(gate.askAgain())    // two recordings in a row are one more round, not two
        assertTrue(gate.roundDone())
        assertFalse(gate.roundDone())  // nothing new during the second round: the pass is over
        assertFalse(gate.askAgain())
    }

    @Test
    fun aRequestDuringTheExtraRoundGetsARoundOfItsOwn() {
        val gate = PassGate()
        gate.begin()
        gate.askAgain()
        assertTrue(gate.roundDone())
        assertTrue(gate.askAgain())
        assertTrue(gate.roundDone())
        assertFalse(gate.roundDone())
    }

    @Test
    fun aStoppedPassLeavesNothingBehind() {
        val gate = PassGate()
        gate.begin()
        gate.askAgain()
        gate.end()
        assertFalse(gate.askAgain())
        gate.begin()
        assertFalse(gate.roundDone())   // the request of the stopped pass does not leak into the next one
    }

    @Test
    fun theScreenStaysOnOnlyForARecording() {
        assertFalse(RecordingState().keepsScreenOn)
        assertFalse(RecordingState(failed = true).keepsScreenOn)
        assertTrue(RecordingState(recording = true).keepsScreenOn)
        assertTrue(RecordingState(recording = true, paused = true).keepsScreenOn)
    }
}
