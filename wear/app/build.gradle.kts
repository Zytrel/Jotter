import java.util.Properties


plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

// Version shared with Windows and Wear: version.properties in the repo root.
val jotterVersion = Properties().apply { file("../../version.properties").inputStream().use { load(it) } }
apply(from = "../../version-code.gradle.kts")
// Read here: inside android { defaultConfig { } }, "extra" would mean that block's own properties.
val jotterWatchCode = extra["jotterWatchCode"] as Int
// Whether this app installs new versions that the phone sends; false for Google Play, see android/app/build.gradle.kts.
val selfUpdate = providers.gradleProperty("jotter.selfUpdate").map { it.toBoolean() }.getOrElse(true)

android {
    namespace = "app.jotter.wear"
    compileSdk = 35

    defaultConfig {
        // Must match the phone app: the Wearable Data Layer only connects apps with the same application ID.
        applicationId = "pjisoft.zytrel.jotter"
        minSdk = 30
        targetSdk = 35
        // TT PPP RR VV, see version-code.gradle.kts.
        versionCode = targetSdk!! * 10_000_000 + jotterWatchCode
        versionName = jotterVersion.getProperty("versionName")
        buildConfigField("boolean", "SELF_UPDATE", "$selfUpdate")
        resourceConfigurations += listOf("en", "de")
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
        release {
            signingConfigs.findByName("release")?.let { signingConfig = it }
            isMinifyEnabled = false
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
    buildFeatures {
        compose = true
        buildConfig = true
    }
}

androidComponents {
    onVariants { variant -> if (selfUpdate) variant.sources.manifests.addStaticManifestFile("src/selfUpdate/AndroidManifest.xml") }
}

dependencies {
    implementation(platform("androidx.compose:compose-bom:2024.12.01"))
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.wear.compose:compose-material:1.4.0")
    implementation("androidx.wear.compose:compose-foundation:1.4.0")
    implementation("androidx.activity:activity-compose:1.9.3")
    // play-services pulls in an old fragment version that breaks the activity result APIs.
    implementation("androidx.fragment:fragment:1.8.5")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.8.7")
    implementation("androidx.work:work-runtime-ktx:2.10.0")
    implementation("com.google.android.gms:play-services-wearable:18.2.0")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-play-services:1.9.0")

    implementation("androidx.wear.tiles:tiles:1.5.0")
    implementation("androidx.wear.protolayout:protolayout:1.3.0")
    implementation("androidx.wear:wear-ongoing:1.0.0")
    implementation("androidx.wear:wear-remote-interactions:1.1.0")
    implementation("com.google.guava:guava:33.3.1-android")

    testImplementation("junit:junit:4.13.2")
    // The real org.json; android.jar only has stubs of it for unit tests.
    testImplementation("org.json:json:20240303")
}
