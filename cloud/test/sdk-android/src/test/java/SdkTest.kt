import android.content.Context
import android.os.Looper
import com.arafeh.myapps.sdk.Cloud
import com.arafeh.myapps.sdk.CloudChange
import com.arafeh.myapps.sdk.CloudListener
import com.arafeh.myapps.sdk.CloudStatus
import org.json.JSONObject
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import java.io.ByteArrayInputStream
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

private val server = System.getenv("SDK_SERVER")!!
private val control = System.getenv("SDK_CONTROL")!!
private fun tell(path: String) = URL(control + path).readText()
private const val MB = 1024 * 1024

/** In the place of My Apps on the phone. [most] is what it passes on at once; My Apps up to 1.2 took 8 MB and didn't say so. */
private class Phone(val who: String, val machine: String, @Volatile var most: Int = 25 * MB) : Cloud.Door {
    @Volatile var key: String? = null; @Volatile var asked = 0; @Volatile var biggest = 0
    fun allow() { key = JSONObject(tell("/key?who=$who&machine=$machine")).getString("key") }
    override fun ask(what: String, body: String?): Cloud.Answer {
        asked++; require(Regex("""GET /v1/listen|POST /v1/sync|POST /v1/sign-out|GET /v1/sync\?after=\d{1,18}(&epoch=[0-9a-f]{1,64})?""").matches(what)) { "Not allowed: $what" } // as CloudProvider.kt does
        val k = key ?: return Cloud.Answer(401, 0, ByteArrayInputStream("""{"error":"Sign in first","code":"signed-out"}""".toByteArray()), most)
        val (method, path) = what.split(' '); val bytes = body?.toByteArray(); biggest = maxOf(biggest, bytes?.size ?: 0)
        require((bytes?.size ?: 0) <= if (most == 0) 8 * MB else most) { "Too much at once" }
        return try {
            val c = URL(server + path).openConnection() as HttpURLConnection
            c.requestMethod = method; c.connectTimeout = 10_000; c.readTimeout = if (path == "/v1/listen") 70_000 else 30_000; c.setRequestProperty("authorization", "Bearer $k")
            if (bytes != null) { c.doOutput = true; c.setRequestProperty("content-type", "application/json"); c.setFixedLengthStreamingMode(bytes.size); c.outputStream.use { it.write(bytes) } }
            val status = c.responseCode; Cloud.Answer(status, c.date, if (status < 400) c.inputStream else c.errorStream, most)
        } catch (_: IOException) { Cloud.Answer(0, 0, ByteArrayInputStream(ByteArray(0))) }
    }
}
private class App(who: String, machine: String, most: Int = 25 * MB, database: String? = null) : CloudListener {
    val has = HashMap<String, Pair<String, Long>>(); val phone = Phone(who, machine, most); val log = java.util.Collections.synchronizedList(ArrayList<Throwable>()); var sentAll = 0; var limitThen = 0; var out = 0
    val cloud: Cloud = Cloud(RuntimeEnvironment.getApplication() as Context, this, database, phone) { log.add(it) }
    override fun changed(changes: List<CloudChange>) { changes.forEach { if (it.text == null) has.remove(it.id) else has[it.id] = it.text!! to it.at } }
    override fun sendEverything() { sentAll++; limitThen = cloud.itemLimit; cloud.save(has.filter { it.value.first.toByteArray().size <= limitThen }.map { CloudChange(it.key, it.value.first, it.value.second) }) }
    override fun signedOut() { out++ }
    fun put(id: String, text: String) { has[id] = text to System.currentTimeMillis(); cloud.save(id, text) }
    fun drop(id: String) { has.remove(id); cloud.delete(id) }
    operator fun get(id: String) = has[id]?.first
    fun signIn() { phone.allow(); cloud.signedIn(null) }
    val quiet get() = cloud.status == CloudStatus.UpToDate && cloud.notSent == 0
}

