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
import java.io.OutputStream
import java.time.Instant
import java.util.concurrent.TimeUnit

class DriveException(message: String, val code: Int = 0) : IOException(message)

/** A file inside the Drive folder. Times are epoch millis; [md5] is empty when Drive has no checksum for the file. */
data class RemoteFile(
    val id: String, val name: String, val mimeType: String, val size: Long, val md5: String, val created: Long, val modified: Long,
    /** Opened on some device (see [ReadMarks]). */
    val read: Boolean = false,
    val audioMark: String = "",
    val sha256: String = "",
    /** SHA-256 of the untouched original the edited recording was made from (set by the device that keeps that copy); empty when unknown. */
    val audioOrigin: String = "",
    /** The note this file belongs to (see [NoteIds]); empty for a file uploaded before note ids existed. */
    val noteId: String = "",
    /** Drive's id of the current content version; needed to keep it as the original before an edit replaces it. */
    val headRevision: String = "",
    /** The kept Drive version that holds the untouched original (see [DriveApi.ORIGIN_REVISION_PROPERTY]); empty when none was kept. */
    val originRevision: String = "",
    /** The SHA-256 of the original that [originRevision] holds (property jotterOriginSha); empty when not recorded (older version). */
    val originRevisionFor: String = "",
    /** What made this transcript (property [TranscriptSource.PROPERTY]). */
    val source: String = "",
    /** What wrote the title in this transcript's name (property [TranscriptSource.TITLE_PROPERTY]). */
    val titled: String = "",
    /** The star of the note (property [Star.PROPERTY]). */
    val star: String = "",
    /**
     * When this content was last changed on the device that uploaded it (property [EditTime.PROPERTY]); 0 when the uploader did not record it.
     * [modified] is the time of the upload and also moves with every mark set on the file, so it says little about the age of the content.
     */
    val edited: Long = 0,
    /** On the folder of the Google Docs: the shared option (property [TranscriptDocs.FOLDER_PROPERTY]). */
    val docsMark: String = "",
    /** On the folder of the Google Docs: whether they are to go (property [TranscriptDocs.TRASH_PROPERTY]). */
    val docsTrash: String = "",
    /** On a Google Doc made by Jotter: the transcript it was made from (property [TranscriptDocs.DOC_PROPERTY]). */
    val docOf: String = "",
    /** When the note was recorded, as fixed with the first upload (property [RecordedDate.PROPERTY]); as Drive has it, also when this version cannot read it. */
    val recorded: String = "",
) {
    val isFolder get() = mimeType == DriveApi.FOLDER_MIME
    val isGoogleDoc get() = mimeType.startsWith("application/vnd.google-apps.") && !isFolder
}

/**
 * The Drive properties of a recording Jotter edited: [mark] says what was done to exactly this audio (see [AudioFlags.mark]),
 * [origin] is the SHA-256 of the untouched original it was made from (null when unknown). The original itself stays on the
 * device that made the first edit; with its digest that device finds it again when the recording comes back edited further.
 */
data class AudioProps(val mark: String, val origin: String? = null)

/**
 * The Drive property written with every upload: "<edit time, Unix ms>|<size>". The size ties it to that content: an upload by an older
 * version leaves the property behind, and it no longer counts. Same format as the Windows app.
 */
object EditTime {
    const val PROPERTY = "jotterEdited"

    /** The property value for [f] as it goes up; null when the folder gives no time for it. */
    fun value(f: LocalFile): String? = if (f.modified > 0) "${f.modified}|${f.size}" else null

    /** Reads the property; 0 when it is missing, malformed or belongs to other content. Never later than the upload: a device clock that runs ahead cannot claim the future. */
    fun parse(value: String?, size: Long, modified: Long): Long {
        val p = value?.split('|') ?: return 0
        if (p.size != 2) return 0
        val at = p[0].toLongOrNull() ?: return 0
        if (p[1].toLongOrNull() != size || at <= 0) return 0
        return if (modified in 1 until at) modified else at
    }
}

