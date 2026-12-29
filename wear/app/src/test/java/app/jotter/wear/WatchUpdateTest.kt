package app.jotter.wear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.security.MessageDigest

class WatchUpdateTest {
    @get:Rule val folder = TemporaryFolder()
    private val hash = "a".repeat(64)

    @Test fun header() {
        // As the phone writes it (WearUpdate.header).
        assertEquals(
            UpdateHeader("1.3.0-Alpha2", 12, hash, true),
            UpdateHeader.parse("""{"v":1,"version":"1.3.0-Alpha2","size":12,"sha256":"$hash","asked":true}"""),
        )
        assertFalse(UpdateHeader.parse("""{"v":1,"version":"1.3.0","size":12,"sha256":"$hash"}""")!!.asked)
        for (odd in listOf(
            "", "x", """{"v":2,"version":"1.3.0","size":12,"sha256":"$hash"}""", """{"v":1,"version":"1.3.0","size":0,"sha256":"$hash"}""",
            """{"v":1,"version":"../x","size":12,"sha256":"$hash"}""", """{"v":1,"version":"1.3.0","size":12,"sha256":"12"}""",
            """{"v":1,"version":"1.3.0","size":999999999,"sha256":"$hash"}""",
        )) assertNull(odd, UpdateHeader.parse(odd))
    }

    @Test fun onlyACompleteFileCounts() {
        val data = ByteArray(40_000) { it.toByte() }
        val sha = MessageDigest.getInstance("SHA-256").digest(data).joinToString("") { "%02x".format(it) }
        val target = folder.newFile()
        assertTrue(receiveFile(data.inputStream(), target, data.size.toLong(), sha))
        assertEquals(data.size.toLong(), target.length())
        assertFalse(receiveFile(data.copyOf(39_999).inputStream(), target, data.size.toLong(), sha))
        assertFalse(receiveFile(data.inputStream(), target, data.size.toLong(), hash))
    }

    private fun next(busy: Boolean = false, unsent: Boolean = false, allowed: Boolean = true, quiet: Boolean = true, visible: Boolean = false, tapped: Boolean = false) =
        UpdateStep.next(busy, unsent, allowed, quiet, visible, tapped)

    @Test fun recordingsComeFirst() {
        for (tapped in listOf(false, true)) for (allowed in listOf(false, true)) {
            assertEquals(UpdateStep.Later, next(busy = true, allowed = allowed, tapped = tapped))
            assertEquals(UpdateStep.Later, next(unsent = true, allowed = allowed, tapped = tapped))
        }
    }

    @Test fun whenItInstalls() {
        assertEquals(UpdateStep.Install, next())
        assertEquals(UpdateStep.Later, next(visible = true))
        assertEquals(UpdateStep.Install, next(visible = true, tapped = true))
        assertEquals(UpdateStep.Ask, next(quiet = false))
        assertEquals(UpdateStep.Install, next(quiet = false, visible = true, tapped = true))
        assertEquals(UpdateStep.Ask, next(allowed = false))
    }
}
