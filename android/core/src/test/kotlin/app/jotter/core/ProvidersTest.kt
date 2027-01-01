package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.Interceptor
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Request
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import okio.Buffer
import java.io.InterruptedIOException
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** What each provider is sent and how its answer is read; no request leaves the test. */
class ProvidersTest {
    private class Sent(val request: Request, val body: ByteArray) {
        val json: JsonObject get() = Json.parseToJsonElement(body.decodeToString()).jsonObject
    }

    private class Fake(private val code: Int = 200, private val answer: (Request) -> String) : Interceptor {
        val sent = ArrayList<Sent>()
        val http: OkHttpClient get() = OkHttpClient.Builder().addInterceptor(this).build()
        override fun intercept(chain: Interceptor.Chain): Response {
            val request = chain.request()
            sent += Sent(request, Buffer().also { request.body?.writeTo(it) }.readByteArray())
            return Response.Builder().request(request).protocol(Protocol.HTTP_1_1).code(code).message("x")
                .body(answer(request).toResponseBody("application/json".toMediaType())).build()
        }
    }

    private fun client(p: ApiProvider, fake: Fake, speech: String = p.transcribeModel, text: String = p.textModel) =
        ApiClient(ApiEndpoint(p.defaultUrl, "KEY", speech, text, p), fake.http, pollMs = 1)

    private val audio = byteArrayOf(1, 2, 3)
    private val said = "Morgen um neun Uhr zum Zahnarzt gehen und danach die Milch kaufen."

    @Test fun providersComeInTheirFixedOrder() {
        assertEquals(listOf("groq", "gemini", "openai", "anthropic", "assemblyai", "deepgram", "custom"), ApiProvider.entries.map { it.id })
        assertEquals(ApiProvider.GROQ, ApiProvider.fromId("something else"))
    }

    @Test fun groqKeepsTheOpenAiFormat() {
        val fake = Fake { """{"text":" hallo "}""" }
        assertEquals("hallo", client(ApiProvider.GROQ, fake).transcribe(audio, "a.m4a", "audio/mp4"))
        assertEquals("https://api.groq.com/openai/v1/audio/transcriptions", fake.sent.single().request.url.toString())
        assertEquals("Bearer KEY", fake.sent.single().request.header("Authorization"))
    }

    @Test fun geminiTakesTheAudioInline() {
        val fake = Fake { """{"candidates":[{"content":{"parts":[{"text":"hm","thought":true},{"text":" Guten "},{"text":"Tag "}]}}]}""" }
        assertEquals("Guten Tag", client(ApiProvider.GEMINI, fake).transcribe(audio, "a.m4a", "audio/mp4", "de"))
        val sent = fake.sent.single()
        assertEquals("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent", sent.request.url.toString())
        assertEquals("KEY", sent.request.header("x-goog-api-key"))
        assertNull(sent.request.header("Authorization"))
        val parts = sent.json["contents"]!!.jsonArray[0].jsonObject["parts"]!!.jsonArray
        assertTrue("'de'" in parts[0].toString())
        assertEquals("""{"mime_type":"audio/m4a","data":"AQID"}""", parts[1].jsonObject["inline_data"].toString())
    }

    @Test fun deepgramGetsThePlainAudioAndTheOptOut() {
        val fake = Fake { """{"results":{"channels":[{"alternatives":[{"transcript":"guten tag"}]}]}}""" }
        assertEquals("guten tag", client(ApiProvider.DEEPGRAM, fake).transcribe(audio, "a.m4a", "audio/mp4"))
        val sent = fake.sent.single()
        assertEquals("/v1/listen", sent.request.url.encodedPath)
        assertEquals("true", sent.request.url.queryParameter("mip_opt_out"))
        assertEquals("true", sent.request.url.queryParameter("detect_language"))
        assertEquals("nova-3", sent.request.url.queryParameter("model"))
        assertEquals("Token KEY", sent.request.header("Authorization"))
        assertContentEquals(audio, sent.body)
    }

