package app.jotter.data

import android.content.Context
import android.media.MediaMetadataRetriever
import android.util.Log
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import app.jotter.core.NoteNaming
import app.jotter.core.WatchCopy
import app.jotter.core.WearReplace
import com.google.android.gms.tasks.Tasks
import com.google.android.gms.wearable.CapabilityClient
import com.google.android.gms.wearable.Wearable
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withTimeoutOrNull
import java.io.File
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

/**
 * Keeps the recordings the watch kept up to date: their title and transcript, the edited audio, and that a
 * recording was deleted. Whether a watch keeps recordings at all is its own setting ("Delete after sync", "Full sync"). Text is small and goes out as a message. Audio is only offered: it goes out when
 * the watch says it still has the recording, so nothing large is transferred to a watch that deleted it or is too old for this.
 */
object WatchReturn {
    private const val TAG = "JotterWear"
    private const val UNIQUE = "watch-return"
    private val sending = mutableSetOf<String>()

    private fun settings(context: Context) = SettingsStore(context).load()

    /**
     * Call after the title, transcript or audio of recordings changed or one was deleted, and when the watch asks. Waits a moment,
     * so that a run of changes leads to one look. The look itself gets in touch with a watch only when it has something for it ([Worker]).
     */
    fun request(context: Context) {
        val app = context.applicationContext
        if (WatchCopies(app).run { isEmpty() && mirroring().isEmpty() } || !settings(app).folderSet) return
        val work = OneTimeWorkRequestBuilder<Worker>().setInitialDelay(5, TimeUnit.SECONDS).build()
        WorkManager.getInstance(app).enqueueUniqueWork(UNIQUE, ExistingWorkPolicy.REPLACE, work)
    }

    /**
     * The watch [node] switched "Full sync" on or off (docs/wear-protocol.md). On: every recording of the audio folder is
     * listed on that watch from the next look on. Blocks: call from the listener service.
     */
    fun mirror(context: Context, node: String, on: Boolean) {
        val copies = WatchCopies(context)
        copies.setMirroring(node, on)
        // Also when it was on before: a watch that says it again may have lost what it had (the app was installed anew).
        if (on) copies.resend(node) else copies.unlist(node)
        runCatching { send(context, node, WearReplace.MIRRORED_PATH, (if (on) "1" else "0").toByteArray(Charsets.UTF_8)) }
        if (on) request(context)
    }

    private class Message(val node: String, val path: String, val payload: String)

