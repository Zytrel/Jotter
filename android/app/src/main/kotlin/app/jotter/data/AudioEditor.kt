package app.jotter.data

import android.content.Context
import app.jotter.R
import app.jotter.audio.AudioCodec
import app.jotter.audio.PcmTrack
import app.jotter.core.PcmSource
import app.jotter.core.AudioAnalysis
import app.jotter.core.AudioAnalyzer
import app.jotter.core.AudioEditFilter
import app.jotter.core.AudioFlags
import app.jotter.core.AudioProps
import app.jotter.core.AudioWork
import app.jotter.core.Denoised
import app.jotter.core.Loudness
import app.jotter.core.LongAudio
import app.jotter.core.MeasuredAudio
import app.jotter.core.PhantomText
import app.jotter.core.SilenceTrim
import app.jotter.core.ThumpGains
import java.io.File
import java.security.MessageDigest
import org.json.JSONObject

/** The audio actions of the note view; all but removing noise are those of the Windows app. */
enum class AudioAction { Declick, Denoise, Normalize, Trim }

/**
 * What Jotter did to one version of a recording (the "receipt" of the Windows app), kept by the SHA-256 of that version, so it
 * survives renames and Drive round trips. [original] is the name of the untouched copy in the Backup folder (null when there is
 * none on this phone), [originalDigest] the SHA-256 of that original (also known when another device keeps it); [pristine]
 * means the audio is still the recording as it was made (nothing changed yet), so a backup of it is the original.
 */
data class AudioEdit(val flags: AudioFlags, val original: String?, val originalDigest: String?, val pristine: Boolean = false)

/**
 * What the last Drive sync knows about a file's audio: the [letters] of what was done to it (on any device), the digest of the
 * untouched [origin]al it was made from, and the [sha256] of the content this is about ("" = unknown, state from an older version).
 */
data class SyncedAudio(val letters: String, val origin: String = "", val sha256: String = "")

/** The receipts on this phone. The backup's name never leaves it; Drive gets the flags and the digests. */
class AudioEdits(context: Context) {
    private val prefs = context.getSharedPreferences("jotter_audio_edits", Context.MODE_PRIVATE)
    private val measured = context.getSharedPreferences("jotter_audio_analysis", Context.MODE_PRIVATE)

    private fun parse(text: String): AudioEdit? = runCatching {
        val o = JSONObject(text)
        AudioEdit(
            AudioFlags.parse(o.optString("flags")),
            o.optString("original").takeIf { it.isNotEmpty() },
            o.optString("originalDigest").takeIf { it.isNotEmpty() },
            o.optBoolean("pristine"),
        )
    }.getOrNull()

    fun get(digest: String): AudioEdit? = prefs.getString(digest.uppercase(), null)?.let { parse(it) }

    fun put(digest: String, edit: AudioEdit) {
        val o = JSONObject().put("flags", edit.flags.letters).put("original", edit.original.orEmpty())
            .put("originalDigest", edit.originalDigest.orEmpty()).put("pristine", edit.pristine)
        prefs.edit().putString(digest.uppercase(), o.toString()).apply()
    }

    /**
     * The name of the backup that holds the original with this digest, from any receipt: so the original is found again when
     * another device edited the recording further (its new version has no receipt here, only the original's digest from Drive).
     */
    fun backupOf(originalDigest: String): String? = prefs.all.asSequence()
        .filter { (key, value) -> !key.startsWith("_") && value is String }
        .mapNotNull { (_, value) -> parse(value as String) }
        .firstOrNull { it.original != null && it.originalDigest.equals(originalDigest, ignoreCase = true) }?.original

    /** Recordings already looked at by the automatic processing, by name, size and time (saves hashing them on every refresh). */
    fun seen(stamp: String) = prefs.getStringSet(SEEN, emptySet())!!.contains(stamp)

    fun markSeen(stamp: String) {
        val set = prefs.getStringSet(SEEN, emptySet())!!.toMutableSet()
        if (set.size > 500) set.clear()
        set += stamp
        prefs.edit().putStringSet(SEEN, set).apply()
    }

    // --- What was measured, so opening a note again does not decode the whole recording again ---

    /** The digest of this [recording] ([AudioWork.recording]), if it was read before. */
    fun digestOf(recording: String): String? = measured.getString(MeasuredAudio.recordingKey(recording), null)

