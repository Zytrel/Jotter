package app.jotter.core

import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class WearReplaceTest {
    private val sha = "a".repeat(64)

    @Test
    fun headerIsOneJsonLine() = assertEquals(
        """{"v":1,"id":"abc","size":3,"sha256":"$sha","durationMs":5}""", WearReplace.header("abc", 3, sha, 5),
    )

    @Test
    fun replacedPayload() {
        assertEquals("abc" to sha, WearReplace.parseReplaced("abc $sha"))
        assertNull(WearReplace.parseReplaced("abc"))
        assertNull(WearReplace.parseReplaced("abc nonsense"))
    }

    @Test
    fun textPayloadIsEscapedAndCut() {
        assertEquals("""{"v":1,"id":"abc","title":"Say \"hi\"","text":"a\nb"}""", WearReplace.textPayload("abc", "Say \"hi\"", "a\nb"))
        assertTrue(WearReplace.textPayload("abc", "", "x".repeat(50_000)).length < 31_000)
        // For a watch that lists everything: when the recording was made and how long it is.
        assertEquals(
            """{"v":1,"id":"abc","title":"T","text":"x","startedAt":"2026-12-24T09:02:00+01:00","durationMs":4000}""",
            WearReplace.textPayload("abc", "T", "x", "2026-12-24T09:02:00+01:00", 4000),
        )
        // A star is only said when it is set.
        assertEquals("""{"v":1,"id":"abc","title":"T","text":"x","star":true}""", WearReplace.textPayload("abc", "T", "x", starred = true))
    }

    @Test
    fun severalTextsGoInOneMessage() {
        val a = WearReplace.textPayload("a", "Say \"hi\"", "one\ntwo")
        val b = WearReplace.textPayload("b", "Ünï", "x")
        // Each item stays the string it would be alone, so the watch can hash it as the phone did.
        val batch = WearReplace.textsPayload(listOf(a, b))
        val items = kotlinx.serialization.json.Json.parseToJsonElement(batch).jsonObject.getValue("items").jsonArray.map { it.jsonPrimitive.content }
        assertEquals(listOf(a, b), items)
        assertTrue(batch.startsWith("""{"v":1,"items":["""))
    }

    @Test
    fun textsAreSplitBySizeAndCountInTheirOrder() {
        val small = (1..7).map { WearReplace.textPayload("id$it", "T", "x") }
        assertEquals(listOf(small), WearReplace.textBatches(small))
        assertEquals(listOf(3, 3, 1), WearReplace.textBatches(small, maxItems = 3).map { it.size })
        assertEquals(small, WearReplace.textBatches(small, maxItems = 3).flatten())
        assertEquals(emptyList<List<String>>(), WearReplace.textBatches(emptyList()))
        // A long transcript stands alone and the others still travel together.
        val long = WearReplace.textPayload("long", "T", "ä".repeat(30_000))
        val mixed = listOf(small[0], small[1], long, small[2], small[3])
        assertEquals(listOf(2, 1, 2), WearReplace.textBatches(mixed).map { it.size })
        // No message comes near the limit of the way it travels, whatever is in it.
        val many = (1..2000).map { WearReplace.textPayload("00000000-0000-0000-0000-00000000$it", "Title \"$it\"", "line\n".repeat(it % 40)) }
        val groups = WearReplace.textBatches(many)
        assertEquals(many, groups.flatten())
        assertTrue(groups.all { it.size <= WearReplace.BATCH_ITEMS })
        assertTrue(groups.all { WearReplace.textsPayload(it).toByteArray().size <= WearReplace.BATCH_BYTES + 100 })
    }

    @Test
    fun theAnswerToABatchNamesTakenAndMissingRecordings() {
        assertEquals(
            listOf("a" to sha, "b" to null, "c" to sha),
            WearReplace.parseTextsDone("a $sha\nb\n\nodd line here\nx nonsense\nc $sha\n"),
        )
        assertEquals(emptyList<Pair<String, String?>>(), WearReplace.parseTextsDone(""))
    }
}
