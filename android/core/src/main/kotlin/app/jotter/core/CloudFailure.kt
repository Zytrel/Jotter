package app.jotter.core

import java.io.FileNotFoundException
import java.io.IOException
import java.io.InterruptedIOException

/**
 * Why an online service could not be used, and with that whether trying again later makes sense.
 * Same rules as the desktop app (Jotter.Core CloudFailure, cases in testdata/shared/cloud-failure.json).
 */
enum class CloudFailure(val passes: Boolean) {
    /** No connection, or something on the way (VPN, proxy) refuses it: passes by itself, and trying costs nothing. */
    Offline(true),
    /** The service is overloaded, limits the rate or did not answer in time: passes by itself, but trying may cost quota. */
    Busy(true),
    /** Key refused or no credit left: only the user can change that. */
    Account(false),
    /** This request is refused (recording too large, unknown model): it would be refused again. */
    Rejected(false);

    companion object {
        /**
         * Google's answer when the prepaid billing account behind a Gemini key is empty; [error] is the answer or a message that
         * contains it. Google does not switch such a key to the free tier, so the user needs to know what to do. The status was
         * 429 until September 2026 and is 402 since.
         */
        fun noGeminiCredit(error: String): Boolean = error.contains("prepayment credits", ignoreCase = true)

        private val KEY_REFUSED = Regex("returned (401\\b|400\\b.*API_KEY_INVALID)", RegexOption.DOT_MATCHES_ALL)

        /** The service does not know the key; [error] is the message of an [ApiException]. Gemini says so with 400. */
        fun keyRefused(error: String): Boolean = KEY_REFUSED.containsMatchIn(error)

        /** [body] is the answer of the service: some name an empty account "too many requests". */
        fun ofStatus(status: Int, body: String): CloudFailure = when {
            status == 429 && (body.contains("insufficient_quota", ignoreCase = true) || noGeminiCredit(body)) -> Account
            // Groq's answer to an address it does not serve (VPN exit): the key is fine.
            status == 403 && body.contains("check your network settings", ignoreCase = true) -> Offline
            status == 401 || status == 402 || status == 403 -> Account
            status == 408 || status == 425 || status == 429 || status >= 500 -> Busy
            else -> Rejected
        }

        fun of(e: Throwable): CloudFailure = when (e) {
            is ApiException -> ofStatus(e.code, e.message.orEmpty())
            is InterruptedIOException -> Busy   // timeouts
            is FileNotFoundException -> Rejected   // the recording itself is gone
            is IOException -> Offline
            else -> Rejected
        }

        private val WAIT_MINUTES = longArrayOf(2, 5, 15, 30, 60)

        /** Tries in a row that may have cost quota before Jotter stops trying by itself. */
        const val MAX_ATTEMPTS = 10

        /** How long to wait after [failures] failed tries in a row (1 = the first), or null to stop. */
        fun waitMinutes(failures: Int): Long? =
            if (failures >= MAX_ATTEMPTS) null else WAIT_MINUTES[(failures - 1).coerceIn(WAIT_MINUTES.indices)]

        private val OFFLINE_WAIT_MINUTES = longArrayOf(10, 20, 40, 60)

        /**
         * How long to wait after [failures] tries in a row (1 = the first) that did not get through although the phone has a
         * network (a Wi-Fi without internet, a VPN the service refuses). They cost no quota, so they never stop; but each one
         * wakes the phone, so they get rarer.
         */
        fun offlineWaitMinutes(failures: Int): Long = OFFLINE_WAIT_MINUTES[(failures - 1).coerceIn(OFFLINE_WAIT_MINUTES.indices)]
    }
}

/**
 * Watches a run over several recordings for an outage. Two tries in a row that did not get through mean that the service cannot
 * be reached: the rest of the run would fail the same way, and every try keeps the radio on until it gives up. One alone does
 * not end the run, because a single recording that cannot be read looks the same and must not hold up the others.
 */
class OutageWatch {
    private var inARow = 0

    /** Takes the result of a try ([failure] is null when it worked); true when the run should end here. */
    fun endsRun(failure: CloudFailure?): Boolean {
        inARow = if (failure == CloudFailure.Offline) inARow + 1 else 0
        return inARow >= 2
    }
}