    @Test fun assemblyAiUploadsThenAsksUntilItIsDone() {
        var asked = 0
        val fake = Fake {
            when (it.url.encodedPath) {
                "/v2/upload" -> """{"upload_url":"https://cdn.example/a"}"""
                "/v2/transcript" -> """{"id":"job1"}"""
                else -> if (++asked < 3) """{"status":"processing","text":null}""" else """{"status":"completed","text":" fertig "}"""
            }
        }
        assertEquals("fertig", client(ApiProvider.ASSEMBLYAI, fake).transcribe(audio, "a.m4a", "audio/mp4", "de"))
        assertTrue(fake.sent.all { it.request.header("Authorization") == "KEY" })
        assertEquals("""{"audio_url":"https://cdn.example/a","language_code":"de"}""", fake.sent[1].json.toString())   // no model: the provider's default
        assertEquals("/v2/transcript/job1", fake.sent.last().request.url.encodedPath)
        assertEquals(5, fake.sent.size)
    }

    @Test fun assemblyAiErrorsDoNotShowTheKeyAndEndlessJobsTimeOut() {
        fun fake(state: String) = Fake { if (it.url.encodedPath == "/v2/upload") """{"upload_url":"u"}""" else if (it.method == "POST") """{"id":"j"}""" else state }
        val e = assertFailsWith<ApiException> { client(ApiProvider.ASSEMBLYAI, fake("""{"status":"error","error":"bad KEY"}""")).transcribe(audio, "a", "audio/mp4") }
        assertFalse("KEY" in e.message!!)
        val late = assertFailsWith<InterruptedIOException> { client(ApiProvider.ASSEMBLYAI, fake("""{"status":"queued"}""")).transcribe(audio, "a", "audio/mp4") }
        assertEquals(CloudFailure.Busy, CloudFailure.of(late))
    }

    @Test fun anthropicWritesTitlesOnly() {
        val fake = Fake { """{"content":[{"type":"thinking","thinking":"","signature":"x"},{"type":"text","text":"Zahnarzt und Milch"}]}""" }
        val client = client(ApiProvider.ANTHROPIC, fake)
        assertEquals("Zahnarzt und Milch", client.title(said))
        val sent = fake.sent.single()
        assertEquals("https://api.anthropic.com/v1/messages", sent.request.url.toString())
        assertEquals("KEY", sent.request.header("x-api-key"))
        assertEquals("2023-06-01", sent.request.header("anthropic-version"))
        assertNull(sent.request.header("Authorization"))
        assertFalse("temperature" in sent.json)   // refused by the current models
        assertFailsWith<ApiException> { client.transcribe(audio, "a", "audio/mp4") }
    }

    @Test fun thinkingDoesNotEatTheShortAnswer() {
        fun check(model: String, thinking: String?, effort: String?, limit: Int) {
            val body = ApiClient.anthropicBody(model, "s", "u", 24)
            assertEquals(thinking, body["thinking"]?.jsonObject?.get("type")?.jsonPrimitive?.content, model)
            assertEquals(effort, body["output_config"]?.jsonObject?.get("effort")?.jsonPrimitive?.content, model)
            assertEquals(limit.toString(), body["max_tokens"].toString(), model)
        }
        check("claude-haiku-5-5", "disabled", null, 24)
        check("claude-sonnet-5-5", "between_tools", null, 24)
        check("claude-opus-5-5", null, "low", 4024)
        check("claude-sonnet-5-6", null, "low", 4024)
        check("claude-haiku-4-5", null, null, 4024)
        assertTrue("\"thinkingLevel\":\"low\"" in ApiClient.geminiBody("gemini-3.8-flash", "s", "u", 24).toString())
        assertFalse("thinkingConfig" in ApiClient.geminiBody("gemini-3.5-flash-lite", "s", "u", 24).toString())
    }

