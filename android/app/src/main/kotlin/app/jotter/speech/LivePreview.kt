package app.jotter.speech

import android.app.LocaleManager
import android.content.Context
import android.content.Intent
import android.content.res.Resources
import android.media.AudioFormat
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.ParcelFileDescriptor
import android.os.SystemClock
import android.speech.RecognitionListener
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer
import android.util.Log
import androidx.annotation.RequiresApi
import app.jotter.audio.LiveRecording
import app.jotter.core.AdtsReader
import app.jotter.core.DraftPace
import app.jotter.core.HeardPart
import app.jotter.core.LiveText
import app.jotter.core.RecognizerLanguage
import app.jotter.core.SPEECH_RATE
import app.jotter.core.SpeechPhrases
import app.jotter.core.SpeechResampler
import kotlinx.coroutines.flow.MutableStateFlow
import java.io.File
import java.io.OutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.Locale
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.concurrent.thread
import kotlin.math.abs

/** Why the live preview shows no text, or shows it late. */
enum class PreviewNotice { Loading, Listening, Slow, NoSound, NoRecognizer, ModelFailed }

/**
 * What is being said, shown while recording: Android's recognizer on the device writes along, and the speech model, when it
 * is downloaded, checks it phrase by phrase. Where Android's hears nothing (often its language pack is missing) the model
 * writes alone, see [LiveText]. Only a preview, nothing of it is saved; the transcript is made from the recording
 * afterwards. It listens to the file the recorder is writing ([LiveRecording]), so that the recording never depends on it.
 */
class LivePreview private constructor(private val context: Context, private val asked: String, private val source: File) {
    /** What the recording page shows. */
    data class Shown(
        val parts: List<HeardPart>, val notice: PreviewNotice?,
        /** Android's recognizer lacks the language: the page offers its pack, see [LanguagePack]. */
        val packMissing: Boolean = false,
    )

    @Volatile private var running = true
    @Volatile var paused = false

    private val main = Handler(Looper.getMainLooper())
    private val forAndroid = LinkedBlockingQueue<ShortArray>(QUEUE)
    private val forModel = LinkedBlockingQueue<ShortArray>(MODEL_QUEUE)
    private val checks = LocalSpeech.installed(context)

    // Main thread.
    private var recognizer: SpeechRecognizer? = null
    private var pipe: ParcelFileDescriptor? = null   // the end the recognizer reads
    private val text = LiveText()
    private var restarts = 0
    private var androidGone = false
    private var language = asked        // with the region of the pack that is there
    private var packMissing = false

    @Volatile private var modelAlone = true   // for the model's thread
    @Volatile private var loading = checks
    @Volatile private var modelFailed = false
    @Volatile private var slow = false
    @Volatile private var noSound = false
    @Volatile private var spoken = 0          // tenths of a second that were loud enough for speech

    private fun start() {
        if (source.extension == LiveRecording.EXT) capture()
        else noSound = ready(context)   // this phone's recorder writes no stream
        if (checks) check()
        if (Build.VERSION.SDK_INT >= 33 && androidHears(context)) listen() else androidGone = true
        show()
    }

    /** Main thread. */
    fun stop() {
        running = false
        forAndroid.clear()
        forModel.clear()
        forAndroid.offer(END)
        forModel.offer(END)
        if (current === this) current = null
        recognizer?.destroy()
        recognizer = null
        pipe?.close()   // otherwise a full pipe would hold the writing thread forever
        pipe = null
        state.value = null
    }

    /** Reads along in the file the recorder writes. */
    private fun capture() = thread(name = "preview-capture") {
        runCatching {
            var decoder: LiveRecording.Decoder? = null
            var resampler: SpeechResampler? = null
            val part = ShortArray(SPEECH_RATE / 10)
            var filled = 0
            fun sound(samples: ShortArray, rate: Int, channels: Int) {
                val mono = (resampler ?: SpeechResampler(rate, channels).also { resampler = it }).feed(samples)
                var at = 0
                while (at < mono.size) {
                    val n = minOf(mono.size - at, part.size - filled)
                    mono.copyInto(part, filled, at, at + n)
                    at += n
                    filled += n
                    if (filled == part.size) {
                        filled = 0
                        heard(part.copyOf())
                    }
                }
            }
            try {
                source.inputStream().use { input ->
                    val reader = AdtsReader()
                    val block = ByteArray(8192)
                    var grew = SystemClock.elapsedRealtime()
                    while (running) {
                        val n = input.read(block)
                        if (n > 0) {
                            grew = SystemClock.elapsedRealtime()
                            reader.feed(block, n) { frame -> (decoder ?: LiveRecording.Decoder(frame, ::sound).also { decoder = it }).feed(frame) }
                        } else {
                            if (paused) grew = SystemClock.elapsedRealtime()
                            else if (SystemClock.elapsedRealtime() - grew > SILENT_PARTS * 100) silent(true)
                            Thread.sleep(40)
                        }
                    }
                }
            } finally {
                decoder?.close()
            }
        }.onFailure {
            Log.w(TAG, "Preview: cannot listen to the recording: ${it.message}")
            silent(true)
        }
    }

