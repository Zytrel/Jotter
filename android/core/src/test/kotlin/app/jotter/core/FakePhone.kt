package app.jotter.core

import java.net.UnknownHostException

/** A recording in the folder of a [FakePhone]. [early]: short enough to be transcribed on the phone off screen too ([CloudUse.early]). */
data class FakeNote(
    override val baseName: String, override val hasTranscript: Boolean = false,
    val route: SpeechRoute = SpeechRoute.Cloud, val early: Boolean = false,
) : RunNote {
    override val fileName get() = "$baseName.m4a"
    override val named get() = " - " in baseName
}

/** What a service, or the speech model, answers for a recording. */
enum class Heard { Title, NoSpeech, Offline, Busy, Rejected, Changed }

/**
 * A phone with a folder of recordings, Drive and a cloud service, for trying a [ProcessingRun] the way the open app and the
 * background worker start it ([openApp] and [backgroundWorker] do what MainViewModel.refresh and WearProcessWorker.process do
 * around it). [log] holds what happened, in order.
 */
class FakePhone(vararg recordings: FakeNote) {
    val folder = recordings.toMutableList()
    val log = mutableListOf<String>()

    var onScreen = true
    var online = true
    var drive = true
    val onDrive = mutableSetOf<String>()
    /** What another device finished: Drive has it under its title. */
    val finishedElsewhere = mutableSetOf<String>()
    /** New recordings on Drive that the next sync brings. */
    val brings = mutableListOf<FakeNote>()

    val heard = mutableMapOf<String, Heard>()
    /** What the service that writes titles answers; null: titles do not come from one. */
    var title: (FakeNote) -> Heard = { Heard.Title }
    val owed = mutableSetOf<String>()
    val silent = mutableSetOf<String>()
    val leave = mutableSetOf<String>()
    /** Recordings the Processing settings would change. */
    val unedited = mutableSetOf<String>()
    var transcribes = true
    var asksForTitles = true
    /** Happens when the recording of that name has been transcribed, before anything else. */
    val meanwhile = mutableMapOf<String, FakePhone.() -> Unit>()

    /** The folder as the run last read it. */
    var notes: List<FakeNote> = emptyList()
    var folderFails = false

    fun read(): Boolean {
        if (folderFails) return false
        notes = folder.toList()
        return true
    }

    fun sync() {
        if (!online) { log += "sync failed"; return }
        // Android holds nothing back: what is in the folder goes up as it is.
        val unfinished = folder.filter { it.fileName !in onDrive && !it.hasTranscript }.map { it.baseName }
        log += if (unfinished.isEmpty()) "sync" else "sync, unfinished: ${unfinished.joinToString()}"
        folder.replaceAll { if (it.baseName in finishedElsewhere) it.copy(baseName = "${it.baseName} - Elsewhere", hasTranscript = true).also { n -> owed -= it.fileName; onDrive += n.fileName } else it }
        folder += brings
        brings.clear()
        onDrive += folder.map { it.fileName }
    }

    val service = Titles()

    inner class Titles : TitleService {
        override var stopped = false
        override var failure: CloudFailure? = null
        override var answered = false

        /** True when it wrote one. */
        fun ask(note: FakeNote): Boolean {
            if (stopped) return false
            when (if (online) title(note) else Heard.Offline) {
                Heard.Title -> { answered = true; return true }
                Heard.Rejected -> failure = CloudFailure.Rejected
                Heard.Busy -> { failure = CloudFailure.Busy; stopped = true }
                else -> { failure = CloudFailure.Offline; stopped = true }
            }
            return false
        }
    }
    var cloudTitles = true

    val speech = object : ProcessingRun.Speech<FakeNote> {
        override val titles get() = service
        override var onPhone = false

        override fun canRun(note: FakeNote, cloudOnly: Boolean, away: Boolean) =
            note.route.canStart(onScreen, cloudOnly, early = !onScreen && note.early && cloudTitles && !service.stopped) && !(away && note.route == SpeechRoute.Cloud)

        override fun process(listed: FakeNote, allowDeleteWithoutSpeech: Boolean, renameToTitle: Boolean, asked: Boolean, cloudOnly: Boolean): Outcome {
            val at = folder.indexOfFirst { it.baseName == listed.baseName }
            if (at < 0) return Outcome.Gone
            onPhone = listed.route == SpeechRoute.Phone
            if (!asked && !canRun(listed, cloudOnly, false)) return Outcome.Deferred
            log += "transcribe ${listed.baseName}" + if (onPhone) " on the phone" else ""
            val answer = if (!onPhone && !online) Heard.Offline else heard[listed.baseName] ?: Heard.Title
            meanwhile.remove(listed.baseName)?.invoke(this@FakePhone)
            when (answer) {
                Heard.Offline -> throw UnknownHostException("offline")
                Heard.Busy -> throw ApiException("busy", 503)
                Heard.Rejected -> throw ApiException("no", 400)
                Heard.Changed -> return Outcome.Changed(open = true)
                Heard.NoSpeech -> {
                    if (!allowDeleteWithoutSpeech) { silent += listed.baseName; error("no speech") }
                    folder.removeAt(at)
                    return Outcome.DeletedNoSpeech
                }
                Heard.Title -> {}
            }
            val given = renameToTitle && cloudTitles && service.ask(listed)
            val name = if (!renameToTitle || asked && !given) listed.baseName else listed.baseName.substringBefore(" - ") + if (given) " - Title" else " - First words"
            folder[at] = listed.copy(baseName = name, hasTranscript = true)
            if (renameToTitle && cloudTitles && !given) owed += folder[at].fileName
            return Outcome.Renamed(listed.baseName, name)
        }

        override fun owedTitles(leave: Set<String>) =
            if (!cloudTitles || service.stopped) emptyList() else folder.filter { it.hasTranscript && it.fileName in owed && it.baseName !in leave }

        override fun giveTitle(note: FakeNote): Outcome.Renamed? {
            val at = folder.indexOfFirst { it.baseName == note.baseName }
            if (at < 0 || note.fileName !in owed) return null
            log += "name ${note.baseName}"
            if (!service.ask(note)) return null
            owed -= note.fileName
            folder[at] = folder[at].copy(baseName = note.baseName.substringBefore(" - ") + " - Title")
            return Outcome.Renamed(note.baseName, folder[at].baseName)
        }

        override fun serviceWorks() { log += "service works" }
        override suspend fun <T> keepLoaded(work: suspend () -> T) = work()
        override fun ended() { log += "ended" }
    }

