package app.jotter.widget

import android.annotation.SuppressLint
import android.appwidget.AppWidgetManager
import android.content.Context
import android.content.Intent
import android.graphics.Color as AndroidColor
import android.os.Bundle
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.BaseAdapter
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.ListView
import android.widget.RemoteViews
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import app.jotter.ui.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import app.jotter.ui.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import app.jotter.R
import app.jotter.audio.RecorderState
import app.jotter.core.AppColors
import app.jotter.core.WidgetFilter
import app.jotter.core.WidgetLayout
import app.jotter.core.WidgetNote
import app.jotter.data.SettingsStore
import app.jotter.ui.Choice
import app.jotter.ui.ColorSetting
import app.jotter.ui.JotterTheme
import app.jotter.ui.SwitchRow
import app.jotter.ui.ThemeChoice
import kotlin.math.roundToInt

/**
 * The settings of one widget, with a preview: the home screen opens it when a widget is added, and again from the widget's
 * menu (long press, Android 12 and later). Leaving without the button at the bottom adds nothing and changes nothing.
 */
class WidgetConfigActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // Always dark as the app, so the system bar icons stay light.
        enableEdgeToEdge(SystemBarStyle.dark(AndroidColor.TRANSPARENT), SystemBarStyle.dark(AndroidColor.TRANSPARENT))

        val id = intent?.getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, AppWidgetManager.INVALID_APPWIDGET_ID)
            ?: AppWidgetManager.INVALID_APPWIDGET_ID
        // Until the button at the bottom says otherwise: back takes a new widget off the home screen again.
        setResult(RESULT_CANCELED, Intent().putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id))
        val provider = runCatching { AppWidgetManager.getInstance(this).getAppWidgetInfo(id)?.provider?.className }.getOrNull()
        if (id == AppWidgetManager.INVALID_APPWIDGET_ID || provider == null) {
            finish()
            return
        }

        val store = WidgetStore(this)
        val known = store.known(id)
        val list = provider == ListWidgetProvider::class.java.name
        val look = SettingsStore(this).load().look
        setContent {
            JotterTheme(look = look) {
                if (list) {
                    ListSettings(store.list(id), store.height(id), known, onBack = { finish() }) { options ->
                        store.save(id, options)
                        ListWidgetProvider.update(this, AppWidgetManager.getInstance(this), id)
                        ListWidgetProvider.rowsChanged(this)
                        // A new widget has no list yet, and one that now shows transcripts has to read them.
                        WidgetNotes.refreshAsync(this)
                        done(id)
                    }
                } else {
                    RecordSettings(store.record(id), known, onBack = { finish() }) { options ->
                        store.save(id, options)
                        RecordWidgetProvider.update(this, AppWidgetManager.getInstance(this), id)
                        done(id)
                    }
                }
            }
        }
    }

    private fun done(id: Int) {
        setResult(RESULT_OK, Intent().putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id))
        finish()
    }
}

@Composable
private fun RecordSettings(saved: RecordWidgetOptions, known: Boolean, onBack: () -> Unit, onDone: (RecordWidgetOptions) -> Unit) {
    var shape by rememberSaveable { mutableStateOf(saved.shape.id) }
    var feather by rememberSaveable { mutableStateOf(saved.feather) }
    var color by rememberSaveable { mutableStateOf(saved.color.id) }
    var stop by rememberSaveable { mutableStateOf(saved.stop.id) }
    var transparency by rememberSaveable { mutableStateOf(saved.transparency) }
    var theme by rememberSaveable { mutableStateOf(saved.theme.id) }
    var own by remember { mutableStateOf(saved.own) }
    var corners by rememberSaveable { mutableStateOf(saved.corners) }
    val options = RecordWidgetOptions(
        WidgetShape.fromId(shape), feather, ButtonColor.fromId(color), ButtonColor.fromId(stop), transparency, WidgetTheme.fromId(theme),
        own, corners,
    )
    val tile = options.shape == WidgetShape.Tile

    SettingsFrame(
        title = stringResource(R.string.widget_record_settings),
        known = known,
        onBack = onBack,
        onDone = { onDone(options) },
        preview = {
            // The widget twice: as it waits, and as it looks while a recording runs.
            key(options.copy(transparency = 0)) {
                Row(horizontalArrangement = Arrangement.spacedBy(28.dp)) {
                    listOf(RecorderState(), Running).forEach { state ->
                        AndroidView(
                            factory = { context ->
                                Untouchable(context).apply {
                                    addView(RecordWidgetProvider.views(context, options, state).apply(context, this))
                                }
                            },
                            update = { it.showTransparency(transparency) },
                            modifier = Modifier.size(84.dp),
                        )
                    }
                }
            }
        },
    ) {
        Setting(stringResource(R.string.widget_shape_hint)) {
            Choice(
                stringResource(R.string.widget_shape), shape,
                listOf(
                    WidgetShape.Tile.id to stringResource(R.string.widget_shape_tile),
                    WidgetShape.Button.id to stringResource(R.string.widget_shape_button),
                ),
            ) { shape = it }
        }
        // The button alone has no background and no corner for the feather, and neither has a round tile.
        SwitchRow(
            stringResource(R.string.widget_feather), feather, stringResource(R.string.widget_feather_hint),
            enabled = tile && !options.round,
        ) { feather = it }
        ButtonChoice(stringResource(R.string.widget_record_button), color, options.theme, own) { color = it }
        Setting(stringResource(R.string.widget_stop_button_hint)) {
            ButtonChoice(stringResource(R.string.widget_stop_button), stop, options.theme, own) { stop = it }
        }
        WidgetThemeChoice(theme, own, { theme = it }) { own = it }
        Transparency(transparency, enabled = tile) { transparency = it }
        Corners(corners, usual = TILE_USUAL_CORNERS, max = TILE_CORNERS_MAX, roundAtMax = true, enabled = tile) { corners = it }
    }
}

