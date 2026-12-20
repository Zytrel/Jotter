package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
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
import okhttp3.RequestBody
import okhttp3.RequestBody.Companion.toRequestBody
import okio.BufferedSink
import okio.source
import java.io.IOException
import java.io.InputStream
import java.util.concurrent.TimeUnit

class DriveException(message: String, val code: Int = 0) : IOException(message)

/**
 * Minimal Google Drive v3 client over OkHttp. [token] returns a current OAuth access token (scope drive.file); no client secret
 * is involved. With drive.file the app only sees files and folders it created itself.
 */
class DriveApi(
    private val token: () -> String,
    private val baseUrl: String = "https://www.googleapis.com",
    private val http: OkHttpClient = OkHttpClient.Builder().callTimeout(10, TimeUnit.MINUTES).readTimeout(2, TimeUnit.MINUTES).build(),
) {
    private val json = Json { ignoreUnknownKeys = true }

    /** The signed-in account's e-mail address. */
    fun accountEmail(): String =
        getJson("$baseUrl/drive/v3/about?fields=user(emailAddress)")["user"]?.jsonObject?.get("emailAddress")?.jsonPrimitive?.contentOrNull.orEmpty()

    /** True when the folder still exists and is not in the trash. */
    fun folderUsable(id: String): Boolean = try {
        val o = getJson("$baseUrl/drive/v3/files/$id?fields=id,trashed")
        o["trashed"]?.jsonPrimitive?.contentOrNull != "true"
    } catch (e: DriveException) {
        if (e.code == 404) false else throw e
    }

    /** Finds the app's folder in My Drive by name or creates it. */
    fun findOrCreateFolder(name: String): String {
        val q = "name = '${name.replace("\\", "\\\\").replace("'", "\\'")}' and mimeType = '$FOLDER_MIME' and 'root' in parents and trashed = false"
        val url = "$baseUrl/drive/v3/files".toHttpUrl().newBuilder().addQueryParameter("q", q).addQueryParameter("fields", "files(id)").addQueryParameter("orderBy", "createdTime").build()
        val found = getJson(url.toString())["files"]?.jsonArray?.firstOrNull()?.jsonObject?.get("id")?.jsonPrimitive?.contentOrNull
        if (found != null) return found
        val meta = buildJsonObject { put("name", name); put("mimeType", FOLDER_MIME) }
        return sendJson(Request.Builder().url("$baseUrl/drive/v3/files?fields=id").post(meta.toString().toRequestBody(JSON_MEDIA)))
    }

    /** Uploads a new file into [folderId]; returns its Drive id. */
    fun create(folderId: String, name: String, mime: String, content: () -> InputStream): String {
        val meta = buildJsonObject { put("name", name); put("parents", kotlinx.serialization.json.buildJsonArray { add(kotlinx.serialization.json.JsonPrimitive(folderId)) }) }
        val body = MultipartBody.Builder().setType("multipart/related".toMediaType())
            .addPart(meta.toString().toRequestBody(JSON_MEDIA))
            .addPart(streaming(mime, content))
            .build()
        return sendJson(Request.Builder().url("$baseUrl/upload/drive/v3/files?uploadType=multipart&fields=id").post(body))
    }

    /** Replaces the content of an uploaded file. */
    fun updateContent(id: String, mime: String, content: () -> InputStream) {
        sendJson(Request.Builder().url("$baseUrl/upload/drive/v3/files/$id?uploadType=media&fields=id").patch(streaming(mime, content)))
    }

    /** Moves a file to the Drive trash (recoverable for 30 days). A file that is already gone counts as done. */
    fun trash(id: String) {
        try {
            sendJson(Request.Builder().url("$baseUrl/drive/v3/files/$id?fields=id").patch(buildJsonObject { put("trashed", true) }.toString().toRequestBody(JSON_MEDIA)))
        } catch (e: DriveException) {
            if (e.code != 404) throw e
        }
    }

    private fun streaming(mime: String, content: () -> InputStream) = object : RequestBody() {
        override fun contentType() = mime.toMediaType()
        override fun writeTo(sink: BufferedSink) { content().use { sink.writeAll(it.source()) } }
    }

    private fun getJson(url: String): JsonObject = parse(execute(Request.Builder().url(url).get()))

    /** Runs the request and returns the "id" of the answer. */
    private fun sendJson(b: Request.Builder): String = parse(execute(b))["id"]?.jsonPrimitive?.contentOrNull ?: throw DriveException("Drive answered without an id")

    private fun parse(text: String): JsonObject = json.parseToJsonElement(text).jsonObject

    private fun execute(b: Request.Builder): String {
        val req = b.header("Authorization", "Bearer " + token()).build()
        http.newCall(req).execute().use { r ->
            val text = r.body?.string().orEmpty()
            if (!r.isSuccessful) throw DriveException(errorText(r.code, text), r.code)
            return text
        }
    }

    private fun errorText(code: Int, body: String): String {
        val msg = runCatching { parse(body)["error"]?.jsonObject?.get("message")?.jsonPrimitive?.contentOrNull }.getOrNull()
        return "Google Drive error $code" + (msg?.let { ": $it" } ?: "")
    }

    companion object {
        const val FOLDER_MIME = "application/vnd.google-apps.folder"
        const val FOLDER_NAME = "Jotter"
        const val SCOPE = "https://www.googleapis.com/auth/drive.file"
        private val JSON_MEDIA = "application/json; charset=utf-8".toMediaType()
    }
}
