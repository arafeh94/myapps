plugins { id("com.android.application") }
// A small app in the place of ClipVault, with the SDK as an app copies it: also the check that the SDK still suits minSdk 21.
val sdk = System.getenv("MYAPPS_SDK") ?: "${System.getProperty("user.home")}/Projects/myapps-sdk"
android {
    namespace = "com.arafeh.aitest"
    compileSdk { version = release(37) }
    defaultConfig { applicationId = "com.arafeh.clipvault.debug"; minSdk = 21; targetSdk = 36; versionCode = 1; versionName = "1" }
    sourceSets["main"].kotlin.directories.add("$sdk/android")
    lint { checkOnly += "NewApi"; abortOnError = true }
}
