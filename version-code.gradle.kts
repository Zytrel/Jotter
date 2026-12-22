import java.util.Properties

// Android versionCode for phone and watch, following Google's example scheme for Wear OS
// (https://developer.android.com/training/wearables/packaging): TT PPP RR VV
//   TT  targetSdk of the app
//   PPP product version from versionName (1.1.3-Alpha3 -> 113)
//   RR  versionRelease from version.properties
//   VV  app variant: 01 phone, 51 watch
// This script provides the PPP RR part; each app adds its own targetSdk and variant.
val version = Properties().apply { buildscript.sourceFile!!.resolveSibling("version.properties").inputStream().use { load(it) } }
val versionName: String = version.getProperty("versionName")

// Each part is a single digit, otherwise two versions could end up with the same code.
val product = requireNotNull(Regex("""^(\d)\.(\d)\.(\d)(-.+)?$""").find(versionName)) {
    "version.properties: versionName '$versionName' must be X.Y.Z or X.Y.Z-suffix with X, Y and Z from 0 to 9"
}.groupValues.subList(1, 4).joinToString("").toInt()

val release = requireNotNull(version.getProperty("versionRelease")?.toIntOrNull()?.takeIf { it in 1..99 }) {
    "version.properties: versionRelease must be a number from 1 to 99"
}

extra["jotterVersionCodeBase"] = product * 10_000 + release * 100