    private var zeros = 0

    /** A tenth of a second of sound; the thread of [capture]. */
    private fun heard(part: ShortArray) {
        zeros = if (part.all { abs(it.toInt()) <= 1 }) zeros + 1 else 0
        silent(zeros >= SILENT_PARTS)
        if (part.any { abs(it.toInt()) > LOUD } && ++spoken == SPOKEN_PARTS) main.post(::show)
        // A full queue drops sound: what is shown stays close to what is being said.
        forAndroid.offer(part)
        if (checks && !modelFailed) while (running && !forModel.offer(part)) {
            forModel.poll()
            slow = true
        }
    }

    private fun silent(now: Boolean) {
        if (now == noSound) return
        noSound = now
        if (now) Log.w(TAG, "Preview: no sound in the recording")
        main.post(::show)
    }

    private fun check() = thread(name = "preview-model") {
        runCatching {
            check(LocalSpeech.fits(context)) { "not enough free memory" }
            val began = SystemClock.elapsedRealtime()
            LocalSpeech.withModel(context) { model ->
                Log.i(TAG, "Preview: speech model ready after ${SystemClock.elapsedRealtime() - began} ms")
                loading = false
                main.post(::show)
                val pace = DraftPace()
                val phrases = SpeechPhrases { phrase ->
                    if (running) {
                        val from = SystemClock.elapsedRealtime()
                        val heard = model.hear(phrase)
                        val took = SystemClock.elapsedRealtime() - from
                        val length = phrase.size * 1000L / SPEECH_RATE
                        Log.i(TAG, "Preview: $length ms of speech heard in $took ms, ${forModel.size * 100} ms behind")
                        if (length >= 2000) slow = took > length
                        pace.nextPhrase()
                        main.post { text.modelHeard(heard); show() }
                    }
                }
                while (running) {
                    val part = forModel.take()
                    if (part === END) break
                    phrases.feed(part)
                    // Nobody else writes yet what is being said right now. Finished phrases and waiting sound come first.
                    if (modelAlone && forModel.isEmpty() && pace.due(SystemClock.elapsedRealtime(), phrases.open)) {
                        val from = SystemClock.elapsedRealtime()
                        val sound = phrases.peek()
                        val heard = model.hear(sound)
                        pace.tried(sound.size, from, SystemClock.elapsedRealtime())
                        main.post { text.modelHears(heard); show() }
                    }
                }
            }
        }.onFailure {
            Log.w(TAG, "Preview: the speech model failed: ${it.message}")
            modelFailed = true
            forModel.clear()
            main.post(::show)
        }
    }

    /** Main thread. Android may end a session by itself (long silence, an error): then a new one takes over. */
    @RequiresApi(33)
    private fun listen() {
        if (!running) return
        var unused: ParcelFileDescriptor? = null
        runCatching {
            val (read, write) = ParcelFileDescriptor.createPipe()
            pipe = read
            unused = write
            val intent = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
                .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
                .putExtra(RecognizerIntent.EXTRA_LANGUAGE, language)
                .putExtra(RecognizerIntent.EXTRA_ENABLE_FORMATTING, RecognizerIntent.FORMATTING_OPTIMIZE_QUALITY)
                .putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, true)
                .putExtra(RecognizerIntent.EXTRA_AUDIO_SOURCE, read)
                .putExtra(RecognizerIntent.EXTRA_AUDIO_SOURCE_CHANNEL_COUNT, 1)
                .putExtra(RecognizerIntent.EXTRA_AUDIO_SOURCE_ENCODING, AudioFormat.ENCODING_PCM_16BIT)
                .putExtra(RecognizerIntent.EXTRA_AUDIO_SOURCE_SAMPLING_RATE, SPEECH_RATE)
                .putExtra(RecognizerIntent.EXTRA_SEGMENTED_SESSION, RecognizerIntent.EXTRA_AUDIO_SOURCE)
            val next = SpeechRecognizer.createOnDeviceSpeechRecognizer(context)
            recognizer = next
            val open = AtomicBoolean(true)

            fun again(forGood: Boolean = false) {
                if (!open.getAndSet(false)) return
                text.androidHeard()
                next.destroy()
                read.close()
                if (forGood || restarts++ >= MAX_RESTARTS) androidGone = true
                else if (running) main.postDelayed({ listen() }, 500)
                show()
            }

            fun heard(results: Bundle?) = results?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)?.firstOrNull().orEmpty()

