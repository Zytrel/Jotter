package app.jotter.wear

import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.nio.file.Files
import java.util.Random

/**
 * Everything that can happen to the recordings on the watch, many times and in an order nobody thought of. Whatever
 * happened: the list is what a watch app that starts now would read from the files, clearing away does what it would do,
 * a recording that was not handed over is still there, and the phone is only told of what the user deleted with "Full sync".
 */
class NoteStoreRandomTest {
    private val dirs = mutableListOf<File>()

    @After
    fun cleanUp() {
        dirs.forEach { it.deleteRecursively() }
    }

    private fun tempDir(): File = Files.createTempDirectory("notes").toFile().also { dirs += it }

    @Test
    fun whateverHappensTheStoreAgreesWithItsFiles() {
        for (seed in 1L..6L) Run(seed).go(steps = 400)
    }

    private inner class Run(private val seed: Long) {
        private val random = Random(seed)
        private val dir = tempDir()
        private var deleteAfterSync = false
        private var keepDays = 0
        private var fullSync = false
        private var now = 1_800_000_000_000L
        private val store = storeIn(dir)

        private var recorded = 0
        private var edits = 0
        private var held: String? = null

        /** Recorded here and neither confirmed by the phone nor deleted by the user. */
        private val waiting = HashSet<String>()

        /** Deleted by the user while "Full sync" applied: the only ones the phone may be told of. */
        private val deletedByHand = HashSet<String>()

        private fun storeIn(at: File) = NoteStore(at, { deleteAfterSync }, { keepDays }, { 5_000L }, { now }, { fullSync })

        private fun listed() = store.notes.value.map { it.id }
        private fun pick(ids: List<String>) = ids[random.nextInt(ids.size)]
        private fun anyId(): String = pick(listed() + phone + "nobody")
        private val phone = List(6) { "phone-$it" }

        fun go(steps: Int) {
            for (step in 1..steps) {
                val what = act()
                check("seed $seed, step $step ($what)", compareTidy = step % 8 == 0)
            }
        }

        private fun act(): String {
            val id = anyId()
            when (random.nextInt(16)) {
                0, 1 -> {
                    val new = "watch-${recorded++}"
                    store.commit(new, store.newRecordingFile(new).apply { writeText("audio") }, 1_000)
                    waiting += new
                    return "record $new"
                }
                2, 3 -> {
                    // Mostly one that waits for it; now and then a confirmation for anything else.
                    val confirmed = if (waiting.isNotEmpty() && random.nextInt(4) != 0) pick(waiting.sorted()) else id
                    store.acknowledge(confirmed)
                    waiting -= confirmed
                    return "acknowledge $confirmed"
                }
                4 -> {
                    val starred = store.notes.value.firstOrNull { it.id == id }?.starred == true
                    val mirrors = store.mirrors
                    val deleted = store.delete(id)
                    if (starred) assertFalse("seed $seed: a starred recording was deleted", deleted)
                    if (deleted) {
                        waiting -= id
                        if (mirrors) deletedByHand += id
                    }
                    return "delete $id"
                }
                5 -> { store.deletedOnPhone(id); return "deleted on the phone $id" }
                6, 7, 8 -> {
                    val started = if (random.nextInt(4) == 0) null else "2026-12-%02dT10:%02d:00+01:00".format(1 + random.nextInt(28), random.nextInt(60))
                    val text = if (random.nextBoolean()) "" else "Text ${random.nextInt(100)}"
                    val about = if (random.nextBoolean()) pick(phone) else id
                    store.setText(TextUpdate(about, "Title ${random.nextInt(100)}", text, started, 1_000L * random.nextInt(90), random.nextInt(5) == 0))
                    return "text for $about"
                }
                9 -> {
                    val open = held
                    if (open != null) { store.release(open); held = null; return "close $open" }
                    if (id !in listed()) return "nothing"
                    store.hold(id); held = id
                    return "open $id"
                }
                10 -> { store.tidy(); return "tidy" }
                11 -> {
                    val audio = "edited ${edits++}"
                    val sha = java.security.MessageDigest.getInstance("SHA-256").digest(audio.toByteArray()).joinToString("") { "%02x".format(it) }
                    store.replace(Replacement(id, audio.length.toLong(), sha, 700), audio.byteInputStream())
                    return "audio for $id"
                }
                12 -> { store.erased(id); return "erased $id" }
                13 -> {
                    when (random.nextInt(10)) {
                        0 -> deleteAfterSync = !deleteAfterSync
                        1, 2 -> fullSync = !fullSync
                        3 -> if (!store.mirrors) store.removeSent()
                        4, 5, 6 -> keepDays = pick(listOf("0", "1", "7")).toInt()
                        else -> { deleteAfterSync = false; fullSync = true }   // most of the time: "Full sync" as it is meant
                    }
                    return "settings (delete after sync $deleteAfterSync, full sync $fullSync, $keepDays days)"
                }
                else -> { now += random.nextInt(3) * 24 * 60 * 60 * 1000L + random.nextInt(60_000); return "time passes" }
            }
        }

        private fun check(where: String, compareTidy: Boolean) {
            for (id in waiting) {
                assertTrue("$where: the recording $id that was not handed over is gone", File(dir, "$id.m4a").exists() && File(dir, "$id.json").exists())
            }
            val told = store.erasures().map { it.id }
            assertTrue("$where: the phone would be told of ${told - deletedByHand}, which the user did not delete", deletedByHand.containsAll(told))

            store.refresh()
            val started = storeIn(dir).apply { refresh() }
            assertEquals("$where: the list", started.notes.value, store.notes.value)
            assertEquals("$where: the number that waits", waiting.size, store.pendingCount.value)

            // Clearing away, here and by an app that starts on a copy of the files, leaves the same files. Not while a
            // recording is open: that only the running app knows.
            if (!compareTidy || held != null) return
            val copy = tempDir()
            dir.copyRecursively(copy, overwrite = true)
            store.tidy()
            storeIn(copy).tidy()
            assertEquals("$where: the files after clearing away", copy.list()!!.toSortedSet(), dir.list()!!.toSortedSet())
            copy.deleteRecursively()
            dirs -= copy
        }
    }
}
