package app.jotter.widget

import android.app.PendingIntent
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
import app.jotter.core.WidgetBar
import app.jotter.core.WidgetFilter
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
        val options = store.list(id)
        fun rows() = WidgetList.effectiveLayout(options.layout, store.height(id)) to filter(context, store, id, options).any
        val before = rows()
        // In portrait a widget is as wide as its smallest and as high as its largest size.
        store.saveSize(id, newOptions.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_WIDTH), newOptions.getInt(AppWidgetManager.OPTION_APPWIDGET_MAX_HEIGHT))
        // What fits into the header depends on the width.
        updateHeader(context, manager, store, id)
        if (rows() != before) {
            @Suppress("DEPRECATION")
            manager.notifyAppWidgetViewDataChanged(id, R.id.widget_list)
        }
    }

    /** A tap on a filter, or on "Show all" below an empty list: only this widget changes, from the list it already has. */
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != ACTION_FILTER) return super.onReceive(context, intent)
        val id = intent.getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, AppWidgetManager.INVALID_APPWIDGET_ID)
        if (id !in ids(context)) return
        val store = WidgetStore(context)
        val on = store.filter(id)
        store.save(
            id,
            when (intent.getStringExtra(EXTRA_FILTER)) {
                UNREAD -> on.copy(unread = !on.unread)
                STARRED -> on.copy(starred = !on.starred)
                LONG -> on.copy(long = !on.long)
                else -> WidgetFilter()
            },
        )
        val manager = AppWidgetManager.getInstance(context)
        updateHeader(context, manager, store, id)
        @Suppress("DEPRECATION")
        manager.notifyAppWidgetViewDataChanged(id, R.id.widget_list)
    }

    override fun onDeleted(context: Context, ids: IntArray) {
        val store = WidgetStore(context)
        ids.forEach(store::forget)
    }

    companion object {
        private const val ACTION_FILTER = "app.jotter.widget.FILTER"
        private const val EXTRA_FILTER = "filter"
        private const val UNREAD = "unread"
        private const val STARRED = "starred"
        private const val LONG = "long"
        private const val ALL = "all"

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
            val store = WidgetStore(context)
            val options = store.list(id)
            val views = RemoteViews(context.packageName, R.layout.widget_list)
            frame(context, views, options)
            header(context, views, options, Recorder.state.value, store.width(id), store.height(id), store.filter(id), store.unread())
            for (place in FilterViews.entries) {
                views.setOnClickPendingIntent(place.unread.root, filterIntent(context, id, UNREAD))
                views.setOnClickPendingIntent(place.star.root, filterIntent(context, id, STARRED))
                views.setOnClickPendingIntent(place.long.root, filterIntent(context, id, LONG))
                views.setOnClickPendingIntent(place.addAudio, Widgets.addAudioIntent(context))
            }
            views.setOnClickPendingIntent(R.id.widget_show_all, filterIntent(context, id, ALL))
            // The id is part of the intent's data, so that every widget gets rows of its own.
            val adapter = Intent(context, ListWidgetService::class.java).putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id)
            adapter.data = Uri.parse(adapter.toUri(Intent.URI_INTENT_SCHEME))
            @Suppress("DEPRECATION")
            views.setRemoteAdapter(R.id.widget_list, adapter)
            views.setEmptyView(R.id.widget_list, R.id.widget_empty)
            views.setPendingIntentTemplate(R.id.widget_list, Widgets.noteTemplate(context))
            manager.updateAppWidget(id, views)
        }

        /** Only the header with the record button and the time of a running recording: the list keeps its place. */
        fun updateHeaders(context: Context) {
            val ids = ids(context)
            if (ids.isEmpty()) return
            val manager = AppWidgetManager.getInstance(context)
            val store = WidgetStore(context)
            for (id in ids) updateHeader(context, manager, store, id)
        }

        private fun updateHeader(context: Context, manager: AppWidgetManager, store: WidgetStore, id: Int) {
            val views = RemoteViews(context.packageName, R.layout.widget_list)
            header(context, views, store.list(id), Recorder.state.value, store.width(id), store.height(id), store.filter(id), store.unread())
            manager.partiallyUpdateAppWidget(id, views)
        }

        /** Each filter of each widget needs an intent of its own: the data makes them different. */
        private fun filterIntent(context: Context, id: Int, filter: String): PendingIntent = PendingIntent.getBroadcast(
            context, 0,
            Intent(context, ListWidgetProvider::class.java).setAction(ACTION_FILTER).setData(Uri.parse("jotter-widget:$id/$filter"))
                .putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id).putExtra(EXTRA_FILTER, filter),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )

        private fun bar(context: Context, options: ListWidgetOptions, state: RecorderState, widthDp: Int, heightDp: Int, unread: Int) = WidgetBar.of(
            widthDp, heightDp, context.resources.configuration.fontScale, options.filters, options.addAudio,
            unread = unread, unreadWord = context.getString(R.string.unread_count, unread).length,
            time = if (state.active) Widgets.timeChars(state.elapsedMs) else 0, label = runningLabel(context, state).length,
        )

        private fun runningLabel(context: Context, state: RecorderState) = context.getString(if (state.paused) R.string.paused else R.string.recording)

        /** The filters that count in a widget: none while it does not show them, so that nothing is hidden without a sign. */
        fun filter(context: Context, store: WidgetStore, id: Int, options: ListWidgetOptions): WidgetFilter =
            if (bar(context, options, RecorderState(), store.width(id), store.height(id), store.unread()).filters == WidgetBar.Place.None) WidgetFilter()
            else store.filter(id)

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
            val skin = WidgetSkin(context, options.theme, options.background)
            views.setImageViewResource(android.R.id.background, Widgets.panel(options.corners))
            skin.tint(views, android.R.id.background) { it.bg }
            views.setInt(android.R.id.background, "setImageAlpha", Widgets.alpha(options.transparency))
            skin.tint(views, R.id.widget_feather) { it.gold }
            skin.text(views, R.id.widget_name) { it.ink }
            skin.text(views, R.id.widget_empty_text) { it.muted }
            skin.text(views, R.id.widget_show_all) { it.ink }
            skin.text(views, R.id.widget_running_label) { it.muted }
            skin.text(views, R.id.widget_time) { it.ink }
            // Set here and not only in the layout: the home screen would read the texts in the phone's language, not the app's.
            views.setTextViewText(R.id.widget_show_all, context.getString(R.string.widget_show_all))
            views.setOnClickPendingIntent(R.id.widget_header, Widgets.appIntent(context))
            views.setOnClickPendingIntent(R.id.widget_empty, Widgets.appIntent(context))
            views.setOnClickPendingIntent(R.id.widget_button, Widgets.recordIntent(context))
        }

        /**
         * The header: feather, name and record button. While a recording runs the button stops it, and to its left stand
         * "Recording…" and the running time, in the same line, so that the list below never moves. If they are switched on,
         * the filters and the button that adds audio stand at the right, here or in the row below ([WidgetBar] says where).
         *
         * The time has digits of one width and a place of one width, so nothing beside it moves while it counts.
         */
        fun header(
            context: Context, views: RemoteViews, options: ListWidgetOptions, state: RecorderState, widthDp: Int, heightDp: Int,
            filter: WidgetFilter, unread: Int,
        ) {
            // The symbol on the disc of 36 dp: the square 12 dp, the microphone 18 dp.
            if (state.active) Widgets.stopButton(context, views, R.id.widget_button, options.stop)
            else Widgets.micButton(context, views, R.id.widget_button, options.color)
            val pad = Widgets.dp(context, Widgets.DISC_MARGIN_DP + if (state.active) 12 else 9)
            views.setViewPadding(R.id.widget_button, pad, pad, pad, pad)

            val scale = context.resources.configuration.fontScale
            val label = runningLabel(context, state)
            val bar = bar(context, options, state, widthDp, heightDp, unread)
            views.setViewVisibility(R.id.widget_feather, shown(bar.feather))
            // Without its text the name still fills the room between feather and what stands at the right.
            views.setTextViewText(R.id.widget_name, if (bar.name) context.getString(R.string.app_name) else "")
            views.setViewVisibility(R.id.widget_running_label, shown(bar.label))
            views.setTextViewText(R.id.widget_running_label, label)
            // Should the word be wider than estimated, it is cut short: time and button keep their place.
            views.setInt(R.id.widget_running_label, "setMaxWidth", Widgets.dp(context, WidgetBar.labelWidth(label.length, scale).toInt()))
            views.setViewVisibility(R.id.widget_time, shown(state.active))
            views.setInt(R.id.widget_time, "setMinWidth", Widgets.dp(context, WidgetBar.digitsWidth(Widgets.timeChars(state.elapsedMs), scale).toInt() + 1))
            Widgets.runningTime(views, R.id.widget_time, state)

            val skin = WidgetSkin(context, options.theme, options.background)
            views.setViewVisibility(R.id.widget_filter_row, shown(bar.filters == WidgetBar.Place.Row))
            for (place in FilterViews.entries) {
                val here = bar.filters == place.place
                views.setViewVisibility(place.root, shown(here))
                if (here) filters(context, views, skin, place, bar, filter, unread)
                views.setViewVisibility(place.addAudio, shown(bar.addAudio == place.place))
                skin.tint(views, place.addAudio) { it.muted }
                views.setContentDescription(place.addAudio, context.getString(R.string.import_audio))
            }

            // Beside the record button itself the filters keep as much distance as the button that adds audio has. The room is
            // there: it is what [WidgetBar] keeps for the running time, which brings a margin of its own.
            val besideButton = !state.active && bar.addAudio != WidgetBar.Place.Header
            views.setViewPadding(R.id.widget_head_filters, 0, 0, if (besideButton) Widgets.dp(context, FILTERS_END_DP) else 0, 0)

            // What an empty list says: that there is nothing yet, or that the filters hide everything.
            val on = if (bar.filters == WidgetBar.Place.None) WidgetFilter() else filter
            views.setTextViewText(
                R.id.widget_empty_text,
                context.getString(
                    when (on) {
                        WidgetFilter() -> R.string.widget_empty
                        WidgetFilter(unread = true) -> R.string.no_unread
                        WidgetFilter(starred = true) -> R.string.no_starred
                        else -> R.string.no_matches
                    },
                ),
            )
            views.setViewVisibility(R.id.widget_show_all, shown(on.any))
        }

        private fun shown(visible: Boolean) = if (visible) View.VISIBLE else View.GONE

        /** The three filters: outlined, and with a golden rim and ground while they are on, as in the app. */
        private fun filters(context: Context, views: RemoteViews, skin: WidgetSkin, at: FilterViews, bar: WidgetBar, on: WidgetFilter, unread: Int) {
            val unreadLabel = context.getString(R.string.unread_count, unread)
            views.setTextViewText(at.unreadText, if (bar.unreadWord) unreadLabel else unread.toString())
            skin.text(views, at.unreadText) { if (on.unread) it.ink else it.muted }
            skin.tint(views, at.unreadDot) { it.gold }
            views.setImageViewResource(at.star.content, if (on.starred) R.drawable.ic_widget_filter_star_on else R.drawable.ic_widget_filter_star)
            skin.tint(views, at.star.content) { if (on.starred) it.gold else it.muted }
            skin.text(views, at.long.content) { if (on.long) it.ink else it.muted }
            pill(context, views, skin, at.unread, on.unread, unreadLabel, bar.padding, bar.gap)
            pill(context, views, skin, at.star, on.starred, context.getString(R.string.starred_only), bar.padding + 1, bar.gap)
            pill(context, views, skin, at.long, on.long, context.getString(R.string.long_only), bar.padding, bar.gap)
        }

        private fun pill(context: Context, views: RemoteViews, skin: WidgetSkin, at: FilterViews.Pill, on: Boolean, description: String, padding: Int, gap: Int) {
            views.setContentDescription(at.root, description)
            views.setViewPadding(at.root, Widgets.dp(context, gap), 0, 0, 0)
            val side = Widgets.dp(context, padding)
            views.setViewPadding(at.content, side, 0, side, 0)
            skin.tint(views, at.rim) { if (on) it.gold else it.muted }
            views.setInt(at.rim, "setImageAlpha", if (on) 255 else RIM_ALPHA)
            skin.tint(views, at.fill) { it.gold }
            views.setInt(at.fill, "setImageAlpha", if (on) FILL_ALPHA else 0)
        }

        /** The rim of a filter that is off, and the ground of one that is on: faint, on any background. */
        private const val RIM_ALPHA = 115
        private const val FILL_ALPHA = 46

        /** Between the last filter and the record button. */
        private const val FILTERS_END_DP = 10
    }
}

