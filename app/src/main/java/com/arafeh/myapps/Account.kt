package com.arafeh.myapps

import android.Manifest
import android.annotation.SuppressLint
import android.app.Activity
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
import android.content.pm.PackageManager
import android.os.Build
import android.provider.Settings
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import androidx.core.content.edit
import com.arafeh.myapps.ai.Ai
import com.arafeh.myapps.ai.AiLock
import com.arafeh.myapps.ai.AiPc
import com.arafeh.myapps.ai.AiPcs
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest
import java.time.Instant

data class Device(val id: String, val platform: String, val name: String, val os: String, val seen: Instant, val thisOne: Boolean)
/** [limit] is what this app may save in the account, or 0 when the server is from before that. */
data class AccountApp(val id: String, val used: Long, val limit: Long = 0)
data class Account(val devices: List<Device>, val apps: List<AccountApp>)
/** Who is signed in on this phone. [account] is null until the server told more. */
data class AccountState(val signedIn: Boolean = false, val name: String = "", val email: String = "", val account: Account? = null, val offline: Boolean = false, val busy: Boolean = false, val problem: String? = null, val pc: PcNow? = null)

/** The PC that answers the apps' questions to the AI, or would when it is on. [pc] has its key, when that is known. */
data class PcNow(val id: String, val on: Boolean, val pc: AiPc?)
/**
 * From what the server says: the PC that was picked, or else the first that is ready. [known] are this phone's, for the code of one that is off. While
 * nobody picked one, a PC that is alone is it, also when it is off, as long as it is one of the [devices].
 */
fun pcNow(said: JSONObject, known: List<AiPc>, devices: Set<String>): PcNow? {
    val on = said.getJSONArray("pcs").let { a -> List(a.length()) { i -> a.getJSONObject(i).run { AiPc(getString("id"), getString("key")) } } }.filter { AiLock.isKey(it.key) }
    val id = if (said.isNull("answering")) on.firstOrNull()?.id ?: known.filter { it.id in devices }.singleOrNull()?.id ?: return null else said.getString("answering")
    val now = on.find { it.id == id }; return PcNow(id, now != null, now ?: known.find { it.id == id })
}

/** Who signed in, from what Google gave to this phone itself. It is the same for as long as the Google account is there, also with a new email. */
fun googleSub(idToken: String): String? = try {
    JSONObject(String(java.util.Base64.getUrlDecoder().decode(idToken.split('.')[1]))).opt("sub") as? String
} catch (_: IllegalArgumentException) { null } catch (_: IndexOutOfBoundsException) { null } catch (_: JSONException) { null }?.ifEmpty { null }

/** What the server said when it refused something. */
class Refused(message: String, val code: String?) : IOException(message)

fun parseAccount(j: JSONObject): Account {
    val d = j.getJSONArray("devices"); val a = j.getJSONArray("apps")
    return Account(
        List(d.length()) { i -> d.getJSONObject(i).run { Device(getString("id"), getString("platform"), getString("name"), getString("os"), Instant.parse(getString("seen")), getBoolean("thisOne")) } }.sortedByDescending { it.thisOne },
        List(a.length()) { i -> a.getJSONObject(i).run { AccountApp(getString("package"), getLong("used"), optLong("limit")) } },
    )
}

/** Devices that were not there the last time. Null means nothing was known yet, so nothing counts as new. */
fun newDevices(known: Set<String>?, now: List<Device>) = if (known == null) emptyList() else now.filter { !it.thisOne && it.id !in known }

/** The one sign-in of this phone, and the keys of the apps the person allowed. The keys never leave My Apps. */
class Accounts(private val app: Application) {
    private val p = app.getSharedPreferences("account", Context.MODE_PRIVATE)
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    val state = MutableStateFlow(AccountState(p.contains(KEY), p.getString("name", "")!!, p.getString("email", "")!!))
    @Volatile private var checkedAt = 0L
    init { AccountJob.schedule(app, state.value.signedIn) }

