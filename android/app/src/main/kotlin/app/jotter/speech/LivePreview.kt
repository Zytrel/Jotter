package app.jotter.speech

import android.annotation.SuppressLint
import android.content.Context
import android.content.Intent
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.MediaRecorder
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.ParcelFileDescriptor
import android.speech.RecognitionListener
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer
import android.util.Log
import androidx.annotation.RequiresApi
import app.jotter.core.HeardCompare
import app.jotter.core.HeardPart
import app.jotter.core.SPEECH_RATE
import app.jotter.core.SpeechPhrases
import kotlinx.coroutines.flow.MutableStateFlow
import java.io.OutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.Locale
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.concurrent.thread

/**
 * What is being said, shown while recording: Android's recognizer on the device writes along, and the speech model, when it
 * is downloaded, checks it phrase by phrase. Only a preview, nothing of it is saved; the transcript is made from the
 * recording afterwards. It listens with its own [AudioRecord], so that the recording never depends on it.
 */
class LivePreview private constructor(private val context: Context, private val language: String) {
    @Volatile private var running = true
    @Volatile var paused = false

    private val main = Handler(Looper.getMainLooper())
    private val forAndroid = LinkedBlockingQueue<ShortArray>(QUEUE)
    private val forModel = LinkedBlockingQueue<ShortArray>(QUEUE)
    private var recognizer: SpeechRecognizer? = null
    private var said = ""      // Android, finished segments
    private var saying = ""    // Android, the segment being heard
    @Volatile private var checked = ""   // the model
    private var restarts = 0
    private val checks = LocalSpeech.installed(context)

    @RequiresApi(33)
    private fun start() {
        state.value = emptyList()
        capture()
        if (checks) check()
        listen()
    }

    fun stop() {
        running = false
        forAndroid.clear()
        forModel.clear()
        forAndroid.offer(END)
        forModel.offer(END)
        main.post {
            recognizer?.destroy()
            recognizer = null
            state.value = emptyList()
        }
    }

    @SuppressLint("MissingPermission")   // the recording that runs beside it already has it
    private fun capture() = thread(name = "preview-capture") {
        runCatching {
            val record = AudioRecord(
                MediaRecorder.AudioSource.VOICE_RECOGNITION, SPEECH_RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT,
                SPEECH_RATE * 4,
            )
            try {
                record.startRecording()
                val buffer = ShortArray(SPEECH_RATE / 10)
                while (running) {
                    val n = record.read(buffer, 0, buffer.size)
                    if (n < 0) break
                    if (n == 0 || paused) continue
                    // A full queue drops the sound for the preview: it must never hold back the microphone.
                    val part = buffer.copyOf(n)
                    forAndroid.offer(part)
                    if (checks) forModel.offer(part)
                }
            } finally {
                record.release()
            }
        }.onFailure { Log.w(TAG, "Preview: no microphone: ${it.message}") }
    }

    private fun check() = thread(name = "preview-model") {
        runCatching {
            LocalSpeech.Model(LocalSpeech.folder(context)).use { model ->
                val phrases = SpeechPhrases { phrase ->
                    if (running) {
                        checked = "$checked ${model.hear(phrase)}".trim().takeLast(KEPT)
                        main.post(::show)
                    }
                }
                while (running) {
                    val part = forModel.take()
                    if (part === END) break
                    phrases.feed(part)
                }
            }
        }.onFailure { Log.w(TAG, "Preview: the speech model failed: ${it.message}") }
    }

    /** Main thread. Android may end a session by itself (long silence, an error): then a new one takes over. */
    @RequiresApi(33)
    private fun listen() {
        if (!running) return
        runCatching {
            val (read, write) = ParcelFileDescriptor.createPipe()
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

            fun again() {
                if (!open.getAndSet(false)) return
                said = "$said $saying".trim().takeLast(KEPT)
                saying = ""
                next.destroy()
                read.close()
                if (running && restarts++ < MAX_RESTARTS) main.postDelayed({ listen() }, 500)
            }

            fun text(results: Bundle?) = results?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)?.firstOrNull().orEmpty()

            next.setRecognitionListener(object : RecognitionListener {
                override fun onPartialResults(partialResults: Bundle?) { saying = text(partialResults); show() }
                override fun onSegmentResults(segmentResults: Bundle) {
                    said = "$said ${text(segmentResults)}".trim().takeLast(KEPT)
                    saying = ""
                    restarts = 0
                    show()
                }
                override fun onEndOfSegmentedSession() = again()
                override fun onResults(results: Bundle) { saying = text(results); again() }
                override fun onError(error: Int) {
                    Log.i(TAG, "Preview: Android's recognizer stopped with error $error")
                    again()
                }
                override fun onReadyForSpeech(params: Bundle?) {}
                override fun onBeginningOfSpeech() {}
                override fun onRmsChanged(rmsdB: Float) {}
                override fun onBufferReceived(buffer: ByteArray?) {}
                override fun onEndOfSpeech() {}
                override fun onEvent(eventType: Int, params: Bundle?) {}
            })
            next.startListening(intent)
            thread(name = "preview-android") {
                // Fails when the recognizer gives up; the listener then starts a new one.
                runCatching { ParcelFileDescriptor.AutoCloseOutputStream(write).use { out -> feed(out) { open.get() && running } } }
            }
        }.onFailure { Log.w(TAG, "Preview: Android's recognizer failed: ${it.message}") }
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
        val android = "$said $saying".trim()
        state.value = if (checks && checked.isNotEmpty()) HeardCompare.preview(android, checked) else listOf(HeardPart(android.takeLast(1500)))
    }

    companion object {
        private const val TAG = "JotterPreview"
        private val END = ShortArray(0)
        private const val QUEUE = 100          // ten seconds
        private const val KEPT = 4000          // characters: the preview shows the end only
        private const val MAX_RESTARTS = 20    // in a row without a word

        /** The text to show; empty while there is none. */
        val state = MutableStateFlow<List<HeardPart>>(emptyList())

        fun available(context: Context) = Build.VERSION.SDK_INT >= 33 && SpeechRecognizer.isOnDeviceRecognitionAvailable(context)

        /** On the main thread; null when this phone cannot do it. [language]: "auto" or an ISO 639-1 code. */
        fun start(context: Context, language: String): LivePreview? {
            if (Build.VERSION.SDK_INT < 33 || !SpeechRecognizer.isOnDeviceRecognitionAvailable(context)) return null
            val tag = when (language) {
                "de" -> "de-DE"
                "en" -> "en-US"
                else -> Locale.getDefault().toLanguageTag()
            }
            return LivePreview(context.applicationContext, tag).also { it.start() }
        }
    }
}
