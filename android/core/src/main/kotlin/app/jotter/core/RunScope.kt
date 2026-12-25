package app.jotter.core

/**
 * The recordings a processing run takes care of: those that were in the folder when it began, by their names without extension.
 * One that is stored while the run is busy belongs to the next run. Here it would be transcribed and get its title without the
 * Processing settings (de-click, normalize, trim) having been applied, and a recording with a title is never processed again.
 */
class RunScope(names: Iterable<String>) {
    private val mine = names.toHashSet()

    /** May this run transcribe the recording? One that has its title already only lacks its text and is always fine. */
    fun covers(name: String, titled: Boolean) = titled || name in mine
}
