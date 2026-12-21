package app.jotter.core

import java.util.UUID

/**
 * The persistent note id. A recording and its transcript carry the same id in the Drive property [PROPERTY], so every device pairs
 * them by id and not by name: a file name is only a label that any device may change. Files keep their names; the id lives on Drive
 * (and in the sync state of each device). Same rules and same property as the Windows app (NoteIds.cs).
 */
object NoteIds {
    /** Public custom property (not appProperties: those are private to one OAuth client, and the apps use different ones). */
    const val PROPERTY = "jotterNote"

    fun new(): String = UUID.randomUUID().toString()

    /** Only plain ids are taken from Drive (anything else is treated as missing and replaced). */
    fun valid(id: String?) = !id.isNullOrEmpty() && id.length <= 64 && id.all { it in 'a'..'z' || it in 'A'..'Z' || it in '0'..'9' || it == '-' }

    fun isTranscript(name: String) = name.substringAfterLast('.', "").equals("txt", ignoreCase = true)

    /** The name the transcript of the recording [audioName] has. */
    fun transcriptName(audioName: String) = audioName.substringBeforeLast('.') + ".txt"

    private fun base(name: String) = name.substringBeforeLast('.').lowercase()

    private val timed = Regex("""^(\d{4}-\d{2}-\d{2} \d{4}h?)(?: \((\d+)\))?((?: - | ).*)?$""")

    /**
     * A name for another note that has [name] too: the next free counter of its minute ("2026-12-21 0503 (2) - Title.m4a", the
     * counter rule of the apps), or " (2)" before the extension for other names. [taken] holds lower-case names.
     */
    fun freeName(name: String, taken: Set<String>): String {
        val stem = name.substringBeforeLast('.')
        val ext = if ('.' in name) "." + name.substringAfterLast('.') else ""
        val m = timed.matchEntire(stem)
        var n = 2
        while (true) {
            val candidate = if (m != null) "${m.groupValues[1]} ($n)${m.groupValues[3]}$ext" else "$stem ($n)$ext"
            if (candidate.lowercase() !in taken) return candidate
            n++
        }
    }

    data class Item(val id: String, val name: String, val created: Long, val noteId: String)

    /**
     * Makes the ids of the files in the Drive folder consistent and returns the ones that have to change (Drive file id to note id):
     * 1. A file without an id (uploaded before ids existed, or by an older version) takes the id of the file of the same name
     *    (recording or transcript), or a new one. This is the migration: nothing is renamed, the pairing of today's names becomes the id.
     * 2. One recording and one transcript per id. Another file with the same id (a copy, Drive's "Make a copy" keeps the properties)
     *    becomes a note of its own; its transcript goes with it.
     * 3. A transcript whose id has no recording, named like a recording without a transcript of its own, takes that recording's id
     *    (two devices gave the pair ids at the same time).
     * Settled files give no changes, so this is cheap to run on every sync.
     */
    fun settle(files: List<Item>, newId: () -> String = ::new): Map<String, String> {
        val ids = files.associate { it.id to it.noteId.takeIf(::valid) }.toMutableMap()
        val changes = linkedMapOf<String, String>()
        fun set(fileId: String, note: String) { ids[fileId] = note; changes[fileId] = note }
        val ordered = files.sortedWith(compareBy<Item> { it.created }.thenBy { it.id })

        // 1. Missing ids: one per name, shared with a file of that name that has one (the recording's first).
        val withId = ordered.filter { ids[it.id] != null }.groupBy { base(it.name) }   // by name, looked up once per name
        for ((key, group) in ordered.filter { ids[it.id] == null }.groupBy { base(it.name) }) {
            val note = withId[key].orEmpty().sortedBy { isTranscript(it.name) }.firstOrNull()?.let { ids[it.id] } ?: newId()
            group.forEach { set(it.id, note) }
        }

        // 2. Copies: the oldest recording keeps the id, with the transcript named like it (or else the oldest one).
        for ((_, group) in ordered.groupBy { ids[it.id]!! }) {
            val audio = group.filter { !isTranscript(it.name) }
            val texts = group.filter { isTranscript(it.name) }
            if (audio.size <= 1 && texts.size <= 1) continue
            val split = linkedMapOf<String, String>()   // name of a recording that became its own note -> its new id
            for (a in audio.drop(1)) { val n = newId(); set(a.id, n); split.putIfAbsent(base(a.name), n) }
            val keeper = audio.firstOrNull()
            val stays = if (keeper == null) texts.firstOrNull()
                else texts.firstOrNull { base(it.name) == base(keeper.name) } ?: texts.firstOrNull { base(it.name) !in split }
            for (t in texts) {
                if (t === stays) continue
                set(t.id, split.remove(base(t.name)) ?: newId())
            }
        }

        // 3. A lone transcript named like a lone recording: one note.
        // Which notes have a recording or a transcript, and the recordings by name: looked up once instead of a scan per transcript.
        val withAudio = ordered.filter { !isTranscript(it.name) }.map { ids[it.id]!! }.toSet()
        val withText = ordered.filter { isTranscript(it.name) }.map { ids[it.id]!! }.toMutableSet()
        val audioByBase = ordered.filter { !isTranscript(it.name) }.groupBy { base(it.name) }
        for (t in ordered.filter { isTranscript(it.name) }) {
            if (ids[t.id]!! in withAudio) continue
            val a = audioByBase[base(t.name)].orEmpty().firstOrNull { ids[it.id]!! !in withText } ?: continue
            set(t.id, ids[a.id]!!)
            withText += ids[a.id]!!   // that recording has its transcript now: no other one takes it
        }
        return changes
    }
}
