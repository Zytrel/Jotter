package app.jotter.core

/**
 * Shares the "opened" state of notes (the green dot) between devices through Google Drive: a note that was opened anywhere carries a
 * custom property on its Drive files. "Read" always wins: a mark is only ever added, so devices never fight over it.
 * Notes are matched by name without extension, so the audio file and its transcript belong together. Same rules as the Windows app.
 */
object ReadMarks {
    const val KEY = "jotterRead"
    const val VALUE = "1"

    /**
     * Marks the Drive files of every note in [openedHere] (and the files of notes already read elsewhere that miss the mark) and
     * returns the names of all notes that are read on Drive. Call after the file sync, so that renamed notes are up there.
     */
    fun sync(remote: RemoteDrive, folderId: String, openedHere: Collection<String>, listing: List<RemoteFile>? = null): Set<String> {
        val groups = (listing ?: remote.list(folderId))
            .filter { !it.isFolder && !it.isGoogleDoc && DriveSyncRules.isSupported(it.name) }
            .groupBy { it.name.substringBeforeLast('.').lowercase() }
        val opened = openedHere.map { it.lowercase() }.toSet()
        val read = mutableSetOf<String>()
        for ((key, files) in groups) {
            val isRead = files.any { it.read }
            if (!isRead && key !in opened) continue
            files.filter { !it.read }.forEach { remote.markRead(it.id) }
            read += files.first().name.substringBeforeLast('.')
        }
        return read
    }
}
