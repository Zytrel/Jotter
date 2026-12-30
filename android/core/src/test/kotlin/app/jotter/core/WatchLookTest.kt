package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class WatchLookTest {
    private fun rgb(hex: Int) = WidgetColors.opaque(hex)
    private val white = rgb(0xFFFFFF)

    private val samples = listOf(0x1B1D20, 0x000000, 0x0F1B2D, 0x1A237E, 0x777777, 0xF6F6F7, 0xFFF8E1, 0xFFEB3B, 0xFF0000, 0x00FF00, 0xFFFFFF).map(::rgb)
    private val tints = listOf(0xE0B050, 0x000000, 0x0000FF, 0x4FC3F7, 0xFF0000, 0xFFFFFF, 0x808080).map(::rgb)

    @Test
    fun `only the custom theme sends colors`() {
        val own = AppColors(rgb(0x4FC3F7), rgb(0xFF8A65), rgb(0x0F1B2D))
        for (theme in listOf(AppTheme.SYSTEM, AppTheme.LIGHT, AppTheme.DARK)) {
            assertEquals("""{"v":1,"style":"classic"}""", WatchLook.payload(theme, AppLook.CLASSIC, own))
        }
        assertEquals("""{"v":1,"style":"modern"}""", WatchLook.payload(AppTheme.DARK, AppLook.MODERN, own))
        assertTrue("\"colors\"" in WatchLook.payload(AppTheme.CUSTOM, AppLook.CLASSIC, own))
    }

    @Test
    fun `graphite and gold are the watch's own colors`() {
        assertEquals("""{"v":1,"style":"classic"}""", WatchLook.payload(AppTheme.CUSTOM, AppLook.CLASSIC, AppColors()))
        // Only what differs is said.
        val keys = WatchLook.colors(AppColors(secondary = rgb(0x4FC3F7))).keys
        assertEquals(setOf("secondary", "secondaryHigh", "secondaryLow", "secondaryText"), keys)
    }

    /** The same text is read in the watch app's WatchLookTest: both sides must agree on it. */
    @Test
    fun `the payload the watch reads`() {
        assertEquals(
            PAYLOAD, WatchLook.payload(AppTheme.CUSTOM, AppLook.MODERN, AppColors(rgb(0x4FC3F7), rgb(0xFF8A65), rgb(0x0F1B2D))),
        )
    }

    @Test
    fun `a ready theme reaches the watch as its colors`() {
        val none = AppColors()
        val ink = AppTheme.colors(AppTheme.INK, none)!!
        assertEquals(WatchLook.payload(AppTheme.CUSTOM, AppLook.CLASSIC, ink), WatchLook.payload(AppTheme.INK, AppLook.CLASSIC, none))
    }

    @Test
    fun `a dark background stays and a bright one is darkened in its hue`() {
        assertEquals(rgb(0x0F1B2D), WatchLook.page(rgb(0x0F1B2D)))
        assertEquals(AppColors.GRAPHITE, WatchLook.page(AppColors.GRAPHITE))
        for (page in samples.map(WatchLook::page)) assertTrue(WidgetColors.contrast(white, page) >= 14.0, WidgetColors.hex(page))
        val yellow = WatchLook.page(rgb(0xFFEB3B))
        val (r, g, b) = listOf(16, 8, 0).map { (yellow shr it) and 0xFF }
        assertTrue(r >= g && g > 2 * b, WidgetColors.hex(yellow))
    }

    @Test
    fun `everything can be read whatever was chosen`() {
        for (background in samples) for (tint in tints) {
            val c = WatchLook.colors(AppColors(tint, tint, background))
            // Graphite and gold: the watch's own colors.
            fun of(name: String, own: Int) = c[name] ?: rgb(own)
            val areas = listOf(of("page", 0x1B1D20), of("surface", 0x222427), of("buttonHigh", 0x3A3D43))
            fun check(contrast: Double, color: Int, on: List<Int>, what: String) = on.forEach {
                assertTrue(WidgetColors.contrast(color, it) >= contrast, "$what ${WidgetColors.hex(color)} on ${WidgetColors.hex(it)}")
            }
            check(4.4, of("ink", 0xECEAE4), areas, "ink")
            check(4.4, of("muted", 0xA3A6AC), areas, "muted")
            check(3.5, of("danger", 0xE0867C), areas, "danger")
            check(4.4, of("error", 0xFF8A80), areas, "error")
            check(4.4, of("primaryText", 0xE6BC66), areas, "primaryText")
            check(4.4, of("secondaryText", 0xE6BC66), areas, "secondaryText")
            check(2.5, of("primary", 0xE0B050), areas, "primary")
            check(2.5, of("secondary", 0xE0B050), areas, "secondary")
            // Dark or white on a middling gray: no color does better.
            check(4.0, of("onPrimary", 0x1B1D20), listOf(of("primary", 0xE0B050)), "onPrimary")
        }
        assertFalse(WatchLook.colors(AppColors(background = rgb(0x000000))).isEmpty())
    }

    private companion object {
        const val PAYLOAD = """{"v":1,"style":"modern","colors":{"page":"#0F1B2D","surface":"#162233","buttonHigh":"#313B4A","buttonLow":"#192435","tonal":"#202B3C","badge":"#2B3545","ink":"#ECEAE4","muted":"#A5A8A9","danger":"#E88B80","dangerHigh":"#43434F","dangerLow":"#2E2E3D","error":"#FF8A80","primary":"#4FC3F7","primaryHigh":"#79D1F9","primaryLow":"#44A8D4","primaryText":"#4FC3F7","onPrimary":"#1B1D20","primaryShine":"#D3F0FD","pressedHigh":"#34495B","pressedLow":"#1E3448","secondary":"#FF8A65","secondaryHigh":"#FFA68A","secondaryLow":"#DB7757","secondaryText":"#FF8A65"}}"""
    }
}
