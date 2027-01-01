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
    @Test fun changingTheTitleServiceInvalidatesPendingAnswers() {
        val requested = ApiEndpoint("https://example.test", "old", "speech", "text")
        assertTrue(requested.sameTitleService(requested.copy(transcribeModel = "other")))
        assertFalse(requested.sameTitleService(requested.copy(provider = ApiProvider.GROQ)))
        assertFalse(requested.sameTitleService(requested.copy(baseUrl = "https://other.test")))
        assertFalse(requested.sameTitleService(requested.copy(textModel = "other")))
        assertFalse(requested.sameTitleService(requested.copy(key = "new")))
    }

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
        assertTrue(CloudFailure.keyRefused(owed.message))   // said in plain words instead of the answer
        assertEquals(CloudFailure.Account, titles.failure)
        assertTrue(titles.stopped)
    }

    private val refused = OwedTitle.Why.Refused
    private val settings = OwedTitle.Why.Settings
    private fun CloudTitles.owed(before: OwedTitle? = null, others: List<OwedTitle> = emptyList()) =
        (ask(said, before) { OwedTitle.settingsInDoubt(others) } as CloudTitles.Answer.Later).owed

    @Test fun anUnknownModelCountsAgainstNoRecordingNotEvenASingleOne() {
        for ((code, answer) in listOf(
            404 to """{"error":{"message":"The model `x` does not exist or you do not have access to it.","code":"model_not_found"}}""",
            404 to "",
            400 to """{"error":{"message":"The model `x` has been decommissioned and is no longer supported.","code":"model_decommissioned"}}""",
            400 to """{"message":"Invalid model: x","type":"invalid_model","code":"1500"}""",
            400 to """{"error":{"message":"x is not a valid model ID","code":400}}""",
        )) {
            val titles = service(code) { answer }
            val owed = titles.owed(OwedTitle(refused, 3, "", 1))
            assertEquals(settings, owed.why, answer)
            assertEquals(3, owed.refusals)
            assertEquals(0, owed.alone)
            assertTrue(titles.stopped)
        }
    }

    @Test fun aWebPageInsteadOfAnAnswerIsAWrongAddress() {
        assertEquals(settings, service { "<html></html>" }.owed().why)
    }

    @Test fun severalRefusedInARowMeanTheSettingsAndCountForNone() {
        val titles = service(400) { "no" }
        val first = titles.owed()
        assertEquals(OwedTitle(refused, 0, first.message, 1), first)   // it could be this one text
        assertFalse(titles.stopped)
        val second = titles.owed(others = listOf(first))
        assertEquals(OwedTitle(settings, 0, second.message), second)
        assertTrue(titles.stopped)
        assertEquals(0, first.settingsWrong().alone)
        assertEquals(second, titles.owed())   // the third is not sent
        assertEquals(2, requests)
        // Also in a later run, and as long as nothing got a title: one try, no count.
        val later = service(400) { "no" }
        assertEquals(second, later.owed(second, others = listOf(first.settingsWrong(), second)))
        assertTrue(later.stopped)
    }

    @Test fun theRecordingThatShowedTheWrongSettingsStaysUncountedWhenItIsAskedFirst() {
        // The others lost their counts when the settings turned out to be the reason: only this one's mark still says so.
        val marked = OwedTitle(settings, 2, "no")
        val titles = service(400) { "no" }
        val again = titles.owed(marked, others = listOf(OwedTitle(refused, 1, "no")))
        assertEquals(listOf(settings, 2, 0), listOf(again.why, again.refusals, again.alone))
        assertTrue(titles.stopped)   // one try in this run, as for any other that is asked first
        assertEquals(1, requests)
        // Once the service has named another one in this run, a refusal is this recording's own again.
        var answers = 0
        val http = OkHttpClient.Builder().addInterceptor(Interceptor { chain ->
            Response.Builder().request(chain.request()).protocol(Protocol.HTTP_1_1).code(if (answers++ == 0) 200 else 400).message("x")
                .body(says("Zahnarzt und Milch").toResponseBody("application/json".toMediaType())).build()
        }).build()
        val p = ApiProvider.GROQ
        val working = CloudTitles { ApiClient(ApiEndpoint(p.defaultUrl, "KEY", p.transcribeModel, p.textModel, p), http) }
        working.ask(said)
        assertEquals(listOf(refused, 3), working.owed(marked).let { listOf(it.why, it.refusals) })
        assertFalse(working.stopped)
    }

    @Test fun aRecordingRefusedAloneIsGivenUpAfterFiveUntilTheSettingsChange() {
        var owed: OwedTitle? = null
        repeat(OwedTitle.REFUSALS) {
            assertFalse(owed?.givenUp == true)
            owed = service(400) { "no" }.owed(owed)
        }
        assertTrue(owed!!.givenUp)
        // Another one is refused as well: it was not about this recording.
        assertFalse(owed!!.settingsWrong().givenUp)
        // The settings are changed.
        assertEquals(OwedTitle(OwedTitle.Why.Away), owed!!.asNew())
        // The service names others: it was.
        assertTrue(owed!!.serviceWorks().settingsWrong().givenUp)
    }

    @Test fun whileTheServiceNamesOthersEachRefusalIsTheRecordingsOwn() {
        var answers = 0
        val http = OkHttpClient.Builder().addInterceptor(Interceptor { chain ->
            Response.Builder().request(chain.request()).protocol(Protocol.HTTP_1_1).code(if (answers++ == 0) 200 else 400).message("x")
                .body(says("Zahnarzt und Milch").toResponseBody("application/json".toMediaType())).build()
        }).build()
        val p = ApiProvider.GROQ
        val titles = CloudTitles { ApiClient(ApiEndpoint(p.defaultUrl, "KEY", p.transcribeModel, p.textModel, p), http) }
        titles.ask(said)
        val first = titles.owed()
        val second = titles.owed(others = listOf(first))
        assertEquals(listOf(1, 1), listOf(first.refusals, second.refusals))
        assertEquals(refused, second.why)
        assertFalse(titles.stopped)
    }

    @Test fun aWorkingServiceEndsTheDoubtAboutTheSettings() {
        assertEquals(OwedTitle(OwedTitle.Why.Away, 1, "x"), OwedTitle(settings, 1, "x").serviceWorks())
        assertFalse(OwedTitle.settingsInDoubt(listOf(OwedTitle(settings).serviceWorks(), OwedTitle(refused, 0, "", 2).serviceWorks())))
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
        assertEquals(owed.copy(alone = 2), OwedTitle.decode(owed.copy(alone = 2).encode()))
        assertNull(OwedTitle.decode("nonsense"))
        assertNull(OwedTitle.decode(null))
    }
}
