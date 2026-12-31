package app.jotter.core

import okhttp3.Interceptor
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import java.net.UnknownHostException
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class CloudTitlesTest {
    private val said = "Morgen um neun Uhr zum Zahnarzt gehen und danach die Milch kaufen."
    private var requests = 0

    private fun service(code: Int = 200, answer: () -> String): CloudTitles {
        requests = 0
        val http = OkHttpClient.Builder().addInterceptor(Interceptor { chain ->
            requests++
            Response.Builder().request(chain.request()).protocol(Protocol.HTTP_1_1).code(code).message("x")
                .body(answer().toResponseBody("application/json".toMediaType())).build()
        }).build()
        val p = ApiProvider.GROQ
        return CloudTitles { ApiClient(ApiEndpoint(p.defaultUrl, "KEY", p.transcribeModel, p.textModel, p), http) }
    }

    private fun says(text: String) = """{"choices":[{"message":{"content":"$text"}}]}"""

    @Test fun theServiceNamesTheRecording() {
        val titles = service { says("Zahnarzt und Milch") }
        assertEquals(CloudTitles.Answer.Title("Zahnarzt und Milch"), titles.ask(said))
        assertTrue(titles.answered && !titles.stopped)
        assertNull(titles.failure)
    }

    @Test fun thoughtsAreNoTitle() {
        assertEquals(CloudTitles.Answer.Title("Zahnarzt und Milch"), service { says("<think>\\nHm.\\n</think>\\nZahnarzt und Milch") }.ask(said))
        // Cut off while it was still thinking: no title, and the user has to know.
        val answer = service { says("<think>\\nOkay, the user") }.ask(said)
        assertEquals(OwedTitle.Why.Refused, (answer as CloudTitles.Answer.Later).owed.why)
        assertTrue("no text" in answer.owed.message)
    }

    @Test fun withoutConnectionTheTitleFollowsAndNobodyElseIsAsked() {
        val titles = service { throw UnknownHostException("api.groq.com") }
        assertEquals(OwedTitle.Why.Away, (titles.ask(said) as CloudTitles.Answer.Later).owed.why)
        assertEquals(CloudFailure.Offline, titles.failure)
        assertTrue(titles.stopped)
        val before = OwedTitle(OwedTitle.Why.Refused, 2, "x")
        assertEquals(2, (titles.ask(said, before) as CloudTitles.Answer.Later).owed.refusals)
        assertEquals(1, requests)
    }

    @Test fun aRefusedKeyIsSaidAndNotCountedAgainstTheRecording() {
        val titles = service(401) { "invalid key" }
        val owed = (titles.ask(said) as CloudTitles.Answer.Later).owed
        assertEquals(OwedTitle.Why.Refused, owed.why)
        assertEquals(0, owed.refusals)
        assertTrue("401" in owed.message)
        assertEquals(CloudFailure.Account, titles.failure)
        assertTrue(titles.stopped)
    }

    @Test fun anUnknownModelStopsTheRunAfterTwoAndTheRecordingAfterFive() {
        val titles = service(404) { "model_not_found" }
        assertEquals(1, (titles.ask(said) as CloudTitles.Answer.Later).owed.refusals)
        assertFalse(titles.stopped)   // it could be this one text
        titles.ask(said)
        assertTrue(titles.stopped)
        assertEquals(CloudTitles.Answer.Unusable, service(400) { "no" }.ask(said, OwedTitle(OwedTitle.Why.Refused, OwedTitle.REFUSALS - 1, "")))
    }

    @Test fun withoutAKeyNothingIsSent() {
        val titles = CloudTitles { null }
        assertTrue(titles.stopped)
        assertEquals(CloudTitles.Answer.Later(OwedTitle(OwedTitle.Why.NotSetUp)), titles.ask(said))
        assertNull(titles.failure)
    }

    @Test fun nonsenseKeepsThePlainTitle() {
        assertEquals(CloudTitles.Answer.Unusable, service { says("eins zwei drei vier fuenf sechs sieben acht neun zehn") }.ask(said))
    }

    @Test fun whatIsOwedSurvivesStorage() {
        val owed = OwedTitle(OwedTitle.Why.Refused, 3, "Title API returned 404: a|b")
        assertEquals(owed, OwedTitle.decode(owed.encode()))
        assertNull(OwedTitle.decode("nonsense"))
        assertNull(OwedTitle.decode(null))
    }
}
