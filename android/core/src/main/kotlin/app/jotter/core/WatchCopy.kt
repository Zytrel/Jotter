package app.jotter.core

/** A recording on one watch, linked to the phone's inbox or to one audio folder and file name. */
data class WatchCopy(
    val id: String, val node: String, val name: String, val sha: String, val stamp: String, val at: Long, val pending: Boolean,
    val textSha: String = "", val fileSha: String = "", val textStamp: String = "", val textWant: String = "",
    val folder: String = "",
    /** The file that last failed the check of an entry without a folder ([missKey]). */
    val miss: String = "",
) {
    fun inFolder(uri: String) = !pending && folder.isNotEmpty() && folder == uri

    /** Linked to [uri], or an older entry that may still turn out to belong to it. */
    fun mayBeIn(uri: String) = !pending && (folder.isEmpty() || inFolder(uri))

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

    /** A provider without a modification time cannot identify a same-size edit. */
    fun cachedAudio(size: Long, modified: Long): String? =
        fileSha.takeIf { modified > 0 && stamp == "$size|$modified" && it.isNotEmpty() }
}
