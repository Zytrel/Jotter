package app.jotter.core

/**
 * What the Drive sync remembers belongs to one audio folder. When another one is chosen, that state is set aside with its folder
 * and the new folder starts with its own from earlier, or with none. Otherwise an empty new folder would look as if every note had
 * been deleted here, and the notes would go to the Drive trash. (Windows keeps one state file per folder, see DriveSync.cs.)
 * Works on plain stored values by name, like [CloudChoice].
 */
object SyncFolders {
    /** The state of the sync, for the folder under [FOLDER]. */
    const val STATE = "entries2"
    private const val FOLDER = "syncFolder"
    private const val CHANGED = "syncFolderChanged"
    private const val ASIDE = "entries2:"

    /**
     * What to store before a sync of [folder] (null = remove that value); empty when it is the folder of the last one. A state from
     * before the folder was remembered is kept, but nobody knows its folder, so it counts as changed too.
     */
    fun use(folder: String, get: (String) -> String?): Map<String, String?> {
        val last = get(FOLDER)
        if (last == folder) return emptyMap()
        return buildMap {
            if (last != null) {
                put(ASIDE + last, get(STATE))
                put(STATE, get(ASIDE + folder))
                put(ASIDE + folder, null)
            }
            put(FOLDER, folder)
            put(CHANGED, "1")
        }
    }

    /** Another folder was chosen, and no sync has gone through with it yet (see [DriveSync]). */
    fun changed(get: (String) -> String?) = get(CHANGED) != null

    /** What to store after a sync that went through. */
    fun settled(): Map<String, String?> = mapOf(CHANGED to null)

    /** The names among [stored] that hold the state of other folders: worthless once the Drive folder is another one. */
    fun aside(stored: Set<String>) = stored.filter { it.startsWith(ASIDE) }
}
