package com.arafeh.myapps

import android.Manifest
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf

class MainActivity : ComponentActivity() {
    private val store get() = (application as StoreApplication).store
    private val accounts get() = (application as StoreApplication).accounts
    private val tab = mutableIntStateOf(0)
    private val account = mutableStateOf(false)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        tab.intValue = savedInstanceState?.getInt("tab") ?: intent.getIntExtra("tab", 0)
        account.value = accounts.state.value.signedIn && (savedInstanceState?.getBoolean(ACCOUNT) ?: intent.getBooleanExtra(ACCOUNT, false))
        if (Build.VERSION.SDK_INT >= 33 && savedInstanceState == null && store.prefs.notify) requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
        setContent { StoreTheme { StoreScreen(store, accounts, tab.intValue, { tab.intValue = it }, account.value, ::showAccount, ::open, ::uninstall, ::darkHeader) } }
    }
    override fun onSaveInstanceState(outState: Bundle) { super.onSaveInstanceState(outState); outState.putInt("tab", tab.intValue); outState.putBoolean(ACCOUNT, account.value) }
    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); tab.intValue = intent.getIntExtra("tab", tab.intValue); account.value = accounts.state.value.signedIn && intent.getBooleanExtra(ACCOUNT, false) }

    /** Comes back from the installer or the uninstaller: look again. */
    override fun onResume() { super.onResume(); accounts.load(); store.readInstalled(); val s = store.state.value; if (s.apps == null || s.offline || System.currentTimeMillis() - s.checkedAt > 60_000) store.load() }

    /** The account when somebody is signed in, and otherwise the way to sign in. */
    @Suppress("DEPRECATION")
    private fun showAccount(on: Boolean) { if (on && !accounts.state.value.signedIn) startActivityForResult(Intent(this, SignInActivity::class.java), SIGN_IN) else account.value = on }
    @Deprecated("Deprecated in Java")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) { @Suppress("DEPRECATION") super.onActivityResult(requestCode, resultCode, data); if (requestCode == SIGN_IN && resultCode == RESULT_OK) account.value = true }

    private fun open(id: String) { val i = packageManager.getLaunchIntentForPackage(id); if (i != null) startActivity(i) else store.say("This app has no screen to open.") }
    @Suppress("DEPRECATION")
    private fun uninstall(id: String) = startActivity(Intent(Intent.ACTION_DELETE, Uri.fromParts("package", id, null)))
    /** White clock and battery over an app page's dark header. */
    private fun darkHeader(on: Boolean) {
        val clear = android.graphics.Color.TRANSPARENT
        enableEdgeToEdge(statusBarStyle = if (on) SystemBarStyle.dark(clear) else SystemBarStyle.auto(clear, clear))
    }

    companion object { const val ACCOUNT = "account"; private const val SIGN_IN = 1 }
}
