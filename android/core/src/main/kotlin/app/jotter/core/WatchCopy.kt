package app.jotter.core

/** A recording on one watch, linked to the phone's inbox or to one audio folder and file name. */
data class WatchCopy(
    val id: String, val node: String, val name: String, val sha: String, val stamp: String, val at: Long, val pending: Boolean,
    val textSha: String = "", val fileSha: String = "", val textStamp: String = "", val textWant: String = "",
    val folder: String = "",
    /** The file that last failed the check of an entry without a folder ([missKey]). */
    val miss: String = "",
    /**
     * When a person deleted the recording here (0: it is there). All that is left to do for it is to tell the watch, so that its
     * copy goes too; it belongs to no file any more.
     */
    val deleted: Long = 0,
) {
    val isDeleted get() = deleted != 0L

    fun inFolder(uri: String) = !pending && !isDeleted && folder.isNotEmpty() && folder == uri

    /** Linked to [uri], or an older entry that may still turn out to belong to it. */
    fun mayBeIn(uri: String) = !pending && !isDeleted && (folder.isEmpty() || inFolder(uri))

    /** A watch that never answers (an older watch app) is not told for ever. */
    fun deletionExpired(now: Long) = isDeleted && now - deleted > DELETION_KEPT_MS

    /** The deleted file of [uri] is back under its name [file]. */
    fun wasDeletedAs(uri: String, file: String) = isDeleted && folder == uri && name == file

    /** After a rename in [uri]. An entry without a folder keeps its last known phone audio: it still has to prove itself. */
    fun renamedTo(uri: String, to: String) =
        copy(name = to, stamp = "", fileSha = if (inFolder(uri)) "" else fileSha)

    /** The file that did not match, so that it is not read again while unchanged; empty when the provider gives no time. */
    fun missKey(uri: String, size: Long, modified: Long) = if (modified > 0) "$uri|$name|$size|$modified" else ""

    /** Older entries have no folder. Never attach one by file name or timestamp alone. */
    fun verifiedIn(uri: String, digest: () -> String): WatchCopy? {
        if (pending || uri.isEmpty()) return null
        if (folder.isNotEmpty()) return takeIf { inFolder(uri) }
        val actual = digest()
        if (actual.isEmpty() || (!actual.equals(sha, true) && !actual.equals(fileSha, true))) return null
        return copy(folder = uri, stamp = "", textStamp = "")
    }

    /** What a look compares title and transcript with: the name carries the title, the transcript file (null: none) its size and time. */
    fun textStampOf(transcriptSize: Long?, transcriptModified: Long?) = "$name|$transcriptSize|$transcriptModified"

    /**
     * Whether a look can have anything for the watch, told from the folder listing alone: the audio file ([size], [modified]),
     * its transcript, and with [audio] the edited audio that goes back. False: the watch has what is here, so the phone does not
     * get in touch with it.
     */
    fun mayHaveNews(uri: String, size: Long, modified: Long, transcriptSize: Long?, transcriptModified: Long?, audio: Boolean): Boolean {
        if (!mayBeIn(uri)) return false
        // An older entry is matched to its file first, unless this very file failed that before.
        if (folder.isEmpty()) return missKey(uri, size, modified).let { it.isEmpty() || it != miss }
        // A provider that gives no time for the transcript cannot say that it is unchanged.
        if (textStampOf(transcriptSize, transcriptModified) != textStamp || transcriptModified == 0L) return true
        if (!textWant.equals(textSha, ignoreCase = true)) return true
        return audio && cachedAudio(size, modified)?.equals(sha, ignoreCase = true) != true
    }

    /** A provider without a modification time cannot identify a same-size edit. */
    fun cachedAudio(size: Long, modified: Long): String? =
        fileSha.takeIf { modified > 0 && stamp == "$size|$modified" && it.isNotEmpty() }

    companion object {
        const val DELETION_KEPT_MS = 30L * 24 * 60 * 60 * 1000
    }
}
