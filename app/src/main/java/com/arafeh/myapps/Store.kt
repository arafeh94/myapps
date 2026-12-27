package com.arafeh.myapps

import android.Manifest
import android.app.Application
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.content.pm.PackageManager
import android.net.ConnectivityManager
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import androidx.core.content.IntentCompat
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest
import java.util.UUID
import kotlin.coroutines.coroutineContext

sealed interface Work {
    data object Waiting : Work
    data class Downloading(val done: Long, val total: Long) : Work
    data object Installing : Work
}

data class StoreState(
    val apps: List<StoreApp>? = null,
    val offline: Boolean = false,
    val loading: Boolean = false,
    val installed: Map<String, Installed> = emptyMap(),
    val work: Map<String, Work> = emptyMap(),
    val checkedAt: Long = 0,
    val message: String? = null,
)

class StoreApplication : Application() {
    lateinit var store: Store; private set
    override fun onCreate() { super.onCreate(); store = Store(this); CheckJob.schedule(this, store.prefs) }
}

class Prefs(context: Context) {
    private val p = context.getSharedPreferences("store", Context.MODE_PRIVATE)
    var checkDaily get() = p.getBoolean("daily", true); set(v) = p.edit().putBoolean("daily", v).apply()
    var notify get() = p.getBoolean("notify", true); set(v) = p.edit().putBoolean("notify", v).apply()
    var wifiOnly get() = p.getBoolean("wifi", false); set(v) = p.edit().putBoolean("wifi", v).apply()
    var checkedAt get() = p.getLong("checked", 0); set(v) = p.edit().putLong("checked", v).apply()
    var notified: String get() = p.getString("notified", "")!!; set(v) = p.edit().putString("notified", v).apply()
    val deviceId: String get() = p.getString("device", null) ?: UUID.randomUUID().toString().also { p.edit().putString("device", it).apply() }
}

/** One store for the whole process: the list, what is installed, and the downloads in progress. */
class Store(private val app: Application) {
    val prefs = Prefs(app)
    val state = MutableStateFlow(StoreState(checkedAt = prefs.checkedAt))
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val jobs = mutableMapOf<String, Job>()
    private val oneAtATime = Mutex()

    init { File(app.cacheDir, "apk").deleteRecursively() }

    fun load() { if (!state.value.loading) scope.launch { refresh() } }

    /** Reads the list from the server. False when the store can't be reached. */
    suspend fun refresh(): Boolean {
        state.update { it.copy(loading = true) }
        return try {
            val apps = withContext(Dispatchers.IO) { parseApps(connect("/api/apps?platform=android").text()) }
            prefs.checkedAt = System.currentTimeMillis()
            state.update { it.copy(apps = apps, offline = false, loading = false, checkedAt = prefs.checkedAt) }
            readInstalled()
            report()
            true
        } catch (e: CancellationException) {
            state.update { it.copy(loading = false) }; throw e
        } catch (e: Exception) { // no network, Tailscale off, or a broken answer
            android.util.Log.w("MyApps", "Can't read the store", e)
            state.update { it.copy(offline = true, loading = false) }
            false
        }
    }

    fun readInstalled() = state.update { s ->
        s.copy(installed = s.apps.orEmpty().mapNotNull { a ->
            try {
                val i = app.packageManager.getPackageInfo(a.id, 0)
                a.id to Installed(androidx.core.content.pm.PackageInfoCompat.getLongVersionCode(i), i.versionName.orEmpty(),
                    i.applicationInfo?.sourceDir?.let { File(it).length() } ?: 0)
            } catch (_: PackageManager.NameNotFoundException) { null }
        }.toMap())
    }

    fun updates(s: StoreState = state.value) = s.apps.orEmpty().filter { statusOf(it, s.installed[it.id], Build.VERSION.SDK_INT) == Status.UpdateReady }

