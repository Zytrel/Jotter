package app.jotter.ui

import android.view.HapticFeedbackConstants
import android.view.View
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButton
import androidx.compose.material3.RadioButtonDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp

/** A short tap the finger feels: record, stop, star, delete. */
fun View.tick() {
    performHapticFeedback(HapticFeedbackConstants.CONTEXT_CLICK)
}

/** Rows that belong together: in the modern look one card with rounded corners and a thin gap between the rows, else plain rows. */
@Composable
fun Group(content: @Composable ColumnScope.() -> Unit) =
    if (ModernLook) Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(20.dp)), verticalArrangement = Arrangement.spacedBy(2.dp), content = content)
    else Column(Modifier.fillMaxWidth(), content = content)

/** The background of a row in a [Group]; none in the classic look. */
@Composable
private fun Modifier.rowBackground() = if (ModernLook) background(MaterialTheme.colorScheme.surfaceContainer) else this

/** The background and padding of a row in a [Group]. */
@Composable
fun Modifier.groupRow() = fillMaxWidth().rowBackground().then(Modifier.heightIn(min = if (ModernLook) 56.dp else 48.dp)).padding(horizontal = if (ModernLook) 16.dp else 0.dp, vertical = if (ModernLook) 10.dp else 6.dp)

/** A line between settings, only in the classic look: the cards set them apart by themselves. */
@Composable
fun Separator() { if (!ModernLook) HorizontalDivider() }

/** The heading of a part of a settings page; in the classic look with a line above it, except for the [first] part. */
@Composable
fun SectionLabel(text: String, first: Boolean = false) {
    if (!first) Separator()
    if (ModernLook) Text(text, Modifier.padding(start = 4.dp, top = 10.dp).semantics { heading() }, style = MaterialTheme.typography.labelLarge, color = SecondaryText)
    else Text(text, Modifier.semantics { heading() }, style = MaterialTheme.typography.titleMedium)
}

/** A row that leads somewhere or does something; [trailing] stands at its end. */
@Composable
fun NavRow(title: String, supporting: String? = null, trailing: @Composable (() -> Unit)? = null, onClick: (() -> Unit)?) {
    val base = if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier
    // Without a card around it, the color says that a row does something.
    val color = if (onClick != null && !ModernLook) PrimaryText else Color.Unspecified
    Row(
        base.groupRow(),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            Text(title, color = color)
            if (supporting != null) Text(supporting, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        if (trailing != null) { Spacer(Modifier.size(12.dp)); trailing() }
    }
}

/** One of several choices, the whole row can be tapped. */
@Composable
fun RadioRow(title: String, supporting: String, selected: Boolean, onClick: () -> Unit) {
    Row(
        Modifier.selectable(selected, role = Role.RadioButton, onClick = onClick).groupRow(),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        RadioButton(selected, onClick = null, colors = RadioButtonDefaults.colors(selectedColor = Primary))
        Spacer(Modifier.size(14.dp))
        Column(Modifier.weight(1f)) {
            Text(title)
            Text(supporting, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}