            next.setRecognitionListener(object : RecognitionListener {
                override fun onPartialResults(partialResults: Bundle?) { text.androidHears(heard(partialResults)); show() }
                override fun onSegmentResults(segmentResults: Bundle) {
                    text.androidHeard(heard(segmentResults))
                    restarts = 0
                    show()
                }
                override fun onEndOfSegmentedSession() = again()
                override fun onResults(results: Bundle) { text.androidHears(heard(results)); again() }
                override fun onError(error: Int) {
                    Log.i(TAG, "Preview: Android's recognizer stopped with error $error")
                    // Trying again does not bring a language pack.
                    val lacks = error == SpeechRecognizer.ERROR_LANGUAGE_NOT_SUPPORTED || error == SpeechRecognizer.ERROR_LANGUAGE_UNAVAILABLE
                    if (lacks && open.get()) askForPack()
                    again(forGood = lacks)
                }
                override fun onReadyForSpeech(params: Bundle?) {}
                override fun onBeginningOfSpeech() {}
                override fun onRmsChanged(rmsdB: Float) {}
                override fun onBufferReceived(buffer: ByteArray?) {}
                override fun onEndOfSpeech() {}
                override fun onEvent(eventType: Int, params: Bundle?) {}
            })
            next.startListening(intent)
            unused = null   // the thread closes it
            thread(name = "preview-android") {
                // Fails when the recognizer gives up; the listener then starts a new one.
                runCatching { ParcelFileDescriptor.AutoCloseOutputStream(write).use { out -> feed(out) { open.get() && running } } }
            }
        }.onFailure {
            Log.w(TAG, "Preview: Android's recognizer failed: ${it.message}")
            pipe?.close()
            unused?.close()
            androidGone = true
            show()
        }
    }

    /** Android's recognizer lacks the language. It may have it for another region; otherwise the recording page offers the pack. */
    @RequiresApi(33)
    private fun askForPack() {
        packMissing = true
        val tried = language
        LanguagePack.check(context, asked) { pack ->
            if (running && pack.state == LanguagePack.State.Installed && pack.heard != tried) arrived(pack.heard)
        }
    }

    /** Main thread. The pack for the language is there now: Android's recognizer writes along from here on. */
    @RequiresApi(33)
    private fun arrived(tag: String) {
        if (!running || !androidGone) return
        language = tag
        packMissing = false
        androidGone = false
        restarts = 0
        forAndroid.clear()   // what was said before is written already
        listen()
        show()
    }

    private fun feed(out: OutputStream, wanted: () -> Boolean) {
        while (wanted()) {
            val part = forAndroid.poll(200, java.util.concurrent.TimeUnit.MILLISECONDS) ?: continue
            if (part === END) break
            val bytes = ByteBuffer.allocate(part.size * 2).order(ByteOrder.LITTLE_ENDIAN)
            bytes.asShortBuffer().put(part)
            out.write(bytes.array())
        }
    }

    /** Main thread. */
    private fun show() {
        if (!running) return
        modelAlone = text.modelAlone
        val parts = text.parts()
        val modelWrites = checks && !modelFailed
        state.value = Shown(parts, when {
            noSound -> PreviewNotice.NoSound
            modelWrites && slow -> PreviewNotice.Slow
            parts.isNotEmpty() -> null
            modelWrites && loading -> PreviewNotice.Loading
            modelWrites -> PreviewNotice.Listening
            // Android's recognizer may also stay silent without giving a reason.
            androidGone || spoken >= SPOKEN_PARTS -> if (modelFailed) PreviewNotice.ModelFailed else PreviewNotice.NoRecognizer
            else -> PreviewNotice.Listening
        }, packMissing)
    }

    companion object {
        private const val TAG = "JotterPreview"
        private val END = ShortArray(0)
        private const val QUEUE = 100          // ten seconds
        private const val MODEL_QUEUE = 600    // a minute: loading the model takes a while on a phone
        private const val MAX_RESTARTS = 20    // in a row without a word
        private const val SILENT_PARTS = 50
        private const val SPOKEN_PARTS = 150
        private const val LOUD = 500

        /** What to show; null while there is no preview. */
        val state = MutableStateFlow<Shown?>(null)

        fun androidHears(context: Context) = Build.VERSION.SDK_INT >= 33 && SpeechRecognizer.isOnDeviceRecognitionAvailable(context)

        /** Whether this phone can do it, if need be after the download of the speech model. */
        fun available(context: Context) = LocalSpeech.supported || androidHears(context)

        /** Whether anything on this phone can write along now. */
        fun ready(context: Context) = LocalSpeech.installed(context) || androidHears(context)

        /** The preview of the recording that runs. Main thread. */
        private var current: LivePreview? = null

        /** Main thread: Android has loaded the language pack [tag]. */
        @RequiresApi(33)
        fun packArrived(tag: String) { current?.let { if (it.asked == tag) it.arrived(tag) } }

        /** The language of the phone, not the one chosen for this app: people speak that of the phone. */
        fun languageTag(context: Context, setting: String): String {
            val phone = if (Build.VERSION.SDK_INT >= 33) context.getSystemService(LocaleManager::class.java).systemLocales[0]
            else Resources.getSystem().configuration.locales[0]
            return RecognizerLanguage.tag(setting, phone ?: Locale.getDefault())
        }

        /** On the main thread. [language]: "auto" (that of the phone) or an ISO 639-1 code. [source]: the recording being made, an ADTS stream. */
        fun start(context: Context, language: String, source: File): LivePreview {
            return LivePreview(context.applicationContext, languageTag(context, language), source).also { current = it; it.start() }
        }
    }
}
