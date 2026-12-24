package app.jotter.widget

import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.content.Intent
import android.graphics.Typeface
import android.net.Uri
import android.os.Bundle
import android.text.SpannableString
import android.text.Spanned
import android.text.format.DateFormat
import android.text.style.StyleSpan
import android.view.View
import android.widget.RemoteViews
import android.widget.RemoteViewsService
import app.jotter.R
import app.jotter.audio.Recorder
import app.jotter.audio.RecorderState
import app.jotter.core.DayGroup
import app.jotter.core.WidgetLayout
import app.jotter.core.WidgetList
import app.jotter.core.WidgetNote
import app.jotter.ui.formatDuration
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import java.time.temporal.WeekFields
import java.util.Locale

/**
 * The widget with the recordings: any size from 2x2, the list scrolls on the home screen. A tap on a recording opens it in the
 * app, a tap on the header opens the app's list, the button records like the 1x1 widget.
 *
 * It shows the list the app wrote down for it ([WidgetNotes]). It never reads the audio folder on the home screen's behalf and
 * never asks Google Drive, and it has no update interval: it changes when the app's list changes.
 */
class ListWidgetProvider : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        ids.forEach { update(context, manager, it) }
        // After a restart of the phone or an update of the app the list may be older than the folder.
        val pending = goAsync()
        WidgetNotes.refreshAsync(context) { pending.finish() }
    }

    override fun onAppWidgetOptionsChanged(context: Context, manager: AppWidgetManager, id: Int, newOptions: Bundle) {
        val store = WidgetStore(context)
        val before = WidgetList.effectiveLayout(store.list(id).layout, store.height(id))
        // In portrait a widget is as wide as its smallest and as high as its largest size.
        store.saveSize(id, newOptions.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_WIDTH), newOptions.getInt(AppWidgetManager.OPTION_APPWIDGET_MAX_HEIGHT))
        manager.partiallyUpdateAppWidget(id, RemoteViews(context.packageName, R.layout.widget_list).also { name(context, it, id) })
        if (WidgetList.effectiveLayout(store.list(id).layout, store.height(id)) != before) {
            @Suppress("DEPRECATION")
            manager.notifyAppWidgetViewDataChanged(id, R.id.widget_list)
        }
    }

    override fun onDeleted(context: Context, ids: IntArray) {
        val store = WidgetStore(context)
        ids.forEach(store::forget)
    }

    companion object {
        private fun ids(context: Context) = Widgets.ids(context, ListWidgetProvider::class.java)

        /** Whether a list widget is on the home screen: without one the app does not keep a list for it. */
        fun any(context: Context) = ids(context).isNotEmpty()

        /** Whether a widget shows the start of the transcripts: only then are they read. */
        fun wantsSnippets(context: Context): Boolean {
            val store = WidgetStore(context)
            return ids(context).any { store.list(it).layout == WidgetLayout.Transcript }
        }

        fun updateAll(context: Context) {
            val ids = ids(context)
            if (ids.isEmpty()) return
            val manager = AppWidgetManager.getInstance(context)
            ids.forEach { update(context, manager, it) }
        }

        /** Draws the whole widget; the rows come from [ListWidgetService]. */
        fun update(context: Context, manager: AppWidgetManager, id: Int) {
            val options = WidgetStore(context).list(id)
            val views = RemoteViews(context.packageName, R.layout.widget_list)
            frame(context, views, options)
            name(context, views, id)
            header(context, views, options, Recorder.state.value)
            // The id is part of the intent's data, so that every widget gets rows of its own.
            val adapter = Intent(context, ListWidgetService::class.java).putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id)
            adapter.data = Uri.parse(adapter.toUri(Intent.URI_INTENT_SCHEME))
            @Suppress("DEPRECATION")
            views.setRemoteAdapter(R.id.widget_list, adapter)
            views.setEmptyView(R.id.widget_list, R.id.widget_empty)
            views.setPendingIntentTemplate(R.id.widget_list, Widgets.noteTemplate(context))
            manager.updateAppWidget(id, views)
        }

        /** Only the record button and the line of a running recording: the list keeps its place. */
        fun updateHeaders(context: Context) {
            val ids = ids(context)
            if (ids.isEmpty()) return
            val manager = AppWidgetManager.getInstance(context)
            val store = WidgetStore(context)
            val state = Recorder.state.value
            for (id in ids) {
                val views = RemoteViews(context.packageName, R.layout.widget_list)
                header(context, views, store.list(id), state)
                manager.partiallyUpdateAppWidget(id, views)
            }
        }

        /** The rows changed (the list the app keeps, a layout, the colors): the home screen asks for them again. */
        fun rowsChanged(context: Context) {
            val ids = ids(context)
            if (ids.isEmpty()) return
            WidgetStore(context).drawnOn(LocalDate.now().toString())
            @Suppress("DEPRECATION")
            AppWidgetManager.getInstance(context).notifyAppWidgetViewDataChanged(ids, R.id.widget_list)
        }

        /** "Today" and "Yesterday" are from the day the rows were drawn: on another day they are drawn again. */
        fun dayChanged(context: Context) {
            if (any(context) && WidgetStore(context).drawnOn() != LocalDate.now().toString()) rowsChanged(context)
        }

        /** Background, colors and what a tap does. Also used for the preview on the settings screen. */
        fun frame(context: Context, views: RemoteViews, options: ListWidgetOptions) {
            val skin = WidgetSkin(context, options.theme)
            skin.tint(views, R.id.widget_bg) { it.bg }
            views.setInt(R.id.widget_bg, "setImageAlpha", Widgets.alpha(options.transparency))
            skin.tint(views, R.id.widget_feather) { it.gold }
            skin.text(views, R.id.widget_name) { it.ink }
            skin.text(views, R.id.widget_empty) { it.muted }
            skin.text(views, R.id.widget_running_label) { it.ink }
            skin.text(views, R.id.widget_time) { it.ink }
            // Set here and not only in the layout: the home screen would read the texts in the phone's language, not the app's.
            views.setTextViewText(R.id.widget_empty, context.getString(R.string.widget_empty))
            views.setTextViewText(R.id.widget_running_label, context.getString(R.string.recording))
            views.setOnClickPendingIntent(R.id.widget_header, Widgets.appIntent(context))
            views.setOnClickPendingIntent(R.id.widget_empty, Widgets.appIntent(context))
            views.setOnClickPendingIntent(R.id.widget_button, Widgets.recordIntent(context))
            views.setOnClickPendingIntent(R.id.widget_running, Widgets.recordIntent(context))
        }

        /** A narrow widget has no room for the name beside feather and button. */
        private fun name(context: Context, views: RemoteViews, id: Int) {
            val width = WidgetStore(context).width(id)
            views.setTextViewText(R.id.widget_name, if (width in 1 until NAME_FROM_DP) "" else context.getString(R.string.app_name))
        }

        /** The record button, and while a recording runs the stop button and a line with the running time. */
        fun header(context: Context, views: RemoteViews, options: ListWidgetOptions, state: RecorderState) {
            val gold = options.color == ButtonColor.Gold
            if (state.active) {
                views.setInt(R.id.widget_button, "setBackgroundResource", if (gold) R.drawable.widget_ring_gold else R.drawable.widget_ring_red)
                views.setImageViewResource(R.id.widget_button, R.drawable.widget_stop)
                views.setInt(R.id.widget_button, "setColorFilter", context.getColor(if (gold) R.color.widget_gold_on_dark else R.color.widget_red))
                views.setContentDescription(R.id.widget_button, context.getString(R.string.stop_recording))
                val pad = Widgets.dp(context, 12)
                views.setViewPadding(R.id.widget_button, pad, pad, pad, pad)
            } else {
                Widgets.micButton(context, views, R.id.widget_button, options.color)
                val pad = Widgets.dp(context, 9)
                views.setViewPadding(R.id.widget_button, pad, pad, pad, pad)
            }
            views.setViewVisibility(R.id.widget_running, if (state.active) View.VISIBLE else View.GONE)
            Widgets.runningTime(views, R.id.widget_time, state)
            val skin = WidgetSkin(context, options.theme)
            if (gold) skin.tint(views, R.id.widget_stop) { it.gold }
            else views.setInt(R.id.widget_stop, "setColorFilter", context.getColor(R.color.widget_red))
        }

        /** Below this width (dp) the name "Jotter" is left out. */
        private const val NAME_FROM_DP = 170
    }
}