    class Worker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
        override suspend fun doWork(): Result {
            val app = applicationContext
            val settings = settings(app)
            if (!settings.folderSet) return Result.success()
            val copies = WatchCopies(app).apply { expire() }
            val stars = Stars(app)
            val store = NoteStore(app, settings.folderUri).takeIf { it.available } ?: return Result.success()
            // First what one folder listing tells, without reading a file: while the watches have what is here, they are not
            // looked for and nothing is sent.
            val mirroring = copies.mirroring()
            val due = runCatching { withNews(copies, store, mirroring, stars) }.getOrElse { return Result.success() }
            if (due.isEmpty()) return Result.success()
            // Only for watches that are in reach and answer: one out of reach, or an older watch app, would otherwise have every
            // transcript read and sent again with each look. They are asked at the next change, or when the watch app is opened
            // ([WearReplace.CHECK_PATH]).
            val inReach = runCatching { watches(app) }.getOrElse { Log.i(TAG, "Cannot look for the watch: ${it.message}"); return Result.success() }
            if (inReach.none { it in due }) return Result.success()
            val messages = mutableListOf<Message>()
            // Not while a recording is being rewritten.
            WearProcessWorker.processLock.withLock {
                // One listing tells which files changed; only those are read.
                val listing by lazy(LazyThreadSafetyMode.NONE) { runCatching { store.watchFiles() }.getOrNull() }
                // A recording that was deleted here and not told to its watch yet, whose file is here again under its name
                // (brought back on another device). First of all, so that a watch that lists everything does not get it twice.
                for (gone in copies.all().filter { it.node in inReach && it.isDeleted && it.folder == store.treeUri }) {
                    val file = (listing ?: return@withLock)[gone.name] ?: continue
                    // A failed read says nothing: it is tried again at the next look.
                    val back = runCatching { gone.isBack { store.audioDigest(file.file) } }.getOrElse { continue }
                    // The recording the watch has: its entry goes on. Another one: nothing is deleted on the watch and
                    // nothing more is sent for its copy.
                    if (back) copies.revived(gone.id) else copies.forget(gone.id)
                }
                // "Full sync": what such a watch does not list yet is entered for it. Only ever added, from a listing that
                // was read in full: a recording that is missing here says nothing, deletions are passed on by those who delete.
                for (node in mirroring.filter { it in inReach }) {
                    val files = listing ?: return@withLock
                    val now = copies.all()
                    val linked = now.filter { it.node == node && it.mayBeIn(store.treeUri) }
                    for (name in WatchCopy.unlisted(files.keys.filter(::isRecording), linked, WatchCopies.MAX - now.size)) {
                        currentCoroutineContext().ensureActive()
                        val file = files.getValue(name)
                        copies.addListed(
                            java.util.UUID.randomUUID().toString(), node, name, store.treeUri,
                            WatchCopy.startedOf(name, file.modified, java.time.ZoneId.systemDefault()), durationOf(file),
                        )
                    }
                }
                val all = copies.all().filter { it.node in inReach }
                val deleted = all.filter { it.isDeleted }
                val known = all.filter { it.mayBeIn(store.treeUri) }
                if (deleted.isEmpty() && known.isEmpty()) return@withLock
                val files = listing ?: return@withLock
                for (gone in deleted) {
                    // Not one whose file is here again and could not be read above: nothing is decided for it yet.
                    if (gone.folder == store.treeUri && files.containsKey(gone.name)) continue
                    messages += Message(gone.node, WearReplace.DELETE_PATH, gone.id)
                }
                for (entry in known) {
                    currentCoroutineContext().ensureActive()
                    val file = files[entry.name] ?: continue
                    val digest by lazy(LazyThreadSafetyMode.NONE) { store.audioDigest(file.file) }
                    val miss = entry.missKey(store.treeUri, file.size, file.modified)
                    if (entry.folder.isEmpty() && miss.isNotEmpty() && miss == entry.miss) continue
                    // A failed read says nothing about the file: it is tried again at the next look.
                    val checked = runCatching { entry.verifiedIn(store.treeUri) { digest } }.getOrElse { continue }
                    var copy = checked ?: run { copies.missed(entry.id, miss); continue }
                    if (entry.folder.isEmpty()) copies.bind(copy)
                    val mirrored = copy.node in mirroring
                    // A watch that lists everything may have lost this one: time and length let it list the recording anew.
                    if (mirrored && copy.started.isEmpty()) {
                        copy = copy.copy(started = WatchCopy.startedOf(copy.name, file.modified, java.time.ZoneId.systemDefault()), durationMs = durationOf(file))
                        copies.described(copy.id, copy.started, copy.durationMs)
                    }
                    textMessage(store, copies, copy, files[copy.name.substringBeforeLast('.') + ".txt"], mirrored, stars)?.let { messages += it }
                    // Nothing is offered to a watch that lists the recording without audio: it asks when it is played.
                    if (!copy.holdsAudio) continue
                    val stamp = "${file.size}|${file.modified}"
                    val sha = copy.cachedAudio(file.size, file.modified)
                        ?: runCatching { digest }.getOrNull()
                        ?.also { copies.hashed(copy.id, stamp, it) } ?: continue
                    if (!sha.equals(copy.sha, ignoreCase = true)) messages += Message(copy.node, WearReplace.OFFER_PATH, copy.id)
                }
            }
            for (m in bundled(app, messages)) {
                currentCoroutineContext().ensureActive()
                runCatching { send(app, m.node, m.path, m.payload.toByteArray(Charsets.UTF_8)) }
                    .onFailure { Log.i(TAG, "The watch is not reachable: ${it.message}") }
            }
            return Result.success()
        }

