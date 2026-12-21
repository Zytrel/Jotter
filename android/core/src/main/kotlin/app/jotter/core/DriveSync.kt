package app.jotter.core

import java.io.InputStream
import java.io.OutputStream
import java.security.MessageDigest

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
) {
    val remoteUnknown get() = remoteSize < 0

    fun localChanged(f: LocalFile) = f.size != localSize || f.modified != localModified

    fun remoteChanged(r: RemoteFile) =
        if (md5.isNotEmpty() && r.md5.isNotEmpty()) md5 != r.md5 else r.size != remoteSize || r.modified != remoteModified

    fun withRemote(r: RemoteFile) = copy(name = r.name, md5 = r.md5, remoteSize = r.size, remoteModified = r.modified, audioMark = r.audioMark, audioOrigin = r.audioOrigin, sha256 = r.sha256)
    fun withLocal(f: LocalFile) = copy(localSize = f.size, localModified = f.modified)
}

/** The audio folder as the sync sees it. On Android this is the Storage Access Framework folder; a fake in the tests. */
interface LocalFolder {
    fun list(): List<LocalFile>
    fun stat(name: String): LocalFile?
    fun open(name: String): InputStream
    /** Creates or replaces the file; [writer] fills it. An existing file must stay intact when [writer] fails. Returns the new stamp. */
    fun write(name: String, mime: String, writer: (OutputStream) -> Unit): LocalFile
    /** Returns the renamed file, or null when the provider refused or the target name is taken. */
    fun rename(from: String, to: String): LocalFile?
    /** Takes the file away: into "Recently deleted" when that is on, otherwise for good. */
    fun remove(name: String)
    /** Keeps a copy of a local version that is about to lose against a newer one from Drive. */
    fun keepReplaced(name: String)
    /** The Drive properties of a recording this app edited (see [AudioProps]), or null. */
    fun audioMark(name: String): AudioProps? = null
}

data class DriveSyncReport(
    val downloaded: Int = 0, val uploaded: Int = 0, val renamed: Int = 0, val removedLocally: Int = 0, val trashedOnDrive: Int = 0,
    /** Notes opened on another device lost their dot (the list has to be drawn again). */
    val dotsCleared: Boolean = false,
) {
    /** The audio folder's content changed (the note list has to be read again). */
    val localChanged get() = downloaded + renamed + removedLocally > 0 || dotsCleared
}

/**
 * Two-way mirror between the Drive folder and the audio folder, with the same rules as the Windows app: new or changed Drive
 * files are downloaded, Drive renames are applied locally, files that were trashed on Drive are removed locally (when they were
 * not changed here), local new/changed files are uploaded, local removals go to the Drive trash. Nothing is deleted for good on
 * Drive. [state] (Drive id to entry) is changed in place and [save] is called after every file, so an interrupted run resumes.
 */
