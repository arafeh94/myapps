package com.arafeh.myapps

import android.os.Build
import androidx.activity.compose.BackHandler
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

private val sdk = Build.VERSION.SDK_INT
private fun day(i: Instant): String {
    val d = i.atZone(ZoneId.systemDefault()).toLocalDate()
    return d.format(DateTimeFormatter.ofPattern(if (d.year == LocalDate.now().year) "d MMM" else "d MMM yyyy", Locale.ENGLISH))
}
private fun checked(ms: Long): String {
    if (ms == 0L) return "Not checked yet"
    val t = Instant.ofEpochMilli(ms).atZone(ZoneId.systemDefault())
    return "Last checked " + (if (t.toLocalDate() == LocalDate.now()) "today" else day(t.toInstant())) + ", " + t.format(DateTimeFormatter.ofPattern("H:mm"))
}

private class Actions(val store: Store, val open: (String) -> Unit, val uninstall: (String) -> Unit, val show: (String) -> Unit)

@Composable fun StoreScreen(store: Store, accounts: Accounts, tab: Int, setTab: (Int) -> Unit, account: Boolean, showAccount: (Boolean) -> Unit, open: (String) -> Unit, uninstall: (String) -> Unit, darkHeader: (Boolean) -> Unit) {
    val s by store.state.collectAsState(); val me by accounts.state.collectAsState()
    var page by rememberSaveable { mutableStateOf<String?>(null) }
    var searching by rememberSaveable { mutableStateOf(false) }
    val act = remember(store) { Actions(store, open, uninstall) { page = it } }
    val shown = s.apps?.find { it.id == page }
    val p = LocalPalette.current
    BackHandler(page != null || searching || tab != 0) { if (page != null) page = null else if (searching) searching = false else setTab(0) }
    val inAccount = account && me.signedIn
    BackHandler(inAccount) { showAccount(false) }
    LaunchedEffect(me.signedIn) { if (!me.signedIn && account) showAccount(false) } // signed out, here or from another device
    val dark = shown != null && !s.offline && !inAccount
    LaunchedEffect(dark) { darkHeader(dark) }
    Column(Modifier.fillMaxSize().background(p.background)) {
        Box(Modifier.weight(1f).fillMaxWidth()) {
            when {
                inAccount -> AccountPage(accounts, me, s.apps.orEmpty()) { showAccount(false) }
                tab == 2 && page == null -> Settings(store, s, me) { showAccount(true) }
                s.offline -> Offline(s.loading, store::load)
                s.apps == null -> Skeleton()
                shown != null -> AppPage(shown, s, act, { page = null }, { page = null; searching = true })
                searching -> Search(s, act) { searching = false }
                tab == 1 -> Updates(s, act)
                else -> Home(s, act, me, { showAccount(true) }) { searching = true }
            }
            s.message?.let { Message(it) { store.say(null) } }
        }
        BottomBar(tab, store.updates(s).size) { page = null; searching = false; showAccount(false); setTab(it) }
    }
}

@Composable private fun Message(text: String, done: () -> Unit) {
    LaunchedEffect(text) { delay(6_000); done() }
    val p = LocalPalette.current
    Box(Modifier.fillMaxSize().padding(12.dp), Alignment.BottomCenter) {
        Box(Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(p.text).clickable(onClick = done).padding(16.dp).semantics { liveRegion = LiveRegionMode.Polite }) { Words(text, 14, p.background) }
    }
}

