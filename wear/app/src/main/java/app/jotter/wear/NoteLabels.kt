package app.jotter.wear

import android.content.Context
import android.text.format.DateFormat
import java.time.DayOfWeek
import java.time.LocalDate
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.temporal.TemporalAdjusters
import java.util.Date
import java.util.Locale

/** Where a day lies, as the list words it. */
internal enum class NoteDay { TODAY, YESTERDAY, THIS_YEAR, EARLIER }

internal fun noteDay(day: LocalDate, today: LocalDate): NoteDay = when {
    day == today -> NoteDay.TODAY
    day == today.minusDays(1) -> NoteDay.YESTERDAY
    day.year == today.year -> NoteDay.THIS_YEAR
    else -> NoteDay.EARLIER
}

/** The headings of the list, the same groups as in the phone and Windows apps. */
internal enum class NoteGroup(val title: Int) {
    TODAY(R.string.group_today), YESTERDAY(R.string.group_yesterday), WEEK(R.string.group_week),
    MONTH(R.string.group_month), YEAR(R.string.group_year), OLDER(R.string.group_older),
}

internal fun noteGroup(day: LocalDate, today: LocalDate, firstDayOfWeek: DayOfWeek): NoteGroup = when {
    !day.isBefore(today) -> NoteGroup.TODAY
    day == today.minusDays(1) -> NoteGroup.YESTERDAY
    !day.isBefore(today.with(TemporalAdjusters.previousOrSame(firstDayOfWeek))) -> NoteGroup.WEEK
    day.year != today.year -> NoteGroup.OLDER
    day.month == today.month -> NoteGroup.MONTH
    else -> NoteGroup.YEAR
}

/**
 * When a row of the list was recorded: the time alone under "Today" and "Yesterday", the date with it further back, and only
 * the year for another year, so the line stays short.
 */
internal fun rowTime(context: Context, startedAt: OffsetDateTime, today: LocalDate): String {
    val local = startedAt.atZoneSameInstant(ZoneId.systemDefault())
    val time = DateFormat.getTimeFormat(context).format(Date.from(startedAt.toInstant()))
    val day = local.toLocalDate()
    return when {
        day == today || day == today.minusDays(1) -> time
        day.year == today.year -> {
            val locale = Locale.getDefault()
            local.format(DateTimeFormatter.ofPattern(DateFormat.getBestDateTimePattern(locale, "ddMM"), locale)) + " " + time
        }
        else -> day.year.toString()
    }
}

/** "Today 14:05", "Yesterday 18:30", "20.12. 07:45": for a note without a title. */
fun noteLabel(context: Context, startedAt: OffsetDateTime): String {
    val local = startedAt.atZoneSameInstant(ZoneId.systemDefault())
    val time = DateFormat.getTimeFormat(context).format(Date.from(startedAt.toInstant()))
    fun date(skeleton: String): String {
        val locale = Locale.getDefault()
        return local.format(DateTimeFormatter.ofPattern(DateFormat.getBestDateTimePattern(locale, skeleton), locale))
    }
    return when (noteDay(local.toLocalDate(), LocalDate.now())) {
        NoteDay.TODAY -> context.getString(R.string.today_at, time)
        NoteDay.YESTERDAY -> context.getString(R.string.yesterday_at, time)
        NoteDay.THIS_YEAR -> date("ddMM") + " " + time
        NoteDay.EARLIER -> date("ddMMyy") + " " + time
    }
}

/** 0:48, 12:05, 1:00:00. */
fun formatLength(ms: Long): String {
    val s = ms / 1000
    return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s % 3600 / 60, s % 60) else "%d:%02d".format(s / 60, s % 60)
}
