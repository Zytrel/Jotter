package app.jotter.core

/**
 * How often the app looks at Drive by the clock, in minutes: while it is on screen, and in the background. 0 stands for
 * "Manual only" and "Off". What the user changes here always goes up right away, whatever these say.
 */
object DrivePolls {
    const val OPEN_DEFAULT = 2
    const val BACKGROUND_DEFAULT = 30
    /** What the settings offer, in their order. The Windows app offers the same times for its open window. */
    val OPEN = listOf(1, 2, 5, 10, 0)
    /** Android runs periodic background work every 15 minutes at the earliest. */
    val BACKGROUND = listOf(15, 30, 60, 180, 0)

    /** A stored value the settings do not offer counts as the default. */
    fun open(stored: Int) = if (stored in OPEN) stored else OPEN_DEFAULT
    fun background(stored: Int) = if (stored in BACKGROUND) stored else BACKGROUND_DEFAULT
}
