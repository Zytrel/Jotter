package app.jotter.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import app.jotter.R

/** In a note that has no transcript because the Google account behind the Gemini key is empty: says so, a tap explains what to do. */
@Composable
fun GeminiCreditCard(onSettings: () -> Unit) {
    var open by rememberSaveable { mutableStateOf(false) }
    Surface(
        onClick = { open = true },
        modifier = Modifier.fillMaxWidth().padding(bottom = 12.dp),
        shape = RoundedCornerShape(12.dp),
        color = Primary.copy(alpha = 0.12f),
        border = BorderStroke(1.dp, Primary.copy(alpha = 0.55f)),
    ) {
        Row(Modifier.padding(start = 14.dp, end = 8.dp, top = 12.dp, bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(stringResource(R.string.credit_gemini_card), style = MaterialTheme.typography.bodyMedium)
                Text(stringResource(R.string.credit_gemini_help), style = MaterialTheme.typography.labelLarge, color = MaterialTheme.colorScheme.primary)
            }
            Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, null, tint = Primary)
        }
    }
    if (open) GeminiCreditDialog(onDismiss = { open = false }, onSettings = { open = false; onSettings() })
}

/** Why Google refuses the key and how to get to the free tier; the Windows app has the same text (GeminiCreditWindow). */
@Composable
private fun GeminiCreditDialog(onDismiss: () -> Unit, onSettings: () -> Unit) {
    val uri = LocalUriHandler.current
    val colors = MaterialTheme.colorScheme
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.credit_gemini_title)) },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(stringResource(R.string.credit_gemini_why), color = colors.onSurfaceVariant)
                Text(stringResource(R.string.credit_gemini_free), Modifier.padding(top = 10.dp), style = MaterialTheme.typography.titleSmall, color = colors.onSurface)
                listOf(R.string.credit_gemini_step1, R.string.credit_gemini_step2, R.string.credit_gemini_step3).forEachIndexed { i, step ->
                    Row {
                        Text("${i + 1}.", Modifier.width(22.dp), color = colors.onSurfaceVariant)
                        Text(stringResource(step), color = colors.onSurfaceVariant)
                    }
                }
                LinkText("aistudio.google.com/projects") { runCatching { uri.openUri("https://aistudio.google.com/projects") } }   // a phone without a browser: nothing happens
                Text(stringResource(R.string.credit_gemini_pay), color = colors.onSurfaceVariant)
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.close)) } },
        dismissButton = { TextButton(onClick = onSettings) { Text(stringResource(R.string.open_settings)) } },
    )
}
