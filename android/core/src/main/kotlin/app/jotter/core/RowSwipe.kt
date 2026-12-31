package app.jotter.core

import kotlin.math.abs

/**
 * Swiping a recording in the list: to the left deletes it, to the right sets or removes its star. Everything is a share of the
 * row's width (-1 = a whole width to the left, 1 = to the right). Only the distance counts, not the speed: a quick flick while
 * scrolling must not delete anything.
 */
object RowSwipe {
    enum class Action { Star, Delete }

    /** The row has to be this far aside when the finger lifts. */
    const val THRESHOLD = 1f / 3

    /** How much of the finger's way the row still follows where it is held back. */
    private const val RESISTANCE = 0.2f

    /** The strongest color while letting go would still do nothing. */
    private const val FAINT = 0.45f

    /** What letting go does after the finger moved by [dragged]; null = nothing, the row only glides back. */
    fun action(dragged: Float): Action? = when {
        dragged <= -THRESHOLD -> Action.Delete
        dragged >= THRESHOLD -> Action.Star
        else -> null
    }

    /**
     * Where the row stands while the finger has moved by [dragged]. To the left it follows all the way, but a [starred] row,
     * which cannot be deleted, is held back from the start. To the right it is held back once letting go would switch the star:
     * it comes back in any case.
     */
    fun position(dragged: Float, starred: Boolean): Float = when {
        dragged < 0 && starred -> dragged * RESISTANCE
        dragged > THRESHOLD -> THRESHOLD + (dragged - THRESHOLD) * RESISTANCE
        else -> dragged
    }.coerceIn(-1f, 1f)

    /**
     * How strong the color beside the row is: it grows with the row's way from nothing and fades out the same way back. On the way
     * there it stays faint; [armed] (0 to 1) takes it to full, once letting go would do something.
     */
    fun colorAlpha(position: Float, armed: Float): Float =
        (abs(position) / THRESHOLD).coerceAtMost(1f) * (FAINT + (1 - FAINT) * armed)

    /** The same for a row that is held back to the left, which never gets far. */
    fun heldColorAlpha(position: Float): Float = (abs(position) / (THRESHOLD * RESISTANCE)).coerceAtMost(1f)

    /** How visible the icon beside the row is: it only shows once the row is [clear] of it (both in the same unit), never through its text. */
    fun iconAlpha(gap: Float, clear: Float): Float = if (clear <= 0f) 1f else ((abs(gap) - clear) / (clear / 2)).coerceIn(0f, 1f)
}
