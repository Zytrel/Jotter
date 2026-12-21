package app.jotter.wear

import androidx.wear.protolayout.ActionBuilders
import androidx.wear.protolayout.ColorBuilders.argb
import androidx.wear.protolayout.DimensionBuilders.dp
import androidx.wear.protolayout.DimensionBuilders.expand
import androidx.wear.protolayout.DimensionBuilders.sp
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
            .setResourcesVersion(RESOURCES_VERSION)
            .setTileTimeline(TimelineBuilders.Timeline.fromLayoutElement(layout(state)))
        // Keeps the timer moving while recording.
        if (state.recording && !state.paused) tile.setFreshnessIntervalMillis(1000)
        return Futures.immediateFuture(tile.build())
    }

    override fun onTileResourcesRequest(
        request: RequestBuilders.ResourcesRequest,
    ): ListenableFuture<ResourceBuilders.Resources> =
        Futures.immediateFuture(
            ResourceBuilders.Resources.Builder()
                .setVersion(RESOURCES_VERSION)
                .addIdToImageMapping(DISC, image(R.drawable.record_disc))
                .addIdToImageMapping(ICON_MIC, image(R.drawable.ic_mic))
                .addIdToImageMapping(ICON_PAUSE, image(R.drawable.ic_pause))
                .addIdToImageMapping(ICON_PLAY, image(R.drawable.ic_play))
                .addIdToImageMapping(ICON_CLOSE, image(R.drawable.ic_close))
                .addIdToImageMapping(ICON_CHECK, image(R.drawable.ic_check))
                .build(),
        )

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
                .addContent(text(formatElapsed(Recording.elapsedMs()), 16f, GOLD_TEXT))
        } else {
            column
                .addContent(disc(ICON_MIC, R.string.record, clickable(state)))
                .addContent(spacer(10f))
                .addContent(
                    text(getString(if (state.failed) R.string.recording_failed else R.string.ready_to_start), 14f, INK),
                )
        }
        return LayoutElementBuilders.Box.Builder()
            .setWidth(expand())
            .setHeight(expand())
            .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .addContent(column.build())
            .build()
    }

    private fun controls(state: RecordingState): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Row.Builder()
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .addContent(side(ICON_CLOSE, R.string.discard, id("discard", state)))
            .addContent(LayoutElementBuilders.Spacer.Builder().setWidth(dp(8f)).build())
            .addContent(
                disc(
                    if (state.paused) ICON_PLAY else ICON_PAUSE,
                    if (state.paused) R.string.resume else R.string.pause,
                    loadClickable(id("pause", state)),
                ),
            )
            .addContent(LayoutElementBuilders.Spacer.Builder().setWidth(dp(8f)).build())
            .addContent(side(ICON_CHECK, R.string.save, id("save", state)))
            .build()

    /** The big gold button as in the app: gradient disc, hairline ring around it, 84 dp in all. */
    private fun disc(icon: String, description: Int, click: ModifiersBuilders.Clickable): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Box.Builder()
            .setWidth(dp(84f))
            .setHeight(dp(84f))
            .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .setModifiers(
                ModifiersBuilders.Modifiers.Builder()
                    .setBorder(
                        ModifiersBuilders.Border.Builder().setWidth(dp(1f)).setColor(argb(GOLD_RING)).build(),
                    )
                    .setBackground(
                        ModifiersBuilders.Background.Builder()
                            .setCorner(ModifiersBuilders.Corner.Builder().setRadius(dp(42f)).build())
                            .build(),
                    )
                    .setClickable(click)
                    .setSemantics(
                        ModifiersBuilders.Semantics.Builder().setContentDescription(getString(description)).build(),
                    )
                    .build(),
            )
            .addContent(
                LayoutElementBuilders.Box.Builder()
                    .setWidth(dp(76f))
                    .setHeight(dp(76f))
                    .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
                    .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
                    .addContent(
                        LayoutElementBuilders.Image.Builder().setResourceId(DISC).setWidth(dp(76f)).setHeight(dp(76f)).build(),
                    )
                    .build(),
            )
            .addContent(icon(icon, 40f, GRAPHITE))
            .build()

    private fun side(icon: String, description: Int, clickId: String): LayoutElementBuilders.LayoutElement =
        LayoutElementBuilders.Box.Builder()
            .setWidth(dp(40f))
            .setHeight(dp(40f))
            .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .setModifiers(
                modifiers(40f, SIDE)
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

    private fun text(value: String, size: Float, color: Int) = LayoutElementBuilders.Text.Builder()
        .setText(value)
        .setMaxLines(1)
        .setFontStyle(LayoutElementBuilders.FontStyle.Builder().setSize(sp(size)).setColor(argb(color)).build())
        .build()

    private fun spacer(height: Float) = LayoutElementBuilders.Spacer.Builder().setHeight(dp(height)).build()

    private fun id(action: String, state: RecordingState) = "$action:${state.startedAt}:${state.paused}"

    private fun formatElapsed(ms: Long): String {
        val s = ms / 1000
        return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s % 3600 / 60, s % 60) else "%02d:%02d".format(s / 60, s % 60)
    }

    private companion object {
        const val RESOURCES_VERSION = "3"
        const val DISC = "disc"
        const val ICON_MIC = "mic"
        const val ICON_PAUSE = "pause"
        const val ICON_PLAY = "play"
        const val ICON_CLOSE = "close"
        const val ICON_CHECK = "check"
        // Jotter's graphite and gold, as in the app.
        const val GOLD_RING = 0x59E0B050.toInt()
        const val GOLD_TEXT = 0xFFE6BC66.toInt()
        const val GRAPHITE = 0xFF1B1D20.toInt()
        const val SIDE = 0xFF2B2E32.toInt()
        const val INK = 0xFFECEAE4.toInt()
    }
}
