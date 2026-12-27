plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.compose)
}

android {
    namespace = "com.arafeh.myapps"
    compileSdk {
        version = release(37)
    }

    defaultConfig {
        applicationId = "com.arafeh.myapps"
        minSdk = 26
        // 36 on purpose: apps that target 37 can't reach local addresses without ACCESS_LOCAL_NETWORK,
        // and Google doesn't say if Tailscale's 100.x addresses count. Try it on a phone before raising this.
        targetSdk = 36
        versionCode = 7
        versionName = "1.6"
        buildConfigField("String", "SERVER", "\"https://ocivm0.tail663633.ts.net:10000\"")
        buildConfigField("String", "GOOGLE", "\"106179346401-5dc9vgmi5v00scoo15ivrbsrtsao4s2a.apps.googleusercontent.com\"") // "web" in docs/google-clients.json: Google makes its answers for our server
    }

    buildTypes {
        debug {
            // Try the app against a server on this PC: gradlew installDebug -Pserver=http://10.0.2.2:8099
            (findProperty("server") as String?)?.let { buildConfigField("String", "SERVER", "\"$it\"") }
            buildConfigField("String", "STAND_IN", "\"${findProperty("google") ?: ""}\"") // cloud/test/phone.js
        }
        release {
            optimization {
                enable = true
            }
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    buildFeatures {
        compose = true
        buildConfig = true
    }
}

dependencies {
    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.compose.material3)
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.lifecycle.runtime.ktx)
    implementation(libs.androidx.credentials)
    implementation(libs.androidx.credentials.play)
    implementation(libs.googleid)
    testImplementation(libs.junit)
    testImplementation(libs.json)
}
