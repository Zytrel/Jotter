package app.jotter.wear

import androidx.wear.protolayout.ActionBuilders
import androidx.wear.protolayout.ColorBuilders.argb
import androidx.wear.protolayout.DimensionBuilders.dp
import androidx.wear.protolayout.DimensionBuilders.expand
import androidx.wear.protolayout.LayoutElementBuilders
import androidx.wear.protolayout.ModifiersBuilders
import androidx.wear.protolayout.ResourceBuilders
import androidx.wear.protolayout.TimelineBuilders
import androidx.wear.tiles.RequestBuilders
import androidx.wear.tiles.TileBuilders
import androidx.wear.tiles.TileService
import com.google.common.util.concurrent.Futures
import com.google.common.util.concurrent.ListenableFuture

/**
 * Mirrors the app: idle shows the gold mic and "Ready to start" (one tap starts, through [MainActivity], because
 * only a visible app may open the microphone); while recording it shows discard, pause/resume and save around the
 * elapsed time, all handled on the tile itself.
 */
class RecordTileService : TileService() {
    override fun onTileRequest(request: RequestBuilders.TileRequest): ListenableFuture<TileBuilders.Tile> {
        // Ids carry the start time and pause state, so a repeated request cannot act on a later recording or
        // toggle the pause twice.
        val before = Recording.state.value
        when (request.currentState.lastClickableId) {
            id("discard", before) -> Recording.discard(this)
            id("save", before) -> Recording.stop(this)
            id("pause", before) -> Recording.togglePause(this)
        }
        val state = Recording.state.value

        val tile = TileBuilders.Tile.Builder()
            .setResourcesVersion(resourcesVersion())
            .setTileTimeline(TimelineBuilders.Timeline.fromLayoutElement(layout(state)))
        // Keeps the timer moving while recording.
        if (state.recording && !state.paused) tile.setFreshnessIntervalMillis(1000)
        return Futures.immediateFuture(tile.build())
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
            ICON_CLOSE to R.drawable.ic_close,
            ICON_CHECK to R.drawable.ic_check,
            TEXT_READY to R.drawable.tile_ready,
            TEXT_FAILED to R.drawable.tile_failed,
        ) + GLYPHS.values.associate { (id, drawable) -> id to drawable }
        ids.forEach { (id, drawable) -> resources.addIdToImageMapping(id, image(drawable)) }
        return Futures.immediateFuture(resources.build())
    }

    /** The text images differ by language, so a language change has to fetch them again. */
    private fun resourcesVersion() = "$RESOURCES_VERSION-${resources.configuration.locales[0].language}"

    private fun image(resId: Int) = ResourceBuilders.ImageResource.Builder()
        .setAndroidResourceByResId(
            ResourceBuilders.AndroidImageResourceByResId.Builder().setResourceId(resId).build(),
        )
        .build()

    private fun layout(state: RecordingState): LayoutElementBuilders.LayoutElement {
        val column = LayoutElementBuilders.Column.Builder()
            .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
        if (state.recording) {
            column
                .addContent(controls(state))
                .addContent(spacer(8f))
                .addContent(time(formatElapsed(Recording.elapsedMs())))
        } else {
            column
                .addContent(disc(ICON_MIC, R.string.record, clickable(state)))
                .addContent(spacer(10f))
                .addContent(
                    if (state.failed) label(TEXT_FAILED, R.drawable.tile_failed, R.string.recording_failed)
                    else label(TEXT_READY, R.drawable.tile_ready, R.string.ready_to_start),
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

    /** A text image at its own size, read out as [description]. */
    private fun label(id: String, drawable: Int, description: Int): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Box.Builder()
            .setModifiers(described(getString(description)))
            .addContent(sized(id, drawable))
            .build()

    /** The elapsed time, one image per character. */
    private fun time(value: String): LayoutElementBuilders.LayoutElement {
        val row = LayoutElementBuilders.Row.Builder().setModifiers(described(value))
        value.forEach { c -> GLYPHS[c]?.let { (id, drawable) -> row.addContent(sized(id, drawable)) } }
        return row.build()
    }

    private fun sized(id: String, drawable: Int): LayoutElementBuilders.LayoutElement {
        val picture = checkNotNull(getDrawable(drawable))
        val density = resources.displayMetrics.density
        return LayoutElementBuilders.Image.Builder()
            .setResourceId(id)
            .setWidth(dp(picture.intrinsicWidth / density))
            .setHeight(dp(picture.intrinsicHeight / density))
            .build()
    }

    private fun described(text: String) = ModifiersBuilders.Modifiers.Builder()
        .setSemantics(ModifiersBuilders.Semantics.Builder().setContentDescription(text).build())
        .build()

    private fun controls(state: RecordingState): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Row.Builder()
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .addContent(side(ICON_CLOSE, R.string.discard, id("discard", state)))
            .addContent(LayoutElementBuilders.Spacer.Builder().setWidth(dp(6f)).build())
            .addContent(
                disc(
                    if (state.paused) ICON_PLAY else ICON_PAUSE,
                    if (state.paused) R.string.resume else R.string.pause,
                    loadClickable(id("pause", state)),
                ),
            )
            .addContent(LayoutElementBuilders.Spacer.Builder().setWidth(dp(6f)).build())
            .addContent(side(ICON_CHECK, R.string.save, id("save", state)))
            .build()

    /** The big gold button as in the app: the disc with its ring and shadow, 88 dp in all, and the icon on top. */
    private fun disc(icon: String, description: Int, click: ModifiersBuilders.Clickable): LayoutElementBuilders.LayoutElement =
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
                LayoutElementBuilders.Image.Builder().setResourceId(DISC).setWidth(dp(88f)).setHeight(dp(88f)).build(),
            )
            .addContent(icon(icon, 40f, GRAPHITE))
            .build()

    private fun side(icon: String, description: Int, clickId: String): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Box.Builder()
            .setWidth(dp(36f))
            .setHeight(dp(36f))
            .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .setModifiers(
                modifiers(36f, SIDE)
                    .setClickable(loadClickable(clickId))
                    .setSemantics(
                        ModifiersBuilders.Semantics.Builder().setContentDescription(getString(description)).build(),
                    )
                    .build(),
            )
            .addContent(icon(icon, 22f, INK))
            .build()

    private fun icon(id: String, size: Float, color: Int) = LayoutElementBuilders.Image.Builder()
        .setResourceId(id)
        .setWidth(dp(size))
        .setHeight(dp(size))
        .setColorFilter(LayoutElementBuilders.ColorFilter.Builder().setTint(argb(color)).build())
        .build()

    private fun modifiers(size: Float, color: Int) = ModifiersBuilders.Modifiers.Builder()
        .setBackground(
            ModifiersBuilders.Background.Builder()
                .setColor(argb(color))
                .setCorner(ModifiersBuilders.Corner.Builder().setRadius(dp(size / 2)).build())
                .build(),
        )

    private fun loadClickable(clickId: String) = ModifiersBuilders.Clickable.Builder()
        .setId(clickId)
        .setOnClick(ActionBuilders.LoadAction.Builder().build())
        .build()

    /** Idle tile: starting needs the visible app, so the tap launches it with the record flag. */
    private fun clickable(@Suppress("UNUSED_PARAMETER") state: RecordingState): ModifiersBuilders.Clickable {
        val activity = ActionBuilders.AndroidActivity.Builder()
            .setPackageName(packageName)
            .setClassName(MainActivity::class.java.name)
            .addKeyToExtraMapping(MainActivity.EXTRA_RECORD, ActionBuilders.booleanExtra(true))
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

    private companion object {
        const val RESOURCES_VERSION = "4"
        const val BACKGROUND = "background"
        const val TEXT_READY = "ready"
        const val TEXT_FAILED = "failed"
        const val DISC = "disc"
        const val ICON_MIC = "mic"
        const val ICON_PAUSE = "pause"
        const val ICON_PLAY = "play"
        const val ICON_CLOSE = "close"
        const val ICON_CHECK = "check"
        /** Character of the elapsed time to resource id and drawable. */
        val GLYPHS: Map<Char, Pair<String, Int>> = listOf(
            R.drawable.tile_digit_0,
            R.drawable.tile_digit_1,
            R.drawable.tile_digit_2,
            R.drawable.tile_digit_3,
            R.drawable.tile_digit_4,
            R.drawable.tile_digit_5,
            R.drawable.tile_digit_6,
            R.drawable.tile_digit_7,
            R.drawable.tile_digit_8,
            R.drawable.tile_digit_9,
        ).withIndex().associate { (i, drawable) -> '0' + i to ("digit$i" to drawable) } + (':' to ("colon" to R.drawable.tile_colon))
        // Jotter's graphite and gold, as in the app.
        const val GRAPHITE = 0xFF1B1D20.toInt()
        const val SIDE = 0xFF2B2E32.toInt()
        const val INK = 0xFFECEAE4.toInt()
    }
}
