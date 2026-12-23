package app.jotter.core

/** Title helpers shared by all backends. Prompts match the desktop app. */
object TextTasks {
    const val TITLE_PROMPT =
        "You write short titles for voice notes. Answer with the title only: 3 to 7 words separated by spaces, in the same language as the note, normal spelling and capitalisation, no quotes, no hyphens between the words, no trailing period."

    private val word = Regex("""[\p{L}\p{M}\p{N}]+""")

    /**
     * Capitalises a title the model wrote in lowercase: a word the transcript writes with capitals inside a sentence (a
     * German noun, a name, "iPhone") gets that spelling, and the title starts with a capital. Words the model wrote with
     * a capital stay as they are. Same rule as the desktop app (Jotter.Core TextTasks.FixCase).
     */
    fun fixCase(title: String, transcript: String): String {
        val seen = HashMap<String, Pair<String, Int>>()
        for (m in word.findAll(transcript)) {
            val w = m.value
            val mixed = w.drop(1).any { it.isUpperCase() }   // "iPhone", "DKMS": meant like that anywhere
            val before = transcript.substring(0, m.range.first).trimEnd(' ', '\t', '\r', '"', '\'', '„', '“', '”', '(')
            val startsSentence = before.isEmpty() || before.last() in ".!?…:\n"
            if (startsSentence && !mixed) continue   // the capital there says nothing about the word
            val (spelling, score) = seen[w.lowercase()] ?: (w to 0)
            val capital = w.any { it.isUpperCase() }
            seen[w.lowercase()] = (if (capital) w else spelling) to score + (if (capital) 1 else -1)
        }
        val fixed = word.replace(title) { m ->
            val known = seen[m.value.lowercase()]
            if (known != null && known.second > 0 && m.value.none { it.isUpperCase() }) known.first else m.value
        }
        val first = fixed.substringBefore(' ')
        return if (first.any { it.isUpperCase() }) fixed else fixed.replaceFirstChar { it.uppercase() }
    }

    fun cleanTitle(raw: String?): String? {
        if (raw.isNullOrBlank()) return null
        val quotes = charArrayOf('"', '„', '“', '”', '\'', '.', ' ')
        var line = raw.lines().first { it.isNotBlank() }.trim().trim(*quotes)
        if (line.startsWith("Title:", ignoreCase = true)) line = line.substring(6).trim().trim('"')
        return if (line.length in 3..90 && line.any { it.isLetterOrDigit() }) line else null
    }
}

/**
 * Whisper writes sounds instead of speech as annotations: "[BLANK_AUDIO]", "[Musik]", "(Lachen)", "*music*". They are not part
 * of the note: removed before the no-speech check, so a recording of only noise counts as silent instead of being titled "[]".
 * Same rule as the desktop app (Jotter.Core Annotations).
 */
object Annotations {
    private val bracketed = Regex("""\[[^\[\]]*\]""")
    private val parenthesized = Regex("""\(\s*(?:[\p{L} ]+|\(["„“][^"„“”]*["“”]\?\))\s*\)""")
    private val starred = Regex("""\*[\p{L} ]+\*|♪+""")
    private val spaces = Regex("""\s+""")

    fun strip(text: String): String =
        text.replace(bracketed, " ").replace(parenthesized, " ").replace(starred, " ").replace(spaces, " ").trim()

    /** True when the text holds no words: fewer than three letters once the annotations are gone. */
    fun isNoSpeech(text: String): Boolean = strip(text).count { it.isLetter() } < 3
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
        if (title.none { it.isLetterOrDigit() }) return "Note"   // only punctuation or brackets left: no usable title
        return title.replaceFirstChar { it.uppercase() }
    }
}