    fun keyOf(pkg: String): String? = p.getString(if (pkg == app.packageName) KEY else "app.$pkg", null)
    /** The server no longer accepts this key: that app was signed out. */
    fun ended(pkg: String, key: String) {
        if (keyOf(pkg) != key) return
        if (pkg == app.packageName) forget() else p.edit { remove("app.$pkg") }
    }
    /** Which PCs this phone knows stays when somebody signs out: a server that was taken over could otherwise sign everybody out to be the first again. */
    private val aiPrefs = app.getSharedPreferences("ai", Context.MODE_PRIVATE)
    /**
     * Whose they are: the person as Google named them to this phone. Never what the server says, such as the email, because it could then change that to start
     * a new list. "" for somebody who signed in before this was written down; that can't become another person without signing in.
     */
    val who get() = p.getString(WHO, "")!!
    private fun aiPlace() = "pcs.$who"
    /** Questions for the AI on the person's PC. */
    val ai = Ai(AiPcs({ aiPrefs.all.isEmpty() }, { aiPrefs.getStringSet(aiPlace(), null).orEmpty() }, { aiPrefs.edit(commit = true) { putBoolean("any", true); putStringSet(aiPlace(), it) } }), ::ended, ::request)
    /** The PC that answers now, or null when it is off. [Ai.pcs] says whether this phone knows it, and accepts it. */
    suspend fun answeringPc(): AiPc? = pcNow(asMe("GET", "/v1/ai"), emptyList(), emptySet())?.takeIf { it.on }?.pc
    /** For the account's page. When it can't be read, what was known stays. */
    suspend fun lookAtPc() {
        if (!state.value.signedIn) return
        try { val now = pcNow(asMe("GET", "/v1/ai"), ai.pcs.all, state.value.account?.devices.orEmpty().mapTo(HashSet()) { it.id }); state.update { if (it.signedIn) it.copy(pc = now) else it }
        } catch (e: IOException) { android.util.Log.w("MyApps", "Can't read which PC answers", e) } catch (e: JSONException) { android.util.Log.w("MyApps", "Can't read which PC answers", e) }
    }
    private fun forget() { p.edit(commit = true) { clear() }; state.value = AccountState(); AccountJob.schedule(app, false) }

    // ---------------- signing in

    suspend fun nonce(): String = ask("POST", "/v1/nonce", null).getString("nonce")

    suspend fun signIn(nonce: String, idToken: String) {
        val sub = googleSub(idToken) ?: throw Refused("Google didn't say who you are. Try again.", null)
        val me = JSONObject().put("app", app.packageName).put("nonce", nonce).put("idToken", idToken).put("device", JSONObject()
            .put("platform", "android").put("name", phoneName()).put("os", "Android ${androidName(Build.VERSION.SDK_INT)}").put("machine", machine()))
        val said = ask("POST", "/v1/sign-in", null, me)
        p.edit(commit = true) { clear(); putString(KEY, said.getString("key")); putString(WHO, AiLock.hex(MessageDigest.getInstance("SHA-256").digest(sub.toByteArray()))); putString("name", said.getString("name")); putString("email", said.getString("email")) }
        state.value = AccountState(true, said.getString("name"), said.getString("email")); AccountJob.schedule(app, true)
        load()
    }
    /** The person pressed Allow. */
    suspend fun allow(pkg: String) {
        val key = asMe("POST", "/v1/apps", JSONObject().put("app", storeName(pkg))).getString("key")
        p.edit(commit = true) { putString("app.$pkg", key) }
    }

    private fun phoneName(): String = Settings.Global.getString(app.contentResolver, Settings.Global.DEVICE_NAME)?.trim()?.take(80)?.ifEmpty { null } ?: Build.MODEL
    /** Tells the same phone again after signing out. It is different for every maker of apps, so it says nothing elsewhere. */
    @SuppressLint("HardwareIds") private fun machine() = "android-" + Settings.Secure.getString(app.contentResolver, Settings.Secure.ANDROID_ID)

