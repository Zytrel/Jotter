package app.jotter.core

import app.jotter.core.WidgetBar.Place
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class WidgetBarTest {
    private fun bar(
        width: Int, height: Int = 300, filters: Boolean = true, addAudio: Boolean = true, recording: Boolean = false, scale: Float = 1f, unread: Int = 2,
    ) = WidgetBar.of(width, height, scale, filters, addAudio, unread, unreadWord = "Unread $unread".length, time = if (recording) 5 else 0, label = 10)

    @Test
    fun `without filters and button the header is as before`() {
        val plain = { width: Int, recording: Boolean -> bar(width, filters = false, addAudio = false, recording = recording) }
        assertEquals(WidgetBar(feather = true, name = true, label = false, Place.None, unreadWord = false, padding = 11, gap = 6, Place.None), plain(180, false))
        assertFalse(plain(173, false).name)
        assertFalse(plain(180, true).name)
        assertTrue(plain(360, true).label)
        assertFalse(plain(110, true).feather)
        // The width is not known yet: the smallest one the widget is added with.
        assertEquals(plain(250, true), plain(0, true))
    }

    @Test
    fun `a wide widget has filters and button in the header`() {
        val wide = bar(360)
        assertEquals(Place.Header, wide.filters)
        assertEquals(Place.Header, wide.addAudio)
        assertTrue(wide.feather)
        assertFalse(wide.name)
        assertTrue(bar(440).name)
    }

    @Test
    fun `a narrower one has them in a row of their own`() {
        val narrow = bar(300)
        assertEquals(Place.Row, narrow.filters)
        assertEquals(Place.Row, narrow.addAudio)
        assertTrue(narrow.name && narrow.unreadWord)
        // Two columns: the button goes up to the header, all filters stay.
        val small = bar(180)
        assertEquals(Place.Row, small.filters)
        assertEquals(Place.Header, small.addAudio)
        assertFalse(small.unreadWord)
        assertEquals(11 to 6, small.padding to small.gap)
        // Narrower still: first the filters get tighter, then the gaps between them.
        assertEquals(8 to 6, bar(150).let { it.padding to it.gap })
        assertEquals(3 to 2, bar(110).let { it.padding to it.gap })
    }

    @Test
    fun `a recording does not move the filters`() {
        for (width in 110..600) for (scale in listOf(0.85f, 1f, 1.3f, 2f)) {
            val idle = bar(width, scale = scale)
            val running = bar(width, scale = scale, recording = true)
            assertEquals(idle.filters, running.filters, "$width at $scale")
            if (idle.filters == Place.Header) assertEquals(idle, running.copy(label = false), "$width at $scale")
        }
    }

    @Test
    fun `the tenth unread recording does not move them either`() {
        for (width in 110..600) assertEquals(bar(width, unread = 9).filters, bar(width, unread = 10).filters)
    }

    @Test
    fun `a larger font needs the row earlier`() {
        assertEquals(Place.Header, bar(330).filters)
        assertEquals(Place.Row, bar(330, scale = 1.3f).filters)
    }

    @Test
    fun `a widget too low for the row has no filters, unless the header takes them`() {
        assertEquals(Place.None, bar(180, height = 110).filters)
        assertEquals(Place.Row, bar(180, height = 126).filters)
        assertEquals(Place.Row, bar(180, height = 0).filters)
        assertEquals(Place.Header, bar(360, height = 110).filters)
    }

    @Test
    fun `each can be had alone`() {
        assertEquals(Place.None, bar(360, addAudio = false).addAudio)
        assertEquals(Place.Header, bar(280, addAudio = false).filters)
        val button = bar(180, filters = false)
        assertEquals(Place.None, button.filters)
        assertEquals(Place.Header, button.addAudio)
    }

    @Test
    fun `the filters of a widget go together`() {
        fun note(unread: Boolean, starred: Boolean, ms: Long?) = WidgetNote("a", "a", 0, ms, unread, starred)
        assertTrue(WidgetFilter().shows(note(unread = false, starred = false, ms = null)))
        assertTrue(WidgetFilter(long = true).shows(note(unread = false, starred = false, ms = 120_000)))
        assertFalse(WidgetFilter(long = true).shows(note(unread = false, starred = false, ms = 119_999)))
        assertFalse(WidgetFilter(long = true).shows(note(unread = true, starred = true, ms = null)))
        assertTrue(WidgetFilter(unread = true, starred = true).shows(note(unread = true, starred = true, ms = 1)))
        assertFalse(WidgetFilter(unread = true, starred = true).shows(note(unread = true, starred = false, ms = 1)))
    }
}