@Composable private fun BottomBar(tab: Int, updates: Int, pick: (Int) -> Unit) {
    val p = LocalPalette.current
    Row(Modifier.fillMaxWidth().background(p.bar).windowInsetsPadding(WindowInsets.navigationBars).height(72.dp)) {
        listOf("Apps" to Icons.Apps, "Updates" to Icons.Download, "Settings" to Icons.Settings).forEachIndexed { i, (name, icon) ->
            val on = i == tab
            Column(Modifier.weight(1f).height(72.dp).selectable(on, role = Role.Tab) { pick(i) }, Arrangement.Center, Alignment.CenterHorizontally) {
                Box(Modifier.size(64.dp, 32.dp).clip(CircleShape).background(if (on) p.selected else Color.Transparent), Alignment.Center) {
                    Glyph(icon, null, if (on) p.onTonal else p.muted, 22.dp)
                    if (i == 1 && updates > 0) Box(Modifier.align(Alignment.TopEnd).padding(end = 10.dp).size(17.dp).clip(CircleShape).background(p.alert), Alignment.Center) { Words("$updates", 11, Color.White, true) }
                }
                Words(name, 12, if (on) p.text else p.muted, on, Modifier.padding(top = 3.dp))
            }
        }
    }
}

/** The one button an app has right now, the same on every screen. */
@Composable private fun MainButton(a: StoreApp, s: StoreState, act: Actions, modifier: Modifier) {
    val self = a.id == BuildConfig.APPLICATION_ID; val p = LocalPalette.current
    val w = s.work[a.id]; val status = statusOf(a, s.installed[a.id], sdk)
    key(a.id) {
        val shape by animateFloatAsState(if (w == null) 0f else 1f, tween(300), label = "button")
        if (w != null || shape > 0f) {
            val from = when (status) { Status.UpToDate -> if (self) Color.Transparent else p.tonal; Status.NeedsNewerAndroid -> p.card; else -> p.accent }
            // Installing can be stopped too: Android's question can be closed without an answer.
            RingButton("Stop ${a.name}", shape, (w as? Work.Downloading)?.let { percent(it) / 100f }, from, modifier) { act.store.cancel(a.id) }
        } else when (status) {
            Status.NotInstalled -> Pill("Install", modifier) { act.store.install(a) }
            Status.UpdateReady -> Pill("Update", modifier) { act.store.install(a) }
            Status.UpToDate -> if (!self) Pill("Open", modifier, Kind.Soft) { act.open(a.id) }
            Status.NeedsNewerAndroid -> Pill("Android ${androidName(a.latest.minSdk)}+", modifier, Kind.Off) {}
        }
    }
}
private fun percent(w: Work.Downloading) = if (w.total <= 0) 0 else (w.done * 100 / w.total).toInt().coerceIn(0, 100)
private fun line(a: StoreApp, s: StoreState) = if (a.id in s.work) "Updating" else when (statusOf(a, s.installed[a.id], sdk)) {
    Status.UpdateReady -> "${a.latest.versionName} ready"; Status.UpToDate -> "Up to date"
    Status.NotInstalled -> sizeText(a.latest.size); Status.NeedsNewerAndroid -> "Needs Android ${androidName(a.latest.minSdk)}"
}

