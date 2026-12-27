package com.arafeh.aitest

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.util.Log
import com.arafeh.myapps.sdk.Cloud
import com.arafeh.myapps.sdk.CloudAi
import com.arafeh.myapps.sdk.CloudChange
import com.arafeh.myapps.sdk.CloudListener

/** Does what run.py tells it, and says in the log what came of it. Everything it asks is made up. */
class Main : Activity(), CloudListener {
    private lateinit var cloud: Cloud; private var last: Cloud.Question? = null
    private fun say(what: String) { Log.i("AITEST", what) }
    override fun onCreate(state: Bundle?) { super.onCreate(state); cloud = Cloud(this, this) { Log.w("AITEST-problem", it) }; cloud.start(); cloud.live = true; run(intent) }
    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); run(intent) }
    @Deprecated("") override fun onActivityResult(request: Int, result: Int, data: Intent?) { if (result == RESULT_OK) { cloud.signedIn(data); say("signed in") } else say("not signed in") }
    override fun changed(changes: List<CloudChange>) {}
    override fun sendEverything() {}
    override fun aiChanged(ai: CloudAi) { say("changed ${ai.state} ${ai.onPhone}") }

    private fun run(i: Intent) {
        val text = i.getStringExtra("text").orEmpty(); val failed = { e: Exception -> say("failed ${(e as com.arafeh.myapps.sdk.CloudException).code}") }
        when (i.getStringExtra("do")) {
            "sign-in" -> @Suppress("DEPRECATION") startActivityForResult(cloud.signInIntent()!!, 1)
            "state" -> say("state ${cloud.ai.state} ${cloud.ai.onPhone}")
            "ask" -> last = cloud.ask(text, "Reply", failed) { say("answer $it") }
            "big" -> last = cloud.ask("\u0645/".repeat(12000), null, failed) { say("answer ${it == "|" + "\u0645/".repeat(12000)}") }
            "parts" -> last = cloud.askParts(text, "Two ways", listOf("formal", "casual"), failed) { say("answer $it") }
            "cancel" -> { last?.cancel(); say("cancelled") }
            "allow" -> cloud.allowAi { say("allow ${it.state} ${it.onPhone}") }
        }
    }
}
