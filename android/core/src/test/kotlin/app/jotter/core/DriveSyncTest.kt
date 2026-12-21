package app.jotter.core

import java.io.ByteArrayInputStream
import java.io.InputStream
import java.io.OutputStream
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Drive's checksum of a file, as the real API gives it (lower-case hex). */
private fun md5Of(data: String) = java.security.MessageDigest.getInstance("MD5").digest(data.toByteArray()).toHexString()
private fun sha256Of(data: String) = java.security.MessageDigest.getInstance("SHA-256").digest(data.toByteArray()).toHexString()

private class FakeDrive : RemoteDrive {
    class Item(var file: RemoteFile, var data: String)
    val items = linkedMapOf<String, Item>()
    val trashed = mutableListOf<String>()
    var clock = 1_000L
    var nextId = 1
    var calls = mutableListOf<String>()

    fun put(name: String, data: String, md5: String = md5Of(data), modified: Long = ++clock, created: Long = modified): String {
        val id = "D${nextId++}"
        val rev = "R${++revs}"; revisions[id to rev] = data
        items[id] = Item(RemoteFile(id, name, "application/octet-stream", data.length.toLong(), md5, created, modified, sha256 = sha256Of(data), headRevision = rev), data)
        return id
    }
    fun change(id: String, data: String) {
        val rev = "R${++revs}"; revisions[id to rev] = data
        items.getValue(id).let { it.data = data; it.file = it.file.copy(size = data.length.toLong(), md5 = md5Of(data), modified = ++clock, sha256 = sha256Of(data), headRevision = rev) }
    }
    var revs = 0
    val revisions = mutableMapOf<Pair<String, String>, String>()
    val kept = mutableListOf<Pair<String, String>>()
    override fun keepOriginal(id: String, revision: String, originSha256: String) { kept += id to revision; items.getValue(id).let { it.file = it.file.copy(originRevision = revision, originRevisionFor = originSha256) } }
    override fun downloadRevision(id: String, revision: String, sink: OutputStream) { calls += "revision $id $revision"; sink.write(revisions.getValue(id to revision).toByteArray()) }
    fun trashOnDrive(id: String) { items.remove(id); trashed += id }

    override fun list(folderId: String) = items.values.map { it.file }
    var duringDownload: (() -> Unit)? = null
    var afterUpload: (() -> Unit)? = null
    override fun download(id: String, sink: OutputStream) {
        calls += "download $id"
        duringDownload?.invoke()
        sink.write(items.getValue(id).data.toByteArray())
    }
    override fun create(folderId: String, name: String, mime: String, audio: AudioProps?, noteId: String?, content: () -> InputStream): RemoteFile {
        calls += "create $name"
        val id = put(name, content().readBytes().decodeToString())
        afterUpload?.invoke()
        val item = items.getValue(id)
        item.file = item.file.copy(audioMark = audio?.mark?.substringBefore(':').orEmpty(), audioOrigin = audio?.origin.orEmpty(), noteId = noteId.orEmpty())
        return item.file
    }
    /** The upload with this number (1 = the first) fails, as when the connection drops. */
    var failUpdateAt = 0
    private var updates = 0
    override fun updateContent(id: String, mime: String, audio: AudioProps?, content: () -> InputStream): RemoteFile {
        if (++updates == failUpdateAt) throw java.io.IOException("connection lost")
        calls += "update $id"
        change(id, content().readBytes().decodeToString())
        afterUpload?.invoke()
        if (audio != null) items.getValue(id).let { it.file = it.file.copy(audioMark = audio.mark.substringBefore(':'), audioOrigin = audio.origin.orEmpty()) }
        return items.getValue(id).file
    }
    override fun rename(id: String, name: String): RemoteFile {
        calls += "rename $id $name"
        items.getValue(id).let { it.file = it.file.copy(name = name, modified = ++clock); return it.file }
    }
    override fun trash(id: String) { calls += "trash $id"; items.remove(id); trashed += id }
    override fun markRead(id: String) { calls += "read $id"; items.getValue(id).let { it.file = it.file.copy(read = true, modified = ++clock) } }
    val noteIdWrites = mutableListOf<String>()
    override fun setNoteId(id: String, noteId: String) { noteIdWrites += items.getValue(id).file.name; items.getValue(id).let { it.file = it.file.copy(noteId = noteId) } }
    fun noteOf(name: String) = items.values.single { it.file.name == name }.file.noteId
    fun names() = items.values.map { it.file.name }.sorted()
}

private class FakeFolder : LocalFolder {
    val data = linkedMapOf<String, String>()
    val times = mutableMapOf<String, Long>()
    val removed = mutableListOf<String>()
    val kept = mutableListOf<String>()
    var clock = 10_000L
    var failWrites = false
    var refuseRename = false

    fun put(name: String, text: String) { data[name] = text; times[name] = ++clock }
    private fun stamp(n: String) = LocalFile(n, data.getValue(n).length.toLong(), times.getValue(n))
    override fun list() = data.keys.map { stamp(it) }
    override fun stat(name: String) = if (name in data) stamp(name) else null
    override fun open(name: String): InputStream = ByteArrayInputStream(data.getValue(name).toByteArray())
    override fun write(name: String, mime: String, writer: (OutputStream) -> Unit): LocalFile {
        val out = java.io.ByteArrayOutputStream()
        writer(out)
        if (failWrites) error("disk full")
        put(name, out.toString()); return stamp(name)
    }
    override fun rename(from: String, to: String): LocalFile? {
        if (refuseRename || to in data) return null
        data[to] = data.remove(from)!!; times[to] = times.remove(from)!!; return stamp(to)
    }
    override fun remove(name: String) { data.remove(name); times.remove(name); removed += name }
    override fun keepReplaced(name: String) { kept += name }
    val marks = mutableMapOf<String, String>()
    val origins = mutableMapOf<String, String>()
    override fun audioMark(name: String) = marks[name]?.let { AudioProps(it, origins[name]) }
    /** Untouched originals here, by their SHA-256 (as the Backup folder holds them). */
    val originals = mutableMapOf<String, String>()
    var keeps = false
    override val keepsOriginals get() = keeps
    override fun originalOf(name: String): (() -> InputStream)? = origins[name]?.let { originals[it] }?.let { text -> { ByteArrayInputStream(text.toByteArray()) } }
    override fun hasOriginal(origin: String) = origin in originals
    override fun adoptOriginal(name: String, origin: String, writer: (OutputStream) -> Unit): Boolean {
        val out = java.io.ByteArrayOutputStream(); writer(out)
        if (!sha256Of(out.toString()).equals(origin, ignoreCase = true)) return false
        originals[origin] = out.toString(); return true
    }
}