    /** The same without opening the file; see [MeasuredAudio.likelyDigest]. */
    fun likelyDigestOf(version: String): String? = MeasuredAudio.likelyDigest(measured.all, version)

    fun analysisOf(digest: String, declick: Boolean): AudioAnalysis? = measured.getString(MeasuredAudio.numbersKey(digest, declick), null)?.let { text ->
        runCatching {
            val p = text.split(';')
            val keep = if (p[2].isEmpty()) null else p[2].toDouble() to p[3].toDouble()
            AudioAnalysis(p[0].toDouble(), keep, p[4].toInt(), p[1].toDouble())
        }.getOrNull()
    }

    fun remember(recording: String, digest: String, declick: Boolean, a: AudioAnalysis) {
        val text = listOf(a.gain, a.gainTrimmed, a.keep?.first ?: "", a.keep?.second ?: "", a.thumps).joinToString(";")
        measured.edit().putString(MeasuredAudio.recordingKey(recording), digest).putString(MeasuredAudio.numbersKey(digest, declick), text).apply()
    }

    /** Forgets what was measured about recordings that are gone or have changed; [notes] is the whole folder. */
    fun keepOnly(notes: List<Note>) {
        val gone = MeasuredAudio.obsolete(measured.all, notes.mapNotNull { it.audioVersion })
        if (gone.isNotEmpty()) measured.edit().apply { gone.forEach(::remove) }.apply()
    }

    companion object {
        private const val SEEN = "_seen"

        fun sha256(file: File): String = file.inputStream().use(::sha256)

        fun sha256(input: java.io.InputStream): String = digest(input).joinToString("") { "%02X".format(it) }

        /** The SHA-256 of what [input] still holds. Whoever opened it closes it. */
        fun digest(input: java.io.InputStream): ByteArray {
            val sha = MessageDigest.getInstance("SHA-256")
            val buffer = ByteArray(1 shl 16)
            while (true) {
                val n = input.read(buffer)
                if (n < 0) break
                sha.update(buffer, 0, n)
            }
            return sha.digest()
        }
    }
}

/**
 * The state of a note's audio for the note view: what was done ([edit], null = nothing known), what each action would do
 * ([analysis]) and whether the untouched original is in the Backup folder right now ([originalHere]).
 */
data class NoteAudio(val digest: String, val analysis: AudioAnalysis, val edit: AudioEdit?, val originalHere: Boolean = false) {
    /** Once a receipt exists only it counts; without one a recording already at the target loudness counts as normalized. */
    val normalized get() = edit?.flags?.normalized ?: (analysis.gain == 1.0)
    val trimmed get() = edit?.flags?.trimmed == true
    val declicked get() = edit?.flags?.declicked == true
    val denoised get() = edit?.flags?.denoised == true
    /** Restore is only offered while the original really is there (backups can be pruned or deleted). */
    val canRestore get() = originalHere && edit?.flags?.any == true

    /** Whether the note view offers [action] as a link (not done yet and there is something to do). */
    fun offers(action: AudioAction) = when (action) {
        AudioAction.Declick -> !declicked && analysis.thumps > 0
        AudioAction.Denoise -> !denoised
        AudioAction.Normalize -> !normalized
        AudioAction.Trim -> !trimmed && analysis.keep != null
    }
}

/**
 * De-click, normalize and trim for recordings in the audio folder, with the rules of the Windows app (Jotter.Core in both apps).
 * Only .m4a recordings are edited (AAC in, AAC out). Every call blocks: use a background dispatcher.
 *
 * While the untouched original is in the Backup folder, an edit starts from it and applies everything done so far plus the new
 * step in one go: the audio is compressed once instead of once per step, and the result is the same in whatever order (and on
 * whichever device) the steps were asked for.
 */
class AudioEditor(private val context: Context, private val store: NoteStore) {
    private val edits = AudioEdits(context)

    private class Work(val dir: File) : AutoCloseable {
        val source = File(dir, "source.m4a")
        val original = File(dir, "original.m4a")
        val pcm = File(dir, "audio.pcm")
        val encoded = File(dir, "edited.m4a")
        override fun close() { dir.deleteRecursively() }
    }

    private fun work(): Work = Work(File(context.cacheDir, "audio-edit-" + System.nanoTime()).apply { mkdirs() })

    private val audioWork = AudioWork(store.treeUri)

