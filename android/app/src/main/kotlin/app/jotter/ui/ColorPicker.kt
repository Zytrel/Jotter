package app.jotter.ui

import android.graphics.Color as AndroidColor
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.unit.dp
import app.jotter.R
import app.jotter.core.WidgetColors

/** A color as hue (0..360), saturation and brightness (0..1): what the picker's field and bar set. */
private data class Hsv(val hue: Float, val saturation: Float, val value: Float) {
    fun color(): Int = AndroidColor.HSVToColor(floatArrayOf(hue, saturation, value))

    companion object {
        fun of(color: Int): Hsv {
            val parts = FloatArray(3)
            AndroidColor.colorToHSV(color, parts)
            return Hsv(parts[0], parts[1], parts[2])
        }
    }
}

/**
 * What the picker shows. Hue, saturation and brightness are kept beside the color: a gray or a black alone would forget
 * its hue, and the knob would jump while it is dragged through them.
 */
private class PickerState(color: Int) {
    var hsv by mutableStateOf(Hsv.of(color))

    /** The color [hsv] stands for, as it was last handed out or taken in. */
    var shown = color

    fun show(color: Int) {
        shown = color
        hsv = Hsv.of(color)
    }
}

/**
 * Picks a color: a field for saturation and brightness, a bar for the hue, the color's code to type, and a few colors
 * to start from ([presets]). All colors are opaque Android color ints.
 */