class DriveSyncTest {
    private val drive = FakeDrive()
    private val folder = FakeFolder()
    private val state = linkedMapOf<String, SyncEntry>()

    private fun sync() = DriveSync(drive, folder, "F", state, {}).run()

    // Combined cases from the review of 1.1.2-Alpha1: a rename on one side together with a change on the other.
    private val old = "2026-12-21 0503.m4a"
    private val titled = "2026-12-21 0503 - Test.m4a"

    @Test fun phoneEditsOfflineDesktopRetitlesAndEditsAndThePhoneIsNewer() {
        val id = drive.put(old, "recorded")
        sync()
        folder.put(old, "edited on the phone")   // later than anything on Drive (the folder clock runs ahead)
        drive.rename(id, titled); drive.change(id, "edited on the desktop")
        sync()
        assertEquals("edited on the phone", folder.data[titled])
        assertEquals("edited on the phone", drive.items.getValue(id).data)   // the newer version reached Drive
        assertEquals(listOf(titled), drive.items.values.map { it.file.name })
    }

    @Test fun phoneEditsOfflineDesktopRetitlesAndEditsLaterAndThePhoneVersionIsKept() {
        val id = drive.put(old, "recorded")
        sync()
        folder.put(old, "edited on the phone")
        drive.clock = 50_000   // the desktop edit is the newer one
        drive.rename(id, titled); drive.change(id, "edited on the desktop")
        sync()
        assertEquals("edited on the desktop", folder.data[titled])
        assertEquals(listOf(titled), folder.kept)   // the phone version was saved before it was replaced
    }

    @Test fun phoneEditsOfflineDesktopOnlyRetitlesAndThePhoneEditIsStillUploaded() {
        val id = drive.put(old, "recorded")
        sync()
        folder.put(old, "edited on the phone")
        drive.rename(id, titled)
        sync()
        assertEquals(setOf(titled), folder.data.keys)
        assertEquals("edited on the phone", drive.items.getValue(id).data)
        drive.calls.clear()
        sync()
        assertTrue(drive.calls.isEmpty(), "nothing left to transfer: ${drive.calls}")
    }

    @Test fun phoneRetitlesWhileTheDesktopEditsAndOneNoteRemains() {
        val id = drive.put(old, "recorded")
        sync()
        folder.rename(old, titled)
        drive.change(id, "edited on the desktop")
        sync()
        assertEquals(listOf(titled), drive.items.values.map { it.file.name })
        assertEquals(setOf(titled), folder.data.keys)
        assertEquals("edited on the desktop", folder.data[titled])
        assertEquals("edited on the desktop", drive.items.getValue(id).data)
    }

    @Test fun bothDevicesRetitleAndOneNoteRemainsUnderTheDriveName() {
        val id = drive.put(old, "recorded")
        sync()
        folder.rename(old, titled)
        drive.rename(id, "2026-12-21 0503 - Other.m4a")
        assertEquals(1, sync().renamed)   // the note list has to show the Drive title
        assertEquals(listOf("2026-12-21 0503 - Other.m4a"), drive.items.values.map { it.file.name })
        assertEquals(setOf("2026-12-21 0503 - Other.m4a"), folder.data.keys)
    }

    // From the third review: Android must never trash a newer Drive version because a rename could not be settled.
    private fun assertDriveKept(id: String, content: String) {
        assertFalse(id in drive.trashed, "the Drive file was trashed")
        assertEquals(content, drive.items.getValue(id).data)
    }

    @Test fun bothDevicesGiveTheSameTitleAndTheDesktopEditIsKept() {
        val id = drive.put(old, "recorded")
        sync()
        folder.rename(old, titled)
        drive.clock = 50_000
        drive.rename(id, titled); drive.change(id, "edited on the desktop")
        sync()
        assertDriveKept(id, "edited on the desktop")
        assertEquals(mapOf(titled to "edited on the desktop"), folder.data.toMap())
        assertEquals(listOf(titled), drive.items.values.map { it.file.name })
    }

    @Test fun aDownloadThatFailsAfterFollowingADriveRenameDoesNotTrashTheDriveVersion() {
        val id = drive.put(old, "recorded")
        sync()
        drive.clock = 50_000
        drive.rename(id, titled); drive.change(id, "edited on the desktop")
        folder.failWrites = true
        runCatching { sync() }   // the phone storage is full
        folder.failWrites = false
        sync()
        assertDriveKept(id, "edited on the desktop")
        assertEquals(mapOf(titled to "edited on the desktop"), folder.data.toMap())
    }

    @Test fun aLocalRenameThatFailsLeavesTheDriveVersionAloneUntilItWorks() {
        val id = drive.put(old, "recorded")
        sync()
        folder.rename(old, titled)
        drive.clock = 50_000
        drive.rename(id, "2026-12-21 0503 - Other.m4a"); drive.change(id, "edited on the desktop")
        folder.refuseRename = true
        sync()
        assertDriveKept(id, "edited on the desktop")
        assertEquals(listOf("2026-12-21 0503 - Other.m4a"), drive.items.values.map { it.file.name })   // nothing uploaded meanwhile
        folder.refuseRename = false
        sync()
        assertDriveKept(id, "edited on the desktop")
        assertEquals(mapOf("2026-12-21 0503 - Other.m4a" to "edited on the desktop"), folder.data.toMap())
    }

    @Test fun aNoteRemovedHereButEditedOnDriveIsBroughtBackNotTrashed() {
        val id = drive.put(old, "recorded")
        folder.put("other.txt", "another note")   // the folder is not empty (an empty listing never trashes anything)
        sync()
        folder.remove(old)
        drive.change(id, "edited on the desktop")
        sync()
        assertDriveKept(id, "edited on the desktop")
        assertEquals("edited on the desktop", folder.data[old])
    }

