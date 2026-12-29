package app.jotter.ui

import android.content.Context
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.OpenInNew
import androidx.compose.material.icons.filled.BugReport
import androidx.compose.material.icons.filled.Computer
import androidx.compose.material.icons.filled.Gavel
import androidx.compose.material.icons.filled.Home
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.layout.FirstBaseline
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.jotter.R
import app.jotter.core.ReleaseNotes
import app.jotter.core.ReleaseEntry
import kotlin.math.roundToInt

const val HOMEPAGE_URL = "https://pji-soft.github.io/Jotter/"
const val REPO_URL = "https://github.com/Zytrel/Jotter"
private const val LICENSE_URL = "https://www.gnu.org/licenses/gpl-3.0.html"

/** The installed version, for example "1.1.2-Alpha1". */
fun appVersion(context: Context): String = try {
    context.packageManager.getPackageInfo(context.packageName, 0).versionName.orEmpty()
} catch (_: Exception) {
    ""
}

/** Logo, name and version, then links (homepage, the Windows app, license, issues) and credits. */
@Composable
fun AboutScreen(onReleaseNotes: () -> Unit) {
    val context = LocalContext.current
    val uri = LocalUriHandler.current
    val version = remember { appVersion(context) }
    val colors = MaterialTheme.colorScheme
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 24.dp)) {
        Column(Modifier.padding(horizontal = 16.dp)) { Group { NavRow(stringResource(R.string.release_notes), stringResource(R.string.release_notes_summary), onClick = onReleaseNotes) } }
        Column(Modifier.fillMaxWidth().padding(top = 8.dp, bottom = 20.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            Image(painterResource(R.drawable.ic_splash), null, Modifier.size(150.dp))
            Text("Jotter", fontFamily = SerifDisplay, fontSize = 34.sp, color = colors.onSurface)
            Spacer(Modifier.height(8.dp))
            Surface(shape = RoundedCornerShape(50), color = colors.surfaceContainerHigh) {
                Text(
                    stringResource(R.string.about_version, version),
                    Modifier.padding(horizontal = 14.dp, vertical = 5.dp),
                    style = MaterialTheme.typography.labelLarge,
                    color = colors.primary,
                )
            }
            Spacer(Modifier.height(14.dp))
            Text(
                stringResource(R.string.about_tagline),
                Modifier.padding(horizontal = 40.dp),
                fontFamily = Serif,
                fontSize = 17.sp,
                textAlign = TextAlign.Center,
                color = colors.onSurfaceVariant,
            )
        }
        HorizontalDivider()
        LinkRow(Icons.Filled.Home, stringResource(R.string.about_homepage), "pji-soft.github.io/Jotter") { uri.openUri(HOMEPAGE_URL) }
        // The desktop app is the other half of Jotter; the homepage has its download.
        LinkRow(Icons.Filled.Computer, stringResource(R.string.about_windows), stringResource(R.string.about_windows_hint)) { uri.openUri(HOMEPAGE_URL) }
        LinkRow(Icons.Filled.Gavel, stringResource(R.string.about_license), "GPL-3.0-or-later") { uri.openUri(LICENSE_URL) }
        LinkRow(Icons.Filled.BugReport, stringResource(R.string.about_issues), null) { uri.openUri("$REPO_URL/issues") }
        HorizontalDivider()

        Text(
            stringResource(R.string.about_credits).uppercase(),
            Modifier.padding(start = 20.dp, top = 20.dp, bottom = 6.dp),
            style = MaterialTheme.typography.labelMedium,
            color = colors.primary,
        )
        Credit(stringResource(R.string.credit_author), "Zytrel")
        Credit("Newsreader", stringResource(R.string.credit_newsreader))
        Credit("Whisper", stringResource(R.string.credit_whisper))
        Credit("Parakeet v3 (NVIDIA, CC BY 4.0), sherpa-onnx, ONNX Runtime", stringResource(R.string.credit_speech))
        Credit("Jetpack Compose, Kotlin, OkHttp", stringResource(R.string.credit_libraries))
        Spacer(Modifier.height(16.dp))
        Text(
            stringResource(R.string.about_warranty),
            Modifier.padding(horizontal = 20.dp),
            style = MaterialTheme.typography.bodySmall,
            color = colors.onSurfaceVariant,
        )
    }
}