class DriveSync(
    private val remote: RemoteDrive,
    private val local: LocalFolder,
    private val folderId: String,
    private val state: MutableMap<String, SyncEntry>,
    private val save: () -> Unit,
    private val log: (String) -> Unit = {},
) {
    fun run(): DriveSyncReport {
        var down = 0; var up = 0; var renamed = 0; var removed = 0; var trashed = 0

        val remoteFiles = remote.list(folderId)
            .filter { !it.isFolder && !it.isGoogleDoc && safeName(it.name) && DriveSyncRules.isSupported(it.name) }
            .groupBy { it.name.lowercase() }.map { (_, g) -> g.minBy { it.created } }   // Drive allows duplicate names; the oldest wins
        val remoteIds = remoteFiles.map { it.id }.toSet()

        // 1. Files that are gone from Drive. Unchanged here: remove locally. Changed here (or the Drive listing is empty, which
        //    looks like a read problem more than "everything was deleted"): only drop the link, the file is uploaded again below.
        for ((id, e) in state.toList()) {
            if (id in remoteIds) continue
            val f = local.stat(e.name)
            if (f != null && remoteFiles.isNotEmpty() && !e.localChanged(f)) {
                local.remove(e.name); removed++
                log("Drive: ${e.name} was removed on Drive; removed here")
            } else log("Drive: ${e.name} is gone from Drive; keeping the local copy")
            state.remove(id); save()
        }

        // 2. Pull: new, renamed and changed files from Drive.
        for (r in remoteFiles) {
            val e = state[r.id]
            if (e == null) {
                val own = local.stat(r.name)
                when {
                    own == null -> { download(r); down++ }
                    own.size == r.size -> state[r.id] = SyncEntry(r.name).withRemote(r).withLocal(own)   // same file already here: just link it
                    r.modified > own.modified -> { local.keepReplaced(r.name); download(r); down++ }
                    else -> state[r.id] = SyncEntry(r.name).withRemote(r)   // the local file is newer: linked as changed, so it replaces the Drive content below
                }
                save(); continue
            }
            var entry = e
            if (entry.name != r.name) {
                val old = local.stat(entry.name)
                if (old != null) {
                    val moved = if (local.stat(r.name) == null) local.rename(entry.name, r.name) else null
                    if (moved == null) { log("Drive: could not rename ${entry.name} to ${r.name}"); continue }
                    entry = entry.copy(name = r.name).withLocal(moved); renamed++
                    log("Drive: renamed ${e.name} to ${r.name}")
                } else continue   // removed here and not yet trashed on Drive: handled in step 4
            }
            val file = local.stat(entry.name)
            if (entry.remoteUnknown) {
                entry = entry.withRemote(r)   // first run after the one-way version: assume both sides are the same file
            } else if (entry.remoteChanged(r)) {
                if (file != null && entry.localChanged(file)) {
                    // Changed on both sides: the newer one wins. A local winner stays marked as changed and is uploaded below.
                    if (r.modified <= file.modified) { log("Drive: ${r.name} changed on both sides; the local version is newer"); state[r.id] = entry; save(); continue }
                    local.keepReplaced(entry.name)
                }
                download(r); down++
                continue
            } else entry = entry.withRemote(r)   // e.g. only renamed on Drive
            state[r.id] = entry; save()
        }

        // 3. Push: new local files, then local changes.
        val localFiles = local.list().filter { DriveSyncRules.isSupported(it.name) && safeName(it.name) }
        // A recording that got its title here (the new name has the same date, time and counter) is renamed on Drive instead of being
        // uploaded as a new file with the old one trashed: another device that still holds the old name follows the rename and does
        // not upload its copy again as a second note. The content, if it changed as well, is uploaded below.
        fun keyOf(n: String) = NoteNaming.recordingKey(n.substringBeforeLast('.'))?.let { it + n.substringAfterLast('.', "").lowercase() }
        val known = state.values.map { it.name.lowercase() }.toSet()
        val fresh = localFiles.filter { it.name.lowercase() !in known }.groupBy { keyOf(it.name) }.filterKeys { it != null }
        val vanished = state.entries.filter { it.key in remoteIds && local.stat(it.value.name) == null }.groupBy { keyOf(it.value.name) }.filterKeys { it != null }
        for ((key, names) in fresh) {
            val old = vanished[key] ?: continue
            if (names.size != 1 || old.size != 1) continue
            val (id, e) = old[0].toPair()
            val renamedOnDrive = remote.rename(id, names[0].name)
            state[id] = e.copy(name = names[0].name, md5 = renamedOnDrive.md5, remoteSize = renamedOnDrive.size, remoteModified = renamedOnDrive.modified)   // the local stamp stays: a changed file is uploaded below
            log("Drive: renamed ${e.name} to ${names[0].name}"); save()
        }
        val tracked = state.values.map { it.name.lowercase() }.toSet()
        // A local rename is uploaded as a new Drive file. Transfer the old mark
        // only if the removed file and its replacement have identical content.
        val localNames = localFiles.map { it.name.lowercase() }.toSet()
        val removedEdits = remoteFiles.filter { it.audioMark.isNotEmpty() && it.name.lowercase() !in localNames }.groupBy { it.size }
        for (f in localFiles.sortedBy { it.name }) {
            if (f.name.lowercase() in tracked) continue
            val property = removedEdits[f.size]?.let { candidates ->
                val sha = MessageDigest.getInstance("SHA-256")
                local.open(f.name).use { input ->
                    val buffer = ByteArray(65536)
                    while (true) {
                        val n = input.read(buffer)
                        if (n < 0) break
                        sha.update(buffer, 0, n)
                    }
                }
                val hash = sha.digest().toHexString().uppercase()
                candidates.firstOrNull { it.sha256.equals(hash, ignoreCase = true) }?.let { AudioProps(it.audioMark + ":" + hash, it.audioOrigin.ifEmpty { null }) }
            }
            val created = remote.create(folderId, f.name, DriveSyncRules.mimeOf(f.name), property ?: local.audioMark(f.name)) { local.open(f.name) }
            state[created.id] = SyncEntry(f.name).withRemote(created).withLocal(local.stat(f.name) ?: f); up++
            log("Drive: uploaded ${f.name}"); save()
        }
        for ((id, e) in state.toList()) {
            val f = local.stat(e.name) ?: continue
            if (!e.localChanged(f)) continue
            val updated = remote.updateContent(id, DriveSyncRules.mimeOf(e.name), local.audioMark(e.name)) { local.open(e.name) }
            state[id] = e.withRemote(updated).withLocal(local.stat(e.name) ?: f); up++
            log("Drive: updated ${e.name}"); save()
        }

        // 4. Local removals (and renames: the new name was uploaded above) go to the Drive trash, last, so nothing is trashed
        //    before its replacement is up. An empty local listing is far more likely a read problem than "deleted everything".
        if (localFiles.isNotEmpty()) {
            for ((id, e) in state.toList()) {
                if (local.stat(e.name) != null) continue
                remote.trash(id); state.remove(id); trashed++
                log("Drive: moved to the Drive trash: ${e.name}"); save()
            }
        }
        save()
        return DriveSyncReport(down, up, renamed, removed, trashed)
    }

    private fun download(r: RemoteFile) {
        val f = local.write(r.name, DriveSyncRules.mimeOf(r.name)) { remote.download(r.id, it) }
        state[r.id] = SyncEntry(r.name).withRemote(r).withLocal(f)
        save()
        log("Drive: downloaded ${r.name}")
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
