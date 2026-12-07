package app.jotter.core

/** Title helpers shared by all backends. Prompts match the desktop app. */
object TextTasks {
    const val TITLE_PROMPT =
        "You write short titles for voice notes. Answer with the title only: 3 to 7 words, in the same language as the note, no quotes, no trailing period."

    fun cleanTitle(raw: String?): String? {
        if (raw.isNullOrBlank()) return null
        val quotes = charArrayOf('"', '„', '“', '”', '\'', '.', ' ')
        var line = raw.lines().first { it.isNotBlank() }.trim().trim(*quotes)
        if (line.startsWith("Title:", ignoreCase = true)) line = line.substring(6).trim().trim('"')
        return if (line.length in 3..90) line else null
    }
}

/** Rule-based fallback title (no cloud service): the first meaningful phrase of the transcript, shortened. */
object HeuristicTitle {
    private val fill = setOf(
        "so", "okay", "ok", "well", "um", "uh", "yeah", "yes", "hi", "hello", "hey", "note", "and", "then", "just", "i", "need", "to", "have", "remember",
        "also", "ähm", "äh", "ja", "genau", "dann", "und", "ich", "muss", "noch", "mal", "eben", "halt", "hallo", "notiz",
    )

    fun generate(transcript: String): String {
        val text = transcript.replace(Regex("""\s+"""), " ").trim()
        if (text.isEmpty()) return "Note"
        val sentence = text.split(Regex("""(?<=[.!?])\s+""")).first()
        val words = sentence.split(' ').filter { it.isNotEmpty() }.toMutableList()
        val punct = charArrayOf(',', '.', '!', '?')
        while (words.size > 3 && words[0].trim(*punct).lowercase() in fill) words.removeAt(0)
        val title = words.take(7).joinToString(" ").trim(',', '.', '!', '?', ';', ':', ' ')
        if (title.isEmpty()) return "Note"
        return title.replaceFirstChar { it.uppercase() }
    }
}
