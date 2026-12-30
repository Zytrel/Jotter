package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals

class NoteTransferTest {
    private val transfer = NoteTransfer(setOf("m4a", "wav"))
    private val source = listOf("Trip.m4a", "trip.txt", "Other.wav", "unrelated.txt")

    private fun plan(target: List<String>, inside: Boolean, same: (String) -> Boolean): Pair<List<String>, Int> {
        val moved = mutableListOf<String>()
        val left = transfer.visit(source, target, inside, same) { moved += it }
        return moved to left
    }

    @Test fun eitherCollisionKeepsBothPartsInTheSource() {
        for (taken in listOf("Trip.m4a", "trip.txt", "TRIP.WAV", "TRIP.TXT")) {
            val plan = plan(listOf(taken), false) { false }
            assertEquals(listOf("Other.wav") to 2, plan, taken)
        }
    }

    @Test fun anIdenticalPartialCopyCanBeCompleted() {
        val plan = plan(listOf("trip.txt"), false) { it == "trip.txt" }
        assertEquals(listOf("trip.txt", "Trip.m4a", "Other.wav") to 0, plan)
    }

    @Test fun theTrashAndBackupsAlsoKeepConflictingPairsTogether() {
        val plan = plan(listOf("Trip.m4a"), true) { false }
        assertEquals(listOf("Other.wav", "unrelated.txt") to 2, plan)
    }

    @Test fun trashAndRestoreChooseOneFreeStemAcrossFormatsAndText() {
        assertEquals("Trip (4)", transfer.freeBase("Trip", listOf("trip.wav", "TRIP (2).TXT", "Trip (3).m4a")))
        assertEquals("Trip", transfer.freeBase("Trip", listOf("Trip.pdf")))
    }
}
