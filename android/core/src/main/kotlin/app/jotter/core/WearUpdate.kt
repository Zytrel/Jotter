package app.jotter.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull

/** A new version of the watch app on its way to the watch (docs/wear-protocol.md, "Updating the watch app"). */
object WearUpdate {
    /** Phone to watch, empty: which version are you? A watch app that cannot update itself does not answer. */
    const val ASK_PATH = "/jotter/appask/v1"
    /** Watch to phone: its version and how far an update is, see [parse]. */
    const val STATE_PATH = "/jotter/app/v1"
    /** Phone to watch, a channel: one [header] line, then the APK. */
    const val PATH = "/jotter/update/v1"

    /** [asked]: the user tapped for it, so the watch may show Android's question right away. */
    fun header(version: String, size: Long, sha256: String, asked: Boolean): String = JsonObject(
        mapOf(
            "v" to JsonPrimitive(1), "version" to JsonPrimitive(version), "size" to JsonPrimitive(size),
            "sha256" to JsonPrimitive(sha256), "asked" to JsonPrimitive(asked),
        ),
    ).toString()

    enum class Stage(val id: String) {
        /** Nothing is under way. */
        Idle(""),
        /** The app is on the watch and is installed once nothing is recorded or waits to be sent. */
        Waiting("waiting"),
        /** The user has to allow or confirm it on the watch. */
        Ask("ask"),
        /** This watch does not let Jotter install anything. */
        Blocked("blocked"),
        /** The watch refused the app. */
        Failed("failed"),
    }

    /** What a watch says about itself. [next]: the version [stage] is about; [why]: the watch's own words for a failure. */
    data class Watch(val version: String, val stage: Stage = Stage.Idle, val next: String = "", val why: String = "", val debug: Boolean = false) {
        fun olderThan(update: AppUpdate) = update.isNewerThan(version)
        /** [update] is on the watch already, or the watch has said that it cannot be installed. */
        fun knows(update: AppUpdate) = stage != Stage.Idle && AppVersion.parse(next) == AppVersion.parse(update.version)
    }

    /** The payload of [STATE_PATH]; null when it is something else. A stage of a later version counts as [Stage.Ask]: look at the watch. */
    fun parse(payload: String): Watch? {
        val o = runCatching { Json.parseToJsonElement(payload) }.getOrNull() as? JsonObject ?: return null
        fun text(name: String) = (o[name] as? JsonPrimitive)?.contentOrNull.orEmpty()
        if ((o["v"] as? JsonPrimitive)?.intOrNull != 1) return null
        val version = text("version").takeIf { AppVersion.parse(it) != null } ?: return null
        val stage = text("stage").let { id -> Stage.entries.firstOrNull { it.id == id } ?: Stage.Ask }
        return Watch(version, stage, text("next"), text("why").take(300), (o["debug"] as? JsonPrimitive)?.booleanOrNull == true)
    }
}
