package app.jotter.core

import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.IOException
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

/** One file of a model: what it must be, byte for byte. */
data class ModelFile(val name: String, val size: Long, val sha256: String)

/**
 * The on-device speech model: NVIDIA Parakeet TDT 0.6b v3 (CC-BY-4.0) as converted for sherpa-onnx. It comes from a fixed
 * revision and every file is checked against its SHA-256, so what is loaded into native code is what was tested.
 */
object SpeechModel {
    const val NAME = "Parakeet v3"
    const val BASE_URL = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/1b9656b62082e659d631466eedad15e7fa75b2e0/"

    val FILES = listOf(
        ModelFile("encoder.int8.onnx", 653_312_901, "75746d7d8c3c386eb12e4a853f97bc821c577f2635aba078777ed3466c5dfd2f"),
        ModelFile("decoder.int8.onnx", 11_845_274, "0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5"),
        ModelFile("joiner.int8.onnx", 6_355_277, "cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98"),
        ModelFile("tokens.txt", 93_939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d"),
    )
}

/** Downloads model files, going on where an earlier try stopped. A file only gets its name once its checksum is right. */
class ModelDownload(
    private val files: List<ModelFile> = SpeechModel.FILES,
    private val baseUrl: String = SpeechModel.BASE_URL,
    private val http: OkHttpClient = OkHttpClient.Builder().readTimeout(2, TimeUnit.MINUTES).build(),
) {
    val totalBytes get() = files.sumOf { it.size }

    fun installed(dir: File) = files.all { File(dir, it.name).length() == it.size }

    /** [progress] gets the bytes there are of all files. */
    fun run(dir: File, cancelled: () -> Boolean = { false }, progress: (Long) -> Unit = {}) {
        if (!dir.isDirectory && !dir.mkdirs()) throw IOException("Cannot create the model folder")
        var done = 0L
        for (file in files) {
            val target = File(dir, file.name)
            if (target.length() != file.size) fetch(file, target, cancelled) { progress(done + it) }
            done += file.size
            progress(done)
        }
    }

    private fun fetch(file: ModelFile, target: File, cancelled: () -> Boolean, progress: (Long) -> Unit) {
        val part = File(target.path + ".part")
        if (part.length() > file.size) part.delete()
        if (part.length() < file.size) {
            val have = part.length()
            val request = Request.Builder().url(baseUrl + file.name).apply { if (have > 0) header("Range", "bytes=$have-") }.build()
            http.newCall(request).execute().use { response ->
                if (!response.isSuccessful) throw IOException("Download failed: HTTP ${response.code}")
                val append = response.code == 206
                var there = if (append) have else 0L
                FileOutputStream(part, append).use { out ->
                    val input = response.body!!.byteStream()
                    val buffer = ByteArray(1 shl 16)
                    while (true) {
                        if (cancelled()) throw IOException("Download cancelled")
                        val n = input.read(buffer)
                        if (n < 0) break
                        there += n
                        if (there > file.size) throw IOException("Download failed: ${file.name} is larger than expected")
                        out.write(buffer, 0, n)
                        progress(there)
                    }
                }
            }
        }
        if (part.length() != file.size) throw IOException("Download failed: ${file.name} is incomplete")
        if (sha256(part) != file.sha256) {
            part.delete()
            throw IOException("Download failed: the checksum of ${file.name} is wrong")
        }
        target.delete()
        if (!part.renameTo(target)) throw IOException("Cannot save ${file.name}")
    }

    private fun sha256(file: File): String {
        val digest = MessageDigest.getInstance("SHA-256")
        FileInputStream(file).use { input ->
            val buffer = ByteArray(1 shl 16)
            while (true) {
                val n = input.read(buffer)
                if (n < 0) break
                digest.update(buffer, 0, n)
            }
        }
        return digest.digest().joinToString("") { "%02x".format(it) }
    }
}
