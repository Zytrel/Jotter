package app.jotter.core

import kotlinx.coroutines.CancellationException

/** What a [ProcessingRun] has to know about a recording in the folder. */
interface RunNote {
    val baseName: String
    val fileName: String
    /** It has its title. */
    val named: Boolean
    val hasTranscript: Boolean
}

/** What became of one recording. */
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

/**
 * One run over the recordings that wait in the folder: audio edits, transcripts, and the titles a service still owes. The open app
 * and the background worker both go through it, one at a time; what differs between them is in their [Host], and only there.
 * The run begins with the folder just read. What came before (taking in what waits in the inbox) and what follows (the next run,
 * the retry, the Drive sync) is up to whoever starts it, from what the run says about itself.
 *
 * [leave]: recordings it does not touch, because they are still being written or the clean-up takes them next.
 */
class ProcessingRun<N : RunNote>(private val host: Host<N>, private val leave: Set<String> = emptySet()) {
    /** Transcribes and names recordings with the settings of this run. Blocks, except for [keepLoaded]. */
    interface Speech<N : RunNote> {
        val titles: TitleService
        /** The last recording was transcribed on the phone: what failed there does not get better with a connection. */
        val onPhone: Boolean
        /** Whether [note] can be transcribed at this moment. [cloudOnly]: not on the phone. [away]: the service cannot be reached. */
        fun canRun(note: N, cloudOnly: Boolean, away: Boolean = false): Boolean
        /**
         * Transcribes a recording and gives it its title. [listed]: as the run listed it, the folder can have changed since. [asked]: by
         * the user, who wants the present transcript replaced.
         */
        fun process(listed: N, allowDeleteWithoutSpeech: Boolean, renameToTitle: Boolean, asked: Boolean, cloudOnly: Boolean): Outcome
        /** The recordings that have only a plain title because the service gave none, without those in [leave]. */
        fun owedTitles(leave: Set<String>): List<N>
        /** Asks for the title [note] is owed; null when it got none. */
        fun giveTitle(note: N): Outcome.Renamed?
        /** A service did something: the waits for it start short again. */
        fun serviceWorks()
        /** For several recordings in a row: a speech model stays loaded until the end of [work]. */
        suspend fun <T> keepLoaded(work: suspend () -> T): T
        /** The work on a recording has ended, whatever came of it. Comes after everything that belongs to its new name was noted. */
        fun ended()
    }

    /** Where the run takes place: the open app, which shows it and does all of it, or the background worker. */
    interface Host<N : RunNote> {
        /** The recordings in the folder as it was last read; none when it cannot be read or another one was chosen meanwhile. */
        val notes: List<N>
        /** Reads the folder again. False when that fails: the run ends there. */
        suspend fun read(): Boolean
        suspend fun <T> blocking(work: () -> T): T

        val online: Boolean
        /** Whatever this run does is for a service: without a connection nothing is begun, also not on the phone. */
        val needsNetwork: Boolean
        /** The names of the files that are on Drive already; null while Drive is off. */
        suspend fun onDrive(): Set<String>?
        suspend fun syncDrive()

        /** The recordings whose audio [edit] would look at now, without those in [leave]. */
        suspend fun toEdit(leave: Set<String>): List<N>
        /** Applies the Processing settings to the audio of new recordings. True when one was changed. */
        suspend fun edit(leave: Set<String>): Boolean

        /** What transcribes in this run. Asked for after the audio edits: these can take minutes, and the settings may be others then. */
        fun speech(): Speech<N>
        /** Whether anything can be transcribed with the settings as they are. */
        val transcribes: Boolean
        /** Not on the phone, whatever the settings say. */
        fun cloudOnly(note: N): Boolean
        /** [open] without those in which the service found no speech before: they are not sent again. */
        fun withSpeech(open: List<N>): List<N>
        /** Whether the titles a service still owes are asked for in this run. */
        val asksForTitles: Boolean

        /** A recording got its title. Comes before [done]. */
        fun renamed(from: String, to: String)
        fun done(note: N, outcome: Outcome, asked: Boolean)
        fun failed(note: N, why: Exception)
        /** The title [note] is owed could not be written. */
        fun untitled(note: N, why: Exception)

        // For whoever shows the run.

        /** Recording [at] (from 0) of [of] is next. */
        fun working(at: Int, of: Int) {}
        fun begins(note: N) {}
        /** Comes after every [begins], whatever came of it. */
        fun ended() {}
        /** All recordings had their turn. Not called when there were none. */
        suspend fun transcribed() {}
        /** The same for the titles that were owed; [given]: at least one recording got its title. */
        suspend fun titled(given: Boolean) {}
    }

    /** A recording that is stored while this run is busy belongs to the next one ([missed]). */
    private val scope = RunScope(host.notes.map { it.baseName })

    val speech by lazy { host.speech() }

    /** Drive was synced in this run. */
    var looked = false
        private set

    /** Something was done that has to go to Drive. */
    var worked = false
        private set

    /** Nothing was begun for want of a connection ([Host.needsNetwork]). */
    var offline = false
        private set

    /** The service is only away for the moment, and recordings or titles wait for it: why. */
    var failure: CloudFailure? = null
        private set

    /** A new recording is in the folder that this run did not take: a look at Drive brought it, or another app stored it. */
    val missed get() = host.notes.any { !scope.covers(it.baseName, it.named) }