    // ---------------- the account

    fun load() { scope.launch { refresh() } }

    /** Asks for the devices and apps, and tells about devices that are new. */
    suspend fun refresh(): Boolean {
        if (!state.value.signedIn) return true
        return try {
            val j = asMe("GET", "/v1/account"); val a = parseAccount(j)
            checkedAt = System.currentTimeMillis()
            state.update { if (it.signedIn) it.copy(name = j.getString("name"), email = j.getString("email"), account = a, offline = false) else it }
            val fresh = newDevices(p.getStringSet("devices", null), a.devices)
            if (state.value.signedIn) p.edit { putStringSet("devices", a.devices.mapTo(HashSet()) { it.id }) }
            fresh.forEach { DeviceNotice.show(app, it) }
            true
        } catch (e: CancellationException) { throw e
        } catch (e: Exception) { if (e !is IOException && e !is JSONException) throw e; android.util.Log.w("MyApps", "Can't read the account", e); state.update { it.copy(offline = true) }; false }
    }
    /** Apps sync much more often than the account is looked at, so new devices are noticed then too. */
    fun lookNowAndThen() { if (state.value.signedIn && System.currentTimeMillis() - checkedAt > 10 * 60_000) { checkedAt = System.currentTimeMillis(); load() } }

    fun signOut() = run { try { asMe("POST", "/v1/sign-out") } catch (e: IOException) { android.util.Log.w("MyApps", "Signed out only here", e) }; forget() }
    fun signOutAll() = run { asMe("POST", "/v1/sign-out-all"); forget() }
    fun signOutDevice(id: String, done: () -> Unit = {}) { scope.launch { try { change { asMe("DELETE", "/v1/devices/$id"); refresh() } } finally { done() } } }
    fun removeApp(pkg: String) = run { asMe("DELETE", "/v1/apps/$pkg"); p.edit { p.all.keys.filter { it.startsWith("app.") && storeName(it.substring(4)) == pkg }.forEach(::remove) }; refresh() }
    /** Google says again who this is, so an unlocked phone is not enough to delete everything. */
    fun deleteAccount(from: Activity) = run {
        val n = nonce(); val token = Google.ask(from, n) ?: return@run
        asMe("POST", "/v1/delete-account", JSONObject().put("nonce", n).put("idToken", token)); aiPrefs.edit { remove(aiPlace()) }; forget()
    }
    fun seen() = state.update { it.copy(problem = null) }

    private fun run(what: suspend () -> Unit) { scope.launch { change(what) } }
    private suspend fun change(what: suspend () -> Unit) {
        if (state.value.busy) return
        state.update { it.copy(busy = true, problem = null) }
        try { what() } catch (e: IOException) { state.update { it.copy(problem = words(e)) } } finally { state.update { it.copy(busy = false) } }
    }

    // ---------------- talking to the server

    private suspend fun asMe(method: String, path: String, body: JSONObject? = null): JSONObject {
        val key = keyOf(app.packageName) ?: throw Refused("Sign in first", "signed-out")
        try { return ask(method, path, key, body) } catch (e: Refused) { if (e.code == "signed-out") ended(app.packageName, key); throw e }
    }

