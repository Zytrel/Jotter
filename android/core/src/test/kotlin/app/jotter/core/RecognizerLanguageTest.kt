package app.jotter.core

import java.util.Locale
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class RecognizerLanguageTest {
    @Test fun theChosenLanguageCounts() {
        assertEquals("de-DE", RecognizerLanguage.tag("de", Locale.US))
        assertEquals("en-US", RecognizerLanguage.tag("en", Locale.GERMANY))
        assertEquals("en-GB", RecognizerLanguage.tag("en", Locale.UK))
    }

    @Test fun otherwiseThatOfThePhone() {
        assertEquals("de-DE", RecognizerLanguage.tag("auto", Locale("de", "AT")))
        assertEquals("en-US", RecognizerLanguage.tag("auto", Locale("en", "DE")))
        assertEquals("fr-FR", RecognizerLanguage.tag("auto", Locale.FRANCE))
    }

    @Test fun aPackOfAnotherRegionServesToo() {
        assertEquals("de-DE", RecognizerLanguage.pick("de-DE", listOf("en-US", "de-AT", "de-DE")))
        assertEquals("de_AT", RecognizerLanguage.pick("de-DE", listOf("en-US", "de_AT")))
        assertNull(RecognizerLanguage.pick("de-DE", listOf("en-US")))
    }
}
