package app.jotter.core

import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import kotlin.test.Test
import kotlin.test.assertEquals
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
}
