package app.jotter.ui

import androidx.compose.foundation.ScrollState
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.input.TextFieldState
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.clipRect
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextLayoutResult
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.dp
import app.jotter.core.UnclearPassage
import app.jotter.core.UnclearPassages

/** The text of the field and what the rest of the app last knew of it, so that an edit and a new text from outside are told apart. */
private class TranscriptText(text: String, val scroll: ScrollState) {
    val field = TextFieldState(text, TextRange.Zero)
    var known = text
    var layout: (() -> TextLayoutResult?)? by mutableStateOf(null)
    val passages by derivedStateOf { field.text.toString().let { it to UnclearPassages.find(it) } }
    var pressed by mutableStateOf<UnclearPassage?>(null)

    /** Where a passage is drawn, line by line, in the text (not scrolled). Empty while the text is not laid out. */
    fun areas(passage: UnclearPassage): List<Rect> = areas(passage.start, passage.end)

    fun areas(from: Int, to: Int): List<Rect> {
        val laidOut = laidOut() ?: return emptyList()
        val text = laidOut.layoutInput.text.text
        if (from < 0 || to > text.length || from >= to) return emptyList()
        return (laidOut.getLineForOffset(from)..laidOut.getLineForOffset(to - 1)).mapNotNull { line ->
            val start = maxOf(from, laidOut.getLineStart(line))
            var end = minOf(to, laidOut.getLineEnd(line))
            while (end > start && text[end - 1].isWhitespace()) end--   // the space a line wraps at
            if (end <= start) return@mapNotNull null
            val left = laidOut.getBoundingBox(start).left
            val right = laidOut.getBoundingBox(end - 1).right
            if (right <= left) null else Rect(left, laidOut.getLineTop(line), right, laidOut.getLineBottom(line))
        }
    }

    fun baseline(area: Rect): Float = laidOut()?.let { it.getLineBaseline(it.getLineForVerticalPosition(area.center.y)) } ?: area.bottom

    /** The passage at a point of the field. */
    fun at(point: Offset): UnclearPassage? {
        val inText = point.copy(y = point.y + scroll.value)
        return passages.second.firstOrNull { p -> areas(p).any { it.contains(inText) } }
    }

    /** The layout, unless it still belongs to the text before the last change. */
    private fun laidOut() = layout?.invoke()?.takeIf { it.layoutInput.text.text == passages.first }

    /** Keeps the correction (or the heard word) and removes the mark: an edit like any other. */
    fun accept(passage: UnclearPassage) {
        if (passage !in passages.second) return
        field.edit {
            replace(passage.start, passage.end, passage.keep)
            selection = TextRange(passage.start + passage.keep.length)
        }
    }
}

/**
 * The transcript, edited in place. Corrections and unclear words are underlined with dots; a tap on one keeps the
 * correction and removes the mark, without opening the keyboard. Everywhere else it is a normal text field.
 */
@Composable
fun TranscriptField(
    text: String, onEdit: (String) -> Unit,
    /** Another value for every note that is opened; the same one while the note only gets another name. */
    note: Int,
    scroll: ScrollState, style: TextStyle, label: String, modifier: Modifier = Modifier,
    /** The passage that is heard right now: marked, and scrolled into view when it changes. */
    follow: IntRange? = null,
) {
    val transcript = remember(note) { TranscriptText(text, scroll) }
    val edited by rememberUpdatedState(onEdit)
    // Another text from outside (read from the file, a new version from Drive, discarded edits).
    SideEffect {
        if (text != transcript.known) {
            transcript.known = text
            if (transcript.field.text.toString() != text) transcript.field.edit { replace(0, length, text); selection = TextRange.Zero }
        }
    }
    LaunchedEffect(transcript) {
        snapshotFlow { transcript.field.text.toString() }.collect {
            if (it != transcript.known) { transcript.known = it; edited(it) }
        }
    }
    val accent = Secondary
    LaunchedEffect(transcript, follow) {
        val areas = follow?.let { transcript.areas(it.first, it.last + 1) }.orEmpty()
        val first = areas.firstOrNull() ?: return@LaunchedEffect
        val view = transcript.scroll.viewportSize
        if (first.top < transcript.scroll.value || areas.last().bottom > transcript.scroll.value + view) {
            transcript.scroll.animateScrollTo((first.top - view / 4).toInt().coerceAtLeast(0))
        }
    }
    val heard by rememberUpdatedState(follow)
    BasicTextField(
        state = transcript.field,
        modifier = modifier
            .semantics { contentDescription = label }
            .pointerInput(transcript) {
                awaitEachGesture {
                    // Seen before the field sees it: a short tap on a passage is taken, everything else (scrolling, holding to select) is left alone.
                    val down = awaitFirstDown(requireUnconsumed = false, pass = PointerEventPass.Initial)
                    val passage = transcript.at(down.position) ?: return@awaitEachGesture
                    transcript.pressed = passage
                    try {
                        val up = withTimeoutOrNull(viewConfiguration.longPressTimeoutMillis) {
                            while (true) {
                                val event = awaitPointerEvent(PointerEventPass.Initial)
                                val change = event.changes.firstOrNull { it.id == down.id }
                                if (event.changes.size > 1 || change == null || (change.position - down.position).getDistance() > viewConfiguration.touchSlop) return@withTimeoutOrNull null
                                if (!change.pressed) return@withTimeoutOrNull change
                            }
                            @Suppress("UNREACHABLE_CODE") null
                        }
                        if (up != null) { up.consume(); transcript.accept(passage) }
                    } finally { transcript.pressed = null }
                }
            }
            .drawBehind {
                heard?.let { range ->
                    clipRect {
                        for (area in transcript.areas(range.first, range.last + 1)) {
                            drawRoundRect(accent.copy(alpha = 0.28f), Offset(area.left - 2.dp.toPx(), area.top - transcript.scroll.value), Size(area.width + 4.dp.toPx(), area.height), CornerRadius(4.dp.toPx()))
                        }
                    }
                }
                if (transcript.passages.second.isEmpty()) return@drawBehind
                val dot = 2.dp.toPx()
                val dots = PathEffect.dashPathEffect(floatArrayOf(0.01f, 2 * dot))
                clipRect {
                    for (passage in transcript.passages.second) for (area in transcript.areas(passage)) {
                        val top = area.top - transcript.scroll.value
                        if (top > size.height || top + area.height < 0) continue
                        if (passage == transcript.pressed) {
                            drawRoundRect(accent.copy(alpha = 0.18f), Offset(area.left - 3.dp.toPx(), top), Size(area.width + 6.dp.toPx(), area.height), CornerRadius(4.dp.toPx()))
                        }
                        val y = transcript.baseline(area) - transcript.scroll.value + 5.dp.toPx()
                        drawLine(accent, Offset(area.left + dot / 2, y), Offset(area.right - dot / 2, y), dot, StrokeCap.Round, dots)
                    }
                }
            },
        textStyle = style,
        cursorBrush = SolidColor(Primary),
        onTextLayout = { transcript.layout = it },
        scrollState = transcript.scroll,
        decorator = { field ->
            Box {
                if (transcript.field.text.isEmpty()) Text(label, style = style, color = MaterialTheme.colorScheme.onSurfaceVariant)
                field()
            }
        },
    )
}
