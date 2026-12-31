package app.jotter.data

import android.content.Context
import app.jotter.audio.LiveRecording
import app.jotter.core.LeftoverRecordings
import app.jotter.core.WearHeader
import java.io.File

/**
 * Recordings from the watch. They go straight into the audio folder when one is usable; otherwise they wait in the app-private
 * inbox until [flush] can move them. Both places count as durably stored (docs/wear-protocol.md).
 */
class WearInbox(private val context: Context) {
    private val dir = File(context.filesDir, "inbox").apply { mkdirs() }
    private val prefs = context.getSharedPreferences("jotter_wear", Context.MODE_PRIVATE)

    fun alreadyReceived(id: String) = prefs.getLong(id, 0L) > System.currentTimeMillis() - KEEP_IDS_MS

    fun tempFile(id: String) = File(dir, "$id.part")

    /** Stores a fully received recording. Returns normally only when it is durably stored. */
    fun store(header: WearHeader, received: File, node: String) {
        val sha = AudioEdits.sha256(received)
        val settings = SettingsStore(context).load()
        val store = if (settings.folderSet) NoteStore(context, settings.folderUri).takeIf { it.available } else null
        val names = store?.existingBaseNames().orEmpty()
        // Already in the folder: the app ended after the file was written and before that was noted below, and the watch sent
        // the recording again. It stays one note. Looked for only when the folder has a recording of that minute at all.
        val minute = WearHeader.placeholderName(header.localStart, emptyList())
        val held = if (store != null && names.any { it.startsWith(minute) }) runCatching { store.holding(received, header.ext, minute) }.getOrNull() else null
        val placeholder = held ?: WearHeader.placeholderName(header.localStart, names + pendingNames())
        if (store != null) {
            if (held == null) store.createAudio(placeholder, header.ext, received)
            received.delete()
        } else {
            check(received.renameTo(File(dir, "$placeholder.${header.ext}"))) { "Cannot move the recording into the inbox" }
        }
        // Stored: noted first, so that nothing after it can make the watch's next attempt store the recording a second time.
        prefs.edit().putLong(header.id, System.currentTimeMillis()).apply()
        // Only what the watch keeps is followed: title and transcript for a recording it deleted would be sent for nothing.
        if (header.keeps) runCatching { WatchCopies(context).add(header.id, node, "$placeholder.${header.ext}", sha, store?.treeUri) }
        prune()
    }

    /** Takes over a finished recording made on this phone and moves it into the audio folder when that is usable. */
    fun storeLocal(start: java.time.LocalDateTime, recorded: File) {
        val name = app.jotter.core.NoteNaming.placeholderName(start, pendingNames())
        check(recorded.renameTo(File(dir, "$name.${recorded.extension}"))) { "Cannot move the recording into the inbox" }
        val settings = SettingsStore(context).load()
        if (settings.folderSet) NoteStore(context, settings.folderUri).takeIf { it.available }?.let { flush(it) }
    }

    /**
     * Takes in what the recorder left behind when the app ended before a recording was handed over (see [LeftoverRecordings]):
     * a playable one goes through the inbox into the audio folder like every recording, with the time it was started.
     * Call before [flush]. Files the recorder is using right now are not touched.
     */
    fun recoverRecordings() = synchronized(FLUSH_LOCK) {
        val leftovers = File(context.filesDir, "recording").listFiles().orEmpty()
            .filter { it.isFile && it.name !in app.jotter.audio.Recorder.inUse }
            // A recording with the live preview is a stream until it is over; what there is of it becomes an .m4a.
            .map { f ->
                if (f.extension != LiveRecording.EXT) f
                else runCatching { LiveRecording.toM4a(context, f) }
                    .onFailure { android.util.Log.w("Jotter", "Cannot finish ${f.name}: ${it.message}") }.getOrNull() ?: f
            }.distinct()
        for (f in leftovers) {
            val duration = durationOf(f)
            when (LeftoverRecordings.step(f.length(), duration)) {
                LeftoverRecordings.Step.Take -> {
                    val start = java.time.Instant.ofEpochMilli(LeftoverRecordings.startOf(f.name, f.lastModified(), duration))
                    runCatching {
                        val name = app.jotter.core.NoteNaming.placeholderName(java.time.LocalDateTime.ofInstant(start, java.time.ZoneId.systemDefault()), pendingNames())
                        check(f.renameTo(File(dir, "$name.${f.extension}"))) { "Cannot move the recording into the inbox" }
                        android.util.Log.i("Jotter", "Took in a recording that was left behind: $name")
                    }.onFailure { android.util.Log.w("Jotter", "Cannot take in ${f.name}: ${it.message}") }
                }
                LeftoverRecordings.Step.Drop -> f.delete()
                LeftoverRecordings.Step.Leave -> {}
            }
        }
    }

    private fun durationOf(f: File): Long {
        val retriever = android.media.MediaMetadataRetriever()
        return try {
            retriever.setDataSource(f.absolutePath)
            retriever.extractMetadata(android.media.MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0L
        } catch (e: RuntimeException) {
            0L
        } finally {
            runCatching { retriever.release() }
        }
    }

    /** All that waits on this phone for the audio folder: what a recorder left behind, then the inbox. True when at least one arrived there. */
    fun takeIn(store: NoteStore): Boolean {
        recoverRecordings()
        return flush(store)
    }

    /** Moves inbox files into the audio folder; true when at least one arrived there. Call when the folder is known to work. */
    fun flush(store: NoteStore): Boolean = synchronized(FLUSH_LOCK) {
        val files = dir.listFiles().orEmpty().filter { it.isFile && !it.name.endsWith(".part") }
        if (files.isEmpty()) return false   // the usual case: no listing of the audio folder at all
        val existing = store.existingBaseNames().toMutableList()   // listed once, not once per file
        var moved = false
        for (f in files) {
            val base = f.nameWithoutExtension
            val ext = f.extension
            val recorded = app.jotter.core.NoteNaming.recordedAt(base)
            // The name is taken: by this very recording when the app ended between writing it and removing it here. Then it is there.
            val held = if (base !in existing) null
            else runCatching { store.holding(f, ext, recorded?.let { WearHeader.placeholderName(it, emptyList()) } ?: base) }.getOrNull()
            val name = held ?: if (base !in existing) base else WearHeader.placeholderName(recorded ?: java.time.LocalDateTime.now(), existing)
            runCatching { if (held == null) store.createAudio(name, ext, f) }.onSuccess {
                f.delete()
                if (held == null) existing.add(name)
                moved = true
                WatchCopies(context).flushed(store.treeUri, f.name, "$name.$ext")
            }
        }
        moved
    }

    private fun pendingNames() = dir.listFiles().orEmpty().map { it.nameWithoutExtension }

    private fun prune() {
        val cutoff = System.currentTimeMillis() - KEEP_IDS_MS
        val e = prefs.edit()
        prefs.all.forEach { (k, v) -> if (((v as? Long) ?: 0L) < cutoff) e.remove(k) }
        e.apply()
        dir.listFiles().orEmpty().filter { it.name.endsWith(".part") && it.lastModified() < System.currentTimeMillis() - 60 * 60 * 1000 }.forEach { it.delete() }
    }

    companion object {
        /** The recording service and the app may flush at the same time; without the lock a file would be copied twice. */
        private val FLUSH_LOCK = Any()

        const val KEEP_IDS_MS = 30L * 24 * 60 * 60 * 1000
    }
}
