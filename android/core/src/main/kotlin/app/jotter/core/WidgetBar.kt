package app.jotter.core

import kotlin.math.ceil

/** Which recordings a list widget shows. Each widget has its own, independent of the filters in the app. */
data class WidgetFilter(val unread: Boolean = false, val starred: Boolean = false, val long: Boolean = false) {
    val any get() = unread || starred || long

    /** All filters that are on have to fit. A length that was not read yet counts as short, as in the app. */
    fun shows(note: WidgetNote) =
        (!long || NoteFilter.isLong(note.durationMs)) && NoteFilter.shows(note.unread, note.starred, open = false, unread, starred)
}

/**
 * What the top of the list widget shows at its size: the header (feather, name, running recording, record button) and, when
 * they are switched on, the filters and the button that adds audio. A home screen lays out nothing by itself that depends on
 * the room, so the widths are added up here, in dp. Those of texts are estimates on the generous side.
 *
 * The filters stand in the header when their shortest form fits there beside the time of a recording, otherwise in a row of
 * their own. A running recording does not change which of the two it is, so the list below never moves.
 */
data class WidgetBar(
    val feather: Boolean,
    val name: Boolean,
    /** "Recording…" beside the running time. */
    val label: Boolean,
    val filters: Place,
    /** "Unread 3" instead of the dot and the number. */
    val unreadWord: Boolean,
    /** Left and right in a filter, and before each, in dp: less where the filters move together to fit a narrow widget. */
    val padding: Int,
    val gap: Int,
    val addAudio: Place,
) {
    enum class Place { None, Header, Row }

    companion object {
        /**
         * @param width of the widget, 0 as long as the home screen has not told it; [height] likewise
         * @param fontScale the phone's font size
         * @param time how many characters the running time has (5 for 00:00), 0 when nothing is recorded
         * @param label how many characters "Recording…" has, and [unreadWord] "Unread 3"
         */
        fun of(
            width: Int, height: Int, fontScale: Float, filters: Boolean, addAudio: Boolean,
            unread: Int, unreadWord: Int, time: Int, label: Int,
        ): WidgetBar {
            val full = (if (width > 0) width else UNKNOWN_WIDTH).toFloat()
            val add = if (addAudio) ADD_AUDIO else 0f
            // At least two digits, so that the filters do not change places with the tenth new recording.
            val others = STAR + PILL_PADDING + LONG_CHARS * FILTER_SP * fontScale * LETTER_EM + 3 * GAP
            val short = UNREAD_AROUND + maxOf(2, unread.toString().length) * FILTER_SP * fontScale * DIGIT_EM + others
            val word = UNREAD_AROUND + unreadWord * FILTER_SP * fontScale * LETTER_EM + others

            var room = full - HEADER_FIXED
            val inHeader = filters && room >= short + add + timeWidth(5, fontScale)
            val place = when {
                !filters -> Place.None
                inHeader -> Place.Header
                // Too low for the row and one recording below it.
                height in 1 until HEADER + ROW + ONE_NOTE -> Place.None
                else -> Place.Row
            }
            // Room for the time is always kept beside the filters: feather and name stay when a recording starts.
            if (inHeader) room -= short + timeWidth(maxOf(time, 5), fontScale)
            else if (time > 0) room -= timeWidth(time, fontScale)

            val addPlace = when {
                !addAudio -> Place.None
                place == Place.Row && short + add + ROW_EDGES <= full -> Place.Row
                room >= add -> Place.Header
                else -> Place.None
            }
            if (addPlace == Place.Header) room -= add
            val feather = room >= FEATHER
            if (feather) room -= FEATHER
            val nameWidth = NAME * fontScale + TEXT_MARGIN
            val name = room >= nameWidth
            if (name) room -= nameWidth
            val over = if (place == Place.Row) short + ROW_EDGES - full else 0f
            val gap = if (over > 6 * 5) NARROW_GAP else GAP
            return WidgetBar(
                feather = feather,
                name = name,
                label = time > 0 && room >= labelWidth(label, fontScale) + TEXT_MARGIN,
                filters = place,
                unreadWord = place == Place.Row && word + (if (addPlace == Place.Row) add else 0f) + ROW_EDGES <= full,
                padding = (PADDING - ceil((over - 3 * (GAP - gap)) / 6).toInt()).coerceIn(NARROW_PADDING, PADDING),
                gap = gap,
                addAudio = addPlace,
            )
        }

        /** Room for the digits of the running time, all of one width. */
        fun digitsWidth(chars: Int, fontScale: Float) = TIME_SP * fontScale * TIME_DIGIT_EM * chars

        /** Room for "Recording…"; should it be wider, it is cut short. */
        fun labelWidth(chars: Int, fontScale: Float) = TIME_SP * fontScale * LETTER_EM * chars + 6

        private fun timeWidth(chars: Int, fontScale: Float) = digitsWidth(chars, fontScale) + TIME_MARGINS

        /** The width assumed until the home screen has told the real one: the smallest the widget is added with. */
        private const val UNKNOWN_WIDTH = 250
        /** Height of the header, of the row with the filters and of one recording in the compact layout. */
        private const val HEADER = 52
        private const val ROW = 40
        private const val ONE_NOTE = 34
        /** Padding of the header and the record button with the room around its disc. */
        private const val HEADER_FIXED = 64f
        private const val FEATHER = 28f
        /** "Jotter" in the header with room to spare, at normal font size. */
        private const val NAME = 74f
        private const val TEXT_MARGIN = 8f
        /** The margins left and right of the running time. */
        private const val TIME_MARGINS = 14f
        /** Text size of "Recording…" and the time, sp; width of a digit of the time and of an average letter in text sizes. */
        private const val TIME_SP = 13f
        private const val TIME_DIGIT_EM = 0.62f
        private const val LETTER_EM = 0.6f

        /** The button that adds audio, and what stands left and right in the row of the filters. */
        private const val ADD_AUDIO = 40f
        private const val ROW_EDGES = 12f
        /** A filter: text size, the gap before it, its padding; dot and padding of "Unread"; the star; the letters of ">1m". */
        private const val FILTER_SP = 12f
        private const val DIGIT_EM = 0.6f
        private const val GAP = 6
        private const val NARROW_GAP = 2
        private const val PADDING = 11
        private const val NARROW_PADDING = 3
        private const val PILL_PADDING = 2f * PADDING
        private const val UNREAD_AROUND = PILL_PADDING + 13f
        private const val STAR = 40f
        private const val LONG_CHARS = 3.4f
    }
}
