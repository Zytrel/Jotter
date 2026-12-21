package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** The cases of the Windows app's SilenceTrimTests. */
class SilenceTrimTest {
    private val quiet = 0.0005f
    private val speech = 0.03f
    private val bang = 0.8f

    /** 50 windows per second: the given seconds of silence, speech with natural gaps, silence. */
    private fun recording(silentStart: Double, speechSeconds: Double, silentEnd: Double): MutableList<Float> {
        val w = ArrayList<Float>()
        repeat((silentStart * 50).toInt()) { w.add(quiet) }
        for (i in 0 until (speechSeconds * 50).toInt()) w.add(if (i % 9 < 7) speech else quiet)
        repeat((silentEnd * 50).toInt()) { w.add(quiet) }
        return w
    }

    @Test fun cutsSilenceAtBothEndsAndKeepsAMargin() {
        val keep = assertNotNull(SilenceTrim.range(recording(2.0, 3.0, 1.0).toFloatArray()))
        assertTrue(keep.first in 1.5..1.8)
        assertTrue(keep.second in 5.1..5.5)
    }

    @Test fun leavesShortPausesAlone() = assertNull(SilenceTrim.range(recording(0.2, 3.0, 0.2).toFloatArray()))

    @Test fun leavesSilentRecordingsAlone() = assertNull(SilenceTrim.range(recording(5.0, 0.0, 0.0).toFloatArray()))

    @Test fun aClickInTheSilenceDoesNotCountAsSpeech() {
        val w = recording(2.0, 3.0, 2.0)
        for (i in 20 until 22) w[i] = bang
        for (i in w.size - 30 until w.size - 28) w[i] = bang
        val keep = assertNotNull(SilenceTrim.range(w.toFloatArray()))
        assertTrue(keep.first in 1.5..1.8)
        assertTrue(keep.second in 5.1..5.5)
    }

    @Test fun leavesARecordingAloneWhenAlmostNothingWouldStay() = assertNull(SilenceTrim.range(recording(20.0, 0.5, 20.0).toFloatArray()))
}
