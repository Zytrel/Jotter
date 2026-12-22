package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals

class LeftoverRecordingsTest {
    @Test fun aPlayableLeftoverBecomesANote() {
        assertEquals(LeftoverRecordings.Step.Take, LeftoverRecordings.step(size = 480_000, durationMs = 60_000))
    }

    @Test fun anEmptyFileIsRemoved() {
        assertEquals(LeftoverRecordings.Step.Drop, LeftoverRecordings.step(size = 0, durationMs = 0))
    }

    @Test fun aCutOffRecordingIsNeverThrownAway() {
        assertEquals(LeftoverRecordings.Step.Leave, LeftoverRecordings.step(size = 480_000, durationMs = 0))
    }

    @Test fun theStartComesFromTheFileNameOrTheFileTime() {
        assertEquals(1_797_760_801_500, LeftoverRecordings.startOf("1797760801500.m4a", lastModified = 5, durationMs = 1))
        assertEquals(940_000, LeftoverRecordings.startOf("recording.ogg", lastModified = 1_000_000, durationMs = 60_000))
    }
}
