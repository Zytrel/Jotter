package app.jotter.core

/** Title helpers shared by all backends. Prompts match the desktop app. */
object TextTasks {
    const val TITLE_PROMPT =
        "You write short titles for voice notes. Answer with the title only: 2 to 6 words that name the main topic, written in the language of the note (a German note gets a German title, an English note an English one). Write normal words with spaces between them and normal capitalisation; never join words together. No quotes, no trailing period. If the note covers several things, name only the most important one."

    const val RESTORE_PROMPT =
        "You restore capitalization and punctuation in speech-to-text transcripts that are written in lowercase without punctuation. " +
            "Add capital letters (sentence starts, nouns where the language requires it, names), commas, periods and question marks. " +
            "Do not add, remove, replace or reorder any word. Keep passages like (\"word\"?) unchanged. Answer with the transcript only."

    /** A short, properly written sample that steers Whisper's style; null when the language is unknown ("auto"). */
    fun stylePrompt(language: String): String? = when (language.lowercase()) {
        "de" -> "Das ist eine Sprachnotiz. Ich habe heute mit Anna telefoniert, und wir haben den Termin auf Montag verschoben."
        "en" -> "This is a voice note. I spoke with Anna on the phone today, and we moved the appointment to Monday."
        else -> null
    }

    /**
     * True for a style failure of the recognizer: a longer text with (almost) no capital letters and no sentence punctuation,
     * or a short one with none at all. Same rule as the desktop app (TextTasks.IsUncased).
     */
    fun isUncased(text: String): Boolean {
        val letters = text.count { it.isLetter() }
        val upper = text.count { it.isUpperCase() }
        val punct = text.count { it in ".!?,;:" }
        if (text.length >= 80 && letters >= 60) return upper * 100 < letters && punct * 100 < letters
        return upper == 0 && punct == 0 && text.any { it.isLowerCase() }   // scripts without case have nothing to restore
    }

    private fun skeleton(s: String) = s.filter { it.isLetterOrDigit() }.lowercase()

    /** Accepts a restored text only if it has exactly the same letters and digits (ignoring case), so no content can change. */
    fun isSafeRestoration(original: String, restored: String?): Boolean =
        !restored.isNullOrBlank() && skeleton(original) == skeleton(restored)

    /** Splits at word boundaries into pieces of about [size] characters. */
    fun chunk(text: String, size: Int = 1200): List<String> {
        val parts = mutableListOf<String>()
        val cur = StringBuilder()
        for (w in text.split(' ', '\n').filter { it.isNotEmpty() }) {
            if (cur.isNotEmpty() && cur.length + w.length + 1 > size) { parts.add(cur.toString()); cur.clear() }
            if (cur.isNotEmpty()) cur.append(' ')
            cur.append(w)
        }
        if (cur.isNotEmpty()) parts.add(cur.toString())
        return parts
    }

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

    /**
     * False for an answer that is no title a person would write: words glued together ("WearAndroidListSyncOptimizeSync"),
     * more than eight words (the model listed the whole note), or letters of a script the note does not use. A glued word
     * the note itself contains is a name and fine, and so are short names like "GitHub", "OneDrive" or "WhatsApp".
     * Same rule as the desktop app (Jotter.Core TextTasks.IsUsableTitle).
     */
    fun isUsableTitle(title: String, transcript: String): Boolean {
        val words = title.split(' ').filter { it.isNotEmpty() }
        if (words.size > 8) return false
        for (w in words) {
            val humps = (1 until w.length).count { w[it - 1].isLowerCase() && w[it].isUpperCase() }
            if (humps >= 2 && w.length >= 12 && w !in transcript) return false
        }
        return title.none(::isEastAsian) || transcript.any(::isEastAsian)
    }

    private fun isEastAsian(c: Char) = c >= '\u2E80' && c.isLetter()

    /** What a model answered without the thoughts some write in front of it (own servers mostly); null when nothing is left. */
    fun withoutThinking(raw: String?): String? =
        raw?.replace(Regex("""<think>.*?(</think>|$)""", RegexOption.DOT_MATCHES_ALL), "")?.trim()?.ifEmpty { null }

    fun cleanTitle(raw: String?): String? {
        if (raw.isNullOrBlank()) return null
        val quotes = charArrayOf('"', '„', '“', '”', '\'', '.', ' ')
        var line = raw.lines().first { it.isNotBlank() }.trim().trim(*quotes)
        if (line.startsWith("Title:", ignoreCase = true)) line = line.substring(6).trim().trim('"')
        // Small models sometimes answer with a slug ("dkms-los-schicken"): turn it back into words.
        if (' ' !in line && line.count { it == '-' || it == '_' } >= 2) {
            line = line.split('-', '_').filter { it.isNotEmpty() }.joinToString(" ")
            line = line.replaceFirstChar { it.uppercase() }
        }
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
