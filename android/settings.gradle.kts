pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "NotchIsland"

// Platform-independent logic: builds and tests on any machine with a JDK.
include(":core")
// The Android app needs the Android SDK. Build only the core with -PcoreOnly.
if (!providers.gradleProperty("coreOnly").isPresent) {
    include(":app")
}
