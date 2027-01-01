package app.jotter.data

import app.jotter.core.AudioAnalyzer
import app.jotter.core.Pauses
import app.jotter.AppScreen
import app.jotter.R
import app.jotter.core.TranscriptSource
import app.jotter.core.Annotations
import app.jotter.core.ApiClient
import app.jotter.core.ApiProvider
import app.jotter.core.CloudTitles
import app.jotter.core.HeuristicTitle
import app.jotter.core.LongAudio
import app.jotter.core.NoteNaming
import app.jotter.core.OwedTitle
import app.jotter.core.PhantomText
import app.jotter.core.SpeechModel
import app.jotter.core.SpeechRoute
import app.jotter.speech.DraftTranscript
import app.jotter.speech.LocalSpeech

sealed interface Outcome {
    /** The note now has a title name; [newBase] is its name without extension. */
    data class Renamed(val oldBase: String, val newBase: String) : Outcome
    data object DeletedNoSpeech : Outcome
    /** The recording was deleted while it was transcribed: nothing was written. */
    data object Gone : Outcome
    /** Local work now belongs to the next foreground run. */
    data object Deferred : Outcome
    /** Its audio or its transcript changed meanwhile: nothing was written. [open]: it still has no transcript, so it needs another run. */
    data class Changed(val open: Boolean) : Outcome
}

class MissingKeyException : Exception("No API key set. Open the settings and enter the key of your provider.")

/** Transcription on the phone is chosen but the model is not downloaded. */
class MissingModelException : Exception("The speech model is not downloaded. Open the settings to download it.")

/**
 * One recording through the pipeline, on the phone or with a cloud service: transcribe, delete if there is no speech, title,
 * rename, write the transcript. Whoever runs it calls [DraftTranscript.end] after each recording.
 * [cloudReady]: the service that transcribes can be used; without more knowledge, when it has a key (an own server: an address).
 */
