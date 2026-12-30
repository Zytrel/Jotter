package app.jotter.core

/** The "Theme" setting of the phone app: follow the system, always light or dark, or in colors of the person's own ([AppColors]). */
object AppTheme {
    const val SYSTEM = "system"
    const val LIGHT = "light"
    const val DARK = "dark"
    const val CUSTOM = "custom"
    /** The ready-made themes in colors; the names on screen are in the strings. */
    const val INK = "ink"
    const val AURORA = "aurora"
    const val SUNSET = "sunset"
    const val SAGE = "sage"
    val ALL = listOf(SYSTEM, LIGHT, DARK, INK, AURORA, SUNSET, SAGE, CUSTOM)

    private val READY = mapOf(
        // Midnight blue, with the feather in gold.
        INK to AppColors(0xFF7CA8FF.toInt(), 0xFFE9BE6A.toInt(), 0xFF111A2E.toInt()),
        // Northern lights: green and violet over a dark sea.
        AURORA to AppColors(0xFF4FDBA6.toInt(), 0xFFB7A2FF.toInt(), 0xFF0E1E20.toInt()),
        // Embers: copper and pale gold on red-brown; the copper keeps away from the red of deleting.
        SUNSET to AppColors(0xFFF28C4E.toInt(), 0xFFF5C97A.toInt(), 0xFF2B1614.toInt()),
        // The light one: deep green and brown on sage, so that it does not pass for the light theme.
        SAGE to AppColors(0xFF23665A.toInt(), 0xFF8A5614.toInt(), 0xFFD3DFCF.toInt()),
    )

    /** The colors [theme] is made of: [own] for [CUSTOM], and null for the graphite and gold of system, light and dark. */
    fun colors(theme: String, own: AppColors): AppColors? = if (theme == CUSTOM) own else READY[theme]

    /**
     * The colors "Custom" has while nobody has set any for it: those of a ready theme that is on, otherwise gold on the page of
     * the light or the dark theme, whichever shows. Once colors were set, they are it ([own]), whatever theme is on.
     */
    fun custom(theme: String, own: AppColors, systemDark: Boolean): AppColors = when {
        theme == CUSTOM || own.background != null -> own
        else -> READY[theme] ?: own.copy(background = if (isDark(theme, systemDark)) AppColors.GRAPHITE else AppColors.LIGHT_PAGE)
    }

    /**
     * Whether the colors of "Custom" ([own]) were really picked. "Custom" starts with those of the theme that was on, so they can
     * also be just the ones of a ready theme, or gold on the page of the dark or the light one.
     */
    fun picked(own: AppColors): Boolean =
        own.background != null && own !in READY.values && own != AppColors(background = AppColors.GRAPHITE) && own != AppColors(background = AppColors.LIGHT_PAGE)

    /**
     * The theme for what the settings hold: the [saved] choice when there is a valid one. Without one, an installation that
     * already [hadSettings] is from the time the app was dark only and stays dark; a fresh one follows the system.
     */
    fun stored(saved: String?, hadSettings: Boolean): String = when {
        saved in ALL -> saved!!
        hadSettings -> DARK
        else -> SYSTEM
    }

    /** Whether [theme] is the dark look while the system itself is dark or not ([systemDark]); one in [colors] is what its background is. */
    fun isDark(theme: String, systemDark: Boolean, colors: AppColors = AppColors()) = when (theme) {
        DARK -> true
        LIGHT -> false
        SYSTEM -> systemDark
        else -> colors(theme, colors)?.let { PageColors.isDark(it.page) } ?: systemDark
    }
}

/** The "Style" setting of the phone app: how the screens are built, whatever the theme. The names on screen are in the strings. */
object AppLook {
    /** Plain rows, the round record button in the middle, the actions of a note as icons. The default. */
    const val CLASSIC = "classic"
    /** Cards, filter chips, the wide record button at the bottom right, the actions of a note in a sheet. */
    const val MODERN = "modern"
    val ALL = listOf(CLASSIC, MODERN)

    /** The look for what the settings hold: anything unknown is [CLASSIC]. */
    fun stored(saved: String?): String = saved?.takeIf { it in ALL } ?: CLASSIC
}

/**
 * Where the app shows the list and the open note side by side (tablets, unfolded foldables, a phone held sideways) and how the
 * room is shared. All sizes in dp of the app's window, so a split screen or a folded foldable gets the phone layout.
 */
object Panes {
    /** From this window width on there are two panes. */
    const val TWO_PANES_FROM = 600
    private const val LIST_MIN = 280
    private const val LIST_MAX = 360
    /** The settings show their categories and the chosen page side by side when the right pane is at least this wide. */
    private const val SETTINGS_SIDE_BY_SIDE_FROM = 640
    /** The player has its buttons and the waveform in one row, as in the Windows app, when it is at least this wide. */
    const val PLAYER_ROW_FROM = 560
    /** The list's top bar has room for the feather beside the name from this width on. */
    const val FEATHER_FROM = 340

    /** On a phone the feather shows from this window width on: beside [icons] buttons, itself and "47 recordings". */
    fun featherOnPhoneFrom(icons: Int) = icons * 48 + 130

    /** What the filter row above the list takes besides its texts (see [shortFilters]): edges, gaps, dot and magnifier. */
    private const val FILTERS_AROUND = 28 + 41 + 8 + 38 + 4 + 4
    /** A filter takes at least this much, for the finger. */
    private const val FILTER_MIN = 48f
    /** The ">2m" filter without its text. */
    private const val LONG_AROUND = 20

    fun twoPanes(windowWidth: Int) = windowWidth >= TWO_PANES_FROM

    /** Width of the list pane: two fifths of the window, within limits that keep both sides usable. */
    fun listWidth(windowWidth: Int) = (windowWidth * 2 / 5).coerceIn(LIST_MIN, LIST_MAX)

    /**
     * Whether the row above a list of this width has too little room for the search field beside "Unread 12", the star and
     * ">2m". "Unread" then shows only its dot and the number. The widths of the texts as they are drawn, so language, number
     * and font size count: the [hint] in the search field, [unread] and [long].
     */
    fun shortFilters(listWidth: Float, hint: Float, unread: Float, long: Float) =
        FILTERS_AROUND + hint + unread + FILTER_MIN + maxOf(FILTER_MIN, LONG_AROUND + long) > listWidth

    /** Width left for the note, the recording or the settings (the hairline between the panes not counted). */
    fun detailWidth(windowWidth: Int) = windowWidth - listWidth(windowWidth)

    fun settingsSideBySide(windowWidth: Int) = twoPanes(windowWidth) && detailWidth(windowWidth) >= SETTINGS_SIDE_BY_SIDE_FROM
}
