package app.jotter.core

import app.jotter.core.SharedCases.bool
import app.jotter.core.SharedCases.str
import app.jotter.core.SharedCases.strings
import kotlinx.serialization.json.jsonArray
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okio.Buffer
import org.junit.jupiter.api.DynamicTest
import org.junit.jupiter.api.TestFactory
import org.junit.jupiter.api.io.TempDir
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import kotlin.math.sign
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Finding and fetching a new version; the rules shared with Windows are in testdata/shared/updates.json. */
class AppUpdatesTest {
    @Test fun an_asset_with_the_right_name_must_also_contain_the_right_app() {
        val release = update(byteArrayOf(1)).copy(tag = "v1.3.0-Alpha1", version = "1.3.0-Alpha1")
        assertTrue(release.matchesApk("1.3.0-Alpha1", declaresWatch = true, forWatch = true))
        assertTrue(release.matchesApk("1.3.0-Alpha1", declaresWatch = false, forWatch = false))
        assertFalse(release.matchesApk("1.3.0-Alpha1", declaresWatch = false, forWatch = true))
        assertFalse(release.matchesApk("1.3.0-Alpha1", declaresWatch = true, forWatch = false))
        assertFalse(release.matchesApk("1.2.1-Alpha2", declaresWatch = false, forWatch = false))
        assertFalse(release.matchesApk(null, declaresWatch = true, forWatch = true))
    }

    @TestFactory fun updateRules(): List<DynamicTest> = SharedCases.tests("updates.json", "compare", "channel", "pick") { section, c ->
        when (section) {
            "compare" -> {
                val a = AppVersion.parse(str(c["a"]))
                assertEquals(str(c["expect"])?.toInt(), a?.compareTo(AppVersion.parse(str(c["b"]))!!)?.sign)
            }
            "channel" -> assertEquals(str(c["expect"]), ReleaseChannel.of(AppVersion.parse(str(c["tag"]))!!, bool(c["prerelease"])).id)
            else -> {
                val releases = c.getValue("releases").jsonArray.joinToString(",", "[", "]") { r ->
                    val (tag, pre, files) = r.jsonArray
                    release(str(tag)!!, bool(pre), *strings(files).toTypedArray())
                }
                val found = AppUpdates.pick(releases, str(c["current"])!!, ReleaseChannel.fromId(str(c["channel"])))
                assertEquals(c["android"]?.takeUnless { SharedCases.isNull(it) }?.let(::strings), found?.let { listOf(it.tag, it.fileName) })
                if (found != null) assertTrue(found.installable)
                // Cases that do not say what the watch gets have no watch app.
                val watch = AppUpdates.pick(releases, str(c["current"])!!, ReleaseChannel.fromId(str(c["channel"])), watch = true)
                assertEquals(c["watch"]?.takeUnless { SharedCases.isNull(it) }?.let(::strings), watch?.let { listOf(it.tag, it.fileName) })
            }
        }
    }

    private fun release(tag: String, pre: Boolean, vararg files: String, draft: Boolean = false, page: String = "https://github.com/Zytrel/Jotter/releases/tag/$tag") =
        """{"tag_name":"$tag","prerelease":$pre,"draft":$draft,"html_url":"$page","assets":[${files.joinToString(",") {
            """{"name":"$it","size":10,"browser_download_url":"https://github.com/Zytrel/Jotter/releases/download/$tag/$it","digest":"sha256:${"a".repeat(64)}"}"""
        }}]}"""

