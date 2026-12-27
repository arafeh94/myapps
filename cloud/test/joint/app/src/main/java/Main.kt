package com.arafeh.aijoint

import android.app.Activity
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.graphics.Color
import android.graphics.PixelFormat
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.ParcelFileDescriptor
import android.util.Base64
import android.util.Log
import android.view.Gravity
import android.view.View
import android.view.WindowManager
import android.view.inputmethod.InputMethodManager
import android.widget.Button
import android.widget.EditText
import com.arafeh.myapps.sdk.Cloud
import com.arafeh.myapps.sdk.CloudAi
import com.arafeh.myapps.sdk.CloudChange
import com.arafeh.myapps.sdk.CloudException
import com.arafeh.myapps.sdk.CloudListener
import org.json.JSONObject
import java.security.MessageDigest
import kotlin.concurrent.thread

/** Does what ../run.py tells it. The log gets sizes, times and hashes, never a question or an answer: run.py looks for those everywhere, also in the log. */
class Main : Activity(), CloudListener {
    private lateinit var cloud: Cloud; private val open = HashMap<String, Cloud.Question>(); private var next: Intent? = null; private var over: View? = null
    private fun say(what: String, more: JSONObject.() -> Unit = {}) { Log.i("JOINT", JSONObject().put("say", what).put("at", System.currentTimeMillis()).apply(more).toString()) }
    override fun onCreate(state: Bundle?) {
        super.onCreate(state); setContentView(Button(this).apply { text = "Ask"; isAllCaps = false; setOnClickListener { next?.let(::ask) } })
        cloud = Cloud(this, this) { Log.w("JOINT-problem", it) }; cloud.start(); cloud.live = true; run(intent)
    }
    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); run(intent) }
    @Deprecated("") override fun onActivityResult(request: Int, result: Int, data: Intent?) { if (result == RESULT_OK) { cloud.signedIn(data); say("signed in") } else say("not signed in") }
    override fun changed(changes: List<CloudChange>) {}
    override fun sendEverything() {}
    override fun aiChanged(ai: CloudAi) = say("state") { put("state", ai.state.name).put("phone", ai.onPhone) }

    private fun run(i: Intent) {
        when (i.getStringExtra("do")) {
            "sign-in" -> @Suppress("DEPRECATION") startActivityForResult(cloud.signInIntent()!!, 1)
            "state" -> say("now") { put("state", cloud.ai.state.name) } // from the first time on, the SDK tells what changes
            "ask" -> ask(i)
            "prepare" -> { next = i; say("prepared") } // and then the button
            "cancel" -> { open[i.getStringExtra("tag")]?.cancel(); say("cancelled") }
            "overlay" -> overlay(i.getIntExtra("on", 1) == 1)
            "closing" -> thread { // the SDK ends a line by closing a pipe that another thread reads: does that always wake it?
                val slow = (1..2000).count { n ->
                    val (read, write) = ParcelFileDescriptor.createReliablePipe(); val from = java.io.FileInputStream(read.fileDescriptor); val t = thread { try { from.read(ByteArray(100)) } catch (_: java.io.IOException) { } }
                    Thread.sleep(n % 4L); read.close(); t.join(1000); val still = t.isAlive; write.close(); still
                }
                say("closed") { put("slow", slow) }
            }
            "threads" -> Thread.getAllStackTraces().filter { it.key.name.startsWith("My Apps") }.forEach { (t, s) -> Log.i("JOINT-threads", "${t.name}: ${s.joinToString(" < ") { "${it.className.substringAfterLast('.')}.${it.methodName}:${it.lineNumber}" }}") }
            "stall" -> { stall("nothing", false); stall("drops", true) }
            "field" -> field(i)
            "allow" -> cloud.allowAi { say("allowed") { put("state", it.state.name) } }
        }
    }
    /** A strip at the top of the screen that stays over other apps, as a bad app would do it. */
    private fun overlay(on: Boolean) {
        val m = getSystemService(WINDOW_SERVICE) as WindowManager; over?.let(m::removeView); over = null
        @Suppress("DEPRECATION") val type = if (Build.VERSION.SDK_INT >= 26) WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY else WindowManager.LayoutParams.TYPE_PHONE
        if (on) over = View(this).apply { setBackgroundColor(Color.MAGENTA) }.also { m.addView(it, WindowManager.LayoutParams(WindowManager.LayoutParams.MATCH_PARENT, 300, type, WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE, PixelFormat.OPAQUE).apply { gravity = Gravity.TOP }) }
        say("overlay")
    }
    /** A question whose pipe is never closed, with a byte now and then or nothing at all. The SDK can't do this, so it goes to My Apps directly. */
    private fun stall(tag: String, drops: Boolean) = thread {
        val began = System.currentTimeMillis(); val (read, write) = ParcelFileDescriptor.createPipe(); val id = java.util.UUID.randomUUID().toString().replace("-", ""); val out = ParcelFileDescriptor.AutoCloseOutputStream(write)
        val a = contentResolver.call(Uri.parse("content://com.arafeh.myapps.cloud"), "ai-ask", id, Bundle().apply { putParcelable("body", read) })!!; read.close()
        val over = java.util.concurrent.atomic.AtomicBoolean(); if (drops) thread { try { while (!over.get()) { out.write(' '.code); Thread.sleep(500) } } catch (_: java.io.IOException) { } }
        @Suppress("DEPRECATION") val said = ParcelFileDescriptor.AutoCloseInputStream(a.getParcelable("body")!!).use { it.readBytes() }; over.set(true); val ms = System.currentTimeMillis() - began
        say("stalled") { put("tag", tag).put("code", JSONObject(String(said)).optString("error")).put("ms", ms) }; try { out.close() } catch (_: java.io.IOException) { }
    }
    /** A text field with these words (`b64`), and the keyboard. `copy`, in base64 too, is copied first. */
    private fun field(i: Intent) {
        fun words(k: String) = i.getStringExtra(k)?.let { String(Base64.decode(it, 0)) }
        val f = EditText(this).apply { id = android.R.id.edit; setText(words("b64").orEmpty()); setSelection(text.length); gravity = Gravity.BOTTOM }; setContentView(f); f.requestFocus()
        f.postDelayed({ words("copy")?.let { (getSystemService(CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(ClipData.newPlainText("", it)) }; (getSystemService(INPUT_METHOD_SERVICE) as InputMethodManager).showSoftInput(f, 0); say("field") }, 500)
    }
    /** Extras: `tag`; the question as `b64`, and `bytes` to fill it up with x until it has that many; `how`, the instructions; `parts`, with commas. */
    private fun ask(i: Intent) {
        val began = System.currentTimeMillis(); val tag = i.getStringExtra("tag")!!; var text = String(Base64.decode(i.getStringExtra("b64"), 0)); val bytes = i.getIntExtra("bytes", 0); if (bytes > 0) text += "x".repeat(bytes - text.toByteArray().size)
        fun done(what: String, answer: String?, more: JSONObject.() -> Unit = {}) { val b = answer?.toByteArray(); say(what) { put("tag", tag).put("began", began); if (b != null) put("bytes", b.size).put("sha", MessageDigest.getInstance("SHA-256").digest(b).joinToString("") { "%02x".format(it) }); more() } }
        val failed = { e: CloudException -> done("failed", null) { put("code", e.code) } }; val how = i.getStringExtra("how").orEmpty(); val parts = i.getStringExtra("parts")
        open[tag] = if (parts == null) cloud.ask(text, how, failed) { done("answer", it) } else cloud.askParts(text, how, parts.split(','), failed) { a -> done("answer", a.entries.joinToString("\n") { "${it.key}=${it.value}" }) }
    }
}
