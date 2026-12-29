package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class NoteFilterTest {
    private fun shows(unread: Boolean = false, starred: Boolean = false, open: Boolean = false, unreadOnly: Boolean = false, starredOnly: Boolean = false) =
        NoteFilter.shows(unread, starred, open, unreadOnly, starredOnly)

    @Test
    fun `without a filter every note shows`() = assertTrue(shows())

    @Test
    fun `each filter asks for its mark`() {
        assertTrue(shows(unread = true, unreadOnly = true))
        assertFalse(shows(starred = true, unreadOnly = true))
        assertTrue(shows(starred = true, starredOnly = true))
        assertFalse(shows(unread = true, starredOnly = true))
    }

    @Test
    fun `both filters ask for both marks`() {
        assertTrue(shows(unread = true, starred = true, unreadOnly = true, starredOnly = true))
        assertFalse(shows(unread = true, unreadOnly = true, starredOnly = true))
        assertFalse(shows(starred = true, unreadOnly = true, starredOnly = true))
    }

    @Test
    fun `long begins at two minutes`() {
        assertTrue(NoteFilter.isLong(120_000))
        assertFalse(NoteFilter.isLong(119_999))
        assertFalse(NoteFilter.isLong(null))
    }

    @Test
    fun `the open note stays`() = assertTrue(shows(open = true, unreadOnly = true, starredOnly = true))
}
