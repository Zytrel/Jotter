package app.jotter.data

import android.content.Context
import app.jotter.audio.AudioCodec
import app.jotter.audio.PcmFile
import app.jotter.core.AudioAnalysis
import app.jotter.core.AudioAnalyzer
import app.jotter.core.AudioEditFilter
import app.jotter.core.AudioFlags
import app.jotter.core.ThumpGains
import java.io.File
import java.security.MessageDigest
import org.json.JSONObject

/** The three audio actions of the note view, as in the Windows app. */
enum class AudioAction { Declick, Normalize, Trim }

/**
 * What Jotter did to one version of a recording (the "receipt" of the Windows app), kept by the SHA-256 of that version, so it
 * survives renames and Drive round trips. [original] is the name of the untouched copy in the Backup folder (null when there is
 * none); [pristine] means the audio is still the recording as it was made (nothing changed yet), so a backup of it is the original.
 */
data class AudioEdit(val flags: AudioFlags, val original: String?, val originalDigest: String?, val pristine: Boolean = false)

/** The receipts on this phone. The backup name and the original's digest never leave it; Drive only gets the flags and the digest. */
class AudioEdits(context: Context) {
    private val prefs = context.getSharedPreferences("jotter_audio_edits", Context.MODE_PRIVATE)

    fun get(digest: String): AudioEdit? = prefs.getString(digest.uppercase(), null)?.let { text ->
        runCatching {
            val o = JSONObject(text)
            AudioEdit(
                AudioFlags.parse(o.optString("flags")),
                o.optString("original").takeIf { it.isNotEmpty() },
                o.optString("originalDigest").takeIf { it.isNotEmpty() },
                o.optBoolean("pristine"),
            )
        }.getOrNull()
    }

    fun put(digest: String, edit: AudioEdit) {
        val o = JSONObject().put("flags", edit.flags.letters).put("original", edit.original.orEmpty())
            .put("originalDigest", edit.originalDigest.orEmpty()).put("pristine", edit.pristine)
        prefs.edit().putString(digest.uppercase(), o.toString()).apply()
    }

    /** The Drive mark of a file with this content, or null when Jotter did not edit it. */
    fun mark(digest: String): String? = get(digest)?.let { AudioFlags.mark(it.flags, digest) }

    /** Recordings already looked at by the automatic processing, by name, size and time (saves hashing them on every refresh). */
    fun seen(stamp: String) = prefs.getStringSet(SEEN, emptySet())!!.contains(stamp)

    fun markSeen(stamp: String) {
        val set = prefs.getStringSet(SEEN, emptySet())!!.toMutableSet()
        if (set.size > 500) set.clear()
        set += stamp
        prefs.edit().putStringSet(SEEN, set).apply()
    }

    companion object {
        private const val SEEN = "_seen"

        fun sha256(file: File): String {
            val sha = MessageDigest.getInstance("SHA-256")
            file.inputStream().use { input ->
                val buffer = ByteArray(1 shl 16)
                while (true) {
                    val n = input.read(buffer)
                    if (n < 0) break
                    sha.update(buffer, 0, n)
                }
            }
            return sha.digest().joinToString("") { "%02X".format(it) }
        }
    }
}

/** The state of a note's audio for the note view: what was done ([edit], null = nothing known) and what each action would do ([analysis]). */
data class NoteAudio(val digest: String, val analysis: AudioAnalysis, val edit: AudioEdit?) {
    /** Once a receipt exists only it counts; without one a recording already at the target loudness counts as normalized. */
    val normalized get() = edit?.flags?.normalized ?: (analysis.gain == 1.0)
    val trimmed get() = edit?.flags?.trimmed == true
    val declicked get() = edit?.flags?.declicked == true
    val canRestore get() = edit?.original != null && edit.flags.any

    /** Whether the note view offers [action] as a link (not done yet and there is something to do). */
    fun offers(action: AudioAction) = when (action) {
        AudioAction.Declick -> !declicked && analysis.thumps > 0
        AudioAction.Normalize -> !normalized
        AudioAction.Trim -> !trimmed && analysis.keep != null
    }
}

