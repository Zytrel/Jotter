package app.jotter

/**
 * Whether the app is on screen. The speech model on the phone begins a transcription only then; what goes to a cloud service is
 * transcribed at any time, off screen by the background worker ([app.jotter.data.WearProcessWorker]).
 */
object AppScreen {
    @Volatile private var activities = 0
    val visible get() = activities > 0

    /** From the main thread, when an activity starts or stops. */
    fun started() { activities++ }
    fun stopped() { activities-- }
}
