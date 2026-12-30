package app.jotter.ui

import android.annotation.SuppressLint
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import app.jotter.R
import app.jotter.speech.LanguagePack
import app.jotter.speech.LanguagePack.State
import java.util.Locale

/** How it stands with Android's language pack for the live preview, and the button that loads it. Only shown where there are packs. */
@SuppressLint("NewApi")   // a pack is only known from Android 13 on
@Composable
fun LanguagePackLine(pack: LanguagePack.Pack, modifier: Modifier = Modifier, centered: Boolean = false) {
    val context = LocalContext.current
    val locale = LocalConfiguration.current.locales[0]
    val language = Locale.forLanguageTag(pack.tag).getDisplayLanguage(locale)
    val text = when (pack.state) {
        State.Installed -> stringResource(R.string.pack_installed, language)
        State.Unknown, State.Missing -> stringResource(R.string.pack_missing, language)
        State.Loading -> pack.percent?.let { stringResource(R.string.pack_loading_percent, language, it) } ?: stringResource(R.string.pack_loading, language)
        State.Scheduled -> stringResource(R.string.pack_scheduled, language)
        State.Unavailable -> stringResource(R.string.pack_unavailable, language)
        State.Failed -> stringResource(R.string.pack_failed, language)
    }
    Column(modifier.fillMaxWidth(), horizontalAlignment = if (centered) Alignment.CenterHorizontally else Alignment.Start) {
        Text(text, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = if (centered) TextAlign.Center else null)
        Row {
            if (pack.state == State.Unknown || pack.state == State.Missing || pack.state == State.Failed) {
                TextButton(onClick = { LanguagePack.load(context, pack.tag) }) { Text(stringResource(R.string.pack_load)) }
            }
            if (pack.state == State.Failed) TextButton(onClick = { LanguagePack.openSettings(context) }) { Text(stringResource(R.string.pack_settings)) }
        }
    }
}
