package app.jotter.core

/** How recordings become text: with the speech model on the phone, by a cloud service, or not at all. */
enum class SpeechWay { Phone, Cloud, None }

/** Where one recording is transcribed; [Wait]: what it needs (a key, the speech model) is not there. */
enum class SpeechRoute { Phone, Cloud, Wait }

/**
 * What the settings send to cloud services, and to which ones. "Use Cloud for long recordings (>2m) only" ([longChosen]) decides
 * alone when it is on, whichever [way] is chosen: the long ones go to [provider], the others to the speech model on the phone.
 * [titlesChosen] is "Use Cloud for Titles". Jotter.Core CloudUse has the same rule (cases in testdata/shared/cloud-use.json).
 */
data class CloudUse(
    val way: SpeechWay,
    private val longChosen: Boolean,
    private val titlesChosen: Boolean,
    val provider: ApiProvider,
    val textProvider: ApiProvider,
) {
    val longOnly get() = longChosen && way != SpeechWay.None
    val titles get() = titlesChosen && way != SpeechWay.None
    /** At least some recordings are transcribed by the service, or on the phone. */
    val cloudSpeech get() = longOnly || way == SpeechWay.Cloud
    val phoneSpeech get() = longOnly || way == SpeechWay.Phone

    /** The providers that need a key with these settings, each once: first the one that transcribes. */
    val providers get() = listOfNotNull(provider.takeIf { cloudSpeech }, textProvider.takeIf { titles }).distinct()

    fun goesOnline(durationMs: Long?) = goesOnline(way == SpeechWay.Cloud, longOnly, durationMs)

    /**
     * [cloudReady]: the service can be used (key there and not refused), [phoneReady]: the speech model is downloaded. Without a
     * key a long recording stays on the phone; a short one never goes to the service in place of a missing model.
     */
    fun route(durationMs: Long?, cloudReady: Boolean, phoneReady: Boolean): SpeechRoute = when {
        way == SpeechWay.None -> SpeechRoute.Wait
        goesOnline(durationMs) && cloudReady -> SpeechRoute.Cloud
        phoneSpeech && phoneReady -> SpeechRoute.Phone
        else -> SpeechRoute.Wait
    }

    companion object {
        /** A recording of unknown length does not count as long: its audio stays on the phone. */
        fun goesOnline(online: Boolean, longOnly: Boolean, durationMs: Long?) = if (longOnly) NoteFilter.isLong(durationMs) else online

        /**
         * "Use Cloud for Titles" as [stored]. Settings from before that switch (null) had "Titles from the provider" ([aiTitles],
         * on by default), which counted while the cloud service was on: whoever got such titles keeps them.
         */
        fun titles(stored: Boolean?, useCloud: Boolean, aiTitles: Boolean?) = stored ?: (useCloud && aiTitles != false)
    }
}
