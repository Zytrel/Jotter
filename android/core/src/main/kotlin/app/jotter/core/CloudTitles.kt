package app.jotter.core

/**
 * A transcribed recording has only a plain title because the service that writes titles gave none: why, and how often it refused.
 * It gets its title later, without being transcribed again.
 */
data class OwedTitle(val why: Why, val refusals: Int = 0, val message: String = "") {
    enum class Why {
        /** No key (an own server: no address) yet. */
        NotSetUp,
        /** No connection, or the service is busy: passes by itself. */
        Away,
        /** The service answers with an error only the user can change: the key, the credit, the model. */
        Refused,
    }

    fun encode() = "$why|$refusals|$message"

    companion object {
        fun decode(text: String?): OwedTitle? {
            val p = text?.split('|', limit = 3)?.takeIf { it.size == 3 } ?: return null
            return OwedTitle(Why.entries.firstOrNull { it.name == p[0] } ?: return null, p[1].toIntOrNull() ?: 0, p[2])
        }

        /** How often a request is refused for one recording before it keeps its plain title: its text may be the reason. */
        const val REFUSALS = 5
    }
}

/**
 * Titles from a service for the recordings of one run. [client] is null while the service is not set up. Once it cannot be used,
 * the others of the run are not tried: each would wait for the same failure.
 */
class CloudTitles(client: () -> ApiClient?) {
    sealed interface Answer {
        data class Title(val text: String) : Answer
        /** The model answered, but nothing that can be a title: the plain one stays. */
        data object Unusable : Answer
        /** Asked again later; until then the plain title. */
        data class Later(val owed: OwedTitle) : Answer
    }

    private val client by lazy(client)
    private var stop: OwedTitle? = null
    private var refusedInARow = 0

    /** The service cannot be used in this run (any more). */
    val stopped get() = stop != null || client == null

    /** Why the service could not be used; null when it was not asked or answered. */
    var failure: CloudFailure? = null
        private set

    /** The service answered at least once. */
    var answered = false
        private set

    /** [before]: what is known from earlier tries for this recording. Blocks. */
    fun ask(transcript: String, before: OwedTitle? = null): Answer {
        val service = client ?: return Answer.Later(OwedTitle(OwedTitle.Why.NotSetUp, before?.refusals ?: 0))
        stop?.let { return Answer.Later(it.copy(refusals = before?.refusals ?: 0)) }
        try {
            val title = service.title(transcript)
            answered = true
            refusedInARow = 0
            return title?.let { Answer.Title(it) } ?: Answer.Unusable
        } catch (e: Exception) {
            val why = CloudFailure.of(e)
            failure = why
            val message = (e.message ?: e.javaClass.simpleName).take(300)
            if (why == CloudFailure.Rejected) {
                val refusals = (before?.refusals ?: 0) + 1
                val owed = OwedTitle(OwedTitle.Why.Refused, refusals, message)
                if (++refusedInARow >= 2) stop = owed
                return if (refusals >= OwedTitle.REFUSALS) Answer.Unusable else Answer.Later(owed)
            }
            val owed = OwedTitle(if (why.passes) OwedTitle.Why.Away else OwedTitle.Why.Refused, before?.refusals ?: 0, message)
            stop = owed
            return Answer.Later(owed)
        }
    }
}
