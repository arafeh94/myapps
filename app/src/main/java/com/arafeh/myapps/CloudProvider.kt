package com.arafeh.myapps

import android.content.ContentProvider
import android.content.ContentValues
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Bundle
import android.os.Parcel
import android.os.ParcelFileDescriptor
import android.system.ErrnoException
import android.system.Os
import android.system.OsConstants
import android.system.StructPollfd
import com.arafeh.myapps.ai.Ai
import com.arafeh.myapps.ai.AiLines
import com.arafeh.myapps.ai.AiLook
import com.arafeh.myapps.ai.AiProblem
import com.arafeh.myapps.ai.readQuestion
import org.json.JSONObject
import java.io.IOException
import java.io.InputStream
import kotlin.concurrent.thread

/** What an app of the store may ask the server through My Apps: its own data, and nothing about the account or other apps. Never /v1/ai: [Ai] asks there for it.
 * The bytes of its files go straight to the server, with a ticket (docs/files.md). */
fun mayAsk(what: String) = Regex("""GET /v1/listen(\?ai=1)?|POST /v1/sync|POST /v1/sign-out|GET /v1/sync\?after=\d{1,18}(&epoch=[0-9a-f]{1,64})?|GET /v1/files|POST /v1/files(/[0-9a-f]{32}/(put|get|delete))?""").matches(what)

/** How much an app may ask at once, as much as the server takes: an item of 4 MB, of which each byte can take six in JSON. The SDK is told, and My Apps up to 1.2 took 8 MB. */
const val MOST = 25 * 1024 * 1024
/** Of a question for the AI, before it is known how much the PC takes: far more than that, as JSON. */
private const val MOST_QUESTION = 512 * 1024

/**
 * The door for the store's other apps on this phone. They need no internet permission and never see their key: My Apps adds it.
 * Bodies go through pipes, because Android allows only about 1 MB in a call.
 */
class CloudProvider : ContentProvider() {
    override fun onCreate() = true

    override fun call(method: String, arg: String?, extras: Bundle?): Bundle {
        val pkg = caller(); val accounts = (context!!.applicationContext as StoreApplication).accounts
        return when (method) {
            "state" -> Bundle().apply { putBoolean("signedIn", accounts.keyOf(pkg) != null); putString("name", accounts.state.value.name); putString("email", accounts.state.value.email) }
            "ask" -> ask(accounts, pkg, arg.orEmpty(), extras)
            "ai-state" -> said(accounts.ai.state(pkg, accounts.keyOf(pkg)))
            "ai-allow" -> said(accounts.ai.allow(pkg, accounts.keyOf(pkg)))
            "ai-ask" -> askAi(accounts, pkg, arg.orEmpty(), extras)
            "ai-cancel" -> Bundle().also { accounts.ai.cancel(pkg, arg.orEmpty()) }
            else -> throw IllegalArgumentException("Unknown: $method")
        }
    }

    /** Android says who is calling. Only apps signed with the store's key are let in. */
    private fun caller(): String {
        val pkg = callingPackage ?: throw SecurityException("Who is asking?")
        if (context!!.packageManager.checkSignatures(pkg, context!!.packageName) != PackageManager.SIGNATURE_MATCH) throw SecurityException("$pkg is not from My Apps")
        return pkg
    }

    private fun ask(accounts: Accounts, pkg: String, what: String, extras: Bundle?): Bundle {
        require(mayAsk(what)) { "Not allowed: $what" }
        @Suppress("DEPRECATION") val body = extras?.getParcelable<ParcelFileDescriptor>("body")?.let { fd -> ParcelFileDescriptor.AutoCloseInputStream(fd).use { it.readUpTo(MOST) } }
        val key = accounts.keyOf(pkg) ?: return answer(401, """{"error":"Sign in first","code":"signed-out"}""".byteInputStream())
        val (method, path) = what.split(' ')
        return try {
            val c = Accounts.request(method, path, key, if (method == "POST") body ?: "{}".toByteArray() else null)
            if (path.startsWith("/v1/listen")) c.readTimeout = 70_000 // the server says something every 25 seconds
            val status = c.responseCode
            if (status == 401 || (path == "/v1/sign-out" && status == 200)) accounts.ended(pkg, key)
            accounts.lookNowAndThen()
            answer(status, (if (status < 400) c.inputStream else c.errorStream) ?: "{}".byteInputStream(), c.date, if (status == 200 && path == "/v1/listen?ai=1") accounts.ai.lines else null) { c.disconnect() }
        } catch (_: IOException) { Bundle().apply { putInt("status", 0) } }
    }

    // ---------------- questions for the AI on the person's PC: docs/ai.md, section 5

