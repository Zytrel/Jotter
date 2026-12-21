package app.jotter.core

/**
 * Speech models invent stock phrases for recordings that hold only noise ("Thank you.", "Untertitel der Amara.org-Community").
 * Such a recording counts as one without speech, but only when both signs agree: the whole text is a known stock phrase
 * ([isStockPhrase]) and nothing in the audio stands out like a word ([hasSound]). Somebody may really say "Thank you", and a
 * recording without speech is deleted, so when in doubt it counts as speech.
 * Same rule as the Windows app (Jotter.Core PhantomText); shared cases in testdata/shared/audio.json.
 */
object PhantomText {
    private const val MIN_WINDOWS = 150     // 3 s: a shorter recording says too little about its own background noise
    private const val START_WINDOWS = 35    // 0.7 s: the press of the record button and the hand on the phone
    private const val WORD_SPAN = 25        // within half a second ...
    private const val WORD_WINDOWS = 8      // ... 160 ms of sound could be a short word
    private const val SOUND_RATIO = 2.0     // sound is at least twice as loud (6 dB) as the background

    // As normalize leaves them: lower case, letters only, single spaces.
    private val phrases = setOf(
        "thank you", "thank you very much", "thank you so much", "thanks", "thank you for watching", "thanks for watching",
        "thank you for listening", "thanks for listening", "please subscribe", "you", "bye", "bye bye",
        "danke", "danke schön", "vielen dank", "vielen dank fürs zuschauen", "danke fürs zuschauen", "vielen dank fürs zuhören",
        "vielen dank für die aufmerksamkeit", "vielen dank für ihre aufmerksamkeit", "bis zum nächsten mal", "tschüss",
        "untertitel der amara org community", "untertitel von stephanie geiges", "untertitelung des zdf",
        "untertitel im auftrag des zdf", "untertitel im auftrag des zdf für funk", "untertitelung im auftrag des zdf",
        "subtitles by the amara org community",
    )

    private val sentenceEnd = Regex("""[.!?…]+(?:\s+|$)""")
    private val notLetters = Regex("""[^\p{L}]+""")

    private fun normalize(s: String) = s.replace(notLetters, " ").trim().lowercase()

    /** True when every sentence of the text is a stock phrase (they often come repeated). Marks of unclear words do not matter. */
    fun isStockPhrase(text: String): Boolean {
        val sentences = text.split(sentenceEnd).map(::normalize).filter { it.isNotEmpty() }
        return sentences.isNotEmpty() && sentences.all { it in phrases }
    }

    /**
     * Whether something in the recording could be a word, from the loudness (RMS) of consecutive [SilenceTrim.WINDOW]-long
     * windows: sound that stands out from the background for longer than a click, after the first moment. The background is the
     * level the quietest quarter of the recording stays below, so the result does not depend on the volume.
     */
    fun hasSound(windowRms: FloatArray): Boolean {
        val n = windowRms.size
        if (n < MIN_WINDOWS) return true
        val threshold = windowRms.sortedArray()[n / 4] * SOUND_RATIO
        var count = 0
        for (i in START_WINDOWS until n) {
            if (windowRms[i] > threshold) count++
            if (i - WORD_SPAN >= START_WINDOWS && windowRms[i - WORD_SPAN] > threshold) count--
            if (count >= WORD_WINDOWS) return true
        }
        return false
    }
}
