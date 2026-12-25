package app.jotter.data

import app.jotter.R
import app.jotter.core.TranscriptSource
import app.jotter.core.Annotations
import app.jotter.core.ApiClient
import app.jotter.core.ApiProvider
import app.jotter.core.HeuristicTitle
import app.jotter.core.LongAudio
import app.jotter.core.NoteNaming
import app.jotter.core.PhantomText

sealed interface Outcome {
    /** The note now has a title name; [newBase] is its name without extension. */
    data class Renamed(val oldBase: String, val newBase: String) : Outcome
    data object DeletedNoSpeech : Outcome
}

class MissingKeyException : Exception("No API key set. Open the settings and enter the key of your provider.")

/** One recording through the cloud pipeline: transcribe, delete if there is no speech, title, rename, write the transcript. */
class Pipeline(private val context: android.content.Context, private val settings: JotterSettings, private val secrets: SecretStore) {
    private val endpoint = settings.endpoint(secrets, settings.provider)
    private val client by lazy { ApiClient(endpoint) }

    /**
     * Writes titles and repairs capitals. Null when its provider has no key yet: the recording then gets a plain title. With titles
     * from the provider switched off, the text goes to no other service than the one that made it.
     */
    private val textClient by lazy {
        val same = settings.textProvider == settings.provider
        when {
            same && settings.provider.texts -> client
            same || !settings.aiTitles -> null
            settings.textProvider == ApiProvider.CUSTOM && settings.customUrl.isBlank() -> null
            settings.textProvider != ApiProvider.CUSTOM && !secrets.hasKey(settings.textProvider) -> null
            else -> ApiClient(settings.endpoint(secrets, settings.textProvider))
        }
    }

    fun process(store: NoteStore, note: Note, allowDeleteWithoutSpeech: Boolean, renameToTitle: Boolean = true): Outcome {
        if (endpoint.key.isBlank() && !endpoint.baseUrl.contains("localhost")) throw MissingKeyException()
        // A recording the service does not take in one upload goes to it in pieces; the recording itself stays as it is.
        var text = Annotations.strip(
            if (store.sizeOf(note) <= settings.provider.maxUploadBytes) client.transcribe(store.readAudio(note), note.fileName, store.mimeOf(note), settings.language)
            else LongAudio.join(AudioEditor(context, store).inPieces(note, settings.provider.maxUploadBytes) { piece ->
                client.transcribe(piece.readBytes(), "part.m4a", "audio/mp4", settings.language)
            })
        )

        // A stock phrase the speech model invents for noise is no speech either, if the audio agrees.
        if (isNoSpeech(text) || (PhantomText.isStockPhrase(text) && !AudioEditor(context, store).hasSound(note))) {
            if (!allowDeleteWithoutSpeech || Stars(context).isStarred(note.baseName)) {
                SilentNotes(context).add(note)   // it stays: not sent again by itself until it changes
                throw IllegalStateException(context.getString(R.string.pipeline_no_speech, note.fileName))
            }
            if (settings.backupOriginals) store.backup(note)   // throws on failure: the original then stays
            store.delete(note)
            return Outcome.DeletedNoSpeech
        }

        textClient?.let { text = it.restore(text) }   // Whisper sometimes answers all lowercase without punctuation

        // What made the transcript, noted under the name the note ends up with.
        fun remember(name: String) = TranscriptSources(context).set(TranscriptSources.key(name, text.toByteArray(Charsets.UTF_8)),
            TranscriptSource(true, settings.provider.displayName, endpoint.transcribeModel.ifEmpty { "default" }), dirty = true)

        if (!renameToTitle) {
            store.writeTranscript(note.baseName, note.transcript, text)
            remember(note.baseName)
            return Outcome.Renamed(note.baseName, note.baseName)
        }

        val title = (if (settings.aiTitles) runCatching { textClient?.title(text) }.getOrNull() else null) ?: HeuristicTitle.generate(text)
        val others = store.existingBaseNames().filter { it != note.baseName }
        val newBase = NoteNaming.renamedFor(note.baseName, title, others, store.fallbackTime(note))

        // Transcript first: if the rename fails, the note keeps its old name but has a transcript.
        val transcriptFile = store.writeTranscript(note.baseName, note.transcript, text)
        remember(newBase)
        if (newBase == note.baseName) return Outcome.Renamed(note.baseName, newBase)
        val renamed = store.rename(note.copy(transcript = transcriptFile), newBase)
        if (!renamed) throw IllegalStateException(context.getString(R.string.pipeline_rename_refused, note.fileName))
        Stars(context).move(note.baseName, newBase)
        return Outcome.Renamed(note.baseName, newBase)
    }

    companion object {
        fun isNoSpeech(text: String) = Annotations.isNoSpeech(text)
    }
}
