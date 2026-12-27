package com.arafeh.myapps

import android.app.Activity
import androidx.compose.ui.platform.LocalContext
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId

/** Something to be sure about before it happens. */
private class Sure(val title: String, val text: String, val button: String, val alert: Boolean, val run: () -> Unit)

fun usedText(seen: Instant, today: LocalDate = LocalDate.now(), zone: ZoneId = ZoneId.systemDefault()): String =
    when (val days = java.time.temporal.ChronoUnit.DAYS.between(seen.atZone(zone).toLocalDate(), today)) { in Long.MIN_VALUE..0 -> "Used today"; 1L -> "Used yesterday"; else -> "Used $days days ago" }
fun savedText(bytes: Long, limit: Long = 0) = if (bytes < 1000) "Nothing saved yet" else
    "Encrypted, ${if (bytes < 100_000) "${bytes / 1000} KB" else sizeText(bytes)}${if (limit > 0) " of ${limit / 1048576} MB" else ""}"

@Composable fun AccountPage(accounts: Accounts, s: AccountState, apps: List<StoreApp>, back: () -> Unit) {
    val p = LocalPalette.current; val from = LocalContext.current as Activity
    var sure by remember { mutableStateOf<Sure?>(null) }
    LaunchedEffect(Unit) { accounts.seen(); accounts.refresh() }
    LaunchedEffect(s.account) { if (s.account != null) accounts.lookAtPc() }
    @Composable fun act(text: String, color: Color = p.accent, run: () -> Unit) =
        Box(Modifier.heightIn(min = 48.dp).clip(CircleShape).clickable(enabled = !s.busy, role = Role.Button, onClick = run).padding(horizontal = 10.dp), Alignment.Center) { Words(text, 14, color, true) }
    Column(Modifier.fillMaxSize().statusBarsPadding().verticalScroll(rememberScrollState()).padding(top = 8.dp, bottom = 24.dp), Arrangement.spacedBy(12.dp)) {
        Row(Modifier.padding(horizontal = 8.dp), Arrangement.spacedBy(4.dp), Alignment.CenterVertically) { IconTap(Icons.Back, "Back", back); Words("Account", 22, bold = true) }
        Card { Row(Modifier.padding(horizontal = 14.dp, vertical = 6.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) { Face(s.name, 56); Column { Words(s.name, 18, bold = true); Words(s.email, 14, p.muted) } } }
        (s.problem ?: if (s.offline) "Can't reach My Apps. This may be out of date." else null)?.let { Words(it, 14, if (s.problem != null) p.alert else p.muted, modifier = Modifier.padding(horizontal = 24.dp).semantics { liveRegion = LiveRegionMode.Polite }) }
        val a = s.account
        if (a == null) repeat(2) { Box(Modifier.padding(horizontal = 12.dp).fillMaxWidth().height(150.dp).clip(RoundedCornerShape(24.dp)).background(p.line)) }
        else {
            Words("Devices", 18, bold = true, modifier = Modifier.padding(horizontal = 24.dp))
            Card { a.devices.forEach { d -> Line(if (d.platform == "android") Icons.Phone else Icons.Computer, d.name, if (d.thisOne) "This phone" else "${d.os}, ${usedText(d.seen).replaceFirstChar(Char::lowercase)}") {
                if (!d.thisOne) act("Sign out") { sure = Sure("Sign out ${d.name}?", "Its apps stop syncing. What is on it stays there.", "Sign out", false) { accounts.signOutDevice(d.id) } }
            } } }
            if (a.apps.isNotEmpty()) {
                Words("Apps", 18, bold = true, modifier = Modifier.padding(horizontal = 24.dp))
                Card { a.apps.forEach { x ->
                    val app = apps.find { it.id == x.id }; val name = app?.name ?: x.id
                    Line(Icons.Apps, name, savedText(x.used, x.limit), app) {
                        act("Remove") { sure = Sure("Remove $name?", "What $name saved in your account is deleted, and it is signed out on all your devices. What is on the devices stays.", "Remove", true) { accounts.removeApp(x.id) } }
                    }
                } }
            }
            s.pc?.let { pc ->
                Words("AI for apps", 18, bold = true, modifier = Modifier.padding(horizontal = 24.dp))
                Card { Line(Icons.Computer, a.devices.find { it.id == pc.id }?.name ?: "Your PC", (if (pc.on) "On, answers your apps" else "Off now") + (pc.pc?.let { "\nCode ${it.code}" } ?: ""), lines = 4) {} } // a code is never cut off
            }
        }
        Card {
            Row(Modifier.fillMaxWidth().padding(start = 14.dp, end = 4.dp), Arrangement.SpaceBetween, Alignment.CenterVertically) { Words("Sign out everywhere", 16, bold = true, modifier = Modifier.weight(1f)); act("Sign out all") { sure = Sure("Sign out everywhere?", "All your devices stop syncing. What is on them stays there.", "Sign out all", false) { accounts.signOutAll() } } }
            Box(Modifier.padding(horizontal = 14.dp, vertical = 4.dp).fillMaxWidth().height(1.dp).background(p.line))
            Row(Modifier.fillMaxWidth().padding(start = 14.dp, end = 4.dp), Arrangement.SpaceBetween, Alignment.CenterVertically) { Words("Delete account", 16, bold = true, modifier = Modifier.weight(1f)); act("Delete", p.alert) { sure = Sure("Delete your account?", "Everything your apps saved here is removed for good. Google asks who you are first.", "Delete", true) { accounts.deleteAccount(from) } } }
        }
        Pill("Sign out", Modifier.fillMaxWidth().padding(horizontal = 24.dp), if (s.busy) Kind.Off else Kind.Outline) { sure = Sure("Sign out?", "Your apps on this phone stop syncing. What is on it stays here.", "Sign out", false) { accounts.signOut() } }
    }
    sure?.let { q -> Ask(q) { sure = null } }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable private fun Ask(q: Sure, close: () -> Unit) {
    val p = LocalPalette.current
    ModalBottomSheet(close, sheetState = rememberModalBottomSheetState(true), containerColor = p.background, dragHandle = { Box(Modifier.padding(top = 12.dp).size(32.dp, 4.dp).clip(CircleShape).background(p.muted)) }) {
        Column(Modifier.fillMaxWidth().padding(24.dp).navigationBarsPadding(), Arrangement.spacedBy(12.dp), Alignment.CenterHorizontally) {
            Words(q.title, 22, bold = true, modifier = Modifier.fillMaxWidth()); Words(q.text, 16, p.muted, modifier = Modifier.fillMaxWidth().padding(bottom = 12.dp))
            Box(Modifier.fillMaxWidth().heightIn(min = 52.dp).clip(CircleShape).background(if (q.alert) Color(0xFFB3261E) else p.accent).clickable(role = Role.Button) { close(); q.run() }, Alignment.Center) { Words(q.button, 15, if (q.alert) Color.White else p.onAccent, true) }
            Box(Modifier.heightIn(min = 48.dp).clip(CircleShape).clickable(role = Role.Button, onClick = close).padding(horizontal = 20.dp), Alignment.Center) { Words("Cancel", 15, p.accent, true) }
        }
    }
}

@Composable private fun Line(icon: ImageVector, title: String, sub: String, app: StoreApp? = null, lines: Int = 2, end: @Composable () -> Unit) =
    Row(Modifier.fillMaxWidth().padding(start = 14.dp, end = 4.dp, top = 8.dp, bottom = 8.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
        if (app != null) AppIcon(app, 48.dp) else Box(Modifier.size(48.dp).clip(RoundedCornerShape(12.dp)).background(LocalPalette.current.tonal), Alignment.Center) { Glyph(icon, null, LocalPalette.current.onTonal, 26.dp) }
        Column(Modifier.weight(1f)) { Words(title, 16, bold = true, lines = 1); Words(sub, 14, LocalPalette.current.muted, lines = lines) }
        end()
    }

/** In Settings: who is signed in, or a way to sign in. */
@Composable fun AccountCard(s: AccountState, open: () -> Unit) = Card {
    val p = LocalPalette.current
    if (!s.signedIn) Row(Modifier.fillMaxWidth().padding(horizontal = 14.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) { Words("Sync your apps", 17, bold = true); Words("The same on all your devices", 14, p.muted) }
        Pill("Sign in", Modifier.size(100.dp, 48.dp), onClick = open)
    } else Row(Modifier.fillMaxWidth().clickable(role = Role.Button, onClick = open).padding(horizontal = 14.dp, vertical = 4.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
        Face(s.name, 50)
        Column(Modifier.weight(1f)) {
            Words(s.name, 17, bold = true, lines = 1)
            Words(s.account?.let { "${it.devices.size} ${if (it.devices.size == 1) "device" else "devices"}, ${it.apps.size} ${if (it.apps.size == 1) "app" else "apps"}" } ?: s.email, 14, p.muted, lines = 1)
        }
        Glyph(Icons.Next, null, p.muted, 22.dp)
    }
}
