package app.jotter.core

import app.jotter.core.SharedCases.bool
import app.jotter.core.SharedCases.str
import app.jotter.core.SharedCases.strings
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import org.junit.jupiter.api.DynamicTest
import org.junit.jupiter.api.TestFactory
import kotlin.test.assertEquals

/** The themes in colors, from testdata/shared/colors.json (the Windows tests run the same file). */
class SharedColorsTest {
    @TestFactory fun colors(): List<DynamicTest> = SharedCases.tests("colors.json", "ready", "shades", "start", "picked") { section, c ->
        when (section) {
            "ready" -> assertEquals(colors(c["expect"]), AppTheme.colors(str(c["name"])!!, AppColors()))
            "start" -> assertEquals(colors(c["expect"]), AppTheme.custom(str(c["name"])!!, colors(c["own"]), bool(c["systemDark"])))
            "picked" -> assertEquals(bool(c["expect"]), AppTheme.picked(colors(c["own"])))
            else -> {
                val own = colors(c["colors"])
                val expect = c.getValue("expect").jsonObject
                val p = PageColors.of(own.page)
                assertEquals(bool(expect["dark"]), PageColors.isDark(own.page))
                assertEquals(strings(expect["page"]), hex(p.page, p.panel, p.raised, p.tonal, p.line, p.ink, p.muted, p.danger, p.wave))
                assertEquals(strings(expect["primary"]), shades(own.primary, p))
                assertEquals(strings(expect["secondary"]), shades(own.secondary, p))
                assertEquals(strings(expect["side"]), SideColors.of(p.page, own.primary).run { hex(high, low, sign) })
            }
        }
    }

    private fun shades(color: Int, p: PageColors) = ColorShades.of(color, p.page, p.panel, p.raised, p.wave)
        .run { hex(fill, onFill, high, low, mark, onMark, text, onText, quiet, loud, selected) }

    private fun hex(vararg colors: Int) = colors.map(WidgetColors::hex)

    private fun colors(e: JsonElement?): AppColors {
        val (primary, secondary, background) = e!!.jsonArray.map { str(it)?.let(WidgetColors::parse) }
        return AppColors(primary!!, secondary!!, background)
    }
}
