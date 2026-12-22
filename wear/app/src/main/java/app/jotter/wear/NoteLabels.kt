package app.jotter.wear

import android.content.Context
import android.text.format.DateFormat
import java.time.LocalDate
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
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

/** "Today 14:05", "Yesterday 18:30", "20.12. 07:45": the watch does not know a note's title. */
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
