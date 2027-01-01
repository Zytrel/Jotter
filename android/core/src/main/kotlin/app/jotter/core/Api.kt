package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.add
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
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
import java.io.InterruptedIOException
import java.util.Base64
import java.util.concurrent.TimeUnit

/**
 * The online services, in the order the settings show them (free tier first, the own server last; same order as the desktop app).
 * An empty model means that a service cannot do the task, or that it picks the model itself (AssemblyAI).
 */
enum class ApiProvider(
    val id: String, val displayName: String, val defaultUrl: String, val transcribeModel: String, val textModel: String,
    val transcribes: Boolean = true, val texts: Boolean = true,
) {
    // OpenAI retires whisper-1 (2027-02-26) and gpt-4o-mini (2027-01-14); Groq no longer offers llama-3.1-8b-instant to new keys.
    GROQ("groq", "Groq", "https://api.groq.com/openai/v1", "whisper-large-v3-turbo", "qwen/qwen3.8-27b"),
    GEMINI("gemini", "Google Gemini", "https://generativelanguage.googleapis.com/v1beta", "gemini-3.5-flash-lite", "gemini-3.5-flash-lite"),
    OPENAI("openai", "OpenAI", "https://api.openai.com/v1", "gpt-transcribe", "gpt-6-luna"),
    ANTHROPIC("anthropic", "Anthropic", "https://api.anthropic.com", "", "claude-haiku-5-5", transcribes = false),
    ASSEMBLYAI("assemblyai", "AssemblyAI", "https://api.assemblyai.com/v2", "", "", texts = false),
    DEEPGRAM("deepgram", "Deepgram", "https://api.deepgram.com/v1", "nova-3", "", texts = false),
    CUSTOM("custom", "OpenAI-compatible (custom)", "https://", "whisper-1", "gpt-4o-mini");

    /**
     * The largest recording sent in one upload. Groq and OpenAI take 25 MB, and the rest of the request needs room too; the
     * others take more, but a piece is held in memory. Gemini takes 20 MB for the whole request, with the audio as base64.
     */
    val maxUploadBytes: Long get() = if (this == GEMINI) 14_000_000L else 24_000_000L

    companion object {
        /** An unknown id means Groq, the default; the order above has no say in it. */
        fun fromId(id: String): ApiProvider = entries.firstOrNull { it.id == id } ?: GROQ
    }
}

