package app.jotter.core

import app.jotter.core.SharedCases.str
import app.jotter.core.SharedCases.strings
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import org.junit.jupiter.api.DynamicTest
import org.junit.jupiter.api.TestFactory
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.io.OutputStream
import java.security.MessageDigest
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/**
 * The Drive sync scenarios of testdata/shared/drive-sync.json, played against [DriveSync] with a Drive and a folder in memory (the
 * Windows tests play the same scenarios against Jotter.Core). See testdata/shared/README.md.
 */
class SharedDriveSyncTest {
    /** The scenario clock: every step, and every change the sync makes on Drive or in a folder, is one tick later. */
    private class Clock {
        private var now = 100L
        val millis get() = at(now)
        fun tick(): Long { now++; return millis }
        /** The clock value [n] as a time: whole seconds after the same moment as in SharedDriveSyncTests.cs. */
        fun at(n: Long) = java.time.Instant.parse("2026-12-24T00:00:00Z").toEpochMilli() + n * 1000
    }

    private fun hex(algorithm: String, data: String) = MessageDigest.getInstance(algorithm).digest(data.toByteArray()).toHexString()

    /** The Drive folder, the same fake as SharedDrive in SharedDriveSyncTests.cs. */
    private inner class SharedDrive(val clock: Clock) : RemoteDrive {
        inner class Item(var file: RemoteFile, var data: String, var trashed: Boolean = false)
        val items = mutableListOf<Item>()
        val revisions = mutableMapOf<Pair<String, String>, String>()
        private var next = 0
        private var revs = 0
        /** Steps played once, at the next download or after the next upload (another device acting meanwhile). */
        var duringDownload: JsonArray? = null
        var afterUpload: JsonArray? = null
        lateinit var play: (JsonArray) -> Unit
        var failUpdateAt = 0
        var updates = 0
        /** The next new file arrives, but its answer is lost: it is passed here and the upload fails. */
        var loseAnswer: ((Item) -> Unit)? = null

        fun get(id: String) = items.single { it.file.id == id && !it.trashed }

        private fun content(f: RemoteFile, data: String): RemoteFile {
            val rev = "r${++revs}"
            revisions[f.id to rev] = data
            return f.copy(size = data.toByteArray().size.toLong(), md5 = hex("MD5", data), sha256 = hex("SHA-256", data).uppercase(), headRevision = rev)
        }

        fun put(name: String, data: String, noteId: String?, created: Long? = null): Item {
            val t = clock.tick()
            val item = Item(content(RemoteFile("f${++next}", name, DriveSyncRules.mimeOf(name), 0, "", created?.let(clock::at) ?: t, t, noteId = noteId.orEmpty()), data), data)
            items += item
            return item
        }

        fun change(item: Item, name: String?, data: String?) {
            var f = item.file.copy(name = name ?: item.file.name, modified = clock.tick())
            if (data != null) { f = content(f, data).copy(edited = 0); item.data = data }   // changed from outside: no edit time is recorded
            item.file = f
        }

        /** An upload by the sync records when the file was changed on the device, like [DriveApi]. */
        private fun uploaded(item: Item, edited: String?) { item.file = item.file.copy(edited = EditTime.parse(edited, item.file.size, item.file.modified)) }

        private fun once(which: () -> JsonArray?, clear: () -> Unit) { val s = which() ?: return; clear(); play(s) }

        override fun list(folderId: String) = items.filter { !it.trashed }.map { it.file }
        override fun download(id: String, sink: OutputStream) {
            val data = get(id).data
            once({ duringDownload }) { duringDownload = null }
            sink.write(data.toByteArray())
        }
        override fun create(folderId: String, name: String, mime: String, audio: AudioProps?, noteId: String?, edited: String?, recorded: String?, content: () -> InputStream): RemoteFile {
            val item = put(name, content().readBytes().decodeToString(), noteId)
            item.file = item.file.copy(recorded = recorded.orEmpty())
            uploaded(item, edited)
            loseAnswer?.let { lost -> loseAnswer = null; lost(item); throw java.io.IOException("answer lost") }
            once({ afterUpload }) { afterUpload = null }
            return item.file
        }
        override fun updateContent(id: String, mime: String, audio: AudioProps?, edited: String?, content: () -> InputStream): RemoteFile {
            if (++updates == failUpdateAt) throw java.io.IOException("connection lost")
            val item = get(id)
            change(item, null, content().readBytes().decodeToString())
            uploaded(item, edited)
            once({ afterUpload }) { afterUpload = null }
            return item.file
        }
        override fun rename(id: String, name: String): RemoteFile { val item = get(id); change(item, name, null); return item.file }
        override fun trash(id: String) { items.filter { it.file.id == id }.forEach { it.trashed = true } }
        override fun setStar(id: String, value: String) { get(id).let { it.file = it.file.copy(star = value) } }
        override fun star(id: String) = items.single { it.file.id == id }.file.star
        override fun property(id: String, key: String): String? {
            check(key == RecordedDate.PROPERTY)
            return get(id).file.recorded.ifEmpty { null }
        }
        override fun setProperty(id: String, key: String, value: String) {
            check(key == RecordedDate.PROPERTY)
            get(id).let { it.file = it.file.copy(recorded = value, modified = clock.tick()) }
        }
        override fun markRead(id: String) { get(id).let { it.file = it.file.copy(read = true, modified = clock.tick()) } }
        override fun setNoteId(id: String, noteId: String) { get(id).let { it.file = it.file.copy(noteId = noteId) } }
        override fun keepOriginal(id: String, revision: String, originSha256: String) {
            get(id).let { it.file = it.file.copy(originRevision = revision, originRevisionFor = originSha256) }
        }
        override fun downloadRevision(id: String, revision: String, sink: OutputStream) { sink.write(revisions.getValue(id to revision).toByteArray()) }
    }