class Pipeline(
    private val context: android.content.Context,
    private val settings: JotterSettings,
    private val secrets: SecretStore,
    private val cloudReady: Boolean = settings.cloud.cloudSpeech &&
        if (settings.provider == ApiProvider.CUSTOM) settings.customUrl.isNotBlank() else secrets.hasKey(settings.provider),
) {
    private val cloud = settings.cloud
    private val lengths by lazy { AudioInfoCache(context) }

    /** The last recording was transcribed on the phone: what failed there does not get better with a connection. */
    var onPhone = false
        private set

    /** After [process]: a service did something, so waits for it start short again. */
    fun serviceWorked(outcome: Outcome) = if (onPhone) titles.answered && titles.failure == null else outcome is Outcome.Renamed || outcome == Outcome.DeletedNoSpeech

    /**
     * Whether the transcription of [note] can begin at this moment: with a cloud service always, with the speech model on the
     * phone while the app is on screen (in the background it would take the battery and a gigabyte of memory from the app in
     * front), and off screen only as [early] says. One that has begun is finished in the background.
     */
    fun canRun(note: Note, cloudOnly: Boolean, away: Boolean = false): Boolean {
        val route = route(note)
        return canStart(note, route, cloudOnly) && !(away && route == SpeechRoute.Cloud)
    }

    /** [visible]: the app is on screen, read once by whoever decides more by it. */
    private fun canStart(note: Note, route: SpeechRoute, cloudOnly: Boolean, visible: Boolean = AppScreen.visible) =
        route.canStart(visible, cloudOnly, early = !visible && route == SpeechRoute.Phone && early(note))

    /** A short recording whose title a service writes: transcribed on the phone off screen too, if there is the memory for the model. */
    private fun early(note: Note) = cloud.titles && !titles.stopped && cloud.early(length(note)) && LocalSpeech.fits(context)

    private fun length(note: Note) = (lengths.cached(note) ?: run { lengths.read(note); lengths.cached(note) })?.durationMs

    /** Where [note] is transcribed now. Reads its length when that decides: call on a background dispatcher. */
    fun route(note: Note): SpeechRoute = cloud.route(if (cloud.longOnly) length(note) else null, cloudReady, LocalSpeech.installed(context))

    /** Read when a recording goes to the service: the key is not needed to list the recordings. */
    private val endpoint by lazy { settings.endpoint(secrets, settings.provider) }
    private val client by lazy { ApiClient(endpoint) }

    private val titleEndpoint by lazy { settings.endpoint(secrets, settings.textProvider) }
    private val saved by lazy { SettingsStore(context) }

    /** A run can outlive a change of folder, model, key or permission to send transcripts. */
    private fun titlesCurrent(now: JotterSettings = saved.load()): Boolean {
        if (!cloud.titles || !now.cloud.titles || now.folderUri != settings.folderUri) return false
        return titleEndpoint.sameTitleService(now.endpoint(secrets, now.textProvider))
    }

    /** Writes titles. Null when they do not come from a service, or its provider has no key yet: the recording then gets a plain title. */
    private val titleClient by lazy {
        when {
            !cloud.titles -> null
            settings.textProvider == ApiProvider.CUSTOM && settings.customUrl.isBlank() -> null
            settings.textProvider != ApiProvider.CUSTOM && !secrets.hasKey(settings.textProvider) -> null
            else -> ApiClient(titleEndpoint)
        }
    }

    /** The titles of this run; what the service could not name now is owed ([NoteStore.owedTitles]). */
    val titles = CloudTitles { titleClient }

    /**
     * Repairs capitals in a transcript of the service. With titles from the cloud switched off, the text goes to no other service
     * than the one that made it.
     */
    private val repairClient by lazy { if (settings.provider.texts && (!cloud.titles || settings.textProvider == settings.provider)) client else titleClient }

    /**
     * [listed]: the recording as the run listed it. It can get another name while it waits or is transcribed: the transcript goes
     * to the name it has then, and a title given meanwhile stays. [asked]: by the user, who wants the present transcript replaced;
     * a run by itself leaves one alone that came since the listing.
     */
    fun process(
        store: NoteStore, listed: Note, allowDeleteWithoutSpeech: Boolean, renameToTitle: Boolean = true,
        asked: Boolean = false, cloudOnly: Boolean = false,
    ): Outcome {
        val initial = store.list()
        val before = initial.map { it.baseName }
        // Nothing was heard yet: newer audio than in the listing is simply what gets transcribed.
        val note = store.current(listed, notes = initial) ?: return Outcome.Gone
        if (!asked && note.transcriptStamp != listed.transcriptStamp) return Outcome.Changed(open = note.transcript == null)
        val previousText = note.transcript?.let { store.readTranscriptOrNull(note) ?: error("Cannot read transcript") }
        // Follow a rename, but never commit an old answer over new audio or text.
        var lost: Outcome = Outcome.Gone
        fun unchanged(previous: Note, notes: List<Note> = store.list()): Note? {
            val now = store.current(previous, before, notes)
            if (now != null && previous.version.canCommit(now.version) &&
                (previousText == null || store.readTranscriptOrNull(now) == previousText)) return now
            lost = if (now == null) Outcome.Gone else Outcome.Changed(open = now.transcript == null)
            return null
        }
        fun titled(now: Note) = NoteNaming.titledSince(listed.baseName, now.baseName)

        val route = route(note)
        onPhone = route == SpeechRoute.Phone
        // Looking up the current file and its duration can take time. The screen or the route may have changed.
        val visible = AppScreen.visible
        if (!asked && !canStart(note, route, cloudOnly, visible)) return Outcome.Deferred
        var owedDigest: String? = null
        // Off screen the audio edits come after the transcription, when the app is opened (see [OwedEdits]). On screen they came before.
        val checkEdits = !asked && (route == SpeechRoute.Cloud || !visible) &&
            !listed.named && settings.editsAudio && AudioEditor.editable(note) && !AudioEditor(context, store).seen(note)
        val rememberAudio: ((String) -> Unit)? = if (!checkEdits) null else { digest ->
            if (AudioEdits(context).get(digest) == null) owedDigest = digest
        }
        var text = when (route) {
            SpeechRoute.Phone -> onPhone(store, note, rememberAudio)
            // Use the bytes already being uploaded, not a second copy of whatever is in the folder after the request.
            SpeechRoute.Cloud -> Annotations.strip(inCloud(store, note, rememberAudio))
            // Both ways may be missing: say what this recording is meant for.
            SpeechRoute.Wait -> throw if (cloud.cloudSpeech && (!cloud.longOnly || cloud.goesOnline(lengths.cached(note)?.durationMs))) MissingKeyException() else MissingModelException()
        }

        // A stock phrase the speech model invents for noise is no speech either, if the audio agrees.
        val heard = unchanged(note) ?: return lost
        val hasSound by lazy { AudioEditor(context, store).hasSound(heard) }
        if (isNoSpeech(text) || (PhantomText.isStockPhrase(text) && !hasSound)) {
            // The model on the phone finding no words is not enough to delete a recording with sound in it.
            val sound = allowDeleteWithoutSpeech && onPhone && hasSound
            return synchronized(NoteStore.NAMING) {
                val now = unchanged(heard) ?: return lost
                if (!allowDeleteWithoutSpeech || sound || titled(now) || Stars(context).isStarred(now.baseName)) {
                    store.silent.add(now)   // it stays: not sent again by itself until it changes
                    throw IllegalStateException(context.getString(R.string.pipeline_no_speech, now.fileName))
                }
                if (settings.backupOriginals) store.backup(now)   // throws on failure: the original then stays
                store.delete(now)
                Outcome.DeletedNoSpeech
            }
        }

        // Whisper sometimes answers all lowercase without punctuation; the model on the phone writes both itself.
        if (!onPhone && (settings.textProvider == settings.provider || !cloud.titles || titlesCurrent())) {
            repairClient?.let { text = it.restore(text) }
        }

        // What made the transcript, noted under the name the note ends up with.
        fun remember(name: String) = TranscriptSources(context).set(TranscriptSources.key(name, text.toByteArray(Charsets.UTF_8)),
            if (onPhone) TranscriptSource(false, "CPU", SpeechModel.NAME)
            else TranscriptSource(true, settings.provider.displayName, endpoint.transcribeModel.ifEmpty { "default" }), dirty = true)

        // Asked for before the names are held: a service can take its time.
        val naming = renameToTitle && !titled(heard)
        val reply = if (naming && cloud.titles && titlesCurrent())
            titles.ask(text) { store.owedTitles.othersRefused(heard.fileName) } else null

        return synchronized(NoteStore.NAMING) {
            val others = mutableSetOf<String>()
            val notes = store.list(others)
            val now = unchanged(heard, notes) ?: return lost
            val nameIt = naming && !titled(now)
            val answer = if (!nameIt || !cloud.titles) null else {
                val latest = saved.load()
                when {
                    !latest.cloud.titles -> null
                    reply != null && titlesCurrent(latest) -> reply.also { learnFrom(it, store) }
                    else -> CloudTitles.Answer.Later(OwedTitle(OwedTitle.Why.Away))
                }
            }
            val title = when {
                !nameIt -> null
                answer is CloudTitles.Answer.Title -> answer.text
                // Transcribed once more: keep the name until a replacement is ready.
                answer is CloudTitles.Answer.Later && heard.named -> null
                else -> HeuristicTitle.generate(text)
            }
            val newBase = if (title == null) now.baseName else {
                others.remove(now.baseName.lowercase())
                NoteNaming.renamedFor(now.baseName, title, others, store.fallbackTime(now))
            }
            // Transcript first: if the rename fails, the note keeps its old name but has a transcript.
            val transcriptFile = store.writeTranscript(now.baseName, now.transcript, text)
            owedDigest?.let { store.owed.add(now, it) }
            if (newBase != now.baseName) {
                if (!store.rename(now.copy(transcript = transcriptFile), newBase)) {
                    remember(now.baseName)
                    throw IllegalStateException(context.getString(R.string.pipeline_rename_refused, now.fileName))
                }
                Stars(context).move(now.baseName, newBase)
            }
            remember(newBase)
            if (nameIt) store.owedTitles["$newBase.${now.extension}"] = (answer as? CloudTitles.Answer.Later)?.owed
            if (answer is CloudTitles.Answer.Title) rememberTitle(newBase)
            Outcome.Renamed(now.baseName, newBase)
        }
    }

    /**
     * The recordings in the folder now that are still owed a title by the service, without those in [leave]; none while it cannot be
     * asked. With titles from the cloud switched off nothing is owed any more.
     */
    fun owedTitles(store: NoteStore, leave: Set<String> = emptySet()): List<Note> {
        if (!cloud.titles) {
            if (!saved.load().cloud.titles) store.owedTitles.clear()
            return emptyList()
        }
        if (store.owedTitles.nothingWaits || titles.stopped) return emptyList()
        // While no name changes: a recording that is being renamed must not count as gone.
        val notes = synchronized(NoteStore.NAMING) { store.list().also { all -> store.owedTitles.keepOnly(all.asSequence().map { it.fileName }) } }
        val waiting = notes.filter { it.transcript != null && it.baseName !in leave && store.owedTitles[it.fileName]?.givenUp == false }
        // Only one is tried then, and a recording that is refused for its own sake must not stand ahead of the others every time.
        return if (store.owedTitles.settingsWrong) waiting.shuffled() else waiting
    }

    /** The service answered in this run and the waiting ones know it: from then on [CloudTitles] counts a refusal against its recording right away. */
    private var confirmed = false

    /** What an answer for one recording says about the others that wait. */
    private fun learnFrom(answer: CloudTitles.Answer, store: NoteStore) {
        if (answer !is CloudTitles.Answer.Later) {
            if (!confirmed) store.owedTitles.changeAll { serviceWorks() }
            confirmed = true
        } else if (answer.owed.why == OwedTitle.Why.Settings) store.owedTitles.changeAll { settingsWrong() }
    }

    /**
     * Asks for the title [note] is owed, from its transcript as it is now. Null when nothing was written: the service gave no
     * title, or the note, its words or the settings of the service changed while it was asked (the title then stays owed). A
     * title that is the name the note has counts as given: which model wrote it is noted all the same.
     */
    fun giveTitle(store: NoteStore, note: Note): Outcome.Renamed? {
        val owed = store.owedTitles[note.fileName]?.takeUnless { it.givenUp } ?: return null
        if (!titlesCurrent()) return null   // before the transcript is read: after a change of the settings that holds for every one that waits
        val text = store.readTranscriptOrNull(note) ?: return null
        val answer = if (text.isBlank()) CloudTitles.Answer.Unusable else titles.ask(text, owed) { store.owedTitles.othersRefused(note.fileName) }
        return synchronized(NoteStore.NAMING) {
            val others = mutableSetOf<String>()
            val notes = store.list(others)
            val now = notes.firstOrNull { it.fileName == note.fileName } ?: return null
            // Asked with other settings than those that count now: neither its title nor its refusal says anything about them.
            if (store.owedTitles[now.fileName] != owed || !titlesCurrent()) return null
            // Other words than the service got: the title stays owed and is made from those.
            if (!note.version.canApplyTitle(now.version, text, store.readTranscriptOrNull(now))) return null
            if (answer !is CloudTitles.Answer.Title) {
                store.owedTitles[now.fileName] = (answer as? CloudTitles.Answer.Later)?.owed
                if (text.isNotBlank()) learnFrom(answer, store)
                return null
            }
            learnFrom(answer, store)
            others.remove(now.baseName.lowercase())
            val newBase = NoteNaming.renamedFor(now.baseName, answer.text, others, store.fallbackTime(now))
            if (newBase != now.baseName && !store.rename(now, newBase)) {
                // The folder did not take the name: the title stays owed and is asked for again, but not for ever.
                android.util.Log.w("Jotter", "Renaming ${now.fileName} to its title was refused")
                store.owedTitles[now.fileName] = OwedTitle(OwedTitle.Why.Away, owed.refusals + owed.alone + 1)
                return null
            }
            store.owedTitles[now.fileName] = null
            rememberTitle(newBase)
            if (newBase != now.baseName) Stars(context).move(now.baseName, newBase)
            Outcome.Renamed(now.baseName, newBase)
        }
    }

    /** The service wrote the title in [name]. Only for those: the plain one is the first words, and one given by the user is theirs. */
    private fun rememberTitle(name: String) = TranscriptSources(context, titles = true).set(TranscriptSource.titleKey(name),
        TranscriptSource(true, settings.textProvider.displayName, titleEndpoint.textModel.ifEmpty { "default" }), dirty = true)

    /** [rememberAudio] gets the digest of the audio when that is still to be edited: the times of the words would not fit it then and are not kept. */
    private fun onPhone(store: NoteStore, note: Note, rememberAudio: ((String) -> Unit)?): String {
        if (!LocalSpeech.installed(context)) throw MissingModelException()
        DraftTranscript.begin(note.baseName)
        val words = mutableListOf<app.jotter.core.TimedWord>()
        val text = AudioEditor(context, store).withSound(note, rememberAudio) { sound ->
            val heard = LocalSpeech.transcribe(context, sound, words) { DraftTranscript.heard(Annotations.strip(it)) }
            // The paragraphs come after the clean-up, which makes one line of everything.
            Pauses.paragraphs(Annotations.strip(heard), words, Pauses.find(AudioAnalyzer.levels(sound)))
        }
        if (rememberAudio == null) Timings.write(context, text, words)
        return text
    }

    private fun inCloud(store: NoteStore, note: Note, rememberAudio: ((String) -> Unit)?): String {
        if (endpoint.key.isBlank() && !endpoint.baseUrl.contains("localhost")) throw MissingKeyException()
        // A recording the service does not take in one upload goes to it in pieces; the recording itself stays as it is.
        if (store.sizeOf(note) <= settings.provider.maxUploadBytes) {
            val audio = store.readAudio(note)
            rememberAudio?.invoke(AudioEdits.sha256(audio.inputStream()))
            return client.transcribe(audio, note.fileName, store.mimeOf(note), settings.language)
        }
        return LongAudio.join(AudioEditor(context, store).inPieces(note, settings.provider.maxUploadBytes, rememberAudio) { piece ->
            client.transcribe(piece.readBytes(), "part.m4a", "audio/mp4", settings.language)
        })
    }

    companion object {
        fun isNoSpeech(text: String) = Annotations.isNoSpeech(text)
    }
}