@Composable private fun AppRow(a: StoreApp, sub: String, s: StoreState, act: Actions) =
    Row(Modifier.fillMaxWidth().clickable { act.show(a.id) }.padding(horizontal = 14.dp, vertical = 8.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
        AppIcon(a, 60.dp)
        Column(Modifier.weight(1f)) { Words(a.name, 16, bold = true, lines = 1); Words(if (s.work[a.id] == Work.Installing) "Installing" else sub, 13, LocalPalette.current.muted, lines = 2) }
        MainButton(a, s, act, Modifier.width(96.dp))
    }

@Composable private fun SearchBox(me: AccountState, account: () -> Unit, modifier: Modifier = Modifier, onClick: () -> Unit) = Row(modifier.padding(horizontal = 16.dp, vertical = 8.dp).fillMaxWidth().heightIn(min = 50.dp).clip(CircleShape)
    .background(LocalPalette.current.card).clickable(role = Role.Button, onClick = onClick).padding(start = 16.dp, end = 2.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
    Glyph(Icons.Search, null, LocalPalette.current.muted, 22.dp); Words("Search your apps", 16, LocalPalette.current.muted, modifier = Modifier.weight(1f))
    if (me.signedIn) Box(Modifier.size(48.dp).clip(CircleShape).clickable(role = Role.Button, onClickLabel = "Your account", onClick = account).semantics { contentDescription = "Your account" }, Alignment.Center) { Face(me.name, 32) }
}

@Composable private fun Home(s: StoreState, act: Actions, me: AccountState, account: () -> Unit, search: () -> Unit) {
    val p = LocalPalette.current; val all = s.apps.orEmpty()
    var group by rememberSaveable { mutableStateOf("All") }
    val recent = remember(all) { Instant.now().minusSeconds(14 * 86_400) }
    val apps = when (group) { "All" -> all; "New" -> all.filter { it.latest.date > recent }; else -> all.filter { it.category == group } }
    Column(Modifier.fillMaxSize()) {
        Column(Modifier.background(p.header).statusBarsPadding()) {
            SearchBox(me, account, onClick = search)
            Row(Modifier.padding(horizontal = 12.dp)) {
                listOf("All", "Games", "Tools", "New").forEach { g ->
                    val on = g == group
                    Box(Modifier.heightIn(min = 48.dp).selectable(on, role = Role.Tab) { group = g }.padding(horizontal = 12.dp).drawBehind {
                        if (on) drawLine(p.accent, Offset(0f, size.height - 2.dp.toPx()), Offset(size.width, size.height - 2.dp.toPx()), 3.dp.toPx(), StrokeCap.Round)
                    }, Alignment.Center) { Words(g, 15, if (on) p.accent else p.muted, true) }
                }
            }
        }
        val scroll = rememberScrollState()
        LaunchedEffect(group) { scroll.scrollTo(0) }
        Column(Modifier.weight(1f).verticalScroll(scroll).padding(vertical = 16.dp), Arrangement.spacedBy(12.dp)) {
            if (apps.isEmpty()) Words(if (all.isEmpty()) "No apps published yet." else "Nothing here yet.", 15, p.muted, modifier = Modifier.padding(24.dp))
            val order = apps.sortedBy { when (statusOf(it, s.installed[it.id], sdk)) { Status.UpdateReady -> 0; Status.NotInstalled -> 1; else -> 2 } }
            val big = order.filter { it.banner != null && it.id != BuildConfig.APPLICATION_ID }.take(5)
            if (big.isNotEmpty()) LazyRow(contentPadding = PaddingValues(horizontal = 24.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                items(big, key = { it.id }) { a ->
                    Column(Modifier.width(if (big.size == 1) 340.dp else 292.dp).clip(RoundedCornerShape(topStart = 16.dp, topEnd = 16.dp)).clickable { act.show(a.id) }) {
                        Picture(a.banner, Modifier.fillMaxWidth().aspectRatio(292f / 164f).clip(RoundedCornerShape(16.dp)))
                        Row(Modifier.padding(top = 10.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
                            AppIcon(a, 48.dp)
                            Column(Modifier.weight(1f)) { Words(a.name, 15, bold = true, lines = 1); Words("${if (a.category == "Games") "Game" else "Tool"}, ${sizeText(a.latest.size)}", 13, p.muted, lines = 1) }
                            MainButton(a, s, act, Modifier.width(100.dp))
                        }
                    }
                }
            }
            val mine = apps.filter { it.id in s.installed }
            if (mine.isNotEmpty()) Card {
                Heading("Installed")
                LazyRow(contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp), horizontalArrangement = Arrangement.spacedBy(14.dp)) {
                    items(mine, key = { it.id }) { a ->
                        Column(Modifier.width(112.dp).clip(RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp)).clickable { act.show(a.id) }) {
                            AppIcon(a, 112.dp); Words(a.name, 14, bold = true, lines = 1, modifier = Modifier.padding(top = 8.dp))
                            Words(line(a, s), 13, if (a.id in s.work || statusOf(a, s.installed[a.id], sdk) == Status.UpdateReady) p.accent else p.muted, lines = 1)
                        }
                    }
                }
            }
            val rest = apps.filter { it.id !in s.installed }
            if (rest.isNotEmpty()) Card { Heading("Ready to install"); rest.forEach { AppRow(it, it.tagline.ifEmpty { sizeText(it.latest.size) }, s, act) } }
        }
    }
}

@Composable private fun Updates(s: StoreState, act: Actions) {
    val p = LocalPalette.current; val ready = act.store.updates(s); val fine = s.apps.orEmpty().filter { it.id in s.installed && it !in ready }
    Column(Modifier.fillMaxSize().statusBarsPadding().verticalScroll(rememberScrollState()).padding(vertical = 16.dp), Arrangement.spacedBy(12.dp)) {
        Words("Updates", 28, bold = true, modifier = Modifier.padding(horizontal = 24.dp))
        Row(Modifier.fillMaxWidth().padding(horizontal = 24.dp).heightIn(min = 48.dp), Arrangement.SpaceBetween, Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                val busy = ready.count { it.id in s.work }
                Words(if (busy > 0) "Updating $busy ${if (busy == 1) "app" else "apps"}" else when (ready.size) { 0 -> "Everything is up to date"; 1 -> "1 update ready"; else -> "${ready.size} updates ready" }, 16, bold = true)
                if (ready.isNotEmpty()) Words(sizeText(ready.sumOf { it.latest.size }), 13, p.muted)
            }
            if (ready.size > 1 && ready.any { it.id !in s.work }) Pill("Update all", Modifier.width(120.dp)) { act.store.installAll(ready) }
        }
        ready.forEach { a -> Card {
            AppRow(a, "${s.installed[a.id]?.versionName} to ${a.latest.versionName}", s, act)
            if (a.latest.notes.isNotEmpty()) { Box(Modifier.padding(horizontal = 14.dp, vertical = 8.dp).fillMaxWidth().height(1.dp).background(p.line)); Words(a.latest.notes, 14, modifier = Modifier.padding(horizontal = 14.dp)) }
        } }
        if (fine.isNotEmpty()) Card { Heading("Up to date"); fine.forEach { AppRow(it, "Version ${s.installed[it.id]?.versionName}, ${sizeText(s.installed[it.id]?.bytes ?: 0)}", s, act) } }
        if (s.installed.isNotEmpty()) Card { Heading("On this phone"); Words("Your apps use ${sizeText(s.installed.values.sumOf { it.bytes })}", 14, p.muted, modifier = Modifier.padding(horizontal = 14.dp)) }
        Row(Modifier.fillMaxWidth().padding(horizontal = 24.dp), Arrangement.SpaceBetween, Alignment.CenterVertically) {
            Words(checked(s.checkedAt), 14, p.muted, modifier = Modifier.weight(1f))
            Box(Modifier.heightIn(min = 48.dp).clip(CircleShape).clickable(enabled = !s.loading, role = Role.Button) { act.store.load() }.padding(horizontal = 8.dp), Alignment.Center) { Words(if (s.loading) "Checking" else "Check now", 14, p.accent, true) }
        }
    }
}

@Composable private fun AppPage(a: StoreApp, s: StoreState, act: Actions, back: () -> Unit, search: () -> Unit) {
    val base = LocalPalette.current; val have = s.installed[a.id]; val w = s.work[a.id]; val self = a.id == BuildConfig.APPLICATION_ID
    val fill by filled(if (w is Work.Downloading) percent(w) / 100f else 0f)
    val color = remember(a.color) { Color(android.graphics.Color.parseColor(a.color)) }
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        CompositionLocalProvider(LocalPalette provides headerPalette(color)) {
            val p = LocalPalette.current
            Column(Modifier.background(color).statusBarsPadding().padding(bottom = 12.dp)) {
                Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp), Arrangement.SpaceBetween) { IconTap(Icons.Back, "Back", back); IconTap(Icons.Search, "Search", search) }
                Row(Modifier.padding(horizontal = 24.dp, vertical = 8.dp), Arrangement.spacedBy(20.dp), Alignment.CenterVertically) {
                    Box(Modifier.size(84.dp).drawBehind {
                        if (w is Work.Downloading) ring(p, size.width, -90f, 360f * fill)
                    }, Alignment.Center) { AppIcon(a, if (w is Work.Downloading) 50.dp else 84.dp) }
                    Column {
                        Words(a.name, 25, bold = true); if (a.tagline.isNotEmpty()) Words(a.tagline, 14, p.accent, true)
                        Words(when (w) {
                            is Work.Downloading -> "${percent(w)}% of ${sizeText(w.total)}"; Work.Waiting -> "Waiting"; Work.Installing -> "Installing"
                            null -> have?.let { "${it.versionName} installed" } ?: "Not installed"
                        }, 13, p.muted)
                    }
                }
                Row(Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                    listOf(a.latest.versionName to if (statusOf(a, have, sdk) == Status.UpdateReady) "New version" else "Version", sizeText(a.latest.size) to "Size", "${androidName(a.latest.minSdk)}+" to "Android").forEachIndexed { i, (top, sub) ->
                        if (i > 0) Box(Modifier.size(1.dp, 30.dp).background(p.line))
                        Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) { Words(top, 16, bold = true, lines = 1); Words(sub, 12, p.muted) }
                    }
                }
                Row(Modifier.fillMaxWidth().padding(horizontal = 24.dp), Arrangement.spacedBy(12.dp)) {
                    if (w != null) Pill("Cancel", Modifier.weight(1f), Kind.Outline) { act.store.cancel(a.id) }
                    else if (have != null && !self) Pill("Uninstall", Modifier.weight(1f), Kind.Outline) { act.uninstall(a.id) }
                    if (w == null) MainButton(a, s, act, Modifier.weight(1f))
                }
            }
        }
        Column(Modifier.padding(vertical = 14.dp), Arrangement.spacedBy(12.dp)) {
            if (a.screenshots.isNotEmpty()) LazyRow(contentPadding = PaddingValues(horizontal = 24.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                items(a.screenshots) { Picture(it, Modifier.size(128.dp, 284.dp).clip(RoundedCornerShape(12.dp)), "Screenshot of ${a.name}") }
            }
            var older by rememberSaveable(a.id) { mutableStateOf(false) }
            Card {
                Heading("What's new", onClick = if (a.releases.size > 1) ({ older = !older }) else null)
                (if (older) a.releases else a.releases.take(1)).forEach { r ->
                    Words("Version ${r.versionName}, ${day(r.date)}", 13, base.muted, modifier = Modifier.padding(horizontal = 14.dp).padding(top = 4.dp))
                    Words(r.notes.ifEmpty { "No notes." }, 15, modifier = Modifier.padding(horizontal = 14.dp).padding(top = 2.dp, bottom = 6.dp))
                }
            }
            Card {
                Heading("About this app")
                if (a.description.isNotEmpty()) Words(a.description, 15, modifier = Modifier.padding(horizontal = 14.dp))
                Row(Modifier.padding(horizontal = 14.dp).padding(top = 10.dp), Arrangement.spacedBy(8.dp)) {
                    Box(Modifier.border(1.dp, base.line, CircleShape).padding(horizontal = 14.dp, vertical = 5.dp)) { Words(if (a.category == "Games") "Game" else "Tool", 12, base.muted, true) }
                }
            }
        }
    }
}