/** Connection data for one backend. The key lives in memory only while a request runs; it is never logged. */
data class ApiEndpoint(
    val baseUrl: String, val key: String, val transcribeModel: String, val textModel: String,
    val provider: ApiProvider = ApiProvider.CUSTOM,
) {
    /** A speech model change alone does not invalidate a pending title. */
    fun sameTitleService(other: ApiEndpoint) = provider == other.provider && baseUrl == other.baseUrl &&
        textModel == other.textModel && key == other.key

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

/**
 * Speech-to-text and titles from any [ApiProvider]; the requests are the same as in the desktop app (Jotter.Core Api.cs).
 * Blocking: call from a background dispatcher.
 */
class ApiClient(
    private val endpoint: ApiEndpoint,
    private val http: OkHttpClient = defaultHttp(),
    private val pollMs: Long = 2000,
) {
    /** [audio] is sent as it is (every provider takes m4a/mp3/wav/ogg/flac), up to [ApiProvider.maxUploadBytes]; a longer recording comes in pieces, see [LongAudio]. */
    fun transcribe(audio: ByteArray, fileName: String, mime: String, language: String = "auto"): String = when (endpoint.provider) {
        ApiProvider.GEMINI -> transcribeGemini(audio, mime, language)
        ApiProvider.DEEPGRAM -> transcribeDeepgram(audio, mime, language)
        ApiProvider.ASSEMBLYAI -> transcribeAssemblyAi(audio, language)
        ApiProvider.ANTHROPIC -> throw ApiException("Anthropic does not offer speech-to-text.")
        else -> transcribeOpenAi(audio, fileName, mime, language)
    }

    private fun transcribeOpenAi(audio: ByteArray, fileName: String, mime: String, language: String): String {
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

    /** The audio goes inline to generateContent with the instruction to transcribe it. */
    private fun transcribeGemini(audio: ByteArray, mime: String, language: String): String {
        val hint = if (language == "auto") "" else " The language is most likely '$language'."
        val payload = buildJsonObject {
            put("contents", buildJsonArray {
                add(buildJsonObject {
                    put("role", "user")
                    put("parts", buildJsonArray {
                        add(buildJsonObject { put("text", "Transcribe this audio recording verbatim in its original language. Answer with the transcript text only, without comments.$hint") })
                        add(buildJsonObject {
                            put("inline_data", buildJsonObject {
                                put("mime_type", if (mime == "audio/mp4") "audio/m4a" else mime)   // Gemini's name for the same format
                                put("data", Base64.getEncoder().encodeToString(audio))
                            })
                        })
                    })
                })
            })
        }
        val body = send(request("models/${endpoint.transcribeModel}:generateContent").post(json(payload)), "Gemini API")
        return geminiText(parseObject(body))?.trim() ?: throw ApiException("Gemini returned no text.")
    }

    /** The plain audio as the request body. Every request opts out of the model improvement program (mip_opt_out). */
    private fun transcribeDeepgram(audio: ByteArray, mime: String, language: String): String {
        val url = endpoint.url("listen").newBuilder()
            .addQueryParameter("model", endpoint.transcribeModel)
            .addQueryParameter("smart_format", "true")
            .addQueryParameter("mip_opt_out", "true")
            .apply { if (language == "auto") addQueryParameter("detect_language", "true") else addQueryParameter("language", language) }
            .build()
        val body = send(request("listen").url(url).post(audio.toRequestBody(mime.toMediaType())), "Deepgram API")
        return parseObject(body).obj("results")?.first("channels")?.first("alternatives")?.text("transcript")?.trim()
            ?: throw ApiException("Deepgram returned no transcript.")
    }

    /** Uploads the audio, starts a transcript job and asks for it until it is done. */
    private fun transcribeAssemblyAi(audio: ByteArray, language: String): String {
        val upload = send(request("upload").post(audio.toRequestBody("application/octet-stream".toMediaType())), "AssemblyAI upload")
        val audioUrl = parseObject(upload).text("upload_url") ?: throw ApiException("AssemblyAI returned no upload URL.")
        val job = buildJsonObject {
            put("audio_url", audioUrl)
            if (language == "auto") put("language_detection", true) else put("language_code", language)
            if (endpoint.transcribeModel.isNotEmpty()) put("speech_models", buildJsonArray { add(endpoint.transcribeModel) })
        }
        val id = parseObject(send(request("transcript").post(json(job)), "AssemblyAI")).text("id") ?: throw ApiException("AssemblyAI returned no job id.")
        repeat(MAX_POLLS) {
            val state = parseObject(send(request("transcript/$id").get(), "AssemblyAI"))
            when (state.text("status")) {
                "completed" -> return state.text("text")?.trim().orEmpty()
                "error" -> throw ApiException("AssemblyAI: " + endpoint.safe(state.text("error") ?: "transcription failed"))
            }
            Thread.sleep(pollMs)
        }
        throw InterruptedIOException("AssemblyAI did not finish in time.")   // counts as a timeout
    }

    /**
     * A short title, or null when the model answers nonsense (the caller then uses [HeuristicTitle]). Throws when the service
     * cannot be used or gives no text at all.
     */
    fun title(transcript: String): String? {
        val text = if (transcript.length > 3000) transcript.substring(0, 3000) else transcript
        fun answer() = TextTasks.withoutThinking(ask(TextTasks.TITLE_PROMPT, text, 24, "Title API"))
            ?: throw ApiException("Title API returned no text (model ${endpoint.textModel}).")
        var title = TextTasks.cleanTitle(answer())
        if (title != null && !TextTasks.isUsableTitle(title, transcript)) {
            // One more try (answers vary). Odd again: null, and the caller takes the plain title.
            title = TextTasks.cleanTitle(answer())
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
        val model = endpoint.textModel
        return when (endpoint.provider) {
            ApiProvider.ANTHROPIC -> anthropicText(parseObject(send(request("v1/messages").post(json(anthropicBody(model, system, user, maxTokens))), what)))
            ApiProvider.GEMINI -> geminiText(parseObject(send(request("models/$model:generateContent").post(json(geminiBody(model, system, user, maxTokens))), what)))
            ApiProvider.ASSEMBLYAI, ApiProvider.DEEPGRAM -> throw ApiException("${endpoint.provider.displayName} does not offer text generation.")
            else -> parseObject(send(request("chat/completions").post(json(chatBody(model, system, user, maxTokens, endpoint.provider))), what))
                .first("choices")?.obj("message")?.text("content")
        }
    }

    /**
     * Every model this key may use; fails with code 401 when the provider rejects the key. Only the key is sent. Only for
     * providers with a list ([ModelCatalog.canList]).
     */
    fun modelIds(): List<String> =
        ModelCatalog.ids(send(request(if (endpoint.provider == ApiProvider.ANTHROPIC) "v1/models" else "models").get(), "Model list"))

    private fun request(path: String): Request.Builder {
        val b = Request.Builder().url(endpoint.url(path)).header("User-Agent", USER_AGENT)
        if (endpoint.provider == ApiProvider.ANTHROPIC) b.header("anthropic-version", "2023-06-01")
        if (endpoint.key.isEmpty()) return b
        return when (endpoint.provider) {
            ApiProvider.GEMINI -> b.header("x-goog-api-key", endpoint.key)
            ApiProvider.ANTHROPIC -> b.header("x-api-key", endpoint.key)
            ApiProvider.ASSEMBLYAI -> b.header("Authorization", endpoint.key)
            ApiProvider.DEEPGRAM -> b.header("Authorization", "Token ${endpoint.key}")
            else -> b.header("Authorization", "Bearer ${endpoint.key}")
        }
    }

    private fun json(payload: JsonObject) = payload.toString().toRequestBody("application/json".toMediaType())

    private fun send(req: Request.Builder, what: String): String {
        http.newCall(req.build()).execute().use { resp ->
            val body = resp.body?.string().orEmpty()
            if (!resp.isSuccessful) {
                val hint = if (resp.code == 403) " Hint: 403 usually means the provider or a VPN/proxy in front of it blocks this connection." else ""
                // Gemini answers a wrong key with 400; everywhere else (and for everyone who asks here) that is 401.
                val code = if (resp.code == 400 && endpoint.provider == ApiProvider.GEMINI && body.contains("API_KEY_INVALID")) 401 else resp.code
                throw ApiException("$what returned ${resp.code}: ${endpoint.safe(body)}$hint", code)
            }
            return body
        }
    }

    private fun parseObject(body: String): JsonObject = Json.parseToJsonElement(body).jsonObject

    companion object {
        /**
         * OpenAI's reasoning models (gpt-5, gpt-6, o-series) refuse "max_tokens"; gpt-6 also refuses a temperature unless reasoning is
         * off. Other models keep the classic fields. So far the same rule as the desktop app (ApiTextClient.ChatBody). On Groq, Qwen
         * can be told not to think, and gpt-oss always does: it gets little effort and room for it, or a title would come back empty.
         */
        fun chatBody(model: String, system: String, user: String, maxTokens: Int, provider: ApiProvider = ApiProvider.CUSTOM): JsonObject = buildJsonObject {
            val m = model.lowercase()
            put("model", model)
            when {
                m.startsWith("gpt-6") -> { put("max_completion_tokens", maxTokens); put("reasoning_effort", "none"); put("temperature", 0.2) }
                m.startsWith("gpt-5") || Regex("^o\\d").containsMatchIn(m) -> put("max_completion_tokens", maxTokens)
                provider == ApiProvider.GROQ && m.startsWith("openai/gpt-oss") -> { put("max_tokens", maxTokens + GROQ_THINKING_ROOM); put("reasoning_effort", "low"); put("temperature", 0.2) }
                else -> {
                    put("max_tokens", maxTokens); put("temperature", 0.2)
                    if (provider == ApiProvider.GROQ && m.startsWith("qwen/")) put("reasoning_effort", "none")
                }
            }
            put("messages", buildJsonArray {
                add(buildJsonObject { put("role", "system"); put("content", system) })
                add(buildJsonObject { put("role", "user"); put("content", user) })
            })
        }

        /** Room for the thinking of models that count it against the token limit. Only a limit: a short answer still ends by itself. */
        private const val THINKING_ROOM = 4000
        /** Less on Groq, whose free plan counts the limit of a request against the tokens per minute. */
        private const val GROQ_THINKING_ROOM = 1000
        private val THINKING_CAN_BE_DISABLED = Regex("^claude-(haiku-5.*|(sonnet|opus)-5(-\\d{8})?)$")

        /**
         * Current Anthropic models refuse a temperature and think before they answer unless told not to, which would use up the
         * short limit of a title. How to switch that off depends on the model; those that always think get low effort and room.
         * Same rule as the desktop app (ApiTextClient.AnthropicBody).
         */
        fun anthropicBody(model: String, system: String, user: String, maxTokens: Int): JsonObject = buildJsonObject {
            val m = model.lowercase()
            val off = when {
                THINKING_CAN_BE_DISABLED.matches(m) -> "disabled"
                m.startsWith("claude-sonnet-5-5") -> "between_tools"
                else -> null
            }
            put("model", model)
            put("max_tokens", if (off != null) maxTokens else maxTokens + THINKING_ROOM)
            put("system", system)
            if (off != null) put("thinking", buildJsonObject { put("type", off) })
            else if (listOf("claude-opus-5", "claude-sonnet-5", "claude-fable-5").any { m.startsWith(it) }) put("output_config", buildJsonObject { put("effort", "low") })
            put("messages", buildJsonArray { add(buildJsonObject { put("role", "user"); put("content", user) }) })
        }

        /**
         * Thinking counts against maxOutputTokens, so there is room for it; the 3.x Flash models think at length by default and
         * get the low level (Flash-Lite thinks the least by default). Same rule as the desktop app (ApiTextClient.GeminiBody).
         */
        fun geminiBody(model: String, system: String, user: String, maxTokens: Int): JsonObject = buildJsonObject {
            fun text(t: String) = buildJsonArray { add(buildJsonObject { put("text", t) }) }
            put("systemInstruction", buildJsonObject { put("parts", text(system)) })
            put("contents", buildJsonArray { add(buildJsonObject { put("role", "user"); put("parts", text(user)) }) })
            put("generationConfig", buildJsonObject {
                put("maxOutputTokens", maxTokens + THINKING_ROOM)
                if (model.startsWith("gemini-3", ignoreCase = true) && !model.contains("lite", ignoreCase = true)) put("thinkingConfig", buildJsonObject { put("thinkingLevel", "low") })
            })
        }

        /** All text parts of a Gemini answer without the thoughts; null when there is none. */
        private fun geminiText(root: JsonObject): String? =
            root.first("candidates")?.obj("content")?.list("parts").orEmpty()
                .filter { it.text("thought") != "true" }.mapNotNull { it.text("text") }.takeIf { it.isNotEmpty() }?.joinToString("")

        /** The text blocks of an Anthropic answer; blocks with the model's thinking can come before them. */
        private fun anthropicText(root: JsonObject): String? =
            root.list("content").filter { it.text("type") == "text" }.mapNotNull { it.text("text") }.takeIf { it.isNotEmpty() }?.joinToString("")

        private fun JsonObject.obj(name: String): JsonObject? = this[name] as? JsonObject
        private fun JsonObject.list(name: String): List<JsonObject> = (this[name] as? JsonArray).orEmpty().filterIsInstance<JsonObject>()
        private fun JsonObject.first(name: String): JsonObject? = list(name).firstOrNull()
        private fun JsonObject.text(name: String): String? = (this[name] as? JsonPrimitive)?.contentOrNull

        /** About 10 minutes at the default interval. */
        private const val MAX_POLLS = 300

        const val USER_AGENT = "Jotter/1.0 (+https://github.com/Zytrel/Jotter)"
        fun defaultHttp(): OkHttpClient = OkHttpClient.Builder()
            .connectTimeout(30, TimeUnit.SECONDS)
            .writeTimeout(5, TimeUnit.MINUTES)
            .readTimeout(5, TimeUnit.MINUTES)
            .build()
    }
}