/** What the sync needs from Google Drive; a fake in the tests. */
interface RemoteDrive {
    /** All non-trashed items directly inside the folder. */
    fun list(folderId: String): List<RemoteFile>
    fun download(id: String, sink: OutputStream)
    /** Uploads a new file; [noteId] goes into its [NoteIds.PROPERTY], [edited] (see [EditTime.value]) into [EditTime.PROPERTY], [recorded] into [RecordedDate.PROPERTY]. */
    fun create(folderId: String, name: String, mime: String, audio: AudioProps? = null, noteId: String? = null, edited: String? = null, recorded: String? = null, content: () -> InputStream): RemoteFile
    /** [audio] describes the new content; null leaves the file's audio properties as they are. [edited] as for [create]. */
    fun updateContent(id: String, mime: String, audio: AudioProps? = null, edited: String? = null, content: () -> InputStream): RemoteFile
    /** Gives the file another name (same id, same content), so devices that know it follow the rename instead of getting a second file. */
    fun rename(id: String, name: String): RemoteFile
    /** Moves the file to the Drive trash (recoverable); a file that is already gone counts as done. */
    fun trash(id: String)
    /** Marks the file as read (the note was opened on some device). */
    fun markRead(id: String)

    /** Sets what made a transcript (only this property). */
    fun setSource(id: String, value: String) {}
    /** Sets the star of a note (only this property). */
    fun setStar(id: String, value: String) {}
    /** The star a file has, also one in the Drive trash (which no listing shows); null when it has none or is gone. */
    fun star(id: String): String? = null
    /** One custom property of a file or folder; null when it has none. */
    fun property(id: String, key: String): String? = null
    /** Sets one custom property of a file or folder (only this property). */
    fun setProperty(id: String, key: String, value: String) {}
    /** Sets the note id of an existing file (only this property; content, name and the other properties stay). */
    fun setNoteId(id: String, noteId: String)
    /** Keeps the version [revision] forever (Drive would drop older versions after 30 days) and names it in [DriveApi.ORIGIN_REVISION_PROPERTY]. */
    fun keepOriginal(id: String, revision: String, originSha256: String)
    /** Downloads one stored version of the file. */
    fun downloadRevision(id: String, revision: String, sink: OutputStream)
}

/**
 * Minimal Google Drive v3 client over OkHttp. [token] returns a current OAuth access token (scope drive.file); no client secret
 * is involved. With drive.file the app only sees files and folders it created itself.
 */