    @Test fun `drafts and foreign pages`() {
        assertNull(AppUpdates.pick("[${release("v2.0.0", false, "Jotter-Android-2.0.0.apk", draft = true)}]", "1.0.0", ReleaseChannel.Alpha))
        val foreign = AppUpdates.pick("[${release("v2.0.0", false, "Jotter-Android-2.0.0.apk", page = "https://evil.example/x")}]", "1.0.0", ReleaseChannel.Alpha)!!
        assertEquals("https://github.com/Zytrel/Jotter/releases", foreign.pageUrl)
        assertFailsWith<IllegalArgumentException> { AppUpdates.pick("""{"message":"x"}""", "1.0.0", ReleaseChannel.Alpha) }
        assertNull(AppUpdates.pick("[${release("v2.0.0", false, "Jotter-Android-2.0.0.apk")}]", "not a version", ReleaseChannel.Alpha))
    }

    @Test fun `only a file of this repository with a checksum is installable`() {
        val good = update("x".toByteArray())
        assertTrue(good.installable)
        assertFalse(good.copy(digest = "").installable)
        assertFalse(good.copy(digest = "sha256:12").installable)
        assertFalse(good.copy(url = "https://evil.example/Jotter-Android-1.2.0.apk").installable)
        assertFalse(good.copy(size = 0).installable)
    }

    @Test fun `once a day`() {
        val hour = 3_600_000L
        val now = 1_000 * hour
        assertTrue(AppUpdates.due(0, now))
        assertFalse(AppUpdates.due(now - 23 * hour, now))
        assertTrue(AppUpdates.due(now - 24 * hour, now))
        assertTrue(AppUpdates.due(now + hour, now))
    }

    @Test fun `one request, and errors are errors`() = MockWebServer().use { server ->
        val updates = AppUpdates(listUrl = server.url("/releases").toString())
        server.enqueue(MockResponse().setBody("[${release("v1.1.0", false, "Jotter-Android-1.1.0.apk", "Jotter-Wear-1.1.0.apk")}]"))
        val found = updates.check("1.0.0", ReleaseChannel.Release)
        assertEquals("Jotter-Android-1.1.0.apk", found.phone!!.fileName)
        assertEquals("Jotter-Wear-1.1.0.apk", found.watch!!.fileName)
        // The watch may be behind the phone, so its app is named also when the phone has nothing to gain.
        server.enqueue(MockResponse().setBody("[${release("v1.1.0", false, "Jotter-Android-1.1.0.apk", "Jotter-Wear-1.1.0.apk")}]"))
        updates.check("1.1.0", ReleaseChannel.Release).let { assertNull(it.phone); assertEquals("1.1.0", it.watch!!.version) }
        assertEquals("GET", server.takeRequest().method)
        server.enqueue(MockResponse().setResponseCode(403))
        assertTrue("403" in assertFailsWith<IOException> { updates.check("1.0.0", ReleaseChannel.Release) }.message!!)
        server.enqueue(MockResponse().setBody("<html>"))
        assertFailsWith<IOException> { updates.check("1.0.0", ReleaseChannel.Release) }
        assertEquals(4, server.requestCount)
    }

    private fun update(data: ByteArray) = AppUpdate(
        "1.2.0", "v1.2.0", ReleaseChannel.Release, "", "Jotter-Android-1.2.0.apk",
        "https://github.com/Zytrel/Jotter/releases/download/v1.2.0/Jotter-Android-1.2.0.apk", data.size.toLong(),
        "sha256:" + MessageDigest.getInstance("SHA-256").digest(data).joinToString("") { "%02x".format(it) },
    )

    /** The real addresses, answered by [server]. */
    private fun fetcher(server: MockWebServer, trust: Boolean = true) = AppUpdates(
        http = okhttp3.OkHttpClient.Builder().addInterceptor { chain ->
            chain.proceed(chain.request().newBuilder().url(server.url(chain.request().url.encodedPath)).build())
        }.build(),
        trusted = { trust },
    )

    @Test fun `a download is checked and kept`(@TempDir dir: File) = MockWebServer().use { server ->
        val data = ByteArray(200_000) { it.toByte() }
        File(dir, "Jotter-Android-1.1.0.apk").writeText("older")
        server.enqueue(MockResponse().setBody(Buffer().write(data)))
        var percent = 0
        val file = fetcher(server).download(update(data), dir) { percent = it }
        assertContentEquals(data, file.readBytes())
        assertEquals(100, percent)
        assertEquals(listOf(file.name), dir.list()!!.toList())
        fetcher(server).download(update(data), dir)   // there already
        assertEquals(1, server.requestCount)
    }

    @Test fun `cancelling while checking a cached app leaves it intact and does not return it for installation`(@TempDir dir: File) {
        val data = ByteArray(200_000) { it.toByte() }
        val release = update(data)
        val file = File(dir, release.fileName).apply { writeBytes(data) }
        var checks = 0
        assertFailsWith<IOException> { AppUpdates().download(release, dir, cancelled = { ++checks >= 3 }) }
        assertContentEquals(data, file.readBytes())
    }

    @Test fun `what does not fit leaves nothing behind`(@TempDir dir: File) = MockWebServer().use { server ->
        val data = "app".toByteArray()
        fun fails(body: String, trust: Boolean = true, cancel: Boolean = false) {
            server.enqueue(MockResponse().setBody(body))
            assertFailsWith<IOException> { fetcher(server, trust).download(update(data), dir, cancelled = { cancel }) }
            assertEquals(0, dir.list()!!.size)
        }
        fails("APP")
        fails("ap")
        fails("apps")
        fails("app", trust = false)
        fails("app", cancel = true)
    }
}