/**
 * De-click, normalize and trim for recordings in the audio folder, with the rules of the Windows app (Jotter.Core in both apps).
 * Only .m4a recordings are edited (AAC in, AAC out). Every call blocks: use a background dispatcher.
 */
class AudioEditor(private val context: Context, private val store: NoteStore) {
    private val edits = AudioEdits(context)

    private class Work(val dir: File) : AutoCloseable {
        val source = File(dir, "source.m4a")
        val pcm = File(dir, "audio.pcm")
        val encoded = File(dir, "edited.m4a")
        override fun close() { dir.deleteRecursively() }
    }

    private fun work(): Work = Work(File(context.cacheDir, "audio-edit-" + System.nanoTime()).apply { mkdirs() })

    private fun decode(note: Note, w: Work, cancelled: () -> Boolean): Pair<String, PcmFile> {
        store.copyOut(note.audio, w.source)
        val digest = AudioEdits.sha256(w.source)
        return digest to AudioCodec.decode(w.source, w.pcm, cancelled)
    }

    /** The receipt, or the flags another device put on Drive ([driveMark], letters only) for this content. */
    private fun editOf(digest: String, driveMark: String) =
        edits.get(digest) ?: driveMark.takeIf { it.isNotEmpty() }?.let { AudioEdit(AudioFlags.parse(it), null, null) }

    /** Measures the note (thumps, gain, part to keep, with the thumps turned down when [declick]); null when cancelled or not editable. */
    fun analyze(note: Note, declick: Boolean, driveMark: String, cancelled: () -> Boolean): NoteAudio? {
        if (!editable(note)) return null
        work().use { w ->
            val (digest, pcm) = decode(note, w, cancelled)
            val thumps = AudioAnalyzer.findThumps(pcm, cancelled) ?: if (cancelled()) return null else null
            val analysis = AudioAnalyzer.analyze(pcm, if (declick) thumps else null, cancelled) ?: return null
            return NoteAudio(digest, analysis.copy(thumps = thumps?.count ?: 0), editOf(digest, driveMark))
        }
    }

    /**
     * Runs one action of the note view, as in the Windows app: with [declickSetting] on, Normalize and Trim turn the thumps down
     * first, De-click does only that. [expected] is the content the view showed: a changed file is not edited. The untouched
     * original goes to the Backup folder first (when [backup] and there is none yet), so Restore can bring it back.
     */
    fun edit(note: Note, action: AudioAction, declickSetting: Boolean, backup: Boolean, driveMark: String, expected: String) {
        work().use { w ->
            val (digest, pcm) = decode(note, w) { false }
            if (digest != expected) error("The recording changed. Open it again.")
            val edit = editOf(digest, driveMark)
            val flags = edit?.flags ?: AudioFlags()
            val declick = action == AudioAction.Declick || (declickSetting && !flags.declicked)
            val found = AudioAnalyzer.findThumps(pcm)
            val thumps = if (declick) found else null
            val a = AudioAnalyzer.analyze(pcm, thumps)!!
            val gain = if (action == AudioAction.Normalize) a.gain else 1.0
            val keep = if (action == AudioAction.Trim) a.keep else null
            // Each action changes only its own state: a trim keeps "normalized" even when it shifts the loudness.
            val normalized = action == AudioAction.Normalize || flags.normalized || (action == AudioAction.Trim && edit == null && a.gain == 1.0)
            val next = AudioFlags(normalized, flags.trimmed || keep != null, flags.declicked || declick)
            commit(note, w, digest, pcm, edit, thumps, gain, keep, next, backup)
        }
    }

