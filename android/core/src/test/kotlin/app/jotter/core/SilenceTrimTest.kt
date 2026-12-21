package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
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

    /** Speech that trails off: a quiet last word (about a third of the speech level) after the normal speech. */
    private fun withQuietEnding(scale: Float): FloatArray {
        val w = recording(2.0, 3.0, 0.0)
        for (i in 0 until 30) w.add(if (i % 9 < 7) speech * 0.35f else quiet)   // 0.6 s, quiet but well above the noise
        repeat(150) { w.add(quiet) }
        return FloatArray(w.size) { w[it] * scale }
    }

    @Test fun keepsAQuietLastWordHoweverQuietTheRecordingIs() {
        // A whispered recording (a twentieth of the usual level) used to lose its ending to a fixed floor, and only
        // when it was trimmed before it was normalized.
        for (scale in floatArrayOf(1f, 0.3f, 0.05f, 10f)) {
            val keep = assertNotNull(SilenceTrim.range(withQuietEnding(scale)))
            assertTrue(keep.first in 1.5..1.8)
            assertTrue(keep.second in 5.8..6.1)   // the quiet word ends at 5.6 s
        }
    }

    @Test fun thePartToKeepDoesNotDependOnTheVolume() {
        val w = recording(2.0, 3.0, 2.0)
        for (i in 20 until 22) w[i] = bang
        val loud = assertNotNull(SilenceTrim.range(w.toFloatArray()))
        val quietCopy = SilenceTrim.range(FloatArray(w.size) { w[it] * 0.02f })
        assertEquals(loud, quietCopy)
    }

    @Test fun mostlySilentRecordingWithHaltingSpeechDoesNotTakeTheNoiseForSpeech() {
        // Short remarks with long pauses, then a long silence: more than 80 % of the recording is silence.
        val w = ArrayList<Float>()
        repeat(5) { repeat(40) { w.add(speech) }; repeat(260) { w.add(quiet) } }   // 0.8 s speech, 5.2 s pause
        repeat(750) { w.add(quiet) }   // 15 s of silence at the end
        val keep = assertNotNull(SilenceTrim.range(w.toFloatArray()))
        assertEquals(0.0, keep.first)
        assertTrue(keep.second in 24.8..25.3)   // the last remark ends at 24.8 s
    }

    /** "Yes." (0.3 s), a pause, a longer sentence, a pause, "Okay." (0.3 s), each between two seconds of silence. */
    private fun withShortWords(): FloatArray {
        val w = ArrayList<Float>()
        repeat(100) { w.add(quiet) }
        repeat(15) { w.add(speech) }                                    // 2.0 to 2.3 s
        repeat(75) { w.add(quiet) }
        for (i in 0 until 150) w.add(if (i % 9 < 7) speech else quiet)   // 3.8 to 6.8 s
        repeat(75) { w.add(quiet) }
        repeat(15) { w.add(speech) }                                    // 8.3 to 8.6 s
        repeat(100) { w.add(quiet) }
        return w.toFloatArray()
    }

    @Test fun keepsAShortWordBeforeAndAfterAPause() {
        // Speech used to need four loud 100-ms blocks within a second: a lone "Yes." has three and was cut off.
        val keep = assertNotNull(SilenceTrim.range(withShortWords()))
        assertTrue(keep.first in 1.5..1.8)
        assertTrue(keep.second in 8.8..9.1)
    }

    @Test fun thePressOfTheRecordButtonIsNotAShortWord() {
        // As measured in real recordings: a bang that rings on for 0.18 s above the level of quiet speech.
        val thump = floatArrayOf(0.25f, 0.2f, 0.06f, 0.07f, 0.045f, 0.035f, 0.025f, 0.015f, 0.009f)
        val w = recording(2.0, 3.0, 2.0)
        for (i in thump.indices) { w[3 + i] = thump[i]; w[w.size - 40 + i] = thump[i] }
        val keep = assertNotNull(SilenceTrim.range(w.toFloatArray()))
        assertTrue(keep.first in 1.5..1.8)
        assertTrue(keep.second in 5.1..5.5)
    }

    @Test fun leavesARecordingAloneWhenAlmostNothingWouldStay() = assertNull(SilenceTrim.range(recording(20.0, 0.5, 20.0).toFloatArray()))
}
