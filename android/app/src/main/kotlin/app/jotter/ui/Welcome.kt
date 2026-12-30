package app.jotter.ui

import android.content.Context
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.foundation.layout.size
import androidx.compose.ui.Alignment
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import app.jotter.MainViewModel
import app.jotter.R
import app.jotter.UiState
import app.jotter.data.AppStorage
import app.jotter.speech.LocalSpeech

private const val PREFS = "jotter_welcome"
private const val DONE = "done"

/** Whether the first start question is still open: never answered, and nothing about transcription is set up. */
fun welcomeOpen(context: Context, state: UiState) =
    !context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getBoolean(DONE, false) &&
        // A folder was chosen before: an installation that is only updated.
        AppStorage.isAppStorage(context, state.settings.folderUri) && !state.settings.onDevice && !state.settings.useCloud && state.keys.isEmpty()

private enum class Way { Phone, Cloud, None }

/** The first start: how recordings become text. [onDone] gets true when the cloud service still has to be set up. */
@Composable
fun WelcomeScreen(state: UiState, vm: MainViewModel, onDone: (cloud: Boolean) -> Unit) {
    var way by rememberSaveable { mutableStateOf(if (LocalSpeech.supported) Way.Phone else Way.None) }
    var loading by rememberSaveable { mutableStateOf(false) }
    val context = androidx.compose.ui.platform.LocalContext.current
    fun finish(cloud: Boolean) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putBoolean(DONE, true).apply()
        onDone(cloud)
    }
    Surface(Modifier.fillMaxSize()) {
        Column(Modifier.safeDrawingPadding().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp, vertical = 40.dp), verticalArrangement = Arrangement.spacedBy(16.dp)) {
            Icon(painterResource(R.drawable.ic_stat_feather), null, Modifier.size(96.dp).align(Alignment.CenterHorizontally), tint = Secondary)
            Text(stringResource(R.string.welcome_title), style = MaterialTheme.typography.headlineMedium)
            Text(stringResource(R.string.welcome_question), color = MaterialTheme.colorScheme.onSurfaceVariant)
            Group {
                if (LocalSpeech.supported) RadioRow(stringResource(R.string.way_phone), stringResource(R.string.way_phone_note), way == Way.Phone) { way = Way.Phone }
                RadioRow(stringResource(R.string.way_cloud), stringResource(R.string.way_cloud_note), way == Way.Cloud) { way = Way.Cloud }
                RadioRow(stringResource(R.string.way_none), stringResource(R.string.way_none_note), way == Way.None) { way = Way.None }
            }
            if (loading) {
                val speech = state.speech
                val percent = speech.percent
                when {
                    speech.installed -> Text(stringResource(R.string.speech_model_ready))
                    percent != null -> {
                        Text(stringResource(R.string.speech_model_downloading, percent), style = MaterialTheme.typography.bodySmall)
                        LinearProgressIndicator(progress = { percent / 100f }, Modifier.fillMaxWidth().height(6.dp), color = Secondary)
                    }
                    speech.error != null -> Text(speech.error, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
                    else -> LinearProgressIndicator(Modifier.fillMaxWidth().height(6.dp), color = Secondary)
                }
            }
            Button(
                onClick = {
                    when {
                        loading -> finish(false)
                        way == Way.Phone -> {
                            vm.updateSettings { it.copy(onDevice = true) }
                            if (state.speech.installed) finish(false) else { loading = true; vm.downloadSpeechModel() }
                        }
                        way == Way.Cloud -> { vm.updateSettings { it.copy(useCloud = true, onDevice = false) }; finish(true) }
                        else -> finish(false)
                    }
                },
                modifier = Modifier.fillMaxWidth().height(52.dp),
                colors = ButtonDefaults.buttonColors(containerColor = PrimaryFill, contentColor = OnPrimaryFill),
            ) {
                Text(
                    stringResource(
                        when {
                            loading && !state.speech.installed -> R.string.welcome_background
                            !loading && way == Way.Phone && !state.speech.installed -> R.string.welcome_load
                            else -> R.string.welcome_start
                        },
                    ),
                )
            }
        }
    }
}