    /** The open app, or the one that was just left: all of it, the audio first. */
    suspend fun openApp(): ProcessingRun<FakeNote> {
        check(read())
        var waitForEdit = emptySet<String>()
        val run = ProcessingRun(object : Host(this) {
            override val needsNetwork get() = false
            override val transcribes get() = this@FakePhone.transcribes
            override val asksForTitles get() = this@FakePhone.asksForTitles
            override fun cloudOnly(note: FakeNote) = note.baseName in waitForEdit
            override suspend fun toEdit(leave: Set<String>) = if (onScreen) notes.filter { it.baseName in unedited && it.baseName !in leave } else emptyList()
            override suspend fun edit(leave: Set<String>): Boolean {
                val waiting = notes.filter { it.baseName in unedited && it.baseName !in leave }
                if (!onScreen) { waitForEdit = waiting.mapTo(HashSet()) { it.baseName }; return false }
                waiting.forEach { log += "edit ${it.baseName}"; unedited -= it.baseName }
                return waiting.isNotEmpty()
            }
            override suspend fun transcribed() { read() }
            override suspend fun titled(given: Boolean) { if (given) read() }
        }, leave)
        val finished = run.run()
        if (finished) {
            if (run.missed) log += "run again"
            run.failure?.let { log += "retry: $it" }
        }
        if (drive && (!run.looked || run.worked)) sync()
        return run
    }

    /** The background worker: what goes to a service, and short recordings whose title one writes. */
    suspend fun backgroundWorker(): ProcessingRun<FakeNote> {
        check(read())
        var again = false
        val run = ProcessingRun(object : Host(this) {
            override val needsNetwork get() = true
            override val transcribes get() = true
            override val asksForTitles get() = true
            override fun cloudOnly(note: FakeNote) = true
            override suspend fun toEdit(leave: Set<String>) = emptyList<FakeNote>()
            override suspend fun edit(leave: Set<String>) = false
            override fun done(note: FakeNote, outcome: Outcome, asked: Boolean) { if (outcome is Outcome.Changed && outcome.open) again = true }
        }, leave)
        check(run.run())
        if (again || run.missed) log += "run again"
        run.failure?.let { log += "retry: $it" }
        if (drive && !run.offline && (!run.looked || run.worked)) sync()
        return run
    }

    /** What the open app uses when the user asks for one recording. */
    fun byHand() = ProcessingRun(object : Host(this) {
        override val needsNetwork get() = false
        override val transcribes get() = true
        override val asksForTitles get() = false
        override fun cloudOnly(note: FakeNote) = false
        override suspend fun toEdit(leave: Set<String>) = emptyList<FakeNote>()
        override suspend fun edit(leave: Set<String>) = false
    })

    /** What the hosts of the app have in common. */
    abstract class Host(private val phone: FakePhone) : ProcessingRun.Host<FakeNote> {
        override val notes get() = phone.notes
        override suspend fun read() = phone.read()
        override suspend fun <T> blocking(work: () -> T) = work()
        override val online get() = phone.online
        override suspend fun onDrive() = phone.onDrive.takeIf { phone.drive }?.toSet()
        override suspend fun syncDrive() = phone.sync()
        override fun speech() = phone.speech
        override fun withSpeech(open: List<FakeNote>) = open.filter { it.baseName !in phone.silent }
        override fun renamed(from: String, to: String) { phone.log += "$from is now $to" }
        override fun done(note: FakeNote, outcome: Outcome, asked: Boolean) {}
        override fun failed(note: FakeNote, why: Exception) { phone.log += "failed ${note.baseName}" }
        override fun untitled(note: FakeNote, why: Exception) {}
    }
}
