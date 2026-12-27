plugins { id("com.android.application") }
// A small app in the place of ClipVault, with the SDK as an app copies it.
val sdk = System.getenv("MYAPPS_SDK") ?: "${System.getProperty("user.home")}/Projects/myapps-sdk"
android {
    namespace = "com.arafeh.aijoint"
    compileSdk { version = release(37) }
    defaultConfig { applicationId = "com.arafeh.clipvault.debug"; minSdk = 21; targetSdk = 36; versionCode = 1; versionName = "1" }
    // "field" is only a text field, in an app that has nothing to do with My Apps: for the keyboard of the real ClipVault, which has the id of the other one.
    flavorDimensions += "for"; productFlavors { create("joint"); create("field") { applicationId = "com.arafeh.aijoint.field" } }
    sourceSets["main"].kotlin.directories.add("$sdk/android")
    lint { checkOnly += "NewApi"; abortOnError = true }
}
