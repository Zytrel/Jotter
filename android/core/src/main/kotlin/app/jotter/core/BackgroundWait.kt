package app.jotter.core

/** How long the background run for new recordings waits after [failed] runs in a row that broke off (the folder could not be read). */
object BackgroundWait {
    private const val FIRST_MS = 30_000L
    private const val LONGEST_MS = 5 * 60 * 60_000L

    fun afterFailedRuns(failed: Int): Long = (FIRST_MS shl (failed - 1).coerceIn(0, 20)).coerceAtMost(LONGEST_MS)
}
