package app.jotter.core

import java.io.InputStream
import java.io.OutputStream
import java.time.LocalDateTime
import java.time.ZoneOffset
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

private class FolderDrive : RemoteDrive {
    var value: String? = null
    var sets = 0
    override fun property(id: String, key: String) = if (key == OldRule.PROPERTY) value else null
    override fun setProperty(id: String, key: String, value: String) { this.value = value; sets++ }
    override fun list(folderId: String): List<RemoteFile> = error("not used")
    override fun download(id: String, sink: OutputStream) = error("not used")
    override fun create(folderId: String, name: String, mime: String, audio: AudioProps?, noteId: String?, edited: String?, recorded: String?, content: () -> InputStream): RemoteFile = error("not used")
    override fun updateContent(id: String, mime: String, audio: AudioProps?, edited: String?, content: () -> InputStream): RemoteFile = error("not used")
    override fun rename(id: String, name: String): RemoteFile = error("not used")
    override fun trash(id: String) = error("not used")
    override fun markRead(id: String) = error("not used")
    override fun setNoteId(id: String, noteId: String) = error("not used")
    override fun keepOriginal(id: String, revision: String, originSha256: String) = error("not used")
    override fun downloadRevision(id: String, revision: String, sink: OutputStream) = error("not used")
}

class OldRecordingsTest {
    private val now = LocalDateTime.of(2026, 12, 25, 12, 0)
    private val zone = ZoneOffset.UTC
    private fun ms(y: Int, m: Int, d: Int) = LocalDateTime.of(y, m, d, 12, 0).toInstant(ZoneOffset.UTC).toEpochMilli()
    private fun note(name: String, file: Long = ms(2026, 12, 25)) = OldRecordings.Entry(name, file)
    private val year = OldRecordings.cutoff(1, "years", now)!!

    @Test fun the_period_is_one_day_to_three_years() {
        for ((value, unit) in listOf(1 to "days", 1095 to "days", 156 to "weeks", 36 to "months", 3 to "years")) {
            assertTrue(OldRecordings.isValid(value, unit), "$value $unit")
            assertTrue(OldRecordings.cutoff(value, unit, now) != null)
        }
        for ((value, unit) in listOf(0 to "days", 1096 to "days", 157 to "weeks", 37 to "months", 4 to "years", 1 to "centuries", -1 to "years")) {
            assertFalse(OldRecordings.isValid(value, unit), "$value $unit")
            assertNull(OldRecordings.cutoff(value, unit, now))
        }
        assertEquals(1095, OldRecordings.clamp(5000, "days"))
        assertEquals(3, OldRecordings.clamp(9, "years"))
    }

    @Test fun the_cutoff_counts_back_from_now() {
        assertEquals(now.minusDays(1), OldRecordings.cutoff(1, "days", now))
        assertEquals(now.minusDays(14), OldRecordings.cutoff(2, "weeks", now))
        assertEquals(LocalDateTime.of(2026, 9, 25, 12, 0), OldRecordings.cutoff(3, "months", now))
        assertEquals(LocalDateTime.of(2023, 12, 25, 12, 0), OldRecordings.cutoff(3, "years", now))
        assertTrue(OldRecordings.isShorter(6, "months", 1, "years", now))
        assertFalse(OldRecordings.isShorter(1, "years", 6, "months", now))
        assertFalse(OldRecordings.isShorter(12, "months", 1, "years", now))
    }

    @Test fun the_age_is_the_time_in_the_name_and_only_without_one_the_time_of_the_file() {
        val notes = listOf(
            note("2025-01-10 0900 - Old"),                                  // synced today, recorded long ago
            note("2026-12-20 0900 - New", file = ms(2020, 1, 1)),           // an odd file time does not make it old
        )
        assertEquals(listOf("2025-01-10 0900 - Old"), OldRecordings.find(notes, year, { false }, zone).old)
        assertEquals(LocalDateTime.of(2024, 5, 1, 12, 0), OldRecordings.recordedAt("Shopping list", ms(2024, 5, 1), zone))
        assertNull(OldRecordings.recordedAt("Shopping list", 0, zone))
    }

    @Test fun a_date_in_the_title_does_not_make_a_recording_old() {
        assertEquals(emptyList(), OldRecordings.find(listOf(note("2026-12-20 0900 - Trip 2019-05-01 10-30")), year, { false }, zone).old)
    }

