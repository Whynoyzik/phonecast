plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

android {
    namespace = "com.vibe.phonecast"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.vibe.phonecast"
        minSdk = 26
        // 34, а не 35: на 35 система принудительно рисует окно под статус-баром.
        targetSdk = 34
        versionCode = 1
        versionName = "0.1"
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"))
            // Для личного использования подписываем отладочным ключом.
            signingConfig = signingConfigs.getByName("debug")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
}

// Зависимостей нет намеренно: только системные API Android.
// Это даёт маленький APK и минимальный расход памяти.
