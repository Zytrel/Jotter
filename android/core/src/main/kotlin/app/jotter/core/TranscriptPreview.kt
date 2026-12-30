package app.jotter.core

import java.io.Reader

/** The modern list needs only the first line's worth of text, even for an hours-long recording. */
object TranscriptPreview {
    fun read(reader: Reader): String {
        val text = StringBuilder()
        var space = false
        val input = reader.buffered()
        while (text.length < 120) {
            val n = input.read()
            if (n < 0) break
            val ch = n.toChar()
            if (ch.isWhitespace()) {
                space = text.isNotEmpty()
                continue
            }
            if (space) {
                if (text.length == 119) break
                text.append(' ')
                space = false
            }
            text.append(ch)
        }
        if (text.lastOrNull()?.isHighSurrogate() == true) text.setLength(text.length - 1)
        return text.toString().trimEnd()
    }
}
