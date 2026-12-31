package app.jotter.core

/**
 * When a Drive sync that failed is tried again by itself, so that a new recording does not wait for the next look at Drive by
 * the clock (see [DrivePolls]), which can be half an hour away or switched off.
 */
object DriveRetry {
    /**
     * Minutes until the next try, which also needs a network; 0 = as soon as there is one, null = no more by itself.
     * [failures]: tries in a row that failed although there was a network (1 = the first). [again]: this was such a try itself.
     * Without a network the wait costs nothing; a try that was started for a network and finds none waits a moment all the same,
     * so that the two can never chase each other.
     */
    fun waitMinutes(online: Boolean, failures: Int, again: Boolean): Long? = when {
        online -> CloudFailure.waitMinutes(failures)
        again -> 1
        else -> 0
    }
}