@Composable
private fun LinkRow(icon: ImageVector, title: String, detail: String?, onClick: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    Row(
        Modifier.fillMaxWidth().clickable(onClick = onClick).padding(horizontal = 20.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, null, tint = colors.primary)
        Spacer(Modifier.width(18.dp))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.bodyLarge)
            if (detail != null) Text(detail, style = MaterialTheme.typography.bodySmall, color = colors.onSurfaceVariant)
        }
        Icon(
            Icons.AutoMirrored.Filled.OpenInNew,
            null,
            Modifier.size(18.dp),
            tint = colors.onSurfaceVariant,
        )
    }
}

@Composable
private fun Credit(name: String, what: String) {
    Column(Modifier.fillMaxWidth().padding(horizontal = 20.dp, vertical = 6.dp)) {
        Text(name, style = MaterialTheme.typography.bodyMedium)
        Text(what, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

/** The release notes: RELEASENOTES.md or its German twin from the app's assets (copied in at build time), one section per release. */
@Composable
fun ReleaseNotesScreen() {
    val context = LocalContext.current
    val language = LocalConfiguration.current.locales[0].language
    val releases = remember(language) {
        fun read(name: String) = try {
            ReleaseNotes.parse(context.assets.open(name).bufferedReader().use { it.readText() })
        } catch (_: Exception) {
            emptyList()
        }
        (if (language == "de") read("RELEASENOTES.de.md") else emptyList()).ifEmpty { read("RELEASENOTES.md") }
    }
    val current = remember { appVersion(context) }
    if (releases.isEmpty()) {
        Box(Modifier.fillMaxSize().padding(24.dp), contentAlignment = Alignment.Center) {
            Text(stringResource(R.string.release_notes_missing), color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        return
    }
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = 24.dp)) {
        items(releases, key = { it.version }) { release -> ReleaseSection(release, installed = release.version.equals(current, ignoreCase = true)) }
    }
}

@Composable
private fun ReleaseSection(release: ReleaseEntry, installed: Boolean) {
    val colors = MaterialTheme.colorScheme
    val unreleased = release.version.equals("Unreleased", ignoreCase = true)
    val versionSize = 22.sp
    // Half the height of Newsreader's digits and capitals (0.69 em): the badge is centred on what is seen, not on the line box.
    val halfCapHeight = with(LocalDensity.current) { (versionSize.toPx() * 0.69f / 2).roundToInt() }
    Column(Modifier.fillMaxWidth().padding(start = 20.dp, end = 20.dp, top = 20.dp)) {
        Row {
            Text(
                if (unreleased) stringResource(R.string.release_notes_unreleased) else release.version,
                fontFamily = SerifDisplay,
                fontSize = versionSize,
                color = colors.onSurface,
                modifier = Modifier.alignBy { it[FirstBaseline] - halfCapHeight },
            )
            if (installed) {
                Spacer(Modifier.width(10.dp))
                Surface(shape = RoundedCornerShape(50), color = colors.primary, modifier = Modifier.alignBy { it.measuredHeight / 2 }) {
                    Text(
                        stringResource(R.string.release_notes_installed),
                        Modifier.padding(horizontal = 8.dp, vertical = 2.dp),
                        style = MaterialTheme.typography.labelSmall,
                        color = colors.onPrimary,
                    )
                }
            }
        }
        release.date?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = colors.onSurfaceVariant) }
        Spacer(Modifier.height(8.dp))
        release.groups.forEach { group ->
            group.title?.let {
                Text(it.uppercase(), Modifier.padding(top = 10.dp, bottom = 2.dp), style = MaterialTheme.typography.labelMedium, color = colors.primary)
            }
            ReleaseNotes.forAndroid(group).forEach { item ->
                Row(Modifier.padding(vertical = 3.dp)) {
                    Box(Modifier.padding(top = 8.dp, end = 12.dp).size(5.dp).clip(CircleShape).background(colors.primary))
                    Text(item, style = MaterialTheme.typography.bodyMedium)
                }
            }
        }
        Spacer(Modifier.height(12.dp))
        HorizontalDivider()
    }
}
