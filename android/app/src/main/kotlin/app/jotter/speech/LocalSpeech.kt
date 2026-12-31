package app.jotter.speech

import android.app.ActivityManager
import android.content.Context
import android.os.Build
import app.jotter.AppScreen
import app.jotter.audio.Recorder
import app.jotter.core.LeftScreenException
import app.jotter.core.ModelDownload
import app.jotter.core.PausedHearing
import app.jotter.core.PcmSource
import app.jotter.core.SpeechModel
import app.jotter.core.SpeechPieces
import app.jotter.core.SpeechResampler
import app.jotter.core.TimedWord
import app.jotter.core.timedWords
import com.k2fsa.sherpa.onnx.FeatureConfig
import com.k2fsa.sherpa.onnx.OfflineModelConfig
import com.k2fsa.sherpa.onnx.OfflineRecognizer
import com.k2fsa.sherpa.onnx.OfflineRecognizerConfig
import com.k2fsa.sherpa.onnx.OfflineTransducerModelConfig
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.withContext
import java.io.File
import java.util.concurrent.atomic.AtomicInteger

/** Transcription on the phone with [SpeechModel], run by sherpa-onnx. Calls block: use a background thread. */
object LocalSpeech {
    /** The model needs several hundred MB of memory: 64-bit phones only. */
    val supported get() = Build.SUPPORTED_64_BIT_ABIS.isNotEmpty()

    fun folder(context: Context) = File(context.noBackupFilesDir, "speech/parakeet-v3")

    fun installed(context: Context) = supported && ModelDownload().installed(folder(context))

    /** The loaded model; one piece at a time. */
    class Model(dir: File) : AutoCloseable {
        private val recognizer = OfflineRecognizer(null, OfflineRecognizerConfig().apply {
            featConfig = FeatureConfig().apply { sampleRate = app.jotter.core.SPEECH_RATE; featureDim = 80 }
            modelConfig = OfflineModelConfig().apply {
                transducer = OfflineTransducerModelConfig().apply {
                    encoder = File(dir, "encoder.int8.onnx").path
                    decoder = File(dir, "decoder.int8.onnx").path
                    joiner = File(dir, "joiner.int8.onnx").path
                }
                tokens = File(dir, "tokens.txt").path
                modelType = "nemo_transducer"
                numThreads = 4
            }
        })

        /** [sound]: 16 kHz mono. */
        @Synchronized
        fun hear(sound: ShortArray, timed: MutableList<TimedWord>? = null, offsetMs: Int = 0): String {
            val stream = recognizer.createStream()
            try {
                stream.acceptWaveform(FloatArray(sound.size) { sound[it] / 32768f }, app.jotter.core.SPEECH_RATE)
                recognizer.decode(stream)
                val result = recognizer.getResult(stream)
                timed?.addAll(timedWords(result.tokens, result.timestamps, offsetMs))
                return result.text.trim()
            } finally {
                stream.release()
            }
        }

        override fun close() = recognizer.release()
    }

    private var loaded: Model? = null
    private var users = 0
    private val keeping = AtomicInteger()

    /**
     * Runs [work] with the model. It takes about a gigabyte of memory, so there is only one: the live preview of a recording
     * and a transcription that runs at the same time share it, and the last one to finish releases it.
     */
    fun <T> withModel(context: Context, work: (Model) -> T): T {
        val model = synchronized(this) {
            check(installed(context)) { "The speech model is not downloaded" }
            (loaded ?: Model(folder(context)).also { loaded = it }).also { users++ }
        }
        try {
            return work(model)
        } finally {
            synchronized(this) {
                users--
                releaseUnused()
            }
        }
    }

    /**
     * For several recordings in a row: the model, once [work] needed it, stays loaded until its end. Loading takes seconds, for
     * a short recording longer than hearing it.
     */
    suspend fun <T> keepLoaded(work: suspend () -> T): T {
        keeping.incrementAndGet()
        try {
            return work()
        } finally {
            // Not on the main thread: the lock is held while a model is being loaded.
            withContext(NonCancellable + Dispatchers.IO) {
                synchronized(this@LocalSpeech) {
                    keeping.decrementAndGet()
                    releaseUnused()
                }
            }
        }
    }

    /** Call with the lock held. */
    private fun releaseUnused() {
        if (users > 0 || keeping.get() > 0) return
        loaded?.close()
        loaded = null
    }

    /** Whether the phone has the memory for the model right now: without it Android would end the app, and with it a recording. */
    fun fits(context: Context): Boolean {
        if (synchronized(this) { loaded != null }) return true
        val memory = ActivityManager.MemoryInfo().also { context.getSystemService(ActivityManager::class.java).getMemoryInfo(it) }
        return memory.availMem - memory.threshold > MEMORY
    }

    private const val MEMORY = 1_200_000_000L   // measured: 1.05 GB
    private val lock = Any()
    private val paused = PausedHearing()

    /**
     * The text of a whole decoded recording; a long one is heard in pieces and read from its file as it goes. [heard] gets all
     * the text so far after each piece. Only while the app is on screen: when it leaves, this ends within a piece with a
     * [LeftScreenException], and the next call with the same [key] (the content of the recording) goes on from there.
     */
    fun transcribe(context: Context, sound: PcmSource, key: String, timed: MutableList<TimedWord>? = null, heard: (String) -> Unit = {}): String = synchronized(lock) {
        fun stay() { if (!AppScreen.visible) throw LeftScreenException() }
        stay()   // before the model is loaded for nothing
        // Loading it while memory is short could end the app, and with it the recording that runs: that one comes first.
        while (Recorder.state.value.active && !fits(context)) { Thread.sleep(500); stay() }
        withModel(context) { model ->
            paused.hear(key, timed, goOn = { AppScreen.visible }, heard = heard, read = { take ->
                val pieces = SpeechPieces(take)
                val resampler = SpeechResampler(sound.sampleRate, sound.channels)
                sound.open().use { reader ->
                    val block = ShortArray(8192 * sound.channels)
                    while (true) {
                        val n = reader.read(block)
                        if (n <= 0) break
                        pieces.feed(resampler.feed(block, n))
                    }
                }
                pieces.finish()
            }) { piece, words, at -> model.hear(piece, words, at).also { android.util.Log.i("HEAR", "$at") } }
        }
    }
}