    @Test fun theTranscriptFollowsWhenBothDevicesTitleANewRecordingDifferently() {
        val id = drive.put(old, "recorded")
        sync()
        folder.rename(old, "2026-12-21 0503 - Phone.m4a"); folder.put("2026-12-21 0503 - Phone.txt", "phone transcript")
        drive.rename(id, "2026-12-21 0503 - Desktop.m4a"); drive.put("2026-12-21 0503 - Desktop.txt", "desktop transcript")
        sync()
        val note = setOf("2026-12-21 0503 - Desktop.m4a", "2026-12-21 0503 - Desktop.txt")
        assertEquals(note, folder.data.keys)
        assertEquals(note, drive.items.values.map { it.file.name }.toSet())
    }

    @Test fun aHeldDriveRenameNeverLetsTheOlderLocalVersionOverwriteTheNewerDriveFile() {
        val id = drive.put(old, "recorded")
        sync()
        folder.put(old, "edited on the phone")
        drive.clock = 50_000   // the desktop edit is the newer one
        drive.rename(id, titled); drive.change(id, "edited on the desktop")
        folder.refuseRename = true   // the phone cannot take the new name
        sync(); sync()
        assertEquals("edited on the desktop", drive.items.getValue(id).data)
        assertEquals(listOf(titled), drive.items.values.map { it.file.name })   // the desktop title is not rolled back
        assertTrue(drive.calls.none { it.startsWith("update") }, "no upload: ${drive.calls}")
        assertEquals("edited on the phone", folder.data[old])
        folder.refuseRename = false
        sync()
        assertEquals(mapOf(titled to "edited on the desktop"), folder.data.toMap())
    }

    @Test fun aTranscriptMadeHereFollowsARecordingRenamedOnDrive() {
        val id = drive.put(old, "recorded")
        sync()
        folder.put("2026-12-21 0503.txt", "phone transcript")   // created here while the desktop gave the recording a title
        drive.rename(id, "2026-12-21 0503 - Desktop.m4a")
        sync()
        val note = setOf("2026-12-21 0503 - Desktop.m4a", "2026-12-21 0503 - Desktop.txt")
        assertEquals(note, folder.data.keys)
        assertEquals(note, drive.items.values.map { it.file.name }.toSet())
        assertEquals("phone transcript", folder.data["2026-12-21 0503 - Desktop.txt"])
    }

    @Test fun aFileOfTheSameSizeButOtherContentIsNotTakenForTheSame() {
        drive.clock = 50_000
        folder.put("n.txt", "11:00")
        val id = drive.put("n.txt", "10:00")   // newer on Drive
        sync()
        assertEquals("10:00", folder.data["n.txt"])
        assertEquals(listOf("n.txt"), folder.kept)
        assertEquals("10:00", drive.items.getValue(id).data)
    }

    @Test fun aNewerLocalFileOfTheSameSizeReplacesTheDriveContent() {
        val id = drive.put("n.txt", "10:00")
        folder.put("n.txt", "11:00")   // newer here
        sync()
        assertEquals("11:00", drive.items.getValue(id).data)
        assertEquals("11:00", folder.data["n.txt"])
    }

    @Test fun theSameFileOnBothSidesIsOnlyLinked() {
        drive.put("n.txt", "10:00")
        folder.put("n.txt", "10:00")
        sync()
        assertTrue(drive.calls.isEmpty(), "nothing transferred: ${drive.calls}")
    }

    @Test fun audioMarkFollowsRenameButNotARestoredRecording() {
        val id = drive.put("a.wav", "audio")
        val item = drive.items.getValue(id)
        item.file = item.file.copy(audioMark = "NT", sha256 = java.security.MessageDigest.getInstance("SHA-256").digest("audio".toByteArray()).toHexString())
        sync()
        assertEquals("NT", state.getValue(id).audioMark)
        folder.rename("a.wav", "b.wav")
        sync()
        assertEquals("NT", state.values.single().audioMark)
        val next = drive.items.values.single()
        next.file = next.file.copy(audioMark = "")
        drive.change(next.file.id, "original")
        sync()
        assertEquals("", state.values.single().audioMark)
    }

    @Test fun aRecordingThatGotItsTitleIsRenamedOnDriveNotUploadedAgain() {
        val id = drive.put("2026-12-21 0503.m4a", "audio")
        sync()
        // Titled and normalized here: new name, new content.
        folder.data.remove("2026-12-21 0503.m4a"); folder.times.remove("2026-12-21 0503.m4a")
        folder.put("2026-12-21 0503 - Test.m4a", "audio, louder")
        val report = sync()
        assertTrue("rename $id 2026-12-21 0503 - Test.m4a" in drive.calls)
        assertEquals(0, report.trashedOnDrive)
        assertEquals(listOf("2026-12-21 0503 - Test.m4a"), drive.items.values.map { it.file.name })
        assertEquals(id, drive.items.keys.single())   // the same Drive file, so other devices follow the rename
        assertEquals("audio, louder", drive.items.getValue(id).data)
        drive.calls.clear()
        assertEquals(0, sync().uploaded)
    }

    @Test fun twoNewFilesOfOneMinuteAreNeverTakenForARename() {
        drive.put("2026-12-21 0503.m4a", "audio")
        sync()
        folder.data.remove("2026-12-21 0503.m4a"); folder.times.remove("2026-12-21 0503.m4a")
        folder.put("2026-12-21 0503 - One.m4a", "one")
        folder.put("2026-12-21 0503 - Two.m4a", "two")
        sync()
        assertTrue(drive.calls.none { it.startsWith("rename") })
        assertEquals(setOf("2026-12-21 0503 - One.m4a", "2026-12-21 0503 - Two.m4a"), drive.items.values.map { it.file.name }.toSet())
    }

