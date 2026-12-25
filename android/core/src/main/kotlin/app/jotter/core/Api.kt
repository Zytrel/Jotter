package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.IOException
import java.util.concurrent.TimeUnit

/** Providers that speak the OpenAI HTTP API (the mobile prototype supports these; the desktop app has more). */
enum class ApiProvider(val id: String, val displayName: String, val defaultUrl: String, val transcribeModel: String, val textModel: String) {
    // OpenAI retires whisper-1 (2027-02-26) and gpt-4o-mini (2027-01-14); Groq no longer offers llama-3.1-8b-instant to new keys.
    OPENAI("openai", "OpenAI", "https://api.openai.com/v1", "gpt-transcribe", "gpt-6-luna"),
    GROQ("groq", "Groq", "https://api.groq.com/openai/v1", "whisper-large-v3-turbo", "qwen/qwen3.8-27b"),
    CUSTOM("custom", "OpenAI-compatible (custom)", "https://", "whisper-1", "gpt-4o-mini");

    companion object {
        fun fromId(id: String): ApiProvider = entries.firstOrNull { it.id == id } ?: GROQ
    }
}

/** Connection data for one backend. The key lives in memory only while a request runs; it is never logged. */
data class ApiEndpoint(val baseUrl: String, val key: String, val transcribeModel: String, val textModel: String) {
    fun url(path: String): okhttp3.HttpUrl {
        val u = baseUrl.trim().toHttpUrl()
        require(u.isHttps) { "The API endpoint must use https." }
        if (u.encodedPath.contains("/" + path.trimEnd('/'))) return u
        return u.newBuilder().encodedPath(u.encodedPath.trimEnd('/') + "/" + path.trimStart('/')).build()
    }

    fun safe(body: String): String {
        var b = body
        if (key.isNotEmpty()) b = b.replace(key, "***")
        return if (b.length > 300) b.substring(0, 300) else b
    }
}

class ApiException(message: String, val code: Int = 0) : IOException(message)

