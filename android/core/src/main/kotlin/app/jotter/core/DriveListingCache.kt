package app.jotter.core

/** What [DriveListingCache] needs from Drive: its feed of changes. */
interface DriveChanges {
    /** The marker for [changedSince]: everything that changes from now on comes after it. */
    fun startPageToken(): String

    /**
     * Did anything the app can see change since the marker (content, name, a property, the trash, a new or removed file)?
     * Null when something did; with no change, the marker for the next question.
     */
    fun changedSince(pageToken: String): String?
}

/**
 * The Drive folder as the last sync saw it, so that a look at Drive that finds nothing new costs one small request instead of
 * the whole listing (the app looks every 2 minutes while it is on screen). Same rule as in the Windows app, all or nothing:
 * Drive is asked whether anything changed since the listing was read; any change at all, any doubt and any error means the
 * whole folder is read again. Nothing is ever worked out from the changes themselves, so a file never counts as deleted
 * because a change was missed. A listing is only kept when the sync that used it wrote nothing to Drive ([keep]), and for
 * [MAX_AGE_MS] at most, so that even a change Drive did not report shows up after that time. Kept in memory only.
 */
class DriveListingCache(private val now: () -> Long = System::currentTimeMillis, private val log: (String) -> Unit = {}) {
    /**
     * The answer of [look]; pass it on to [keep] with the listing the sync used.
     * [known] is the listing to sync with; null when the folder has to be read.
     */
    class Look(val known: List<RemoteFile>?, val token: String?, val readAt: Long)

    private var folder: String? = null
    private var listing: List<RemoteFile>? = null
    private var token: String? = null
    private var readAt = 0L

    /** Forgets the listing: the next look reads the whole folder. */
    @Synchronized fun drop() { folder = null; listing = null; token = null }

    /**
     * The look at Drive before a sync. What was kept is forgotten here in any case; only [keep] after a sync that went
     * through makes a listing count again.
     */
    @Synchronized fun look(api: DriveChanges, folderId: String): Look {
        val kept = listing
        val since = token
        val read = readAt
        val age = now() - read
        val usable = kept != null && since != null && folder == folderId && age >= 0 && age < MAX_AGE_MS
        drop()
        return try {
            val next = if (usable) api.changedSince(since!!) else null
            if (!next.isNullOrEmpty()) Look(kept, next, read)
            // The marker is taken before the folder is read: a change in between is in the listing and is reported once more.
            else Look(null, api.startPageToken(), now())
        } catch (e: Exception) {
            // The sync reads the folder itself and reports what is wrong with Drive, if anything is.
            log("Drive: the changes could not be asked for, reading the whole folder: ${e.message}")
            Look(null, null, now())
        }
    }

    /** Keeps the listing a sync used, when that sync wrote nothing to Drive (its own changes would not be in it). */
    @Synchronized fun keep(folderId: String, look: Look, used: List<RemoteFile>) {
        if (look.token.isNullOrEmpty()) { drop(); return }
        folder = folderId; listing = used; token = look.token; readAt = look.readAt
    }

    companion object {
        /** After this time the whole folder is read again, whatever the changes say. */
        const val MAX_AGE_MS = 30L * 60 * 1000
    }
}
