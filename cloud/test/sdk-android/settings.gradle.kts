pluginManagement { repositories { google(); mavenCentral(); gradlePluginPortal() } }
plugins { id("com.android.library") version "9.5.0" apply false }
dependencyResolutionManagement { repositories { google(); mavenCentral() } }
rootProject.name = "sdk-android-test"