    @Test fun geminiWritesTitles() {
        val fake = Fake { """{"candidates":[{"content":{"parts":[{"text":"Zahnarzt und Milch"}]}}]}""" }
        assertEquals("Zahnarzt und Milch", client(ApiProvider.GEMINI, fake).title(said))
        assertTrue("systemInstruction" in fake.sent.single().json)
    }

    @Test fun aRejectedGeminiKeyCountsAsRejected() {
        val e = assertFailsWith<ApiException> { client(ApiProvider.GEMINI, Fake(400) { """{"error":{"code":400,"details":[{"reason":"API_KEY_INVALID"}]}}""" }).modelIds() }
        assertEquals(401, e.code)
        // Not from the answer above: the key of these tests, "KEY", is blanked out in it.
        assertTrue(CloudFailure.keyRefused("""Title API returned 400: {"error":{"code":400,"details":[{"reason":"API_KEY_INVALID"}]}}"""))
        assertFalse(CloudFailure.keyRefused("Title API returned 400: {}"))
        assertFalse(CloudFailure.keyRefused("Title API returned 403: 401"))
        assertEquals(CloudFailure.Account, CloudFailure.of(e))
        assertEquals(400, assertFailsWith<ApiException> { client(ApiProvider.GEMINI, Fake(400) { "other" }).modelIds() }.code)
    }

    @Test fun modelListsOfTheOtherProviders() {
        val gemini = Fake { """{"models":[{"name":"models/gemini-3.8-flash","supportedGenerationMethods":["generateContent"]},{"name":"models/gemini-tts","supportedGenerationMethods":["generateContent"]},{"name":"models/gemini-x","supportedGenerationMethods":["embedContent"]},{"name":"models/gemma","supportedGenerationMethods":["generateContent"]}]}""" }
        assertEquals(listOf("gemini-3.8-flash"), ModelCatalog.pick(client(ApiProvider.GEMINI, gemini).modelIds(), ApiProvider.GEMINI, transcription = true))
        val claude = Fake { """{"data":[{"id":"claude-haiku-5-5"}]}""" }
        assertEquals(listOf("claude-haiku-5-5"), client(ApiProvider.ANTHROPIC, claude).modelIds())
        assertEquals("https://api.anthropic.com/v1/models", claude.sent.single().request.url.toString())
        assertEquals(listOf(ApiProvider.ASSEMBLYAI, ApiProvider.DEEPGRAM), ApiProvider.entries.filterNot { ModelCatalog.canList(it) })
    }

    @Test fun settingsWithOneProviderKeepItForBothTasks() {
        val old = mapOf("provider" to "openai", "transcribeModel" to "whisper-1", "textModel" to "gpt-4o-mini")
        val choice = CloudChoice.read(old::get)
        assertEquals(CloudChoice(ApiProvider.OPENAI, ApiProvider.OPENAI, mapOf(ApiProvider.OPENAI to "whisper-1"), mapOf(ApiProvider.OPENAI to "gpt-4o-mini")), choice)
        assertEquals(CloudChoice(), CloudChoice.read { null })
        // Stored in the new form and read again: the same, and the old values are gone.
        val stored = choice.write()
        assertTrue(stored.containsKey("transcribeModel") && stored["transcribeModel"] == null)
        assertEquals(choice, CloudChoice.read(stored::get))
    }

    @Test fun theModelStaysWithItsProvider() {
        val choice = CloudChoice(ApiProvider.DEEPGRAM, ApiProvider.ANTHROPIC, mapOf(ApiProvider.GROQ to "whisper-large-v3", ApiProvider.DEEPGRAM to "nova-2"), mapOf(ApiProvider.GROQ to "x"))
        assertEquals(choice, CloudChoice.read(choice.write()::get))
    }

    @Test fun aProviderThatCannotDoTheTaskIsNotUsedForIt() {
        val choice = CloudChoice.read(mapOf("provider" to "anthropic", "textProvider" to "deepgram")::get)
        assertEquals(ApiProvider.GROQ, choice.provider)
        assertEquals(ApiProvider.GROQ, choice.textProvider)
    }
}