    @Test fun theDigestOfTheOriginalTravelsWithAnEditedRecordingAlsoThroughARename() {
        val origin = "EF".repeat(32)
        folder.put("a.m4a", "edited")
        folder.marks["a.m4a"] = "N:" + "AB".repeat(32)
        folder.origins["a.m4a"] = origin
        sync()
        assertEquals(origin, drive.items.values.single().file.audioOrigin)
        assertEquals(origin, state.values.single().audioOrigin)

        // Renamed on another device: the new Drive file keeps mark and origin as long as the audio is the same.
        val other = linkedMapOf<String, SyncEntry>()
        val phone = FakeFolder()
        val item = drive.items.values.single()
        item.file = item.file.copy(sha256 = java.security.MessageDigest.getInstance("SHA-256").digest("edited".toByteArray()).toHexString())
        DriveSync(drive, phone, "F", other, {}).run()
        phone.rename("a.m4a", "b.m4a")
        DriveSync(drive, phone, "F", other, {}).run()
        val renamed = drive.items.values.single().file
        assertEquals("b.m4a", renamed.name)
        assertEquals("N", renamed.audioMark)
        assertEquals(origin, renamed.audioOrigin)
    }

    @Test fun recordingsEditedHereAreUploadedWithTheirMark() {
        folder.put("a.m4a", "raw")
        folder.marks["a.m4a"] = "D:" + "AB".repeat(32)
        sync()
        assertEquals("D", drive.items.values.single().file.audioMark)
        folder.put("a.m4a", "edited")
        folder.marks["a.m4a"] = "NTD:" + "CD".repeat(32)
        sync()
        assertEquals("NTD", drive.items.values.single().file.audioMark)
    }

    @Test fun newDriveFilesAreDownloaded() {
        drive.put("2026-12-20 1000 Idea.m4a", "audio"); drive.put("2026-12-20 1000 Idea.txt", "words")
        val r = sync()
        assertEquals(2, r.downloaded)
        assertEquals("audio", folder.data["2026-12-20 1000 Idea.m4a"])
        assertTrue(r.localChanged)
    }

    @Test fun secondRunChangesNothingAndUploadsNothing() {
        drive.put("a.m4a", "x"); folder.put("b.txt", "y")
        sync()
        drive.calls.clear()
        val r = sync()
        assertEquals(DriveSyncReport(), r)
        assertTrue(drive.calls.isEmpty())
    }

    @Test fun downloadedFilesAreNotUploadedBack() {
        drive.put("a.m4a", "x")
        sync(); drive.calls.clear(); sync()
        assertTrue(drive.calls.none { it.startsWith("update") || it.startsWith("create") })
    }

    @Test fun newLocalFilesAreUploaded() {
        folder.put("n.m4a", "voice"); folder.put("n.tmp", "ignored")
        val r = sync()
        assertEquals(1, r.uploaded)
        assertEquals(listOf("n.m4a"), drive.items.values.map { it.file.name })
    }

    @Test fun driveRenameIsAppliedLocallyWithoutRedownload() {
        val id = drive.put("2026-12-20 1000.m4a", "audio")
        sync(); drive.calls.clear()
        drive.rename(id, "2026-12-20 1000 - Title.m4a"); drive.calls.clear()   // the rename itself happened on Drive
        val r = sync()
        assertEquals(1, r.renamed)
        assertEquals(setOf("2026-12-20 1000 - Title.m4a"), folder.data.keys)
        assertTrue(drive.calls.isEmpty(), "content did not change, nothing is transferred: ${drive.calls}")
    }

    @Test fun refusedRenameIsRetriedAndNothingIsLost() {
        val id = drive.put("a.m4a", "audio"); sync()
        drive.rename(id, "b.m4a"); folder.refuseRename = true
        assertEquals(0, sync().renamed)
        assertEquals(setOf("a.m4a"), folder.data.keys)
        folder.refuseRename = false
        assertEquals(1, sync().renamed)
        assertEquals(setOf("b.m4a"), folder.data.keys)
        assertTrue(drive.trashed.isEmpty())
    }

    @Test fun changedDriveContentIsDownloaded() {
        val id = drive.put("a.txt", "old"); sync()
        drive.change(id, "new text")
        assertEquals(1, sync().downloaded)
        assertEquals("new text", folder.data["a.txt"])
        drive.calls.clear(); sync()
        assertTrue(drive.calls.isEmpty())
    }

    @Test fun failedDownloadLeavesTheLinkOpenForARetry() {
        val id = drive.put("a.txt", "old"); sync()
        drive.change(id, "new"); folder.failWrites = true
        runCatching { sync() }
        folder.failWrites = false
        assertEquals(1, sync().downloaded)
        assertEquals("new", folder.data["a.txt"])
    }

    @Test fun trashedOnDriveRemovesTheLocalCopy() {
        val id = drive.put("a.m4a", "audio"); drive.put("keep.m4a", "k"); sync()
        drive.trashOnDrive(id)
        val r = sync()
        assertEquals(1, r.removedLocally)
        assertEquals(listOf("a.m4a"), folder.removed)
        assertEquals(setOf("keep.m4a"), folder.data.keys)
        assertTrue(drive.calls.none { it.startsWith("create") }, "must not upload it again")
    }

    @Test fun aFileReplacedOnDriveUnderTheSameNameIsNotRemovedHere() {
        // Another file of the same name took its place (uploaded again): no deletion, same rule as the Windows app.
        val id = drive.put("a.m4a", "audio"); drive.put("keep.m4a", "k"); sync()
        drive.trashOnDrive(id); val again = drive.put("a.m4a", "audio")
        val r = sync()
        assertEquals(0, r.removedLocally)
        assertTrue(folder.removed.isEmpty())
        assertEquals("audio", folder.data["a.m4a"])
        assertEquals("a.m4a", state[again]?.name)
        assertTrue(drive.calls.none { it == "download $again" }, "the same content is only linked")
    }

    @Test fun trashedOnDriveButChangedHereIsKeptAndUploadedAgain() {
        val id = drive.put("a.txt", "v1"); sync()
        drive.trashOnDrive(id); folder.put("a.txt", "v2 edited here")
        val r = sync()
        assertEquals(0, r.removedLocally)
        assertEquals(1, r.uploaded)
        assertEquals("v2 edited here", drive.items.values.single().data)
    }

    @Test fun emptyDriveListingNeverRemovesLocalFiles() {
        val id = drive.put("a.m4a", "audio"); sync()
        drive.trashOnDrive(id)
        val r = sync()
        assertEquals(0, r.removedLocally)
        assertEquals(1, r.uploaded)
    }

