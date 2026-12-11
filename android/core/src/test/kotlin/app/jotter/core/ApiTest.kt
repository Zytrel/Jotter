package app.jotter.core

import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertFailsWith
import kotlin.test.assertTrue

class ApiTest {
    @Test fun urlAppendsPathOnce() {
        val ep = ApiEndpoint("https://api.groq.com/openai/v1", "k", "m", "t")
        assertEquals("https://api.groq.com/openai/v1/audio/transcriptions", ep.url("audio/transcriptions").toString())
        val ep2 = ApiEndpoint("https://x.test/v1/audio/transcriptions", "k", "m", "t")
        assertEquals("https://x.test/v1/audio/transcriptions", ep2.url("audio/transcriptions").toString())
    }

    @Test fun plainHttpIsRejected() {
        assertFailsWith<IllegalArgumentException> { ApiEndpoint("http://example.com/v1", "k", "m", "t").url("x") }
    }

    @Test fun keyIsBlankedInErrors() {
        assertEquals("bad *** key", ApiEndpoint("https://a.b", "secret", "m", "t").safe("bad secret key"))
    }

    @Test fun chatBodyUsesTheFieldsTheModelAccepts() {
        val luna = OpenAiCompatClient.chatBody("gpt-6-luna", "s", "u", 24)
        assertEquals("24", luna["max_completion_tokens"].toString())
        assertEquals("\"none\"", luna["reasoning_effort"].toString())
        assertFalse(luna.containsKey("max_tokens"))
        val o4 = OpenAiCompatClient.chatBody("o4-mini", "s", "u", 24)
        assertTrue(o4.containsKey("max_completion_tokens"))
        assertFalse(o4.containsKey("temperature"))
        val qwen = OpenAiCompatClient.chatBody("qwen/qwen3.8-27b", "s", "u", 24)
        assertEquals("24", qwen["max_tokens"].toString())
        assertTrue(qwen.containsKey("temperature"))
    }
}