    private fun stampOf(note: Note) =
        audioWork.stamp(note.fileName, note.size.takeIf { it > 0 } ?: note.audio.length(), note.modifiedAt)

    /** Copies the recording into [w] and returns its digest. */
    private fun read(note: Note, w: Work): String {
        store.copyOut(note.audio, w.source)
        return AudioEdits.sha256(w.source)
    }

    /**
     * What is known about this content: the receipt of this phone together with what Drive says other devices did to the very
     * same audio. Drive's state only counts for the content it was written for: the file may have changed here since.
     */
    private fun editOf(digest: String, drive: SyncedAudio?): AudioEdit? {
        val own = edits.get(digest)
        val theirs = drive?.takeIf { if (it.sha256.isEmpty()) own == null else it.sha256.equals(digest, ignoreCase = true) }
        val other = AudioFlags.parse(theirs?.letters.orEmpty())
        if (own == null && !other.any) return null
        val flags = AudioFlags(
            own?.flags?.normalized == true || other.normalized, own?.flags?.trimmed == true || other.trimmed, own?.flags?.declicked == true || other.declicked,
            own?.flags?.denoised == true || other.denoised,
        )
        val origin = own?.originalDigest ?: theirs?.origin?.takeIf { other.any && it.isNotEmpty() }
        val original = own?.original ?: origin?.let { edits.backupOf(it) }
        // Another device that only recorded states sends the digest of the audio itself as its origin: the audio is still as it
        // was made, so the first real edit here keeps a copy of it.
        val untouched = own?.pristine ?: theirs?.origin.equals(digest, ignoreCase = true)
        return AudioEdit(flags, original, origin, pristine = untouched)
    }

    /** The untouched original as a private copy in [w]; null when it is not on this phone, or no longer what it was. */
    private fun originalOf(edit: AudioEdit?, w: Work): File? {
        val name = edit?.original ?: return null
        val digest = edit.originalDigest ?: return null
        val copy = store.findBackup(name) ?: return null
        store.copyOut(copy, w.original)
        return w.original.takeIf { AudioEdits.sha256(it).equals(digest, ignoreCase = true) }
    }

    /**
     * What [analyze] will most likely say, from what was remembered and without opening a file: quick enough for the moment a note
     * is opened. Null when the recording was not measured yet. Only for a note whose [Note.audioVersion] no other note has:
     * [analyze] looks into the file and tells them apart. That the original is still in the Backup folder is taken for granted.
     */
    fun known(note: Note, declick: Boolean, drive: SyncedAudio?): NoteAudio? {
        if (!editable(note)) return null
        val digest = note.audioVersion?.let { edits.likelyDigestOf(it) } ?: return null
        val analysis = edits.analysisOf(digest, declick) ?: return null
        val edit = editOf(digest, drive)
        return NoteAudio(digest, analysis, edit, originalHere = edit?.original != null && edit.flags.any)
    }

    /**
     * Measures the note (thumps, gain, part to keep, with the thumps turned down when [declick]); null when cancelled or not
     * editable. A recording that was measured before is not decoded again.
     */
    fun analyze(note: Note, declick: Boolean, drive: SyncedAudio?, cancelled: () -> Boolean): NoteAudio? {
        if (!editable(note)) return null
        val version = note.audioVersion
        val recording = version?.let { v -> store.openAudio(note)?.let { AudioWork.recording(v, it) } }
        var digest = recording?.let { edits.digestOf(it) }
        var analysis = digest?.let { edits.analysisOf(it, declick) }
        if (digest == null || analysis == null) {
            work().use { w ->
                val read = read(note, w)
                analysis = edits.analysisOf(read, declick)   // the same audio under a new name
                if (analysis == null) {
                    val pcm = AudioCodec.decode(w.source, w.pcm, cancelled)
                    val thumps = AudioAnalyzer.findThumps(pcm, cancelled)
                    if (cancelled()) return null
                    val measured = AudioAnalyzer.analyze(pcm, if (declick) thumps else null, cancelled) ?: return null
                    analysis = measured.copy(thumps = thumps?.count ?: 0)
                }
                if (version != null) edits.remember(AudioWork.recording(version, w.source.inputStream()), read, declick, analysis!!)
                digest = read
            }
        }
        val edit = editOf(digest!!, drive)
        val originalHere = edit?.original != null && edit.flags.any && store.findBackup(edit.original) != null
        return NoteAudio(digest!!, analysis!!, edit, originalHere)
    }

