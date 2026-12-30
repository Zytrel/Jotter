package app.jotter.core

import java.io.IOException
import java.io.InputStream
import java.io.InterruptedIOException
import java.io.OutputStream
import java.util.concurrent.ExecutionException
import java.util.concurrent.FutureTask
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException
import java.util.concurrent.atomic.AtomicLong

/** A Wear channel can block even in flush or close. The caller owns the channel and closes it in finally.
 * Only the caller reports progress: a stuck writer waking after cancellation cannot change a later attempt. */
object WatchTransfer {
    fun send(
        header: String, input: InputStream, size: Long, open: () -> OutputStream,
        cancelled: () -> Boolean, progress: (Int) -> Unit, idleMs: Long = 60_000,
    ) {
        require(size > 0 && idleMs > 0)
        if (cancelled()) throw InterruptedIOException()
        val written = AtomicLong()
        val writer = FutureTask<Unit> {
            open().use { out ->
                out.write((header + "\n").toByteArray(Charsets.UTF_8))
                val buffer = ByteArray(32 * 1024)
                while (true) {
                    if (Thread.currentThread().isInterrupted) throw InterruptedIOException()
                    val n = input.read(buffer)
                    if (n < 0) break
                    out.write(buffer, 0, n)
                    written.addAndGet(n.toLong())
                }
                if (written.get() != size) throw IOException("The update file changed while sending")
                out.flush()
            }
        }
        Thread(writer, "Jotter watch update").apply { isDaemon = true }.start()
        var last = 0L
        var since = System.nanoTime()
        try {
            while (true) {
                if (cancelled()) throw InterruptedIOException()
                try {
                    writer.get(minOf(250L, idleMs), TimeUnit.MILLISECONDS)
                    if (cancelled()) throw InterruptedIOException()
                    progress(100)
                    return
                } catch (_: TimeoutException) {
                    val sent = written.get()
                    if (sent != last) {
                        last = sent
                        since = System.nanoTime()
                        progress(minOf(99, (sent * 100 / size).toInt()))
                    } else if (System.nanoTime() - since >= TimeUnit.MILLISECONDS.toNanos(idleMs)) {
                        throw TimeoutException()
                    }
                } catch (e: ExecutionException) {
                    (e.cause as? TimeoutException)?.let { throw it }   // the channel gave no stream in time
                    throw IOException(e.cause?.message, e.cause)
                }
            }
        } finally {
            writer.cancel(true)
        }
    }
}