@Composable
fun ColorPicker(color: Int, presets: List<Int>, onChange: (Int) -> Unit) {
    val current = WidgetColors.opaque(color)
    val state = remember { PickerState(current) }
    // Set from outside, as when the picker opens on another color: field and bar follow.
    if (current != state.shown) state.show(current)
    val hsv = state.hsv
    val focus = LocalFocusManager.current
    val changed by rememberUpdatedState(onChange)
    val colors = MaterialTheme.colorScheme

    fun pick(hue: Float, saturation: Float, value: Float) {
        state.hsv = Hsv(hue.coerceIn(0f, 359.99f), saturation.coerceIn(0f, 1f), value.coerceIn(0f, 1f))
        state.shown = state.hsv.color()
        changed(state.shown)
    }

    fun take(picked: Int) {
        state.show(picked)
        changed(picked)
    }

    Column(
        Modifier
            .fillMaxWidth()
            .background(colors.surface, RoundedCornerShape(16.dp))
            .border(1.dp, colors.outlineVariant, RoundedCornerShape(16.dp))
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        // Saturation from left to right, brightness from bottom to top.
        val fieldLabel = stringResource(R.string.color_field)
        Canvas(
            Modifier
                .fillMaxWidth()
                .height(128.dp)
                .semantics { contentDescription = fieldLabel }
                .pointerInput(Unit) {
                    detectTapGestures { at ->
                        focus.clearFocus()
                        pick(state.hsv.hue, at.x / size.width, 1f - at.y / size.height)
                    }
                }
                .pointerInput(Unit) {
                    detectDragGestures(onDragStart = { focus.clearFocus() }) { change, _ ->
                        change.consume()
                        pick(state.hsv.hue, change.position.x / size.width, 1f - change.position.y / size.height)
                    }
                },
        ) {
            val corner = CornerRadius(10.dp.toPx())
            drawRoundRect(Brush.horizontalGradient(listOf(Color.White, Color.hsv(hsv.hue, 1f, 1f))), cornerRadius = corner)
            drawRoundRect(Brush.verticalGradient(listOf(Color.Transparent, Color.Black)), cornerRadius = corner)
            knob(Offset(hsv.saturation * size.width, (1f - hsv.value) * size.height), Color(hsv.color()))
        }

        val hueLabel = stringResource(R.string.color_hue)
        Canvas(
            Modifier
                .fillMaxWidth()
                .height(28.dp)
                .semantics { contentDescription = hueLabel }
                .pointerInput(Unit) {
                    detectTapGestures { at ->
                        focus.clearFocus()
                        pick(at.x / size.width * 360f, state.hsv.saturation, state.hsv.value)
                    }
                }
                .pointerInput(Unit) {
                    detectDragGestures(onDragStart = { focus.clearFocus() }) { change, _ ->
                        change.consume()
                        pick(change.position.x / size.width * 360f, state.hsv.saturation, state.hsv.value)
                    }
                },
        ) {
            val bar = 16.dp.toPx()
            drawRoundRect(
                Brush.horizontalGradient(Rainbow),
                topLeft = Offset(0f, (size.height - bar) / 2),
                size = Size(size.width, bar),
                cornerRadius = CornerRadius(bar / 2),
            )
            knob(Offset(hsv.hue / 360f * size.width, size.height / 2), Color.hsv(hsv.hue, 1f, 1f))
        }

        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(28.dp).clip(CircleShape).background(Color(current)).border(1.5.dp, colors.outline, CircleShape))

            // The code follows the color, except while it is typed: half a code is no color yet.
            var text by remember { mutableStateOf(WidgetColors.hex(current)) }
            var typing by remember { mutableStateOf(false) }
            if (!typing && text != WidgetColors.hex(current)) text = WidgetColors.hex(current)
            val codeLabel = stringResource(R.string.color_code)
            BasicTextField(
                value = text,
                onValueChange = { typed ->
                    text = typed.filter { it == '#' || it.isLetterOrDigit() }.take(7).uppercase()
                    WidgetColors.parse(text)?.let { take(it) }
                },
                modifier = Modifier
                    .padding(start = 8.dp)
                    .width(88.dp)
                    .onFocusChanged { typing = it.isFocused }
                    .background(colors.surfaceVariant, RoundedCornerShape(10.dp))
                    .border(1.dp, colors.outlineVariant, RoundedCornerShape(10.dp))
                    .padding(horizontal = 10.dp, vertical = 8.dp)
                    .semantics { contentDescription = codeLabel },
                singleLine = true,
                textStyle = MaterialTheme.typography.bodyMedium.copy(color = colors.onSurface, fontFamily = FontFamily.Monospace),
                cursorBrush = SolidColor(colors.primary),
                keyboardOptions = KeyboardOptions(capitalization = KeyboardCapitalization.Characters, imeAction = ImeAction.Done),
                keyboardActions = KeyboardActions(onDone = { focus.clearFocus() }),
            )

            // The colors to start from share the room that is left; on a narrow phone they get smaller.
            Row(
                Modifier.weight(1f).padding(start = 10.dp),
                horizontalArrangement = Arrangement.spacedBy(6.dp, Alignment.End),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                presets.forEach { preset ->
                    val name = WidgetColors.hex(preset)
                    Box(
                        Modifier
                            .weight(1f, fill = false)
                            .widthIn(max = 28.dp)
                            .aspectRatio(1f)
                            .clip(CircleShape)
                            .background(Color(preset))
                            .border(1.5.dp, colors.outline, CircleShape)
                            .clickable {
                                focus.clearFocus()
                                take(WidgetColors.opaque(preset))
                            }
                            .semantics { contentDescription = name },
                    )
                }
            }
        }
    }
}

/** Colors to start from in the picker, in this order: cream, gold, white, night blue, wine red, fir green. */
val QuickColors = listOf(
    0xFFF1E6CF.toInt(), 0xFFD9A441.toInt(), 0xFFFFFFFF.toInt(), 0xFF1C2A44.toInt(), 0xFF4E1C28.toInt(), 0xFF1F3A2E.toInt(),
)

/** The round handle on the field and on the bar, filled with the color it stands on. */
private fun DrawScope.knob(center: Offset, fill: Color) {
    drawCircle(Color.Black.copy(alpha = 0.45f), 10.5.dp.toPx(), center)
    drawCircle(Color.White, 9.5.dp.toPx(), center)
    drawCircle(fill, 7.dp.toPx(), center)
}

private val Rainbow = listOf(Color.Red, Color.Yellow, Color.Green, Color.Cyan, Color.Blue, Color.Magenta, Color.Red)
