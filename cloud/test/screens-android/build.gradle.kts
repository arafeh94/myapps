plugins { alias(libs.plugins.android.application); alias(libs.plugins.kotlin.compose) }
// Screens of My Apps for Android, on this PC and without a phone: app/ itself, drawn by Robolectric. Its own project, so app/ needs nothing for it.
//     gradlew -p cloud/test/screens-android testDebugUnitTest          pictures: build/pictures
val app = "../../../app/src/main"
android {
    namespace = "com.arafeh.myapps"
    compileSdk { version = release(37) }
    defaultConfig {
        applicationId = "com.arafeh.myapps"; minSdk = 26; targetSdk = 36; versionCode = 1; versionName = "1"
        buildConfigField("String", "SERVER", "\"http://127.0.0.1:18471\""); buildConfigField("String", "GOOGLE", "\"\"") // the test itself answers there
    }
    buildFeatures { compose = true; buildConfig = true }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    sourceSets["main"].apply { manifest.srcFile("$app/AndroidManifest.xml"); kotlin.directories.add("$app/java"); kotlin.directories.add("../../../app/src/release/java"); res.directories.add("$app/res") }
    testOptions { unitTests.isIncludeAndroidResources = true; unitTests.all { it.maxHeapSize = "1g"; it.outputs.upToDateWhen { false }; it.testLogging { events("passed", "failed"); exceptionFormat = org.gradle.api.tasks.testing.logging.TestExceptionFormat.FULL } } }
}
dependencies {
    implementation(platform(libs.androidx.compose.bom)); implementation(libs.androidx.activity.compose); implementation(libs.androidx.compose.material3); implementation(libs.androidx.compose.ui); implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.lifecycle.runtime.ktx); implementation(libs.androidx.credentials); implementation(libs.androidx.credentials.play); implementation(libs.googleid); testImplementation(libs.junit); testImplementation("org.robolectric:robolectric:4.16.1")
}
