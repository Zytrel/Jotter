package app.jotter.speech

import android.content.Context
import android.os.Build
import app.jotter.core.ModelDownload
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
import java.io.File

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

    private val lock = Any()

    /** The text of a whole decoded recording; a long one is heard in pieces and read from its file as it goes. */
    fun transcribe(context: Context, sound: PcmSource, timed: MutableList<TimedWord>? = null): String = synchronized(lock) {
        check(installed(context)) { "The speech model is not downloaded" }
        Model(folder(context)).use { model ->
            val text = StringBuilder()
            var heard = 0L   // samples before the piece: the pieces follow one another without gaps
            val pieces = SpeechPieces { piece ->
                val at = (heard * 1000 / app.jotter.core.SPEECH_RATE).toInt()
                heard += piece.size
                model.hear(piece, timed, at).takeIf { it.isNotEmpty() }?.let { text.append(it).append(' ') }
            }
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
            text.toString().trim()
        }
    }
}