/** The views of the filters and of the button that adds audio, in the header and in the row below it. */
private enum class FilterViews(
    val place: WidgetBar.Place, val root: Int, val unread: Pill, val unreadDot: Int, val unreadText: Int, val star: Pill, val long: Pill, val addAudio: Int,
) {
    Head(
        WidgetBar.Place.Header, R.id.widget_head_filters,
        Pill(R.id.widget_head_unread, R.id.widget_head_unread_fill, R.id.widget_head_unread_rim, R.id.widget_head_unread_content),
        R.id.widget_head_unread_dot, R.id.widget_head_unread_text,
        Pill(R.id.widget_head_star, R.id.widget_head_star_fill, R.id.widget_head_star_rim, R.id.widget_head_star_content),
        Pill(R.id.widget_head_long, R.id.widget_head_long_fill, R.id.widget_head_long_rim, R.id.widget_head_long_content),
        R.id.widget_add_audio,
    ),
    Row(
        WidgetBar.Place.Row, R.id.widget_row_filters,
        Pill(R.id.widget_row_unread, R.id.widget_row_unread_fill, R.id.widget_row_unread_rim, R.id.widget_row_unread_content),
        R.id.widget_row_unread_dot, R.id.widget_row_unread_text,
        Pill(R.id.widget_row_star, R.id.widget_row_star_fill, R.id.widget_row_star_rim, R.id.widget_row_star_content),
        Pill(R.id.widget_row_long, R.id.widget_row_long_fill, R.id.widget_row_long_rim, R.id.widget_row_long_content),
        R.id.widget_row_add_audio,
    );

    class Pill(val root: Int, val fill: Int, val rim: Int, val content: Int)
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
    private val skin = WidgetSkin(context, options.theme, options.background)
    private val locale: Locale = context.resources.configuration.locales[0]
    private val zone: ZoneId = ZoneId.systemDefault()
    private val time = DateTimeFormatter.ofLocalizedTime(FormatStyle.SHORT).withLocale(locale)
    private val dateTime = DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT).withLocale(locale)
    private val weekday = DateTimeFormatter.ofPattern("EEE", locale)
    private val day = DateTimeFormatter.ofPattern(DateFormat.getBestDateTimePattern(locale, "dMMM"), locale)
    private val dayAndYear = DateTimeFormatter.ofPattern(DateFormat.getBestDateTimePattern(locale, "dMMMyy"), locale)

    val rows: List<WidgetList.Row> =
        WidgetList.rows(notes, zone, LocalDate.now(), WeekFields.of(locale).firstDayOfWeek, headings = layout != WidgetLayout.Compact)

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
            model = runCatching {
                val options = store.list(id)
                val filter = ListWidgetProvider.filter(context, store, id, options)
                ListWidgetRows(context, options, store.height(id), WidgetNotes.read(context).filter(filter::shows))
            }.getOrNull()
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
