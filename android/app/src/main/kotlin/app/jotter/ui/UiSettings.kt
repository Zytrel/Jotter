package app.jotter.ui

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.Star
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import app.jotter.MainViewModel
import app.jotter.R
import app.jotter.UiState
import app.jotter.core.AppColors
import app.jotter.core.AppLook
import app.jotter.core.AppTheme
import app.jotter.core.WidgetColors
import kotlin.math.PI
import kotlin.math.sin
import kotlinx.coroutines.delay

/** How the app looks, theme (with colors of one's own) and style, and how its player plays. */
@Composable
fun UiSettings(state: UiState, vm: MainViewModel) {
    val s = state.settings
    // While a color is dragged it changes many times a second: the preview follows at once, the app itself and the stored
    // setting a moment after the finger rests, and at the latest when the page is left.
    var colors by remember { mutableStateOf(s.colors) }
    LaunchedEffect(colors) {
        delay(SETTLE_MS)
        if (colors != vm.state.value.settings.colors) vm.updateSettings { it.copy(colors = colors) }
    }
    DisposableEffect(Unit) {
        onDispose { if (colors != vm.state.value.settings.colors) vm.updateSettings { it.copy(colors = colors) } }
    }
    // Which of the colors has its picker open.
    var open by rememberSaveable { mutableStateOf<String?>(null) }

    val dark = isSystemInDarkTheme()
    var asking by rememberSaveable { mutableStateOf(false) }
    fun choose(theme: String) = vm.updateSettings { it.copy(theme = theme, colors = colors) }
    fun customFromTheme() { colors = AppTheme.custom(s.theme, AppColors(), dark); choose(AppTheme.CUSTOM) }
    if (asking && s.theme != AppTheme.CUSTOM) ReplaceColorsDialog(themeName(s.theme), onDismiss = { asking = false }) { replace ->
        if (replace) customFromTheme() else choose(AppTheme.CUSTOM)
    }

    Page {
        ThemeChoice(s.theme, colors) { v ->
            // "Custom" starts with what is on screen; colors that were picked are only replaced after a question.
            if (v != AppTheme.CUSTOM || s.theme == AppTheme.CUSTOM) choose(v)
            else if (AppTheme.picked(colors)) asking = true
            else customFromTheme()
        }
        if (s.theme == AppTheme.CUSTOM) {
            @Composable
            fun setting(id: String, title: Int, note: Int, color: Int, onChange: (Int) -> Unit) =
                ColorSetting(stringResource(title), stringResource(note), color, open == id, { open = if (open == id) null else id }, onChange)
            setting(PRIMARY, R.string.primary_color, R.string.primary_color_note, colors.primary) { colors = colors.copy(primary = it) }
            setting(SECONDARY, R.string.secondary_color, R.string.secondary_color_note, colors.secondary) { colors = colors.copy(secondary = it) }
            setting(BACKGROUND, R.string.background_color, R.string.background_color_note, colors.page) { colors = colors.copy(background = it) }
            JotterTheme(AppTheme.CUSTOM, s.look, colors) { ColorsPreview() }
            Text(stringResource(R.string.theme_custom_note), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Separator()
        }
        Choice(
            stringResource(R.string.look), s.look,
            listOf(AppLook.CLASSIC to stringResource(R.string.look_classic), AppLook.MODERN to stringResource(R.string.look_modern)),
        ) { v -> vm.updateSettings { it.copy(look = v) } }

        SectionLabel(stringResource(R.string.player))
        SwitchRow(stringResource(R.string.skip_silence), s.skipSilence, stringResource(R.string.skip_silence_note)) { v -> vm.updateSettings { it.copy(skipSilence = v) } }
    }
}

/** One of the colors; a tap opens the picker below it. */
@Composable
fun ColorSetting(title: String, note: String, color: Int, open: Boolean, onOpen: () -> Unit, onChange: (Int) -> Unit) {
    val code = WidgetColors.hex(color)
    Column(Modifier.fillMaxWidth()) {
        Row(
            Modifier.settingRow(true, Modifier.clickable(role = Role.Button, onClick = onOpen).semantics { stateDescription = code }),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column(Modifier.weight(1f).padding(end = 12.dp)) {
                Text(title)
                Text(note, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            Box(Modifier.size(28.dp).background(Color(color), CircleShape).border(1.5.dp, MaterialTheme.colorScheme.outline, CircleShape))
            val turn by animateFloatAsState(if (open) 180f else 0f, label = "arrow")
            Icon(Icons.Filled.KeyboardArrowDown, null, Modifier.padding(start = 8.dp).size(20.dp).rotate(turn), tint = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        AnimatedVisibility(open) {
            Box(Modifier.padding(top = 8.dp)) { ColorPicker(color, QuickColors, onChange) }
        }
    }
}

/** What the colors look like in the app: a new, starred note, its waveform and the record button. Nothing here does anything. */
@Composable
private fun ColorsPreview() {
    val label = stringResource(R.string.widget_preview)
    Surface(
        Modifier.fillMaxWidth().clearAndSetSemantics { contentDescription = label },
        shape = RoundedCornerShape(16.dp), color = MaterialTheme.colorScheme.background,
        border = BorderStroke(1.dp, MaterialTheme.colorScheme.outlineVariant),
    ) {
        Row(Modifier.padding(start = 14.dp, end = 10.dp, top = 8.dp, bottom = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(8.dp).background(Secondary, CircleShape))
            Column(Modifier.weight(1f).padding(horizontal = 12.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(label, fontWeight = FontWeight.SemiBold)
                    Icon(Icons.Filled.Star, null, Modifier.size(18.dp), tint = Secondary)
                }
                Waveform(SamplePeaks, progress = 0.55f, enabled = false, onSeek = { }, modifier = Modifier.fillMaxWidth().padding(top = 4.dp).height(30.dp))
            }
            Text("1x", style = MaterialTheme.typography.labelLarge, color = PrimaryText)
            Spacer(Modifier.size(8.dp))
            BigButton(Icons.Filled.Mic, label, onClick = { }, size = 48.dp)
        }
    }
}

/** Something like a few spoken words, for the preview. */
private val SamplePeaks = FloatArray(96) { i -> (0.12 + 0.75 * sin(i * PI / 9).let { it * it } * (0.65 + 0.35 * sin(i * 1.7))).toFloat() }

private const val PRIMARY = "primary"
private const val SECONDARY = "secondary"
private const val BACKGROUND = "background"
private const val SETTLE_MS = 150L
