package app.jotter.speech

import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.SystemClock
import android.provider.Settings
import android.speech.ModelDownloadListener
import android.speech.RecognitionSupport
import android.speech.RecognitionSupportCallback
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer
import android.util.Log
import androidx.annotation.RequiresApi
import app.jotter.core.RecognizerLanguage
import kotlinx.coroutines.flow.MutableStateFlow
import java.util.concurrent.Executor

/**
 * The language pack Android's recognizer on the device needs to write along in a language. Android has one for the language of
 * the phone at best; any other it loads when an app asks for it, on some phones after a question of its own. Main thread only.
 */
object LanguagePack {
    enum class State {
        /** Android does not say. */
        Unknown,
        Installed, Missing, Loading,
        /** Android loads it by itself, some time. */
        Scheduled,
        /** Android has none for this language. */
        Unavailable,
        Failed,
    }

    /** [heard]: the pack that serves [tag], once installed; it may be that of another region. [percent] while loading, when Android tells. */
    data class Pack(val tag: String, val state: State, val heard: String = tag, val percent: Int? = null)

    /** The pack last asked about. */
    val pack = MutableStateFlow<Pack?>(null)

    val supported get() = Build.VERSION.SDK_INT >= 33

    /** The language [pack] is wanted for: an answer about the one asked before comes too late. */
    private var wanted: String? = null
    private var news = 0L   // when a load last said something

    /** Keeps the recognizer that loads a pack: without it Android's answers would not arrive. */
    private var loader: SpeechRecognizer? = null

    private fun intent(tag: String) = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
        .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
        .putExtra(RecognizerIntent.EXTRA_LANGUAGE, tag)

    /** Whether the pack for [tag] is there; the answer comes in [pack] and, if given, in [then]. */
    @RequiresApi(33)
    fun check(context: Context, tag: String, then: (Pack) -> Unit = {}) {
        wanted = tag
        fun answer(state: State, heard: String = tag) {
            if (wanted != tag) { then(Pack(tag, state, heard)); return }
            val before = pack.value?.takeIf { it.tag == tag }
            // While it loads, "missing" is no news; only when nothing was heard of it for a while was it given up (or refused).
            val loads = (before?.state == State.Loading || before?.state == State.Scheduled) && SystemClock.elapsedRealtime() - news < PATIENCE_MS
            val failed = before?.state == State.Failed && state != State.Installed
            val next = if (before != null && (failed || loads && state != State.Installed)) before else Pack(tag, state, heard)
            pack.value = next
            then(next)
        }
        runCatching {
            val recognizer = SpeechRecognizer.createOnDeviceSpeechRecognizer(context.applicationContext)
            recognizer.checkRecognitionSupport(intent(tag), context.mainExecutor, object : RecognitionSupportCallback {
                override fun onSupportResult(support: RecognitionSupport) {
                    recognizer.destroy()
                    Log.i(TAG, "Language packs: installed ${support.installedOnDeviceLanguages}, pending ${support.pendingOnDeviceLanguages}, ${support.supportedOnDeviceLanguages.size} to load")
                    val there = RecognizerLanguage.pick(tag, support.installedOnDeviceLanguages)
                    when {
                        there != null -> answer(State.Installed, there)
                        RecognizerLanguage.pick(tag, support.pendingOnDeviceLanguages) != null -> answer(State.Scheduled)
                        RecognizerLanguage.pick(tag, support.supportedOnDeviceLanguages) != null -> answer(State.Missing)
                        else -> answer(State.Unavailable)
                    }
                }

                override fun onError(error: Int) {
                    recognizer.destroy()
                    Log.i(TAG, "Android does not tell its language packs: $error")
                    answer(State.Unknown)
                }
            })
        }.onFailure {
            Log.w(TAG, "Cannot ask for the language packs: ${it.message}")
            answer(State.Unknown)
        }
    }

    /** Asks Android to load the pack for [tag]. */
    @RequiresApi(33)
    fun load(context: Context, tag: String) {
        loader?.destroy()
        loader = null
        wanted = tag
        tell(Pack(tag, State.Loading))
        runCatching {
            val recognizer = SpeechRecognizer.createOnDeviceSpeechRecognizer(context.applicationContext)
            loader = recognizer
            if (Build.VERSION.SDK_INT >= 34) listen(recognizer, tag, context.mainExecutor)
            else {
                recognizer.triggerModelDownload(intent(tag))
                tell(Pack(tag, State.Scheduled))   // Android 13 does not say how it goes on
            }
        }.onFailure {
            Log.w(TAG, "Cannot load the language pack: ${it.message}")
            end(tag, State.Failed)
        }
    }

    @RequiresApi(34)
    private fun listen(recognizer: SpeechRecognizer, tag: String, executor: Executor) =
        recognizer.triggerModelDownload(intent(tag), executor, object : ModelDownloadListener {
            override fun onProgress(completedPercent: Int) {
                if (loader === recognizer) tell(Pack(tag, State.Loading, percent = completedPercent.coerceIn(0, 100)))
            }

            override fun onSuccess() {
                Log.i(TAG, "Language pack $tag loaded")
                if (loader === recognizer) { end(tag, State.Installed); LivePreview.packArrived(tag) }
            }

            override fun onScheduled() {
                Log.i(TAG, "Language pack $tag scheduled")
                if (loader === recognizer) end(tag, State.Scheduled)
            }

            override fun onError(error: Int) {
                Log.i(TAG, "Language pack $tag not loaded: $error")
                // Loading may go on although nobody can watch it.
                if (loader === recognizer) end(tag, if (error == SpeechRecognizer.ERROR_CANNOT_LISTEN_TO_DOWNLOAD_EVENTS) State.Scheduled else State.Failed)
            }
        })

    private fun tell(now: Pack) {
        news = SystemClock.elapsedRealtime()
        if (wanted == now.tag) pack.value = now
    }

    private fun end(tag: String, state: State) {
        tell(Pack(tag, state))
        val done = loader
        loader = null
        done?.destroy()
    }

    /** Android's page for speech input, where packs can be loaded by hand; it looks different on every phone. */
    fun openSettings(context: Context): Boolean = runCatching {
        context.startActivity(Intent(Settings.ACTION_VOICE_INPUT_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }.isSuccess

    private const val PATIENCE_MS = 120_000L
    private const val TAG = "JotterPreview"
}
