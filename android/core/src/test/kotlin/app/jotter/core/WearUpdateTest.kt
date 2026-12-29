package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class WearUpdateTest {
    private fun update(version: String) = AppUpdate(version, "v$version", ReleaseChannel.Alpha, "", "Jotter-Wear-$version.apk", "", 1, "")

    @Test fun `the header is one line`() =
        assertEquals("""{"v":1,"version":"1.3.0-Alpha2","size":12,"sha256":"ab","asked":true}""", WearUpdate.header("1.3.0-Alpha2", 12, "ab", true))

    @Test fun `what the watch says`() {
        assertEquals(WearUpdate.Watch("1.3.0-Alpha1"), WearUpdate.parse("""{"v":1,"version":"1.3.0-Alpha1"}"""))
        assertEquals(
            WearUpdate.Watch("1.3.0-Alpha1", WearUpdate.Stage.Failed, "1.3.0-Alpha2", "no", debug = true),
            WearUpdate.parse("""{"v":1,"version":"1.3.0-Alpha1","stage":"failed","next":"1.3.0-Alpha2","why":"no","debug":true,"new":[1]}"""),
        )
        assertEquals(WearUpdate.Stage.Ask, WearUpdate.parse("""{"v":1,"version":"1.3.0","stage":"later"}""")!!.stage)
        for (odd in listOf("", "x", "[]", """{"v":2,"version":"1.0.0"}""", """{"v":1}""", """{"v":1,"version":"new"}""")) assertNull(WearUpdate.parse(odd), odd)
    }

    @Test fun `sent once, and only when it is newer`() {
        val watch = WearUpdate.Watch("1.3.0-Alpha1")
        assertTrue(watch.olderThan(update("1.3.0-Alpha2")))
        assertFalse(watch.olderThan(update("1.3.0-Alpha1")))
        assertFalse(watch.knows(update("1.3.0-Alpha2")))
        val asking = watch.copy(stage = WearUpdate.Stage.Ask, next = "1.3.0-Alpha2")
        assertTrue(asking.knows(update("1.3.0-Alpha2")))
        assertFalse(asking.knows(update("1.3.0-Alpha3")))
    }
}
