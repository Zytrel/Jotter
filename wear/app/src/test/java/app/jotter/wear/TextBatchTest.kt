package app.jotter.wear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class TextBatchTest {
    private val a = """{"v":1,"id":"a","title":"Say \"hi\"","text":"one\ntwo"}"""
    private val b = """{"v":1,"id":"b","title":"Ünï","text":"","startedAt":"2026-12-24T09:02:00+01:00","durationMs":4000,"star":true}"""

    private fun batch(vararg items: String) = org.json.JSONObject().put("v", 1).put("items", org.json.JSONArray(items.toList())).toString()

    @Test
    fun theItemsComeOutAsTheyWereSent() {
        assertEquals(listOf(a, b), TextBatch.parse(batch(a, b)))
        assertEquals(emptyList<String>(), TextBatch.parse(batch()))
        assertNull(TextBatch.parse("""{"v":2,"items":[]}"""))
        assertNull(TextBatch.parse("""{"v":1}"""))
        assertNull(TextBatch.parse("nonsense"))
    }

    @Test
    fun oneAnswerNamesWhatWasTakenAndWhatIsNotHere() {
        val taken = mutableListOf<TextUpdate>()
        val answer = TextBatch.answer(
            listOf(a, "not json", b, """{"v":1,"id":"c","title":"","text":""}""", """{"v":1,"id":"d","title":"","text":""}"""),
            take = { taken += it; it.id == "a" || it.id == "b" },
            silent = { it == "d" },
        )
        // The hash is that of the item alone, which is what the phone worked out for it. A recording that waits for its
        // deletion to be told is left open, and so is an item that cannot be read.
        assertEquals("a ${TextBatch.sha256(a.toByteArray())}\nb ${TextBatch.sha256(b.toByteArray())}\nc", answer)
        assertEquals(listOf("a", "b", "c", "d"), taken.map { it.id })
        assertEquals(true, taken[1].starred)
        assertEquals(4000L, taken[1].durationMs)
    }

    @Test
    fun aWriteErrorSendsNeitherAckNorGoneAndTheNextItemStillArrives() {
        val answer = TextBatch.answer(listOf(a, b), take = {
            if (it.id == "a") throw java.io.IOException("no space")
            true
        }, silent = { false })
        assertEquals("b ${TextBatch.sha256(b.toByteArray())}", answer)
    }

    @Test
    fun nothingTakenAndNothingToSayIsAnEmptyAnswer() {
        assertEquals("", TextBatch.answer(listOf("x"), take = { true }, silent = { false }))
    }
}