    companion object {
        private const val KEY = "key"; private const val WHO = "who"
        fun words(e: IOException) = (e as? Refused)?.message ?: "Can't reach My Apps. Check the connection and try again."
        /** Test builds of an app stand in for the real one, but only in a test build of My Apps. */
        fun storeName(pkg: String) = if (BuildConfig.DEBUG) pkg.removeSuffix(".debug") else pkg

        fun request(method: String, path: String, key: String?, body: ByteArray?): HttpURLConnection {
            val c = URL(BuildConfig.SERVER + path).openConnection() as HttpURLConnection
            c.requestMethod = method; c.connectTimeout = 10_000; c.readTimeout = 30_000; c.instanceFollowRedirects = false; c.useCaches = false
            if (key != null) c.setRequestProperty("authorization", "Bearer $key")
            if (body != null) { c.doOutput = true; c.setRequestProperty("content-type", "application/json"); c.setFixedLengthStreamingMode(body.size); c.outputStream.use { it.write(body) } }
            return c
        }
        suspend fun ask(method: String, path: String, key: String?, body: JSONObject? = null): JSONObject = withContext(Dispatchers.IO) {
            val c = request(method, path, key, if (method == "POST") (body ?: JSONObject()).toString().toByteArray() else null)
            try {
                val ok = c.responseCode == 200; val said = (if (ok) c.inputStream else c.errorStream)?.bufferedReader()?.use { it.readText() }.orEmpty()
                val j = try { JSONObject(said) } catch (e: JSONException) { throw IOException("My Apps answered ${c.responseCode}", e) }
                if (!ok) throw Refused(j.optString("error", "My Apps answered ${c.responseCode}"), j.optString("code").ifEmpty { null })
                j
            } finally { c.disconnect() }
        }
    }
}

/** Looks once an hour whether another device was added to the account. */
class AccountJob : JobService() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main); private var job: Job? = null
    override fun onStartJob(params: JobParameters): Boolean { job = scope.launch { (application as StoreApplication).accounts.refresh(); jobFinished(params, false) }; return true }
    override fun onStopJob(params: JobParameters): Boolean { job?.cancel(); return true }
    companion object {
        private const val ID = 2
        fun schedule(context: Context, on: Boolean) {
            val s = context.getSystemService(JobScheduler::class.java)
            if (!on) s.cancel(ID) else if (s.getPendingJob(ID) == null) s.schedule(JobInfo.Builder(ID, ComponentName(context, AccountJob::class.java)).setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY).setPeriodic(60 * 60_000L).setPersisted(true).build())
        }
    }
}

/** "Laptop was added", with a way to sign it out at once. */
class DeviceNotice : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val id = intent.getStringExtra("device") ?: return
        context.getSystemService(NotificationManager::class.java).cancel(id, NOTICE)
        if (intent.action != OUT) return
        val wait = goAsync(); val accounts = (context.applicationContext as StoreApplication).accounts
        accounts.signOutDevice(id) { accounts.state.value.problem?.let { say(context, "The device was not signed out", it, id) }; wait.finish() }
    }
    companion object {
        private const val NOTICE = 2; private const val OUT = "com.arafeh.myapps.SIGN_OUT_DEVICE"; private const val FINE = "com.arafeh.myapps.KNOWN_DEVICE"
        fun show(context: Context, d: Device) = say(context, "${d.name} was added", d.os, d.id)
        private fun say(context: Context, title: String, text: String, id: String) {
            if (Build.VERSION.SDK_INT >= 33 && ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) return
            val m = context.getSystemService(NotificationManager::class.java); m.createNotificationChannel(NotificationChannel("account", "Your account", NotificationManager.IMPORTANCE_HIGH))
            val flags = PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
            fun tap(action: String) = PendingIntent.getBroadcast(context, id.hashCode(), Intent(context, DeviceNotice::class.java).setAction(action).putExtra("device", id), flags)
            m.notify(id, NOTICE, NotificationCompat.Builder(context, "account").setSmallIcon(R.drawable.ic_download).setContentTitle(title).setContentText(text)
                .setContentIntent(PendingIntent.getActivity(context, 2, Intent(context, MainActivity::class.java).putExtra(MainActivity.ACCOUNT, true), flags)).setAutoCancel(true)
                .addAction(0, "It was me", tap(FINE)).addAction(0, "Sign it out", tap(OUT)).build())
        }
    }
}
