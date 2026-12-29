package app.jotter.core

import org.junit.Assert.assertEquals
import org.junit.Test

class TextFollowTest {
    private val heard = listOf(TimedWord(500, "Hallo"), TimedWord(900, "Welt."), TimedWord(4000, "Zweiter"), TimedWord(4500, "Satz."))

    private fun passage(text: String, follow: TextFollow, ms: Int) = follow.at(ms)?.let { text.substring(it.first, it.last + 1) }

    @Test
    fun tokensBecomeWords() {
        assertEquals(
            listOf(TimedWord(1000, "Hallo"), TimedWord(1500, "Welt.")),
            timedWords(arrayOf(" Hal", "lo", "▁Welt", "."), floatArrayOf(0f, 0.2f, 0.5f, 0.8f), 1000),
        )
    }

    @Test
    fun followsTheHeardTimes() {
        val text = "Hallo Welt. Zweiter Satz."
        val follow = TextFollow(text, heard, 10_000)
        assertEquals("Hallo Welt.", passage(text, follow, 0))
        assertEquals("Hallo Welt.", passage(text, follow, 3900))
        assertEquals("Zweiter Satz.", passage(text, follow, 4000))
    }

    @Test
    fun correctedWordsKeepTheTimes() {
        val text = "Hallo schöne neue Welt. Zweiter Absatz."
        val follow = TextFollow(text, heard, 10_000)
        assertEquals("Zweiter Absatz.", passage(text, follow, 4200))
    }

    @Test
    fun estimatesWithoutTimes() {
        val text = "Erster Satz. Zweiter Satz."
        val follow = TextFollow(text, emptyList(), 10_000)
        assertEquals("Erster Satz.", passage(text, follow, 1000))
        assertEquals("Zweiter Satz.", passage(text, follow, 6000))
    }

    @Test
    fun emptyTextHasNoPassage() = assertEquals(null, TextFollow("", heard, 10_000).at(100))
}
