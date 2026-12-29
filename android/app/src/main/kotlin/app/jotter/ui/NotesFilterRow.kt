package app.jotter.ui

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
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
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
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
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import app.jotter.R

/** The search field above the list and, below it, the filters and the order as chips. */
@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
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
    /** Whether "back" empties the search: not while something is open beside the list, which it closes first. */
    backClears: Boolean,
) {
    var typing by remember { mutableStateOf(false) }
    val focus = LocalFocusManager.current
    // The field is left when the keyboard is closed.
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
    val colors = MaterialTheme.colorScheme
    val hint = stringResource(R.string.search)

    Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp)) {
        BasicTextField(
            value = query,
            onValueChange = onQuery,
            modifier = Modifier.fillMaxWidth().onFocusChanged { typing = it.isFocused }.semantics { contentDescription = hint },
            singleLine = true,
            textStyle = MaterialTheme.typography.bodyLarge.copy(color = colors.onSurface),
            cursorBrush = SolidColor(Gold),
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
            keyboardActions = KeyboardActions(onSearch = { focus.clearFocus() }),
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
        Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            val chip = FilterChipDefaults.filterChipColors(selectedContainerColor = Gold, selectedLabelColor = Color(0xFF231A05))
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
}
