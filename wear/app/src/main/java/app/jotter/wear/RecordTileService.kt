package app.jotter.wear

import android.graphics.Bitmap
import androidx.wear.protolayout.ActionBuilders
import androidx.wear.protolayout.ColorBuilders.argb
import androidx.wear.protolayout.DimensionBuilders.dp
import androidx.wear.protolayout.DimensionBuilders.expand
import androidx.wear.protolayout.DimensionBuilders.sp
import androidx.wear.protolayout.LayoutElementBuilders
import androidx.wear.protolayout.ModifiersBuilders
import androidx.wear.protolayout.ResourceBuilders
import androidx.wear.protolayout.TimelineBuilders
import androidx.wear.protolayout.TypeBuilders
import androidx.wear.protolayout.expression.DynamicBuilders.DynamicInstant
import androidx.wear.protolayout.expression.DynamicBuilders.DynamicInt32
import androidx.wear.protolayout.expression.DynamicBuilders.DynamicString
import androidx.wear.tiles.EventBuilders
import androidx.wear.tiles.RequestBuilders
import androidx.wear.tiles.TileBuilders
import androidx.wear.tiles.TileService
import com.google.common.util.concurrent.Futures
import com.google.common.util.concurrent.ListenableFuture
import java.io.ByteArrayOutputStream
import java.time.Instant

/**
 * Mirrors the app, also in its look ([WatchLook]): idle shows the big mic and "Ready to start"; while recording it shows discard, pause/resume and
 * save around the elapsed time, and discarding asks first. One tap starts and the tile stays on screen: the tap goes through the invisible
 * [TileStartActivity], because only a visible app may open the microphone. The rest is handled on the tile itself.
 */
class RecordTileService : TileService() {
    override fun onTileRequest(request: RequestBuilders.TileRequest): ListenableFuture<TileBuilders.Tile> {
        // Ids carry the start time and pause state, so a repeated request cannot act on a later recording or
        // toggle the pause twice.
        val before = Recording.state.value
        when (request.currentState.lastClickableId) {
            id("discard", before) -> confirmDiscardOf = before.startedAt
            id("keep", before) -> confirmDiscardOf = 0L
            id("confirm", before) -> Recording.discard(this)
            id("save", before) -> Recording.stop(this)
            id("pause", before) -> Recording.togglePause(this)
        }
        val state = Recording.state.value
        if (!state.recording) confirmDiscardOf = 0L

        val tile = TileBuilders.Tile.Builder()
            .setResourcesVersion(resourcesVersion())
            .setTileTimeline(TimelineBuilders.Timeline.fromLayoutElement(layout(state)))
        return Futures.immediateFuture(tile.build())
    }

    /**
     * The tile came into view or left it. With a recording running the screen stays on only while the tile shows it:
     * on the watch face or elsewhere it may dim again. The system sends these in batches and not always at once, so
     * the start from the tile does not wait for them.
     */
    override fun onRecentInteractionEventsAsync(
        events: MutableList<EventBuilders.TileInteractionEvent>,
    ): ListenableFuture<Void> {
        when (events.maxByOrNull { it.timestamp }?.eventType) {
            EventBuilders.TileInteractionEvent.ENTER -> Recording.keepScreenOnForTile(this, true)
            EventBuilders.TileInteractionEvent.LEAVE -> Recording.keepScreenOnForTile(this, false)
        }
        return Futures.immediateFuture(null)
    }

    override fun onTileResourcesRequest(
        request: RequestBuilders.ResourcesRequest,
    ): ListenableFuture<ResourceBuilders.Resources> {
        val resources = ResourceBuilders.Resources.Builder().setVersion(resourcesVersion())
        val ids = mapOf(
            BACKGROUND to R.drawable.screen_background,
            DISC to R.drawable.record_disc,
            ICON_MIC to R.drawable.ic_mic,
            ICON_PAUSE to R.drawable.ic_pause,
            ICON_PLAY to R.drawable.ic_play,
            SIDE_DISC to R.drawable.side_disc,
            SIDE_DISC_DISCARD to R.drawable.side_disc_discard,
            PAUSE_DISC to R.drawable.record_disc,
            SAVE_DISC to R.drawable.side_disc,
            ICON_CLOSE to R.drawable.ic_close,
            ICON_BIN to R.drawable.ic_delete_outline,
            ICON_CHECK to R.drawable.ic_check,
            TEXT_READY to R.drawable.tile_ready,
            TEXT_FAILED to R.drawable.tile_failed,
        )
        ids.forEach { (id, drawable) -> resources.addIdToImageMapping(id, image(drawable)) }
        // The drawables have the watch's own look; for any other the same pictures are drawn here.
        if (look != WatchLook()) {
            TileArt(look, this.resources.displayMetrics.density).pictures().forEach { (id, picture) -> resources.addIdToImageMapping(id, image(picture)) }
        }
        return Futures.immediateFuture(resources.build())
    }