@Composable private fun Search(s: StoreState, act: Actions, close: () -> Unit) {
    val p = LocalPalette.current; var words by rememberSaveable { mutableStateOf("") }; val focus = remember { FocusRequester() }
    LaunchedEffect(Unit) { focus.requestFocus() }
    val found = search(s.apps.orEmpty(), words)
    Column(Modifier.fillMaxSize().imePadding()) {
        Box(Modifier.background(p.header).statusBarsPadding()) {
            Row(Modifier.padding(horizontal = 16.dp, vertical = 8.dp).fillMaxWidth().heightIn(min = 50.dp).clip(CircleShape).background(p.card), verticalAlignment = Alignment.CenterVertically) {
                IconTap(Icons.Back, "Back", close)
                BasicTextField(words, { words = it }, Modifier.weight(1f).focusRequester(focus), textStyle = TextStyle(p.text, 16.sp), singleLine = true, cursorBrush = SolidColor(p.accent),
                    decorationBox = { field -> Box { if (words.isEmpty()) Words("Search your apps", 16, p.muted); field() } })
                if (words.isNotEmpty()) IconTap(Icons.Close, "Clear") { words = "" }
            }
        }
        Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).padding(vertical = 14.dp)) {
            if (found.isEmpty()) Words("No app matches \"${words.trim()}\".", 15, p.muted, modifier = Modifier.padding(horizontal = 24.dp, vertical = 10.dp))
            else Card { found.forEach { AppRow(it, it.tagline.ifEmpty { line(it, s) }, s, act) } }
        }
    }
}

