package com.arafeh.myapps

import android.app.Activity
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Looper
import android.os.SystemClock
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import androidx.compose.ui.node.RootForTest
import androidx.compose.ui.semantics.SemanticsNode
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.semantics.getAllSemanticsNodes
import com.arafeh.myapps.ai.AiPc
import com.sun.net.httpserver.HttpServer
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.android.controller.ActivityController
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File
import java.net.InetSocketAddress
import java.time.Duration
import java.time.Instant
import java.util.Base64
import java.util.concurrent.Executors

@RunWith(RobolectricTestRunner::class) @GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [36], application = StoreApplication::class, qualifiers = "w412dp-h892dp-xhdpi")
class ScreensTest {
    private val app get() = RuntimeEnvironment.getApplication() as StoreApplication; private val accounts get() = app.accounts
    private fun key(n: Int) = Base64.getEncoder().encodeToString(ByteArray(384) { if (it == 0) -1 else (n * 2 + 1).toByte() })
    private val desk = AiPc("a".repeat(32), key(1)); private val laptop = AiPc("b".repeat(32), key(2)); private val unknown = AiPc("c".repeat(32), key(3))
    @Volatile private var email = "sam@example.com"; @Volatile private var out = false
    private val hangUp = java.util.concurrent.CountDownLatch(1)
    /** While it is there, what the server says about the PC waits for it. */
    @Volatile private var slow: java.util.concurrent.CountDownLatch? = null
    private fun token(sub: String) = "h." + Base64.getUrlEncoder().withoutPadding().encodeToString("""{"sub":"$sub","email":"sam@example.com"}""".toByteArray()) + ".s"
    @Volatile private var picked: AiPc? = null; @Volatile private var on = listOf<AiPc>(); @Volatile private var down = false; private val asked = java.util.Collections.synchronizedList(ArrayList<String>())
    private lateinit var server: HttpServer; private val open = ArrayList<ActivityController<*>>()

    @Before fun start() {
        shadowOf(app).grantPermissions("android.permission.HIDE_OVERLAY_WINDOWS") // a phone gives it with the installation
        server = HttpServer.create(InetSocketAddress("127.0.0.1", 18471), 0); server.executor = Executors.newCachedThreadPool()
        server.createContext("/") { x ->
            asked += "${x.requestMethod} ${x.requestURI.path}"
            if (x.requestURI.path == "/v1/listen") { x.sendResponseHeaders(200, 0); x.responseBody.write("event: ready\ndata: {}\n\n".toByteArray()); x.responseBody.flush(); hangUp.await(30, java.util.concurrent.TimeUnit.SECONDS); x.close(); return@createContext }
            fun pc(p: AiPc) = """{"id":"${p.id}","key":"${p.key}"}"""
            fun device(id: String, on: String, name: String, os: String, here: Boolean) = """{"id":"$id","platform":"$on","name":"$name","os":"$os","seen":"${Instant.now()}","thisOne":$here}"""
            val said = when (x.requestURI.path) {
                "/v1/sign-in" -> """{"key":"k","name":"Sam Lee","email":"$email"}"""
                "/v1/account" -> """{"name":"Sam Lee","email":"$email","devices":[${device("d".repeat(32), "android", "Pixel 9", "Android 16", true)},${device(desk.id, "windows", "Desktop PC", "Windows 11", false)},${device(laptop.id, "windows", "Laptop", "Windows 11", false)}],"apps":[{"package":"com.arafeh.clipvault","used":2100000,"limit":52428800}]}"""
                "/v1/ai" -> """{"answering":${picked?.let { "\"${it.id}\"" }},"pcs":[${on.joinToString(transform = ::pc)}]}"""
                else -> "{}"
            }.toByteArray()
            if (x.requestURI.path == "/v1/ai") slow?.await(20, java.util.concurrent.TimeUnit.SECONDS)
            if (down) x.close() else if (out) { val no = """{"error":"Signed out","code":"signed-out"}""".toByteArray(); x.sendResponseHeaders(401, no.size.toLong()); x.responseBody.use { it.write(no) } } else { x.sendResponseHeaders(200, said.size.toLong()); x.responseBody.use { it.write(said) } }
        }
        server.start(); signIn("1")
    }
    private fun signIn(sub: String) { var done = false; CoroutineScope(Dispatchers.Main).launch { accounts.signIn("n", token(sub)); done = true }; until("signed in") { done && accounts.state.value.account != null } }
    private fun signedOutByTheServer() { out = true; accounts.load(); until("signed out") { !accounts.state.value.signedIn }; out = false }
    private fun readAgain() { var done = false; CoroutineScope(Dispatchers.Main).launch { accounts.refresh(); done = true }; until("read") { done } }
    @After fun stop() { slow?.countDown(); hangUp.countDown(); open.forEach { if (!it.get()!!.isDestroyed) it.pause().stop().destroy() }; repeat(20) { idle() }; server.stop(0) } // what Compose still has to do must be done, or it waits for it in the next test

