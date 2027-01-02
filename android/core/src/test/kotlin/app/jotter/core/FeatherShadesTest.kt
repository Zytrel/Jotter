package app.jotter.core

import kotlin.math.abs
import kotlin.test.Test
import kotlin.test.assertTrue

class FeatherShadesTest {
    private fun rgb(hex: Int) = hex or (0xFF shl 24)

    @Test
    fun `gold on graphite has the colors of the logo`() {
        val logo = listOf(0xFFFDF6, 0xF6E8C4, 0xDDA640)
        FeatherShades.of(rgb(0xE0B050), rgb(0x1B1D20)).zip(logo).forEach { (color, wanted) ->
            for (shift in listOf(16, 8, 0)) assertTrue(abs(((color shr shift) and 0xFF) - ((wanted shr shift) and 0xFF)) <= 18, "${WidgetColors.hex(color)} for ${WidgetColors.hex(wanted)}")
        }
    }

    @Test
    fun `every part of the feather shows, or nearly as well as its color does`() {
        for ((accent, page) in listOf(0xE0B050 to 0x1B1D20, 0xC8932B to 0xF6F6F7, 0xB7A2FF to 0x0E1E20, 0x8A5614 to 0xD3DFCF, 0x1F2124 to 0xD9A441)) {
            val plain = WidgetColors.contrast(rgb(accent), rgb(page))
            for (color in FeatherShades.of(rgb(accent), rgb(page))) assertTrue(WidgetColors.contrast(color, rgb(page)) >= minOf(plain * 0.75, 3.0), "${WidgetColors.hex(color)} on ${WidgetColors.hex(page)}")
        }
    }
}
