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

class MainActivity : ComponentActivity() {
    private val store get() = (application as StoreApplication).store
    private val tab = mutableIntStateOf(0)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        tab.intValue = savedInstanceState?.getInt("tab") ?: intent.getIntExtra("tab", 0)
        if (Build.VERSION.SDK_INT >= 33 && savedInstanceState == null && store.prefs.notify) requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
        setContent { StoreTheme { StoreScreen(store, tab.intValue, { tab.intValue = it }, ::open, ::uninstall, ::darkHeader) } }
    }
    override fun onSaveInstanceState(outState: Bundle) { super.onSaveInstanceState(outState); outState.putInt("tab", tab.intValue) }
    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); tab.intValue = intent.getIntExtra("tab", tab.intValue) }

    /** Comes back from the installer or the uninstaller: look again. */
    override fun onResume() { super.onResume(); store.readInstalled(); val s = store.state.value; if (s.apps == null || s.offline || System.currentTimeMillis() - s.checkedAt > 60_000) store.load() }

    private fun open(id: String) { val i = packageManager.getLaunchIntentForPackage(id); if (i != null) startActivity(i) else store.say("This app has no screen to open.") }
    @Suppress("DEPRECATION")
    private fun uninstall(id: String) = startActivity(Intent(Intent.ACTION_DELETE, Uri.fromParts("package", id, null)))
    /** White clock and battery over an app page's dark header. */
    private fun darkHeader(on: Boolean) {
        val clear = android.graphics.Color.TRANSPARENT
        enableEdgeToEdge(statusBarStyle = if (on) SystemBarStyle.dark(clear) else SystemBarStyle.auto(clear, clear))
    }
}
