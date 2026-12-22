package app.jotter.wear

/**
 * Lets a running send pass pick up what arrived while it was busy. Without it, every new recording replaced the running pass:
 * a long recording on its way to the phone was cut off and sent again from the beginning, each time.
 */
class PassGate {
    private var running = false
    private var again = false

    /** A pass starts. */
    @Synchronized
    fun begin() {
        running = true
        again = false
    }

    /** Asks the running pass for one more round. False when none is running, so the caller has to start one. */
    @Synchronized
    fun askAgain(): Boolean {
        if (!running) return false
        again = true
        return true
    }

    /**
     * The pass is through with a round. True: someone asked meanwhile, go around once more. False: the pass is over, and
     * whoever asks from now on starts a new one (so no request falls between the two).
     */
    @Synchronized
    fun roundDone(): Boolean {
        if (again) {
            again = false
            return true
        }
        running = false
        return false
    }

    /** The pass ended, also when it was stopped or failed. */
    @Synchronized
    fun end() {
        running = false
        again = false
    }
}
