package app.jotter.core

/** How recordings become text: with the speech model on the phone, by a cloud service, or not at all. */
enum class SpeechWay { Phone, Cloud, None }

/** Where one recording is transcribed; [Wait]: what it needs (a key, the speech model) is not there. */
enum class SpeechRoute {
    Phone, Cloud, Wait;

    /**
     * The model on the phone starts while the app is on screen, though not from the background worker or before the audio edits
     * ([cloudOnly]). Off screen it only starts for a recording that is allowed to ([early], see [CloudUse.early]).
     */
    fun canStart(visible: Boolean, cloudOnly: Boolean, early: Boolean = false) = this == Cloud || this == Phone && (if (visible) !cloudOnly else early)
}

/**
 * What the settings send to cloud services, and to which ones. "Use Cloud for long recordings (>1m) only" ([longChosen]) belongs to
 * "On the phone": the long ones go to [provider], the others to the speech model. With "Cloud only" all of them go there.
 * [titlesChosen] is "Use Cloud for Titles". Jotter.Core CloudUse has the same rule (cases in testdata/shared/cloud-use.json).
 */
data class CloudUse(
    val way: SpeechWay,
    private val longChosen: Boolean,
    private val titlesChosen: Boolean,
    val provider: ApiProvider,
    val textProvider: ApiProvider,
) {
    val longOnly get() = longChosen && way == SpeechWay.Phone
    val titles get() = titlesChosen && way != SpeechWay.None
    /** At least some recordings are transcribed by the service, or on the phone. */
    val cloudSpeech get() = longOnly || way == SpeechWay.Cloud
    val phoneSpeech get() = way == SpeechWay.Phone

    /** Whether new recordings are worked on while the app is off screen: transcribed by the service, or named by it ([early]). */
    val offScreen get() = cloudSpeech || titles

    /** The providers that need a key with these settings, each once: first the one that transcribes. */
    val providers get() = listOfNotNull(provider.takeIf { cloudSpeech }, textProvider.takeIf { titles }).distinct()

    /**
     * Whether the phone transcribes a recording of this length off screen too: with titles from the cloud on, so that a short one
     * has its title before the app is opened. A long one takes too much battery for that; one of unknown length may be long.
     */
    fun early(durationMs: Long?) = phoneSpeech && titles && durationMs != null && durationMs > 0 && !NoteFilter.isLong(durationMs)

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
        /** The way that is stored as two switches. */
        fun way(onDevice: Boolean, useCloud: Boolean) = if (onDevice) SpeechWay.Phone else if (useCloud) SpeechWay.Cloud else SpeechWay.None

        /**
         * Whether "On the phone" is chosen, as stored. [longBefore] is the switch for long recordings from when it also stood below
         * the cloud service: with both on, the short ones were transcribed on the phone, which is "On the phone" now.
         */
        fun onDevice(stored: Boolean, useCloud: Boolean, longBefore: Boolean) = stored || (useCloud && longBefore)

        /** A recording of unknown length does not count as long: its audio stays on the phone. */
        fun goesOnline(online: Boolean, longOnly: Boolean, durationMs: Long?) = if (longOnly) NoteFilter.isLong(durationMs) else online

        /**
         * "Use Cloud for Titles" as [stored]. Settings from before that switch (null) had "Titles from the provider" ([aiTitles],
         * on by default), which counted while the cloud service was on: whoever got such titles keeps them.
         */
        fun titles(stored: Boolean?, useCloud: Boolean, aiTitles: Boolean?) = stored ?: (useCloud && aiTitles != false)
    }
}
