package com.arafeh.myapps

import org.json.JSONObject
import java.time.Instant

data class Release(
    val versionCode: Long, val versionName: String, val notes: String, val size: Long,
    val sha256: String, val minSdk: Int, val date: Instant, val file: String,
)

data class StoreApp(
    val id: String, val name: String, val tagline: String, val description: String, val category: String,
    val color: String, val icon: String?, val banner: String?, val screenshots: List<String>, val releases: List<Release>,
) {
    /** The server only lists apps that have at least one release, newest first. */
    val latest get() = releases.first()
}

enum class Status { NotInstalled, UpdateReady, UpToDate, NeedsNewerAndroid }

/** What the phone has: package name to version code and version name. */
data class Installed(val versionCode: Long, val versionName: String, val bytes: Long)

fun statusOf(app: StoreApp, installed: Installed?, sdk: Int): Status = when {
    installed != null && installed.versionCode >= app.latest.versionCode -> Status.UpToDate
    app.latest.minSdk > sdk -> if (installed == null) Status.NeedsNewerAndroid else Status.UpToDate
    installed == null -> Status.NotInstalled
    else -> Status.UpdateReady
}

fun parseApps(json: String): List<StoreApp> {
    val list = JSONObject(json).getJSONArray("apps")
    return List(list.length()) { i ->
        val a = list.getJSONObject(i)
        val shots = a.getJSONArray("screenshots")
        val releases = a.getJSONArray("releases")
        StoreApp(
            id = a.getString("package"), name = a.getString("name"), tagline = a.getString("tagline"),
            description = a.getString("description"), category = a.getString("category"), color = a.getString("color"),
            icon = if (a.isNull("icon")) null else a.getString("icon"),
            banner = if (a.isNull("banner")) null else a.getString("banner"),
            screenshots = List(shots.length()) { shots.getString(it) },
            releases = List(releases.length()) { j ->
                val r = releases.getJSONObject(j)
                Release(
                    r.getLong("versionCode"), r.getString("versionName"), r.getString("notes"), r.getLong("size"),
                    r.getString("sha256"), r.getInt("minOs"), Instant.parse(r.getString("date")), r.getString("file"),
                )
            },
        )
    }.filter { it.releases.isNotEmpty() }
}

fun search(apps: List<StoreApp>, words: String): List<StoreApp> {
    val w = words.trim().lowercase().split(' ').filter { it.isNotEmpty() }
    return apps.filter { a -> val t = "${a.name} ${a.tagline} ${a.category}".lowercase(); w.all { it in t } }
}

fun sizeText(bytes: Long): String {
    val mb = bytes / 1_000_000.0
    return if (mb < 10) String.format(java.util.Locale.US, "%.1f MB", mb) else "${Math.round(mb)} MB"
}

fun androidName(sdk: Int): String = when (sdk) {
    26, 27 -> "8"; 28 -> "9"; 29 -> "10"; 30 -> "11"; 31, 32 -> "12"
    else -> "${sdk - 20}" // 33 is Android 13, and so on
}
