import java.security.MessageDigest
import java.util.Properties
import org.gradle.api.file.DirectoryProperty
import org.gradle.api.file.ConfigurableFileCollection
import org.gradle.api.tasks.InputFiles
import org.gradle.api.tasks.OutputDirectory
import org.gradle.api.tasks.PathSensitive
import org.gradle.api.tasks.PathSensitivity
import org.gradle.api.tasks.TaskAction


plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

// Version shared with Windows and Wear: version.properties in the repo root.
val jotterVersion = Properties().apply { file("../../version.properties").inputStream().use { load(it) } }
apply(from = "../../version-code.gradle.kts")
// Read here: inside android { defaultConfig { } }, "extra" would mean that block's own properties.
val jotterPhoneCode = extra["jotterPhoneCode"] as Int
// Whether this build updates itself from the GitHub releases. Without it (-Pjotter.selfUpdate=false, for Google Play, which
// does not allow it) the settings page, the checks and the permissions for it are not there.
val selfUpdate = providers.gradleProperty("jotter.selfUpdate").map { it.toBoolean() }.getOrElse(true)

android {
    // The package of the code. Independent of the applicationId, by which Android and Google know the app.
    namespace = "app.jotter"
    compileSdk = 36

    defaultConfig {
        // The watch app has the same one (wear/app/build.gradle.kts). Google sign-in knows the app by it and by the signing key,
        // see docs/android-google-drive.md. Up to 1.3.0-Alpha2 it was app.jotter.
        applicationId = "pjisoft.zytrel.jotter"
        minSdk = 26
        targetSdk = 36
        // TT PPP RR VV, see version-code.gradle.kts.
        versionCode = targetSdk!! * 10_000_000 + jotterPhoneCode
        versionName = jotterVersion.getProperty("versionName")
        buildConfigField("boolean", "SELF_UPDATE", "$selfUpdate")
        // The speech recognition libraries: phones (32 and 64 bit). Debug builds add the 64-bit emulator, see buildTypes.
        ndk { abiFilters += listOf("arm64-v8a", "armeabi-v7a") }
    }

    // Shared public debug key (see signing/README.md): phone and watch must be signed alike for the Data Layer.
    signingConfigs {
        getByName("debug") {
            storeFile = rootProject.file("../signing/jotter-debug.keystore")
            storePassword = "android"
            keyAlias = "androiddebugkey"
            keyPassword = "android"
        }
        // Release key lives outside the repo, see signing/README.md. Without it release builds stay unsigned.
        val props = Properties()
        rootProject.file("../keystore.properties").takeIf { it.exists() }?.inputStream()?.use { props.load(it) }
        fun prop(key: String, env: String): String? = props.getProperty(key) ?: System.getenv(env)
        val releaseStore = prop("storeFile", "JOTTER_KEYSTORE_FILE")
        if (releaseStore != null) {
            create("release") {
                storeFile = file(releaseStore)
                storePassword = prop("storePassword", "JOTTER_KEYSTORE_PASSWORD")
                keyAlias = prop("keyAlias", "JOTTER_KEY_ALIAS") ?: "jotter"
                keyPassword = prop("keyPassword", "JOTTER_KEY_PASSWORD") ?: storePassword
            }
        }
    }

    buildTypes {
        debug {
            // For the emulator only; about 40 MB that a release APK does not need.
            ndk { abiFilters += "x86_64" }
        }
        release {
            signingConfigs.findByName("release")?.let { signingConfig = it }
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
    buildFeatures {
        compose = true
        buildConfig = true
    }

    // Whisper/Wear deps may add duplicate license files.
    packaging { resources.excludes += "/META-INF/{AL2.0,LGPL2.1}" }
}

/** A downloaded library that is not what was tested stops the build. */
abstract class CheckSherpa : DefaultTask() {
    @get:InputFiles
    @get:PathSensitive(PathSensitivity.NAME_ONLY)
    abstract val library: ConfigurableFileCollection

    @TaskAction
    fun check() {
        val file = library.singleFile
        val sum = MessageDigest.getInstance("SHA-256").digest(file.readBytes()).joinToString("") { "%02x".format(it) }
        require(sum == "1a0408dd0b315e20c2f7a340476c56e5581e923f44e0dc38e9f7750640905efc") { "Unexpected content of ${file.name}: $sum" }
    }
}

val sherpaLibrary = configurations.detachedConfiguration(dependencies.create("com.k2fsa:sherpa-onnx:2.0.4@aar"))
val checkSherpa = tasks.register<CheckSherpa>("checkSherpa") { library.from(sherpaLibrary) }
tasks.named("preBuild") { dependsOn(checkSherpa) }

/** Puts the repository's RELEASENOTES.md and RELEASENOTES.de.md into the app's assets, for the in-app release notes. */
abstract class CopyReleaseNotes : DefaultTask() {
    @get:InputFiles
    @get:PathSensitive(PathSensitivity.NAME_ONLY)
    abstract val sources: ConfigurableFileCollection

    @get:OutputDirectory
    abstract val output: DirectoryProperty

    @TaskAction
    fun copy() {
        val dir = output.get().asFile
        dir.mkdirs()
        sources.forEach { it.copyTo(dir.resolve(it.name), overwrite = true) }
    }
}

val copyReleaseNotes = tasks.register<CopyReleaseNotes>("copyReleaseNotes") {
    sources.from(rootProject.file("../RELEASENOTES.md"), rootProject.file("../RELEASENOTES.de.md"))
}

androidComponents {
    onVariants { variant ->
        variant.sources.assets?.addGeneratedSourceDirectory(copyReleaseNotes, CopyReleaseNotes::output)
        if (selfUpdate) variant.sources.manifests.addStaticManifestFile("src/selfUpdate/AndroidManifest.xml")
    }
}

dependencies {
    implementation(project(":core"))
    implementation("com.k2fsa:sherpa-onnx:2.0.4@aar")
    implementation(platform("androidx.compose:compose-bom:2024.10.01"))
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.ui:ui-tooling-preview")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.lifecycle:lifecycle-viewmodel-compose:2.8.7")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.8.7")
    implementation("androidx.documentfile:documentfile:1.0.1")
    implementation("androidx.security:security-crypto:1.1.0-alpha06")
    implementation("androidx.work:work-runtime-ktx:2.11.2")
    implementation("com.google.android.gms:play-services-wearable:18.2.0")
    // Sign in with Google (Authorization API) for the optional Drive upload.
    implementation("com.google.android.gms:play-services-auth:21.3.0")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-play-services:1.9.0")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")
}