    @Test fun with_drive_only_what_is_there_as_it_is_here_may_go() {
        fun known(name: String, size: Long, modified: Long) = SyncEntry(name = name, localSize = size, localModified = modified)
        val files = listOf(
            LocalFile("Up.m4a", 10, 100), LocalFile("Up.txt", 5, 100),
            LocalFile("Only here.m4a", 10, 100), LocalFile("Only here.txt", 5, 100),
            LocalFile("Text changed.m4a", 10, 100), LocalFile("Text changed.txt", 6, 200),
            LocalFile("Other case.M4A", 10, 100),
            LocalFile("Not carried.mp4", 10, 100), LocalFile(".nomedia", 0, 1),
        )
        val drive = listOf(
            known("Up.m4a", 10, 100), known("Up.txt", 5, 100),
            known("Text changed.m4a", 10, 100), known("Text changed.txt", 5, 100),
            known("other case.m4a", 10, 100),
        )
        assertEquals(setOf("Only here", "Text changed"), OldRecordings.notOnDrive(files, drive))
        assertTrue("text CHANGED" in OldRecordings.notOnDrive(files, drive))
        assertEquals(setOf("Up", "Only here", "Text changed", "Other case"), OldRecordings.notOnDrive(files, emptyList()))
    }

    @Test fun starred_recordings_stay_and_are_counted() {
        val notes = listOf(note("2025-01-10 0900 - Keep me"), note("2025-01-11 0900 - Old"))
        val found = OldRecordings.find(notes, year, { it == "2025-01-10 0900 - Keep me" }, zone)
        assertEquals(listOf("2025-01-11 0900 - Old"), found.old)
        assertEquals(1, found.starred)
    }

    @Test fun recordings_without_a_title_go_too_and_an_open_note_stays() {
        val notes = listOf(
            note("2025-01-10 0915"),                                         // untitled: never transcribed
            note("Voice 007", file = ms(2025, 1, 10)),                       // no date in the name: the file's time
            note("Voice 008", file = ms(2026, 12, 20)),
            note("2026-12-24 0915"),
            note("2025-01-12 0900 - Open"),
            note("2025-01-11 0900 - Old"),
        )
        assertEquals(listOf("2025-01-10 0915", "Voice 007", "2025-01-11 0900 - Old"), OldRecordings.find(notes, year, { false }, zone) { it == "2025-01-12 0900 - Open" }.old)
    }

    @Test fun a_rule_survives_encoding_and_anything_else_is_no_rule() {
        val rule = OldRule(true, 6, "months", 1798200000000)
        assertEquals("1|6|months|1798200000000", rule.encode())
        assertEquals(rule, OldRule.decode(rule.encode()))
        for (bad in listOf(null, "", "1", "1|6|months", "2|6|months|5", "1|0|months|5", "1|99|years|5", "1|6|moons|5", "1|6|months|0", "1|6|months|x", "1|6|months|5|v2"))
            assertNull(OldRule.decode(bad), bad)
    }

    @Test fun the_newer_change_wins_and_an_untouched_device_never_writes() {
        val fresh = OldRule(false, 1, "years", 0)
        val mine = OldRule(true, 1, "years", 200)
        assertEquals(OldRule.Step.None, OldRule.decide(fresh, null))
        assertEquals(OldRule.Step.Adopt, OldRule.decide(fresh, mine))
        assertEquals(OldRule.Step.Push, OldRule.decide(mine, null))
        assertEquals(OldRule.Step.Push, OldRule.decide(mine, mine.copy(at = 100)))
        assertEquals(OldRule.Step.Adopt, OldRule.decide(mine, OldRule(false, 1, "years", 300)))   // switching off travels too
        assertEquals(OldRule.Step.None, OldRule.decide(mine, mine))
    }

    @Test fun an_unreadable_rule_still_blocks_cleanup_on_the_next_cached_pass() {
        val cache = OldRule.Cache()
        val mine = OldRule(true, 6, "months", 500)
        val drive = FolderDrive().apply { value = mine.encode() }
        assertEquals(mine, cache.check(drive, "f", mine, true))
        drive.value = "1|6|months|900|future"
        assertNull(cache.check(drive, "f", mine, true))
        assertNull(cache.check(drive, "f", mine, false))
        assertEquals(0, drive.sets)
        drive.value = mine.encode()
        assertEquals(mine, cache.check(drive, "f", mine, true))
        val off = mine.copy(on = false, at = 1000)
        drive.value = off.encode()
        assertEquals(mine, cache.check(drive, "f", mine, false))
        assertEquals(off, cache.check(drive, "other", mine, false))
    }

    @Test fun the_rule_is_shared_through_the_drive_folder() {
        val drive = FolderDrive()
        val fresh = OldRule(false, 1, "years", 0)
        assertEquals(fresh, OldRule.sync(drive, "f", fresh))
        assertEquals(0, drive.sets)                                          // a new installation writes nothing

        val mine = OldRule(true, 6, "months", 500)
        assertEquals(mine, OldRule.sync(drive, "f", mine))
        assertEquals(mine.encode(), drive.value)
        assertEquals(mine, OldRule.sync(drive, "f", fresh))                  // the other device takes it over
        assertEquals(1, drive.sets)

        drive.value = "1|2|months|900|future"
        assertNull(OldRule.sync(drive, "f", mine.copy(at = 1000)))           // unreadable: left alone, nothing deleted
        assertEquals("1|2|months|900|future", drive.value)
    }
}
