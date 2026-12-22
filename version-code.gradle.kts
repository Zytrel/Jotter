import java.util.Properties

// Android versionCode for phone and watch, following Google's example scheme for Wear OS
// (https://developer.android.com/training/wearables/packaging): TT PPP RR VV
//   TT  targetSdk of the app
//   PPP product version from versionName (1.1.3-Alpha3 -> 113)
//   RR  release stage from versionName: AlphaN = 1N (11-19), BetaN = 2N (21-29), final version = 30
//   VV  app variant and upload: phone 01-49 (phoneUpload), watch 51-99 (50 + watchUpload)
// This script provides the PPP RR VV part of both apps; each app puts its own targetSdk in front.
// versionName is what people see; this number only tells Android and Play which build is newer.
val version = Properties().apply { buildscript.sourceFile!!.resolveSibling("version.properties").inputStream().use { load(it) } }
val versionName: String = version.getProperty("versionName")

// One digit each for X, Y, Z and N, otherwise two versions could end up with the same code.
val parts = requireNotNull(Regex("""^(\d)\.(\d)\.(\d)(?:-(Alpha|Beta)([1-9]))?$""").find(versionName)) {
    "version.properties: versionName '$versionName' must be X.Y.Z, X.Y.Z-AlphaN or X.Y.Z-BetaN (X, Y, Z from 0 to 9, N from 1 to 9)"
}.groupValues
val product = (parts[1] + parts[2] + parts[3]).toInt()
val stage = when (parts[4]) {
    "Alpha" -> 10 + parts[5].toInt()
    "Beta" -> 20 + parts[5].toInt()
    else -> 30
}

fun upload(key: String): Int = requireNotNull(version.getProperty(key)?.toIntOrNull()?.takeIf { it in 1..49 }) {
    "version.properties: $key must be a number from 1 to 49"
}

val base = product * 10_000 + stage * 100
extra["jotterPhoneCode"] = base + upload("phoneUpload")
extra["jotterWatchCode"] = base + 50 + upload("watchUpload")