@Composable
private fun ListSettings(saved: ListWidgetOptions, heightDp: Int, known: Boolean, onBack: () -> Unit, onDone: (ListWidgetOptions) -> Unit) {
    var layout by rememberSaveable { mutableStateOf(saved.layout.id) }
    var color by rememberSaveable { mutableStateOf(saved.color.id) }
    var stop by rememberSaveable { mutableStateOf(saved.stop.id) }
    // The preview shows a running recording after the stop button was chosen, so that the choice can be seen.
    var running by rememberSaveable { mutableStateOf(false) }
    var transparency by rememberSaveable { mutableStateOf(saved.transparency) }
    var theme by rememberSaveable { mutableStateOf(saved.theme.id) }
    var own by remember { mutableStateOf(saved.own) }
    var corners by rememberSaveable { mutableStateOf(saved.corners) }
    var filters by rememberSaveable { mutableStateOf(saved.filters) }
    var addAudio by rememberSaveable { mutableStateOf(saved.addAudio) }
    val options = ListWidgetOptions(
        WidgetLayout.fromId(layout), ButtonColor.fromId(color), ButtonColor.fromId(stop), transparency, WidgetTheme.fromId(theme),
        own, corners, filters, addAudio,
    )
    // The corners the system gives widgets, which the list has until the setting is touched.
    val resources = LocalContext.current.resources
    val usualCorners = (resources.getDimension(R.dimen.widget_radius) / resources.displayMetrics.density).roundToInt()

    // As wide as the frame of the preview leaves it: 16 dp around the frame, 28 dp in it.
    val previewWidth = LocalConfiguration.current.screenWidthDp - 2 * (16 + 28)

    // The person's own newest recordings, as soon as they are read; three made-up ones until then and without recordings.
    val app = LocalContext.current.applicationContext
    val samples = sampleNotes()
    var notes by remember { mutableStateOf(samples) }
    LaunchedEffect(Unit) {
        val own = runCatching { WidgetNotes.preview(app) }.getOrDefault(emptyList())
        if (own.isNotEmpty()) notes = own
    }

    SettingsFrame(
        title = stringResource(R.string.widget_list_settings),
        known = known,
        onBack = onBack,
        onDone = { onDone(options) },
        preview = {
            key(options.copy(transparency = 0), notes, running) {
                AndroidView(
                    factory = { context ->
                        Untouchable(context).apply {
                            val views = RemoteViews(context.packageName, R.layout.widget_list)
                            ListWidgetProvider.frame(context, views, options)
                            ListWidgetProvider.header(
                                context, views, options, if (running) Running else RecorderState(), previewWidth, heightDp = 0,
                                WidgetFilter(), unread = notes.count { it.unread },
                            )
                            val widget = views.apply(context, this)
                            addView(widget)
                            widget.findViewById<ListView>(R.id.widget_list)?.let { rows ->
                                rows.emptyView = widget.findViewById(R.id.widget_empty)
                                rows.adapter = PreviewRows(ListWidgetRows(context, options, heightDp, notes, taps = false))
                            }
                        }
                    },
                    update = { it.showTransparency(transparency) },
                    modifier = Modifier.fillMaxSize().padding(horizontal = 28.dp, vertical = 14.dp),
                )
            }
        },
        previewHeight = 250,
    ) {
        Setting(stringResource(R.string.widget_layout_hint)) {
            Choice(
                stringResource(R.string.widget_layout), layout,
                listOf(
                    WidgetLayout.Compact.id to stringResource(R.string.widget_layout_compact),
                    WidgetLayout.App.id to stringResource(R.string.widget_layout_app),
                    WidgetLayout.Transcript.id to stringResource(R.string.widget_layout_transcript),
                ),
            ) { layout = it }
        }
        SwitchRow(stringResource(R.string.widget_filters), filters, stringResource(R.string.widget_filters_hint)) { filters = it }
        SwitchRow(stringResource(R.string.widget_add_audio), addAudio, stringResource(R.string.widget_add_audio_hint)) { addAudio = it }
        ButtonChoice(stringResource(R.string.widget_record_button), color, options.theme, own) { color = it; running = false }
        Setting(stringResource(R.string.widget_stop_button_hint)) {
            ButtonChoice(stringResource(R.string.widget_stop_button), stop, options.theme, own) { stop = it; running = true }
        }
        WidgetThemeChoice(theme, own, { theme = it }) { own = it }
        Transparency(transparency) { transparency = it }
        Corners(corners, usual = usualCorners, max = LIST_CORNERS_MAX) { corners = it }
    }
}

