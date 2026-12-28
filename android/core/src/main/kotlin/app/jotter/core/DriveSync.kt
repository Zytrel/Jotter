package app.jotter.core

import java.io.InputStream
import java.io.OutputStream
import java.security.MessageDigest
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId
import java.util.concurrent.CancellationException

/** A file in the local audio folder: size and modified time are how local changes are noticed. */
data class LocalFile(val name: String, val size: Long, val modified: Long)

/**
 * What the last sync knew about one Drive file (kept per Drive id): its local name, what Drive had, and what the local file
 * looked like right after. [remoteSize] -1 means "Drive's state unknown" (state migrated from the one-way version).
 */
data class SyncEntry(
    val name: String,
    val md5: String = "",
    val remoteSize: Long = -1,
    val remoteModified: Long = 0,
    val localSize: Long = -1,
    val localModified: Long = -1,
    val audioMark: String = "",
    val audioOrigin: String = "",
    /** SHA-256 of the Drive content the two audio fields are about ("" = Drive gave none). */
    val sha256: String = "",
    /** The note the Drive file belongs to (see [NoteIds]); "" until Drive gave one. */
    val noteId: String = "",
    /** The Drive version with the original that was already fetched (or found here) for this file, so it is fetched only once. */
    val originFetched: String = "",
    /**
     * The SHA-256 of the original being put on Drive ahead of the edited recording; set until the edit is up, so an interrupted
     * upload is resumed (the original on Drive is no newer version that wins over the edit here).
     */
    val uploadingOriginal: String = "",
    /** The recording date fixed on Drive (see [RecordedDate]), as Drive has it; "" until it has one. */
    val recorded: String = "",
) {
    val remoteUnknown get() = remoteSize < 0

    fun localChanged(f: LocalFile) = f.size != localSize || f.modified != localModified

    fun remoteChanged(r: RemoteFile) =
        if (md5.isNotEmpty() && r.md5.isNotEmpty()) md5 != r.md5 else r.size != remoteSize || r.modified != remoteModified

    fun withRemote(r: RemoteFile) = copy(name = r.name, md5 = r.md5, remoteSize = r.size, remoteModified = r.modified, audioMark = r.audioMark, audioOrigin = r.audioOrigin, sha256 = r.sha256, noteId = r.noteId.ifEmpty { noteId }, recorded = r.recorded.ifEmpty { recorded })
    fun withLocal(f: LocalFile) = copy(localSize = f.size, localModified = f.modified)
}

/** The audio folder as the sync sees it. On Android this is the Storage Access Framework folder; a fake in the tests. */
interface LocalFolder {
    fun list(): List<LocalFile>
    fun stat(name: String): LocalFile?
    /** Bypass cached folder listings when checking a destination just before replacement. */
    fun freshStat(name: String): LocalFile? = stat(name)
    fun open(name: String): InputStream
    /** Creates or replaces the file; [writer] fills it. An existing file must stay intact when [writer] fails. Returns the new stamp. */
    fun write(name: String, mime: String, writer: (OutputStream) -> Unit): LocalFile
    /** Returns the renamed file, or null when the provider refused or the target name is taken. */
    fun rename(from: String, to: String): LocalFile?
    /** Takes the file away: into "Recently deleted" when that is on, otherwise for good. Throw on failure so sync can retry. */
    fun remove(name: String)

    /** Like [remove], for a file whose recording is still here under another name: nobody deleted the recording. */
    fun removeDuplicate(name: String) = remove(name)
    /** Keeps the local version before a newer one replaces it. Throw on failure so the download stops. */
    fun keepReplaced(name: String)
    /** The Drive properties of a recording this app edited (see [AudioProps]), or null. */
    fun audioMark(name: String): AudioProps? = null
    /** Originals are kept here (backups on): only then is an original kept on Drive or fetched from there. */
    val keepsOriginals: Boolean get() = false
    /** The untouched original of the edited recording [name], when it is on this device. */
    fun originalOf(name: String): (() -> InputStream)? = null
    /** True when the untouched original with this SHA-256 is on this device. */
    fun hasOriginal(origin: String): Boolean = true
    /** Stores what [writer] gives as the untouched original of [name] (for Restore), when its SHA-256 is [origin]; false when it is not. */
    fun adoptOriginal(name: String, origin: String, writer: (OutputStream) -> Unit): Boolean = false
}

data class DriveSyncReport(
    val downloaded: Int = 0, val uploaded: Int = 0, val renamed: Int = 0, val removedLocally: Int = 0, val trashedOnDrive: Int = 0,
    /** Notes opened on another device lost their dot, or a star changed there (the list has to be drawn again). */
    val dotsCleared: Boolean = false,
    /** Transcripts renamed (here and on Drive) to the name of their recording, found by the note id. */
    val paired: Int = 0,
    /** Untouched originals of recordings edited elsewhere, fetched from Drive into the Backup folder (Restore works here then). */
    val originals: Int = 0,
) {
    /** A recording, its name or its transcript changed here or was removed: what a watch that kept the recording shows. */
    val notesChanged get() = downloaded + renamed + paired + removedLocally > 0

    /** The audio folder's content changed (the note list has to be read again). */
    val localChanged get() = downloaded + renamed + removedLocally + paired + originals > 0 || dotsCleared
}

/**
 * Two-way mirror between the Drive folder and the audio folder, with the same rules as the Windows app: new or changed Drive
 * files are downloaded, Drive renames are applied locally, files that were trashed on Drive are removed locally (when they were
 * not changed here), local new/changed files are uploaded, local removals go to the Drive trash. Nothing is deleted for good on
 * Drive. [state] (Drive id to entry) is changed in place and [save] checkpoints progress so an interrupted run resumes.
 * [problems] holds the notes the last run had to leave as they are, each with the reason (see [problemOf]). It starts empty once a
 * run has the Drive listing, so a problem lasts until a sync gets the note through; without a connection nothing changes.
 */
