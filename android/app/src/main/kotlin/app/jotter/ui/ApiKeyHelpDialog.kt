package app.jotter.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.unit.dp
import app.jotter.R
import app.jotter.core.ApiProvider

/** Where to get a key: what a provider costs, a line about it, the page that creates the key and how that address is shown. */
private class KeyHelp(val label: Int, val text: Int, val url: String, val shown: String)

/** The pages were checked in December 2026; the Windows app has the same list (Jotter.Desktop ApiKeyHelp). Null: no page to get a key from. */
private fun helpFor(provider: ApiProvider): KeyHelp? = when (provider) {
    ApiProvider.GROQ -> KeyHelp(R.string.key_help_free, R.string.key_help_groq, "https://console.groq.com/keys", "console.groq.com/keys")
    ApiProvider.GEMINI -> KeyHelp(R.string.key_help_free, R.string.key_help_gemini, "https://aistudio.google.com/apikey", "aistudio.google.com/apikey")
    ApiProvider.OPENAI -> KeyHelp(R.string.key_help_paid, R.string.key_help_openai, "https://platform.openai.com/api-keys", "platform.openai.com/api-keys")
    ApiProvider.ANTHROPIC -> KeyHelp(R.string.key_help_paid, R.string.key_help_anthropic, "https://platform.claude.com/keys/api-keys", "platform.claude.com/keys/api-keys")
    ApiProvider.ASSEMBLYAI -> KeyHelp(R.string.key_help_credit, R.string.key_help_assemblyai, "https://www.assemblyai.com/dashboard/home", "www.assemblyai.com/dashboard")
    ApiProvider.DEEPGRAM -> KeyHelp(R.string.key_help_credit, R.string.key_help_deepgram, "https://console.deepgram.com/signup?jump=keys", "console.deepgram.com")
    ApiProvider.CUSTOM -> null
}

/** "How to get API keys": the providers in the order of the settings, each with a link to its key page. */
@Composable
fun ApiKeyHelpDialog(onDismiss: () -> Unit) {
    val uri = LocalUriHandler.current
    val colors = MaterialTheme.colorScheme
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.key_help)) },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Text(stringResource(R.string.key_help_intro), color = colors.onSurfaceVariant)
                ApiProvider.entries.mapNotNull { p -> helpFor(p)?.let { p to it } }.forEachIndexed { i, (provider, help) ->
                    if (i > 0) HorizontalDivider()
                    Column {
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            Text(provider.displayName, style = MaterialTheme.typography.titleMedium, color = colors.onSurface)
                            Badge(stringResource(help.label), highlighted = help.label == R.string.key_help_free)
                        }
                        Text(stringResource(help.text), Modifier.padding(top = 4.dp), color = colors.onSurfaceVariant)
                        LinkText(help.shown) { runCatching { uri.openUri(help.url) } }   // a phone without a browser: nothing happens
                    }
                }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.close)) } },
    )
}

@Composable
private fun Badge(text: String, highlighted: Boolean) {
    val colors = MaterialTheme.colorScheme
    Surface(
        shape = RoundedCornerShape(50), color = Color.Transparent, contentColor = if (highlighted) colors.primary else colors.onSurfaceVariant,
        border = BorderStroke(1.dp, if (highlighted) colors.primary else colors.outlineVariant),
    ) { Text(text, Modifier.padding(horizontal = 10.dp, vertical = 2.dp), style = MaterialTheme.typography.labelMedium) }
}

/** An underlined text in the accent color that does something when tapped. */
@Composable
fun LinkText(text: String, onClick: () -> Unit) = Text(
    text, Modifier.clickable(role = Role.Button, onClick = onClick).padding(vertical = 8.dp),
    color = MaterialTheme.colorScheme.primary, textDecoration = TextDecoration.Underline,
)