/** Speech-to-text and titles over an OpenAI-compatible API. Blocking: call from a background dispatcher. */
class OpenAiCompatClient(
    private val endpoint: ApiEndpoint,
    private val http: OkHttpClient = defaultHttp(),
) {
    /** [audio] is sent as it is (m4a/mp3/wav/ogg/flac are accepted by OpenAI and Groq, up to 25 MB; a longer recording comes in pieces, see [LongAudio]). */
    fun transcribe(audio: ByteArray, fileName: String, mime: String, language: String = "auto"): String {
        val form = MultipartBody.Builder().setType(MultipartBody.FORM)
            .addFormDataPart("file", fileName, audio.toRequestBody(mime.toMediaType()))
            .addFormDataPart("model", endpoint.transcribeModel)
        // gpt-transcribe has its own language field and answers JSON by default: send neither (same as the desktop app).
        val ownLanguage = endpoint.transcribeModel.startsWith("gpt-transcribe", ignoreCase = true)
        if (!ownLanguage) form.addFormDataPart("response_format", "json")
        if (language != "auto" && !ownLanguage) form.addFormDataPart("language", language)
        // Style hint: Whisper continues the style of this text, which avoids all-lowercase output without punctuation.
        TextTasks.stylePrompt(language)?.let { form.addFormDataPart("prompt", it) }
        val body = send(request("audio/transcriptions").post(form.build()), "Transcription API")
        return parseObject(body)["text"]?.jsonPrimitive?.contentOrNull?.trim()
            ?: throw ApiException("Transcription API returned no text.")
    }

    /** A short title, or null when the model fails or answers nonsense (the caller then uses [HeuristicTitle]). */
    fun title(transcript: String): String? {
        val text = if (transcript.length > 3000) transcript.substring(0, 3000) else transcript
        var title = TextTasks.cleanTitle(ask(TextTasks.TITLE_PROMPT, text, 24, "Title API"))
        if (title != null && !TextTasks.isUsableTitle(title, transcript)) {
            // One more try (answers vary). Odd again: null, and the caller takes the plain title.
            title = TextTasks.cleanTitle(ask(TextTasks.TITLE_PROMPT, text, 24, "Title API"))
            if (title != null && !TextTasks.isUsableTitle(title, transcript)) title = null
        }
        return title?.let { TextTasks.fixCase(it, transcript) }
    }

    /**
     * Capitals and punctuation for a transcript that came back all lowercase; no word can change. A piece the model
     * fails on or rewrites stays as it was.
     */
    fun restore(transcript: String): String {
        if (!TextTasks.isUncased(transcript)) return transcript
        return TextTasks.chunk(transcript).joinToString(" ") { part ->
            val answer = runCatching { ask(TextTasks.RESTORE_PROMPT, part, part.length / 2 + 200, "Correction API") }.getOrNull()?.trim()
            if (TextTasks.isSafeRestoration(part, answer)) answer!! else part
        }
    }

    private fun ask(system: String, user: String, maxTokens: Int, what: String): String? {
        val payload = chatBody(endpoint.textModel, system, user, maxTokens)
        val body = send(request("chat/completions").post(payload.toString().toRequestBody("application/json".toMediaType())), what)
        return parseObject(body)["choices"]?.jsonArray?.firstOrNull()?.jsonObject
            ?.get("message")?.jsonObject?.get("content")?.jsonPrimitive?.contentOrNull
    }

    /** Every model this key may use; fails with code 401 when the provider rejects the key. Only the key is sent. */
    fun modelIds(): List<String> = ModelCatalog.ids(send(request("models").get(), "Model list"))

    private fun request(path: String): Request.Builder {
        val b = Request.Builder().url(endpoint.url(path)).header("User-Agent", USER_AGENT)
        if (endpoint.key.isNotEmpty()) b.header("Authorization", "Bearer ${endpoint.key}")
        return b
    }

    private fun send(req: Request.Builder, what: String): String {
        http.newCall(req.build()).execute().use { resp ->
            val body = resp.body?.string().orEmpty()
            if (!resp.isSuccessful) {
                val hint = if (resp.code == 403) " Hint: 403 usually means the provider or a VPN/proxy in front of it blocks this connection." else ""
                throw ApiException("$what returned ${resp.code}: ${endpoint.safe(body)}$hint", resp.code)
            }
            return body
        }
    }

    private fun parseObject(body: String): JsonObject = Json.parseToJsonElement(body).jsonObject

    companion object {
        /**
         * OpenAI's reasoning models (gpt-5, gpt-6, o-series) refuse "max_tokens"; gpt-6 also refuses a temperature unless reasoning is
         * off. Same rule as the desktop app (ApiTextClient.ChatBody); other models keep the classic fields.
         */
        fun chatBody(model: String, system: String, user: String, maxTokens: Int): JsonObject = buildJsonObject {
            val m = model.lowercase()
            put("model", model)
            when {
                m.startsWith("gpt-6") -> { put("max_completion_tokens", maxTokens); put("reasoning_effort", "none"); put("temperature", 0.2) }
                m.startsWith("gpt-5") || Regex("^o\\d").containsMatchIn(m) -> put("max_completion_tokens", maxTokens)
                else -> { put("max_tokens", maxTokens); put("temperature", 0.2) }
            }
            put("messages", buildJsonArray {
                add(buildJsonObject { put("role", "system"); put("content", system) })
                add(buildJsonObject { put("role", "user"); put("content", user) })
            })
        }

        const val USER_AGENT = "Jotter/1.0 (+https://github.com/Zytrel/Jotter)"
        fun defaultHttp(): OkHttpClient = OkHttpClient.Builder()
            .connectTimeout(30, TimeUnit.SECONDS)
            .writeTimeout(5, TimeUnit.MINUTES)
            .readTimeout(5, TimeUnit.MINUTES)
            .build()
    }
}
