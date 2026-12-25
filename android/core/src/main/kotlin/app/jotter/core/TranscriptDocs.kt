package app.jotter.core

import java.io.ByteArrayOutputStream

/**
 * The option "Save transcripts as Google Docs" as the devices share it: a property of the Drive folder that holds the docs, so it
 * comes with the listing of the "Jotter" folder and costs no request of its own. [at] is when the user last changed it (Unix
 * milliseconds, 0 = never on this device); between devices the last change wins. Jotter.Core DocsRule does the same.
 */
data class DocsRule(val on: Boolean, val at: Long) {
    fun encode() = (if (on) "1|" else "0|") + at

    companion object {
        private val FORMAT = Regex("([01])\\|([0-9]+)")

        /** Null for anything this version does not understand; such a value is neither followed nor written over. */
        fun decode(text: String?): DocsRule? {
            val m = FORMAT.matchEntire(text ?: return null) ?: return null
            val at = m.groupValues[2].toLongOrNull()?.takeIf { it > 0 } ?: return null
            return DocsRule(m.groupValues[1] == "1", at)
        }
    }
}

/** What [TranscriptDocs] needs from Google Drive on top of the sync. */
interface DocsDrive : RemoteDrive {
    /** A new folder with one custom property. */
    fun createMarkedFolder(parentId: String, name: String, key: String, value: String): RemoteFile
    /**
     * Makes a Google Doc from the HTML ([docId] null), or replaces name and content of that doc; its address stays.
     * [noteId] goes into [NoteIds.PROPERTY], [docOf] into [TranscriptDocs.DOC_PROPERTY].
     */
    fun writeDoc(docId: String?, folderId: String, name: String, html: String, noteId: String, docOf: String): RemoteFile
}

/**
 * Optional: every transcript also as a Google Doc, in the folder "Transcripts" inside the Drive folder "Jotter". One way only: the
 * doc follows the transcript on Drive, whichever device wrote that, and an edit in the doc is written over by the next change of
 * the transcript. Same rules as the Windows app (TranscriptDocs.cs), so it does not matter which device does it:
 * - One doc per note, found by the note id. It remembers the checksum of the transcript it was made from; only another checksum
 *   writes it again, only another name renames it.
 * - Two devices at the same moment can make two: the older one stays, the other goes to the Drive trash.
 * - The note is gone from Drive: the doc goes to the Drive trash.
 * - Files in the folder that carry no note id are not Jotter's and are never touched. A doc that was moved out of the folder is
 *   the user's own.
 *
 * The docs lie in a sub-folder because the sync lists only the files directly in "Jotter": no version of Jotter takes them for
 * notes. Keep one instance per app run: with the same transcripts as after the last pass it asks Drive nothing.
 */
class TranscriptDocs(private val log: (String) -> Unit = {}, private val now: () -> Long = System::currentTimeMillis) {
    /** The transcripts as they were when every doc was right. */
    private var done: String? = null
    private var pausedUntil = 0L

    private class Wanted(val fileId: String, val noteId: String, val name: String, val md5: String)

    /**
     * Call after the file sync, with its listing. Returns the option as it counts now (maybe taken over from another device).
     * A failure is logged and tried again later; it never makes the sync fail.
     */
    fun sync(api: DocsDrive, folderId: String, listing: List<RemoteFile>, local: DocsRule): DocsRule {
        val folder = folderIn(listing)
        val shared = DocsRule.decode(folder?.docsMark)
        if (folder != null && shared == null) return local   // written by a newer version
        val rule = if (shared != null && shared.at > local.at) shared else local
        if (now() < pausedUntil) return rule
        try {
            if (folder != null && rule.at > shared!!.at) api.setProperty(folder.id, FOLDER_PROPERTY, rule.encode())
            if (rule.on) write(api, folderId, folder, listing, rule)
        } catch (e: Exception) { failed("the docs could not be brought up to date", e) }
        return rule
    }

    private fun failed(what: String, e: Exception) {
        pausedUntil = now() + RETRY_AFTER_MS
        log("Google Docs: $what (${e.message})")
    }

