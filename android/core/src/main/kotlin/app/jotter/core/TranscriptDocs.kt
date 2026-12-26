package app.jotter.core

import java.io.ByteArrayOutputStream

/**
 * The option "Save transcripts as Google Docs" as the devices share it: a property of the Drive folder that holds the docs, so it
 * comes with the listing of the "Jotter" folder and costs no request of its own. [at] is when the user last changed it (Unix
 * milliseconds, 0 = never on this device); between devices the last change wins. Jotter.Core DocsRule does the same.
 * [trash]: switched off here with the wish that the docs go to the Drive trash (see [TranscriptDocs.TRASH_PROPERTY]). Never read from Drive.
 */
data class DocsRule(val on: Boolean, val at: Long, val trash: Boolean = false) {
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
 * - Switched off, the docs stay, unless the user asked to delete them. That wish is kept on Drive until it is done, so that any
 *   device can finish it, and only until then: a doc the user takes back out of the trash stays. The folder goes too when
 *   nothing else is in it; the option then stands on the "Jotter" folder, where a device that still has it on looks before it
 *   makes a new one.
 * - Files in the folder that carry no note id are not Jotter's and are never touched. A doc that was moved out of the folder is
 *   the user's own.
 *
 * The docs lie in a sub-folder because the sync lists only the files directly in "Jotter": no version of Jotter takes them for
 * notes. Keep one instance per app run: with the same transcripts as after the last pass it asks Drive nothing.
 */
class TranscriptDocs(private val log: (String) -> Unit = {}, private val now: () -> Long = System::currentTimeMillis) {
    /** The transcripts as they were when every doc was right. */
    private var done: Snapshot? = null
    private data class Snapshot(val folderId: String, val at: Long, val wanted: List<Wanted>, val notes: Set<String>)
    private var pausedUntil = 0L
    /** The "off" that is known to stand on the "Jotter" folder (see [noteOff]). */
    private var noted: String? = null

    private data class Wanted(val fileId: String, val noteId: String, val name: String, val md5: String)

    /**
     * Call after the file sync, with its listing. Returns the option as it counts now (maybe taken over from another device).
     * A failure is logged and tried again later; it never makes the sync fail.
     */
    fun sync(api: DocsDrive, folderId: String, listing: List<RemoteFile>, local: DocsRule): DocsRule {
        val folder = folderIn(listing)
        val shared = DocsRule.decode(folder?.docsMark)
        if (folder != null && shared == null) return local   // written by a newer version
        var rule = if (shared != null && shared.at > local.at) shared else local
        if (now() < pausedUntil) return rule
        try {
            if (folder != null && rule.at > shared!!.at) {
                // The wish first: with the option alone on Drive, a failure in between would leave the docs for good.
                val trash = !rule.on && rule.trash
                if (trash) api.setProperty(folder.id, TRASH_PROPERTY, trashMark(rule, true))
                api.setProperty(folder.id, FOLDER_PROPERTY, rule.encode())
                if (trash) trashAll(api, folderId, folder.id, rule)
            } else if (folder != null && !rule.on && folder.docsTrash == trashMark(rule, true)) {
                // Begun here or on another device. The option may have been switched on again after this sync read the folder.
                val latest = folderIn(api.list(folderId))
                if (latest?.id == folder.id && latest.docsMark == folder.docsMark && latest.docsTrash == folder.docsTrash) trashAll(api, folderId, folder.id, rule)
            }
            if (rule.on) {
                val wanted = wantedIn(listing)
                if (folder == null) {
                    if (wanted.isEmpty()) return rule
                    // No folder: never made, or another device deleted it with the docs. Only this case costs the extra request.
                    val text = api.property(folderId, FOLDER_PROPERTY)
                    if (text != null) {
                        val last = DocsRule.decode(text) ?: return local   // written by a newer version
                        if (last.at > rule.at) rule = last
                        if (!rule.on) { noted = "$folderId|${rule.at}"; return rule }
                    }
                }
                rule = write(api, folderId, folder, wanted, notesIn(listing), rule)
            } else if (folder == null) noteOff(api, folderId, rule)
        } catch (e: Exception) { failed("the docs could not be brought up to date", e) }
        return rule
    }

