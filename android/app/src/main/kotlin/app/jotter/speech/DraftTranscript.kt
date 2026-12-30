package app.jotter.speech

import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update

/**
 * The transcript in the making: the speech model on the phone hands over its text piece by piece, and the open note shows it.
 * Only one recording is transcribed at a time, by the open app or by the background worker, so there is one for the whole app.
 * It is only ever shown, never saved, edited or searched.
 */
object DraftTranscript {
    /** [note]: the name of the recording, also when it was renamed meanwhile. [text]: all that was heard so far. */
    data class Draft(val note: String, val text: String)

    private val _now = MutableStateFlow<Draft?>(null)
    val now: StateFlow<Draft?> = _now.asStateFlow()

    private val _over = MutableSharedFlow<Unit>(extraBufferCapacity = 1)
    /** The work on a recording has ended, whatever came of it: its transcript and title are in the folder now, if there are any. */
    val over: SharedFlow<Unit> = _over.asSharedFlow()

    fun begin(note: String) { _now.value = Draft(note, "") }

    fun heard(text: String) = _now.update { it?.copy(text = text) }

    /** The recording got another name while it is being transcribed. */
    fun renamed(from: String, to: String) = _now.update { if (it?.note == from) it.copy(note = to) else it }

    /** What was heard so far of the recording [note]; empty when it is not the one being transcribed. */
    fun of(note: String): String = _now.value?.takeIf { it.note == note }?.text.orEmpty()

    /** Call after everything that belongs to the recording's new name was noted. */
    fun end() {
        _now.value = null
        _over.tryEmit(Unit)
    }
}
