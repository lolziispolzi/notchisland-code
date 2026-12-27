package io.github.notchisland.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

/** A release on the public downloads page. */
data class AvailableUpdate(val version: String, val notes: String, val assets: Map<String, String>, val pageUrl: String) {
    /** The Android download. */
    val apkName: String get() = "NotchIsland-Android-$version.apk"
    val apkUrl: String? get() = assets[apkName]
}

/**
 * Finds newer versions on the public downloads repository, the same place people download
 * NotchIsland from. Uses GitHub's public API: no account or key.
 */
object Updates {
    const val REPOSITORY = "lolziispolzi/notchisland-releases"
    const val LATEST_URL = "https://api.github.com/repos/$REPOSITORY/releases/latest"
    /** Checks at most this often. */
    const val CHECK_INTERVAL_MILLIS = 6 * 3_600_000L

    private val json = Json { ignoreUnknownKeys = true }

    /** Reads GitHub's "latest release" reply. Null if it can't be read. */
    fun parse(text: String): AvailableUpdate? = try {
        val root = json.parseToJsonElement(text) as JsonObject
        if (root["draft"]?.jsonPrimitive?.booleanOrNull == true || root["prerelease"]?.jsonPrimitive?.booleanOrNull == true) null
        else {
            val tag = root["tag_name"]!!.jsonPrimitive.content
            val assets = root["assets"]?.jsonArray.orEmpty().mapNotNull { element ->
                val asset = element.jsonObject
                val name = asset["name"]?.jsonPrimitive?.contentOrNull
                val url = asset["browser_download_url"]?.jsonPrimitive?.contentOrNull
                if (name != null && url != null) name to url else null
            }.toMap()
            AvailableUpdate(
                version = tag.trimStart('v', 'V'),
                notes = root["body"]?.jsonPrimitive?.contentOrNull.orEmpty(),
                assets = assets,
                pageUrl = root["html_url"]?.jsonPrimitive?.contentOrNull.orEmpty(),
            )
        }
    } catch (e: Exception) {
        null
    }

    /** "1.0.10" is newer than "1.0.9". Anything that isn't a version is never newer. */
    fun isNewer(candidate: String, current: String): Boolean {
        val a = numbers(candidate) ?: return false
        val b = numbers(current) ?: return false
        for (i in 0 until maxOf(a.size, b.size)) {
            val x = a.getOrElse(i) { 0 }
            val y = b.getOrElse(i) { 0 }
            if (x != y) return x > y
        }
        return false
    }

    private fun numbers(version: String): List<Int>? {
        val core = version.trim().trimStart('v', 'V').split('-', '+').first()
        val parts = core.split('.').map { it.toIntOrNull() ?: return null }
        return parts.ifEmpty { null }
    }
}
