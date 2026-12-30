package app.jotter.ui

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateColorAsState
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsFocusedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.isImeVisible
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Star
import androidx.compose.material.icons.outlined.StarOutline
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import app.jotter.R
import app.jotter.core.Panes

/**
 * The row above the list: the search field, "Unread 3", the star (starred recordings only) and ">2m" (long ones only), as in
 * the Windows app. Where that does not fit into the [listWidth] (see Panes.shortFilters) "Unread" is only its dot and the
 * number, and while typing the field takes the room of the filters that are off. In the modern look the field is bigger, and
 * the filters and the order stand below it as chips.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun NotesFilterRow(
    query: String,
    onQuery: (String) -> Unit,
    unread: Int,
    unreadOnly: Boolean,
    onUnreadOnly: (Boolean) -> Unit,
    starredOnly: Boolean,
    onStarredOnly: (Boolean) -> Unit,
    longOnly: Boolean,
    onLongOnly: (Boolean) -> Unit,
    onAll: () -> Unit,
    sort: SortOrder,
    onSort: (SortOrder) -> Unit,
    listWidth: Dp,
    inPane: Boolean,
    /** Whether "back" empties the search: not while something is open beside the list, which it closes first. */
    backClears: Boolean,
) {
    val source = remember { MutableInteractionSource() }
    val typing by source.collectIsFocusedAsState()
    val focus = LocalFocusManager.current
    // The field is left when the keyboard is closed, so the filters come back.
    val keyboard = WindowInsets.isImeVisible
    var keyboardShown by remember { mutableStateOf(false) }
    LaunchedEffect(keyboard) {
        if (!keyboard && keyboardShown && typing) focus.clearFocus()
        keyboardShown = keyboard
    }
    BackHandler(enabled = typing || (backClears && query.isNotEmpty())) {
        focus.clearFocus()
        onQuery("")
    }

    if (ModernLook) {
        Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp)) {
            BigSearchField(query, onQuery, source, onDone = { focus.clearFocus() })
            FilterChips(unread, unreadOnly, onUnreadOnly, starredOnly, onStarredOnly, longOnly, onLongOnly, onAll, sort, onSort)
        }
        return
    }
    val label = stringResource(R.string.unread_count, unread)
    val hint = stringResource(R.string.search)
    val texts = MaterialTheme.typography.bodyMedium
    val density = LocalDensity.current
    val measurer = rememberTextMeasurer()
    val short = remember(listWidth, label, hint, texts, density, measurer) {
        fun width(text: String) = with(density) { measurer.measure(text, texts, softWrap = false, maxLines = 1).size.width.toDp().value }
        Panes.shortFilters(listWidth.value, width(hint), width(label), width(LONG_LABEL))
    }
    // The filters are 48 dp high and wide for the finger, a little more than what is drawn.
    Row(
        Modifier.fillMaxWidth().padding(start = if (inPane) 12.dp else 16.dp, end = if (inPane) 8.dp else 12.dp).heightIn(min = 48.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        SearchField(query, onQuery, typing, source, inPane, onDone = { focus.clearFocus() }, modifier = Modifier.weight(1f))
        AnimatedVisibility(!typing || unreadOnly) {
            FilterPill(unreadOnly, onUnreadOnly, label, Modifier.padding(start = if (inPane) 6.dp else 8.dp)) {
                Row(Modifier.padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(7.dp)) {
                    Box(Modifier.size(7.dp).background(Secondary, CircleShape))
                    Text(if (short) unread.toString() else label, style = MaterialTheme.typography.bodyMedium, maxLines = 1, softWrap = false)
                }
            }
        }
        AnimatedVisibility(!typing || starredOnly) {
            FilterPill(starredOnly, onStarredOnly, stringResource(R.string.starred_only), Modifier.padding(start = if (inPane) 2.dp else 4.dp)) {
                Box(Modifier.widthIn(min = 40.dp), contentAlignment = Alignment.Center) {
                    if (starredOnly) Icon(Icons.Filled.Star, null, Modifier.size(18.dp), tint = Secondary)
                    else Icon(Icons.Outlined.StarOutline, null, Modifier.size(18.dp))
                }
            }
        }
        AnimatedVisibility(!typing || longOnly) {
            FilterPill(longOnly, onLongOnly, stringResource(R.string.long_only), Modifier.padding(start = if (inPane) 2.dp else 4.dp)) {
                Text(LONG_LABEL, Modifier.padding(horizontal = 10.dp), style = texts, maxLines = 1, softWrap = false)
            }
        }
    }
}

/** The filter for recordings of two minutes or more ([app.jotter.core.NoteFilter.isLong]), the same in every language. */
private const val LONG_LABEL = ">2m"