    @Test fun localDeleteGoesToTheDriveTrash() {
        drive.put("a.m4a", "x"); val keep = drive.put("b.m4a", "y"); sync()
        folder.data.remove("a.m4a"); folder.times.remove("a.m4a")
        val r = sync()
        assertEquals(1, r.trashedOnDrive)
        assertEquals(listOf(keep), drive.items.keys.toList())
    }

    @Test fun emptyLocalListingNeverTrashesOnDrive() {
        drive.put("a.m4a", "x"); sync()
        folder.data.clear(); folder.times.clear()
        assertEquals(0, sync().trashedOnDrive)
        assertEquals(1, drive.items.size)
    }

    @Test fun localEditIsUploaded() {
        drive.put("a.txt", "v1"); sync()
        folder.put("a.txt", "v2 local")
        assertEquals(1, sync().uploaded)
        assertEquals("v2 local", drive.items.values.single().data)
    }

    @Test fun bothChangedNewerDriveWinsAndKeepsTheLocalVersion() {
        val id = drive.put("a.txt", "v1"); sync()
        folder.put("a.txt", "local edit")
        drive.change(id, "drive edit"); drive.items.getValue(id).let { it.file = it.file.copy(modified = folder.times.getValue("a.txt") + 1) }
        sync()
        assertEquals("drive edit", folder.data["a.txt"])
        assertEquals(listOf("a.txt"), folder.kept)
    }

    @Test fun bothChangedNewerLocalWins() {
        val id = drive.put("a.txt", "v1"); sync()
        drive.change(id, "drive edit"); drive.items.getValue(id).let { it.file = it.file.copy(modified = 5) }
        folder.put("a.txt", "local edit")
        sync()
        assertEquals("local edit", drive.items.getValue(id).data)
        assertEquals("local edit", folder.data["a.txt"])
    }

    @Test fun lostStateLinksIdenticalFilesInsteadOfDuplicating() {
        drive.put("a.m4a", "same"); folder.put("a.m4a", "same")
        val r = sync()
        assertEquals(DriveSyncReport(), r)
        assertEquals(1, drive.items.size)
    }

    @Test fun migratedStateAdoptsWithoutTransfer() {
        val id = drive.put("a.m4a", "same"); folder.put("a.m4a", "same")
        state[id] = SyncEntry("a.m4a", localSize = 4, localModified = folder.times.getValue("a.m4a"))
        val r = sync()
        assertEquals(DriveSyncReport(), r)
        assertTrue(drive.calls.isEmpty())
        assertFalse(state.getValue(id).remoteUnknown)
    }

    @Test fun unsafeAndUnsupportedDriveNamesAreIgnored() {
        drive.put("../evil.txt", "x"); drive.put(".hidden.txt", "x"); drive.put("doc.pdf", "x"); drive.put("ok.txt", "x")
        sync()
        assertEquals(setOf("ok.txt"), folder.data.keys)
    }

    @Test fun driveDuplicatesAreIgnoredOldestWins() {
        drive.put("a.txt", "newer", created = 50); drive.put("a.txt", "older", created = 10)
        sync()
        assertEquals("older", folder.data["a.txt"])
    }

    @Test fun localFileNamedLikeDriveFileWithOtherContentNewerDriveWins() {
        folder.put("a.txt", "local"); drive.put("a.txt", "remote!!", modified = 99_999)
        sync()
        assertEquals("remote!!", folder.data["a.txt"])
        assertEquals(listOf("a.txt"), folder.kept)
        assertNull(folder.stat("a.txt.bak"))
    }

    // Persistent note ids: a recording and its transcript are paired by the id on Drive, not by their names.

    private val titledText = "2026-12-21 0503 - Test.txt"
    private val oldText = "2026-12-21 0503.txt"

    @Test fun existingFilesGetNoteIdsFromTheirNamesWithoutBeingRenamed() {
        drive.put(titled, "recorded"); drive.put(titledText, "transcript"); drive.put("2026-12-21 0600.m4a", "other")
        sync()
        assertEquals(drive.noteOf(titled), drive.noteOf(titledText))
        assertTrue(drive.noteOf(titled) != drive.noteOf("2026-12-21 0600.m4a"))
        assertTrue(drive.items.values.all { NoteIds.valid(it.file.noteId) })
        assertTrue(drive.calls.none { it.startsWith("rename") })
        assertEquals(listOf(titled, titledText, "2026-12-21 0600.m4a"), drive.names())
        assertEquals(drive.noteOf(titled), state.values.single { it.name == titled }.noteId)
        drive.noteIdWrites.clear(); drive.calls.clear()
        assertEquals(DriveSyncReport(), sync())
        assertTrue(drive.noteIdWrites.isEmpty() && drive.calls.isEmpty())   // settled: nothing is written again
    }

    @Test fun filesSyncedBeforeNoteIdsGetThemWithoutAnyTransfer() {
        drive.put(titled, "recorded"); drive.put(titledText, "transcript")
        sync()
        drive.items.values.forEach { it.file = it.file.copy(noteId = "") }   // as an older version left them
        drive.calls.clear()
        assertEquals(DriveSyncReport(), sync())
        assertTrue(drive.calls.isEmpty())
        assertTrue(drive.noteOf(titled).isNotEmpty())
        assertEquals(drive.noteOf(titled), drive.noteOf(titledText))
    }

    @Test fun aNewNoteIsUploadedWithOneIdForRecordingAndTranscript() {
        folder.put(titled, "recorded"); folder.put(titledText, "transcript"); folder.put("2026-12-21 0600.m4a", "other")
        sync()
        assertTrue(drive.noteOf(titled).isNotEmpty())
        assertEquals(drive.noteOf(titled), drive.noteOf(titledText))
        assertTrue(drive.noteOf(titled) != drive.noteOf("2026-12-21 0600.m4a"))
        assertTrue(drive.noteIdWrites.isEmpty())   // set with the upload, no extra request
    }

    @Test fun aTranscriptMadeLaterJoinsTheNoteOfItsRecording() {
        drive.put(old, "recorded")
        sync()
        folder.put(oldText, "transcript")
        sync()
        assertEquals(drive.noteOf(old), drive.noteOf(oldText))
    }