    /** The decoded sound of a recording, for as long as [use] runs. */
    fun <T> withSound(note: Note, rememberAudio: ((String) -> Unit)?, use: (PcmSource) -> T): T = work().use { w ->
        store.copyOut(note.audio, w.source)
        rememberAudio?.invoke(AudioEdits.sha256(w.source))
        use(AudioCodec.decode(w.source, w.pcm))
    }

    /** Whether something in the recording could be a word ([PhantomText.hasSound]); true when it cannot be decoded. */
    fun hasSound(note: Note): Boolean = runCatching {
        work().use { w ->
            store.copyOut(note.audio, w.source)
            PhantomText.hasSound(AudioAnalyzer.levels(AudioCodec.decode(w.source, w.pcm)))
        }
    }.getOrDefault(true)

    /**
     * Hands a long recording to [send] in pieces that an online service takes in one upload of [maxBytes], in order, and returns
     * what [send] answered. The pieces are cut in pauses ([LongAudio]) and encoded as .m4a in the app's cache; the recording
     * itself is only read.
     */
    fun <T> inPieces(note: Note, maxBytes: Long, rememberAudio: ((String) -> Unit)?, send: (File) -> T): List<T> = work().use { w ->
        store.copyOut(note.audio, w.source)
        rememberAudio?.invoke(AudioEdits.sha256(w.source))
        val pcm = AudioCodec.decode(w.source, w.pcm)
        val windowFrames = maxOf(1, (pcm.sampleRate * SilenceTrim.WINDOW).toInt())
        val window = windowFrames.toDouble() / pcm.sampleRate
        // The encoder does not hold its bitrate exactly: a piece is planned at 60 % of the limit.
        val seconds = minOf(LongAudio.MAX_SECONDS.toLong(), maxBytes * 6 / 10 * 8 / AudioCodec.bitRateFor(pcm)).toInt()
        val cuts = LongAudio.cuts(AudioAnalyzer.levels(pcm), (seconds / window).toInt(), (LongAudio.SEARCH_SECONDS / window).toInt())
        val ends = cuts.map { it * window } + 1e9   // the last piece runs to the end
        var from = 0.0
        ends.map { to ->
            w.encoded.delete()
            AudioCodec.encodeM4a(pcm, AudioEditFilter(pcm.channels, pcm.sampleRate, null, 1.0, from to to), w.encoded)
            from = to
            send(w.encoded)
        }
    }

    /**
     * Runs one action of the note view, as in the Windows app: with [declickSetting] on, Normalize and Trim turn the thumps down
     * first, De-click does only that. [expected] is the content the view showed: a changed file is not edited. The untouched
     * original goes to the Backup folder first (when [backup] and there is none yet), so Restore can bring it back.
     */
    fun edit(note: Note, action: AudioAction, declickSetting: Boolean, backup: Boolean, drive: SyncedAudio?, expected: String) {
        work().use { w ->
            val digest = read(note, w)
            if (digest != expected) error(context.getString(R.string.audio_error_changed))
            val edit = editOf(digest, drive)
            val flags = edit?.flags ?: AudioFlags()
            val steps = AudioFlags(
                normalized = action == AudioAction.Normalize, trimmed = action == AudioAction.Trim,
                declicked = action == AudioAction.Declick || (declickSetting && !flags.declicked),
                denoised = action == AudioAction.Denoise,
            )
            val a = prepare(w, edit, steps)
            // Each action changes only its own state: a trim keeps "normalized" even when it shifts the loudness.
            val normalized = action == AudioAction.Normalize || flags.normalized || (action == AudioAction.Trim && edit == null && a.analysis.gain == 1.0)
            val next = AudioFlags(normalized, flags.trimmed || a.keep != null, flags.declicked || steps.declicked, flags.denoised || steps.denoised)
            commit(note, w, digest, a, edit, next, backup)
        }
    }

    /** Whether [autoProcess] has already looked at the recording under its present name. */
    fun seen(note: Note) = edits.seen(stampOf(note))

