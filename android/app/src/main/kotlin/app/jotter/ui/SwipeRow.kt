package app.jotter.ui

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Star
import androidx.compose.material.icons.outlined.StarOutline
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.painter.Painter
import androidx.compose.ui.graphics.vector.rememberVectorPainter
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.layout
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.unit.dp
import app.jotter.core.RowSwipe
import kotlin.math.roundToInt
import kotlinx.coroutines.launch

/** Where a row of the list is with a swipe to the left. */
enum class RowLeaving {
    /** In its place. */
    No,
    /** Swiped aside while the question before deleting is open: it comes back when that is cancelled. */
    Asking,
    /** Being deleted: the rows below move up. It comes back when it could not be deleted. */
    Going,
}

/**
 * A row that follows the finger sideways: to the left [onDelete], to the right [onStar] (see [RowSwipe]). It always glides back
 * unless the caller answers a swipe to the left with [leaving]. A gesture that the system takes over (back, from the edge of the
 * screen) does nothing.
 */
@Composable
fun SwipeRow(
    starred: Boolean,
    leaving: RowLeaving,
    onDelete: () -> Unit,
    onStar: () -> Unit,
    modifier: Modifier = Modifier,
    content: @Composable () -> Unit,
) {
    // Where the row stands, as a share of its width: independent of its size, which changes when the phone is turned.
    val position = remember { Animatable(if (leaving == RowLeaving.No) 0f else -1f) }
    val scope = rememberCoroutineScope()
    val haptics = LocalHapticFeedback.current
    val away = leaving != RowLeaving.No
    // What letting go would do now; kept while the row glides back, so its color does not change on the way.
    var armed by remember { mutableStateOf<RowSwipe.Action?>(null) }
    // The star as it was when the swipe began: the icon does not change while the row glides back.
    var removesStar by remember { mutableStateOf(starred) }
    val isStarred by rememberUpdatedState(starred)
    val delete by rememberUpdatedState(onDelete)
    val star by rememberUpdatedState(onStar)

    LaunchedEffect(away) { position.animateTo(if (away) -1f else 0f, tween(GLIDE_MS)) }
    val height by animateFloatAsState(if (leaving == RowLeaving.Going) 0f else 1f, tween(GLIDE_MS), label = "height")

    val toDelete = away || (armed == RowSwipe.Action.Delete && !starred)
    val toStar = armed == RowSwipe.Action.Star
    val bin = rememberVectorPainter(Icons.Filled.Delete)
    val starFull = rememberVectorPainter(Icons.Filled.Star)
    val starEmpty = rememberVectorPainter(Icons.Outlined.StarOutline)
    val quiet = MaterialTheme.colorScheme.surfaceContainerHighest
    val quietIcon = MaterialTheme.colorScheme.onSurfaceVariant
    val deleteColor by animateColorAsState(if (toDelete) MaterialTheme.colorScheme.error else quiet, label = "delete")
    val deleteIcon by animateColorAsState(if (toDelete) MaterialTheme.colorScheme.onError else quietIcon, label = "delete icon")
    val starColor by animateColorAsState(if (toStar) Gold else quiet, label = "star")
    val starIcon by animateColorAsState(if (toStar) MaterialTheme.colorScheme.onPrimary else quietIcon, label = "star icon")

    Box(
        modifier
            // Outside of the height below: a row that is gone (waiting for "Undo") leaves nothing of its red behind.
            .clipToBounds()
            .layout { measurable, constraints ->
                val row = measurable.measure(constraints)
                layout(row.width, (row.height * height).roundToInt()) { row.place(0, 0) }
            }
            .drawBehind {
                // Only the gap beside the row is painted: the row has no background of its own that would cover it.
                val gap = position.value * size.width
                val alpha = RowSwipe.iconAlpha(gap, ICON_ROOM.toPx())
                if (gap < 0f) {
                    drawRect(deleteColor, Offset(size.width + gap, 0f), Size(-gap, size.height))
                    icon(bin, size.width - ICON_EDGE.toPx() - ICON.toPx(), alpha, deleteIcon)
                }
                if (gap > 0f) {
                    drawRect(starColor, Offset.Zero, Size(gap, size.height))
                    icon(if (removesStar) starEmpty else starFull, ICON_EDGE.toPx(), alpha, starIcon)
                }
            }
            .pointerInput(away) {
                if (away) return@pointerInput
                var dragged = 0f
                detectHorizontalDragGestures(
                    onDragStart = {
                        dragged = position.value   // caught while it still glides back
                        armed = null
                        removesStar = isStarred
                    },
                    onHorizontalDrag = { change, amount ->
                        change.consume()
                        dragged += amount / size.width
                        val now = RowSwipe.action(dragged)
                        if (now != armed) {
                            armed = now
                            if (now != null) haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                        }
                        val to = RowSwipe.position(dragged, isStarred)
                        scope.launch { position.snapTo(to) }
                    },
                    onDragEnd = {
                        scope.launch { position.animateTo(0f, tween(GLIDE_MS)) }
                        when (RowSwipe.action(dragged)) {
                            RowSwipe.Action.Delete -> delete()
                            RowSwipe.Action.Star -> star()
                            null -> { }
                        }
                    },
                    onDragCancel = {
                        armed = null
                        scope.launch { position.animateTo(0f, tween(GLIDE_MS)) }
                    },
                )
            },
    ) {
        Box(Modifier.graphicsLayer { translationX = position.value * size.width }) { content() }
    }
}

/** [painter] at [left], in the middle of the row's height. */
private fun DrawScope.icon(painter: Painter, left: Float, alpha: Float, color: Color) {
    if (alpha <= 0f) return
    val side = ICON.toPx()
    translate(left, (size.height - side) / 2) { with(painter) { draw(Size(side, side), alpha, ColorFilter.tint(color)) } }
}

private val ICON = 24.dp
/** From the icon to the edge of the row. */
private val ICON_EDGE = 20.dp
/** The gap from which on the icon does not touch the row's text. */
private val ICON_ROOM = 48.dp
private const val GLIDE_MS = 220