    private fun said(now: AiLook) = Bundle().apply { putString("state", now.state); putString("where", now.where); putInt("question", now.question); putInt("answer", now.answer); putBoolean("offline", now.offline) }

    /** Answers at once with a pipe, in which the answer comes when it is there. */
    private fun askAi(accounts: Accounts, pkg: String, id: String, extras: Bundle?): Bundle {
        require(Regex("[0-9a-f]{32}").matches(id)) { "The id is wrong" }
        @Suppress("DEPRECATION") val body = extras?.getParcelable<ParcelFileDescriptor>("body") ?: throw IllegalArgumentException("Nothing was asked")
        val (read, write) = ParcelFileDescriptor.createReliablePipe(); var q: Ai.Question? = null
        val wrong = try { q = accounts.ai.question(pkg, Accounts.storeName(pkg), accounts.keyOf(pkg) ?: throw AiProblem("signed-out"), id); null } catch (e: AiProblem) { e }
        thread(name = "My Apps question") {
            val said = try {
                ParcelFileDescriptor.AutoCloseInputStream(body).use { from -> (q ?: throw wrong!!).answer { readQuestion(from, MOST_QUESTION) { comes(body, it) } } }
            } catch (e: AiProblem) { JSONObject().put("error", e.code).put("message", e.message) }
            try { ParcelFileDescriptor.AutoCloseOutputStream(write).use { it.write(said.toString().toByteArray()) } } catch (_: IOException) { /* the app no longer listens */ }
        }
        q?.let { watch(it, write) }
        return Bundle().apply { putParcelable("body", ParcelFileDescriptor(Given(read))) } // around it once more, because the app must read a class that it knows
    }
    private fun comes(pipe: ParcelFileDescriptor, within: Int) = try {
        Os.poll(arrayOf(StructPollfd().apply { fd = pipe.fileDescriptor; events = OsConstants.POLLIN.toShort() }), within) > 0
    } catch (e: ErrnoException) { if (e.errno != OsConstants.EINTR) throw IOException(e); false }
    /** Closed here as soon as it is on its way to the app. Android leaves this end open too otherwise, and then nobody notices when the app is gone. */
    private class Given(pipe: ParcelFileDescriptor) : ParcelFileDescriptor(pipe) { override fun writeToParcel(out: Parcel, flags: Int) = super.writeToParcel(out, flags or PARCELABLE_WRITE_RETURN_VALUE) }
    /** Stops the question when the app closes its end of the pipe, or dies: nobody else would say so. */
    private fun watch(q: Ai.Question, write: ParcelFileDescriptor) = thread(name = "My Apps question ends", isDaemon = true) {
        try {
            val end = arrayOf(StructPollfd().apply { fd = write.fileDescriptor; events = 0 }) // asks for nothing, so only the other end's closing is told
            while (!q.over) if (Os.poll(end, 1000) > 0) { q.cancel(); break }
        } catch (_: ErrnoException) { } catch (_: IllegalStateException) { /* closed here: it has been answered */ }
    }

    private fun answer(status: Int, from: InputStream, date: Long = 0, news: AiLines? = null, done: () -> Unit = {}): Bundle {
        val (read, write) = ParcelFileDescriptor.createReliablePipe()
        thread(name = "My Apps answer") {
            val pipe = ParcelFileDescriptor.AutoCloseOutputStream(write); val out = news?.open(pipe) ?: pipe
            try {
                val buffer = ByteArray(32 * 1024)
                while (true) { val n = from.read(buffer); if (n < 0) break; out.write(buffer, 0, n) }
                out.close()
            } catch (e: IOException) { // the app stopped listening, or the server went away: the app must not take half an answer for a whole one
                try { write.closeWithError(e.message ?: "stopped") } catch (_: IOException) { }
            } finally { try { out.close() } catch (_: IOException) { }; done() }
        }
        return Bundle().apply { putInt("status", status); putLong("date", date); putInt("most", MOST); putParcelable("body", read) }
    }
    private fun InputStream.readUpTo(max: Int): ByteArray {
        val out = java.io.ByteArrayOutputStream(); val buffer = ByteArray(32 * 1024)
        while (true) { val n = read(buffer); if (n < 0) return out.toByteArray(); require(out.size() + n <= max) { "Too much at once" }; out.write(buffer, 0, n) }
    }

    override fun query(uri: Uri, projection: Array<String>?, selection: String?, selectionArgs: Array<String>?, sortOrder: String?) = null
    override fun getType(uri: Uri) = null
    override fun insert(uri: Uri, values: ContentValues?) = null
    override fun delete(uri: Uri, selection: String?, selectionArgs: Array<String>?) = 0
    override fun update(uri: Uri, values: ContentValues?, selection: String?, selectionArgs: Array<String>?) = 0
}
