package app.jotter.wear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class WatchLookTest {
    private fun rgb(hex: Int) = 0xFF000000.toInt() or hex

    /** The same text is made in the phone app's WatchLookTest (android/core): both sides must agree on it. */
    @Test
    fun readsWhatThePhoneSends() {
        assertEquals(
            WatchLook(
                modern = true,
                LookColors(
                    page = rgb(0x0F1B2D), surface = rgb(0x162233), buttonHigh = rgb(0x313B4A), buttonLow = rgb(0x192435),
                    pressedHigh = rgb(0x34495B), pressedLow = rgb(0x1E3448), tonal = rgb(0x202B3C), badge = rgb(0x2B3545),
                    ink = rgb(0xECEAE4), muted = rgb(0xA5A8A9),
                    danger = rgb(0xE88B80), dangerHigh = rgb(0x43434F), dangerLow = rgb(0x2E2E3D), error = rgb(0xFF8A80),
                    primary = rgb(0x4FC3F7), primaryHigh = rgb(0x79D1F9), primaryLow = rgb(0x44A8D4), primaryShine = rgb(0xD3F0FD),
                    primaryText = rgb(0x4FC3F7), onPrimary = rgb(0x1B1D20),
                    secondary = rgb(0xFF8A65), secondaryHigh = rgb(0xFFA68A), secondaryLow = rgb(0xDB7757), secondaryText = rgb(0xFF8A65),
                ),
            ),
            WatchLook.parse(PAYLOAD),
        )
    }

    @Test
    fun withoutColorsTheWatchKeepsItsOwn() {
        assertEquals(WatchLook(), WatchLook.parse("""{"v":1,"style":"classic"}"""))
        assertEquals(WatchLook(modern = true), WatchLook.parse("""{"v":1,"style":"modern"}"""))
    }

    @Test
    fun whatIsUnknownOrBrokenDoesNotCount() {
        assertEquals(WatchLook(), WatchLook.parse("""{"v":1,"style":"baroque","shape":3,"colors":{"glow":"#112233"}}"""))
        assertEquals(
            WatchLook(colors = LookColors(ink = rgb(0xABCDEF))),
            WatchLook.parse("""{"v":1,"style":"classic","colors":{"page":"red","surface":"#12","muted":7,"ink":"#abcdef"}}"""),
        )
    }

    @Test
    fun anotherVersionOrNoJsonIsNoLook() {
        assertNull(WatchLook.parse("""{"v":2,"style":"modern"}"""))
        assertNull(WatchLook.parse(""))
        assertNull(WatchLook.parse("[]"))
    }

    private companion object {
        const val PAYLOAD = """{"v":1,"style":"modern","colors":{"page":"#0F1B2D","surface":"#162233","buttonHigh":"#313B4A","buttonLow":"#192435","tonal":"#202B3C","badge":"#2B3545","ink":"#ECEAE4","muted":"#A5A8A9","danger":"#E88B80","dangerHigh":"#43434F","dangerLow":"#2E2E3D","error":"#FF8A80","primary":"#4FC3F7","primaryHigh":"#79D1F9","primaryLow":"#44A8D4","primaryText":"#4FC3F7","onPrimary":"#1B1D20","primaryShine":"#D3F0FD","pressedHigh":"#34495B","pressedLow":"#1E3448","secondary":"#FF8A65","secondaryHigh":"#FFA68A","secondaryLow":"#DB7757","secondaryText":"#FF8A65"}}"""
    }
}