    /** False when the folder could not be read any more. */
    suspend fun run(): Boolean {
        if (!lookAtDrive(host.toEdit(leave))) return false
        if (host.edit(leave)) worked = true

        val speech = speech   // made on this thread, not in Host.blocking
        // Listed before the recordings are transcribed: for those of this run the service has just been asked then.
        val untitled = if (host.asksForTitles && host.notes.isNotEmpty()) host.blocking { speech.owedTitles(leave) } else emptyList()
        var open = open()
        val before = looked
        if (!lookAtDrive(open)) return false
        if (looked != before) open = open()
        if (host.needsNetwork && open.size + untitled.size > 0 && !host.online) {
            offline = true
            failure = CloudFailure.Offline
            return true
        }
        transcribe(open)
        if (!giveTitles(untitled)) return false
        if (failure == null) failure = speech.titles.failure?.takeIf { it.passes }
        return true
    }

    /**
     * A recording that went to Drive unfinished (its transcription or its audio edits had to wait) may have been finished by another
     * device meanwhile: look there before it is its turn, so that nothing is done twice or left with two names. Once in a run, and
     * only for what is [next]: the look is a whole sync and sends new recordings up as they are, so those come first.
     * False when the folder could not be read after it.
     */
    private suspend fun lookAtDrive(next: List<N>): Boolean {
        if (looked || next.isEmpty() || !host.online) return true
        val known = host.onDrive() ?: return true
        if (next.none { it.fileName in known }) return true
        host.syncDrive()
        looked = true
        return host.read()
    }

    /** The recordings without transcript or title that can be transcribed now. */
    private suspend fun open(): List<N> {
        // Without a list nothing may be concluded from it: what is known about the recordings would be dropped (Host.withSpeech).
        if (!host.transcribes || host.notes.isEmpty()) return emptyList()
        val open = host.withSpeech(host.notes.filter { (!it.named || !it.hasTranscript) && it.baseName !in leave && scope.covers(it.baseName, it.named) })
        return if (open.isEmpty()) open else host.blocking { open.filter { speech.canRun(it, host.cloudOnly(it)) } }
    }

    private suspend fun transcribe(open: List<N>) {
        if (open.isEmpty()) return
        var away = false   // the service cannot be reached: what goes there waits for the retry
        val outage = OutageWatch()
        speech.keepLoaded {
            for ((i, note) in open.withIndex()) {
                // Asked again for each one: when the app has left the screen meanwhile, the one on the phone that was begun is
                // finished, but no other is started.
                if (!host.blocking { speech.canRun(note, host.cloudOnly(note), away) }) continue
                host.working(i, open.size)
                val why = transcribe(note)
                if (why?.passes == true) failure = why
                if (!speech.onPhone && outage.endsRun(why)) {
                    if (host.needsNetwork) break
                    away = true
                }
            }
        }
        host.transcribed()
    }

    /** One recording, in a run or because the user [asked] for it. Returns why the service could not be used, or null. */
    suspend fun transcribe(note: N, asked: Boolean = false): CloudFailure? {
        val speech = speech   // made on this thread, not in Host.blocking
        host.begins(note)
        try {
            val outcome = host.blocking {
                speech.process(note, allowDeleteWithoutSpeech = !asked && !note.named, renameToTitle = asked || !note.named, asked, host.cloudOnly(note))
            }
            if (outcome == Outcome.Deferred) return null
            worked = true
            if (serviceWorked(outcome)) speech.serviceWorks()
            if (outcome is Outcome.Renamed && outcome.newBase != outcome.oldBase) host.renamed(outcome.oldBase, outcome.newBase)
            host.done(note, outcome, asked)
            return null
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            // A service refusal writes nothing. A local error can come after the transcript was saved (e.g. rename refused).
            if (e !is ApiException) worked = true
            host.failed(note, e)
            // Nothing that failed on the phone itself gets better with a connection.
            return if (speech.onPhone) null else CloudFailure.of(e)
        } finally {
            host.ended()
            speech.ended()
        }
    }

    private fun serviceWorked(outcome: Outcome) =
        if (speech.onPhone) speech.titles.answered && speech.titles.failure == null
        else outcome is Outcome.Renamed || outcome == Outcome.DeletedNoSpeech

    /** The titles the service still owes. One that is gone or got its title meanwhile is left out by [Speech.giveTitle]. */
    private suspend fun giveTitles(untitled: List<N>): Boolean {
        if (untitled.isEmpty()) return true
        if (!host.online) {
            failure = CloudFailure.Offline
            return true
        }
        if (!speech.titles.stopped && !lookAtDrive(untitled)) return false
        if (host.notes.isEmpty() || speech.titles.stopped) return true
        // Keep the original queue, but a sync may have replaced a transcript (and its document handle) under the same name.
        val refreshed = if (looked) host.notes.associateBy { it.fileName } else null
        var given = false
        for (listed in untitled) {
            if (speech.titles.stopped) break
            val note = if (refreshed == null) listed else refreshed[listed.fileName]?.takeIf { it.hasTranscript } ?: continue
            val named = try {
                host.blocking { speech.giveTitle(note) }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                host.untitled(note, e)
                null
            } ?: continue
            if (named.oldBase != named.newBase) host.renamed(named.oldBase, named.newBase)
            speech.serviceWorks()
            given = true
        }
        if (given) worked = true
        host.titled(given)
        return true
    }
}
