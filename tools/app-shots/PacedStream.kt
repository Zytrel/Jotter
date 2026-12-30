package app.jotter.speech

/** Temporary: a recording with speech that grows like a real one. */
class PacedStream : java.io.InputStream() {
    private val all = java.io.File("/data/data/app.jotter/files/say.aac").readBytes()
    private val began = android.os.SystemClock.elapsedRealtime()
    private var at = 0
    override fun read() = -1
    override fun read(b: ByteArray, off: Int, len: Int): Int {
        val there = minOf(all.size.toLong(), (android.os.SystemClock.elapsedRealtime() - began) * 16).toInt()   // 128 kbit/s
        val n = minOf(len, there - at)
        if (n <= 0) return -1
        all.copyInto(b, off, at, at + n)
        at += n
        return n
    }
}
