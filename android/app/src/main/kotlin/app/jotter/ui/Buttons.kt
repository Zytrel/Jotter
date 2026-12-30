package app.jotter.ui

import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.ButtonColors
import androidx.compose.material3.ButtonDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.unit.dp
import androidx.compose.material3.Button as MaterialButton
import androidx.compose.material3.OutlinedButton as MaterialOutlinedButton
import androidx.compose.material3.TextButton as MaterialTextButton

/** The corners of the big buttons with only a sign in the modern look (play, pause, save), as a part of their width. */
internal const val SQUARE_CORNER = 1f / 3

/** Buttons with a text and the fields that open a list: pills, in the modern look with round corners like everything else there. */
val ButtonShape: Shape @Composable @ReadOnlyComposable get() = if (ModernLook) RoundedCornerShape(12.dp) else CircleShape

/** The buttons of Material in the shape of the style. Use these instead of Material's own. */
@Composable
fun Button(
    onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true, colors: ButtonColors = ButtonDefaults.buttonColors(), content: @Composable RowScope.() -> Unit,
) = MaterialButton(onClick, modifier, enabled, ButtonShape, colors, content = content)

@Composable
fun OutlinedButton(onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true, content: @Composable RowScope.() -> Unit) =
    MaterialOutlinedButton(onClick, modifier, enabled, ButtonShape, content = content)

@Composable
fun TextButton(onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true, content: @Composable RowScope.() -> Unit) =
    MaterialTextButton(onClick, modifier, enabled, ButtonShape, content = content)
