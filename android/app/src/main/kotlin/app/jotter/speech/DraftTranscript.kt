package app.jotter.speech

import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * The transcript in the making: the speech model on the phone hands over its text piece by piece, and the open note shows it.
 * Only one recording is transcribed at a time, by the open app or by the background worker, so there is one for the whole app.
 * It is only ever shown, never saved, edited or searched.
 */
object DraftTranscript {
    /** [note]: the name of the recording when its transcription began. [text]: all that was heard so far. */
    data class Draft(val note: String, val text: String)

    private val _now = MutableStateFlow<Draft?>(null)
    val now: StateFlow<Draft?> = _now.asStateFlow()

    private val _over = MutableSharedFlow<Unit>(extraBufferCapacity = 1)
    /** The work on a recording has ended, whatever came of it: its transcript and title are in the folder now, if there are any. */
    val over: SharedFlow<Unit> = _over.asSharedFlow()

    fun heard(note: String, text: String) { _now.value = Draft(note, text) }

    /** What was heard so far of the recording [note]; empty when it is not the one being transcribed. */
    fun of(note: String): String = _now.value?.takeIf { it.note == note }?.text.orEmpty()

    /** Call after everything that belongs to the recording's new name was noted. */
    fun end() {
        _now.value = null
        _over.tryEmit(Unit)
    }
}
