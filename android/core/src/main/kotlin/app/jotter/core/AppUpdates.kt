package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.longOrNull
import okhttp3.HttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

/** A version such as "1.0.0-Alpha3" (a leading "v" is ignored); a release is newer than its pre-releases. The same rules as AppVersion on Windows. */
class AppVersion private constructor(private val numbers: List<Int>, val pre: String) : Comparable<AppVersion> {
    override fun compareTo(other: AppVersion): Int {
        for (i in numbers.indices) numbers[i].compareTo(other.numbers[i]).let { if (it != 0) return it }
        if (pre.isEmpty() || other.pre.isEmpty()) return other.pre.length.coerceAtMost(1) - pre.length.coerceAtMost(1)
        val a = pre.split('.')
        val b = other.pre.split('.')
        for (i in 0 until minOf(a.size, b.size)) comparePart(a[i], b[i]).let { if (it != 0) return it }
        return a.size.compareTo(b.size)
    }

    override fun equals(other: Any?) = other is AppVersion && compareTo(other) == 0
    override fun hashCode() = numbers.hashCode()
    override fun toString() = numbers.joinToString(".") + if (pre.isEmpty()) "" else "-$pre"

    companion object {
        private val PATTERN = Regex("""v?(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:-([0-9A-Za-z.\-]+))?(?:\+[0-9A-Za-z.\-]+)?""")

        fun parse(text: String?): AppVersion? {
            val groups = PATTERN.matchEntire(text?.trim() ?: return null)?.groupValues ?: return null
            return AppVersion(groups.subList(1, 4).map { if (it.isEmpty()) 0 else it.toIntOrNull() ?: return null }, groups[4])
        }

        /** "Alpha10" counts after "Alpha9": the digits at the end are a number. */
        private fun comparePart(a: String, b: String): Int {
            val x = a.trimEnd { it in '0'..'9' }
            val y = b.trimEnd { it in '0'..'9' }
            val text = x.compareTo(y, ignoreCase = true)
            if (text != 0) return if (x.isEmpty()) -1 else if (y.isEmpty()) 1 else text
            fun number(s: String, prefix: String) = s.substring(prefix.length).takeIf { it.length <= 15 }?.toLongOrNull() ?: 0
            return number(a, x).compareTo(number(b, y))
        }
    }
}

/** Which versions are offered as updates. Each channel includes the ones before it. */
enum class ReleaseChannel(val id: String) {
    Release("release"), Beta("beta"), Alpha("alpha");

    companion object {
        private val BETA = Regex("""beta\.?\d*""", RegexOption.IGNORE_CASE)

        /** Anything unknown is the careful one, Release. */
        fun fromId(id: String?) = entries.firstOrNull { it.id.equals(id, ignoreCase = true) } ?: Release

        /** The smallest channel that offers a version, by its name; anything unclear is only offered on Alpha. */
        fun of(version: AppVersion, flaggedPrerelease: Boolean) = when {
            version.pre.isEmpty() -> if (flaggedPrerelease) Alpha else Release
            BETA.matches(version.pre) -> Beta
            else -> Alpha
        }
    }
}

/** A newer release on GitHub that has an app to install, for the phone or for the watch. */
data class AppUpdate(
    val version: String,
    val tag: String,
    val channel: ReleaseChannel,
    val pageUrl: String,
    val fileName: String,
    val url: String,
    val size: Long,
    /** "sha256:..." as GitHub reports it for the file; empty when it gives none (then nothing is installed from here). */
    val digest: String,
) {
    /** Whether Jotter may download and install it: from this repository's releases, with a checksum to verify against. */
    val installable get() = size > 0 && url.startsWith("https://github.com/${AppUpdates.REPO}/releases/download/") && DIGEST.matches(digest)

    fun isNewerThan(current: String): Boolean {
        val mine = AppVersion.parse(current) ?: return false
        return (AppVersion.parse(tag) ?: return false) > mine
    }

    /** The phone and watch use the same package and signing key. Check the APK itself, not just its asset name. */
    fun matchesApk(manifestVersion: String?, declaresWatch: Boolean, forWatch: Boolean): Boolean {
        val expected = AppVersion.parse(tag) ?: return false
        return declaresWatch == forWatch && AppVersion.parse(manifestVersion) == expected
    }

    private companion object {
        val DIGEST = Regex("sha256:[0-9a-f]{64}", RegexOption.IGNORE_CASE)
    }
}

/**
 * Looks at the GitHub releases of Jotter for a newer app. The only request of a check is one GET of the public release
 * list; nothing about the user or the phone is sent. A release holds the installer for Windows and may hold the apps for
 * phone and watch; for each of them only a release with its app counts.
 */
