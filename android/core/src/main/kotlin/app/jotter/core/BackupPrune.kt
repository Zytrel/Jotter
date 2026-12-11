package app.jotter.core

import java.time.Instant
import java.time.ZoneOffset
import java.time.ZonedDateTime

/** Optional clean-up of old backups (off by default; mirrors the Windows app). Pure date maths, no file access. */
object BackupPrune {
    const val DAYS = "days"
    const val WEEKS = "weeks"
    const val MONTHS = "months"
    val UNITS = listOf(DAYS, WEEKS, MONTHS)

    /** Epoch millis before which a backup is too old, or null when [value] is below 1 or absurdly large (nothing is old enough). */
    fun cutoffMillis(value: Int, unit: String, nowMillis: Long): Long? {
        if (value < 1) return null
        return try {
            val now = ZonedDateTime.ofInstant(Instant.ofEpochMilli(nowMillis), ZoneOffset.UTC)
            val cut = when (unit) {
                WEEKS -> now.minusWeeks(value.toLong())
                MONTHS -> now.minusMonths(value.toLong())
                else -> now.minusDays(value.toLong())
            }
            cut.toInstant().toEpochMilli().takeIf { it > 0 }
        } catch (e: Exception) { null }
    }

    /** True when a backup copy made at [copiedMillis] is older than the period. Unknown times (<= 0) are never old. */
    fun isOld(copiedMillis: Long, value: Int, unit: String, nowMillis: Long): Boolean {
        if (copiedMillis <= 0) return false
        val cut = cutoffMillis(value, unit, nowMillis) ?: return false
        return copiedMillis < cut
    }
}
