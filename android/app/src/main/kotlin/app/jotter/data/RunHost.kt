package app.jotter.data

import android.app.Application
import app.jotter.cloud.Connectivity
import app.jotter.cloud.DriveManager
import app.jotter.core.ProcessingRun

/** What the open app and the background worker have in common around a [ProcessingRun]: Drive, the connection, the unread dots. */
abstract class RunHost(protected val app: Application, protected val store: NoteStore, private val settings: JotterSettings) : ProcessingRun.Host<Note> {
    private val drive = DriveManager.get(app)

    override val online get() = Connectivity.isOnline(app)
    override suspend fun onDrive(): Set<String>? = if (drive.enabled) blocking { drive.known() } else null
    override suspend fun syncDrive() { drive.sync(store, settings.trash, settings.keepsOriginalsInDrive) }
    override fun renamed(from: String, to: String) = UnreadTracker(app).rename(from, to)
}