    @Test fun aSyncedTranscriptFollowsItsRecordingRenamedOnAnotherDevice() {
        // Name-based pairing could only move a transcript that was not on Drive yet; the id also finds one that is.
        val audio = drive.put(old, "recorded"); drive.put(oldText, "transcript")
        sync()
        drive.rename(audio, titled)   // e.g. an older app version renamed only the recording
        val r = sync()
        assertEquals(setOf(titled, titledText), folder.data.keys)
        assertEquals(listOf(titled, titledText), drive.names())
        assertEquals(1, r.paired)
        assertTrue(r.localChanged)
        assertEquals("transcript", folder.data[titledText])
        drive.calls.clear()
        assertEquals(DriveSyncReport(), sync())
        assertTrue(drive.calls.isEmpty(), "nothing left to transfer: ${drive.calls}")
    }

    @Test fun titledHereWhileRetitledElsewhereRecordingAndSyncedTranscriptEndUpUnderOneName() {
        val audio = drive.put(old, "recorded"); drive.put(oldText, "transcript")
        sync()
        folder.rename(old, titled); folder.rename(oldText, titledText)
        drive.rename(audio, "2026-12-21 0503 - Other.m4a")
        sync()
        val note = listOf("2026-12-21 0503 - Other.m4a", "2026-12-21 0503 - Other.txt")
        assertEquals(note.toSet(), folder.data.keys)
        assertEquals(note, drive.names())
        assertTrue(drive.trashed.isEmpty())
        assertEquals(2, drive.items.size)   // the transcript was renamed, not uploaded again
        assertEquals("transcript", folder.data["2026-12-21 0503 - Other.txt"])
    }

    @Test fun aTranscriptDoesNotTakeItsRecordingsNameWhenAnotherFileHasIt() {
        val audio = drive.put(old, "recorded"); val text = drive.put(oldText, "transcript")
        sync()
        val other = drive.put(titledText, "another note's transcript")
        drive.setNoteId(other, "someone-else")
        drive.rename(audio, titled)
        sync()
        assertEquals(oldText, drive.items.getValue(text).file.name)
        assertEquals("transcript", folder.data[oldText])
        assertEquals("another note's transcript", folder.data[titledText])
    }

    @Test fun aCopyMadeOnDriveBecomesANoteOfItsOwn() {
        drive.put(old, "recorded")
        sync()
        val copy = drive.put("Copy of $old", "recorded")
        drive.setNoteId(copy, drive.noteOf(old))   // Drive's "Make a copy" keeps the properties
        sync()
        assertTrue(drive.noteOf(old) != drive.noteOf("Copy of $old"))
        assertEquals("recorded", folder.data["Copy of $old"])
    }

    @Test fun aHeldRenameDoesNotMoveTheTranscript() {
        val audio = drive.put(old, "recorded"); val text = drive.put(oldText, "transcript")
        sync()
        folder.put(titled, "another recording")   // the Drive name is taken here
        drive.rename(audio, titled)
        sync()
        assertEquals(oldText, drive.items.getValue(text).file.name)
        assertEquals("transcript", folder.data[oldText])
        assertEquals("recorded", folder.data[old])
    }

    // The untouched original of an edited recording is kept on Drive as a version of its file, so every device can restore it.

    private val original = "original audio"
    private val origin = sha256Of(original)

    /** What normalizing does here: the original into the Backup folder, the edited audio in its place, with its receipt. */
    private fun FakeFolder.edit(name: String, content: String) {
        originals[origin] = original
        put(name, content); marks[name] = "N:" + sha256Of(content).uppercase(); origins[name] = origin
    }

    private inner class Phone {
        val folder = FakeFolder().apply { keeps = true }
        val state = linkedMapOf<String, SyncEntry>()
        fun sync() = DriveSync(drive, folder, "F", state, {}).run()
    }

    @Test fun anEditKeepsTheOriginalOnDriveAndAnotherDeviceFetchesIt() {
        folder.keeps = true
        val id = drive.put("note.m4a", original)
        val phone = Phone()
        sync(); phone.sync()
        folder.edit("note.m4a", "normalized")
        sync()
        val (file, rev) = drive.kept.single()
        assertEquals(id, file)
        assertEquals(original, drive.revisions.getValue(id to rev))
        assertEquals("normalized", drive.items.getValue(id).data)
        assertEquals(rev, drive.items.getValue(id).file.originRevision)

        val r = phone.sync()
        assertEquals(1, r.originals)
        assertEquals("normalized", phone.folder.data["note.m4a"])
        assertEquals(original, phone.folder.originals[origin])
        assertEquals(0, phone.sync().originals)   // only once
    }

    @Test fun aRecordingEditedBeforeItsFirstUploadPutsItsOriginalUpFirst() {
        folder.keeps = true
        folder.edit("note.m4a", "normalized")
        sync()
        val (id, rev) = drive.kept.single()
        assertEquals(original, drive.revisions.getValue(id to rev))
        assertEquals(listOf("note.m4a"), drive.names())
        assertEquals("normalized", drive.items.getValue(id).data)
        val phone = Phone()
        phone.sync()
        assertEquals(original, phone.folder.originals[origin])
    }

    @Test fun withoutBackupsNothingIsKeptOrFetched() {
        drive.put("note.m4a", original)
        sync()
        folder.edit("note.m4a", "normalized")
        sync()
        assertTrue(drive.kept.isEmpty())
    }

    @Test fun aKeptVersionThatIsNotTheOriginalIsNotUsedAndNotFetchedAgain() {
        folder.keeps = true
        val id = drive.put("note.m4a", original)
        val phone = Phone()
        sync(); phone.sync()
        folder.edit("note.m4a", "normalized")
        sync()
        drive.revisions[drive.kept.single()] = "something else"
        assertEquals(0, phone.sync().originals)
        assertTrue(phone.folder.originals.isEmpty())
        drive.calls.clear()
        phone.sync()
        assertTrue(drive.calls.isEmpty(), "nothing fetched again: ${drive.calls}")
        assertEquals(origin, drive.items.getValue(id).file.audioOrigin)
    }

    @Test fun aSecondEditKeepsTheSameOriginal() {
        folder.keeps = true
        drive.put("note.m4a", original)
        sync()
        folder.edit("note.m4a", "normalized")
        sync()
        folder.edit("note.m4a", "normalized and trimmed")
        sync()
        assertEquals(1, drive.kept.size)
    }

    // Review of 214777b.

