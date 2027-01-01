package app.jotter.core

/**
 * A transcribed recording has only a plain title because the service that writes titles gave none: why, and how often it refused.
 * It gets its title later, without being transcribed again.
 *
 * [refusals] are this recording's own: the service wrote titles for others around that time. [alone] are those since the service
 * last wrote a title, while no other recording was refused: whether the recording or the settings are the reason is not known yet.
 */
data class OwedTitle(val why: Why, val refusals: Int = 0, val message: String = "", val alone: Int = 0) {
    enum class Why {
        /** No key (an own server: no address) yet. */
        NotSetUp,
        /** No connection, or the service is busy: passes by itself. */
        Away,
        /** The service answers with an error: the key, the credit, or something about this recording. */
        Refused,
        /** The service refuses whatever it is asked: the model or another setting is wrong. Never counted against a recording. */
        Settings,
    }

    /** Refused so often that the recording keeps its plain title, until the settings change ([asNew]). */
    val givenUp get() = refusals + alone >= REFUSALS

    /** The settings changed: what the service refused before says nothing any more. */
    fun asNew() = if (why == Why.NotSetUp) OwedTitle(why) else OwedTitle(Why.Away)

    /** The service wrote a title for another recording: the settings are right, so the refusals were about this one. */
    fun serviceWorks() = copy(why = if (why == Why.Settings) Why.Away else why, refusals = refusals + alone, alone = 0)

    /** Another recording was refused as well: the settings are the reason, and nothing counts against this one. */
    fun settingsWrong() = copy(alone = 0)

    fun encode() = "$why|$refusals,$alone|$message"

    companion object {
        fun decode(text: String?): OwedTitle? {
            val p = text?.split('|', limit = 3)?.takeIf { it.size == 3 } ?: return null
            val counts = p[1].split(',').map { it.toIntOrNull() ?: 0 }
            return OwedTitle(Why.entries.firstOrNull { it.name == p[0] } ?: return null, counts[0], p[2], counts.getOrElse(1) { 0 })
        }

        /** How often a request is refused for one recording before it keeps its plain title: its text may be the reason. */
        const val REFUSALS = 5

        /** Whether the service refused one of the [others] too since it last wrote a title: then it is not about one recording. */
        fun settingsInDoubt(others: Iterable<OwedTitle>) = others.any { it.alone > 0 || it.why == Why.Settings }
    }
}

/** How the service that writes titles did in a run. */
interface TitleService {
    /** The service cannot be used in this run (any more). */
    val stopped: Boolean
    /** Why the service could not be used; null when it was not asked or answered. */
    val failure: CloudFailure?
    /** The service answered at least once. */
    val answered: Boolean
}

/**
 * Titles from a service for the recordings of one run. [client] is null while the service is not set up. Once it cannot be used,
 * the others of the run are not tried: each would wait for the same failure.
 */
class CloudTitles(client: () -> ApiClient?) : TitleService {
    sealed interface Answer {
        data class Title(val text: String) : Answer
        /** The model answered, but nothing that can be a title: the plain one stays. */
        data object Unusable : Answer
        /** Asked again later, unless it was refused too often ([OwedTitle.givenUp]); until then the plain title. */
        data class Later(val owed: OwedTitle) : Answer
    }

    private val client by lazy(client)
    private var stop: OwedTitle? = null

    override val stopped get() = stop != null || client == null

    override var failure: CloudFailure? = null
        private set

    override var answered = false
        private set

    /**
     * [before]: what is known from earlier tries for this recording. [othersRefused]: the service refused another recording too
     * since it last wrote a title ([OwedTitle.settingsInDoubt]). A recording that was refused for the settings before is in that
     * doubt by itself: the others lost their counts then, and asked first it would be taken for the only one. Blocks.
     */
    fun ask(transcript: String, before: OwedTitle? = null, othersRefused: () -> Boolean = { false }): Answer {
        fun noted(why: OwedTitle.Why, message: String = "") =
            OwedTitle(why, before?.refusals ?: 0, message, if (why == OwedTitle.Why.Settings) 0 else before?.alone ?: 0)
        val service = client ?: return Answer.Later(noted(OwedTitle.Why.NotSetUp))
        stop?.let { return Answer.Later(noted(it.why, it.message)) }
        try {
            val title = service.title(transcript)
            answered = true
            return title?.let { Answer.Title(it) } ?: Answer.Unusable
        } catch (e: Exception) {
            val why = CloudFailure.of(e)
            failure = why
            val message = (e.message ?: e.javaClass.simpleName).take(300)
            if (why == CloudFailure.Rejected && !isAboutSettings(e) && (answered || !(before?.why == OwedTitle.Why.Settings || othersRefused()))) {
                // About this recording as far as is known: the next one shows whether the others are refused too.
                val refused = noted(OwedTitle.Why.Refused, message)
                return Answer.Later(if (answered) refused.copy(refusals = refused.refusals + 1) else refused.copy(alone = refused.alone + 1))
            }
            val owed = noted(if (why == CloudFailure.Rejected) OwedTitle.Why.Settings else if (why.passes) OwedTitle.Why.Away else OwedTitle.Why.Refused, message)
            stop = owed
            return Answer.Later(owed)
        }
    }

    companion object {
        /**
         * What the services say about a model they do not (or no longer) have: Groq, OpenAI and compatible ones as code of the error,
         * Mistral and OpenRouter in words.
         */
        private val UNKNOWN_MODEL = Regex("model_not_found|model_decommissioned|invalid_model|(invalid|unknown|unsupported) model|not a valid model|model\\b.{0,80}\\b(not found|not exist|decommissioned|not supported)", RegexOption.IGNORE_CASE)

        /** A refusal that is not about the text: no such model or address, or the answer is not that of such a service. */
        private fun isAboutSettings(e: Exception) = when (e) {
            is ApiException -> e.code == 404 || e.code == 405 || e.code == 410 || (e.code in 400..499 && UNKNOWN_MODEL.containsMatchIn(e.message.orEmpty()))
            is IllegalArgumentException -> true   // an address that is none, or a web page instead of an answer
            else -> false
        }
    }
}
