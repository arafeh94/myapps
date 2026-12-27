package com.arafeh.myapps

import android.content.ContentProvider
import android.content.ContentValues
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Bundle
import android.os.ParcelFileDescriptor
import java.io.IOException
import java.io.InputStream
import kotlin.concurrent.thread

/** What an app of the store may ask the server through My Apps: its own data, and nothing about the account or other apps. The bytes of its files go straight to the server, with a ticket (docs/files.md). */
fun mayAsk(what: String) = Regex("""GET /v1/listen|POST /v1/sync|POST /v1/sign-out|GET /v1/sync\?after=\d{1,18}(&epoch=[0-9a-f]{1,64})?|GET /v1/files|POST /v1/files(/[0-9a-f]{32}/(put|get|delete))?""").matches(what)

/** How much an app may ask at once, as much as the server takes: an item of 4 MB, of which each byte can take six in JSON. The SDK is told, and My Apps up to 1.2 took 8 MB. */
const val MOST = 25 * 1024 * 1024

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
            if (path == "/v1/listen") c.readTimeout = 70_000 // the server says something every 25 seconds
            val status = c.responseCode
            if (status == 401 || (path == "/v1/sign-out" && status == 200)) accounts.ended(pkg, key)
            accounts.lookNowAndThen()
            answer(status, (if (status < 400) c.inputStream else c.errorStream) ?: "{}".byteInputStream(), c.date) { c.disconnect() }
        } catch (_: IOException) { Bundle().apply { putInt("status", 0) } }
    }

    private fun answer(status: Int, from: InputStream, date: Long = 0, done: () -> Unit = {}): Bundle {
        val (read, write) = ParcelFileDescriptor.createReliablePipe()
        thread(name = "My Apps answer") {
            val out = ParcelFileDescriptor.AutoCloseOutputStream(write)
            try {
                val buffer = ByteArray(32 * 1024)
                while (true) { val n = from.read(buffer); if (n < 0) break; out.write(buffer, 0, n) }
                out.close()
            } catch (e: IOException) { // the app stopped listening, or the server went away: the app must not take half an answer for a whole one
                try { write.closeWithError(e.message ?: "stopped") } catch (_: IOException) { }
            } finally { done() }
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