    private val look get() = LookStore.get(this).look

    /** The text images differ by language and the others by look, so a change of either has to fetch them again. */
    private fun resourcesVersion() = "$RESOURCES_VERSION-${resources.configuration.locales[0].language}-${look.hashCode().toString(16)}"

    private fun image(resId: Int) = ResourceBuilders.ImageResource.Builder()
        .setAndroidResourceByResId(
            ResourceBuilders.AndroidImageResourceByResId.Builder().setResourceId(resId).build(),
        )
        .build()

    private fun image(picture: Bitmap): ResourceBuilders.ImageResource {
        val png = ByteArrayOutputStream().also { picture.compress(Bitmap.CompressFormat.PNG, 100, it) }.toByteArray()
        return ResourceBuilders.ImageResource.Builder()
            .setInlineResource(
                ResourceBuilders.InlineImageResource.Builder()
                    .setData(png)
                    .setWidthPx(picture.width)
                    .setHeightPx(picture.height)
                    .setFormat(ResourceBuilders.IMAGE_FORMAT_UNDEFINED)   // = as the data says: PNG
                    .build(),
            )
            .build()
    }

    private fun layout(state: RecordingState): LayoutElementBuilders.LayoutElement {
        val column = LayoutElementBuilders.Column.Builder()
            .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
        if (state.recording && confirmDiscardOf == state.startedAt) {
            column
                .addContent(question())
                .addContent(spacer(8f))
                .addContent(answers(state))
        } else if (state.recording) {
            column
                .addContent(controls(state))
                .addContent(under(8f, time(state)))
        } else {
            column
                .addContent(disc(ICON_MIC, R.string.record, clickable(state)))
                .addContent(
                    under(
                        10f,
                        if (state.failed) label(TEXT_FAILED, R.drawable.tile_failed, R.string.recording_failed)
                        else label(TEXT_READY, R.drawable.tile_ready, R.string.ready_to_start),
                    ),
                )
        }
        return LayoutElementBuilders.Box.Builder()
            .setWidth(expand())
            .setHeight(expand())
            .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .addContent(
                LayoutElementBuilders.Image.Builder()
                    .setResourceId(BACKGROUND)
                    .setWidth(expand())
                    .setHeight(expand())
                    .setContentScaleMode(LayoutElementBuilders.CONTENT_SCALE_MODE_FILL_BOUNDS)
                    .build(),
            )
            .addContent(column.build())
            .build()
    }

