package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

/**
 * The models offered in the settings: a built-in snapshot (December 2026) and what a provider's model list says a key can
 * use. Port of Jotter.Core ModelCatalog, for the providers of the mobile app.
 */
object ModelCatalog {
    fun known(provider: ApiProvider, transcription: Boolean): List<String> = when (provider) {
        ApiProvider.OPENAI ->
            if (transcription) listOf("gpt-transcribe", "whisper-1") else listOf("gpt-6-luna", "gpt-4o-mini", "gpt-4.1-mini")
        ApiProvider.GROQ ->
            if (transcription) listOf("whisper-large-v3-turbo", "whisper-large-v3")
            else listOf("qwen/qwen3.8-27b", "openai/gpt-oss-20b", "openai/gpt-oss-120b")
        ApiProvider.CUSTOM -> emptyList()
    }

    /** The model ids in the answer of an OpenAI-compatible "models" request. */
    fun ids(body: String): List<String> =
        Json.parseToJsonElement(body).jsonObject["data"]?.jsonArray.orEmpty()
            .mapNotNull { runCatching { it.jsonObject["id"]?.jsonPrimitive?.contentOrNull }.getOrNull() }

    /** Those of [ids] that can do the task, sorted, each once. */
    fun pick(ids: List<String>, provider: ApiProvider, transcription: Boolean): List<String> =
        ids.filter { fits(provider, it, transcription) }.distinct().sorted()

    fun fits(provider: ApiProvider, id: String, transcription: Boolean): Boolean {
        val m = id.lowercase()
        return when {
            provider == ApiProvider.CUSTOM -> true   // the names on an own server say nothing reliable
            transcription -> (m.contains("whisper") || m.contains("transcribe")) && listOf("diarize", "live", "realtime").none { it in m }
            else -> isChatModel(id)
        }
    }

    private val notChat = listOf(
        "whisper", "tts", "orpheus", "embed", "guard", "moderation", "safeguard", "compound", "dall-e", "image", "audio",
        "realtime", "transcribe", "playai", "vision-preview", "search",
    )

    fun isChatModel(id: String): Boolean = id.lowercase().let { m -> notChat.none { it in m } }
}
