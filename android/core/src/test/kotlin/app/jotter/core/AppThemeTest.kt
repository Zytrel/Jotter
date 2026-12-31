package app.jotter.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class AppThemeTest {
    @Test
    fun `an installation from the dark-only time stays dark`() {
        assertEquals(AppTheme.DARK, AppTheme.stored(null, hadSettings = true))
    }

    @Test
    fun `a fresh installation follows the system`() {
        assertEquals(AppTheme.SYSTEM, AppTheme.stored(null, hadSettings = false))
    }

    @Test
    fun `a saved choice wins and an unknown one does not count`() {
        assertEquals(AppTheme.LIGHT, AppTheme.stored(AppTheme.LIGHT, hadSettings = true))
        assertEquals(AppTheme.SYSTEM, AppTheme.stored(AppTheme.SYSTEM, hadSettings = true))
        assertEquals(AppTheme.DARK, AppTheme.stored("sepia", hadSettings = true))
        assertEquals(AppTheme.SYSTEM, AppTheme.stored("sepia", hadSettings = false))
    }

    @Test
    fun `only the system choice looks at the system`() {
        assertTrue(AppTheme.isDark(AppTheme.DARK, systemDark = false))
        assertFalse(AppTheme.isDark(AppTheme.LIGHT, systemDark = true))
        assertTrue(AppTheme.isDark(AppTheme.SYSTEM, systemDark = true))
        assertFalse(AppTheme.isDark(AppTheme.SYSTEM, systemDark = false))
    }

    private val own = AppColors(0xFF8FC7FF.toInt(), 0xFFFFC46B.toInt(), 0xFFF1E6CF.toInt())
    private val ready = listOf(AppTheme.INK, AppTheme.AURORA, AppTheme.SUNSET, AppTheme.SAGE)

    @Test
    fun `the ready themes bring their colors and Custom has the person's`() {
        assertEquals(own, AppTheme.colors(AppTheme.CUSTOM, own))
        for (theme in listOf(AppTheme.SYSTEM, AppTheme.LIGHT, AppTheme.DARK)) assertEquals(null, AppTheme.colors(theme, own))
        assertEquals(4, ready.mapNotNull { AppTheme.colors(it, own) }.toSet().size)
        for (theme in ready) assertEquals(theme, AppTheme.stored(theme, hadSettings = true))
        assertEquals(listOf(true, true, true, false), ready.map { AppTheme.isDark(it, systemDark = false) })
    }

    @Test
    fun `the colors of the ready themes show as they are`() {
        for (theme in ready) {
            val c = AppTheme.colors(theme, own)!!
            val p = PageColors.of(c.page)
            for (color in listOf(c.primary, c.secondary)) {
                val s = ColorShades.of(color, p.page, p.panel, p.raised, p.wave)
                assertEquals(color, s.fill, theme)
                assertEquals(color, s.mark, theme)
            }
        }
    }

    @Test
    fun `Custom starts with what is on until colors were set`() {
        val none = AppColors()
        assertEquals(AppTheme.colors(AppTheme.INK, none), AppTheme.custom(AppTheme.INK, none, systemDark = false))
        assertEquals(AppColors.LIGHT_PAGE, AppTheme.custom(AppTheme.LIGHT, none, systemDark = true).page)
        assertEquals(AppColors.GRAPHITE, AppTheme.custom(AppTheme.SYSTEM, none, systemDark = true).page)
        assertEquals(AppColors.LIGHT_PAGE, AppTheme.custom(AppTheme.SYSTEM, none, systemDark = false).page)
        for (theme in AppTheme.ALL) assertEquals(own, AppTheme.custom(theme, own, systemDark = true))
    }

    @Test
    fun `colors of Custom count as picked when they are those of no theme`() {
        assertTrue(AppTheme.picked(own))
        assertFalse(AppTheme.picked(AppColors()))
        for (theme in AppTheme.ALL - AppTheme.CUSTOM) for (dark in listOf(true, false)) {
            val start = AppTheme.custom(theme, AppColors(), dark)
            assertFalse(AppTheme.picked(start), theme)
            assertTrue(AppTheme.picked(start.copy(primary = own.primary)), theme)
            assertTrue(AppTheme.picked(start.copy(secondary = own.secondary)), theme)
            assertTrue(AppTheme.picked(start.copy(background = own.background)), theme)
        }
    }
}

class PanesTest {
    @Test
    fun `phones and narrow windows keep one pane`() {
        assertFalse(Panes.twoPanes(360))
        assertFalse(Panes.twoPanes(599))
        assertTrue(Panes.twoPanes(600))
    }

    @Test
    fun `the list takes two fifths within its limits`() {
        assertEquals(280, Panes.listWidth(600))
        assertEquals(320, Panes.listWidth(800))
        assertEquals(360, Panes.listWidth(1280))
        assertEquals(920, Panes.detailWidth(1280))
    }

    @Test
    fun `the filter row shortens where its texts do not fit side by side`() {
        // "Suchen", "Ungelesen 12" and ">2m" at normal font size
        fun short(listWidth: Float, fontScale: Float = 1f) = Panes.shortFilters(listWidth, 47f * fontScale, 84f * fontScale, 27f * fontScale)
        assertFalse(short(412f))
        assertFalse(short(360f))
        assertTrue(short(280f))
        assertTrue(short(360f, 1.3f))
        // A longer number needs more room, a shorter word less.
        assertTrue(Panes.shortFilters(350f, 47f, 92f, 27f))
        assertFalse(Panes.shortFilters(350f, 45f, 62f, 27f))
    }

    @Test
    fun `the feather makes room for the buttons on a narrow phone`() {
        assertTrue(360 >= Panes.featherOnPhoneFrom(icons = 4))
        assertFalse(360 >= Panes.featherOnPhoneFrom(icons = 5))
        assertTrue(384 >= Panes.featherOnPhoneFrom(icons = 5))
    }

    @Test
    fun `settings stand side by side only where the right pane is wide`() {
        assertFalse(Panes.settingsSideBySide(800))
        assertTrue(Panes.settingsSideBySide(1280))
        assertTrue(Panes.settingsSideBySide(1000))
        assertFalse(Panes.settingsSideBySide(500))
    }

    @Test
    fun `the classic style unless the modern one was chosen`() {
        assertEquals(AppLook.CLASSIC, AppLook.stored(null))
        assertEquals(AppLook.CLASSIC, AppLook.stored("retro"))
        assertEquals(AppLook.MODERN, AppLook.stored(AppLook.MODERN))
    }
}
