package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/** The same cases as the Windows app (Jotter.Tests LongAudioTests). */
class LongAudioTest {
    @Test fun shortRecordingIsNotCut() = assertEquals(emptyList(), LongAudio.cuts(FloatArray(1000) { 0.5f }, 1000, 250))

    @Test fun withoutAPauseItCutsAtTheLimit() = assertEquals(listOf(1000, 2000), LongAudio.cuts(FloatArray(2500) { 0.5f }, 1000, 250))

    @Test fun aRecordingJustOverTheLimitKeepsALastPieceWorthSending() {
        // 0.1 s over: a cut at the limit would leave a scrap that a service refuses or answers with an invented phrase.
        assertEquals(listOf(955), LongAudio.cuts(FloatArray(1005) { 0.5f }, 1000, 250))
        // Also when the end of the recording is its quietest moment.
        val levels = FloatArray(1010) { if (it >= 990) 0f else 0.5f }
        val cuts = LongAudio.cuts(levels, 1000, 250)
        assertEquals(1, cuts.size)
        assertTrue(cuts[0] in 750..960)
    }

    @Test fun takesTheQuietestMomentInReach() {
        val levels = FloatArray(1500) { 0.5f }
        for (i in 600 until 640) levels[i] = 0.001f   // too early: out of reach
        for (i in 800 until 840) levels[i] = 0.1f     // a quiet word
        for (i in 900 until 940) levels[i] = 0.001f   // the pause
        val cuts = LongAudio.cuts(levels, 1000, 250)
        assertEquals(1, cuts.size)
        assertTrue(cuts[0] in 907..933)
    }

    @Test fun everyPieceStaysBelowTheLimit() {
        val levels = FloatArray(10_000) { if (it % 700 < 20) 0.001f else 0.5f }
        val ends = LongAudio.cuts(levels, 1000, 250) + levels.size
        var from = 0
        for (to in ends) { assertTrue(to - from in 1..1000); from = to }
    }

    @Test fun joinLeavesOutPiecesWithoutSpeech() = assertEquals("One. Three.", LongAudio.join(listOf(" One. ", " [silence] ", "Three.")))
}
