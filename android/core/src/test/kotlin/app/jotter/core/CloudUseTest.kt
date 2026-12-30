package app.jotter.core

import org.junit.jupiter.api.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class CloudUseTest {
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
        for (way in listOf(SpeechWay.Phone, SpeechWay.Cloud)) {
            val s = use(way, long = true)
            assertTrue(s.cloudSpeech && s.phoneSpeech)
            assertEquals(SpeechRoute.Cloud, s.route(120_000, cloudReady = true, phoneReady = true))
            assertEquals(SpeechRoute.Phone, s.route(119_999, cloudReady = true, phoneReady = true))
            assertEquals(SpeechRoute.Phone, s.route(null, cloudReady = true, phoneReady = true))
            // Without a key the long one stays on the phone; without the model the short one waits and is never sent.
            assertEquals(SpeechRoute.Phone, s.route(600_000, cloudReady = false, phoneReady = true))
            assertEquals(SpeechRoute.Wait, s.route(600_000, cloudReady = false, phoneReady = false))
            assertEquals(SpeechRoute.Wait, s.route(5_000, cloudReady = true, phoneReady = false))
        }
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