@Composable
private fun SearchField(
    query: String, onQuery: (String) -> Unit, typing: Boolean, source: MutableInteractionSource, inPane: Boolean, onDone: () -> Unit, modifier: Modifier,
) {
    val colors = MaterialTheme.colorScheme
    val line by animateColorAsState(if (typing) Primary else colors.outlineVariant, label = "line")
    val hint = stringResource(R.string.search)
    BasicTextField(
        value = query,
        onValueChange = onQuery,
        modifier = modifier.semantics { contentDescription = hint },
        singleLine = true,
        textStyle = MaterialTheme.typography.bodyMedium.copy(color = colors.onSurface),
        cursorBrush = SolidColor(Primary),
        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
        keyboardActions = KeyboardActions(onSearch = { onDone() }),
        interactionSource = source,
    ) { field ->
        Row(
            // Set off from what is around it: the list beside a note has the panel's color itself.
            Modifier.heightIn(min = 36.dp).clip(CircleShape).background(if (inPane) colors.surface else colors.surfaceContainer).border(1.dp, line, CircleShape).padding(start = 11.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(Icons.Filled.Search, null, Modifier.size(18.dp), tint = colors.onSurfaceVariant)
            Box(Modifier.weight(1f).padding(start = 8.dp, end = 4.dp)) {
                if (query.isEmpty()) Text(hint, style = MaterialTheme.typography.bodyMedium, color = colors.onSurfaceVariant, maxLines = 1, softWrap = false)
                field()
            }
            if (query.isNotEmpty()) {
                Box(Modifier.size(36.dp).clip(CircleShape).clickable { onQuery("") }, contentAlignment = Alignment.Center) {
                    Icon(Icons.Filled.Close, stringResource(R.string.clear_search), Modifier.size(18.dp), tint = colors.onSurfaceVariant)
                }
            }
        }
    }
}

/** An outlined pill that is colored while its filter is on, like those of the Windows app. */
@Composable
private fun FilterPill(on: Boolean, onChange: (Boolean) -> Unit, description: String, modifier: Modifier, content: @Composable () -> Unit) {
    val colors = MaterialTheme.colorScheme
    val line by animateColorAsState(if (on) Primary else colors.outlineVariant, label = "line")
    val fill by animateColorAsState(SelectedRow.copy(alpha = if (on) 1f else 0f), label = "fill")
    Surface(
        checked = on,
        onCheckedChange = onChange,
        modifier = modifier.semantics { contentDescription = description },
        shape = CircleShape,
        color = fill,
        contentColor = if (on) colors.onSurface else colors.onSurfaceVariant,
        border = BorderStroke(1.dp, line),
    ) {
        Box(Modifier.heightIn(min = 36.dp), contentAlignment = Alignment.Center) { content() }
    }
}

/** The search field of the modern look. */
@Composable
private fun BigSearchField(query: String, onQuery: (String) -> Unit, source: MutableInteractionSource, onDone: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    val hint = stringResource(R.string.search)
    BasicTextField(
        value = query,
        onValueChange = onQuery,
        modifier = Modifier.fillMaxWidth().semantics { contentDescription = hint },
        singleLine = true,
        textStyle = MaterialTheme.typography.bodyLarge.copy(color = colors.onSurface),
        cursorBrush = SolidColor(Primary),
        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
        keyboardActions = KeyboardActions(onSearch = { onDone() }),
        interactionSource = source,
    ) { field ->
        Row(
            Modifier.heightIn(min = 52.dp).clip(CircleShape).background(colors.surfaceContainerHigh).padding(start = 18.dp, end = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(Icons.Filled.Search, null, Modifier.size(20.dp), tint = colors.onSurfaceVariant)
            Box(Modifier.weight(1f).padding(horizontal = 12.dp)) {
                if (query.isEmpty()) Text(hint, color = colors.onSurfaceVariant, maxLines = 1)
                field()
            }
            if (query.isNotEmpty()) IconButton(onClick = { onQuery("") }) {
                Icon(Icons.Filled.Close, stringResource(R.string.clear_search), tint = colors.onSurfaceVariant)
            }
        }
    }
}

/** The filters and the order in the modern look. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun FilterChips(
    unread: Int, unreadOnly: Boolean, onUnreadOnly: (Boolean) -> Unit, starredOnly: Boolean, onStarredOnly: (Boolean) -> Unit,
    longOnly: Boolean, onLongOnly: (Boolean) -> Unit, onAll: () -> Unit, sort: SortOrder, onSort: (SortOrder) -> Unit,
) {
    Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        val chip = FilterChipDefaults.filterChipColors(selectedContainerColor = PrimaryFill, selectedLabelColor = OnPrimaryFill)
        FilterChip(!unreadOnly && !starredOnly && !longOnly, onClick = onAll, label = { Text(stringResource(R.string.filter_all)) }, colors = chip)
        if (unread > 0 || unreadOnly) FilterChip(unreadOnly, onClick = { onUnreadOnly(!unreadOnly) }, label = { Text(stringResource(R.string.unread_count, unread)) }, colors = chip)
        FilterChip(starredOnly, onClick = { onStarredOnly(!starredOnly) }, label = { Text(stringResource(R.string.filter_starred)) }, colors = chip)
        FilterChip(longOnly, onClick = { onLongOnly(!longOnly) }, label = { Text(stringResource(R.string.filter_long)) }, colors = chip)
        Box {
            var open by remember { mutableStateOf(false) }
            val sortLabel = stringResource(R.string.sort)
            FilterChip(
                false, onClick = { open = true }, label = { Text(stringResource(sort.label)) },
                trailingIcon = { Icon(Icons.Filled.KeyboardArrowDown, sortLabel, Modifier.size(18.dp)) },
            )
            DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
                SortOrder.entries.forEach { order ->
                    DropdownMenuItem(
                        text = { Text(stringResource(order.label)) },
                        trailingIcon = { if (order == sort) Icon(Icons.Filled.Check, null) },
                        onClick = { open = false; onSort(order) },
                    )
                }
            }
        }
    }
}