        /**
         * Titles and transcripts for one watch travel together where its app takes that ([WearReplace.TEXTS_PATH]): a first
         * "Full sync" is then a few messages instead of one per recording. Each batch is answered on its own, so what did
         * not arrive is simply due again at the next look. Everything else, and a single one, goes as it always did.
         */
        private fun bundled(context: Context, messages: List<Message>): List<Message> {
            val texts = messages.filter { it.path == WearReplace.TEXT_PATH }.groupBy { it.node }.filterValues { it.size > 1 }
            if (texts.isEmpty()) return messages
            // Not known: one by one, which every watch app understands.
            val batching = runCatching { watches(context, WearReplace.BATCH_CAPABILITY) }.getOrDefault(emptySet())
            val together = texts.filterKeys { it in batching }
            if (together.isEmpty()) return messages
            val out = messages.filterNotTo(mutableListOf()) { it.path == WearReplace.TEXT_PATH && it.node in together }
            for ((node, list) in together) for (group in WearReplace.textBatches(list.map { it.payload })) {
                out += if (group.size == 1) Message(node, WearReplace.TEXT_PATH, group[0])
                else Message(node, WearReplace.TEXTS_PATH, WearReplace.textsPayload(group))
            }
            return out
        }

        /** The watches that may not have what is here now ([WatchCopy.mayHaveNews]). */
        private fun withNews(copies: WatchCopies, store: NoteStore, mirroring: Set<String>, stars: Stars): Set<String> {
            val all = copies.all()
            // A deletion the watch has not confirmed yet.
            val nodes = all.filter { it.isDeleted }.mapTo(HashSet()) { it.node }
            val known = all.filter { it.mayBeIn(store.treeUri) }
            if (known.isEmpty() && mirroring.isEmpty()) return nodes
            val files = store.watchFiles()
            // "Full sync": a recording such a watch does not list yet, or one it has to be told anew.
            val names = if (mirroring.isEmpty()) emptyList() else files.keys.filter(::isRecording)
            for (node in mirroring) {
                val linked = known.filter { it.node == node }
                val room = minOf(1, WatchCopies.MAX - all.size)
                if (linked.any { it.started.isEmpty() && it.name in files } || WatchCopy.unlisted(names, linked, room).isNotEmpty()) nodes += node
            }
            return known.filter { copy ->
                val file = files[copy.name] ?: return@filter false
                val transcript = files[copy.name.substringBeforeLast('.') + ".txt"]
                val starred = stars.isStarred(copy.name.substringBeforeLast('.'))
                copy.mayHaveNews(store.treeUri, file.size, file.modified, transcript?.size, transcript?.modified, audio = true, starred)
            }.mapTo(nodes) { it.node }
        }

        /** The title and transcript for the watch when it does not have them as they are now. */
        private fun textMessage(store: NoteStore, copies: WatchCopies, copy: WatchCopy, transcript: NoteStore.Entry?, mirrored: Boolean, stars: Stars): Message? {
            val base = copy.name.substringBeforeLast('.')
            // The title is part of the name, the text is the transcript file: while neither changed, the payload is the one
            // worked out before. (A provider that gives no time for a file cannot say so.)
            val starred = stars.isStarred(base)
            val stamp = copy.textStampOf(transcript?.size, transcript?.modified, starred)
            val unchanged = stamp == copy.textStamp && transcript?.modified != 0L
            if (unchanged && copy.textWant.equals(copy.textSha, ignoreCase = true)) return null
            val title = if (NoteNaming.isAlreadyNamed(base)) NoteNaming.titleOf(base) else ""
            // A listed transcript that cannot be read is not a deletion. Retry it without clearing the watch.
            val text = if (transcript == null) "" else runCatching { store.transcriptBytes(transcript.file) }
                .getOrNull()?.toString(Charsets.UTF_8)?.removePrefix("\uFEFF")?.trim() ?: return null
            val payload = if (mirrored) WearReplace.textPayload(copy.id, title, text, copy.started, copy.durationMs, starred)
            else WearReplace.textPayload(copy.id, title, text, starred = starred)
            // Nothing to say yet; once something was sent, its removal is news too. A watch that lists everything is told
            // of the recording itself, also while it has neither title nor transcript.
            val want = if (!mirrored && !starred && title.isEmpty() && text.isEmpty() && copy.textSha.isEmpty()) "" else sha256(payload)
            if (stamp != copy.textStamp || want != copy.textWant) copies.textSeen(copy.id, stamp, want)
            return if (want.equals(copy.textSha, ignoreCase = true)) null else Message(copy.node, WearReplace.TEXT_PATH, payload)
        }