    private fun idle() = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(20))
    private fun until(what: String, ok: () -> Boolean) { val end = System.currentTimeMillis() + 15_000; while (true) { idle(); if (ok()) return; if (System.currentTimeMillis() > end) throw AssertionError("$what: ${asked.takeLast(6)} ${open.lastOrNull()?.let { words(it.get()!!) }}"); Thread.sleep(10) } }
    private fun View.all(): Sequence<View> = sequence { yield(this@all); if (this@all is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).all()) }
    private fun nodes(a: Activity): List<SemanticsNode> = a.window.decorView.all().filterIsInstance<RootForTest>().flatMap { it.semanticsOwner.getAllSemanticsNodes(mergingEnabled = false, skipDeactivatedNodes = true) }.toList()
    private fun textOf(n: SemanticsNode) = n.config.getOrElseNullable(SemanticsProperties.Text) { null }?.joinToString("") { it.text }
    private fun words(a: Activity) = nodes(a).mapNotNull(::textOf)
    private fun tap(a: Activity, text: String, flags: Int = 0) {
        idle(); a.window.decorView.let { it.draw(Canvas(Bitmap.createBitmap(it.width, it.height, Bitmap.Config.ARGB_8888))) } // where things are is only known once they are drawn
        val at = nodes(a).first { textOf(it) == text }.boundsInWindow.center; val t = SystemClock.uptimeMillis()
        for (what in listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_UP)) { val one = MotionEvent.PointerProperties().apply { id = 0; toolType = MotionEvent.TOOL_TYPE_FINGER }; val c = MotionEvent.PointerCoords().apply { x = at.x; y = at.y; pressure = 1f; size = 1f }
            val e = MotionEvent.obtain(t, SystemClock.uptimeMillis(), what, 1, arrayOf(one), arrayOf(c), 0, 0, 1f, 1f, 0, 0, android.view.InputDevice.SOURCE_TOUCHSCREEN, flags); a.dispatchTouchEvent(e); idle() }
    }
    private fun picture(a: Activity, name: String) { val v = a.window.decorView; val b = Bitmap.createBitmap(v.width, v.height, Bitmap.Config.ARGB_8888); v.draw(Canvas(b)); File("build/pictures").mkdirs(); File("build/pictures/$name.png").outputStream().use { b.compress(Bitmap.CompressFormat.PNG, 100, it) } }
    private fun ask(): ActivityController<NewPcActivity> = Robolectric.buildActivity(NewPcActivity::class.java, Intent("com.arafeh.myapps.AI_ALLOW")).also { open += it; it.setup() }
    private fun question(): NewPcActivity { val a = ask().get()!!; until("the question") { a.isFinishing || laptop.code.take(4) in words(a) || unknown.code.take(4) in words(a) }; return a }
    private fun rest() = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofSeconds(1))
    private fun known(vararg pcs: AiPc) = assertEquals(pcs.toSet(), accounts.ai.pcs.all.toSet())
    private fun newLaptop() { accounts.ai.pcs.accept(desk); picked = laptop; on = listOf(desk, laptop) }

    @Test fun asksAndAllowsWhatItShows() {
        newLaptop(); val a = question(); assertTrue("${words(a)}", words(a).containsAll(listOf("Answer from a new PC?", "Laptop", "Its code", "Allow", "Don't allow") + laptop.code.split(' '))); picture(a, "8-light"); known(desk)
        tap(a, "Allow"); assertFalse("a tap right after it opened", a.isFinishing); known(desk); rest()
        picked = desk; on = listOf(desk, unknown); tap(a, "Allow"); assertTrue(a.isFinishing); known(desk, laptop) // the one on the screen, though another answers now
    }
    @Test @Config(qualifiers = "+night") fun inTheDark() { newLaptop(); picture(question(), "8-dark") }
    @Test @Config(fontScale = 1.6f, qualifiers = "w360dp-h640dp-xhdpi") fun withBigLetters() { newLaptop(); val a = question(); picture(a, "8-big-letters") }

    /** What an app of this phone reads on its line, through the door that it really uses. */
    @Test fun appsHearItWhenAPcIsAllowed() {
        @Suppress("DEPRECATION") run { shadowOf(app.packageManager).getInternalMutablePackageInfo(app.packageName).signatures = arrayOf(android.content.pm.Signature("5a")) } // an app here has none
        fun listen(what: String): () -> String {
            val door = org.robolectric.Robolectric.buildContentProvider(CloudProvider::class.java).create("com.arafeh.myapps.cloud").get(); org.robolectric.shadow.api.Shadow.extract<org.robolectric.shadows.ShadowContentProvider>(door).setCallingPackage(app.packageName)
            @Suppress("DEPRECATION") val from = android.os.ParcelFileDescriptor.AutoCloseInputStream(door.call("ask", what, null)!!.getParcelable<android.os.ParcelFileDescriptor>("body")!!); val all = StringBuilder(); val b = ByteArray(1024)
            return { while (true) { val n = from.read(b); if (n <= 0) break; all.append(String(b, 0, n)) }; all.toString() }
        }
        val ready = "event: ready\ndata: {}\n\n"; val a = listen("GET /v1/listen?ai=1"); val b = listen("GET /v1/listen?ai=1"); val plain = listen("GET /v1/listen"); until("they listen") { listOf(a, b, plain).all { it() == ready } }
        newLaptop(); question().let { rest(); tap(it, "Don't allow") }; val q = question(); rest(); Thread.sleep(200); assertEquals(ready, a())
        tap(q, "Allow"); until("both hear it") { listOf(a, b).all { it() == "${ready}event: ai\ndata: {}\n\n" } }; assertEquals("one that never asked for it", ready, plain())
    }
    @Test fun openingOrLeavingChangesNothing() {
        newLaptop(); val c = ask(); val a = c.get()!!; until("asked") { "Laptop" in words(a) }; c.newIntent(Intent("com.arafeh.myapps.AI_ALLOW").putExtra("id", unknown.id).putExtra("allow", true)); rest(); assertTrue("Laptop" in words(a)); known(desk)
        c.pause().stop(); assertTrue("leaving is a no", a.isFinishing); known(desk); val b = question(); rest(); tap(b, "Don't allow"); assertTrue("Don't allow closes it", b.isFinishing); known(desk); val again = question(); assertTrue("Laptop" in words(again)) // and it asks again
    }
    @Test fun nothingToAsk() {
        picked = laptop; on = listOf(laptop); assertTrue("the first PC needs no question", question().isFinishing); known(); newLaptop(); accounts.ai.pcs.accept(laptop); assertTrue(question().isFinishing); known(desk, laptop)
        accounts.ended(app.packageName, "k"); val a = ask().get()!!; assertTrue("nobody signed in", a.isFinishing)
    }
    @Test fun turningThePhoneKeepsTheQuestion() {
        newLaptop(); val c = ask(); until("asked") { "Laptop" in words(c.get()!!) }; picked = unknown; on = listOf(unknown); c.recreate(); idle(); assertTrue("${words(c.get()!!)}", words(c.get()!!).containsAll(listOf("Laptop", laptop.code.take(4)))); rest(); tap(c.get()!!, "Allow"); known(desk, laptop)
    }
    @Test fun aNameThatIsNotKnown() { newLaptop(); picked = unknown; on = listOf(unknown); val a = question(); picture(a, "8-no-name"); assertFalse(words(a).any { it in listOf("Laptop", "Desktop PC", "Your PC") }) }
    @Test fun drawnOver() {
        newLaptop(); val a = question(); rest(); for (f in listOf(MotionEvent.FLAG_WINDOW_IS_OBSCURED, MotionEvent.FLAG_WINDOW_IS_PARTIALLY_OBSCURED)) { tap(a, "Allow", f); assertFalse(a.isFinishing); known(desk) }
        assertTrue(words(a).any { "drawn over" in it }); picture(a, "8-drawn-over"); tap(a, "Allow"); known(desk, laptop)
    }
    @Test fun thePcIsOffOrNobodyIsReached() {
        accounts.ai.pcs.accept(desk); picked = laptop; on = listOf(desk)
        val hold = java.util.concurrent.CountDownLatch(1); slow = hold; val a = ask().get()!!; until("it asked") { "GET /v1/ai" in asked }; rest(); picture(a, "8-waiting")
        words(a).let { assertTrue("while it waits: $it", "Its code" in it && "Allow" in it && "Try again" !in it && it.none { w -> "off" in w || "Can't reach" in w }) }; tap(a, "Allow"); assertFalse("nothing to allow yet", a.isFinishing); known(desk)
        slow = null; hold.countDown(); until("off") { words(a).any { "PC is off" in it } }; picture(a, "8-off"); assertFalse("Allow" in words(a)); down = true; tap(a, "Try again"); until("no connection") { words(a).any { "Can't reach" in it } }
        down = false; on = listOf(laptop); tap(a, "Try again"); until("asked") { "Laptop" in words(a) }; known(desk)
    }

    // ---------------- which PCs this phone knows: nothing that the server says may change that

    @Test fun anotherEmailFromTheServerIsNoNewAccount() {
        assertTrue(accounts.ai.pcs.use(desk)); email = "else@example.com"; readAgain(); assertEquals("else@example.com", accounts.state.value.email)
        known(desk); assertFalse("the server's own PC", accounts.ai.pcs.use(laptop)); email = "sam@example.com"; readAgain(); known(desk)
        // also when it signs everybody out first, and then says another email while they sign in
        signedOutByTheServer(); email = "else@example.com"; signIn("1"); known(desk); assertFalse(accounts.ai.pcs.knows(laptop)); assertTrue("a real change of the email asks nothing", accounts.ai.pcs.use(desk))
    }
    @Test fun anotherAccountAsksAboutItsFirstPc() {
        assertTrue("the first PC of this phone", accounts.ai.pcs.use(desk)); signedOutByTheServer(); signIn("2"); known(); assertFalse(accounts.ai.pcs.knows(desk)); assertFalse(accounts.ai.pcs.use(laptop)); known()
        picked = laptop; on = listOf(laptop); val a = question(); assertFalse("it asks", a.isFinishing); rest(); tap(a, "Allow"); known(laptop); signedOutByTheServer(); signIn("1"); known(desk)
    }
    @Test fun whoSignedInBeforeThisVersion() { // nobody wrote down who that was
        app.getSharedPreferences("account", 0).edit().remove("who").commit(); assertTrue(accounts.ai.pcs.use(desk)); email = "else@example.com"; readAgain(); known(desk); assertFalse(accounts.ai.pcs.use(laptop))
        signedOutByTheServer(); signIn("1"); known(); assertFalse("asks once more", accounts.ai.pcs.use(desk)); accounts.ai.pcs.accept(desk); assertTrue(accounts.ai.pcs.use(desk))
    }
    @Test fun aSignInWithoutAPersonIsRefused() { signedOutByTheServer(); asked.clear(); var no: java.io.IOException? = null; CoroutineScope(Dispatchers.Main).launch { try { accounts.signIn("n", "h.e30.s") } catch (e: java.io.IOException) { no = e } }; until("refused") { no != null }; assertFalse(accounts.state.value.signedIn); assertTrue("POST /v1/sign-in" !in asked) }

    @Test @Config(qualifiers = "w412dp-h1100dp-xhdpi") fun theAccountPage() {
        fun page(name: String): List<String> { val c = Robolectric.buildActivity(MainActivity::class.java, Intent().putExtra(MainActivity.ACCOUNT, true)); open += c; asked.clear(); c.setup(); val a = c.get()!!; until("the page") { "Delete account" in words(a) }; until("it looked") { "GET /v1/ai" in asked }; repeat(20) { idle(); Thread.sleep(10) }; picture(a, name); return words(a) }
        assertFalse("AI for apps" in page("9-none")); picked = desk; on = listOf(desk); page("9-on").let { assertTrue("$it", "AI for apps" in it && "On, answers your apps\nCode ${desk.code}" in it) }
        on = listOf(); assertTrue("Off now" in page("9-off-no-code")); accounts.ai.pcs.accept(desk); assertTrue("Off now\nCode ${desk.code}" in page("9-off"))
    }
}
