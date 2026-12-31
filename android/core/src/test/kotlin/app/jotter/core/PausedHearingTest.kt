package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith

class PausedHearingTest {
    private val second = ShortArray(SPEECH_RATE)
    private val listened = mutableListOf<Int>()
    private var left = Int.MAX_VALUE   // pieces until the app leaves the screen
    private val hearing = PausedHearing()

    private fun hear(key: String, words: MutableList<TimedWord> = mutableListOf(), heard: (String) -> Unit = {}) =
        hearing.hear(key, words, goOn = { left-- > 0 }, heard = heard, read = { take -> repeat(4) { take(second) } }) { _, timed, at ->
            listened += at
            timed += TimedWord(at, "w$at")
            if (at == 2000) "" else "$key${at / 1000}"
        }

    @Test fun goes_on_where_it_stopped() {
        left = 2
        assertFailsWith<LeftScreenException> { hear("a") }
        assertEquals(listOf(0, 1000), listened)

        listened.clear()
        left = Int.MAX_VALUE
        val words = mutableListOf<TimedWord>()
        val shown = mutableListOf<String>()
        assertEquals("a0 a1 a3", hear("a", words) { shown += it.trim() })
        assertEquals(listOf(2000, 3000), listened)
        assertEquals(listOf(0, 1000, 2000, 3000), words.map { it.startMs })
        assertEquals(listOf("a0", "a0 a1", "a0 a1 a3"), shown)
    }

    @Test fun leaving_twice_keeps_what_both_tries_heard() {
        left = 1
        assertFailsWith<LeftScreenException> { hear("a") }
        left = 1
        assertFailsWith<LeftScreenException> { hear("a") }
        left = Int.MAX_VALUE
        assertEquals("a0 a1 a3", hear("a"))
        assertEquals(listOf(0, 1000, 2000, 3000), listened)
    }

    @Test fun leaving_again_before_anything_new_was_heard_loses_nothing() {
        left = 2
        assertFailsWith<LeftScreenException> { hear("a") }
        left = 0
        assertFailsWith<LeftScreenException> { hear("a") }
        listened.clear()
        left = Int.MAX_VALUE
        hear("a")
        assertEquals(listOf(2000, 3000), listened)
    }

    @Test fun recordings_do_not_mix_and_a_finished_one_is_heard_anew() {
        left = 2
        assertFailsWith<LeftScreenException> { hear("a") }
        left = Int.MAX_VALUE
        assertEquals("b0 b1 b3", hear("b"))
        assertEquals("a0 a1 a3", hear("a"))
        listened.clear()
        hear("a")   // "Re-transcribe" really listens again
        assertEquals(4, listened.size)
    }
}