class AppUpdates(
    private val http: OkHttpClient = OkHttpClient.Builder().callTimeout(15, TimeUnit.MINUTES).readTimeout(30, TimeUnit.SECONDS).build(),
    private val listUrl: String = "https://api.github.com/repos/$REPO/releases?per_page=100",
    private val trusted: (HttpUrl) -> Boolean = { it.isHttps && it.host in HOSTS },
) {
    /** [phone]: the newest version that is newer than this app. [watch]: the newest watch app there is, whatever the watch has. */
    data class Found(val phone: AppUpdate?, val watch: AppUpdate?)

    /** What there is for [channel], with one request. Throws [IOException] when GitHub cannot be asked. */
    fun check(current: String, channel: ReleaseChannel): Found {
        val request = Request.Builder().url(listUrl).header("Accept", "application/vnd.github+json").header("User-Agent", "Jotter/1.0").build()
        http.newCall(request).execute().use { response ->
            if (!response.isSuccessful) throw IOException("HTTP ${response.code}")
            return try {
                val releases = response.body!!.string()
                Found(pick(releases, current, channel), pick(releases, "0", channel, watch = true))
            } catch (e: IllegalArgumentException) { throw IOException("GitHub sent an unexpected answer", e) }
        }
    }

    /**
     * Downloads the app into [folder], which holds nothing else, and checks size and SHA-256 against what GitHub reports. One
     * that is there already and right is taken as it is. Throws when anything does not fit; nothing is left behind then.
     */
    fun download(update: AppUpdate, folder: File, cancelled: () -> Boolean = { false }, progress: (Int) -> Unit = {}): File {
        if (cancelled()) throw IOException("Download cancelled")
        if (!update.installable) throw IOException("This release has no app that can be verified")
        val target = File(folder, update.fileName)
        folder.listFiles()?.forEach { if (it != target) it.delete() }   // an older version, or what a stopped download left
        if (target.isFile) { if (fits(update, target, cancelled)) return target else target.delete() }
        if (!folder.isDirectory && !folder.mkdirs()) throw IOException("Cannot create the download folder")
        val part = File(folder, update.fileName + ".part")
        try {
            http.newCall(Request.Builder().url(update.url).header("User-Agent", "Jotter/1.0").build()).execute().use { response ->
                if (!response.isSuccessful) throw IOException("HTTP ${response.code}")
                // GitHub hands the file out from another address; that has to be one of GitHub's too.
                if (!trusted(response.request.url)) throw IOException("The download was redirected to an unexpected address")
                part.outputStream().use { out ->
                    val input = response.body!!.byteStream()
                    val buffer = ByteArray(1 shl 16)
                    var there = 0L
                    while (true) {
                        if (cancelled()) throw IOException("Download cancelled")
                        val n = input.read(buffer)
                        if (n < 0) break
                        there += n
                        if (there > update.size) throw IOException("The downloaded app has the wrong size")
                        out.write(buffer, 0, n)
                        progress((there * 100 / update.size).toInt())
                    }
                }
            }
            if (part.length() != update.size) throw IOException("The downloaded app has the wrong size")
            if (!fits(update, part, cancelled)) throw IOException("The downloaded app does not match its checksum")
            if (!part.renameTo(target)) throw IOException("The download could not be saved")
            return target
        } finally {
            part.delete()
        }
    }

    private fun fits(update: AppUpdate, file: File, cancelled: () -> Boolean): Boolean {
        if (file.length() != update.size) return false
        val digest = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buffer = ByteArray(1 shl 16)
            while (true) {
                if (cancelled()) throw IOException("Download cancelled")
                val n = input.read(buffer)
                if (n < 0) break
                digest.update(buffer, 0, n)
            }
        }
        return digest.digest().joinToString("") { "%02x".format(it) }.equals(update.digest.substringAfter(':'), ignoreCase = true)
    }

    companion object {
        const val REPO = "Zytrel/Jotter"
        const val DAY_MS = 24 * 60 * 60 * 1000L
        private val HOSTS = setOf("github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com")

        /** The phone app of a release: "Jotter-Android-1.3.0.apk". The watch app is "Jotter-Wear-...". */
        private val PHONE_APP = Regex("""Jotter-Android-(v?\d.*)\.apk""", RegexOption.IGNORE_CASE)
        private val WATCH_APP = Regex("""Jotter-Wear-(v?\d.*)\.apk""", RegexOption.IGNORE_CASE)

        /** At most one check a day, unless the last one lies in the future (the clock was changed). Times are epoch millis. */
        fun due(last: Long, now: Long, every: Long = DAY_MS) = last > now || now - last >= every

        /**
         * The newest release in GitHub's list that fits. One without an app of exactly its own version (the phone's, or the
         * [watch]'s) is passed over: a file named for another version would be offered again and again after it was installed.
         */
        fun pick(json: String, current: String, channel: ReleaseChannel, watch: Boolean = false): AppUpdate? {
            val wanted = if (watch) WATCH_APP else PHONE_APP
            val mine = AppVersion.parse(current) ?: return null
            val releases = Json.parseToJsonElement(json)
            require(releases is JsonArray) { "Not a list of releases" }   // the sign-in page of a Wi-Fi, for example
            return releases.filterIsInstance<JsonObject>().mapNotNull { release ->
                val tag = release.text("tag_name")
                val version = AppVersion.parse(tag)
                val stage = version?.let { ReleaseChannel.of(it, release.flag("prerelease")) }
                if (version == null || stage == null || release.flag("draft") || stage > channel || version <= mine) return@mapNotNull null
                val app = (release["assets"] as? JsonArray).orEmpty().filterIsInstance<JsonObject>().firstOrNull { asset ->
                    wanted.matchEntire(asset.text("name"))?.let { AppVersion.parse(it.groupValues[1]) } == version
                } ?: return@mapNotNull null
                val page = release.text("html_url").takeIf { it.startsWith("https://github.com/$REPO/") } ?: "https://github.com/$REPO/releases"
                version to AppUpdate(
                    version.toString(), tag, stage, page, app.text("name"), app.text("browser_download_url"),
                    (app["size"] as? JsonPrimitive)?.longOrNull ?: 0, app.text("digest"),
                )
            }.maxByOrNull { it.first }?.second
        }

        private fun JsonObject.text(name: String) = (this[name] as? JsonPrimitive)?.contentOrNull.orEmpty()
        private fun JsonObject.flag(name: String) = (this[name] as? JsonPrimitive)?.booleanOrNull == true
    }
}
