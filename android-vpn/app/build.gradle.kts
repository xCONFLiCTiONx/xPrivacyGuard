plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
    id("com.google.devtools.ksp")
    id("androidx.room")
}

val releaseKeystorePath = providers.environmentVariable("XPRIVACYGUARD_KEYSTORE_PATH").orNull
    ?: providers.environmentVariable("XPRIVACYVPN_KEYSTORE_PATH").orNull
val releaseKeystorePassword = providers.environmentVariable("XPRIVACYGUARD_KEYSTORE_PASSWORD").orNull
    ?: providers.environmentVariable("XPRIVACYVPN_KEYSTORE_PASSWORD").orNull
val releaseKeyAlias = providers.environmentVariable("XPRIVACYGUARD_KEY_ALIAS").orNull
    ?: providers.environmentVariable("XPRIVACYVPN_KEY_ALIAS").orNull
val releaseKeyPassword = providers.environmentVariable("XPRIVACYGUARD_KEY_PASSWORD").orNull
    ?: providers.environmentVariable("XPRIVACYVPN_KEY_PASSWORD").orNull
val buildUnsignedRelease = providers.environmentVariable("XPRIVACYGUARD_UNSIGNED")
    .orNull
    ?.equals("true", ignoreCase = true) == true
val hasReleaseSigning = listOf(
    releaseKeystorePath,
    releaseKeystorePassword,
    releaseKeyAlias,
    releaseKeyPassword
).all { !it.isNullOrBlank() }


android {
    namespace = "com.xconflictionx.xprivacyguard"
    compileSdk = 36

    defaultConfig {
        applicationId = "com.xconflictionx.xprivacyguard"
        minSdk = 26
        targetSdk = 36
        versionCode = 8
        versionName = "2.0.0"

        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"

        ndk {
            abiFilters += setOf("arm64-v8a", "x86_64")
        }

        externalNativeBuild {
            cmake {
                cppFlags += "-std=c++17"
                arguments += "-DANDROID_STL=c++_shared"
            }
        }
    }

    signingConfigs {
        if (hasReleaseSigning) {
            create("release") {
                storeFile = file(releaseKeystorePath!!)
                storePassword = releaseKeystorePassword
                keyAlias = releaseKeyAlias
                keyPassword = releaseKeyPassword
            }
        }
    }

    buildTypes {
        release {
            if (hasReleaseSigning) {
                signingConfig = signingConfigs.getByName("release")
            } else if (!buildUnsignedRelease) {
                signingConfig = signingConfigs.getByName("debug")
            }
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
        }
        debug {
            if (hasReleaseSigning) {
                signingConfig = signingConfigs.getByName("release")
            }
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    buildFeatures {
        compose = true
    }

    dependenciesInfo {
        // Required for F-Droid reproducible/FOSS builds: disables Google's
        // encrypted dependency metadata block inside the APK signing block.
        includeInApk = false
        includeInBundle = false
    }

    dependenciesInfo {
        // Required for F-Droid reproducible/FOSS builds: disables Google's
        // encrypted dependency metadata block inside the APK signing block.
        includeInApk = false
        includeInBundle = false
    }

    externalNativeBuild {
        cmake {
            path = file("src/main/cpp/CMakeLists.txt")
            version = "3.22.1"
        }
    }

    packaging {
        resources {
            excludes += "/META-INF/{AL2.0,LGPL2.1}"
            excludes += "META-INF/versions/9/OSGI-INF/MANIFEST.MF"
        }
    }
}

room {
    schemaDirectory("$projectDir/schemas")
}

dependencies {
    val composeBom = platform("androidx.compose:compose-bom:2024.11.00")
    implementation(composeBom)
    androidTestImplementation(composeBom)

    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.lifecycle:lifecycle-runtime-ktx:2.8.3")
    implementation("androidx.lifecycle:lifecycle-viewmodel-compose:2.8.3")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.ui:ui-graphics")
    implementation("androidx.compose.ui:ui-tooling-preview")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")

    // BouncyCastle for WireGuard cryptography (X25519, ChaCha20-Poly1305, BLAKE2s)
    implementation("org.bouncycastle:bcprov-jdk18on:1.80.2")

    // Call Guard Shield: Room, DataStore, WorkManager, Gson
    implementation("androidx.room:room-runtime:2.8.4")
    implementation("androidx.room:room-ktx:2.8.4")
    ksp("androidx.room:room-compiler:2.8.4")
    implementation("androidx.datastore:datastore-preferences:1.2.1")
    implementation("androidx.work:work-runtime-ktx:2.11.2")
    implementation("com.google.code.gson:gson:2.11.0")

    testImplementation("junit:junit:4.13.2")
    testImplementation("org.jetbrains.kotlinx:kotlinx-coroutines-test:1.9.0")
    debugImplementation("androidx.compose.ui:ui-tooling")
}
