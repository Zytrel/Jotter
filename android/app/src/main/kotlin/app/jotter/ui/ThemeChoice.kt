package app.jotter.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import app.jotter.R
import app.jotter.core.AppColors
import app.jotter.core.AppTheme

/** All themes side by side, each as a small picture of the app in its colors. [own] are those of "Custom". */
@Composable
fun ThemeChoice(selected: String, own: AppColors, onSelect: (String) -> Unit) {
    Column(Modifier.fillMaxWidth().selectableGroup(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text(stringResource(R.string.theme))
        for (row in Themes.chunked(4)) Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            for ((theme, name) in row) ThemeTile(theme, stringResource(name), theme == selected, own, Modifier.weight(1f)) { onSelect(theme) }
        }
    }
}

private val Themes = listOf(
    AppTheme.SYSTEM to R.string.theme_system, AppTheme.LIGHT to R.string.theme_light,
    AppTheme.DARK to R.string.theme_dark, AppTheme.INK to R.string.theme_ink,
    AppTheme.AURORA to R.string.theme_aurora, AppTheme.SUNSET to R.string.theme_sunset,
    AppTheme.SAGE to R.string.theme_sage, AppTheme.CUSTOM to R.string.theme_custom,
)

/** What [theme] is called on screen. */
@Composable
internal fun themeName(theme: String) = stringResource(Themes.first { it.first == theme }.second)

/** The chosen one has a rim in its own color. */
@Composable
private fun ThemeTile(theme: String, name: String, selected: Boolean, own: AppColors, modifier: Modifier, onSelect: () -> Unit) {
    val scheme = MaterialTheme.colorScheme
    val shape = RoundedCornerShape(14.dp)
    Column(
        modifier.clip(shape).selectable(selected, role = Role.RadioButton, onClick = onSelect).padding(bottom = 4.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        val sample = themeSample(theme, own)
        val dark = themeSample(AppTheme.DARK, own)
        val modern = ModernLook
        Canvas(
            Modifier.fillMaxWidth().height(68.dp).clip(shape)
                .border(if (selected) 2.dp else 1.dp, if (selected) Primary else scheme.outlineVariant, shape),
        ) {
            drawSample(sample, modern)
            // "System" is both: light at the top left, dark at the bottom right.
            if (theme == AppTheme.SYSTEM) clipPath(Path().apply { moveTo(size.width, 0f); lineTo(size.width, size.height); lineTo(0f, size.height); close() }) { drawSample(dark, modern) }
        }
        Text(
            name, Modifier.padding(top = 6.dp).fillMaxWidth(), color = if (selected) PrimaryText else scheme.onSurfaceVariant,
            style = MaterialTheme.typography.labelMedium, fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Medium,
            textAlign = TextAlign.Center, maxLines = 1, overflow = TextOverflow.Ellipsis,
        )
    }
}

/** What a tile is drawn with. */
internal data class ThemeSample(
    val page: Color, val card: Color, val ink: Color, val muted: Color, val primary: Color, val secondary: Color, val track: Color,
    val disc: List<Color>, val onDisc: Color,
)

/** The app in small: a title, a new note with its waveform, a switch and the record button. */
private fun DrawScope.drawSample(s: ThemeSample, modern: Boolean) {
    fun bar(color: Color, x: Float, y: Float, w: Float, h: Float) = drawRoundRect(color, Offset(x, y), Size(w, h), CornerRadius(h / 2))
    val u = 1.dp.toPx()
    val left = 9 * u
    val width = size.width - 2 * left
    drawRect(s.page)
    bar(s.ink, left, 9 * u, width * 0.42f, 4 * u)
    drawRoundRect(s.card, Offset(left - 2 * u, 18 * u), Size(width + 4 * u, 22 * u), CornerRadius(6 * u))
    drawCircle(s.secondary, 2 * u, Offset(left + 4 * u, 24.5f * u))
    bar(s.ink.copy(alpha = 0.85f), left + 9 * u, 23 * u, width * 0.5f, 3 * u)
    // The waveform: the first part is played.
    val bars = 14
    val step = (width - 6 * u) / bars
    for (i in 0 until bars) {
        val h = WAVE[i % WAVE.size] * 7 * u
        bar(if (i < bars * 0.55f) s.secondary else s.muted.copy(alpha = 0.55f), left + 3 * u + i * step, 33.5f * u - h / 2, 2 * u, h)
    }
    // The switch, turned on.
    bar(s.track, left, 49 * u, 18 * u, 10 * u)
    drawCircle(s.primary, 3.6f * u, Offset(left + 13 * u, 54 * u))
    val c = Offset(size.width - left - 8 * u, 54 * u)
    val r = 8.5f * u
    if (modern) drawRoundRect(s.disc[1], c - Offset(r, r), Size(2 * r, 2 * r), CornerRadius(r * 2 * SQUARE_CORNER))
    else drawCircle(Brush.verticalGradient(s.disc, c.y - r, c.y + r), r, c)
    bar(s.onDisc, c.x - 1.5f * u, c.y - 4 * u, 3 * u, 6 * u)
    bar(s.onDisc, c.x - 3 * u, c.y + 3 * u, 6 * u, 1.2f * u)
}

private val WAVE = floatArrayOf(0.35f, 0.7f, 1f, 0.55f, 0.85f, 0.4f, 0.65f, 0.95f, 0.5f)