/**
 * The rows of one list widget as its settings want them. Without [taps] a tap on a row does nothing: only rows the home screen
 * asked for can open a recording, the preview on the settings screen cannot.
 */
class ListWidgetRows(
    private val context: Context,
    options: ListWidgetOptions,
    heightDp: Int,
    notes: List<WidgetNote>,
    private val taps: Boolean = true,
) {
    private val layout = WidgetList.effectiveLayout(options.layout, heightDp)
    private val skin = WidgetSkin(context, options.theme)
    private val locale: Locale = context.resources.configuration.locales[0]
    private val zone: ZoneId = ZoneId.systemDefault()
    private val time = DateTimeFormatter.ofLocalizedTime(FormatStyle.SHORT).withLocale(locale)
    private val dateTime = DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT).withLocale(locale)
    private val weekday = DateTimeFormatter.ofPattern("EEE", locale)
    private val day = DateTimeFormatter.ofPattern(DateFormat.getBestDateTimePattern(locale, "dMMM"), locale)
    private val dayAndYear = DateTimeFormatter.ofPattern(DateFormat.getBestDateTimePattern(locale, "dMMMyy"), locale)

    val rows: List<WidgetList.Row> =
        WidgetList.rows(notes, zone, LocalDate.now(), WeekFields.of(locale).firstDayOfWeek, headings = layout == WidgetLayout.App)

    fun view(row: WidgetList.Row): RemoteViews = when (row) {
        is WidgetList.Row.Heading -> heading(row.group)
        is WidgetList.Row.Item -> item(row)
    }

    private fun heading(group: DayGroup): RemoteViews {
        val views = RemoteViews(context.packageName, R.layout.widget_row_heading)
        views.setTextViewText(
            R.id.widget_heading,
            context.getString(
                when (group) {
                    DayGroup.Today -> R.string.group_today
                    DayGroup.Yesterday -> R.string.group_yesterday
                    DayGroup.Week -> R.string.group_week
                    DayGroup.Month -> R.string.group_month
                    DayGroup.Year -> R.string.group_year
                    DayGroup.Older -> R.string.group_older
                },
            ),
        )
        skin.text(views, R.id.widget_heading) { it.muted }
        return views
    }

    private fun item(row: WidgetList.Row.Item): RemoteViews {
        val note = row.note
        val at = Instant.ofEpochMilli(note.at).atZone(zone)
        val views = RemoteViews(
            context.packageName,
            when (layout) {
                WidgetLayout.Compact -> R.layout.widget_row_compact
                WidgetLayout.App -> R.layout.widget_row_app
                WidgetLayout.Transcript -> R.layout.widget_row_transcript
            },
        )
        // A recording that was not opened yet: gold dot and a bold title, as in the app.
        val title: CharSequence = if (!note.unread) note.title
        else SpannableString(note.title).apply { setSpan(StyleSpan(Typeface.BOLD), 0, length, Spanned.SPAN_INCLUSIVE_INCLUSIVE) }
        views.setTextViewText(R.id.widget_title, title)
        skin.text(views, R.id.widget_title) { it.ink }
        views.setViewVisibility(R.id.widget_dot, if (note.unread) View.VISIBLE else View.INVISIBLE)
        skin.tint(views, R.id.widget_dot) { it.gold }
        views.setViewVisibility(R.id.widget_star, if (note.starred) View.VISIBLE else View.GONE)
        skin.tint(views, R.id.widget_star) { it.gold }

        val meta = if (layout == WidgetLayout.App) {
            // Under a heading that names the day the time is enough.
            val whenText = if (row.group == DayGroup.Today || row.group == DayGroup.Yesterday) time.format(at) else dateTime.format(at)
            listOfNotNull(whenText, note.durationMs?.let { formatDuration(it) }).joinToString("  ·  ")
        } else {
            when (row.group) {
                DayGroup.Today, DayGroup.Yesterday -> time.format(at)
                DayGroup.Week -> weekday.format(at)
                DayGroup.Month, DayGroup.Year -> day.format(at)
                DayGroup.Older -> dayAndYear.format(at)
            }
        }
        views.setTextViewText(R.id.widget_meta, meta)
        skin.text(views, R.id.widget_meta) { it.muted }

        if (layout == WidgetLayout.Transcript) {
            views.setViewVisibility(R.id.widget_snippet, if (note.snippet.isEmpty()) View.GONE else View.VISIBLE)
            views.setTextViewText(R.id.widget_snippet, note.snippet)
            skin.text(views, R.id.widget_snippet) { it.muted }
        }
        if (taps) views.setOnClickFillInIntent(R.id.widget_row, Widgets.noteFillIn(note.key))
        return views
    }

    companion object {
        /** Heading and the three kinds of rows. */
        const val VIEW_TYPES = 4
    }
}

/** Gives the home screen the rows of a list widget. */
class ListWidgetService : RemoteViewsService() {
    override fun onGetViewFactory(intent: Intent): RemoteViewsFactory =
        Factory(applicationContext, intent.getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, AppWidgetManager.INVALID_APPWIDGET_ID))

    private class Factory(private val context: Context, private val id: Int) : RemoteViewsFactory {
        private var model: ListWidgetRows? = null

        override fun onCreate() {}

        /** Called on a background thread; only reads the list the app keeps for the widgets. */
        override fun onDataSetChanged() {
            val store = WidgetStore(context)
            model = runCatching { ListWidgetRows(context, store.list(id), store.height(id), WidgetNotes.read(context)) }.getOrNull()
        }

        override fun onDestroy() { model = null }
        override fun getCount() = model?.rows?.size ?: 0

        override fun getViewAt(position: Int): RemoteViews? {
            val m = model ?: return null
            val row = m.rows.getOrNull(position) ?: return null   // the list may have changed since the count was asked
            return m.view(row)
        }

        override fun getLoadingView(): RemoteViews? = null
        override fun getViewTypeCount() = ListWidgetRows.VIEW_TYPES
        override fun getItemId(position: Int) = position.toLong()
        override fun hasStableIds() = false
    }
}
