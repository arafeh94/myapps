package com.arafeh.aijoint

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.util.Base64
import android.util.Log
import android.widget.Button
import com.arafeh.myapps.sdk.Cloud
import com.arafeh.myapps.sdk.CloudAi
import com.arafeh.myapps.sdk.CloudChange
import com.arafeh.myapps.sdk.CloudException
import com.arafeh.myapps.sdk.CloudListener
import org.json.JSONObject
import java.security.MessageDigest

/** Does what ../run.py tells it. The log gets sizes, times and hashes, never a question or an answer: run.py looks for those everywhere, also in the log. */
class Main : Activity(), CloudListener {
    private lateinit var cloud: Cloud; private val open = HashMap<String, Cloud.Question>(); private var next: Intent? = null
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
            "allow" -> cloud.allowAi { say("allowed") { put("state", it.state.name) } }
        }
    }
    /** Extras: `tag`; the question as `b64`, and `bytes` to fill it up with x until it has that many; `how`, the instructions; `parts`, with commas. */
    private fun ask(i: Intent) {
        val began = System.currentTimeMillis(); val tag = i.getStringExtra("tag")!!; var text = String(Base64.decode(i.getStringExtra("b64"), 0)); val bytes = i.getIntExtra("bytes", 0); if (bytes > 0) text += "x".repeat(bytes - text.toByteArray().size)
        fun done(what: String, answer: String?, more: JSONObject.() -> Unit = {}) { val b = answer?.toByteArray(); say(what) { put("tag", tag).put("began", began); if (b != null) put("bytes", b.size).put("sha", MessageDigest.getInstance("SHA-256").digest(b).joinToString("") { "%02x".format(it) }); more() } }
        val failed = { e: CloudException -> done("failed", null) { put("code", e.code) } }; val how = i.getStringExtra("how").orEmpty(); val parts = i.getStringExtra("parts")
        open[tag] = if (parts == null) cloud.ask(text, how, failed) { done("answer", it) } else cloud.askParts(text, how, parts.split(','), failed) { a -> done("answer", a.entries.joinToString("\n") { "${it.key}=${it.value}" }) }
    }
}