@RunWith(RobolectricTestRunner::class) @Config(sdk = [34])
class SdkTest {
    private val apps = ArrayList<App>()
    private fun app(who: String, machine: String, most: Int = 25 * MB) = App(who, machine, most).also { apps.add(it); it.cloud.start(); it.cloud.live = true }
    private fun until(what: String, seconds: Int = 40, ok: () -> Boolean) {
        val end = System.currentTimeMillis() + seconds * 1000
        while (true) { shadowOf(Looper.getMainLooper()).idle(); if (ok()) return; assertTrue("$what; ${apps.map { "${it.cloud.status} ${it.cloud.notSent} ${it.log.lastOrNull()}" }}", System.currentTimeMillis() < end); Thread.sleep(20) }
    }
    @After fun end() { apps.forEach { it.cloud.close() }; tell("/new"); assertEquals("none", tell("/errors")) }

    @Test fun withoutAnAccountMyAppsIsNeverAsked() {
        val a = app("nora", "p1"); a.put("x", "y"); Thread.sleep(1500); shadowOf(Looper.getMainLooper()).idle()
        assertEquals(listOf<Any>(0, 0, CloudStatus.SignedOut, 0, false), listOf(a.phone.asked, a.cloud.notSent, a.cloud.status, a.log.size, a.cloud.hasMyApps)); assertEquals(Cloud.MAX_ITEM, a.cloud.itemLimit)
    }

    @Test fun bigItemsAndNearlyEverythingElse() {
        val a = app("rosa", "p1"); val b = app("rosa", "p2"); a.put("before", "1"); a.signIn(); b.signIn(); until("both in") { a.quiet && b["before"] == "1" }
        assertEquals(listOf(4 * MB, 4 * MB, 1), listOf(a.limitThen, a.cloud.itemLimit, a.sentAll))
        val most = a.cloud.itemLimit; val kinds = listOf("a".repeat(most), "</a \"\\\">".repeat(most / 8), "\u0001".repeat(most), "\u0645\ud83d\ude00".repeat(most / 6))
        kinds.forEachIndexed { i, t -> a.put("big$i", t) }; until("4 MB, whatever is in it", 120) { kinds.indices.all { b["big$it"] == kinds[it] } && a.quiet }
        assertTrue("${a.phone.biggest}", a.phone.biggest in 24 * MB..25 * MB); a.phone.biggest = 0
        try { a.cloud.save("over", "a".repeat(most + 1)); throw AssertionError("too big was taken") } catch (_: IllegalArgumentException) { }
        a.has.keys.toList().forEach(a::drop); until("gone") { b.has.isEmpty() && a.quiet }
        repeat(900) { a.put("n$it", "\u0001".repeat(9000)) }; until("many", 120) { b.has.size == 900 && a.quiet }; assertTrue("a batch had ${a.phone.biggest}", a.phone.biggest < 8 * MB)
        a.put("half", "a\ud83d"); until("half a sign") { b["half"]?.startsWith("a") == true }
        b.drop("n1"); until("back") { a["n1"] == null }
    }

    @Test fun anOlderMyAppsTakesTheSmallOnes() {
        val a = app("omar", "p1", most = 0); val b = app("omar", "p2"); a.signIn(); b.signIn(); until("in") { a.quiet && b.quiet }
        a.cloud.live = false; a.cloud.live = true; Thread.sleep(500); until("an empty account can be asked twice") { a.quiet && a.sentAll == 1 && a.log.isEmpty() }
        assertEquals(listOf(Cloud.MAX_ITEM, 4 * MB), listOf(a.cloud.itemLimit, b.cloud.itemLimit))
        a.put("x", "\u0001".repeat(Cloud.MAX_ITEM)); until("512 KB") { b["x"]?.length == Cloud.MAX_ITEM }
        b.put("y", "y".repeat(4 * MB)); until("bigger ones still arrive") { a["y"]?.length == 4 * MB }
        a.phone.most = 25 * MB; a.put("z", "z"); until("My Apps was updated") { a.cloud.itemLimit == 4 * MB }
    }

    // ---------------- an account that has nothing for this app yet: the server's epoch is null, which is not the word "null"

