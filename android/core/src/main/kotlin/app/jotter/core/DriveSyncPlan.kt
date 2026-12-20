package app.jotter.core

/** A file in the local audio folder, as far as the Drive upload cares. */
data class LocalFile(val name: String, val size: Long, val modified: Long)

/** What was uploaded for one local file the last time: the Drive file id and the local size/time at that moment. */
data class SyncEntry(val driveId: String, val size: Long, val modified: Long)

data class SyncPlan(
    /** Local files that are not on Drive yet. */
    val create: List<LocalFile>,
    /** Local files changed since their upload: the Drive content is replaced. */
    val update: List<Pair<LocalFile, SyncEntry>>,
    /** Uploaded files that are gone locally (deleted or renamed): their Drive copy goes to the Drive trash. */
    val trash: List<Pair<String, SyncEntry>>,
) {
    val isEmpty get() = create.isEmpty() && update.isEmpty() && trash.isEmpty()
}

/** One-way upload plan: the phone folder is the source, Drive follows. Nothing is ever deleted for good (trash only). */
object DriveSyncPlanner {
    val EXTENSIONS = setOf("m4a", "mp3", "wav", "aac", "ogg", "opus", "flac", "amr", "3gp", "txt")

    fun isSupported(name: String) = name.substringAfterLast('.', "").lowercase() in EXTENSIONS

    fun plan(local: List<LocalFile>, state: Map<String, SyncEntry>): SyncPlan {
        val files = local.filter { isSupported(it.name) }.associateBy { it.name }
        val create = files.values.filter { it.name !in state }.sortedBy { it.name }
        val update = files.values.mapNotNull { f -> state[f.name]?.takeIf { it.size != f.size || it.modified != f.modified }?.let { f to it } }.sortedBy { it.first.name }
        // An empty listing is far more likely a read problem than "the user deleted everything": never trash on it.
        val trash = if (files.isEmpty()) emptyList() else state.filterKeys { it !in files }.map { it.key to it.value }.sortedBy { it.first }
        return SyncPlan(create, update, trash)
    }
}
