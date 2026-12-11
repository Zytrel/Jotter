package app.jotter.wear

import android.text.format.DateFormat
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
import java.util.Date

/**
 * One tap starts a recording (through [MainActivity], because only a visible app may open the microphone);
 * while recording the tile shows it and the same button stops, without leaving the tile.
 */
class RecordTileService : TileService() {
    override fun onTileRequest(request: RequestBuilders.TileRequest): ListenableFuture<TileBuilders.Tile> {
        // The id carries the start time, so a repeated request cannot stop a later recording.
        val clicked = request.currentState.lastClickableId
        if (clicked == stopId(Recording.state.value.startedAt)) Recording.stop(this)

        val tile = TileBuilders.Tile.Builder()
            .setResourcesVersion(RESOURCES_VERSION)
            .setTileTimeline(TimelineBuilders.Timeline.fromLayoutElement(layout(Recording.state.value)))
            .build()
        return Futures.immediateFuture(tile)
    }

    override fun onTileResourcesRequest(
        request: RequestBuilders.ResourcesRequest,
    ): ListenableFuture<ResourceBuilders.Resources> =
        Futures.immediateFuture(
            ResourceBuilders.Resources.Builder()
                .setVersion(RESOURCES_VERSION)
                .addIdToImageMapping(ICON_MIC, image(R.drawable.ic_mic))
                .addIdToImageMapping(ICON_STOP, image(R.drawable.ic_stop))
                .build(),
        )

    private fun image(resId: Int) = ResourceBuilders.ImageResource.Builder()
        .setAndroidResourceByResId(
            ResourceBuilders.AndroidImageResourceByResId.Builder().setResourceId(resId).build(),
        )
        .build()

    private fun layout(state: RecordingState): LayoutElementBuilders.LayoutElement {
        val title = getString(
            when {
                state.recording -> R.string.recording_running
                state.failed -> R.string.recording_failed
                else -> R.string.app_name
            },
        )
        val hint = if (state.recording) {
            getString(R.string.since, DateFormat.getTimeFormat(this).format(Date(state.startedAt)))
        } else {
            getString(R.string.tap_to_record)
        }
        val column = LayoutElementBuilders.Column.Builder()
            .setHorizontalAlignment(LayoutElementBuilders.HORIZONTAL_ALIGN_CENTER)
            .addContent(text(title, 15f, if (state.recording) RED_LIGHT else WHITE))
            .addContent(spacer(8f))
            .addContent(button(state))
            .addContent(spacer(8f))
            .addContent(text(hint, 12f, GREY))
            .build()
        return LayoutElementBuilders.Box.Builder()
            .setWidth(expand())
            .setHeight(expand())
            .setVerticalAlignment(LayoutElementBuilders.VERTICAL_ALIGN_CENTER)
            .addContent(column)
            .build()
    }

    /** A red disc inside a translucent halo; the halo gets stronger while recording. */
    private fun button(state: RecordingState): LayoutElementBuilders.LayoutElement {
        val icon = LayoutElementBuilders.Image.Builder()
            .setResourceId(if (state.recording) ICON_STOP else ICON_MIC)
            .setWidth(dp(38f))
            .setHeight(dp(38f))
            .build()
        val disc = circle(72f, RED).addContent(icon).build()
        return circle(92f, if (state.recording) HALO_RECORDING else HALO_IDLE)
            .setModifiers(
                modifiers(92f, if (state.recording) HALO_RECORDING else HALO_IDLE)
                    .setClickable(clickable(state))
                    .setSemantics(
                        ModifiersBuilders.Semantics.Builder()
                            .setContentDescription(getString(if (state.recording) R.string.stop else R.string.record))
                            .build(),
                    )
                    .build(),
            )
            .addContent(disc)
            .build()
    }

    private fun circle(size: Float, color: Int) = LayoutElementBuilders.Box.Builder()
        .setWidth(dp(size))
        .setHeight(dp(size))
        .setModifiers(modifiers(size, color).build())

    private fun modifiers(size: Float, color: Int) = ModifiersBuilders.Modifiers.Builder()
        .setBackground(
            ModifiersBuilders.Background.Builder()
                .setColor(argb(color))
                .setCorner(ModifiersBuilders.Corner.Builder().setRadius(dp(size / 2)).build())
                .build(),
        )

    private fun clickable(state: RecordingState): ModifiersBuilders.Clickable {
        if (state.recording) {
            return ModifiersBuilders.Clickable.Builder()
                .setId(stopId(state.startedAt))
                .setOnClick(ActionBuilders.LoadAction.Builder().build())
                .build()
        }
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

    private fun stopId(startedAt: Long) = "stop:$startedAt"

    private companion object {
        const val RESOURCES_VERSION = "1"
        const val ICON_MIC = "mic"
        const val ICON_STOP = "stop"
        const val RED = 0xFFE53935.toInt()
        const val RED_LIGHT = 0xFFFF6F6C.toInt()
        const val HALO_IDLE = 0x33E53935
        const val HALO_RECORDING = 0x80E53935.toInt()
        const val WHITE = 0xFFFFFFFF.toInt()
        const val GREY = 0xFFB0B0B0.toInt()
    }
}
