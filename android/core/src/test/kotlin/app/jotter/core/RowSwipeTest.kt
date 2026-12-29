package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class RowSwipeTest {
    @Test
    fun left_deletes_and_right_stars() {
        assertEquals(RowSwipe.Action.Delete, RowSwipe.action(-0.4f))
        assertEquals(RowSwipe.Action.Star, RowSwipe.action(0.4f))
    }

    @Test
    fun a_short_swipe_does_nothing() {
        for (dragged in listOf(0f, 0.1f, -0.1f, 0.32f, -0.32f)) assertNull(RowSwipe.action(dragged), "$dragged")
    }

    @Test
    fun the_row_follows_the_finger_to_the_left_until_it_is_gone() {
        assertEquals(-0.2f, RowSwipe.position(-0.2f, starred = false))
        assertEquals(-0.9f, RowSwipe.position(-0.9f, starred = false))
        assertEquals(-1f, RowSwipe.position(-1.4f, starred = false))
    }

    @Test
    fun a_starred_row_is_held_back_to_the_left_only() {
        assertTrue(RowSwipe.position(-0.9f, starred = true) > -RowSwipe.THRESHOLD)
        assertEquals(RowSwipe.position(0.5f, starred = false), RowSwipe.position(0.5f, starred = true))
    }

    @Test
    fun to_the_right_the_row_is_held_back_once_the_star_would_switch() {
        assertEquals(0.3f, RowSwipe.position(0.3f, starred = false))
        val far = RowSwipe.position(1f, starred = false)
        assertTrue(far > RowSwipe.THRESHOLD && far < 0.5f, "$far")
    }

    @Test
    fun the_icon_shows_only_beside_the_row() {
        assertEquals(0f, RowSwipe.iconAlpha(-40f, 48f))
        assertEquals(0.5f, RowSwipe.iconAlpha(-60f, 48f))
        assertEquals(1f, RowSwipe.iconAlpha(120f, 48f))
    }
}
