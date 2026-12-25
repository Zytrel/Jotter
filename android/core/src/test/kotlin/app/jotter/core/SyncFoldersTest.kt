package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class SyncFoldersTest {
    private val stored = mutableMapOf<String, String>()
    private fun store(changes: Map<String, String?>) = changes.forEach { (k, v) -> if (v == null) stored.remove(k) else stored[k] = v }
    private fun use(folder: String) = store(SyncFolders.use(folder, stored::get))
    private val changed get() = SyncFolders.changed(stored::get)

    @Test fun everyFolderHasItsOwnState() {
        use("A"); store(SyncFolders.settled())
        stored[SyncFolders.STATE] = "state of A"
        use("A")
        assertFalse(changed)
        assertEquals("state of A", stored[SyncFolders.STATE])

        use("B")
        assertTrue(changed)
        assertEquals(null, stored[SyncFolders.STATE])
        stored[SyncFolders.STATE] = "state of B"
        use("B")
        assertTrue(changed, "until a sync went through")
        store(SyncFolders.settled())
        assertFalse(changed)

        use("A")
        assertTrue(changed)
        assertEquals("state of A", stored[SyncFolders.STATE])
        use("B")
        assertEquals("state of B", stored[SyncFolders.STATE])
    }

    /** An update of the app: the folder of the state is not known, it may have been changed already. */
    @Test fun aStateWithoutAFolderIsKeptButNotTrusted() {
        stored[SyncFolders.STATE] = "old"
        use("A")
        assertTrue(changed)
        assertEquals("old", stored[SyncFolders.STATE])
    }

    @Test fun anotherDriveFolderDropsTheOtherStates() {
        use("A"); stored[SyncFolders.STATE] = "state of A"
        use("B"); stored[SyncFolders.STATE] = "state of B"
        store(SyncFolders.aside(stored.keys.toSet()).associateWith { null })
        assertEquals("state of B", stored[SyncFolders.STATE])
        use("A")
        assertEquals(null, stored[SyncFolders.STATE])
    }
}
