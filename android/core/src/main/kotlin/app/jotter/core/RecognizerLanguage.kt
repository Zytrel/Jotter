package app.jotter.core

import java.util.Locale

/** Which language Android's recognizer is asked for. It knows languages with a region ("de-DE"), and each needs its own pack. */
object RecognizerLanguage {
    private val ENGLISH = setOf("US", "GB", "AU", "CA", "IN", "IE", "SG")

    /** [setting]: "auto" or an ISO 639-1 code. [phone]: the language of the phone; an English phone in Germany says "en-DE", which no recognizer knows. */
    fun tag(setting: String, phone: Locale): String {
        val language = if (setting == "auto") phone.language else setting
        return when (language) {
            "de" -> "de-DE"
            "en" -> if (phone.language == "en" && phone.country in ENGLISH) "en-${phone.country}" else "en-US"
            else -> if (setting == "auto") phone.toLanguageTag() else language
        }
    }

    /** The one of [there] that serves [wanted]: the same, or the same language of another region; null when there is none. */
    fun pick(wanted: String, there: List<String>): String? {
        fun key(tag: String) = tag.replace('_', '-').lowercase()
        return there.firstOrNull { key(it) == key(wanted) }
            ?: there.firstOrNull { key(it).substringBefore('-') == key(wanted).substringBefore('-') }
    }
}
