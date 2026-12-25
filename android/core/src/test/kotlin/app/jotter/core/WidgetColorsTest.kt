package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class WidgetColorsTest {
    private val black = 0xFF000000.toInt()
    private val white = 0xFFFFFFFF.toInt()
    // The inks and accents of the widgets in light (dark ink) and in dark (light ink).
    private val darkInk = 0xFF1F2124.toInt()
    private val darkAccent = 0xFFC8932B.toInt()
    private val lightInk = 0xFFECEAE4.toInt()
    private val lightAccent = 0xFFE0B050.toInt()

    private fun inks(background: Int) = WidgetColors.inks(background, darkInk, darkAccent, lightInk, lightAccent)

    @Test
    fun `black and white are the ends of brightness and contrast`() {
        assertEquals(0.0, WidgetColors.luminance(black), 1e-9)
        assertEquals(1.0, WidgetColors.luminance(white), 1e-9)
        assertEquals(21.0, WidgetColors.contrast(black, white), 1e-9)
        assertEquals(21.0, WidgetColors.contrast(white, black), 1e-9)
        assertEquals(1.0, WidgetColors.contrast(0xFF336699.toInt(), 0x00336699), 1e-9)
    }

    @Test
    fun `a light background gets the dark ink and a dark one the light ink`() {
        assertEquals(darkInk, inks(0xFFF1E6CF.toInt()).ink)
        assertEquals(darkInk, inks(white).ink)
        assertEquals(lightInk, inks(0xFF1C2A44.toInt()).ink)
        assertEquals(lightInk, inks(0xFF4E1C28.toInt()).ink)
        assertEquals(lightInk, inks(black).ink)
    }

    @Test
    fun `the accent stays gold where gold shows and becomes the ink where it does not`() {
        assertEquals(lightAccent, inks(0xFF1C2A44.toInt()).accent)
        assertEquals(darkAccent, inks(white).accent)
        assertEquals(darkAccent, inks(0xFFF1E6CF.toInt()).accent)
        val onGold = inks(0xFFD9A441.toInt())
        assertEquals(darkInk, onGold.ink)
        assertEquals(darkInk, onGold.accent)
    }

    @Test
    fun `the quiet text lies between ink and background and stays readable`() {
        for (background in listOf(white, black, 0xFFF1E6CF.toInt(), 0xFF1C2A44.toInt(), 0xFF4E1C28.toInt(), 0xFF1F3A2E.toInt(), 0xFFD9A441.toInt(), 0xFF808080.toInt())) {
            val found = inks(background)
            val ink = WidgetColors.contrast(found.ink, background)
            val muted = WidgetColors.contrast(found.muted, background)
            assertTrue(muted < ink, "muted is quieter than the ink on ${WidgetColors.hex(background)}")
            assertTrue(muted >= 3.0, "muted can be read on ${WidgetColors.hex(background)}: $muted")
        }
    }

    @Test
    fun `mixing goes from one color to the other`() {
        assertEquals(black, WidgetColors.mix(black, white, 0.0))
        assertEquals(white, WidgetColors.mix(black, white, 1.0))
        assertEquals(0xFF808080.toInt(), WidgetColors.mix(black, white, 0.5))
        assertEquals(0xFF804000.toInt(), WidgetColors.mix(0x00FF8000, black, 0.5))
    }

    @Test
    fun `a color code is written and read`() {
        assertEquals("#1C2A44", WidgetColors.hex(0xFF1C2A44.toInt()))
        assertEquals("#00000A", WidgetColors.hex(0x0A))
        assertEquals(0xFF1C2A44.toInt(), WidgetColors.parse("#1C2A44"))
        assertEquals(0xFF1C2A44.toInt(), WidgetColors.parse(" 1c2a44 "))
        assertNull(WidgetColors.parse("#1C2A4"))
        assertNull(WidgetColors.parse("#1C2A4G"))
        assertNull(WidgetColors.parse("#1C2A444"))
        assertNull(WidgetColors.parse("+1C2A4"))
        assertNull(WidgetColors.parse(""))
    }
}