    /** One device's audio folder: a file written or replaced here gets the next tick as its time, a rename keeps it. */
    private class SharedFolder(val clock: Clock) : LocalFolder {
        val data = linkedMapOf<String, String>()
        val times = mutableMapOf<String, Long>()
        /** What the sync kept aside before replacing it (on Windows: the ".replaced" folder). */
        val kept = linkedMapOf<String, String>()

        private fun stamp(n: String) = LocalFile(n, data.getValue(n).toByteArray().size.toLong(), times.getValue(n))
        override fun list() = data.keys.map { stamp(it) }
        override fun stat(name: String) = if (name in data) stamp(name) else null
        /** Files that cannot be read now, as when another app has them open. */
        var locked = emptySet<String>()
        override fun open(name: String): InputStream = if (name in locked) throw java.io.IOException("$name is in use") else ByteArrayInputStream(data.getValue(name).toByteArray())
        override fun write(name: String, mime: String, writer: (OutputStream) -> Unit): LocalFile {
            val out = ByteArrayOutputStream()
            writer(out)
            data[name] = out.toString(); times[name] = clock.tick()
            return stamp(name)
        }
        override fun rename(from: String, to: String): LocalFile? {
            if (to in data) return null
            data[to] = data.remove(from)!!; times[to] = times.remove(from)!!
            return stamp(to)
        }
        override fun remove(name: String) { data.remove(name); times.remove(name) }
        override fun keepReplaced(name: String) { kept[name] = data.getValue(name) }
    }

    private class SharedStars : StarStore {
        private val data = mutableMapOf<String, Star>()
        override fun get(name: String) = data[name.lowercase()]
        override fun put(name: String, star: Star) { data[name.lowercase()] = star }
        override fun move(oldName: String, newName: String) { data.remove(oldName.lowercase())?.let { data[newName.lowercase()] = it } }
    }

    private inner class Device(private val clock: Clock) {
        val stars = SharedStars()
        /** The audio folder in use, and the sync state of each folder (on Android [SyncFolders] keeps them apart). */
        var folder = SharedFolder(clock)
        var state = linkedMapOf<String, SyncEntry>()
        var folderChanged = false
        private val folders = mutableMapOf("audio" to (folder to state))
        fun useFolder(name: String) {
            val (f, s) = folders.getOrPut(name) { SharedFolder(clock) to linkedMapOf() }
            folder = f; state = s; folderChanged = true
        }
        val problems = mutableMapOf<String, String>()
    }

    @TestFactory fun driveSync(): List<DynamicTest> = SharedCases.tests("drive-sync.json", "scenarios") { _, scenario -> play(scenario) }

