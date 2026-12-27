buildscript {
    dependencies { classpath("org.jetbrains.kotlin:kotlin-gradle-plugin:2.4.21") }   // the one bundled with the Android plugin can't run on JDK 25
}

plugins {
    id("com.android.application") version "9.5.3"
    id("org.jetbrains.kotlin.plugin.compose") version "2.4.21"
}

// What makes this Jarvis instead of Aurafall for Android. The texts call the app on the Mac by the same name. The original has "Aurafall", "local.aurafall.phone" and "aurafall".
val appName = "Jarvis"
val appId = "app.jarvis.phone"
val linkScheme = "jarvis"   // links that open this app and no other; aurafall: works too

base.archivesName = appName

android {
    namespace = "local.aurafall.phone"
    compileSdk { version = release(37) { minorApiLevel = 2 } }
    buildToolsVersion = "37.0.0"
    defaultConfig {
        applicationId = appId
        resValue("string", "app_name", appName)
        buildConfigField("String", "NAME", "\"$appName\"")
        buildConfigField("String", "SCHEME", "\"$linkScheme\"")
        manifestPlaceholders["scheme"] = linkScheme
        minSdk = 29
        targetSdk = 37
        versionCode = 4
        versionName = "1.3"
    }
    buildFeatures {
        compose = true
        buildConfig = true
        resValues = true
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"))
            // Unsigned unless the publisher provides the upload key outside the checkout.
            if (System.getenv("JARVIS_UPLOAD_STORE") != null) {
                signingConfig = signingConfigs.create("upload") {
                    storeFile = file(requireNotNull(System.getenv("JARVIS_UPLOAD_STORE")))
                    storePassword = requireNotNull(System.getenv("JARVIS_STORE_PASSWORD"))
                    keyAlias = requireNotNull(System.getenv("JARVIS_UPLOAD_ALIAS"))
                    keyPassword = requireNotNull(System.getenv("JARVIS_KEY_PASSWORD"))
                }
            }
        }
        create("personal") {
            initWith(getByName("release"))
            signingConfig = signingConfigs.getByName("debug")
            matchingFallbacks += "release"
        }
    }
    sourceSets.getByName("personal").setRoot("src/release")
    packaging { resources.excludes += "/META-INF/**" }
}

dependencies {
    implementation(platform("androidx.compose:compose-bom:2026.12.00"))
    implementation("androidx.compose.material3:material3")
    implementation("androidx.activity:activity-compose:1.13.1")
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20261213")   // Android's own is only a stub in unit tests
}
