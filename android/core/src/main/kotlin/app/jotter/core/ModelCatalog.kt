package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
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
        ApiProvider.GEMINI -> listOf("gemini-3.5-flash-lite", "gemini-3.8-flash")
        ApiProvider.DEEPGRAM -> if (transcription) listOf("nova-3", "nova-2") else emptyList()
        ApiProvider.ASSEMBLYAI -> if (transcription) listOf("assemblyai-stt-3-7", "universal-2") else emptyList()
        ApiProvider.ANTHROPIC -> if (transcription) emptyList() else listOf("claude-haiku-5-5", "claude-sonnet-5-5", "claude-opus-5-5")
        ApiProvider.CUSTOM -> emptyList()
    }

    /** Deepgram and AssemblyAI have no model list that fits; their models come from [known] only. */
    fun canList(provider: ApiProvider): Boolean = provider != ApiProvider.DEEPGRAM && provider != ApiProvider.ASSEMBLYAI

    /** The model ids in the answer of a "models" request: OpenAI-compatible and Anthropic ("data"), or Gemini ("models", only those that generate content). */
    fun ids(body: String): List<String> {
        val root = Json.parseToJsonElement(body).jsonObject
        root["models"]?.let { list ->
            return list.jsonArray.mapNotNull { runCatching { geminiId(it.jsonObject) }.getOrNull() }
        }
        return root["data"]?.jsonArray.orEmpty()
            .mapNotNull { runCatching { it.jsonObject["id"]?.jsonPrimitive?.contentOrNull }.getOrNull() }
    }

    private fun geminiId(model: JsonObject): String? {
        val generates = model["supportedGenerationMethods"]?.jsonArray.orEmpty().any { it.jsonPrimitive.contentOrNull == "generateContent" }
        return if (generates) model["name"]?.jsonPrimitive?.contentOrNull?.removePrefix("models/") else null
    }

    /** Those of [ids] that can do the task, sorted, each once. */
    fun pick(ids: List<String>, provider: ApiProvider, transcription: Boolean): List<String> =
        ids.filter { fits(provider, it, transcription) }.distinct().sorted()

    fun fits(provider: ApiProvider, id: String, transcription: Boolean): Boolean {
        val m = id.lowercase()
        return when {
            provider == ApiProvider.CUSTOM -> true   // the names on an own server say nothing reliable
            provider == ApiProvider.GEMINI -> m.startsWith("gemini") && listOf("image", "tts", "embed", "live").none { it in m }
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