    fun install(a: StoreApp) {
        if (jobs[a.id]?.isActive == true) return
        if (prefs.wifiOnly && app.getSystemService(ConnectivityManager::class.java).isActiveNetworkMetered) {
            say("Wi-Fi only is on. Connect to Wi-Fi or turn it off in Settings."); return
        }
        setWork(a.id, Work.Waiting)
        jobs[a.id] = scope.launch {
            try {
                oneAtATime.withLock {
                    val file = download(a)
                    try { setWork(a.id, Work.Installing); installApk(a, file) } finally { file.delete() }
                }
            } catch (e: CancellationException) { throw e
            } catch (e: IOException) { say(e.message?.takeIf { e is Problem } ?: "The download stopped. Check the connection and try again.")
            } finally { setWork(a.id, null); readInstalled() }
        }
    }

    /** The store itself goes last, because Android closes it to replace it. */
    fun installAll(list: List<StoreApp>) = list.sortedBy { it.id == app.packageName }.forEach(::install)
    fun cancel(id: String) { jobs[id]?.cancel() }
    fun say(text: String?) = state.update { it.copy(message = text) }
    private fun setWork(id: String, w: Work?) = state.update { it.copy(work = if (w == null) it.work - id else it.work + (id to w)) }

    private class Problem(text: String) : IOException(text)

    private suspend fun download(a: StoreApp): File = withContext(Dispatchers.IO) {
        val r = a.latest
        val file = File(app.cacheDir, "apk/${a.id}-${r.versionCode}.apk").apply { parentFile!!.mkdirs() }
        try {
            val hash = MessageDigest.getInstance("SHA-256")
            var done = 0L; var shown = 0L
            setWork(a.id, Work.Downloading(0, r.size))
            val c = connect(r.file)
            c.inputStream.use { input -> file.outputStream().use { out ->
                val buffer = ByteArray(64 * 1024)
                while (true) {
                    coroutineContext.ensureActive()
                    val n = input.read(buffer); if (n < 0) break
                    out.write(buffer, 0, n); hash.update(buffer, 0, n); done += n
                    if (done - shown > r.size / 100) { shown = done; setWork(a.id, Work.Downloading(done, r.size)) }
                }
            } }
            val sum = hash.digest().joinToString("") { "%02x".format(it) }
            if (sum != r.sha256) throw Problem("The download was damaged. Try again.")
            file
        } catch (e: Exception) { file.delete(); throw e }
    }

    private suspend fun installApk(a: StoreApp, file: File) {
        val installer = app.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
            setAppPackageName(a.id); setSize(file.length())
            if (Build.VERSION.SDK_INT >= 31) setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
        }
        val id = withContext(Dispatchers.IO) { installer.createSession(params) }
        val result = CompletableDeferred<Pair<Int, String?>>()
        InstallReceiver.waiting[id] = result
        var finished = false
        try {
            withContext(Dispatchers.IO) {
                installer.openSession(id).use { s ->
                    s.openWrite("base.apk", 0, file.length()).use { out -> file.inputStream().use { it.copyTo(out) }; s.fsync(out) }
                    val back = Intent(app, InstallReceiver::class.java).setPackage(app.packageName)
                    val flags = PendingIntent.FLAG_UPDATE_CURRENT or if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
                    s.commit(PendingIntent.getBroadcast(app, id, back, flags).intentSender)
                }
            }
            val (status, text) = result.await()
            finished = true
            when (status) {
                PackageInstaller.STATUS_SUCCESS, PackageInstaller.STATUS_FAILURE_ABORTED -> Unit
                PackageInstaller.STATUS_FAILURE_CONFLICT, PackageInstaller.STATUS_FAILURE_INCOMPATIBLE ->
                    throw Problem("${a.name} can't replace the copy on this phone. Uninstall it, then install again.")
                PackageInstaller.STATUS_FAILURE_STORAGE -> throw Problem("Not enough space for ${a.name}.")
                else -> throw Problem("${a.name} was not installed. ${text.orEmpty()}".trim())
            }
        } finally {
            InstallReceiver.waiting.remove(id)
            if (!finished) try { installer.abandonSession(id) } catch (_: Exception) { }
        }
    }

    private suspend fun report() = try {
        withContext(Dispatchers.IO) {
            val list = JSONArray(state.value.installed.map { (p, i) -> JSONObject().put("package", p).put("versionCode", i.versionCode) })
            val body = JSONObject().put("id", prefs.deviceId).put("model", Build.MODEL.take(80)).put("platform", "android").put("os", Build.VERSION.RELEASE.take(20)).put("installed", list)
            connect("/api/devices", body.toString()).text(); Unit
        }
    } catch (e: IOException) { android.util.Log.w("MyApps", "Can't report this phone", e); Unit }

    companion object {
        fun connect(path: String, body: String? = null): HttpURLConnection {
            val c = URL(BuildConfig.SERVER + path).openConnection() as HttpURLConnection
            c.connectTimeout = 8_000; c.readTimeout = 30_000
            if (body != null) {
                c.requestMethod = "POST"; c.doOutput = true; c.setRequestProperty("content-type", "application/json")
                c.outputStream.use { it.write(body.toByteArray()) }
            }
            if (c.responseCode != 200) { c.disconnect(); throw IOException("The store answered ${c.responseCode}") }
            return c
        }
        private fun HttpURLConnection.text() = inputStream.bufferedReader().use { it.readText() }
    }
}

