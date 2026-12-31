package app.jotter.core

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

    @Test fun lowercaseTranscriptsAreDetected() {
        assertTrue(TextTasks.isUncased("nach einer neuen aufnahme auf android direkt nach oben in der liste springen"))
        assertTrue(TextTasks.isUncased("morgen die reifen wechseln"))
        assertFalse(TextTasks.isUncased("Morgen die Reifen wechseln"))
        assertFalse(TextTasks.isUncased("morgen die reifen wechseln."))
        assertTrue(TextTasks.isUncased("milch"))
        assertFalse(TextTasks.isUncased("Milch"))
        assertFalse(TextTasks.isUncased("1234"))
    }

    @Test fun restorationMayNotChangeWords() {
        assertTrue(TextTasks.isSafeRestoration("morgen die reifen wechseln", "Morgen die Reifen wechseln."))
        assertFalse(TextTasks.isSafeRestoration("morgen die reifen wechseln", "Morgen die Räder wechseln."))
        assertFalse(TextTasks.isSafeRestoration("morgen die reifen wechseln", null))
    }

    @Test fun chatBodyUsesTheFieldsTheModelAccepts() {
        val luna = ApiClient.chatBody("gpt-6-luna", "s", "u", 24)
        assertEquals("24", luna["max_completion_tokens"].toString())
        assertEquals("\"none\"", luna["reasoning_effort"].toString())
        assertFalse(luna.containsKey("max_tokens"))
        val o4 = ApiClient.chatBody("o4-mini", "s", "u", 24)
        assertTrue(o4.containsKey("max_completion_tokens"))
        assertFalse(o4.containsKey("temperature"))
        val qwen = ApiClient.chatBody("qwen/qwen3.8-27b", "s", "u", 24)
        assertEquals("24", qwen["max_tokens"].toString())
        assertTrue(qwen.containsKey("temperature"))
        assertFalse(qwen.containsKey("reasoning_effort"))   // an own server may not know the field
        assertEquals("\"none\"", ApiClient.chatBody("qwen/qwen3.8-27b", "s", "u", 24, ApiProvider.GROQ)["reasoning_effort"].toString())
        val oss = ApiClient.chatBody("openai/gpt-oss-20b", "s", "u", 24, ApiProvider.GROQ)
        assertEquals("\"low\"", oss["reasoning_effort"].toString())
        assertEquals("1024", oss["max_tokens"].toString())
        assertFalse(ApiClient.chatBody("llama-3.3-70b-versatile", "s", "u", 24, ApiProvider.GROQ).containsKey("reasoning_effort"))
    }

    @Test fun modelListIsReadAndSplitByTask() {
        val body = """{"object":"list","data":[{"id":"whisper-large-v3-turbo"},{"id":"qwen/qwen3.8-27b"},{"id":"whisper-large-v3"},
            {"id":"playai-tts"},{"id":"meta-llama/llama-guard-4-12b"},{"id":"qwen/qwen3.8-27b"},{"object":"model"}]}"""
        val ids = ModelCatalog.ids(body)
        assertEquals(6, ids.size)
        assertEquals(listOf("whisper-large-v3", "whisper-large-v3-turbo"), ModelCatalog.pick(ids, ApiProvider.GROQ, transcription = true))
        assertEquals(listOf("qwen/qwen3.8-27b"), ModelCatalog.pick(ids, ApiProvider.GROQ, transcription = false))
        // An own server: its names say nothing reliable, so everything is offered for both tasks.
        assertEquals(5, ModelCatalog.pick(ids, ApiProvider.CUSTOM, transcription = true).size)
    }

    @Test fun anAnswerWithoutAModelListGivesNoModels() {
        assertEquals(emptyList(), ModelCatalog.ids("""{"error":"nope"}"""))
    }

    @Test fun builtInModelsCoverTheDefaults() {
        for (p in ApiProvider.entries - ApiProvider.CUSTOM) {
            if (p.transcribeModel.isNotEmpty()) assertTrue(p.transcribeModel in ModelCatalog.known(p, transcription = true))
            if (p.textModel.isNotEmpty()) assertTrue(p.textModel in ModelCatalog.known(p, transcription = false))
        }
    }
}
