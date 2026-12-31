package app.jotter.core

import org.junit.jupiter.api.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class CloudUseTest {
    @Test fun only_the_foreground_run_can_start_a_local_transcription() {
        assertTrue(SpeechRoute.Phone.canStart(visible = true, cloudOnly = false))
        assertFalse(SpeechRoute.Phone.canStart(visible = false, cloudOnly = false))
        assertFalse(SpeechRoute.Phone.canStart(visible = true, cloudOnly = true))
        assertTrue(SpeechRoute.Cloud.canStart(visible = false, cloudOnly = true))
        assertFalse(SpeechRoute.Wait.canStart(visible = true, cloudOnly = false))
    }

    @Test fun shortOnesWithTitlesFromTheCloudStartOffScreen() {
        assertTrue(SpeechRoute.Phone.canStart(visible = false, cloudOnly = true, early = true))
        assertFalse(SpeechRoute.Phone.canStart(visible = true, cloudOnly = true, early = true))   // the open app does it, after the audio edits
        assertFalse(SpeechRoute.Wait.canStart(visible = false, cloudOnly = true, early = true))
        val s = use(SpeechWay.Phone, titles = true)
        assertTrue(s.early(119_999))
        assertFalse(s.early(120_000) || s.early(null) || s.early(0))
        assertFalse(use(SpeechWay.Phone).early(5_000))
        assertFalse(use(SpeechWay.Cloud, titles = true).early(5_000))
        assertFalse(use(SpeechWay.None, titles = true).early(5_000))
    }

    private fun use(way: SpeechWay, long: Boolean = false, titles: Boolean = false, provider: ApiProvider = ApiProvider.GROQ, text: ApiProvider = ApiProvider.GEMINI) =
        CloudUse(way, long, titles, provider, text)

    @Test fun onlyTheProvidersInUseNeedAKey() {
        assertEquals(emptyList(), use(SpeechWay.Phone).providers)
        assertEquals(listOf(ApiProvider.GROQ), use(SpeechWay.Cloud).providers)
        assertEquals(listOf(ApiProvider.GEMINI), use(SpeechWay.Phone, titles = true).providers)
        assertEquals(listOf(ApiProvider.GROQ), use(SpeechWay.Phone, long = true).providers)
        assertEquals(listOf(ApiProvider.GROQ, ApiProvider.GEMINI), use(SpeechWay.Cloud, titles = true).providers)
        assertEquals(listOf(ApiProvider.GROQ), use(SpeechWay.Cloud, titles = true, text = ApiProvider.GROQ).providers)   // one for both: once
        assertEquals(emptyList(), use(SpeechWay.None, long = true, titles = true).providers)
    }

    @Test fun theLengthDecidesWhereARecordingGoes() {
        val s = use(SpeechWay.Phone, long = true)
        assertTrue(s.cloudSpeech && s.phoneSpeech)
        assertEquals(SpeechRoute.Cloud, s.route(120_000, cloudReady = true, phoneReady = true))
        assertEquals(SpeechRoute.Phone, s.route(119_999, cloudReady = true, phoneReady = true))
        assertEquals(SpeechRoute.Phone, s.route(null, cloudReady = true, phoneReady = true))
        // Without a key the long one stays on the phone; without the model the short one waits and is never sent.
        assertEquals(SpeechRoute.Phone, s.route(600_000, cloudReady = false, phoneReady = true))
        assertEquals(SpeechRoute.Wait, s.route(600_000, cloudReady = false, phoneReady = false))
        assertEquals(SpeechRoute.Wait, s.route(5_000, cloudReady = true, phoneReady = false))
    }

    @Test fun cloudOnlySendsEveryRecording() {
        val s = use(SpeechWay.Cloud, long = true)   // the switch of the other way stays stored, but does not count
        assertFalse(s.longOnly || s.phoneSpeech)
        for (ms in listOf(5_000L, 600_000L, null)) {
            assertEquals(SpeechRoute.Cloud, s.route(ms, cloudReady = true, phoneReady = true))
            assertEquals(SpeechRoute.Wait, s.route(ms, cloudReady = false, phoneReady = true))
        }
    }

    @Test fun theCloudServiceForLongOnesIsOnThePhoneNow() {
        assertTrue(CloudUse.onDevice(stored = false, useCloud = true, longBefore = true))
        assertFalse(CloudUse.onDevice(stored = false, useCloud = true, longBefore = false))
        assertFalse(CloudUse.onDevice(stored = false, useCloud = false, longBefore = true))   // off stays off
        assertTrue(CloudUse.onDevice(stored = true, useCloud = false, longBefore = false))
    }

    @Test fun withoutTheOptionTheWayDecides() {
        assertEquals(SpeechRoute.Cloud, use(SpeechWay.Cloud).route(5_000, cloudReady = true, phoneReady = true))
        assertEquals(SpeechRoute.Wait, use(SpeechWay.Cloud).route(5_000, cloudReady = false, phoneReady = true))
        assertEquals(SpeechRoute.Phone, use(SpeechWay.Phone).route(600_000, cloudReady = true, phoneReady = true))
        assertEquals(SpeechRoute.Wait, use(SpeechWay.Phone).route(600_000, cloudReady = true, phoneReady = false))
        assertEquals(SpeechRoute.Wait, use(SpeechWay.None, long = true).route(600_000, cloudReady = true, phoneReady = true))
    }

    @Test fun titlesOfTheProviderStayForWhoHadThem() {
        assertFalse(CloudUse.titles(null, useCloud = false, aiTitles = null))   // a new installation
        assertTrue(CloudUse.titles(null, useCloud = true, aiTitles = null))
        assertTrue(CloudUse.titles(null, useCloud = true, aiTitles = true))
        assertFalse(CloudUse.titles(null, useCloud = true, aiTitles = false))
        assertFalse(CloudUse.titles(false, useCloud = true, aiTitles = true))   // the new switch counts once it is stored
    }
}