/** Android's answers about an install: "ask the person", then success or failure. */
class InstallReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val id = intent.getIntExtra(PackageInstaller.EXTRA_SESSION_ID, -1)
        val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)
        if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
            val ask = IntentCompat.getParcelableExtra(intent, Intent.EXTRA_INTENT, Intent::class.java) ?: return
            context.startActivity(ask.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        } else waiting[id]?.complete(status to intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE))
    }
    companion object { val waiting = java.util.concurrent.ConcurrentHashMap<Int, CompletableDeferred<Pair<Int, String?>>>() }
}

/** Looks for updates once a day and says so in one notification. */
class CheckJob : JobService() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var job: Job? = null
    override fun onStartJob(params: JobParameters): Boolean {
        val store = (application as StoreApplication).store
        job = scope.launch {
            val ok = store.refresh()
            if (ok && store.prefs.notify) notifyUpdates(this@CheckJob, store.prefs, store.updates())
            jobFinished(params, false)
        }
        return true
    }
    override fun onStopJob(params: JobParameters): Boolean { job?.cancel(); return true }

    companion object {
        private const val ID = 1
        fun schedule(context: Context, prefs: Prefs) {
            val s = context.getSystemService(JobScheduler::class.java)
            if (!prefs.checkDaily) { s.cancel(ID); return }
            val type = if (prefs.wifiOnly) JobInfo.NETWORK_TYPE_UNMETERED else JobInfo.NETWORK_TYPE_ANY
            val old = s.getPendingJob(ID)
            @Suppress("DEPRECATION")
            if (old != null && old.networkType == type) return // keep its place in the day
            s.schedule(JobInfo.Builder(ID, ComponentName(context, CheckJob::class.java)).setRequiredNetworkType(type)
                .setPeriodic(24 * 60 * 60 * 1000L).setPersisted(true).build())
        }

        fun notifyUpdates(context: Context, prefs: Prefs, updates: List<StoreApp>) {
            val key = updates.joinToString { "${it.id}:${it.latest.versionCode}" }
            if (updates.isEmpty() || key == prefs.notified) return // say each update once
            if (Build.VERSION.SDK_INT >= 33 && ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) return
            val m = context.getSystemService(NotificationManager::class.java)
            m.createNotificationChannel(NotificationChannel("updates", "Updates", NotificationManager.IMPORTANCE_DEFAULT))
            val open = PendingIntent.getActivity(context, 0, Intent(context, MainActivity::class.java).putExtra("tab", 1), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
            val title = updates.singleOrNull()?.let { "${it.name} ${it.latest.versionName} is ready" } ?: "${updates.size} updates are ready"
            m.notify(1, NotificationCompat.Builder(context, "updates").setSmallIcon(R.drawable.ic_download).setContentTitle(title)
                .setContentText(updates.singleOrNull()?.latest?.notes ?: updates.joinToString { it.name }).setContentIntent(open).setAutoCancel(true).build())
            prefs.notified = key
        }
    }
}
