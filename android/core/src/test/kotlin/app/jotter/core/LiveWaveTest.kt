package app.jotter.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlin.random.Random

class LiveWaveTest {
    private val frame = 1 / 60f

    @Test
    fun `the bars run evenly although the levels come in jerks`() {
        val wave = LiveWave()
        val levels = mutableListOf<Float>()
        val random = Random(1)
        var next = 0.0
        var last = 0.0
        for (i in 0 until 1200) {
            // A level about every tenth of a second, up to 40 ms early or late.
            if (i * frame >= next) {
                levels += 0.3f
                next = levels.size * 0.1 + random.nextDouble() * 0.08 - 0.04
            }
            assertTrue(wave.advance(levels.size, levels, 80, frame))
            if (i > 120) assertTrue((wave.position - last) / frame in 7.5..12.5)
            last = wave.position
        }
    }

    @Test
    fun `in a pause the bars run out and stand still`() {
        val wave = LiveWave()
        val levels = List(5) { 0.4f }
        var frames = 0
        while (wave.advance(5, levels, 80, frame)) assertTrue(++frames < 180)
        assertEquals(5.0, wave.position, 0.0)
        assertEquals(0.4f, wave.scale, 0.0001f)
    }

    @Test
    fun `after a time out of sight the bars do not race`() {
        val wave = LiveWave()
        wave.jump(10, listOf(0.2f), 80)
        assertTrue(wave.advance(500, listOf(0.2f), 80, frame))
        assertEquals(498.5, wave.position, 0.0)
        wave.advance(1, listOf(0.2f), 80, frame)
        assertEquals(0.0, wave.position, 0.0)
    }

    @Test
    fun `quiet speech fills the height and a quiet room does not`() {
        val wave = LiveWave()
        wave.jump(3, listOf(0.02f, 0.12f, 0.05f), 80)
        assertEquals(1f, wave.height(0.12f), 0.001f)
        assertTrue(wave.height(0.05f) in 0.6f..0.7f)
        wave.jump(2, listOf(0.001f, 0.002f), 80)
        assertTrue(wave.height(0.002f) < 0.15f)
        assertEquals(LiveWave.LOWEST, wave.height(0f), 0f)
    }

    @Test
    fun `both ends are soft`() {
        assertEquals(0f, LiveWave.atEnd(-1f), 0f)
        assertEquals(1f, LiveWave.atEnd(10f), 0f)
    }
}