    private fun play(scenario: JsonObject) {
        val clock = Clock()
        val drive = SharedDrive(clock)
        val aliases = mutableMapOf<String, SharedDrive.Item>()
        val devices = (scenario["devices"]?.let(::strings) ?: listOf("A")).associateWith { Device(clock) }
        fun deviceOf(step: JsonObject) = devices.getValue(str(step["device"]) ?: devices.keys.first())

        // "origin": the Drive file is an edit of this content, kept as a version unless "keptOriginal" is false.
        fun edited(item: SharedDrive.Item, step: JsonObject) {
            val original = str(step["origin"]) ?: return
            val sha = hex("SHA-256", original).uppercase()
            val kept = step["keptOriginal"]?.jsonPrimitive?.boolean != false
            item.file = item.file.copy(audioMark = "N", audioOrigin = sha, originRevision = if (kept) "original" else "", originRevisionFor = if (kept) sha else "")
        }

        fun apply(step: JsonObject) {
            str(step["drive"])?.let { op ->
                when (op) {
                    "put" -> {
                        val item = drive.put(str(step["name"])!!, str(step["content"])!!, str(step["noteId"]), step["created"]?.jsonPrimitive?.long)
                        str(step["as"])?.let { aliases[it] = item }
                        edited(item, step)
                        str(step["star"])?.let { item.file = item.file.copy(star = it) }
                        str(step["recorded"])?.let { item.file = item.file.copy(recorded = it) }
                        step["edited"]?.jsonPrimitive?.long?.let { item.file = item.file.copy(edited = clock.at(it)) }
                    }
                    "change" -> aliases.getValue(str(step["file"])!!).let { 
                        drive.change(it, str(step["name"]), str(step["content"])); edited(it, step)
                        str(step["recorded"])?.let { date -> it.file = it.file.copy(recorded = date) }
                    }
                    "trash" -> aliases.getValue(str(step["file"])!!).trashed = true
                    "restore" -> aliases.getValue(str(step["file"])!!).trashed = false
                    else -> error("Unknown drive step $op")
                }
                return
            }
            str(step["local"])?.let { op ->
                val folder = deviceOf(step).folder
                val t = clock.tick()
                when (op) {
                    "put" -> {
                        val name = str(step["name"])!!
                        val keepTime = step["keepTime"]?.jsonPrimitive?.boolean == true
                        val before = folder.times[name] ?: t
                        folder.data[name] = str(step["content"])!!
                        folder.times[name] = if (keepTime) before else t
                    }
                    "rename" -> assertTrue(folder.rename(str(step["from"])!!, str(step["to"])!!) != null, "rename ${step["from"]}")
                    "delete" -> folder.remove(str(step["name"])!!)
                    "star" -> deviceOf(step).stars.set(str(step["name"])!!, step["on"]!!.jsonPrimitive.boolean)
                    "useFolder" -> deviceOf(step).useFolder(str(step["name"])!!)
                    "loseState" -> deviceOf(step).state.clear()
                    else -> error("Unknown local step $op")
                }
                return
            }
            error("Unknown step $step")
        }
        drive.play = { steps -> steps.forEach { apply(it.jsonObject) } }

        fun sync(d: Device) {
            DriveSync(drive, d.folder, "F", d.state, {}, problems = d.problems, stars = d.stars, now = { clock.millis }, zone = java.time.ZoneOffset.UTC, folderChanged = d.folderChanged).run()
            d.folderChanged = false
            d.stars.sync(drive, drive.list("F"))
        }

        for (node in scenario.getValue("steps").jsonArray) {
            val step = node.jsonObject
            val which = str(step["sync"])
            if (which == null) { apply(step); continue }
            val device = devices.getValue(which)
            drive.duringDownload = step["duringDownload"]?.jsonArray
            drive.afterUpload = step["afterUpload"]?.jsonArray
            drive.failUpdateAt = step["failUpdateAt"]?.jsonPrimitive?.int?.let { drive.updates + it } ?: 0
            str(step["loseAnswer"])?.let { alias -> drive.loseAnswer = { aliases[alias] = it } }
            val fails = step["fails"]?.jsonPrimitive?.boolean == true
            device.folder.locked = step["locked"]?.let(::strings).orEmpty().toSet()
            val error = runCatching { sync(device) }.exceptionOrNull()
            device.folder.locked = emptySet()
            drive.duringDownload = null; drive.afterUpload = null; drive.failUpdateAt = 0; drive.loseAnswer = null
            if (fails) assertTrue(error != null, "the sync was expected to fail")
            else if (error != null) throw AssertionError("sync on $which failed", error)
        }

        val expect = scenario.getValue("expect").jsonObject
        check(expect, drive, devices, aliases)
        if (expect["idle"]?.jsonPrimitive?.boolean != false) {
            // One more sync on every device changes nothing anywhere.
            val before = snapshot(drive, devices)
            devices.values.forEach { sync(it) }
            assertEquals(before, snapshot(drive, devices))
        }
    }