    @Test fun anUploadCutShortAfterTheOriginalResumesWithTheEdit() {
        folder.keeps = true
        folder.edit("note.m4a", "normalized")
        drive.failUpdateAt = 1   // the original is up, the edit is not
        kotlin.test.assertFailsWith<java.io.IOException> { sync() }
        val item = drive.items.values.single()
        assertEquals(original, item.data)
        item.file = item.file.copy(modified = 999_999)   // looks newer than the edit here
        drive.failUpdateAt = 0
        sync()
        assertEquals("normalized", folder.data["note.m4a"])
        assertEquals("normalized", drive.items.values.single().data)
        assertTrue(folder.kept.isEmpty())
        assertEquals(1, drive.kept.size)
    }

    @Test fun anUpdateThatStopsBetweenOriginalAndEditDoesNotRollTheEditBack() {
        val id = drive.put("note.m4a", original)
        sync()
        folder.edit("note.m4a", "normalized")
        sync()   // backups off: Drive has the edit, no original kept (as before)
        folder.keeps = true
        folder.edit("note.m4a", "normalized and trimmed")
        drive.failUpdateAt = 3   // upload 1 was the first edit; the original goes up (2), the edit (3) fails
        kotlin.test.assertFailsWith<java.io.IOException> { sync() }
        assertEquals(original, drive.items.getValue(id).data)
        drive.items.getValue(id).let { it.file = it.file.copy(modified = 999_999) }
        drive.failUpdateAt = 0
        sync()
        assertEquals("normalized and trimmed", folder.data["note.m4a"])
        assertEquals("normalized and trimmed", drive.items.getValue(id).data)
        assertTrue(folder.kept.isEmpty())
        assertEquals(original, drive.revisions.getValue(drive.kept.single()))
        drive.change(id, original)   // restored on another device: a real change now, not the cut-short upload any more
        sync()
        assertEquals(original, folder.data["note.m4a"])
    }

    @Test fun anotherRecordingUnderTheSameNameGetsItsOwnKeptOriginal() {
        folder.keeps = true
        val id = drive.put("note.m4a", original)
        val phone = Phone()
        sync(); phone.sync()
        folder.edit("note.m4a", "normalized")
        sync(); phone.sync()
        val other = "another recording"
        folder.originals[sha256Of(other)] = other
        folder.put("note.m4a", "another, normalized"); folder.marks["note.m4a"] = "N:" + sha256Of("another, normalized").uppercase(); folder.origins["note.m4a"] = sha256Of(other)
        sync()
        assertEquals(2, drive.kept.size)
        assertTrue(drive.items.getValue(id).file.originRevisionFor.equals(sha256Of(other), ignoreCase = true))
        assertEquals(1, phone.sync().originals)
        assertEquals(other, phone.folder.originals[sha256Of(other)])
    }

    @Test fun twoNotesOfOneNameOnDriveBothComeDownUnderTheirOwnNames() {
        val name = "2026-12-21 0503 - Test"
        val a1 = drive.put("$name.m4a", "first recording", created = 1); val t1 = drive.put("$name.txt", "first transcript", created = 1)
        val a2 = drive.put("$name.m4a", "second recording", created = 2); val t2 = drive.put("$name.txt", "second transcript", created = 2)
        drive.setNoteId(a1, "N1"); drive.setNoteId(t1, "N1"); drive.setNoteId(a2, "N2"); drive.setNoteId(t2, "N2")
        sync()
        val all = listOf("$name.m4a", "$name.txt", "2026-12-21 0503 (2) - Test.m4a", "2026-12-21 0503 (2) - Test.txt").sorted()
        assertEquals(all, folder.data.keys.sorted())
        assertEquals("second recording", folder.data["2026-12-21 0503 (2) - Test.m4a"])
        assertEquals("second transcript", folder.data["2026-12-21 0503 (2) - Test.txt"])
        assertEquals(all, drive.names())
        drive.calls.clear()
        assertEquals(DriveSyncReport(), sync())
    }

    @Test fun aNoteUploadedHereUnderANameAnotherDeviceUsedFirstStaysHere() {
        folder.put(titled, "recorded here")
        sync()
        drive.put(titled, "recorded on the watch", created = 0)   // the older one
        sync()
        assertEquals(setOf(titled, "2026-12-21 0503 (2) - Test.m4a"), folder.data.keys)
        assertEquals("recorded on the watch", folder.data[titled])
        assertEquals("recorded here", folder.data["2026-12-21 0503 (2) - Test.m4a"])
        assertTrue(drive.trashed.isEmpty())
    }

    @Test fun theSameFileTwiceOnDriveIsStillTakenOnce() {
        drive.put(old, "recorded"); drive.put(old, "recorded")
        sync()
        assertEquals(setOf(old), folder.data.keys)
        assertTrue(drive.calls.none { it.startsWith("rename") })
    }

    @Test fun aLocalEditThatKeepsSizeAndTimeIsKeptAsideBeforeADownload() {
        val id = drive.put("a.txt", "10:00")
        sync()
        val time = folder.times.getValue("a.txt")
        folder.put("a.txt", "11:00"); folder.times["a.txt"] = time   // same length and time: looks unchanged
        drive.change(id, "12:00")
        sync()
        assertEquals("12:00", folder.data["a.txt"])
        assertEquals(listOf("a.txt"), folder.kept)
        drive.change(id, "13:00")
        sync()   // an unchanged file is just replaced, no copy
        assertEquals("13:00", folder.data["a.txt"])
        assertEquals(listOf("a.txt"), folder.kept)
    }

    @Test fun anUnchangedSyncSavesTheStateNoMoreThanTwice() {
        for (i in 0 until 50) { drive.put("n$i.m4a", "audio $i"); drive.put("n$i.txt", "text $i") }
        var saves = 0
        DriveSync(drive, folder, "F", state, { saves++ }).run()
        assertTrue(saves < 10, "first sync of 100 files saved $saves times")   // in batches, not once per file
        saves = 0
        assertEquals(DriveSyncReport(), DriveSync(drive, folder, "F", state, { saves++ }).run())
        assertTrue(saves <= 2, "an unchanged sync saved $saves times")
    }

