package app.jotter.data

import app.jotter.core.AudioAnalyzer
import app.jotter.core.Pauses
import app.jotter.R
import app.jotter.core.TranscriptSource
import app.jotter.core.Annotations
import app.jotter.core.ApiClient
import app.jotter.core.ApiProvider
import app.jotter.core.HeuristicTitle
import app.jotter.core.LongAudio
import app.jotter.core.NoteNaming
import app.jotter.core.PhantomText
import app.jotter.core.SpeechModel
import app.jotter.speech.DraftTranscript
import app.jotter.speech.LocalSpeech

sealed interface Outcome {
    /** The note now has a title name; [newBase] is its name without extension. */
    data class Renamed(val oldBase: String, val newBase: String) : Outcome
    data object DeletedNoSpeech : Outcome
    /** The recording was deleted while it was transcribed: nothing was written. */
    data object Gone : Outcome
}

class MissingKeyException : Exception("No API key set. Open the settings and enter the key of your provider.")

/** Transcription on the phone is chosen but the model is not downloaded. */
class MissingModelException : Exception("The speech model is not downloaded. Open the settings to download it.")

/**
 * One recording through the pipeline, on the phone or with a cloud service: transcribe, delete if there is no speech, title,
 * rename, write the transcript. Whoever runs it calls [DraftTranscript.end] after each recording.
 */
class Pipeline(private val context: android.content.Context, private val settings: JotterSettings, private val secrets: SecretStore) {
    private val endpoint = settings.endpoint(secrets, settings.provider)
    private val client by lazy { ApiClient(endpoint) }

    /**
     * Writes titles and repairs capitals. Null when its provider has no key yet: the recording then gets a plain title. With titles
     * from the provider switched off, the text goes to no other service than the one that made it.
     */
    private val textClient by lazy {
        // Transcribed on the phone: a service only gets the text, and only when the cloud service is switched on.
        val same = !settings.onDevice && settings.textProvider == settings.provider
        when {
            settings.onDevice && !(settings.useCloud && settings.aiTitles) -> null
            same && settings.provider.texts -> client
            same || !settings.aiTitles -> null
            settings.textProvider == ApiProvider.CUSTOM && settings.customUrl.isBlank() -> null
            settings.textProvider != ApiProvider.CUSTOM && !secrets.hasKey(settings.textProvider) -> null
            else -> ApiClient(settings.endpoint(secrets, settings.textProvider))
        }
    }

    /**
     * [listed]: the recording as the run listed it. It can get another name while it waits or is transcribed: the transcript goes
     * to the name it has then, and a title given meanwhile stays.
     */
    fun process(store: NoteStore, listed: Note, allowDeleteWithoutSpeech: Boolean, renameToTitle: Boolean = true): Outcome {
        val before = store.existingBaseNames()
        val note = store.current(listed) ?: return Outcome.Gone
        fun titled(now: Note) = NoteNaming.titledSince(listed.baseName, now.baseName)

        var text = if (settings.onDevice) onPhone(store, note) else Annotations.strip(inCloud(store, note))

        // A stock phrase the speech model invents for noise is no speech either, if the audio agrees.
        val heard = store.current(note, before) ?: return Outcome.Gone
        if (isNoSpeech(text) || (PhantomText.isStockPhrase(text) && !AudioEditor(context, store).hasSound(heard))) {
            // The model on the phone finding no words is not enough to delete a recording with sound in it.
            val sound = allowDeleteWithoutSpeech && settings.onDevice && AudioEditor(context, store).hasSound(heard)
            return synchronized(NoteStore.NAMING) {
                val now = store.current(heard, before) ?: return Outcome.Gone
                if (!allowDeleteWithoutSpeech || sound || titled(now) || Stars(context).isStarred(now.baseName)) {
                    SilentNotes(context).add(now)   // it stays: not sent again by itself until it changes
                    throw IllegalStateException(context.getString(R.string.pipeline_no_speech, now.fileName))
                }
                if (settings.backupOriginals) store.backup(now)   // throws on failure: the original then stays
                store.delete(now)
                Outcome.DeletedNoSpeech
            }
        }

        // Whisper sometimes answers all lowercase without punctuation; the model on the phone writes both itself.
        if (!settings.onDevice) textClient?.let { text = it.restore(text) }

        // What made the transcript, noted under the name the note ends up with.
        fun remember(name: String) = TranscriptSources(context).set(TranscriptSources.key(name, text.toByteArray(Charsets.UTF_8)),
            if (settings.onDevice) TranscriptSource(false, "CPU", SpeechModel.NAME)
            else TranscriptSource(true, settings.provider.displayName, endpoint.transcribeModel.ifEmpty { "default" }), dirty = true)

        // Asked for before the names are held: a service can take its time.
        val title = if (!renameToTitle || titled(heard)) null
            else (if (settings.aiTitles) runCatching { textClient?.title(text) }.getOrNull() else null) ?: HeuristicTitle.generate(text)

        return synchronized(NoteStore.NAMING) {
            val now = store.current(heard, before) ?: return Outcome.Gone
            val newBase = if (title == null || titled(now)) now.baseName else {
                val others = store.existingBaseNames().filter { it != now.baseName }
                NoteNaming.renamedFor(now.baseName, title, others, store.fallbackTime(now))
            }
            // Transcript first: if the rename fails, the note keeps its old name but has a transcript.
            val transcriptFile = store.writeTranscript(now.baseName, now.transcript, text)
            remember(newBase)
            if (newBase == now.baseName) return Outcome.Renamed(now.baseName, newBase)
            val renamed = store.rename(now.copy(transcript = transcriptFile), newBase)
            if (!renamed) throw IllegalStateException(context.getString(R.string.pipeline_rename_refused, now.fileName))
            Stars(context).move(now.baseName, newBase)
            Outcome.Renamed(now.baseName, newBase)
        }
    }

    private fun onPhone(store: NoteStore, note: Note): String {
        if (!LocalSpeech.installed(context)) throw MissingModelException()
        DraftTranscript.begin(note.baseName)
        val words = mutableListOf<app.jotter.core.TimedWord>()
        val text = AudioEditor(context, store).withSound(note) { sound ->
            val heard = LocalSpeech.transcribe(context, sound, words) { DraftTranscript.heard(Annotations.strip(it)) }
            // The paragraphs come after the clean-up, which makes one line of everything.
            Pauses.paragraphs(Annotations.strip(heard), words, Pauses.find(AudioAnalyzer.levels(sound)))
        }
        Timings.write(context, text, words)
        return text
    }

    private fun inCloud(store: NoteStore, note: Note): String {
        if (endpoint.key.isBlank() && !endpoint.baseUrl.contains("localhost")) throw MissingKeyException()
        // A recording the service does not take in one upload goes to it in pieces; the recording itself stays as it is.
        return if (store.sizeOf(note) <= settings.provider.maxUploadBytes) client.transcribe(store.readAudio(note), note.fileName, store.mimeOf(note), settings.language)
        else LongAudio.join(AudioEditor(context, store).inPieces(note, settings.provider.maxUploadBytes) { piece ->
            client.transcribe(piece.readBytes(), "part.m4a", "audio/mp4", settings.language)
        })
    }

    companion object {
        fun isNoSpeech(text: String) = Annotations.isNoSpeech(text)
    }
}