    /**
     * Applies the Processing settings to a new recording (once per content); returns true when the file was changed. What
     * another device did already (Drive says so) is not done a second time: only the missing steps are added.
     *
     * With [again] (Re-transcribe) a recording that was handled before gets the steps that were switched on since. One that the
     * user restored stays as it is, and so does one that could not be brought back afterwards.
     */
    fun autoProcess(note: Note, settings: JotterSettings, drive: SyncedAudio?, again: Boolean = false): Boolean {
        if (!editable(note) || !settings.editsAudio) return false
        val expected = store.owed.digest(note)
        val stamp = stampOf(note)
        if (!again && expected == null && edits.seen(stamp)) return false
        work().use { w ->
            val digest = read(note, w)
            if (!AudioWork.canEdit(note.named, again, expected, digest)) return false
            // A receipt of this phone: handled here before, or restored by the user, who does not want it edited again.
            val own = edits.get(digest)
            if (own != null && !again) { edits.markSeen(stamp); return false }
            if (again && (if (own != null) !own.flags.any && own.original != null else edits.backupOf(digest) != null)) return false
            val edit = editOf(digest, drive)
            val done = edit?.flags ?: AudioFlags()
            val steps = AudioFlags(
                settings.normalizeAudio && !done.normalized, settings.trimSilence && !done.trimmed,
                settings.declickAudio && !done.declicked, settings.denoiseAudio && !done.denoised,
            )
            if (!steps.any) { edits.markSeen(stamp); return false }
            if (again && (if (edit == null || edit.pristine) !settings.backupOriginals else edit.originalDigest == null)) return false
            val a = prepare(w, edit, steps)
            // Repeating only what was done before would encode the same result once more.
            if (again && !(steps.normalized && a.gain != 1.0 || steps.trimmed && a.keep != null || steps.declicked && a.thumps != null || steps.denoised)) return false
            // De-click counts as done once the recording was checked for thumps, also when there were none (as in the Windows
            // app): otherwise the note shows nothing about it after the processing ran.
            val flags = AudioFlags(
                done.normalized || steps.normalized, done.trimmed || a.keep != null,
                done.declicked || steps.declicked, done.denoised || steps.denoised,
            )
            val changed = commit(note, w, digest, a, edit, flags, settings.backupOriginals)
            edits.markSeen(stamp)
            return changed
        }
    }

    /** The decoded audio an edit starts from and what it does to it. */
    private class Prepared(
        val pcm: PcmTrack, val analysis: AudioAnalysis, val thumps: ThumpGains?, val gain: Double, val keep: Pair<Double, Double>?,
        val denoise: Boolean,
    )

    /**
     * Decodes what the edit starts from and measures it: the untouched original when it is here (then everything done so far
     * is applied again together with the new [steps]), otherwise the recording as it is now (then only the new steps).
     */
    private fun prepare(w: Work, edit: AudioEdit?, steps: AudioFlags): Prepared {
        val done = edit?.flags ?: AudioFlags()
        val original = if (done.any) originalOf(edit, w) else null
        val all = if (original == null) steps
            else AudioFlags(
                steps.normalized || done.normalized, steps.trimmed || done.trimmed,
                steps.declicked || done.declicked, steps.denoised || done.denoised,
            )
        val pcm = AudioCodec.decode(original ?: w.source, w.pcm) { false }
        val thumps = if (all.declicked) AudioAnalyzer.findThumps(pcm) else null
        val sound = if (all.denoised) Denoised(pcm) else pcm
        val maxGain = if (all.denoised || done.denoised) Loudness.MAX_GAIN_DENOISED else Loudness.MAX_GAIN
        val a = AudioAnalyzer.analyze(sound, thumps, maxGain = maxGain)!!
        val keep = if (all.trimmed) a.keep else null
        return Prepared(PcmTrack(sound, pcm.bitRate), a, thumps, a.gainFor(all.normalized, keep != null), keep, all.denoised)
    }

