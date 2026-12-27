plugins { id("com.android.library") }
// The SDK is its own project: github.com/arafeh94/myapps-sdk
val sdk = System.getenv("MYAPPS_SDK") ?: "${System.getProperty("user.home")}/Projects/myapps-sdk"
android {
    namespace = "com.arafeh.sdktest"
    compileSdk { version = release(37) }
    defaultConfig { minSdk = 26 }
    sourceSets["main"].kotlin.directories.add("$sdk/android")
    sourceSets["main"].kotlin.directories.add("../../../app/src/main/java/com/arafeh/myapps/ai") // the side of My Apps, for questions to the AI
    testOptions { unitTests.isIncludeAndroidResources = true; unitTests.all { it.maxHeapSize = "512m"; it.outputs.upToDateWhen { false }; it.testLogging { events("passed", "failed"); showStandardStreams = true; exceptionFormat = org.gradle.api.tasks.testing.logging.TestExceptionFormat.FULL } } }
}
dependencies { testImplementation("junit:junit:4.13.2"); testImplementation("org.robolectric:robolectric:4.16.1") }
