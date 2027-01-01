package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertNull

class NoteTransferTest {
    private val transfer = NoteTransfer(setOf("m4a", "wav"))

    @Test fun onlyOurOwnInterruptedWritesAreRecovered() {
        val mark = "ABCDEF0123456789"
        for (name in listOf("Trip.v2.m4a", "Trip.TXT")) {
            assertEquals(name to mark, transfer.interrupted(transfer.sidecar(name, mark + "FFFF")))
        }
        assertNull(transfer.interrupted("Trip.m4a.not-a-valid-hash.part"))
        assertNull(transfer.interrupted("Trip.zip.$mark.part"))
        assertNull(transfer.interrupted("Trip.txt.$mark"))
        assertEquals("Trip.v2", transfer.reservedBase("Trip.v2.TXT"))
        assertNull(transfer.reservedBase("Trip.zip"))
    }

    @Test fun refusedDeletionStopsBeforeTheTranscriptAndReportsEitherFailure() {
        val attempted = mutableListOf<String>()
        var gone = 0
        fun delete(refused: String) = transfer.deletePair("Trip", "Trip.m4a", "Trip.txt", {
            attempted += it
            it != refused
        }) { gone++ }
        assertFailsWith<IllegalStateException> { delete("Trip.m4a") }
        assertEquals(listOf("Trip.m4a"), attempted)
        assertEquals(0, gone)
        attempted.clear()
        assertFailsWith<IllegalStateException> { delete("Trip.txt") }
        assertEquals(1, gone)   // what follows the recording must hear of it although the text stayed
        assertEquals(listOf("Trip.m4a", "Trip.txt"), attempted)
        attempted.clear()
        delete("")
        assertEquals(listOf("Trip.m4a", "Trip.txt"), attempted)
    }
    private val source = listOf("Trip.m4a", "trip.txt", "Other.wav", "unrelated.txt")

    private fun plan(target: List<String>, inside: Boolean, same: (String) -> Boolean): Pair<List<List<String>>, List<String>> {
        val moved = mutableListOf<List<String>>()
        val left = transfer.visit(source, target, inside, same) { moved += it }
        return moved to left
    }

    @Test fun eitherCollisionKeepsBothPartsInTheSource() {
        for (taken in listOf("Trip.m4a", "trip.txt", "TRIP.WAV", "TRIP.TXT")) {
            val plan = plan(listOf(taken), false) { false }
            assertEquals(listOf(listOf("Other.wav")) to listOf("Trip.m4a", "trip.txt"), plan, taken)
        }
    }

    @Test fun anIdenticalPartialCopyCanBeCompleted() {
        val plan = plan(listOf("trip.txt"), false) { it == "trip.txt" }
        assertEquals(listOf(listOf("trip.txt", "Trip.m4a"), listOf("Other.wav")) to emptyList<String>(), plan)
    }

    @Test fun theTrashAndBackupsAlsoKeepConflictingPairsTogether() {
        val plan = plan(listOf("Trip.m4a"), true) { false }
        assertEquals(listOf(listOf("Other.wav"), listOf("unrelated.txt")) to listOf("Trip.m4a", "trip.txt"), plan)
    }

    @Test fun trashAndRestoreChooseOneFreeStemAcrossFormatsAndText() {
        assertEquals("Trip (4)", transfer.freeBase("Trip", listOf("trip.wav", "TRIP (2).TXT", "Trip (3).m4a")))
        assertEquals("Trip", transfer.freeBase("Trip", listOf("Trip.pdf")))
    }

    /** Takes [files] away one at a time, as the Drive sync does; returns what the trash holds then. */
    private fun trashed(files: List<String>, vararg trash: String): List<String> {
        val pairs = transfer.Pairs()
        val here = files.toMutableList()
        val there = trash.toMutableList()
        for (name in files) { there += pairs.nameFor(name, here, there); here -= name }
        return there.drop(trash.size)
    }

    @Test fun filesTrashedOneAfterTheOtherKeepOneStem() {
        val note = listOf("Trip.m4a", "Trip.txt")
        assertEquals(note, trashed(note))
        // An older recording without a transcript, or a transcript alone, must not end up with a part of this note.
        assertEquals(listOf("Trip (2).m4a", "Trip (2).txt"), trashed(note, "Trip.m4a"))
        assertEquals(listOf("Trip (2).m4a", "Trip (2).txt"), trashed(note, "Trip.txt"))
        assertEquals(listOf("Trip (3).txt", "Trip (3).m4a"), trashed(note.reversed(), "trip.wav", "Trip (2).txt"))
    }

    @Test fun aSingleFileOnlyAvoidsItsOwnName() {
        // Its recording went in an earlier sync: the transcript joins it.
        assertEquals(listOf("Trip.txt"), trashed(listOf("Trip.txt"), "Trip.m4a"))
        assertEquals(listOf("Trip (2).m4a"), trashed(listOf("Trip.m4a"), "TRIP.M4A"))
    }
}
