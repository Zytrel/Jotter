package app.jotter

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * Whether the app is on screen. The speech model on the phone transcribes only then; what goes to a cloud service is
 * transcribed at any time, off screen by the background worker ([app.jotter.data.WearProcessWorker]).
 */
object AppScreen {
    private var activities = 0
    private val _shown = MutableStateFlow(false)
    val shown: StateFlow<Boolean> = _shown.asStateFlow()
    val visible get() = _shown.value

    /** From the main thread, when an activity starts or stops. */
    fun started() { _shown.value = ++activities > 0 }
    fun stopped() { _shown.value = --activities > 0 }
}