class DriveSync(
    private val remote: RemoteDrive,
    private val local: LocalFolder,
    private val folderId: String,
    private val state: MutableMap<String, SyncEntry>,
    private val save: () -> Unit,
    private val log: (String) -> Unit = {},
    private val problems: MutableMap<String, String> = mutableMapOf(),
    private val stars: StarStore? = null,
    /** The clock and the time zone of this device; other ones in the tests. */
    private val now: () -> Long = System::currentTimeMillis,
    private val zone: ZoneId = ZoneId.systemDefault(),
    /**
     * Another audio folder was chosen since the last sync that went through (see [SyncFolders]). What [state] knows of it can be old or
     * about another folder, so a file that is not there is no removal: it comes down again instead of going to the Drive trash.
     */
    private val folderChanged: Boolean = false,
) {
    private fun here(millis: Long): LocalDateTime = LocalDateTime.ofInstant(Instant.ofEpochMilli(millis), zone)

    private fun starred(file: String) = stars?.isStarred(file.substringBeforeLast('.')) == true

    /**
     * A starred note whose Drive file is gone stays here (and goes up again) unless the star was removed on the device that
     * deleted it: that one sets the property before it moves the file to the Drive trash.
     */
    private fun starProtects(id: String, file: String): Boolean {
        if (!starred(file)) return false
        val store = stars!!
        val name = file.substringBeforeLast('.')
        val there = try { Star.decode(remote.star(id)) } catch (e: java.io.IOException) {
            log("Drive: cannot ask for the star of $file (${e.message})"); null
        }
        if (there == null || Star.decide(store.get(name), there) != Star.Step.Adopt) return true
        store.put(name, there)
        return there.on
    }

    private fun problem(localName: String, reason: String) { problems[noteOf(localName)] = reason }

    /** Steps since the state was last saved (see [saveSoon]). */
    private var unsaved = 0

    /** Saves now: for steps that must be on disk before the next one (renames, an original going up ahead of its edit). */
    private fun saveNow() { unsaved = 0; save() }

    /**
     * Saves after a step whose loss a later sync repairs by itself (a download or upload it would link again by its content, a
     * removal it would see again): written with the next save, at the latest after [SAVE_EVERY] such steps and at the end of the run
     * (also when it fails). The whole state is written each time, so saving after every file made a first sync of thousands of
     * files quadratic, and an unchanged sync wrote it once per file.
     */
    private fun saveSoon() { if (++unsaved >= SAVE_EVERY) saveNow() }

    /** Stores [entry] and saves soon, only when something changed. */
    private fun update(id: String, entry: SyncEntry) {
        if (state[id] == entry) return
        state[id] = entry; saveSoon()
    }

    private var renamedOnDrive = false
    private fun renameOnDrive(id: String, name: String): RemoteFile {
        renamedOnDrive = true
        return remote.rename(id, name)
    }

    fun run(): DriveSyncReport = runWithListing().first

    /**
     * Reuse the listing for the following read-mark pass if this run left Drive names and membership intact.
     * [known] is the folder's listing when the caller knows that it is current (see [DriveListingCache]); else Drive is asked.
     */
    fun runWithListing(known: List<RemoteFile>? = null): Pair<DriveSyncReport, List<RemoteFile>?> {
        unsaved = 0
        renamedOnDrive = false
        val listing = known ?: remote.list(folderId)
        problems.clear()
        try {
            val report = sync(listing)
            return report to listing.takeUnless { renamedOnDrive || report.uploaded + report.trashedOnDrive > 0 }
        } finally { if (unsaved > 0) saveNow() }
    }

    private fun sync(listing: List<RemoteFile>): DriveSyncReport {
        var down = 0; var up = 0; var renamed = 0; var removed = 0; var trashed = 0; var paired = 0; var originals = 0

        var driveListing = listing.filter { !it.isFolder && !it.isGoogleDoc && safeName(it.name) && DriveSyncRules.isSupported(it.name) }

        // Note ids: every Drive file gets the id of its note (files from before ids existed are paired by today's names, nothing is
        // renamed), and a copy becomes a note of its own. From here on, a recording and its transcript are paired by this id. Done
        // on the whole listing, before files of the same name are sorted out below, so that those are told apart too.
        val settled = NoteIds.settle(driveListing.map { NoteIds.Item(it.id, it.name, it.created, it.noteId) })
        val nameOf = if (settled.isEmpty()) emptyMap() else driveListing.associate { it.id to it.name }
        for ((fileId, note) in settled) {
            remote.setNoteId(fileId, note)
            log("Drive: ${nameOf[fileId]} belongs to note $note")
        }
        if (settled.isNotEmpty()) driveListing = driveListing.map { f -> settled[f.id]?.let { f.copy(noteId = it) } ?: f }
        // Avoid listing the local folder for collision resolution when Drive names are already unique.
        var remoteNames = driveListing.mapTo(hashSetOf()) { it.name.lowercase() }
        val remoteFiles = if (remoteNames.size == driveListing.size) driveListing.toMutableList() else {
            settleDuplicates(driveListing).toMutableList().also { files ->
                remoteNames = files.mapTo(hashSetOf()) { it.name.lowercase() }
            }
        }
        val remoteIndex = remoteFiles.indices.associateBy { remoteFiles[it].id }
        var learned = false
        for (r in remoteFiles) {
            val e = state[r.id] ?: continue
            val current = e.copy(noteId = r.noteId.ifEmpty { e.noteId }, recorded = r.recorded.ifEmpty { e.recorded })
            if (current != e) { state[r.id] = current; learned = true }
        }
        if (learned) saveSoon()

        // Drive files that could not be settled in this run (such as a rename), and the local files that belong to them: neither is
        // uploaded nor trashed until a later run settles it. Without this, a missing old name looked like a deletion here, and the
        // newer version on Drive went to the trash.
        val held = mutableSetOf<String>()
        val heldNames = mutableSetOf<String>()

        // 1. Files that are gone from Drive. Unchanged here: remove locally. Changed here (or the Drive listing is empty, which
        //    looks like a read problem more than "everything was deleted"): only drop the link, the file is uploaded again below.
        //    A name that is still on Drive (another file, e.g. uploaded again) is no deletion either: it is weighed in the pull below.
        //    A recording that has to wait keeps its transcript, so the note stays whole until both can go (recordings come first).
        for ((id, e) in state.toList().sortedBy { (_, e) -> NoteIds.isTranscript(e.name) }) {
            if (id in remoteIndex) continue
            if (e.name.lowercase() in heldNames) { held += id; continue }
            try {
                val f = local.stat(e.name)
                // Reading a recording can take time, so the stamp is checked again afterwards.
                if (f != null && remoteFiles.isNotEmpty() && e.name.lowercase() !in remoteNames &&
                    !e.localChanged(f) && !editedUnderSameStamp(e) && local.freshStat(e.name) == f && !starProtects(id, e.name)) {
                    local.remove(e.name)
                    removed++
                    log("Drive: ${e.name} was removed on Drive; removed here")
                } else log("Drive: ${e.name} is gone from Drive; keeping the local copy")
            } catch (ex: Exception) {
                if (ex is CancellationException) throw ex
                // Dropping the link here would upload the file again as a new recording below.
                held += id
                problem(e.name, FILE_PROBLEM)
                if (!NoteIds.isTranscript(e.name)) heldNames += NoteIds.transcriptName(e.name).lowercase()
                log("Drive: could not check or remove ${e.name} here, waiting for the next sync (${ex.message})")
                continue
            }
            state.remove(id); saveSoon()
        }

        fun download(r: RemoteFile, before: LocalFile?, synced: SyncEntry? = null) {
            val saved = try {
                local.write(r.name, DriveSyncRules.mimeOf(r.name)) { sink ->
                    remote.download(r.id, sink)
                    // The writer can still abort without touching the destination.
                    if (local.freshStat(r.name) != before) throw DestinationChanged()
                    // The local version is kept only now, so that an edit during the transfer is in the copy even when size and time
                    // stayed the same. Reading and copying a recording can take time, so the stamp is checked again afterwards.
                    if (before != null) {
                        if (!keptReplaced(r, held, heldNames, synced)) throw CopyFailed()
                        if (local.freshStat(r.name) != before) throw DestinationChanged()
                    }
                }
            } catch (_: CopyFailed) {
                return   // keptReplaced already held the file for retry
            } catch (_: DestinationChanged) {
                held += r.id
                heldNames += r.name.lowercase()
                log("Drive: ${r.name} changed locally during download, waiting for the next sync")
                return
            }
            state[r.id] = SyncEntry(r.name).withRemote(r).withLocal(saved)
            down++
            saveSoon()
            log("Drive: downloaded ${r.name}")
        }

        // 2. Renames made here. A recording that got its title here (the new name has the same date, time and counter as the old
        //    one, one file on each side) is renamed on Drive instead of being uploaded as a new file with the old one trashed: a
        //    device that still holds the old name follows the rename and does not bring it back as a second note. Done before the
        //    pull, so a change made on Drive meanwhile lands in the renamed file. Only the name is taken over: what the sync knew
        //    about the content on both sides stays, so a change on either side is still seen below.
        fun keyOf(n: String) = NoteNaming.recordingKey(n.substringBeforeLast('.'))?.let { it + n.substringAfterLast('.', "").lowercase() }
        val listed = local.list().filter { DriveSyncRules.isSupported(it.name) && safeName(it.name) }
        val known = state.values.map { it.name.lowercase() }.toMutableSet()
        val fresh = listed.filter { it.name.lowercase() !in known }.groupBy { keyOf(it.name) }.filterKeys { it != null }
        val vanished = state.entries.filter { it.key in remoteIndex && local.stat(it.value.name) == null }.groupBy { keyOf(it.value.name) }.filterKeys { it != null }
        // A transcript renamed here along with its recording is one of these renames itself: it is renamed on Drive below (and then
        // takes the recording's name by the note id), not moved along as a new transcript, which uploaded it again and trashed the old one.
        for ((key, names) in fresh) if (names.size == 1 && vanished[key]?.size == 1) known += names[0].name.lowercase()
        for ((key, names) in fresh) {
            val old = vanished[key]?.singleOrNull() ?: continue
            val now = names.singleOrNull() ?: continue
            val (id, e) = old.toPair()
            val index = remoteIndex.getValue(id)
            val r = remoteFiles[index]
            if (r.name != e.name) {
                // Renamed on Drive as well: the Drive name wins here too, so both devices end up with one note of one name.
                if (r.name == now.name) {
                    // Both gave it the same title: only the link moves; a change on either side is weighed below.
                    state[id] = e.copy(name = r.name); saveNow()
                    log("Drive: ${r.name} got the same title on Drive")
                    continue
                }
                val moved = if (local.stat(r.name) == null) moveHere(now.name, r.name, known) else null
                if (moved == null) {
                    held += id; heldNames += now.name.lowercase()
                    problem(now.name, if (local.stat(r.name) == null) FILE_PROBLEM else NAME_PROBLEM)
                    // The state still has the old name. The new local title may already have a transcript.
                    if (!NoteIds.isTranscript(now.name)) heldNames += NoteIds.transcriptName(now.name).lowercase()
                    log("Drive: ${now.name} could not take the Drive name ${r.name}; left as it is until it can")
                    continue
                }
                state[id] = e.copy(name = r.name); renamed++; saveNow()
                log("Drive: ${now.name} was renamed on Drive as well; it keeps the Drive name ${r.name}")
                continue
            }
            val moved = renameOnDrive(id, now.name)
            remoteFiles[index] = r.copy(name = moved.name)
            state[id] = e.copy(name = now.name); saveNow()
            log("Drive: renamed ${e.name} to ${now.name}")
        }

        // Another audio folder: what is missing in it was not deleted. Without its link the pull below brings the file. After the
        // renames above, so that a file that got its title here is still known as the same one.
        if (folderChanged) for ((id, e) in state.toList()) {
            if (id in held || local.stat(e.name) != null) continue
            state.remove(id); saveSoon()
            log("Drive: ${e.name} is not in the newly chosen folder; it comes from Drive again")
        }

        // Names of the synced files here (kept up to date below), so an untracked Drive file is checked against them in one step.
        val syncedNames = state.values.map { it.name.lowercase() }.toMutableSet()

        // A watch can send a recording again after it got a title. Only compare files from the same minute,
        // and only read the audio if a titled candidate exists. Keep counters out of the key (e.g. "(2)").
        fun minuteOf(n: String) = NoteNaming.recordingKey(n.substringBeforeLast('.'))?.substringBeforeLast(' ')
        fun titled(n: String) = NoteNaming.isAlreadyNamed(n.substringBeforeLast('.'))
        val byMinute by lazy(LazyThreadSafetyMode.NONE) {
            remoteFiles.asSequence().filter { !NoteIds.isTranscript(it.name) && titled(it.name) }.groupBy { minuteOf(it.name) }
        }
        fun redelivery(name: String, digest: () -> String): RemoteFile? {
            if (NoteIds.isTranscript(name) || titled(name)) return null
            val candidates = byMinute[minuteOf(name) ?: return null] ?: return null
            val sha = digest()
            if (sha.isEmpty()) return null
            fun same(other: String) = sha.equals(other, ignoreCase = true)
            return candidates.firstOrNull {
                it.id !in held &&
                    (same(it.sha256) || same(it.audioOrigin) && it.originRevision.isNotEmpty() && (it.originRevisionFor.isEmpty() || same(it.originRevisionFor))) &&
                    stillHere(it, sha)
            }
        }
        val localTexts by lazy(LazyThreadSafetyMode.NONE) {
            listed.asSequence().filter { NoteIds.isTranscript(it.name) }.mapTo(hashSetOf()) { it.name.lowercase() }
        }

        // 3. Pull recordings before transcripts. Within each group, renames go first to free their old names, and files known here
        //    come before new ones, so that a second copy is compared with the titled recording as it is on Drive now.
        val recordings = remoteFiles.filterNot { NoteIds.isTranscript(it.name) }.associateBy { it.noteId }
        val pullOrder = compareBy<RemoteFile> { NoteIds.isTranscript(it.name) }
            .thenByDescending { f -> state[f.id]?.let { it.name != f.name } == true }
            .thenByDescending { it.id in state }
        for (r in remoteFiles.sortedWith(pullOrder)) {
            // Downloading the text now would occupy the name followTranscript needs on retry.
            if (NoteIds.isTranscript(r.name) && recordings[r.noteId]?.id in held) {
                held += r.id
                heldNames += r.name.lowercase()
                continue
            }
            val e = state[r.id]
            if (e == null) {
                val own = local.stat(r.name)
                if (own == null) {
                    val first = redelivery(r.name) { r.sha256 }?.takeIf { it.created <= r.created }
                    if (first != null && NoteIds.transcriptName(r.name).lowercase() !in localTexts && remoteFiles.none { NoteIds.isTranscript(it.name) && it.noteId == r.noteId } &&
                        !starred(r.name) && Star.decode(r.star)?.on != true) {
                        // Another device put it up again. It is already here under its title, so the second copy does not become a note.
                        remote.trash(r.id); trashed++
                        log("Drive: ${r.name} is ${first.name} a second time; moved to the Drive trash")
                    } else download(r, null)
                    continue
                }
                if (r.name.lowercase() in syncedNames) {
                    // The local file of that name belongs to another Drive file (its rename is held): never pair it with this one.
                    held += r.id
                    log("Drive: ${r.name} is the name of another synced file here; left for the next sync")
                    continue
                }
                val same = try { sameContent(own, r) } catch (ex: Exception) {
                    if (ex is CancellationException) throw ex
                    // No link yet. Also hold the local name so the push cannot create a duplicate.
                    held += r.id
                    heldNames += r.name.lowercase()
                    problem(r.name, FILE_PROBLEM)
                    log("Drive: cannot compare ${r.name} here, waiting for the next sync (${ex.message})")
                    continue
                }
                when {
                    same -> update(r.id, SyncEntry(r.name).withRemote(r).withLocal(own))
                    r.modified > own.modified -> download(r, own)
                    else -> update(r.id, SyncEntry(r.name).withRemote(r))   // the local file is newer: linked as changed, so it replaces the Drive content below
                }
                continue
            }
            if (r.id in held) continue
            var entry = e
            if (entry.name != r.name) {
                val old = local.stat(entry.name)
                if (old != null) {
                    val moved = if (local.stat(r.name) == null) moveHere(entry.name, r.name, known) else null
                    if (moved == null) {
                        held += r.id
                        problem(entry.name, if (local.stat(r.name) == null) FILE_PROBLEM else NAME_PROBLEM)
                        log("Drive: could not rename ${entry.name} to ${r.name}")
                        continue
                    }
                    // A change made here before the rename stays a change: the old stamp is kept, so it is uploaded or weighed
                    // against a change on Drive below instead of being taken for synced.
                    entry = if (entry.localChanged(old)) entry.copy(name = r.name) else entry.copy(name = r.name).withLocal(moved)
                    syncedNames += r.name.lowercase()
                    renamed++
                    state[r.id] = entry; saveNow()   // remembered before the content is touched: a failed download must not make the
                                                   // renamed file look new here and the Drive file look deleted
                    log("Drive: renamed ${e.name} to ${r.name}")
                } else {
                    // Gone here under the old name while Drive renamed it: only a removal with no change on Drive since goes to
                    // the Drive trash (step 5). A change made there wins over the removal and is downloaded again.
                    if (!entry.remoteUnknown && entry.remoteChanged(r)) {
                        if (local.stat(r.name) == null) download(r, null) else { held += r.id; heldNames += r.name.lowercase() }
                    }
                    continue
                }
            }
            val file = local.stat(entry.name)
            if (entry.uploadingOriginal.isNotEmpty() && r.sha256.equals(entry.uploadingOriginal, ignoreCase = true) && entry.remoteChanged(r)) {
                // The original this device put up ahead of an edit that did not follow (the upload was cut short): no new version
                // from elsewhere. The edit here is still marked as changed and goes up below.
                state[r.id] = entry.withRemote(r); saveNow()
                log("Drive: resuming the upload of the edited ${r.name}")
                continue
            }
            if (entry.remoteUnknown) {
                entry = entry.withRemote(r)   // first run after the one-way version: assume both sides are the same file
            } else if (entry.remoteChanged(r)) {
                val sameStamp = file != null && !entry.localChanged(file)
                if (file != null && !sameStamp) {
                    // Changed on both sides: the later edit wins, not the later upload. Drive counts with the time its content was changed on
                    // the uploading device when that is recorded, so a device that was offline longer does not win with the older text, and a
                    // mark set on Drive afterwards does not make old content look new. A local winner stays marked as changed and is uploaded below.
                    // (Only for linked files: the time of an unlinked local file may be the time of its download.)
                    if ((if (r.edited > 0) r.edited else r.modified) <= file.modified) { log("Drive: ${r.name} changed on both sides; the local version is newer"); update(r.id, entry); continue }
                }
                download(r, file, if (sameStamp) entry else null)
                continue
            } else entry = entry.withRemote(r)   // e.g. only renamed on Drive
            update(r.id, entry)   // an unchanged file saves nothing
        }

        // Hold the local transcript as well, including on the first sync when there is no state entry yet.
        for (audio in recordings.values) if (audio.id in held) {
            heldNames += NoteIds.transcriptName(state[audio.id]?.name ?: audio.name).lowercase()
        }

        paired = pairTranscripts(remoteFiles, held)
        originals = fetchOriginals(remoteFiles, held)

        // 4. Push: new local files, then local changes.
        val localFiles = local.list().filter { DriveSyncRules.isSupported(it.name) && safeName(it.name) }
        val tracked = state.values.map { it.name.lowercase() }.toSet()
        // A new local file belongs to the note of the synced file of the same name (its recording first, else its transcript).
        val noteOfName = mutableMapOf<String, String>()
        val ofRecording = mutableSetOf<String>()
        fun known(fileName: String, noteId: String) {
            if (noteId.isEmpty()) return
            val key = fileName.substringBeforeLast('.').lowercase()
            if (!NoteIds.isTranscript(fileName)) { if (ofRecording.add(key)) noteOfName[key] = noteId } else noteOfName.putIfAbsent(key, noteId)
        }
        for (v in state.values) known(v.name, v.noteId)
        // A local rename is uploaded as a new Drive file. Transfer the old mark
        // only if the removed file and its replacement have identical content.
        val localNames = localFiles.map { it.name.lowercase() }.toSet()
        val removedEdits = remoteFiles.filter { it.audioMark.isNotEmpty() && it.name.lowercase() !in localNames }.groupBy { it.size }
        // A file renamed here in a way that is no new title (another date in the name) goes up as a new one, and the old one to the
        // trash: it is still the same recording, so the date fixed for it goes along. Told by size, time and type.
        fun typeOf(name: String) = name.substringAfterLast('.', "").lowercase()
        val renamedAway = state.entries.filter { (id, e) -> e.recorded.isNotEmpty() && id in remoteIndex && e.name.lowercase() !in localNames }
            .groupBy({ (_, e) -> Triple(e.localSize, e.localModified, typeOf(e.name)) }) { it.value.recorded }
        val withAudio = localFiles.filterNot { NoteIds.isTranscript(it.name) }.mapTo(hashSetOf()) { it.name.substringBeforeLast('.').lowercase() }
        fun dateFor(f: LocalFile): String? = renamedAway[Triple(f.size, f.modified, typeOf(f.name))]?.singleOrNull()
            // A transcript only holds the date when there is no recording.
            ?: if (NoteIds.isTranscript(f.name) && f.name.substringBeforeLast('.').lowercase() in withAudio) null else RecordedDate.toFix(f.name, f.modified.takeIf { it > 0 }?.let(::here), here(now()))
        var waiting = false   // a new local file could not go up yet
        for (f in localFiles.sortedBy { it.name }) {
            if (f.name.lowercase() in tracked || f.name.lowercase() in heldNames) continue
            if (!readable(f.name)) { waiting = true; continue }
            val sha by lazy(LazyThreadSafetyMode.NONE) { hashOf(f.name, "SHA-256") }
            if (NoteIds.transcriptName(f.name).lowercase() !in localNames && !starred(f.name)) {
                val same = redelivery(f.name) { sha }
                if (same != null && local.freshStat(f.name) != f) { waiting = true; continue }
                if (same != null && local.stat(NoteIds.transcriptName(f.name)) == null) {
                    // Handed over again by a watch or phone after it got its title: what is here already holds it.
                    try {
                        local.removeDuplicate(f.name); removed++
                        log("Drive: ${f.name} is ${same.name} a second time; removed here")
                    } catch (e: Exception) {
                        if (e is CancellationException) throw e
                        waiting = true
                        problem(f.name, FILE_PROBLEM)
                        log("Drive: could not remove ${f.name} here, waiting for the next sync (${e.message})")
                    }
                    continue
                }
            }
            val property = removedEdits[f.size]?.let { candidates ->
                val hash = sha.uppercase()
                candidates.firstOrNull { it.sha256.equals(hash, ignoreCase = true) }?.let { AudioProps(it.audioMark + ":" + hash, it.audioOrigin.ifEmpty { null }) }
            }
            val note = noteOfName[f.name.substringBeforeLast('.').lowercase()] ?: NoteIds.new()
            val mime = DriveSyncRules.mimeOf(f.name)
            val props = property ?: local.audioMark(f.name)
            val origin = originToKeep(f.name, props)
            val original = origin?.let { local.originalOf(f.name) }
            val recorded = dateFor(f)
            var created: RemoteFile
            if (origin != null && original != null) {
                // Edited before its first upload: the original goes up first and is kept as a version, then the edit goes on top.
                // The file is remembered as changed here in between, so a cut-short run resumes with the edit (see uploadingOriginal).
                created = remote.create(folderId, f.name, mime, null, note, recorded = recorded) { original() }
                state[created.id] = SyncEntry(f.name, noteId = note, uploadingOriginal = origin).withRemote(created); saveNow()
                val kept = keep(created, origin)
                created = remote.updateContent(created.id, mime, props, EditTime.value(f)) { local.open(f.name) }.let { if (kept != null) it.copy(originRevision = kept) else it }
            } else {
                created = remote.create(folderId, f.name, mime, props, note, EditTime.value(f), recorded) { local.open(f.name) }
                if (origin != null) keep(created, origin)?.let { created = created.copy(originRevision = it) }
            }
            // Use the pre-upload stamp so a later edit stays pending.
            state[created.id] = SyncEntry(f.name, noteId = note).withRemote(created).withLocal(f); up++
            known(f.name, note)
            log("Drive: uploaded ${f.name}"); saveSoon()
        }
        for ((id, e) in state.toList()) {
            // A held file's rename is still open: uploading the old local version now would overwrite the newer one on Drive.
            if (id in held) continue
            val f = local.stat(e.name) ?: continue
            if (!e.localChanged(f) || !readable(e.name)) continue
            val mime = DriveSyncRules.mimeOf(e.name)
            val props = local.audioMark(e.name)
            val origin = originToKeep(e.name, props)
            val current = remoteIndex[id]?.let { remoteFiles[it] }
            // A kept version only counts for the original it holds: another recording put under this name has another original.
            var kept = current?.originRevision?.takeIf { it.isNotEmpty() && origin != null && current.originRevisionFor.equals(origin, ignoreCase = true) }
            if (origin != null && kept == null) {
                // Before the edit replaces the Drive content: keep the original there as a version. It is either what Drive has
                // right now, or the copy here, uploaded first (remembered, so a cut-short run resumes with the edit).
                val original = local.originalOf(e.name)
                if (current != null && current.sha256.equals(origin, ignoreCase = true)) kept = keep(current, origin)
                else if (original != null) {
                    state[id] = e.copy(uploadingOriginal = origin); saveNow()
                    val first = remote.updateContent(id, mime, null) { original() }
                    state[id] = e.copy(uploadingOriginal = origin).withRemote(first); saveNow()
                    kept = keep(first, origin)
                }
            }
            val updated = remote.updateContent(id, mime, props, EditTime.value(f)) { local.open(e.name) }
            if (origin != null && kept == null) keep(updated, origin)   // only states were recorded: the audio is the original
            state[id] = e.copy(uploadingOriginal = "").withRemote(updated).withLocal(f); up++
            log("Drive: updated ${e.name}"); saveNow()
        }

        // 5. Local removals (and renames: the new name was uploaded above) go to the Drive trash, last, so nothing is trashed
        //    before its replacement is up. An empty local listing is far more likely a read problem than "deleted everything".
        //    A new file that still waits may be such a replacement, so the removals wait with it.
        if (localFiles.isNotEmpty() && !waiting) {
            for ((id, e) in state.toList()) {
                if (id in held || local.stat(e.name) != null) continue
                // Whether the note was starred when it was deleted here: other devices ask the trashed file (see starProtects).
                val star = stars?.get(e.name.substringBeforeLast('.'))
                if (star != null) remoteIndex[id]?.let { if (Star.decide(star, Star.decode(remoteFiles[it].star)) == Star.Step.Push) remote.setStar(id, star.encode()) }
                remote.trash(id); state.remove(id); trashed++
                log("Drive: moved to the Drive trash: ${e.name}"); saveSoon()
            }
        }
        fixDates(remoteFiles)
        return DriveSyncReport(down, up, renamed, removed, trashed, paired = paired, originals = originals)
    }

    /**
     * Fixes the recording date of notes that went up before it was kept on Drive, a few per sync (see [RecordedDate.PER_SYNC]). The
     * first value counts: a date Drive has is never written over, also not one that cannot be read here, and Drive is asked again
     * right before writing because another device may have been faster. What this run uploaded has its date already.
     */
    private fun fixDates(remoteFiles: List<RemoteFile>) {
        val withRecording = remoteFiles.filterNot { NoteIds.isTranscript(it.name) }.mapTo(hashSetOf()) { it.noteId }
        var left = RecordedDate.PER_SYNC
        for (r in remoteFiles) {
            val e = state[r.id] ?: continue
            if (r.recorded.isNotEmpty() || NoteIds.isTranscript(r.name) && r.noteId in withRecording) continue
            val value = e.recorded.ifEmpty { RecordedDate.toFix(r.name, r.edited.takeIf { it > 0 }?.let(::here), here(r.created)) } ?: continue
            if (left-- == 0) return
            try {
                val there = remote.property(r.id, RecordedDate.PROPERTY)?.ifEmpty { null }
                if (there == null) remote.setProperty(r.id, RecordedDate.PROPERTY, value)
                update(r.id, e.copy(recorded = there ?: value))
            } catch (ex: java.io.IOException) {
                log("Drive: the recording date of ${r.name} could not be kept, trying again next time (${ex.message})")
                return
            }
        }
    }

    /**
     * Keeps the local version that loses against the newer [r] from Drive. When that copy cannot be made, only this file
     * waits (left as it is here, not uploaded, not overwritten) and the rest of the sync goes on; the next sync tries again.
     * With [synced] (size and time are those of the last sync) a copy is only made when the content differs from what was synced then.
     */
    private fun keptReplaced(r: RemoteFile, held: MutableSet<String>, heldNames: MutableSet<String>, synced: SyncEntry?): Boolean =
        try {
            if (synced == null || editedUnderSameStamp(synced)) local.keepReplaced(r.name)
            true
        } catch (e: Exception) {
            if (e is CancellationException) throw e
            held += r.id; heldNames += r.name.lowercase()
            problem(r.name, FILE_PROBLEM)
            log("Drive: the local ${r.name} could not be kept before the newer Drive version replaces it; left as it is until the next sync (${e.message})")
            false
        }

    /**
     * The oldest recording keeps the name. Its transcript gets priority even if another note was transcribed first.
     * Equal content is only redundant for a standalone file. Two notes can have identical text or audio.
     */
    private fun settleDuplicates(listed: List<RemoteFile>): List<RemoteFile> {
        val taken = (listed.map { it.name } + local.list().map { it.name }).map { it.lowercase() }.toMutableSet()
        val result = mutableListOf<RemoteFile>()
        val paired = listed.groupingBy { it.noteId }.eachCount().filterValues { it > 1 }.keys
        val audioByNote = mutableMapOf<String, RemoteFile>()
        for ((key, group) in listed.groupBy { it.name.lowercase() }.entries.sortedBy { NoteIds.isTranscript(it.key) }) {
            val text = NoteIds.isTranscript(key)
            val ordered = group.sortedWith(compareByDescending<RemoteFile> { f ->
                text && audioByNote[f.noteId]?.let { NoteIds.transcriptName(it.name).equals(key, ignoreCase = true) } == true
            }.thenBy { it.created }.thenBy { it.id })
            result += ordered[0]
            if (!text) audioByNote[ordered[0].noteId] = ordered[0]
            for (other in ordered.drop(1)) {
                if (other.noteId !in paired && other.md5.isNotEmpty() && other.md5.equals(ordered[0].md5, ignoreCase = true)) continue
                val audio = audioByNote[other.noteId]
                val target = audio?.let { NoteIds.transcriptName(it.name) }?.takeIf { it.lowercase() !in taken } ?: NoteIds.freeName(other.name, taken)
                renameOnDrive(other.id, target)
                taken += target.lowercase()
                val renamed = other.copy(name = target)
                result += renamed
                if (!text) audioByNote[other.noteId] = renamed
                log("Drive: another note was also named ${other.name}; it is now $target")
            }
        }
        return result
    }

    /**
     * The titled file may have been replaced here and be about to overwrite the copy on Drive. Before removing a redelivery (its
     * digest is [sha256]), read the local file: it holds the listed content, whatever its size and time say, or it is an edit of
     * exactly that recording whose upload keeps the original on Drive as a version.
     */
    private fun stillHere(file: RemoteFile, sha256: String): Boolean {
        val e = state[file.id] ?: return false
        if (file.sha256.isEmpty() || e.name != file.name) return false
        return try {
            val before = local.freshStat(e.name) ?: return false
            val holds = file.sha256.equals(hashOf(e.name, "SHA-256"), ignoreCase = true) ||
                originToKeep(e.name, local.audioMark(e.name)).equals(sha256, ignoreCase = true) &&
                (file.originRevision.isNotEmpty() && file.originRevisionFor.equals(sha256, ignoreCase = true) ||
                    file.headRevision.isNotEmpty() && file.sha256.equals(sha256, ignoreCase = true))
            holds && local.freshStat(e.name) == before
        } catch (e: Exception) {
            if (e is CancellationException) throw e
            log("Drive: could not verify ${file.name} here, keeping both recordings (${e.message})")
            false
        }
    }

    /** The SHA-256 of the untouched original of an edited recording, when originals are kept here. */
    private fun originToKeep(name: String, props: AudioProps?): String? =
        props?.origin?.takeIf { it.isNotEmpty() && local.keepsOriginals && !NoteIds.isTranscript(name) }

    /** Keeps the Drive version of [file] when it is the original; returns its id, or null. */
    private fun keep(file: RemoteFile, origin: String): String? {
        if (file.headRevision.isEmpty() || !file.sha256.equals(origin, ignoreCase = true)) return null
        remote.keepOriginal(file.id, file.headRevision, origin)
        log("Drive: kept the original of ${file.name} as a version on Drive")
        return file.headRevision
    }

    /**
     * A recording edited on another device: its untouched original, kept on Drive as a version, is fetched into the Backup folder
     * once (when it is not here yet), so Restore works here too. Only with backups on, and only what matches the original's digest.
     */
    private fun fetchOriginals(remoteFiles: List<RemoteFile>, held: Set<String>): Int {
        if (!local.keepsOriginals) return 0
        var count = 0
        for (r in remoteFiles) {
            val rev = r.originRevision.ifEmpty { null } ?: continue
            val origin = r.audioOrigin.ifEmpty { null } ?: continue
            if (r.audioMark.isEmpty() || r.id in held || NoteIds.isTranscript(r.name)) continue
            if (r.originRevisionFor.isNotEmpty() && !r.originRevisionFor.equals(origin, ignoreCase = true)) continue   // kept for an earlier original
            val e = state[r.id] ?: continue
            if (e.originFetched == rev || e.name != r.name || local.stat(r.name) == null) continue
            if (!local.hasOriginal(origin)) {
                val ok = try {
                    local.adoptOriginal(r.name, origin) { remote.downloadRevision(r.id, rev, it) }
                } catch (ex: java.io.IOException) {
                    log("Drive: fetching the original of ${r.name} failed, trying again next time: ${ex.message}"); continue
                } catch (ex: IllegalStateException) {
                    log("Drive: fetching the original of ${r.name} failed, trying again next time: ${ex.message}"); continue
                }
                if (ok) { count++; log("Drive: fetched the original of ${r.name} into the Backup folder") }
                else log("Drive: the kept original of ${r.name} is not the one it was made from; not used")
            }
            state[r.id] = e.copy(originFetched = rev); saveSoon()
        }
        return count
    }

    /**
     * A transcript whose recording (same note id) has another name takes the recording's name, here and on Drive: however the two
     * came apart (renamed on different devices, one of them offline, a rename only one of them got), the note ends up as one again.
     * Only for notes that are settled here (both files synced under their Drive names, nothing held) and when the name is free.
     */
    private fun pairTranscripts(remoteFiles: List<RemoteFile>, held: Set<String>): Int {
        var count = 0
        val names = remoteFiles.associate { it.id to it.name }.toMutableMap()
        for ((_, group) in remoteFiles.filter { it.noteId.isNotEmpty() }.groupBy { it.noteId }) {
            val a = group.filter { !NoteIds.isTranscript(it.name) }.singleOrNull() ?: continue
            val t = group.filter { NoteIds.isTranscript(it.name) }.singleOrNull() ?: continue
            val target = NoteIds.transcriptName(a.name)
            if (t.name == target || a.id in held || t.id in held) continue
            val ea = state[a.id] ?: continue
            val et = state[t.id] ?: continue
            val before = local.stat(t.name)
            if (ea.name != a.name || et.name != t.name || local.stat(a.name) == null || before == null) continue
            val caseOnly = t.name.equals(target, ignoreCase = true)
            if (!caseOnly && (local.stat(target) != null || names.values.any { it.equals(target, ignoreCase = true) } || state.values.any { it.name.equals(target, ignoreCase = true) })) {
                log("Drive: ${t.name} belongs to ${a.name}, but $target is taken; left as it is")
                continue
            }
            renameOnDrive(t.id, target)   // Drive first: if the local rename fails, the next run renames it like any Drive rename
            stars?.move(t.name.substringBeforeLast('.'), target.substringBeforeLast('.'))
            names[t.id] = target
            val moved = local.rename(t.name, target)
            if (moved == null) {
                problem(t.name, FILE_PROBLEM)
                log("Drive: could not rename ${t.name} to $target here; the next sync tries again")
                continue
            }
            // The stamp after the rename: a change made here before stays a change (uploaded below), as with a Drive rename.
            state[t.id] = if (et.localChanged(before)) et.copy(name = target) else et.copy(name = target).withLocal(moved)
            saveNow(); count++
            log("Drive: renamed ${t.name} to $target, the name of its recording")
        }
        return count
    }

    /**
     * Gives a local file the name Drive has, its transcript along with it (see [followTranscript]). Null when one of them cannot be
     * renamed: then both keep the old name, so the note stays together, and the next sync tries again.
     */
    private fun moveHere(from: String, to: String, known: Set<String>): LocalFile? {
        val moved = local.rename(from, to) ?: return null
        if (!followTranscript(from, to, known)) {
            if (local.rename(to, from) != null) return null
            log("Drive: $to keeps its new name, its transcript the old one")
        }
        stars?.move(from.substringBeforeLast('.'), to.substringBeforeLast('.'))
        return moved
    }

    /** False when the file cannot be opened now: then only this file waits, instead of its upload stopping the whole run. */
    private fun readable(name: String): Boolean =
        try { local.open(name).close(); true } catch (e: Exception) {
            if (e is CancellationException) throw e
            problem(name, FILE_PROBLEM)
            log("Drive: cannot read $name here, waiting for the next sync (${e.message})")
            false
        }

    /**
     * When a recording took the name Drive gave it, its transcript (still under the name given here, and not yet on Drive) goes
     * along, so the note stays one note. If Drive has a transcript of that name too, the newer of the two wins as usual.
     * False when it could not be renamed.
     */
    private fun followTranscript(from: String, to: String, known: Set<String>): Boolean {
        if (from.endsWith(".txt", ignoreCase = true)) return true
        val transcript = from.substringBeforeLast('.') + ".txt"
        val target = to.substringBeforeLast('.') + ".txt"
        if (transcript.lowercase() in known || local.stat(transcript) == null || local.stat(target) != null) return true
        if (local.rename(transcript, target) == null) return false
        log("Drive: renamed ${transcript} to ${target} along with its recording")
        return true
    }

    /** Same size is not enough: two transcripts that differ only in a digit have it too. Drive's MD5 decides when it has one. */
    private fun sameContent(own: LocalFile, r: RemoteFile): Boolean {
        if (own.size != r.size) return false
        if (r.md5.isEmpty()) return true
        return md5Of(own.name).equals(r.md5, ignoreCase = true)
    }

    /** The MD5 of the local file [name] (one read; used only for the file about to be compared or replaced). */
    private fun md5Of(name: String) = hashOf(name, "MD5")

    private fun hashOf(name: String, algorithm: String): String {
        val digest = MessageDigest.getInstance(algorithm)
        local.open(name).use { input ->
            val buffer = ByteArray(65536)
            while (true) { val n = input.read(buffer); if (n < 0) break; digest.update(buffer, 0, n) }
        }
        return digest.digest().toHexString()
    }

    /** Before overwriting or removing a file that looks unchanged: does it differ from the last synced content? False when Drive gave no MD5. */
    private fun editedUnderSameStamp(e: SyncEntry) = e.md5.isNotEmpty() && !md5Of(e.name).equals(e.md5, ignoreCase = true)

    private class DestinationChanged : Exception()
    private class CopyFailed : Exception()

    companion object {
        /** At the latest after this many steps the state is saved (see [saveSoon]). */
        private const val SAVE_EVERY = 50

        /** A file of the note is open in another app, or cannot be read, renamed or removed. */
        const val FILE_PROBLEM = "file"
        /** The note was renamed on Drive to a name another file has here. */
        const val NAME_PROBLEM = "name"

        private fun noteOf(file: String) = file.substringBeforeLast('.').lowercase()

        /** Why the last sync could not settle the note of this [file], or null. */
        fun problemOf(problems: Map<String, String>, file: String): String? = problems[noteOf(file)]
    }

    /** A name coming from Drive may contain anything; only plain file names are accepted. */
    private fun safeName(name: String) =
        name.isNotBlank() && name.length <= 200 && '/' !in name && '\\' !in name && !name.startsWith('.') && name.none { it.code < 32 }
}

object DriveSyncRules {
    val EXTENSIONS = setOf("m4a", "mp3", "wav", "aac", "ogg", "opus", "flac", "amr", "3gp", "txt")

    fun isSupported(name: String) = name.substringAfterLast('.', "").lowercase() in EXTENSIONS

    fun mimeOf(name: String) = when (name.substringAfterLast('.', "").lowercase()) {
        "txt" -> "text/plain"
        "m4a", "aac" -> "audio/mp4"
        "3gp", "amr" -> "audio/3gpp"
        "mp3" -> "audio/mpeg"
        "wav" -> "audio/wav"
        "ogg", "opus" -> "audio/ogg"
        "flac" -> "audio/flac"
        else -> "application/octet-stream"
    }
}
