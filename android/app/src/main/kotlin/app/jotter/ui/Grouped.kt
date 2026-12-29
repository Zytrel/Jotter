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
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButton
import androidx.compose.material3.RadioButtonDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp

/** A short tap the finger feels: record, stop, star, delete. */
fun View.tick() {
    performHapticFeedback(HapticFeedbackConstants.CONTEXT_CLICK)
}

/** Rows that belong together: one card with rounded corners and a thin gap between the rows. */
@Composable
fun Group(content: @Composable ColumnScope.() -> Unit) =
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(20.dp)), verticalArrangement = Arrangement.spacedBy(2.dp), content = content)

/** The background and padding of a row in a [Group]. */
@Composable
fun Modifier.groupRow() = fillMaxWidth().background(MaterialTheme.colorScheme.surfaceContainer).then(Modifier.heightIn(min = 56.dp)).padding(horizontal = 16.dp, vertical = 10.dp)

@Composable
fun SectionLabel(text: String) = Text(
    text,
    Modifier.padding(start = 4.dp, top = 10.dp).semantics { heading() },
    style = MaterialTheme.typography.labelLarge,
    color = GoldText,
)

/** A row that leads somewhere or does something; [trailing] stands at its end. */
@Composable
fun NavRow(title: String, supporting: String? = null, trailing: @Composable (() -> Unit)? = null, onClick: (() -> Unit)?) {
    val base = Modifier.fillMaxWidth().background(MaterialTheme.colorScheme.surfaceContainer)
    Row(
        (if (onClick != null) base.clickable(onClick = onClick) else base).heightIn(min = 56.dp).padding(horizontal = 16.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            Text(title)
            if (supporting != null) Text(supporting, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        if (trailing != null) { Spacer(Modifier.size(12.dp)); trailing() }
    }
}

/** One of several choices, the whole row can be tapped. */
@Composable
fun RadioRow(title: String, supporting: String, selected: Boolean, onClick: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().background(MaterialTheme.colorScheme.surfaceContainer).selectable(selected, role = Role.RadioButton, onClick = onClick)
            .padding(horizontal = 16.dp, vertical = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        RadioButton(selected, onClick = null, colors = RadioButtonDefaults.colors(selectedColor = Gold))
        Spacer(Modifier.size(14.dp))
        Column(Modifier.weight(1f)) {
            Text(title)
            Text(supporting, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}