    /** Encodes the edit (if there is anything to change) and writes the receipt for the result. Returns whether the audio changed. */
    private fun commit(note: Note, w: Work, digest: String, a: Prepared, edit: AudioEdit?, flags: AudioFlags, backup: Boolean): Boolean {
        if (!a.denoise && a.thumps == null && a.gain == 1.0 && a.keep == null) {
            // Nothing to encode (already at the target loudness, no thumps): only the state is recorded. The file is written
            // again unchanged, so a Drive sync notices it and uploads it with its new mark.
            val unchanged = edit == null || edit.pristine
            edits.put(digest, AudioEdit(flags, edit?.original, edit?.originalDigest, pristine = unchanged))
            if (flags != edit?.flags && flags.any) store.replaceAudio(note, w.source, previous = w.source)
            return false
        }
        AudioCodec.encodeM4a(a.pcm, AudioEditFilter(a.pcm.sound.channels, a.pcm.sound.sampleRate, a.thumps, a.gain, a.keep), w.encoded)
        // The first edit keeps the recording as it was made; later edits reuse that copy instead of saving an edited version.
        var original = edit?.original
        var originalDigest = edit?.originalDigest
        if (original == null && backup && (edit == null || edit.pristine)) {
            original = store.backup(note)
            originalDigest = digest
        }
        val newDigest = AudioEdits.sha256(w.encoded)
        // Receipt first: if the app dies while the file is written, the interrupted write is finished later (see NoteStore.put)
        // and the result must be known then.
        edits.put(newDigest, AudioEdit(flags, original, originalDigest))
        store.replaceAudio(note, w.encoded, previous = w.source)
        return true
    }

    /** Puts the original from the Backup folder back. The restored file offers every action again and keeps the link to its backup. */
    fun restore(note: Note, expected: String, drive: SyncedAudio?) {
        work().use { w ->
            val digest = read(note, w)
            if (digest != expected) error(context.getString(R.string.audio_error_changed))
            val edit = editOf(digest, drive)
            val original = edit?.original ?: error(context.getString(R.string.audio_error_no_original))
            val origin = edit.originalDigest ?: error(context.getString(R.string.audio_error_no_original))
            val copy = store.findBackup(original) ?: error(context.getString(R.string.audio_error_original_gone, original))
            store.copyOut(copy, w.original)
            if (!AudioEdits.sha256(w.original).equals(origin, ignoreCase = true)) error(context.getString(R.string.audio_error_original_changed))
            edits.put(origin, AudioEdit(AudioFlags(), original, origin, pristine = true))
            store.replaceAudio(note, w.original, previous = w.source)
        }
    }

    /** The untouched original of the edited recording [name] in the Backup folder, when this phone has it (Drive keeps it as a version, see DriveSync). */
    fun originalFileOf(name: String): androidx.documentfile.provider.DocumentFile? {
        val origin = markOf(name)?.origin ?: return null
        return edits.backupOf(origin)?.let { store.findBackup(it) }
    }

    /** True when the untouched original with this SHA-256 is in the Backup folder. */
    fun hasOriginal(origin: String): Boolean = edits.backupOf(origin)?.let { store.findBackup(it) } != null

    /**
     * Takes what [writer] gives (fetched from Drive) as the untouched original of the recording [name] when its SHA-256 is
     * [origin]: it goes into the Backup folder, and every recording made from it finds it there, so Restore works here although
     * another device made the edit.
     */
    fun adoptOriginal(name: String, origin: String, writer: (java.io.OutputStream) -> Unit): Boolean {
        work().use { w ->
            w.original.outputStream().use(writer)
            val digest = AudioEdits.sha256(w.original).uppercase()
            if (!digest.equals(origin, ignoreCase = true)) return false
            val backup = store.backupFrom(w.original, name)
            val own = edits.get(digest)
            edits.put(digest, own?.copy(original = backup, originalDigest = digest) ?: AudioEdit(AudioFlags(), backup, digest, pristine = true))
            return true
        }
    }

    /**
     * The Drive properties of a file in the audio folder that Jotter edited: what was done, and the digest of the original
     * (also when another device keeps that original: it finds it again by this digest).
     */
    fun markOf(name: String): AudioProps? {
        if (!name.endsWith(".m4a", ignoreCase = true)) return null
        val file = store.find(name) ?: return null
        work().use { w ->
            store.copyOut(file, w.source)
            val digest = AudioEdits.sha256(w.source)
            val edit = edits.get(digest) ?: return null
            // Audio that only got a state (nothing was encoded) is still its own original: its own digest as the origin tells the
            // other devices so.
            val origin = edit.originalDigest ?: digest.takeIf { edit.pristine }
            return AudioFlags.mark(edit.flags, digest)?.let { AudioProps(it, origin) }
        }
    }

    companion object {
        fun editable(note: Note) = editable(note.fileName)
        fun editable(fileName: String) = fileName.endsWith(".m4a")
    }
}
