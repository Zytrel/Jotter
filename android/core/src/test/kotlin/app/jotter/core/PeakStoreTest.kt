package app.jotter.core

import java.io.File
import java.nio.file.Files
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull

class PeakStoreTest {
    private fun dir(): File = Files.createTempDirectory("jotter-peaks").toFile()
    private val outline = Outline(FloatArray(400) { it / 400f }, listOf(1350 until 3190, 7850 until 9250))

    @Test fun anOutlineIsReadBackAsItWasWritten() {
        val dir = dir()
        try {
            PeakStore(dir).write("m4a-1797760801500", outline)
            val read = assertNotNull(PeakStore(dir).read("m4a-1797760801500", 400))   // also after a restart of the app
            assertContentEquals(outline.peaks, read.peaks)
            assertEquals(outline.skips, read.skips)
            assertNull(PeakStore(dir).read("m4a-1797760801500", 200))                     // asked for in another resolution
            assertNull(PeakStore(dir).read("m4a-1797760999999", 400))                     // the file changed: measured again
        } finally { dir.deleteRecursively() }
    }

    @Test fun aBrokenEntryIsMeasuredAgain() {
        val dir = dir()
        try {
            val store = PeakStore(dir)
            store.write("a", outline)
            dir.listFiles()!!.single().writeBytes(byteArrayOf(1, 2, 3))
            assertNull(store.read("a", 400))
        } finally { dir.deleteRecursively() }
    }

    @Test fun theStoreStaysSmallAndDropsWhatWasUsedLongestAgo() {
        val dir = dir()
        try {
            var now = 1_000_000L
            val store = PeakStore(dir, max = 3) { now.also { now += 10_000 } }
            for (name in listOf("a", "b", "c")) store.write(name, outline)
            assertNotNull(store.read("a", 400))   // used again: "b" is now the oldest
            store.write("d", outline)
            assertEquals(3, dir.listFiles()!!.size)
            assertNull(store.read("b", 400))
            assertNotNull(store.read("a", 400))
        } finally { dir.deleteRecursively() }
    }

    @Test fun entriesOfRecordingsThatAreGoneAreDropped() {
        val dir = dir()
        try {
            val store = PeakStore(dir)
            for (entry in listOf("m4a-1-1-ab", "m4a-2-1-ab", "ogg-3-1-ab", "m4a-5-1-ab", "m4a-5-1-cd", "m4a-2-1")) store.write(entry, outline)
            store.keepOnly(listOf("m4a-2-1", "ogg-3-1", "m4a-5-1", "m4a-5-1", "m4a-9-1"))
            assertNull(store.read("m4a-1-1-ab", 400))
            assertNotNull(store.read("m4a-2-1-ab", 400))
            assertNotNull(store.read("ogg-3-1-ab", 400))
            assertNull(store.read("m4a-2-1", 400))   // of an earlier version, which could not tell recordings apart
            assertNotNull(store.read("m4a-5-1-ab", 400))
            store.keepOnly(listOf("m4a-2-1", "ogg-3-1", "m4a-5-1"))   // one of two with the same size and time is gone
            assertEquals(2, dir.listFiles()!!.size)
            java.io.File(dir, "m4a-2.400.peaks.tmp").writeText("half")   // the app was ended while it wrote
            store.keepOnly(emptyList())                                  // the folder has no recordings any more
            assertEquals(0, dir.listFiles()!!.size)
        } finally { dir.deleteRecursively() }
    }
}