    /**
     * Switched off, and there is no folder of the docs that says so: the user may have deleted it by hand. Then the option goes on
     * the "Jotter" folder. Otherwise a device that was away since before would make folder and docs again with its old "on", and
     * where the option was never touched that would count. Asked once per app run.
     */
    private fun noteOff(api: DocsDrive, folderId: String, rule: DocsRule) {
        val key = "$folderId|${rule.at}"
        if (rule.at == 0L || noted == key) return
        val text = api.property(folderId, FOLDER_PROPERTY)
        val there = DocsRule.decode(text)
        if (text == null || there != null && there.at < rule.at) api.setProperty(folderId, FOLDER_PROPERTY, rule.encode())
        noted = key
    }

    /**
     * Every doc of Jotter in the folder goes to the Drive trash, and then the folder, if nothing else is in it. What does not work
     * stays to do, for this or another device. Drive shows an app only its own files (drive.file): one the user put there by hand
     * is not seen and goes along with the folder, which the question before it says; the trash gives both back.
     */
    private fun trashAll(api: DocsDrive, folderId: String, docsFolderId: String, rule: DocsRule) {
        val gone = HashSet<String>(); var failures = 0
        for (d in api.list(docsFolderId).filter(::isOurs)) {
            try { api.trash(d.id); gone += d.id } catch (e: Exception) {
                failed("${d.name} could not be moved to the Drive trash", e)
                if (++failures == MAX_FAILURES) break
            }
        }
        log("Google Docs: switched off, ${gone.size} moved to the Drive trash" + if (failures == 0) "" else ", more to do")
        if (failures > 0) return
        val rest = api.list(docsFolderId).filter { it.id !in gone }
        if (rest.any(::isOurs)) return   // another device wrote one meanwhile: the next sync takes it
        if (rest.isNotEmpty()) { api.setProperty(docsFolderId, TRASH_PROPERTY, trashMark(rule, false)); return }
        // The option first: a device that still has it on finds it there, instead of making folder and docs again.
        api.setProperty(folderId, FOLDER_PROPERTY, rule.encode())
        noted = "$folderId|${rule.at}"
        api.trash(docsFolderId)
        log("Google Docs: the empty folder went to the Drive trash too")
    }

    private fun failed(what: String, e: Exception) {
        pausedUntil = now() + RETRY_AFTER_MS
        log("Google Docs: $what (${e.message})")
    }

    // A recording can keep its document alive even after the transcript is gone.
    private fun notesIn(listing: List<RemoteFile>) = listing.asSequence()
        .filter { !it.isFolder && !it.isGoogleDoc && DriveSyncRules.isSupported(it.name) }.mapTo(HashSet()) { it.noteId }

    /** The transcripts in the listing that get a doc, one per note. */
    private fun wantedIn(listing: List<RemoteFile>): List<Wanted> =
        listing.filter { !it.isFolder && !it.isGoogleDoc && NoteIds.isTranscript(it.name) && it.noteId.isNotEmpty() && it.md5.isNotEmpty() }
            .sortedWith(oldestFirst).distinctBy { it.noteId }
            .map { Wanted(it.id, it.noteId, it.name.substringBeforeLast('.'), it.md5) }.sortedBy { it.name }

