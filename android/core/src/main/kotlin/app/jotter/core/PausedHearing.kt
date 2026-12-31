package app.jotter.core

/** The app left the screen while a recording was transcribed on the phone: it goes on when the app is back. */
class LeftScreenException : Exception("The app left the screen")

/**
 * Hears a recording piece by piece and can stop between two pieces. What was heard until then is kept, so that the next try
 * goes on from there: with a screen that goes dark after a minute a long recording would never get to its end otherwise.
 * Kept in memory only: after a restart of the app it is heard from the beginning.
 */
class PausedHearing {
    private class Piece(val text: String, val words: List<TimedWord>)
    private val kept = HashMap<String, List<Piece>>()

    /**
     * [key]: the content of the recording, which is cut into the same pieces each time. [read] hands over the pieces in order,
     * [listen] hears one that starts at the given time. [goOn] is asked before each one. [heard] gets all the text so far.
     */
    fun hear(
        key: String, timed: MutableList<TimedWord>?, goOn: () -> Boolean, heard: (String) -> Unit,
        read: ((ShortArray) -> Unit) -> Unit, listen: (ShortArray, MutableList<TimedWord>, Int) -> String,
    ): String {
        val before = synchronized(kept) { kept[key] }.orEmpty()
        val done = mutableListOf<Piece>()
        val text = StringBuilder()
        var samples = 0L   // samples before the piece: the pieces follow one another without gaps
        read { sound ->
            val piece = before.getOrNull(done.size) ?: run {
                if (!goOn()) {
                    synchronized(kept) { kept[key] = done }
                    throw LeftScreenException()
                }
                val words = mutableListOf<TimedWord>()
                Piece(listen(sound, words, (samples * 1000 / SPEECH_RATE).toInt()), words)
            }
            samples += sound.size
            done += piece
            timed?.addAll(piece.words)
            if (piece.text.isNotEmpty()) {
                text.append(piece.text).append(' ')
                heard(text.toString())
            }
        }
        synchronized(kept) { kept.remove(key) }
        return text.toString().trim()
    }
}