class DriveApi(
    private val token: () -> String,
    private val baseUrl: String = "https://www.googleapis.com",
    private val http: OkHttpClient = OkHttpClient.Builder().callTimeout(10, TimeUnit.MINUTES).readTimeout(2, TimeUnit.MINUTES).build(),
) : DocsDrive, DriveChanges {
    private val json = Json { ignoreUnknownKeys = true }

    /**
     * How many requests that change something on Drive this client started (counted at the start: one that failed may have
     * arrived all the same). A sync that wrote nothing leaves the folder as its listing says (see [DriveListingCache]).
     */
    val writes: Int get() = written.get()
    private val written = java.util.concurrent.atomic.AtomicInteger()

    override fun startPageToken(): String =
        getJson("$baseUrl/drive/v3/changes/startPageToken?supportsAllDrives=true")["startPageToken"]?.jsonPrimitive?.contentOrNull?.takeIf { it.isNotEmpty() }
            ?: throw DriveException("Google Drive did not return a marker for its changes.")

    /** One small request: only whether there is a change, not which. More pages or a missing new marker count as "changed". */
    override fun changedSince(pageToken: String): String? {
        val url = "$baseUrl/drive/v3/changes".toHttpUrl().newBuilder()
            .addQueryParameter("pageToken", pageToken)
            .addQueryParameter("pageSize", "1")
            .addQueryParameter("fields", "nextPageToken,newStartPageToken,changes(fileId)")
            .addQueryParameter("includeRemoved", "true")
            .addQueryParameter("supportsAllDrives", "true")
            .addQueryParameter("includeItemsFromAllDrives", "true")
            .build()
        val o = getJson(url.toString())
        val any = (o["changes"] as? kotlinx.serialization.json.JsonArray)?.isNotEmpty() == true
        val more = !o["nextPageToken"]?.jsonPrimitive?.contentOrNull.isNullOrEmpty()
        val next = o["newStartPageToken"]?.jsonPrimitive?.contentOrNull
        return if (any || more || next.isNullOrEmpty()) null else next
    }

    /**
     * For uploads and downloads: no limit for the whole call, because a long recording on a slow line takes longer than any
     * fixed time (it was cut off after ten minutes, and every later sync started it over from the beginning). A line that
     * stops moving still ends the transfer: the limits for a single read and write stay as they are.
     */
    private val transfers: OkHttpClient = http.newBuilder().callTimeout(0, TimeUnit.MILLISECONDS).build()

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

    /** Lists the non-trashed items of the folder (all pages). */
    override fun list(folderId: String): List<RemoteFile> {
        val out = mutableListOf<RemoteFile>()
        var page: String? = null
        do {
            val b = "$baseUrl/drive/v3/files".toHttpUrl().newBuilder()
                .addQueryParameter("q", "'${folderId.replace("'", "\\'")}' in parents and trashed = false")
                .addQueryParameter("fields", "nextPageToken,files($FILE_FIELDS)")
                .addQueryParameter("pageSize", "1000")
            page?.let { b.addQueryParameter("pageToken", it) }
            val o = getJson(b.build().toString())
            o["files"]?.jsonArray?.forEach { out += parseFile(it.jsonObject) }
            page = o["nextPageToken"]?.jsonPrimitive?.contentOrNull
        } while (page != null)
        return out
    }

    /** Streams the content of a file into [sink]. */
    override fun download(id: String, sink: OutputStream) {
        val req = Request.Builder().url("$baseUrl/drive/v3/files/$id?alt=media").header("Authorization", "Bearer " + token()).get().build()
        transfers.newCall(req).execute().use { r ->
            if (!r.isSuccessful) throw DriveException(errorText(r.code, r.body?.string().orEmpty()), r.code)
            val body = r.body ?: throw DriveException("Drive sent no content")
            body.byteStream().copyTo(sink)
        }
    }

    /** Uploads a new file into [folderId]. */
    override fun create(folderId: String, name: String, mime: String, audio: AudioProps?, noteId: String?, edited: String?, recorded: String?, content: () -> InputStream): RemoteFile {
        val meta = buildJsonObject {
            put("name", name)
            put("parents", kotlinx.serialization.json.buildJsonArray { add(kotlinx.serialization.json.JsonPrimitive(folderId)) })
            if (audio != null || noteId != null || edited != null || recorded != null) put("properties", buildJsonObject {
                if (noteId != null) put(NoteIds.PROPERTY, noteId)
                if (audio != null) properties(audio, replacing = false).forEach { (k, v) -> put(k, v) }
                if (edited != null) put(EditTime.PROPERTY, edited)
                if (recorded != null) put(RecordedDate.PROPERTY, recorded)
            })
        }
        val body = MultipartBody.Builder().setType("multipart/related".toMediaType())
            .addPart(meta.toString().toRequestBody(JSON_MEDIA))
            .addPart(streaming(mime, content))
            .build()
        return upload(Request.Builder().url("$baseUrl/upload/drive/v3/files?uploadType=multipart&fields=$FILE_FIELDS").post(body))
    }

    override fun createMarkedFolder(parentId: String, name: String, key: String, value: String): RemoteFile {
        val meta = buildJsonObject {
            put("name", name)
            put("mimeType", FOLDER_MIME)
            put("parents", kotlinx.serialization.json.buildJsonArray { add(kotlinx.serialization.json.JsonPrimitive(parentId)) })
            put("properties", buildJsonObject { put(key, value) })
        }
        return sendFile(Request.Builder().url("$baseUrl/drive/v3/files?fields=$FILE_FIELDS").post(meta.toString().toRequestBody(JSON_MEDIA)))
    }

    /** Sends HTML with the type of a Google Doc: Drive converts it (allowed with drive.file, like any file of the app). */
    override fun writeDoc(docId: String?, folderId: String, name: String, html: String, noteId: String, docOf: String): RemoteFile {
        val meta = buildJsonObject {
            put("name", name)
            put("mimeType", TranscriptDocs.DOC_MIME)
            if (docId == null) put("parents", kotlinx.serialization.json.buildJsonArray { add(kotlinx.serialization.json.JsonPrimitive(folderId)) })
            put("properties", buildJsonObject { put(NoteIds.PROPERTY, noteId); put(TranscriptDocs.DOC_PROPERTY, docOf) })
        }
        val body = MultipartBody.Builder().setType("multipart/related".toMediaType())
            .addPart(meta.toString().toRequestBody(JSON_MEDIA))
            .addPart(html.toRequestBody("text/html; charset=utf-8".toMediaType()))
            .build()
        val url = "$baseUrl/upload/drive/v3/files" + (if (docId == null) "" else "/$docId") + "?uploadType=multipart&fields=$FILE_FIELDS"
        return upload(Request.Builder().url(url).let { if (docId == null) it.post(body) else it.patch(body) })
    }

    /** Replaces the content of an uploaded file. */
    override fun updateContent(id: String, mime: String, audio: AudioProps?, edited: String?, content: () -> InputStream): RemoteFile {
        if (audio == null && edited == null)
            return upload(Request.Builder().url("$baseUrl/upload/drive/v3/files/$id?uploadType=media&fields=$FILE_FIELDS").patch(streaming(mime, content)))
        val meta = buildJsonObject {
            put("properties", buildJsonObject {
                if (audio != null) properties(audio, replacing = true).forEach { (k, v) -> put(k, v) }
                if (edited != null) put(EditTime.PROPERTY, edited)
            })
        }
        val body = MultipartBody.Builder().setType("multipart/related".toMediaType())
            .addPart(meta.toString().toRequestBody(JSON_MEDIA))
            .addPart(streaming(mime, content))
            .build()
        return upload(Request.Builder().url("$baseUrl/upload/drive/v3/files/$id?uploadType=multipart&fields=$FILE_FIELDS").patch(body))
    }

    /** Sets the read mark as a public custom property (appProperties are private to one OAuth client, and the apps use different ones). */
    override fun markRead(id: String) {
        val props = buildJsonObject { put(ReadMarks.KEY, ReadMarks.VALUE) }
        sendJson(Request.Builder().url("$baseUrl/drive/v3/files/$id?fields=id").patch(buildJsonObject { put("properties", props) }.toString().toRequestBody(JSON_MEDIA)))
    }

    override fun setSource(id: String, value: String) {
        val props = buildJsonObject { put(TranscriptSource.PROPERTY, value) }
        sendJson(Request.Builder().url("$baseUrl/drive/v3/files/$id?fields=id").patch(buildJsonObject { put("properties", props) }.toString().toRequestBody(JSON_MEDIA)))
    }

    override fun setStar(id: String, value: String) {
        val props = buildJsonObject { put(Star.PROPERTY, value) }
        sendJson(Request.Builder().url("$baseUrl/drive/v3/files/$id?fields=id").patch(buildJsonObject { put("properties", props) }.toString().toRequestBody(JSON_MEDIA)))
    }

    override fun star(id: String): String? = try {
        getJson("$baseUrl/drive/v3/files/$id?fields=properties")["properties"]?.jsonObject?.get(Star.PROPERTY)?.jsonPrimitive?.contentOrNull
    } catch (e: DriveException) {
        if (e.code == 404) null else throw e
    }

    override fun property(id: String, key: String): String? =
        getJson("$baseUrl/drive/v3/files/$id?fields=properties")["properties"]?.jsonObject?.get(key)?.jsonPrimitive?.contentOrNull

    override fun setProperty(id: String, key: String, value: String) {
        val props = buildJsonObject { put(key, value) }
        sendJson(Request.Builder().url("$baseUrl/drive/v3/files/$id?fields=id").patch(buildJsonObject { put("properties", props) }.toString().toRequestBody(JSON_MEDIA)))
    }

    override fun setNoteId(id: String, noteId: String) {
        val props = buildJsonObject { put(NoteIds.PROPERTY, noteId) }
        sendJson(Request.Builder().url("$baseUrl/drive/v3/files/$id?fields=id").patch(buildJsonObject { put("properties", props) }.toString().toRequestBody(JSON_MEDIA)))
    }

    override fun keepOriginal(id: String, revision: String, originSha256: String) {
        sendJson(Request.Builder().url("$baseUrl/drive/v3/files/$id/revisions/$revision?fields=id").patch(buildJsonObject { put("keepForever", true) }.toString().toRequestBody(JSON_MEDIA)))
        val props = buildJsonObject { put(ORIGIN_REVISION_PROPERTY, revision); put(ORIGIN_SHA_PROPERTY, originSha256.uppercase()) }
        sendJson(Request.Builder().url("$baseUrl/drive/v3/files/$id?fields=id").patch(buildJsonObject { put("properties", props) }.toString().toRequestBody(JSON_MEDIA)))
    }

    override fun downloadRevision(id: String, revision: String, sink: OutputStream) {
        val req = Request.Builder().url("$baseUrl/drive/v3/files/$id/revisions/$revision?alt=media").header("Authorization", "Bearer " + token()).get().build()
        transfers.newCall(req).execute().use { r ->
            if (!r.isSuccessful) throw DriveException(errorText(r.code, r.body?.string().orEmpty()), r.code)
            val body = r.body ?: throw DriveException("Drive sent no content")
            body.byteStream().copyTo(sink)
        }
    }

    override fun rename(id: String, name: String): RemoteFile =
        sendFile(Request.Builder().url("$baseUrl/drive/v3/files/$id?fields=$FILE_FIELDS").patch(buildJsonObject { put("name", name) }.toString().toRequestBody(JSON_MEDIA)))

    /** Moves a file to the Drive trash (recoverable for 30 days). A file that is already gone counts as done. */
    override fun trash(id: String) {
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

    /** With [replacing], an origin that is not known for the new content is removed (null clears a property); a new file has none. */
    private fun properties(audio: AudioProps, replacing: Boolean) = buildJsonObject {
        put("jotterAudio", audio.mark)
        if (audio.origin != null) put(ORIGIN_PROPERTY, audio.origin)
        else if (replacing) put(ORIGIN_PROPERTY, kotlinx.serialization.json.JsonNull)
    }

    private fun getJson(url: String): JsonObject = parse(execute(Request.Builder().url(url).get()))

    /** Runs the request and returns the "id" of the answer. */
    private fun sendJson(b: Request.Builder): String = parse(execute(b))["id"]?.jsonPrimitive?.contentOrNull ?: throw DriveException("Drive answered without an id")

    private fun sendFile(b: Request.Builder): RemoteFile = parseFile(parse(execute(b)))

    /** Like [sendFile] for a request that carries a file's content (see [transfers]). */
    private fun upload(b: Request.Builder): RemoteFile = parseFile(parse(execute(b, transfers)))

    private fun parseFile(o: JsonObject): RemoteFile {
        fun str(k: String) = o[k]?.jsonPrimitive?.contentOrNull.orEmpty()
        fun time(k: String) = runCatching { Instant.parse(str(k)).toEpochMilli() }.getOrDefault(0L)
        val mark = audioMark(o["properties"]?.jsonObject?.get("jotterAudio")?.jsonPrimitive?.contentOrNull, str("sha256Checksum"))
        val origin = o["properties"]?.jsonObject?.get(ORIGIN_PROPERTY)?.jsonPrimitive?.contentOrNull
        return RemoteFile(str("id"), str("name"), str("mimeType"), str("size").toLongOrNull() ?: 0L, str("md5Checksum"), time("createdTime"), time("modifiedTime"),
            read = o["properties"]?.jsonObject?.get(ReadMarks.KEY)?.jsonPrimitive?.contentOrNull == ReadMarks.VALUE,
            audioMark = mark,
            sha256 = str("sha256Checksum"),
            // Only with a valid mark: a content replacement can leave old custom properties behind.
            audioOrigin = origin?.takeIf { mark.isNotEmpty() && DIGEST.matches(it) }?.uppercase().orEmpty(),
            noteId = o["properties"]?.jsonObject?.get(NoteIds.PROPERTY)?.jsonPrimitive?.contentOrNull?.takeIf(NoteIds::valid).orEmpty(),
            headRevision = str("headRevisionId"),
            source = o["properties"]?.jsonObject?.get(TranscriptSource.PROPERTY)?.jsonPrimitive?.contentOrNull.orEmpty(),
            titled = o["properties"]?.jsonObject?.get(TranscriptSource.TITLE_PROPERTY)?.jsonPrimitive?.contentOrNull.orEmpty(),
            originRevision = o["properties"]?.jsonObject?.get(ORIGIN_REVISION_PROPERTY)?.jsonPrimitive?.contentOrNull?.takeIf { REVISION.matches(it) }.orEmpty(),
            docsMark = o["properties"]?.jsonObject?.get(TranscriptDocs.FOLDER_PROPERTY)?.jsonPrimitive?.contentOrNull.orEmpty(),
            docsTrash = o["properties"]?.jsonObject?.get(TranscriptDocs.TRASH_PROPERTY)?.jsonPrimitive?.contentOrNull.orEmpty(),
            docOf = o["properties"]?.jsonObject?.get(TranscriptDocs.DOC_PROPERTY)?.jsonPrimitive?.contentOrNull.orEmpty(),
            star = o["properties"]?.jsonObject?.get(Star.PROPERTY)?.jsonPrimitive?.contentOrNull.orEmpty(),
            recorded = o["properties"]?.jsonObject?.get(RecordedDate.PROPERTY)?.jsonPrimitive?.contentOrNull.orEmpty(),
            edited = EditTime.parse(o["properties"]?.jsonObject?.get(EditTime.PROPERTY)?.jsonPrimitive?.contentOrNull, str("size").toLongOrNull() ?: 0L, time("modifiedTime")),
            originRevisionFor = o["properties"]?.jsonObject?.get(ORIGIN_SHA_PROPERTY)?.jsonPrimitive?.contentOrNull?.takeIf { DIGEST.matches(it) }?.uppercase().orEmpty())
    }

    private fun parse(text: String): JsonObject = json.parseToJsonElement(text).jsonObject

    private fun execute(b: Request.Builder, client: OkHttpClient = http): String {
        val req = b.header("Authorization", "Bearer " + token()).build()
        if (req.method != "GET") written.incrementAndGet()
        client.newCall(req).execute().use { r ->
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
        const val FILE_FIELDS = "id,name,mimeType,size,md5Checksum,sha256Checksum,headRevisionId,createdTime,modifiedTime,properties"
        /** Drive property naming the version (kept forever) with the untouched original of an edited recording, so every device can restore it. */
        const val ORIGIN_REVISION_PROPERTY = "jotterOriginRev"
        /** Drive property with the SHA-256 of the original in [ORIGIN_REVISION_PROPERTY]: a kept version only counts for that original. */
        const val ORIGIN_SHA_PROPERTY = "jotterOriginSha"
        /** Drive's version ids are plain tokens; anything else in the property is ignored (it goes into a URL). */
        private val REVISION = Regex("[A-Za-z0-9_-]{1,100}")

        // A content replacement can leave old custom properties on Drive. Never show stale edits.
        internal fun audioMark(mark: String?, checksum: String): String {
            if (checksum.length != 64 || mark == null || !mark.substringAfter(':', "").equals(checksum, ignoreCase = true)) return ""
            // Letters in a fixed order: N normalized, T trimmed, D de-clicked, R noise removed.
            return mark.substringBefore(':').takeIf { it.isNotEmpty() && Regex("N?T?D?R?").matches(it) }.orEmpty()
        }
        const val ORIGIN_PROPERTY = "jotterOrigin"
        private val DIGEST = Regex("[0-9A-Fa-f]{64}")
        const val SCOPE = "https://www.googleapis.com/auth/drive.file"
        private val JSON_MEDIA = "application/json; charset=utf-8".toMediaType()
    }
}
