package com.arafeh.myapps

import android.os.Build
import android.os.Bundle
import android.os.SystemClock
import android.view.MotionEvent
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.lifecycle.lifecycleScope
import com.arafeh.myapps.ai.AiPc
import kotlinx.coroutines.launch
import org.json.JSONException
import java.io.IOException

/**
 * "Answer from a new PC?", when the PC that answers the apps is one this phone doesn't know. The SDK opens it, and so can any other app: opening it asks
 * the person and does nothing else. What they allow is the PC that is on the screen, whatever happens meanwhile, and leaving the screen is a no.
 */
class NewPcActivity : ComponentActivity() {
    private val accounts get() = (application as StoreApplication).accounts
    /** What is asked, for the account of [who]. It never changes while it is on the screen. */
    private class Question(val pc: AiPc, val name: String?, val who: String)
    private var question by mutableStateOf<Question?>(null)
    private var problem by mutableStateOf<String?>(null)
    private var busy by mutableStateOf(false)
    private var since = 0L

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (!accounts.state.value.signedIn) { finish(); return }
        enableEdgeToEdge()
        if (Build.VERSION.SDK_INT >= 31) window.setHideOverlayWindows(true)
        savedInstanceState?.run { getString("id")?.let { show(Question(AiPc(it, getString("key")!!), getString("name"), getString("who")!!)) } }
        if (question == null) look()
        setContent { StoreTheme {
            val s by accounts.state.collectAsState(); LaunchedEffect(s.signedIn) { if (!s.signedIn) finish() }
            Page()
        } }
    }
    override fun onSaveInstanceState(outState: Bundle) { super.onSaveInstanceState(outState); question?.let { outState.putString("id", it.pc.id); outState.putString("key", it.pc.key); outState.putString("name", it.name); outState.putString("who", it.who) } }
    /** The next Allow then starts with a new question, and never finds an old one. */
    override fun onStop() { super.onStop(); if (!isChangingConfigurations) finish() }

    private fun show(q: Question) { question = q; since = SystemClock.elapsedRealtime() }
    private fun look() {
        if (busy) return
        busy = true; problem = null
        lifecycleScope.launch {
            try {
                val pc = accounts.answeringPc()
                if (pc == null) problem = "Your PC is off. Turn it on, then try again."
                else if (accounts.ai.pcs.knows(pc)) finish() // nothing to ask
                else {
                    fun name() = accounts.state.value.account?.devices?.find { it.id == pc.id }?.name
                    if (name() == null) accounts.refresh() // before it shows, so that nothing moves under a finger
                    show(Question(pc, name(), accounts.state.value.email))
                }
            } catch (e: IOException) { problem = Accounts.words(e) } catch (_: JSONException) { problem = Accounts.words(IOException()) } finally { busy = false }
        }
    }
    private fun allow() {
        val q = question ?: return
        if (SystemClock.elapsedRealtime() - since < 700) return // a tap that was meant for what was there before
        if (accounts.state.value.run { signedIn && email == q.who }) accounts.ai.pcs.accept(q.pc)
        finish()
    }

    /** Before Android 12 another app can draw over this screen, and make a tap here look like something else. */
    override fun dispatchTouchEvent(e: MotionEvent): Boolean {
        val covered = MotionEvent.FLAG_WINDOW_IS_OBSCURED or if (Build.VERSION.SDK_INT >= 29) MotionEvent.FLAG_WINDOW_IS_PARTIALLY_OBSCURED else 0
        if (e.flags and covered == 0) return super.dispatchTouchEvent(e)
        problem = "Another app is drawn over this screen. Close it, then try again."; return true
    }

    @Composable private fun Page() = Sheet(::finish) {
        val p = LocalPalette.current; val q = question
        Row(Modifier.padding(top = 32.dp, bottom = 32.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
            Tile(Icons.Phone); repeat(3) { Box(Modifier.size(5.dp).clip(CircleShape).background(p.muted)) }; Tile(Icons.Computer)
        }
        Words("Answer from a new PC?", 27, bold = true, align = TextAlign.Center)
        q?.name?.let { Words(it, 16, p.muted, lines = 2, align = TextAlign.Center) }
        if (q != null || busy) Column(Modifier.padding(top = 16.dp).fillMaxWidth().clip(RoundedCornerShape(24.dp)).background(p.card).padding(20.dp)) {
            Words("Its code", 16, bold = true); Spacer(Modifier.height(8.dp))
            val code = q?.pc?.code?.split(' ')
            repeat(2) { row -> Row(Modifier.fillMaxWidth().padding(vertical = 2.dp)) { repeat(3) { i -> Box(Modifier.weight(1f), Alignment.Center) {
                if (code != null) Words(code[row * 3 + i], 22, bold = true) else Box(Modifier.padding(vertical = 3.dp).size(56.dp, 24.dp).clip(RoundedCornerShape(6.dp)).background(p.line))
            } } } }
            Words("My Apps on that PC shows the same code.\nCompare them if you want to be sure.", 14, p.muted, modifier = Modifier.padding(top = 10.dp, bottom = 14.dp))
            Box(Modifier.fillMaxWidth().height(1.dp).background(p.line))
            Words("Didn't change your PC? Compare the code first.", 14, bold = true, modifier = Modifier.padding(top = 14.dp))
        }
        Spacer(Modifier.height(40.dp))
        problem?.let { Words(it, 14, p.alert, modifier = Modifier.padding(horizontal = 16.dp).semantics { liveRegion = LiveRegionMode.Polite }, align = TextAlign.Center) }
        val wide = Modifier.fillMaxWidth().padding(horizontal = 8.dp)
        if (q == null && !busy) Pill("Try again", wide) { look() } else Pill("Allow", wide, if (q == null) Kind.Off else Kind.Main) { allow() }
        Quiet("Don't allow", ::finish)
    }
    @Composable private fun Tile(icon: ImageVector) = Box(Modifier.size(88.dp).clip(RoundedCornerShape(18.dp)).background(LocalPalette.current.tonal), Alignment.Center) { Glyph(icon, null, LocalPalette.current.onTonal, 48.dp) }
}
