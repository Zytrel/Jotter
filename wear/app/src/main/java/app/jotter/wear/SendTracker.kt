package app.jotter.wear

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/** Why queued notes are still waiting; shown in the menu so the watch can say what is wrong. */
enum class SendStatus { IDLE, SENDING, PHONE_UNREACHABLE, AWAITING_ACK, FAILED }

/** [unansweredSince] is when the phone was first left to confirm something it has not confirmed yet, 0 if nothing is open. */
data class SendState(val status: SendStatus = SendStatus.IDLE, val unansweredSince: Long = 0L) {
    /**
     * How long from [now] until a missing confirmation is worth a warning, null when none is open. The ack normally takes a
     * moment, so "not confirming" is only true after [ACK_TIMEOUT_MS] (docs/wear-protocol.md).
     */
    fun warnInMs(now: Long): Long? =
        if (unansweredSince == 0L || (status != SendStatus.AWAITING_ACK && status != SendStatus.SENDING)) null
        else (unansweredSince + ACK_TIMEOUT_MS - now).coerceAtLeast(0L)

    companion object {
        const val ACK_TIMEOUT_MS = 60_000L
    }
}

/** Follows the send passes and the phone's acks. `pending` is the number of notes still queued. */
class SendTracker(private val clock: () -> Long = System::currentTimeMillis) {
    private val _state = MutableStateFlow(SendState())
    val state: StateFlow<SendState> = _state

    /** A pass starts. An open confirmation stays open, so sending again does not hide that the phone never answers. */
    @Synchronized
    fun sending() {
        _state.value = _state.value.copy(status = SendStatus.SENDING)
    }

    /** A pass delivered everything it had to. */
    @Synchronized
    fun sent(pending: Int) {
        val since = _state.value.unansweredSince.takeIf { it > 0L } ?: clock()
        _state.value = if (pending == 0) SendState() else SendState(SendStatus.AWAITING_ACK, since)
    }

    @Synchronized
    fun unreachable() {
        _state.value = SendState(SendStatus.PHONE_UNREACHABLE)
    }

    @Synchronized
    fun failed() {
        _state.value = SendState(SendStatus.FAILED)
    }

    /** The phone confirmed a note, so it does answer: the wait for the others starts over. */
    @Synchronized
    fun acknowledged(pending: Int) {
        val status = _state.value.status
        _state.value = if (pending == 0) SendState()
        else SendState(status, if (status == SendStatus.AWAITING_ACK) clock() else 0L)
    }

    @Synchronized
    fun idle() {
        _state.value = SendState()
    }

    /** A pass that was stopped half way must not stay "sending". */
    @Synchronized
    fun stopped() {
        if (_state.value.status == SendStatus.SENDING) _state.value = _state.value.copy(status = SendStatus.IDLE)
    }
}
