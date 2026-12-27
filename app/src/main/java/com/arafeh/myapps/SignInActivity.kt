package com.arafeh.myapps

import android.app.Activity
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.core.graphics.drawable.toBitmap
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.launch
import java.io.IOException

/**
 * Signs in with Google, for My Apps itself or for one of the store's apps, which the person then allows once.
 * An app opens it with startActivityForResult, so that Android says which app it is.
 */
class SignInActivity : ComponentActivity() {
    private val accounts get() = (application as StoreApplication).accounts
    private var busy by mutableStateOf(false)
    private var problem by mutableStateOf<String?>(null)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        val pkg = callingPackage
        if (pkg == null || packageManager.checkSignatures(pkg, packageName) != PackageManager.SIGNATURE_MATCH) { finish(); return } // not an app from the store
        val info = packageManager.getApplicationInfo(pkg, 0); val self = pkg == packageName
        val name = info.loadLabel(packageManager).toString(); val icon = info.loadIcon(packageManager).toBitmap(264, 264).asImageBitmap()
        if (accounts.state.value.signedIn && (self || accounts.keyOf(pkg) != null)) return done()
        setContent { StoreTheme {
            val s by accounts.state.collectAsState()
            if (!s.signedIn) SignIn(if (self) null else name, self) else if (!self) Allow(name, icon, s, pkg)
        } }
    }

    private fun done() { val s = accounts.state.value; setResult(Activity.RESULT_OK, Intent().putExtra("name", s.name).putExtra("email", s.email)); finish() }
    private fun attempt(what: suspend () -> Unit) {
        if (busy) return
        busy = true; problem = null
        lifecycleScope.launch { try { what() } catch (e: IOException) { problem = Accounts.words(e) } finally { busy = false } }
    }

    @Composable private fun Trouble() = problem?.let { Words(it, 14, LocalPalette.current.alert, modifier = Modifier.padding(horizontal = 16.dp).semantics { liveRegion = LiveRegionMode.Polite }, align = TextAlign.Center) }

    @Composable private fun SignIn(app: String?, self: Boolean) = Sheet(::finish) {
        val p = LocalPalette.current
        Image(painterResource(R.drawable.sync), null, Modifier.fillMaxWidth().clip(RoundedCornerShape(28.dp)).background(p.tonal).height(300.dp), contentScale = ContentScale.Fit)
        Words(if (app == null) "Sync your apps" else "Sync $app", 30, bold = true, modifier = Modifier.padding(top = 28.dp), align = TextAlign.Center)
        Words("What you save in your apps,\nthe same on all your devices.", 16, p.muted, align = TextAlign.Center)
        Spacer(Modifier.height(48.dp)); Trouble()
        // Google's own look for this button, the same in light and dark
        Row(Modifier.padding(horizontal = 8.dp).fillMaxWidth().heightIn(min = 56.dp).clip(CircleShape).background(Color.White).border(1.dp, Color(0xFF747775), CircleShape)
            .clickable(enabled = !busy, role = Role.Button) { attempt {
                val nonce = accounts.nonce(); val token = Google.ask(this@SignInActivity, nonce) ?: return@attempt
                accounts.signIn(nonce, token); if (self) done()
            } }.padding(horizontal = 16.dp), Arrangement.spacedBy(14.dp, Alignment.CenterHorizontally), Alignment.CenterVertically) {
            if (!busy) Image(painterResource(R.drawable.google), null, Modifier.size(22.dp))
            Words(if (busy) "Signing in" else "Continue with Google", 16, Color(0xFF1F1F1F), true)
        }
        Quiet("Not now", ::finish)
    }

    @Composable private fun Allow(app: String, icon: androidx.compose.ui.graphics.ImageBitmap, s: AccountState, pkg: String) = Sheet(::finish) {
        val p = LocalPalette.current
        Row(Modifier.padding(top = 32.dp, bottom = 32.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
            Image(icon, null, Modifier.size(88.dp).clip(RoundedCornerShape(18.dp)))
            repeat(3) { Box(Modifier.size(5.dp).clip(CircleShape).background(p.muted)) }
            Face(s.name, 88)
        }
        Words("Let $app use\nyour account?", 27, bold = true, align = TextAlign.Center)
        Words(s.email, 16, p.muted, align = TextAlign.Center)
        Column(Modifier.padding(top = 16.dp).fillMaxWidth().clip(RoundedCornerShape(24.dp)).background(p.card).padding(20.dp), Arrangement.spacedBy(16.dp)) {
            listOf("Save its own data" to "Encrypted, and kept apart from other apps", "See your name and email" to "To show who is signed in").forEach { (a, b) ->
                Row(horizontalArrangement = Arrangement.spacedBy(14.dp)) {
                    Box(Modifier.padding(top = 2.dp).size(24.dp).clip(CircleShape).background(p.tonal), Alignment.Center) { Glyph(Icons.Check, null, p.onTonal, 16.dp) }
                    Column { Words(a, 16, bold = true); Words(b, 14, p.muted) }
                }
            }
            Words("It can't see what your other apps save.", 14, p.muted)
        }
        Spacer(Modifier.height(40.dp)); Trouble()
        Pill(if (busy) "One moment" else "Allow", Modifier.fillMaxWidth().padding(horizontal = 8.dp)) { attempt { accounts.allow(pkg); done() } }
        Quiet("Don't allow", ::finish)
    }
}

/** A page with one question. The other pages that another app opens look the same. */
@Composable fun Sheet(close: () -> Unit, content: @Composable ColumnScope.() -> Unit) = Box(Modifier.fillMaxSize().background(LocalPalette.current.background).safeDrawingPadding()) {
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp).padding(top = 56.dp, bottom = 24.dp), Arrangement.spacedBy(8.dp), Alignment.CenterHorizontally, content)
    Box(Modifier.align(Alignment.TopEnd).padding(4.dp)) { IconTap(Icons.Close, "Close", close) }
}
@Composable fun Quiet(text: String, onClick: () -> Unit) = Box(Modifier.heightIn(min = 48.dp).clip(CircleShape).clickable(role = Role.Button, onClick = onClick).padding(horizontal = 20.dp), Alignment.Center) { Words(text, 15, LocalPalette.current.accent, true) }

/** The first letter of the person's name, always in the same colour. */
@Composable fun Face(name: String, size: Int) = Box(Modifier.size(size.dp).clip(CircleShape).background(Color(0xFF7E74CB)), Alignment.Center) {
    Words(name.trim().take(1).uppercase().ifEmpty { "?" }, size / 2, Color.White, true)
}