@Composable private fun Offline(trying: Boolean, again: () -> Unit) = Column(Modifier.fillMaxSize().statusBarsPadding().verticalScroll(rememberScrollState()).padding(24.dp), Arrangement.spacedBy(12.dp, Alignment.CenterVertically), Alignment.CenterHorizontally) {
    Image(painterResource(R.drawable.tower), null, Modifier.size(240.dp, 260.dp))
    Words("Can't reach the store", 22, bold = true, align = TextAlign.Center)
    Words("Check your connection, then try again.", 15, LocalPalette.current.muted, align = TextAlign.Center)
    Pill(if (trying) "Trying" else "Try again", Modifier.width(200.dp).padding(top = 8.dp), onClick = { if (!trying) again() })
}

@Composable private fun Skeleton() {
    val p = LocalPalette.current
    @Composable fun block(m: Modifier) = Spacer(m.clip(RoundedCornerShape(16.dp)).background(p.line))
    Column(Modifier.fillMaxSize().statusBarsPadding().padding(16.dp), Arrangement.spacedBy(16.dp)) {
        block(Modifier.fillMaxWidth().height(50.dp)); block(Modifier.fillMaxWidth().height(190.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(14.dp)) { repeat(3) { block(Modifier.weight(1f).aspectRatio(1f)) } }
        repeat(2) { block(Modifier.fillMaxWidth().height(64.dp)) }
    }
}

@Composable private fun Settings(store: Store, s: StoreState, me: AccountState, account: () -> Unit) {
    val p = LocalPalette.current; val prefs = store.prefs; val context = androidx.compose.ui.platform.LocalContext.current
    @Composable fun choice(title: String, sub: String, start: Boolean, save: (Boolean) -> Unit) {
        var on by remember { mutableStateOf(start) }
        Row(Modifier.fillMaxWidth().toggleable(on, role = Role.Switch) { on = it; save(it); CheckJob.schedule(context, prefs) }.padding(horizontal = 14.dp, vertical = 10.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) { Words(title, 16, bold = true); Words(sub, 13, p.muted) }
            Switch(on, null, colors = SwitchDefaults.colors(checkedThumbColor = p.onAccent, checkedTrackColor = p.accent, uncheckedThumbColor = p.muted, uncheckedTrackColor = p.line, uncheckedBorderColor = p.muted))
        }
    }
    @Composable fun fact(title: String, sub: String) = Column(Modifier.padding(horizontal = 14.dp, vertical = 8.dp)) { Words(title, 16, bold = true); Words(sub, 13, p.muted) }
    Column(Modifier.fillMaxSize().statusBarsPadding().verticalScroll(rememberScrollState()).padding(vertical = 16.dp), Arrangement.spacedBy(12.dp)) {
        Words("Settings", 28, bold = true, modifier = Modifier.padding(horizontal = 24.dp))
        AccountCard(me, account)
        Card {
            Heading("Updates")
            choice("Check every day", "Looks for new versions", prefs.checkDaily) { prefs.checkDaily = it }
            choice("Notify me", "When an update is ready", prefs.notify) { prefs.notify = it }
            choice("Wi-Fi only", "Don't download on mobile data", prefs.wifiOnly) { prefs.wifiOnly = it }
        }
        Card {
            Heading("Store")
            fact("Server", java.net.URI(BuildConfig.SERVER).host ?: BuildConfig.SERVER)
            fact("Connection", if (s.offline) "Can't reach it" else checked(s.checkedAt))
            fact("My Apps version", BuildConfig.VERSION_NAME)
        }
    }
}