    /**
     * Returns the option as it counts now. The listing of this sync can be minutes old, and another device may be deleting the docs
     * right now: Drive is asked for the option itself before every write (also when the folder is in the trash already).
     */
    private fun write(api: DocsDrive, folderId: String, known: RemoteFile?, wanted: List<Wanted>, notes: Set<String>, rule: DocsRule): DocsRule {
        var folder = known
        if (folder == null) {
            val made = api.createMarkedFolder(folderId, FOLDER_NAME, FOLDER_PROPERTY, rule.encode())
            // Another device may have made one at the same moment: both look again, and the older one counts for both.
            folder = folderIn(api.list(folderId)) ?: made
            if (folder.id != made.id) api.trash(made.id)
        }
        val state = Snapshot(folder.id, rule.at, wanted, notes)
        if (state == done) return rule
        done = null // A partial write also invalidates the previous successful snapshot.

        var writes = 0; var failures = 0
        val created = mutableListOf<String>()
        var complete = true
        var current: DocsRule? = rule
        fun stillOn(): Boolean {
            current = DocsRule.decode(api.property(folder.id, FOLDER_PROPERTY))
            return current?.on == true
        }
        // A device may have switched off mirroring and chosen to keep the docs since the listing was read.
        fun trashIfOn(id: String) {
            if (current?.on == true && stillOn()) api.trash(id)
        }
        val docs = oneEach(api, folder.id, ::trashIfOn)
        if (current?.on == true) trashOrphans(api, folderId, docs, wanted, ::trashIfOn)
        for (w in wanted) {
            if (current?.on != true) break
            val doc = docs[w.noteId]
            if (doc != null && doc.docOf == w.md5 && doc.name == w.name) continue
            if (writes == MAX_WRITES) { complete = false; break }
            if (!stillOn()) break
            writes++
            try {
                if (doc != null && doc.docOf == w.md5) { api.rename(doc.id, w.name); continue }
                // The transcript as it is on Drive, not the local file: that one may already be changed again.
                val text = ByteArrayOutputStream().also { api.download(w.fileId, it) }.toByteArray().decodeToString()
                val written = api.writeDoc(doc?.id, folder.id, w.name, html(text), w.noteId, w.md5)
                if (doc == null) created += written.id
            } catch (e: Exception) {
                complete = false
                failed("${w.name} could not be written", e)
                if (++failures == MAX_FAILURES) break
            }
        }
        if (current?.on == true && created.isNotEmpty()) stillOn()   // switched off during the last write
        val latest = current
        if (latest == null || !latest.on) {
            // Where the other device deletes the docs, the ones made here a moment ago go as well.
            if (latest != null && created.isNotEmpty()) {
                val mark = api.property(folder.id, TRASH_PROPERTY)
                if (mark == trashMark(latest, true) || mark == trashMark(latest, false)) for (id in created) api.trash(id)
            }
            log("Google Docs: switched off on another device meanwhile, stopped")
            return if (latest != null && latest.at > rule.at) latest else rule
        }
        if (created.isNotEmpty()) oneEach(api, folder.id, ::trashIfOn)   // another device may have made the same ones meanwhile
        if (current?.on != true) return current?.takeIf { it.at > rule.at } ?: rule
        if (writes > 0) log("Google Docs: ${writes - failures} brought up to date" + if (complete) "" else ", more to do")
        if (complete) done = state
        return rule
    }

    /** Jotter's docs in the folder by note id. A second doc of a note goes to the trash; every device keeps the same one, the oldest. */
    private fun oneEach(api: DocsDrive, docsFolderId: String, trash: (String) -> Unit): Map<String, RemoteFile> {
        val docs = LinkedHashMap<String, RemoteFile>()
        for (d in api.list(docsFolderId).filter(::isOurs).sortedWith(oldestFirst))
            if (docs.putIfAbsent(d.noteId, d) != null) trash(d.id)
        return docs
    }

    /**
     * Docs whose note is gone go to the Drive trash. The folder is read again first: the note may have come from another device
     * after this sync read it. A note that only has no transcript right now keeps its doc, and an empty folder looks more like a
     * read problem than like "everything was deleted" (the rule of the sync).
     */
    private fun trashOrphans(api: DocsDrive, folderId: String, docs: Map<String, RemoteFile>, wanted: List<Wanted>, trash: (String) -> Unit) {
        val known = wanted.mapTo(HashSet()) { it.noteId }
        val orphans = docs.values.filter { it.noteId !in known }
        if (orphans.isEmpty()) return
        val notes = notesIn(api.list(folderId))
        if (notes.isEmpty()) return
        for (d in orphans) if (d.noteId !in notes) trash(d.id)
    }

    companion object {
        const val FOLDER_NAME = "Transcripts"
        /** On the folder of the docs: marks it (the user may rename it) and holds the [DocsRule]. On the "Jotter" folder: the rule that sent the folder of the docs to the trash. */
        const val FOLDER_PROPERTY = "jotterDocs"
        /** On the folder of the docs: the time of the [DocsRule] that switched the option off and wants the docs gone, then "|1" (to do) or "|0" (done). */
        const val TRASH_PROPERTY = "jotterDocsTrash"
        /** On a doc: the MD5 checksum of the transcript file it was made from. */
        const val DOC_PROPERTY = "jotterDocOf"
        const val DOC_MIME = "application/vnd.google-apps.document"
        /** The most docs one sync writes: with many old transcripts the rest follows with the next syncs, and new recordings need not wait. */
        const val MAX_WRITES = 25
        /** After a failure Drive is left alone for this long, so that a doc that cannot be written does not cause traffic with every sync. */
        const val RETRY_AFTER_MS = 10 * 60_000L
        private const val MAX_FAILURES = 3

        private val oldestFirst = compareBy<RemoteFile>({ it.created }, { it.id })

        private fun trashMark(rule: DocsRule, toDo: Boolean) = "${rule.at}|" + if (toDo) "1" else "0"

        private fun isOurs(f: RemoteFile) = f.mimeType == DOC_MIME && f.noteId.isNotEmpty() && f.docOf.isNotEmpty()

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