    /**
     * What stands under the big button, in the same fixed room as in the app, so that the button does not move when a
     * recording starts: the lettering and the time are not the same height.
     */
    private fun under(gap: Float, content: LayoutElementBuilders.LayoutElement): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Box.Builder()
            .setHeight(dp(UNDER_BUTTON_DP.toFloat()))
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_TOP)
            .addContent(
                LayoutElementBuilders.Column.Builder()
                    .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
                    .addContent(spacer(gap))
                    .addContent(content)
                    .build(),
            )
            .build()

    /** A text image at its own size, read out as [description]. */
    private fun label(id: String, drawable: Int, description: Int): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Box.Builder()
            .setModifiers(described(getString(description)))
            .addContent(sized(id, drawable))
            .build()

    /**
     * The elapsed time. The watch counts it on by itself every second: it shows the time since [Recording.elapsedMs] ago.
     * Text in the system's font, because a tile cannot change images on its own, nor use the app's font.
     */
    private fun time(state: RecordingState): LayoutElementBuilders.LayoutElement {
        val elapsed = Recording.elapsedMs()
        val now = formatElapsed(elapsed)
        val text = TypeBuilders.StringProp.Builder(now)
        if (!state.paused) {
            val running = DynamicInstant.withSecondsPrecision(Instant.now().minusMillis(elapsed))
                .durationUntil(DynamicInstant.platformTimeWithSecondsPrecision())
            val twoDigits = DynamicInt32.IntFormatter.Builder().setMinIntegerDigits(2).build()
            // A recording ends after an hour at the latest, so minutes and seconds are enough.
            text.setDynamicValue(
                running.toIntMinutes().format(twoDigits)
                    .concat(DynamicString.constant(":"))
                    .concat(running.secondsPart.format(twoDigits)),
            )
        }
        val builder = LayoutElementBuilders.Text.Builder()
            .setText(text.build())
            .setFontStyle(
                LayoutElementBuilders.FontStyle.Builder()
                    .setSize(sp(20f))
                    .setWeight(LayoutElementBuilders.FONT_WEIGHT_MEDIUM)
                    .setColor(argb(if (look.modern) look.colors.ink else look.colors.secondaryText))
                    .build(),
            )
        if (!state.paused) {
            builder.setLayoutConstraintsForDynamicText(TypeBuilders.StringLayoutConstraint.Builder("00:00").build())
        }
        return builder.build()
    }

    /** "Discard recording?", as the app asks. */
    private fun question(): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Text.Builder()
            .setText(getString(R.string.discard_question))
            .setMaxLines(2)
            .setMultilineAlignment(LayoutElementBuilders.TEXT_ALIGN_CENTER)
            .setFontStyle(LayoutElementBuilders.FontStyle.Builder().setSize(sp(16f)).setColor(argb(look.colors.ink)).build())
            .build()

    /** Under the question: X keeps the recording, the bin discards it. */
    private fun answers(state: RecordingState): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Row.Builder()
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .addContent(side(ICON_CLOSE, android.R.string.cancel, id("keep", state)))
            .addContent(LayoutElementBuilders.Spacer.Builder().setWidth(dp(8f)).build())
            .addContent(side(ICON_BIN, R.string.discard, id("confirm", state), discard = true))
            .build()

    private fun sized(id: String, drawable: Int): LayoutElementBuilders.LayoutElement {
        val picture = checkNotNull(getDrawable(drawable))
        val density = resources.displayMetrics.density
        return LayoutElementBuilders.Image.Builder()
            .setResourceId(id)
            .setWidth(dp(picture.intrinsicWidth / density))
            .setHeight(dp(picture.intrinsicHeight / density))
            .setColorFilter(LayoutElementBuilders.ColorFilter.Builder().setTint(argb(look.colors.ink)).build())
            .build()
    }

    private fun described(text: String) = ModifiersBuilders.Modifiers.Builder()
        .setSemantics(ModifiersBuilders.Semantics.Builder().setContentDescription(text).build())
        .build()

    private fun controls(state: RecordingState): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Row.Builder()
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .addContent(side(ICON_BIN, R.string.discard, id("discard", state)))
            .addContent(LayoutElementBuilders.Spacer.Builder().setWidth(dp(2f)).build())
            .addContent(
                disc(
                    if (state.paused) ICON_PLAY else ICON_PAUSE,
                    if (state.paused) R.string.resume else R.string.pause,
                    loadClickable(id("pause", state)),
                    quiet = true,
                ),
            )
            .addContent(LayoutElementBuilders.Spacer.Builder().setWidth(dp(2f)).build())
            .addContent(side(ICON_CHECK, R.string.save, id("save", state), save = true))
            .build()

    /** The big button as in the app: the disc with its ring and shadow, 88 dp in all, and the icon on top. In "Modern" it is dark when [quiet]. */
    private fun disc(
        icon: String, description: Int, click: ModifiersBuilders.Clickable, quiet: Boolean = false,
    ): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Box.Builder()
            .setWidth(dp(88f))
            .setHeight(dp(88f))
            .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .setModifiers(
                ModifiersBuilders.Modifiers.Builder()
                    .setClickable(click)
                    .setSemantics(
                        ModifiersBuilders.Semantics.Builder().setContentDescription(getString(description)).build(),
                    )
                    .build(),
            )
            .addContent(
                LayoutElementBuilders.Image.Builder().setResourceId(if (quiet) PAUSE_DISC else DISC).setWidth(dp(88f)).setHeight(dp(88f)).build(),
            )
            .addContent(icon(icon, 40f, if (quiet && look.modern) look.colors.ink else look.colors.onPrimary))
            .build()

    /**
     * A small side button as in the app: the dark disc with its rim and shadow and the icon on top; for confirming a discard in a
     * quiet red, and in "Modern" the one that saves in the primary color. The picture is 44 dp for a 36 dp disc (room for the shadow), so the gaps beside it are 4 dp narrower each.
     */
    private fun side(
        icon: String, description: Int, clickId: String, discard: Boolean = false, save: Boolean = false,
    ): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Box.Builder()
            .setWidth(dp(44f))
            .setHeight(dp(44f))
            .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .setModifiers(
                ModifiersBuilders.Modifiers.Builder()
                    .setClickable(loadClickable(clickId))
                    .setSemantics(
                        ModifiersBuilders.Semantics.Builder().setContentDescription(getString(description)).build(),
                    )
                    .build(),
            )
            .addContent(
                LayoutElementBuilders.Image.Builder()
                    .setResourceId(if (discard) SIDE_DISC_DISCARD else if (save) SAVE_DISC else SIDE_DISC)
                    .setWidth(dp(44f))
                    .setHeight(dp(44f))
                    .build(),
            )
            .addContent(icon(icon, if (icon == ICON_BIN) 20f else 22f, sideColor(discard, save)))
            .build()

    private fun sideColor(discard: Boolean, save: Boolean): Int = look.run {
        if (discard) colors.danger else if (!modern) colors.primaryText else if (save) colors.onPrimary else colors.ink
    }

    private fun icon(id: String, size: Float, color: Int) = LayoutElementBuilders.Image.Builder()
        .setResourceId(id)
        .setWidth(dp(size))
        .setHeight(dp(size))
        .setColorFilter(LayoutElementBuilders.ColorFilter.Builder().setTint(argb(color)).build())
        .build()

    private fun loadClickable(clickId: String) = ModifiersBuilders.Clickable.Builder()
        .setId(clickId)
        .setOnClick(ActionBuilders.LoadAction.Builder().build())
        .build()

    /** Idle tile: starting needs a visible activity, so the tap launches the invisible one. */
    private fun clickable(@Suppress("UNUSED_PARAMETER") state: RecordingState): ModifiersBuilders.Clickable {
        val activity = ActionBuilders.AndroidActivity.Builder()
            .setPackageName(packageName)
            .setClassName(TileStartActivity::class.java.name)
            .build()
        return ModifiersBuilders.Clickable.Builder()
            .setId("record")
            .setOnClick(ActionBuilders.LaunchAction.Builder().setAndroidActivity(activity).build())
            .build()
    }

    private fun spacer(height: Float) = LayoutElementBuilders.Spacer.Builder().setHeight(dp(height)).build()

    private fun id(action: String, state: RecordingState) = "$action:${state.startedAt}:${state.paused}"

    private fun formatElapsed(ms: Long): String {
        val s = ms / 1000
        return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s % 3600 / 60, s % 60) else "%02d:%02d".format(s / 60, s % 60)
    }

    internal companion object {
        private const val RESOURCES_VERSION = "8"
        const val BACKGROUND = "background"
        private const val TEXT_READY = "ready"
        private const val TEXT_FAILED = "failed"
        const val DISC = "disc"
        private const val ICON_MIC = "mic"
        private const val ICON_PAUSE = "pause"
        private const val ICON_PLAY = "play"
        private const val ICON_CLOSE = "close"
        private const val ICON_CHECK = "check"
        private const val ICON_BIN = "bin"
        const val SIDE_DISC = "side"
        const val SIDE_DISC_DISCARD = "side-discard"
        const val PAUSE_DISC = "pause-disc"
        const val SAVE_DISC = "save-disc"

        /** Start time of the recording whose discarding waits for the answer; 0 when nothing is asked. */
        private var confirmDiscardOf = 0L
    }
}
