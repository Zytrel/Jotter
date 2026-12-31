package app.jotter.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.selection.toggleable
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Checkbox
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import app.jotter.R

@Composable
fun RenameDialog(current: String, onDismiss: () -> Unit, onRename: (String) -> Unit) {
    var title by remember { mutableStateOf(current) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.rename)) },
        text = { OutlinedTextField(title, { title = it }, label = { Text(stringResource(R.string.new_title)) }, singleLine = true) },
        confirmButton = { TextButton(onClick = { onDismiss(); onRename(title) }, enabled = title.isNotBlank()) { Text(stringResource(R.string.ok)) } },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
    )
}

/** The question before a note is deleted. "Don't ask again" counts only together with "Delete": "Cancel" remembers nothing. */
@Composable
fun DeleteDialog(title: String, toTrash: Boolean, onDismiss: () -> Unit, onDelete: (dontAskAgain: Boolean) -> Unit) {
    var dontAskAgain by remember { mutableStateOf(false) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.delete)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(stringResource(if (toTrash) R.string.delete_to_trash_confirm else R.string.delete_confirm, title))
                Row(
                    Modifier.fillMaxWidth().heightIn(min = 48.dp).toggleable(dontAskAgain, role = Role.Checkbox) { dontAskAgain = it },
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Checkbox(dontAskAgain, onCheckedChange = null)
                    Text(stringResource(R.string.dont_ask_again), color = MaterialTheme.colorScheme.onSurface)
                }
            }
        },
        confirmButton = { TextButton(onClick = { onDismiss(); onDelete(dontAskAgain) }) { Text(stringResource(R.string.delete)) } },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
    )
}

/** "Save transcripts as Google Docs" is switched off: what happens to the docs that are there? Cancel leaves the option on. */
@Composable
fun DocsOffDialog(onDismiss: () -> Unit, onOff: (trash: Boolean) -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.drive_docs)) },
        text = { Text(stringResource(R.string.drive_docs_off)) },
        confirmButton = {
            Row {
                TextButton(onClick = { onDismiss(); onOff(true) }) { Text(stringResource(R.string.delete)) }
                TextButton(onClick = { onDismiss(); onOff(false) }) { Text(stringResource(R.string.drive_docs_keep)) }
            }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
    )
}

/** "Custom" is chosen and has colors from before: shall those of the theme called [theme] take their place? Dismissing keeps that theme on. */
@Composable
fun ReplaceColorsDialog(theme: String, onDismiss: () -> Unit, onCustom: (replace: Boolean) -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.replace_colors)) },
        text = { Text(stringResource(R.string.replace_colors_text, theme)) },
        confirmButton = { TextButton(onClick = { onDismiss(); onCustom(true) }) { Text(stringResource(R.string.replace_colors_yes)) } },
        dismissButton = { TextButton(onClick = { onDismiss(); onCustom(false) }) { Text(stringResource(R.string.replace_colors_no)) } },
    )
}