    private fun snapshot(drive: SharedDrive, devices: Map<String, Device>) = buildString {
        for (i in drive.items.filter { !it.trashed }.sortedBy { it.file.id }) appendLine("drive ${i.file.id} ${i.file.name} ${i.data} ${i.file.modified} ${i.file.noteId} ${i.file.recorded}")
        for ((name, d) in devices) for (n in d.folder.data.keys.sorted()) appendLine("$name $n ${d.folder.data[n]} ${d.folder.times[n]}")
    }

    /** Name to content; a list of contents stands for several files of that name (only Drive can hold those). */
    private fun map(e: kotlinx.serialization.json.JsonElement?) = e?.jsonObject?.flatMap { (name, v) ->
        if (v is JsonArray) v.map { "$name = ${str(it)}" } else listOf("$name = ${str(v)}")
    }?.sorted().orEmpty()

    private fun sorted(files: Map<String, String>) = files.map { "${it.key} = ${it.value}" }.sorted()

    private fun check(expect: JsonObject, drive: SharedDrive, devices: Map<String, Device>, aliases: Map<String, SharedDrive.Item>) {
        // The Drive file put up under this alias is still there (not trashed and uploaded again) and has this name now.
        expect["files"]?.jsonObject?.forEach { (alias, name) ->
            val item = aliases.getValue(alias)
            assertTrue(!item.trashed, "$alias went to the Drive trash")
            assertEquals(str(name), item.file.name, alias)
        }
        expect["trashed"]?.let(::strings)?.forEach { assertTrue(aliases.getValue(it).trashed, "$it is not in the Drive trash") }
        expect["noteOf"]?.jsonObject?.forEach { (name, id) -> assertEquals(str(id), drive.items.single { !it.trashed && it.file.name == name }.file.noteId, name) }
        val live = drive.items.filter { !it.trashed }
        assertEquals(map(expect["drive"]), live.map { "${it.file.name} = ${it.data}" }.sorted(), "Drive")
        val local = expect.getValue("local").jsonObject
        val kept = expect["keptAside"]?.jsonObject
        for ((name, d) in devices) {
            assertEquals(map(local[name]), sorted(d.folder.data), "files on $name")
            assertEquals(map(kept?.get(name)), sorted(d.folder.kept), "kept aside on $name")
            val problems = d.folder.data.keys.mapNotNull { f -> DriveSync.problemOf(d.problems, f)?.let { f to it } }.toMap()
            assertEquals(map(expect["problems"]?.jsonObject?.get(name)), sorted(problems), "problems on $name")
        }
        expect["recorded"]?.jsonObject?.forEach { (name, date) -> assertEquals(str(date).orEmpty(), live.single { it.file.name == name }.file.recorded, name) }
        expect["dates"]?.jsonObject?.forEach { (name, notes) ->
            val known = RecordedDate.byNote(devices.getValue(name).state.values)
            notes.jsonObject.forEach { (note, date) -> assertEquals(str(date), known[note.lowercase()]?.let(RecordedDate::encode), "$note on $name") }
        }
        expect["starred"]?.jsonObject?.let { starred ->
            for ((name, d) in devices) {
                val names = (drive.items.map { it.file.name } + d.folder.data.keys).map { it.substringBeforeLast('.') }.distinct().filter { d.stars.isStarred(it) }
                assertEquals(strings(starred.getValue(name)), names.sorted(), "starred on $name")
            }
        }
        val seen = mutableSetOf<String>()
        expect["notes"]?.jsonArray?.forEach { group ->
            val ids = strings(group).map { n -> live.single { it.file.name == n }.file.noteId }.distinct()
            assertTrue(ids.size == 1 && ids[0].isNotEmpty(), "one note id for $group, got $ids")
            assertTrue(seen.add(ids[0]), "the note of $group is not a note of its own")
        }
    }
}