    @Test fun aSyncThatFailsHalfwayStillRemembersTheFilesItBroughtDown() {
        for (i in 0 until 8) drive.put("n$i.txt", "text $i")
        var downloads = 0
        drive.duringDownload = { if (++downloads == 6) throw java.io.IOException("connection lost") }
        val saved = linkedMapOf<String, SyncEntry>()
        assertFailsWith<java.io.IOException> { DriveSync(drive, folder, "F", state, { saved.clear(); saved.putAll(state) }).run() }
        assertEquals(5, saved.size)   // saved in batches: what was done before the failure is still written
        drive.duringDownload = null
        state.clear(); state.putAll(saved)
        assertEquals(3, sync().downloaded)   // only the three that were not down yet
    }

    @Test fun editsAfterDriveReadsTheUploadAreStillPending() {
        for (tracked in listOf(false, true)) {
            val name = "upload-$tracked.txt"
            if (tracked) { drive.put(name, "original"); sync() }
            folder.put(name, "first edit")
            drive.afterUpload = { drive.afterUpload = null; folder.put(name, "second edit") }
            sync()
            sync()
            assertEquals("second edit", drive.items.values.single { it.file.name == name }.data)
            assertEquals(DriveSyncReport(), sync())
        }
    }

    @Test fun aLocalEditDuringDownloadSurvivesAndIsResolvedOnRetry() {
        for (tracked in listOf(false, true)) {
            val name = "download-$tracked.txt"
            val id = drive.put(name, "original")
            if (tracked) sync()
            drive.change(id, "remote")
            drive.duringDownload = { folder.put(name, "new local edit") }
            sync()
            assertEquals("new local edit", folder.data[name])
            assertEquals("remote", drive.items.getValue(id).data)
            drive.duringDownload = null
            sync()
            assertEquals("new local edit", drive.items.values.single { it.file.name == name }.data)
            assertEquals(DriveSyncReport(), sync())
        }
    }

    @Test fun anUnlinkedRecordingHeldForAFailedCopyAlsoHoldsItsNewLocalTranscript() {
        drive.put("a.m4a", "recording", modified = 50_000)
        folder.put("a.m4a", "local recording")
        folder.put("a.txt", "new text")
        folder.put("b.txt", "independent")
        val full = object : LocalFolder by folder {
            override fun keepReplaced(name: String) = throw java.io.IOException("no space")
        }
        DriveSync(drive, full, "F", state, {}).run()
        assertEquals(listOf("a.m4a", "b.txt"), drive.names())
        sync()
        assertEquals(drive.noteOf("a.m4a"), drive.noteOf("a.txt"))
        assertEquals(DriveSyncReport(), sync())
    }

    @Test fun aFailedConflictCopyLeavesTheLocalEditInPlaceUntilRetry() {
        val id = drive.put("a.txt", "original")
        sync()
        folder.put("a.txt", "local edit")
        drive.clock = 50_000
        drive.change(id, "remote edit")
        drive.put("b.txt", "another note")
        folder.put("c.txt", "new here")
        val full = object : LocalFolder by folder {
            override fun keepReplaced(name: String) = throw java.io.IOException("no space")
        }
        DriveSync(drive, full, "F", state, {}).run()   // no exception: only a.txt waits
        assertEquals("local edit", folder.data["a.txt"])
        assertEquals("remote edit", drive.items.getValue(id).data)   // the older local edit did not go up either
        assertEquals("another note", folder.data["b.txt"])   // the rest of the sync went on
        assertTrue(drive.items.values.any { it.file.name == "c.txt" })
        sync()
        assertEquals(listOf("a.txt"), folder.kept)
        assertEquals("remote edit", folder.data["a.txt"])
    }

    @Test fun duplicateNamesKeepEachTranscriptWithItsRecordingRegardlessOfCreationOrderOrContent() {
        val cases = listOf("audio B" to "second", "audio B" to "first", "audio A" to "second")
        for ((i, pair) in cases.withIndex()) {
            val name = "duplicate$i"
            val a = drive.put("$name.m4a", "audio A", created = 1)
            val b = drive.put("$name.m4a", pair.first, created = 2)
            val tb = drive.put("$name.txt", pair.second, created = 3)
            val ta = drive.put("$name.txt", "first", created = 4)
            for (id in listOf(a, ta)) drive.setNoteId(id, "A$i")
            for (id in listOf(b, tb)) drive.setNoteId(id, "B$i")
            sync()
            assertEquals("A$i", drive.noteOf("$name.txt"))
            assertEquals("B$i", drive.noteOf("$name (2).txt"))
            assertEquals("first", folder.data["$name.txt"])
            assertEquals(pair.second, folder.data["$name (2).txt"])
            assertEquals(DriveSyncReport(), sync())
        }
    }

    @Test fun competingTranscriptsWaitForARefusedRenameEvenWhenBothDevicesRetitled() {
        for (retitled in listOf(false, true)) {
            val d = FakeDrive()
            val f = FakeFolder()
            val sync = DriveSync(d, f, "F", linkedMapOf(), {})
            val audio = d.put(old, "recorded")
            sync.run()
            val here = if (retitled) "2026-12-21 0503 - Phone.m4a" else old
            if (retitled) f.rename(old, here)
            f.put(NoteIds.transcriptName(here), "phone")
            d.rename(audio, titled)
            d.put(titledText, "desktop", modified = 50_000)
            f.refuseRename = true
            assertEquals(DriveSyncReport(), sync.run())
            f.refuseRename = false
            sync.run()
            assertEquals(setOf(titled, titledText), f.data.keys)
            assertEquals("desktop", f.data[titledText])
            assertEquals(listOf(titledText), f.kept)
            assertEquals(listOf(titled, titledText), d.names())
            assertEquals(DriveSyncReport(), sync.run())
        }
    }

    @Test fun aTranscriptMadeForAHeldRecordingWaitsAndThenFollowsIt() {
        val audio = drive.put(old, "recorded")
        sync()
        folder.refuseRename = true
        folder.put(oldText, "transcript")
        drive.rename(audio, titled)
        sync()
        assertEquals(listOf(titled), drive.names())   // nothing uploaded meanwhile
        folder.refuseRename = false
        sync()
        assertEquals(setOf(titled, titledText), folder.data.keys)
        assertEquals(listOf(titled, titledText), drive.names())
        assertEquals("transcript", folder.data[titledText])
    }
}
