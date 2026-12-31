package app.jotter.core

import java.lang.reflect.Proxy
import kotlin.test.Test
import kotlin.test.assertEquals

class TitleSourceTest {
    private class Store : SourceStore {
        val entries = mutableMapOf<String, Pair<TranscriptSource?, Boolean>>()
        override fun get(key: String) = entries[key] ?: (null to false)
        override fun set(key: String, source: TranscriptSource, dirty: Boolean) { entries[key] = source to dirty }
    }

    @Test fun whatWroteATitleReachesTheOtherDeviceUntilTheNoteGetsAnotherTitle() {
        val name = "2026-12-03 0505 - Itch"
        var file = RemoteFile("id", "$name.txt", "text/plain", 4, "0a1b2c3d4e5f60718293a4b5c6d7e8f9", 0, 0)
        // Only the one property may be set.
        val drive = Proxy.newProxyInstance(javaClass.classLoader, arrayOf(RemoteDrive::class.java)) { _, method, args ->
            check(method.name == "setProperty" && args[1] == TranscriptSource.TITLE_PROPERTY)
            file = file.copy(titled = args[2] as String)
            null
        } as RemoteDrive
        val here = Store(); val there = Store()
        val by = TranscriptSource(true, "Groq", "qwen/qwen3.8-27b")
        here.set(TranscriptSource.titleKey(name), by, dirty = true)
        here.sync(drive, listOf(file), titles = true)
        there.sync(drive, listOf(file), titles = true)
        assertEquals(by to false, here.get(TranscriptSource.titleKey(name)))
        assertEquals(by to false, there.get(TranscriptSource.titleKey(name)))

        val renamed = "2026-12-03 0505 - My own title"
        there.sync(drive, listOf(file.copy(name = "$renamed.txt")), titles = true)
        assertEquals(null to false, there.get(TranscriptSource.titleKey(renamed)))
    }
}
