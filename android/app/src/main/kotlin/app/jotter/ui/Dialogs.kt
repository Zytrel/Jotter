package app.jotter.ui

import androidx.compose.foundation.layout.Row
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.res.stringResource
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

@Composable
fun DeleteDialog(title: String, toTrash: Boolean, onDismiss: () -> Unit, onDelete: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.delete)) },
        text = { Text(stringResource(if (toTrash) R.string.delete_to_trash_confirm else R.string.delete_confirm, title)) },
        confirmButton = { TextButton(onClick = { onDismiss(); onDelete() }) { Text(stringResource(R.string.delete)) } },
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
