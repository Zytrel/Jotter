package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals

class RunScopeTest {
    /** The order of a run: list, process the audio, list again, transcribe. */
    @Test fun aRecordingStoredDuringTheRunIsNotTranscribedBeforeItWasProcessed() {
        val folder = mutableListOf("2026-12-25 2011")
        val scope = RunScope(folder)
        val processed = folder.toList()
        folder += "2026-12-25 2012"   // stored while the first one was processed
        assertEquals(processed, folder.filter { scope.covers(it, titled = false) })
        assertEquals(folder, folder.filter { RunScope(folder).covers(it, titled = false) })   // the next run takes it
    }

    @Test fun aTitledRecordingWithoutTranscriptIsAlwaysTaken() {
        assertEquals(true, RunScope(emptyList()).covers("2026-12-25 2012 - Title", titled = true))
    }
}