    private fun write(api: DocsDrive, folderId: String, known: RemoteFile?, listing: List<RemoteFile>, rule: DocsRule) {
        val wanted = listing.filter { !it.isFolder && !it.isGoogleDoc && NoteIds.isTranscript(it.name) && it.noteId.isNotEmpty() && it.md5.isNotEmpty() }
            .sortedWith(oldestFirst).distinctBy { it.noteId }
            .map { Wanted(it.id, it.noteId, it.name.substringBeforeLast('.'), it.md5) }.sortedBy { it.name }
        var folder = known
        if (folder == null) {
            if (wanted.isEmpty()) return
            val made = api.createMarkedFolder(folderId, FOLDER_NAME, FOLDER_PROPERTY, rule.encode())
            // Another device may have made one at the same moment: both look again, and the older one counts for both.
            folder = folderIn(api.list(folderId)) ?: made
            if (folder.id != made.id) api.trash(made.id)
        }
        val state = folder.id + "\n" + wanted.joinToString("\n") { "${it.noteId}|${it.md5}|${it.name}" }
        if (state == done) return

        val docs = oneEach(api, folder.id)
        trashOrphans(api, folderId, docs, wanted)

        var writes = 0; var failures = 0; var created = 0
        var complete = true
        for (w in wanted) {
            val doc = docs[w.noteId]
            if (doc != null && doc.docOf == w.md5 && doc.name == w.name) continue
            if (writes == MAX_WRITES) { complete = false; break }
            writes++
            try {
                if (doc != null && doc.docOf == w.md5) { api.rename(doc.id, w.name); continue }
                // The transcript as it is on Drive, not the local file: that one may already be changed again.
                val text = ByteArrayOutputStream().also { api.download(w.fileId, it) }.toByteArray().decodeToString()
                api.writeDoc(doc?.id, folder.id, w.name, html(text), w.noteId, w.md5)
                if (doc == null) created++
            } catch (e: Exception) {
                complete = false
                failed("${w.name} could not be written", e)
                if (++failures == MAX_FAILURES) break
            }
        }
        if (created > 0) oneEach(api, folder.id)   // another device may have made the same ones meanwhile
        if (writes > 0) log("Google Docs: ${writes - failures} brought up to date" + if (complete) "" else ", more to do")
        if (complete) done = state
    }

    /** Jotter's docs in the folder by note id. A second doc of a note goes to the trash; every device keeps the same one, the oldest. */
    private fun oneEach(api: DocsDrive, docsFolderId: String): Map<String, RemoteFile> {
        val docs = LinkedHashMap<String, RemoteFile>()
        for (d in api.list(docsFolderId).filter { it.mimeType == DOC_MIME && it.noteId.isNotEmpty() && it.docOf.isNotEmpty() }.sortedWith(oldestFirst))
            if (docs.putIfAbsent(d.noteId, d) != null) api.trash(d.id)
        return docs
    }

    /**
     * Docs whose note is gone go to the Drive trash. The folder is read again first: the note may have come from another device
     * after this sync read it. A note that only has no transcript right now keeps its doc, and an empty folder looks more like a
     * read problem than like "everything was deleted" (the rule of the sync).
     */
    private fun trashOrphans(api: DocsDrive, folderId: String, docs: Map<String, RemoteFile>, wanted: List<Wanted>) {
        val known = wanted.mapTo(HashSet()) { it.noteId }
        val orphans = docs.values.filter { it.noteId !in known }
        if (orphans.isEmpty()) return
        val there = api.list(folderId).filter { !it.isFolder && !it.isGoogleDoc && DriveSyncRules.isSupported(it.name) }
        if (there.isEmpty()) return
        val notes = there.mapTo(HashSet()) { it.noteId }
        for (d in orphans) if (d.noteId !in notes) api.trash(d.id)
    }

    companion object {
        const val FOLDER_NAME = "Transcripts"
        /** On the folder of the docs: marks it (the user may rename it) and holds the [DocsRule]. */
        const val FOLDER_PROPERTY = "jotterDocs"
        /** On a doc: the MD5 checksum of the transcript file it was made from. */
        const val DOC_PROPERTY = "jotterDocOf"
        const val DOC_MIME = "application/vnd.google-apps.document"
        /** The most docs one sync writes: with many old transcripts the rest follows with the next syncs, and new recordings need not wait. */
        const val MAX_WRITES = 25
        /** After a failure Drive is left alone for this long, so that a doc that cannot be written does not cause traffic with every sync. */
        const val RETRY_AFTER_MS = 10 * 60_000L
        private const val MAX_FAILURES = 3

        private val oldestFirst = compareBy<RemoteFile>({ it.created }, { it.id })

        /** The folder of the docs; the oldest when there are several. */
        private fun folderIn(listing: List<RemoteFile>) = listing.filter { it.isFolder && it.docsMark.isNotEmpty() }.minWithOrNull(oldestFirst)

        /**
         * The transcript as HTML for Drive's conversion: one paragraph per line. Everything outside ASCII is written as a character
         * reference, so that no guess about the encoding can spoil an umlaut.
         */
        fun html(text: String): String = buildString {
            append("<html><body style=\"font-family:Arial;font-size:11pt\">")
            for (line in text.trimStart('\uFEFF').replace("\r\n", "\n").replace('\r', '\n').trimEnd('\n').split('\n')) {
                append("<p>")
                if (line.isBlank()) append("<br>")
                else line.codePoints().forEach { c ->
                    when {
                        c == '&'.code -> append("&amp;")
                        c == '<'.code -> append("&lt;")
                        c == '>'.code -> append("&gt;")
                        c < 128 -> append(c.toChar())
                        else -> append("&#").append(c).append(';')
                    }
                }
                append("</p>")
            }
            append("</body></html>")
        }
    }
}
