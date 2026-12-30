package app.jotter.core

import java.io.ByteArrayOutputStream
import java.io.InterruptedIOException
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertTrue

class WatchTransferTest {
    @Test fun the_header_and_every_byte_arrive_before_completion() {
        val apk = ByteArray(100_000) { it.toByte() }
        val target = ByteArrayOutputStream()
        val progress = mutableListOf<Int>()
        WatchTransfer.send("header", apk.inputStream(), apk.size.toLong(), { target }, { false }, progress::add)
        assertContentEquals("header\n".toByteArray() + apk, target.toByteArray())
        assertEquals(100, progress.last())
    }

    @Test fun cancel_can_interrupt_a_blocked_write_without_publishing_success() {
        val blocked = CountDownLatch(1)
        val stopped = CountDownLatch(1)
        val target = object : ByteArrayOutputStream() {
            override fun write(b: ByteArray, off: Int, len: Int) {
                blocked.countDown()
                try { Thread.sleep(10_000) } finally { stopped.countDown() }
            }
        }
        assertFailsWith<InterruptedIOException> {
            WatchTransfer.send("header", "apk".byteInputStream(), 3, { target }, { blocked.count == 0L }, { error("unexpected progress") })
        }
        assertTrue(stopped.await(2, TimeUnit.SECONDS))
    }

    @Test fun a_stream_that_does_not_open_in_time_counts_as_stalled() {
        assertFailsWith<TimeoutException> {
            WatchTransfer.send("header", "apk".byteInputStream(), 3, { throw TimeoutException("Timed out waiting for Task") }, { false }, { error("unexpected progress") })
        }
    }

    @Test fun a_slow_transfer_that_goes_on_is_not_given_up() {
        val target = object : ByteArrayOutputStream() {
            override fun write(b: ByteArray, off: Int, len: Int) { Thread.sleep(150); super.write(b, off, len) }
        }
        val apk = ByteArray(8 * 32 * 1024)
        WatchTransfer.send("header", apk.inputStream(), apk.size.toLong(), { target }, { false }, { }, idleMs = 600)
        assertEquals("header\n".length + apk.size, target.size())
    }

    @Test fun a_stuck_close_times_out_even_when_all_bytes_have_been_written() {
        val progress = mutableListOf<Int>()
        val release = CountDownLatch(1)
        val closing = CountDownLatch(1)
        val target = object : ByteArrayOutputStream() {
            override fun close() {
                closing.countDown()
                // Like a provider that ignores thread interrupts until the channel itself is closed.
                while (release.count > 0) try { release.await() } catch (_: InterruptedException) { }
            }
        }
        try {
            assertFailsWith<TimeoutException> {
                WatchTransfer.send("header", "apk".byteInputStream(), 3, { target }, { false }, progress::add, idleMs = 500)
            }
            assertEquals(0L, closing.count)
            assertTrue(100 !in progress)
        } finally {
            release.countDown()
        }
    }
}