        private fun isRecording(name: String) = name.substringAfterLast('.', "").lowercase() in NoteStore.AUDIO_EXTENSIONS

        private val lengths by lazy(LazyThreadSafetyMode.NONE) { AudioInfoCache(applicationContext) }

        /**
         * How long a recording is: what the app's list has read for the file as it is now, otherwise read from the file. A
         * first "Full sync" asks this for every recording of the folder, while nothing else may work on the recordings.
         */
        private fun durationOf(file: NoteStore.Entry): Long = lengths.durationOf(file.file.uri, file.modified) ?: durationOf(file.file)

        private fun durationOf(file: androidx.documentfile.provider.DocumentFile): Long {
            val retriever = MediaMetadataRetriever()
            return try {
                retriever.setDataSource(applicationContext, file.uri)
                retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0L
            } catch (e: RuntimeException) {
                0L
            } finally {
                runCatching { retriever.release() }
            }
        }

        private fun sha256(text: String) =
            MessageDigest.getInstance("SHA-256").digest(text.toByteArray(Charsets.UTF_8)).joinToString("") { "%02x".format(it) }
    }

    /** The watches in reach whose app takes what this sends (it declares [WearReplace.WATCH_CAPABILITY]). */
    private fun watches(context: Context, capability: String = WearReplace.WATCH_CAPABILITY): Set<String> =
        Tasks.await(
            Wearable.getCapabilityClient(context).getCapability(capability, CapabilityClient.FILTER_REACHABLE),
            10, TimeUnit.SECONDS,
        ).nodes.mapTo(HashSet<String>()) { it.id }

    private fun send(context: Context, node: String, path: String, data: ByteArray) {
        Tasks.await(Wearable.getMessageClient(context).sendMessage(node, path, data))
    }

    /**
     * The watch has the recording [id] and wants the new audio. [asked]: the watch lists it without audio ("Full sync") and
     * the user is playing it, so it goes whatever the option says and whatever the watch held before. Blocks: call from the
     * listener service.
     */
    fun deliver(context: Context, id: String, asked: Boolean = false) {
        synchronized(sending) { if (!sending.add(id)) return }
        TransferWorker.awake(context) { sendAudio(context, id, asked) }
    }

    private fun sendAudio(context: Context, id: String, asked: Boolean) {
        try {
            val settings = settings(context)
            if (!settings.folderSet) return
            val store = NoteStore(context, settings.folderUri).takeIf { it.available } ?: return
            val tmp = File.createTempFile("watch-", ".m4a", context.cacheDir)
            try {
                val copy = runBlocking {
                    withTimeoutOrNull(30_000) {
                        WearProcessWorker.processLock.withLock {
                            val current = WatchCopies(context).get(id)?.takeIf { it.inFolder(store.treeUri) } ?: return@withLock null
                            val file = store.find(current.name) ?: return@withLock null
                            store.copyOut(file, tmp)
                            current
                        }
                    }
                } ?: return
                val sha = AudioEdits.sha256(tmp)
                if (!asked && sha.equals(copy.sha, ignoreCase = true)) return
                val header = WearReplace.header(id, tmp.length(), sha, durationOf(tmp))
                val channels = Wearable.getChannelClient(context)
                val channel = Tasks.await(channels.openChannel(copy.node, WearReplace.PATH))
                try {
                    Tasks.await(channels.getOutputStream(channel)).use { out ->
                        out.write((header + "\n").toByteArray(Charsets.UTF_8))
                        tmp.inputStream().use { it.copyTo(out) }
                        out.flush()
                    }
                } finally {
                    Tasks.await(channels.close(channel))
                }
            } finally {
                tmp.delete()
            }
        } catch (e: Exception) {
            Log.w(TAG, "Sending a recording to the watch failed: ${e.message}")
        } finally {
            synchronized(sending) { sending.remove(id) }
        }
    }

    private fun durationOf(file: File): Long {
        val retriever = MediaMetadataRetriever()
        return try {
            retriever.setDataSource(file.absolutePath)
            retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0L
        } catch (e: RuntimeException) {
            0L
        } finally {
            runCatching { retriever.release() }
        }
    }
}
