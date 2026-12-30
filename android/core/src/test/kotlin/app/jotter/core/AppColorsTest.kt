package app.jotter.core

import kotlin.math.abs
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class AppColorsTest {
    // Page, panel and raised areas of the two themes, as in ui/Theme.kt.
    private val dark = listOf(0xFF1B1D20, 0xFF222427, 0xFF2B2E32).map { it.toInt() }
    private val light = listOf(0xFFF6F6F7, 0xFFECEDEF, 0xFFFFFFFF).map { it.toInt() }
    private val quickColors = listOf(0xFFF1E6CF, 0xFFD9A441, 0xFFFFFFFF, 0xFF1C2A44, 0xFF4E1C28, 0xFF1F3A2E).map { it.toInt() }
    private val everyColor = quickColors + (0..0xFFFFFF step 0x0A3311).map { WidgetColors.opaque(it) }

    private fun shades(color: Int, theme: List<Int>) = ColorShades.of(color, theme[0], theme[1], theme[2], 0xFF4A4E55.toInt())

    @Test
    fun `colors that were never chosen are the gold and no background`() {
        assertEquals(AppColors(), AppColors.stored(null, null, null))
        assertEquals(null, AppColors().background)
        assertEquals(AppColors(0xFF112233.toInt(), 0xFF445566.toInt(), 0xFF778899.toInt()), AppColors.stored(0x112233, 0x445566, 0x778899))
    }

    @Test
    fun `every color shows in both themes`() {
        for (theme in listOf(dark, light)) for (color in everyColor) {
            val s = shades(color, theme)
            val name = WidgetColors.hex(color)
            for (background in theme) {
                assertTrue(WidgetColors.contrast(s.fill, background) >= 1.8, "fill of $name")
                assertTrue(WidgetColors.contrast(s.mark, background) >= 2.5, "mark of $name")
                assertTrue(WidgetColors.contrast(s.text, background) >= 4.5, "text of $name")
            }
            assertTrue(WidgetColors.contrast(s.onFill, s.fill) >= 4.0, "on the fill of $name")
            assertTrue(WidgetColors.contrast(s.onMark, s.mark) >= 4.0, "on the mark of $name")
            assertTrue(WidgetColors.contrast(s.onText, s.text) >= 4.0, "on the text color of $name")
        }
    }

    @Test
    fun `a color that shows well is used as it is`() {
        val cream = quickColors[0]
        assertEquals(cream, shades(cream, dark).fill)
        assertEquals(cream, shades(cream, dark).text)
        val night = quickColors[3]
        assertEquals(night, shades(night, light).fill)
        assertEquals(night, shades(night, light).text)
    }

    @Test
    fun `a color that hardly shows keeps its hue`() {
        // Night blue gets a brighter blue in the dark theme, not a gray.
        val text = shades(quickColors[3], dark).text
        val (r, g, b) = listOf(16, 8, 0).map { (text shr it) and 0xFF }
        assertTrue(b > g && g > r, WidgetColors.hex(text))
        assertTrue(b - r > 80, WidgetColors.hex(text))
        // The share of green between red and blue, that is the hue, is the one of #1C2A44.
        assertTrue(abs((g - r) / (b - r).toDouble() - (0x2A - 0x1C) / (0x44 - 0x1C).toDouble()) < 0.03, WidgetColors.hex(text))
    }

    @Test
    fun `black and white show in the theme of their own brightness`() {
        val black = shades(0xFF000000.toInt(), dark).mark
        assertTrue(WidgetColors.luminance(black) > WidgetColors.luminance(dark[2]))
        val white = shades(0xFFFFFFFF.toInt(), light).mark
        assertTrue(WidgetColors.luminance(white) < WidgetColors.luminance(light[1]))
    }

    @Test
    fun `the background decides between light and dark words in the custom theme only`() {
        val night = AppColors(background = quickColors[3])
        val cream = AppColors(background = quickColors[0])
        assertTrue(AppTheme.isDark(AppTheme.CUSTOM, systemDark = false, night))
        assertFalse(AppTheme.isDark(AppTheme.CUSTOM, systemDark = true, cream))
        assertTrue(AppTheme.isDark(AppTheme.DARK, systemDark = false, cream))
        assertFalse(AppTheme.isDark(AppTheme.LIGHT, systemDark = true, night))
        assertTrue(AppTheme.isDark(AppTheme.SYSTEM, systemDark = true, cream))
        assertEquals(AppTheme.CUSTOM, AppTheme.stored("custom", hadSettings = true))
    }

    @Test
    fun `the small round buttons on graphite are those of the watch`() {
        val side = SideColors.of(AppColors.GRAPHITE, AppColors.GOLD)
        for ((color, watch) in listOf(side.high to 0x3A3D43, side.low to 0x24272B)) for (shift in listOf(16, 8, 0)) {
            assertTrue(abs(((color shr shift) and 0xFF) - ((watch shr shift) and 0xFF)) <= 4, WidgetColors.hex(color))
        }
        assertEquals(AppColors.GOLD, side.sign)
    }

    @Test
    fun `everything can be read on every background`() {
        val grays = (0..255).map { WidgetColors.opaque(it * 0x10101) }
        for (background in everyColor + grays) {
            val p = PageColors.of(background)
            val name = WidgetColors.hex(background)
            assertEquals(background, p.page)
            for (area in listOf(p.page, p.panel, p.raised, p.tonal)) {
                assertTrue(WidgetColors.contrast(p.ink, area) >= 4.5, "ink on $name")
                assertTrue(WidgetColors.contrast(p.muted, area) >= 4.5, "quiet text on $name")
                assertTrue(WidgetColors.contrast(p.danger, area) >= 4.5, "red on $name")
            }
            for (color in quickColors + AppColors.GOLD + background) {
                val side = SideColors.of(p.page, color)
                for (area in listOf(side.high, side.low)) assertTrue(WidgetColors.contrast(side.sign, area) >= 4.5, "small button in ${WidgetColors.hex(color)} on $name")
                assertTrue(WidgetColors.luminance(side.high) >= WidgetColors.luminance(side.low), "small button on $name")
                val s = ColorShades.of(color, p.page, p.panel, p.raised, p.wave)
                for (area in listOf(p.page, p.panel, p.raised)) {
                    assertTrue(WidgetColors.contrast(s.fill, area) >= 1.8, "fill of ${WidgetColors.hex(color)} on $name")
                    assertTrue(WidgetColors.contrast(s.mark, area) >= 2.5, "mark of ${WidgetColors.hex(color)} on $name")
                    assertTrue(WidgetColors.contrast(s.text, area) >= 4.5, "text of ${WidgetColors.hex(color)} on $name")
                }
            }
        }
    }
}