/** Top bar, the preview on something like a wallpaper, the settings (they scroll) and the button that adds or saves. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SettingsFrame(
    title: String,
    known: Boolean,
    onBack: () -> Unit,
    onDone: () -> Unit,
    preview: @Composable () -> Unit,
    previewHeight: Int = 150,
    settings: @Composable () -> Unit,
) {
    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text(title) },
                navigationIcon = {
                    IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) }
                },
            )
        },
    ) { padding ->
        Column(Modifier.padding(padding).fillMaxSize()) {
            val label = stringResource(R.string.widget_preview)
            Box(
                Modifier
                    .padding(horizontal = 16.dp)
                    .fillMaxWidth()
                    .height(previewHeight.dp)
                    .clip(RoundedCornerShape(18.dp))
                    .background(Brush.linearGradient(Wallpaper))
                    .clearAndSetSemantics { contentDescription = label },
                contentAlignment = Alignment.Center,
            ) { preview() }
            Column(
                Modifier.weight(1f).fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp, vertical = 16.dp),
                verticalArrangement = Arrangement.spacedBy(18.dp),
            ) { settings() }
            Button(onClick = onDone, modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 12.dp)) {
                Text(stringResource(if (known) R.string.save else R.string.widget_add))
            }
        }
    }
}

/** A setting with a line below that says what it does. */
@Composable
private fun Setting(hint: String, enabled: Boolean = true, content: @Composable () -> Unit) {
    Column(Modifier.fillMaxWidth()) {
        content()
        Text(
            hint,
            Modifier.padding(top = 4.dp).alpha(if (enabled) 1f else DISABLED),
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
}

/** The look of the record button or of the stop button. */
@Composable
private fun ButtonChoice(label: String, selected: String, theme: WidgetTheme, own: AppColors?, onSelect: (String) -> Unit) {
    // In a theme in colors its primary color takes the place of gold.
    val context = LocalContext.current
    val tinted = remember(theme, own) { WidgetSkin(context, theme, own).button != null }
    Choice(
        label, selected,
        listOf(
            ButtonColor.Gold.id to stringResource(if (tinted) R.string.primary_color else R.string.widget_color_gold),
            ButtonColor.Red.id to stringResource(R.string.widget_color_red),
            ButtonColor.DarkGold.id to stringResource(if (tinted) R.string.widget_color_dark_primary else R.string.widget_color_dark_gold),
            ButtonColor.DarkRed.id to stringResource(R.string.widget_color_dark_red),
        ),
        onSelect = onSelect,
    )
}

/** A recording that runs since a few seconds, for the previews. */
private val Running = RecorderState(active = true, elapsedMs = 6_000)

/**
 * The theme, as in the app. "Custom" shows the colors of the app and follows them ([own] is null) until one is changed here:
 * from then on the widget has its own three, and the way back is offered.
 */
@Composable
private fun WidgetThemeChoice(theme: String, own: AppColors?, onTheme: (String) -> Unit, onOwn: (AppColors?) -> Unit) {
    val context = LocalContext.current
    val ofApp = remember { WidgetSkin.ofApp(context) }
    val colors = own ?: ofApp
    var open by rememberSaveable { mutableStateOf<String?>(null) }
    ThemeChoice(theme, colors, onTheme)
    if (theme != WidgetTheme.Custom.id) return
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Text(
            stringResource(if (own == null) R.string.widget_custom_follows else R.string.widget_custom_own),
            Modifier.weight(1f), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        if (own != null) TextButton(onClick = { onOwn(null); open = null }) { Text(stringResource(R.string.widget_custom_reset)) }
    }
    @Composable
    fun setting(id: String, title: Int, note: Int, color: Int, onChange: (Int) -> Unit) =
        ColorSetting(stringResource(title), stringResource(note), color, open == id, { open = if (open == id) null else id }, onChange)
    val all = colors.copy(background = colors.page)
    setting("primary", R.string.primary_color, R.string.widget_primary_note, colors.primary) { onOwn(all.copy(primary = it)) }
    setting("secondary", R.string.secondary_color, R.string.widget_secondary_note, colors.secondary) { onOwn(all.copy(secondary = it)) }
    setting("background", R.string.background_color, R.string.widget_background_note, colors.page) { onOwn(all.copy(background = it)) }
}

/** The corners of the tile until "Round corners" is touched, dp (res/drawable/widget_tile.xml). */
private const val TILE_USUAL_CORNERS = 22

/**
 * How round the corners of the background are, in steps of [CORNERS_STEP] dp. Until it is touched it stands on the corners
 * the widget always had ([usual]). With [roundAtMax] the far end is a circle and says so.
 */
@Composable
private fun Corners(value: Int, usual: Int, max: Int, roundAtMax: Boolean = false, enabled: Boolean = true, onChange: (Int) -> Unit) {
    val shown = (if (value < 0) usual else value).coerceIn(0, max)
    Column(Modifier.fillMaxWidth().alpha(if (enabled) 1f else DISABLED)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(stringResource(R.string.widget_corners), Modifier.weight(1f).padding(end = 12.dp))
            Text(
                if (roundAtMax && shown >= max) stringResource(R.string.widget_corners_round) else stringResource(R.string.widget_corners_value, shown),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
        Slider(
            value = shown.toFloat(),
            onValueChange = { onChange(((it / CORNERS_STEP).roundToInt() * CORNERS_STEP).coerceIn(0, max)) },
            valueRange = 0f..max.toFloat(),
            enabled = enabled,
        )
    }
}

/** The preview follows the slider without being built anew for every percent. */
private fun View.showTransparency(percent: Int) {
    findViewById<ImageView>(android.R.id.background)?.imageAlpha = Widgets.alpha(percent)
}

/** How see-through the background is. The slider moves without steps; what counts is the whole percent it stands on. */
@Composable
private fun Transparency(value: Int, enabled: Boolean = true, onChange: (Int) -> Unit) {
    var position by remember { mutableFloatStateOf(value.toFloat()) }
    Column(Modifier.fillMaxWidth().alpha(if (enabled) 1f else DISABLED)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(stringResource(R.string.widget_transparency), Modifier.weight(1f).padding(end = 12.dp))
            Text(
                stringResource(R.string.widget_transparency_value, value),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
        Slider(
            value = position,
            onValueChange = { position = it; onChange(it.roundToInt()) },
            valueRange = 0f..100f,
            enabled = enabled,
        )
    }
}

/** Three recordings for the preview of someone who has none yet: today, yesterday and earlier, one new, one with a star. */
@Composable
private fun sampleNotes(): List<WidgetNote> {
    val titles = listOf(stringResource(R.string.widget_sample_1), stringResource(R.string.widget_sample_2), stringResource(R.string.widget_sample_3))
    return remember(titles) {
        val now = System.currentTimeMillis()
        val hour = 3_600_000L
        listOf(
            WidgetNote("sample-1", titles[0], now - hour, 42_000, unread = true, starred = false),
            WidgetNote("sample-2", titles[1], now - 26 * hour, 75_000, unread = false, starred = true),
            WidgetNote("sample-3", titles[2], now - 9 * 24 * hour, 18_000, unread = false, starred = false),
        )
    }
}

/** The rows of the list widget for the preview: drawn exactly as the home screen draws them. */
private class PreviewRows(private val rows: ListWidgetRows) : BaseAdapter() {
    override fun getCount() = rows.rows.size
    override fun getItem(position: Int): Any = rows.rows[position]
    override fun getItemId(position: Int) = position.toLong()
    override fun isEnabled(position: Int) = false
    override fun getView(position: Int, convertView: View?, parent: ViewGroup): View =
        rows.view(rows.rows[position]).apply(parent.context, parent)
}

/** Holds a widget as a picture: a tap on the preview neither records nor opens anything. */
private class Untouchable(context: Context) : FrameLayout(context) {
    override fun onInterceptTouchEvent(ev: MotionEvent) = true

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent) = true
}

/** Stands in for a wallpaper behind the preview, so that a see-through background shows. */
private val Wallpaper = listOf(Color(0xFF2F4858), Color(0xFF6B4E71), Color(0xFFC98B5E))

/** How faint a setting is drawn while it has no effect, as on the app's settings pages. */
private const val DISABLED = 0.45f