    /** Applies the settings to a new recording (once per content); returns true when the file was changed. */
    fun autoProcess(note: Note, settings: JotterSettings): Boolean {
        if (!editable(note) || !(settings.declickAudio || settings.normalizeAudio || settings.trimSilence)) return false
        val stamp = "${note.fileName}|${note.audio.length()}|${note.modifiedAt}"
        if (edits.seen(stamp)) return false
        work().use { w ->
            val (digest, pcm) = decode(note, w) { false }
            if (edits.get(digest) != null) { edits.markSeen(stamp); return false }
            val thumps = if (settings.declickAudio) AudioAnalyzer.findThumps(pcm) else null
            val a = AudioAnalyzer.analyze(pcm, thumps)!!
            val gain = if (settings.normalizeAudio) a.gain else 1.0
            val keep = if (settings.trimSilence) a.keep else null
            val flags = AudioFlags(settings.normalizeAudio, keep != null, thumps != null)
            val changed = commit(note, w, digest, pcm, null, thumps, gain, keep, flags, settings.backupOriginals)
            edits.markSeen(stamp)
            return changed
        }
    }

    /** Encodes the edit (if there is anything to change) and writes the receipt for the result. Returns whether the audio changed. */
    private fun commit(
        note: Note, w: Work, digest: String, pcm: PcmFile, edit: AudioEdit?,
        thumps: ThumpGains?, gain: Double, keep: Pair<Double, Double>?, flags: AudioFlags, backup: Boolean,
    ): Boolean {
        if (thumps == null && gain == 1.0 && keep == null) {
            // Nothing to encode (already at the target loudness, no thumps): only the state is recorded. The file is written
            // again unchanged, so a Drive sync notices it and uploads it with its new mark.
            val unchanged = edit == null || edit.pristine
            edits.put(digest, AudioEdit(flags, edit?.original, edit?.originalDigest, pristine = unchanged))
            if (flags != edit?.flags && flags.any) store.replaceAudio(note, w.source)
            return false
        }
        AudioCodec.encodeM4a(pcm, AudioEditFilter(pcm.channels, pcm.sampleRate, thumps, gain, keep), w.encoded)
        // The first edit keeps the recording as it was made; later edits reuse that copy instead of saving an edited version.
        var original = edit?.original
        var originalDigest = edit?.originalDigest
        if (original == null && backup && (edit == null || edit.pristine)) {
            original = store.backup(note)
            originalDigest = digest
        }
        val newDigest = AudioEdits.sha256(w.encoded)
        // Receipt first: if writing the file fails half way, the original is still in the Backup folder.
        edits.put(newDigest, AudioEdit(flags, original, originalDigest))
        try {
            store.replaceAudio(note, w.encoded)
        } catch (e: Exception) {
            runCatching { store.replaceAudio(note, w.source) }
            throw e
        }
        return true
    }

    /** Puts the original from the Backup folder back. The restored file offers every action again and keeps the link to its backup. */
    fun restore(note: Note, expected: String) {
        work().use { w ->
            store.copyOut(note.audio, w.source)
            val digest = AudioEdits.sha256(w.source)
            if (digest != expected) error("The recording changed. Open it again.")
            val edit = edits.get(digest)
            val original = edit?.original ?: error("There is no original of this recording.")
            val copy = store.findBackup(original) ?: error("The original \"$original\" is no longer in the Backup folder.")
            store.copyOut(copy, w.encoded)
            if (!AudioEdits.sha256(w.encoded).equals(edit.originalDigest, ignoreCase = true)) error("The original in the Backup folder was changed.")
            edits.put(edit.originalDigest!!, AudioEdit(AudioFlags(), original, edit.originalDigest, pristine = true))
            store.replaceAudio(note, w.encoded)
        }
    }

    /** The Drive mark of a file in the audio folder that Jotter edited; reads the file only when there are receipts. */
    fun markOf(name: String): String? {
        if (!name.endsWith(".m4a", ignoreCase = true)) return null
        val file = store.find(name) ?: return null
        work().use { w ->
            store.copyOut(file, w.source)
            return edits.mark(AudioEdits.sha256(w.source))
        }
    }

    companion object {
        fun editable(note: Note) = note.extension == "m4a"
    }
}
