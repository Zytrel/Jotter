package app.jotter.core

/**
 * Recordings the phone's recorder left in its private folder because the app ended before it could hand them over (a crash or
 * a kill right after "stop", or in the middle of a recording). Nothing looked there again, so such a recording was lost
 * although its file was still on the phone.
 */
object LeftoverRecordings {
    enum class Step {
        /** A playable recording: it becomes a note like any other. */
        Take,
        /** An empty file (the recording never started): removed. */
        Drop,
        /** Has content but cannot be played (an .m4a that was cut off has no end): left where it is, nothing is thrown away. */
        Leave,
    }

    /** What to do with a leftover of [size] bytes; [durationMs] is 0 when the file cannot be read as audio. */
    fun step(size: Long, durationMs: Long): Step = when {
        durationMs > 0 -> Step.Take
        size <= 0 -> Step.Drop
        else -> Step.Leave
    }

    /**
     * When the recording began, epoch millis: the recorder names its file after that moment ("1797760801500.m4a"). For any
     * other name, the end of the file's last write minus its length.
     */
    fun startOf(fileName: String, lastModified: Long, durationMs: Long): Long =
        fileName.substringBeforeLast('.').toLongOrNull()?.takeIf { it > 0 } ?: (lastModified - durationMs)
}
