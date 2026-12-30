package app.jotter.core

/**
 * What made a transcript: a local Whisper model (Windows) or a cloud service and its model. It is remembered for one note with
 * one text, and shared through Google Drive as a property of the transcript file. Jotter.Core TranscriptSource does the same.
 * A local transcript has no provider; that place says what computed it ("GPU" or "CPU", empty when unknown).
 */
data class TranscriptSource(
    val cloud: Boolean, val provider: String, val model: String,
    /** A local transcript made because the cloud service could not be used, not by choice. */
    val fallback: Boolean = false,
    /** The user changed the text since. Written behind the model's name, where older versions show it as part of the name and carry it along. */
    val edited: Boolean = false,
) {
    /** What the info window lists after "Local" or "Cloud": "Groq · whisper-large-v3" or "small · GPU". */
    val details get() = (if (cloud) listOf(provider, model) else listOf(model, provider)).filter(String::isNotEmpty).joinToString(" · ")

    fun encode() = "${if (cloud) "cloud" else if (fallback) "fallback" else "local"}|${provider.replace("|", "")}|${model.replace("|", "")}${if (edited) EDITED_MARK else ""}"

    enum class Step { None, Push, Adopt }

    companion object {
        /** The Drive property of a transcript file. */
        const val PROPERTY = "jotterSource"

        private const val EDITED_MARK = " (edited)"

        /** Drive allows 124 bytes for a property's name and value together. */
        private const val VALUE_LIMIT = 124 - 12
        private val stamp = Regex("""^(\d{4}-\d{2}-\d{2} \d{4})h?( \(\d+\))?(?: - .*)?$""")

        fun decode(text: String?): TranscriptSource? {
            val p = text?.split('|') ?: return null
            if (p.size != 3 || p[0] !in listOf("cloud", "local", "fallback") || p[2].isEmpty()) return null
            val edited = p[2].length > EDITED_MARK.length && p[2].endsWith(EDITED_MARK)
            return TranscriptSource(p[0] == "cloud", p[1], if (edited) p[2].dropLast(EDITED_MARK.length) else p[2], p[0] == "fallback", edited)
        }

        /** The property value: it names the content it describes, so that it does not survive as a claim about another text. */
        fun toProperty(md5: String, source: TranscriptSource): String {
            // A long name of a model is cut, never the mark behind it.
            var s = source
            fun value() = md5.take(8).lowercase() + "|" + s.encode()
            while (value().toByteArray(Charsets.UTF_8).size > VALUE_LIMIT && s.model.length > 1)
                s = s.copy(model = s.model.dropLast(if (s.model.length > 2 && s.model.last().isLowSurrogate()) 2 else 1))
            return value()
        }

        /** The source a property names for the content with this checksum; null when it is about another content. */
        fun fromProperty(value: String?, md5: String): TranscriptSource? =
            if (value != null && md5.length >= 8 && value.startsWith(md5.take(8) + "|", ignoreCase = true)) decode(value.substring(9)) else null

        /**
         * The part of a note's name that survives a new title (date, time and counter), so that two notes with the same text
         * stay apart. A name without it counts as a whole.
         */
        fun noteStamp(name: String): String =
            stamp.matchEntire(name)?.let { it.groupValues[1] + it.groupValues[2] } ?: name.lowercase()

        fun key(name: String, md5: String) = noteStamp(name) + "|" + md5.lowercase()

        /** What a sync does for one transcript. News made here goes up; otherwise what Drive says counts. */
        fun decide(local: TranscriptSource?, dirty: Boolean, remote: TranscriptSource?): Step {
            if (local != null && (dirty || remote == null)) return if (local == remote && !dirty) Step.None else Step.Push
            return if (remote != null && remote != local) Step.Adopt else Step.None
        }
    }
}

/** Where a device remembers the sources. */
interface SourceStore {
    fun get(key: String): Pair<TranscriptSource?, Boolean>
    fun set(key: String, source: TranscriptSource, dirty: Boolean)
}

/** Shares the sources through Drive. Call after the file sync, with its listing. */
fun SourceStore.sync(remote: RemoteDrive, listing: List<RemoteFile>) {
    for (f in listing) {
        if (f.isFolder || f.md5.length < 8 || !f.name.endsWith(".txt", ignoreCase = true)) continue
        val key = TranscriptSource.key(f.name.substringBeforeLast('.'), f.md5)
        val (local, dirty) = get(key)
        val there = TranscriptSource.fromProperty(f.source, f.md5)
        when (TranscriptSource.decide(local, dirty, there)) {
            TranscriptSource.Step.Push -> {
                remote.setSource(f.id, TranscriptSource.toProperty(f.md5, local!!))
                set(key, local, false)
            }
            TranscriptSource.Step.Adopt -> set(key, there!!, false)
            TranscriptSource.Step.None -> {}
        }
    }
}