    private fun file(epoch: String? = null): String? = (RuntimeEnvironment.getApplication() as Context).openOrCreateDatabase("empty.db", Context.MODE_PRIVATE, null).use { db ->
        if (epoch != null) for ((k, v) in listOf("signedIn" to "1", "epoch" to epoch, "fresh" to "0", "last" to "0")) db.execSQL("INSERT OR REPLACE INTO state VALUES ('$k', '$v')")
        db.rawQuery("SELECT v FROM state WHERE k = 'epoch'", null).use { if (it.moveToFirst()) it.getString(0) else null }
    }
    private fun kept(who: String) = App(who, "p1", database = "empty.db").also { apps.add(it) }
    @Test fun anEmptyAccountKeepsNoEpoch() {
        val a = kept("quin"); a.cloud.start(); a.signIn(); until("in") { a.quiet && !a.cloud.firstTime }; assertEquals(null, file()); a.cloud.close()
    }
    @Test fun anEmptyAccountAfterSending() { // no server does this now
        val a = object : CloudListener { override fun changed(changes: List<CloudChange>) = Unit; override fun sendEverything() = Unit }
        val c = Cloud(RuntimeEnvironment.getApplication() as Context, a, "empty.db", object : Cloud.Door { override fun ask(what: String, body: String?) = if ("after=0" !in what) Cloud.Answer(200, 0, ByteArrayInputStream("""{"epoch":null,"last":0,"results":[]}""".toByteArray())) else throw IOException("nothing more") })
        c.signedIn(null); c.save("a", "b"); c.start(); until("sent") { c.notSent == 0 }; c.close(); assertEquals(null, file())
    }
    /** An older SDK kept the word, and My Apps lets no app ask with it: such an app never got anything until it had something to send. */
    @Test fun theWordThatAnOlderSdkKept() {
        kept("ruth").cloud.close(); file("null"); val a = kept("ruth"); a.phone.allow(); a.cloud.start(); until("in", 15) { a.quiet }; assertEquals(0, a.sentAll); assertTrue("${a.log}", a.log.isEmpty()); assertEquals(null, file())
        val b = app("ruth", "p2"); b.signIn(); until("b") { b.quiet }; b.put("x", "1"); a.cloud.live = true; until("it arrives") { a["x"] == "1" }; until("a real one is kept") { file().orEmpty().length == 16 }
    }

    @Test fun aServerThatIsFull() {
        val a = app("tess", "p1"); val b = app("tess", "p2"); a.signIn(); b.signIn(); until("in") { a.quiet && b.quiet }
        tell("/trouble"); val item = buildString { var i = 0; while (length < 4_000_000) append(i++).append(' ') }; a.put("full", item); a.put("small", "s")
        until("4 MB arrives whole: refused, cut off half-way, saved without hearing it", 120) { b["full"] == item && b["small"] == "s" && a.quiet && b.quiet }
        assertEquals("0", tell("/trouble-left")); assertTrue(a["full"] == item && b.has.size == 2); tell("/calm")
    }

    @Test fun anOlderServer() {
        val a = app("pia", "p1"); val b = app("pia", "p2"); a.signIn(); b.signIn(); until("in") { a.quiet && b.quiet }
        tell("/old"); a.put("huge", "h".repeat(3 * MB)); a.put("tiny", "t"); until("what is too big waits, the rest goes on", 60) { b["tiny"] == "t" && a.cloud.notSent == 1 && a.cloud.itemLimit == Cloud.MAX_ITEM }
        a.drop("huge"); repeat(8) { a.put("fill$it", "$it".repeat(400_000)) }; until("8 fit") { a.quiet && b["fill7"] != null }
        a.put("fill8", "8".repeat(400_000)); until("nothing more fits") { a.cloud.status == CloudStatus.Full && a.cloud.notSent == 1 }
        a.drop("fill0"); until("deleting makes room") { b["fill8"] != null && b["fill0"] == null && a.quiet }
        a.cloud.save(listOf(CloudChange("later", "l".repeat(400_000)))); tell("/new"); a.put("tiny", "u"); until("a new server", 60) { b["later"] != null && a.quiet && a.cloud.itemLimit == 4 * MB }
        tell("/sign-out-others?who=pia"); until("signed out from elsewhere") { a.out == 1 && b.out == 1 && a.cloud.status == CloudStatus.SignedOut }; assertTrue(a["tiny"] == "u")
    }
}
