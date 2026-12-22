package app.jotter.wear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class VolumeLevelTest {
    private fun at(level: Int, min: Int = 0, max: Int = 15) = VolumeLevel(level, min, max, bluetooth = false)

    @Test
    fun aButtonThatCannotChangeAnythingIsOff() {
        assertFalse(at(0).canLower)
        assertTrue(at(0).canRaise)
        assertTrue(at(15).canLower)
        assertFalse(at(15).canRaise)
        assertFalse(at(7).copy(fixed = true).canRaise)
    }

    @Test
    fun theBarRunsFromTheLowestToTheHighestLevel() {
        assertEquals(0f, at(0).fraction, 0f)
        assertEquals(1f, at(15).fraction, 0f)
        assertEquals(0.5f, at(6, min = 1, max = 11).fraction, 0f)
        assertEquals(0f, at(0, max = 0).fraction, 0f)
    }

    @Test
    fun onlyLevelZeroIsMuted() {
        assertTrue(at(0).muted)
        assertFalse(at(1, min = 1).muted)
    }
}
