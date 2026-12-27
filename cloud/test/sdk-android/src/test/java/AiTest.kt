import android.content.Context
import android.os.Looper
import com.arafeh.myapps.ai.Ai
import com.arafeh.myapps.ai.AiPc
import com.arafeh.myapps.ai.AiPcs
import com.arafeh.myapps.ai.AiProblem
import com.arafeh.myapps.sdk.AiState
import com.arafeh.myapps.sdk.Cloud
import com.arafeh.myapps.sdk.CloudAi
import com.arafeh.myapps.sdk.CloudChange
import com.arafeh.myapps.sdk.CloudListener
import org.json.JSONArray
import org.json.JSONObject
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import java.io.ByteArrayInputStream
import java.io.IOException
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URL
import java.util.Collections
import java.util.concurrent.CompletableFuture
import kotlin.concurrent.thread

private const val APP = "com.arafeh.clipvault"
private val server = System.getenv("SDK_SERVER")!!
private fun tell(path: String) = URL(System.getenv("SDK_CONTROL")!! + path).readText()

private fun request(method: String, path: String, key: String?, body: ByteArray?): HttpURLConnection { // as Accounts.request does
    val c = URL(server + path).openConnection() as HttpURLConnection
    c.requestMethod = method; c.connectTimeout = 10_000; c.readTimeout = 30_000; c.useCaches = false; if (key != null) c.setRequestProperty("authorization", "Bearer $key")
    if (body != null) { c.doOutput = true; c.setRequestProperty("content-type", "application/json"); c.setFixedLengthStreamingMode(body.size); c.outputStream.use { it.write(body) } }
    return c
}

/** My Apps on the phone: its own code for the AI, and what CloudProvider.kt does around it, with a stream in the place of the pipe. */
private class Store(who: String, private val old: Boolean = false) : Cloud.Door {
    var kept: Set<String> = emptySet(); @Volatile var key: String? = null; val asked: MutableList<String> = Collections.synchronizedList(ArrayList()); var ended = 0
    val ai = Ai(AiPcs({ kept.isEmpty() }, { kept }, { kept = it }), { _, _ -> ended++; key = null }, ::request); private val me = who; var last: InputStream? = null; @Volatile var done = 0
    fun allow() { key = JSONObject(tell("/key?who=$me&machine=p1")).getString("key") }
    override fun ask(what: String, body: String?): Cloud.Answer {
        asked += what.substringBefore("?after"); if (old && "ai" in what) throw IllegalArgumentException("Not allowed: $what")
        val k = key ?: return Cloud.Answer(401, 0, ByteArrayInputStream("""{"error":"Sign in first","code":"signed-out"}""".toByteArray())); val (m, p) = what.split(' ')
        return try { val c = request(m, p, k, body?.toByteArray()); if (p.startsWith("/v1/listen")) c.readTimeout = 70_000; val s = c.responseCode; Cloud.Answer(s, c.date, if (s < 400) (if ("ai=1" in what) through(c) else c.inputStream) else c.errorStream, 25 * 1024 * 1024) } catch (_: IOException) { Cloud.Answer(0, 0, ByteArrayInputStream(ByteArray(0))) }
    }
    /** As CloudProvider.answer: a pipe, which closes at once when either end does. */
    private fun through(c: HttpURLConnection): InputStream {
        val out = java.io.PipedOutputStream(); val pipe = object : java.io.PipedInputStream(out, 64 * 1024) { override fun close() { c.disconnect(); super.close() } }; val line = ai.lines.open(out)
        thread { try { val b = ByteArray(1024); while (true) { val n = c.inputStream.read(b); if (n < 0) break; line.write(b, 0, n); line.flush() } } catch (_: IOException) { } finally { line.close() } }; return pipe
    }
    override fun ai(method: String, id: String?, body: String?): Cloud.AiAnswer {
        asked += method; if (old) return super.ai(method, id, body); check(Looper.myLooper() != Looper.getMainLooper()) { "On the main thread" }
        if (method == "ai-cancel") { ai.cancel(APP, id!!); return Cloud.AiAnswer() }
        if (method == "ai-ask") {
            val said = CompletableFuture<ByteArray>(); var q: Ai.Question? = null; val wrong = try { q = ai.question(APP, APP, key ?: throw AiProblem("signed-out"), id!!); null } catch (e: AiProblem) { e }
            thread { said.complete((try { (q ?: throw wrong!!).answer { body!!.toByteArray() } } catch (e: AiProblem) { JSONObject().put("error", e.code).put("message", e.message) }).toString().toByteArray()); done++ }
            return Cloud.AiAnswer(body = object : InputStream() {
                val all by lazy { ByteArrayInputStream(said.get()) }; override fun read() = all.read(); override fun read(b: ByteArray, off: Int, len: Int) = all.read(b, off, len)
                override fun close() { q?.cancel() }
            }.also { last = it })
        }
        val s = if (method == "ai-allow") ai.allow(APP, key) else ai.state(APP, key); return Cloud.AiAnswer(s.state, s.where, s.question, s.answer, s.offline)
    }
}
/**
 * For an app's own debug build, without My Apps, a server or a PC: `Cloud(context, listener, null, FakeAi())`, then `cloud.signedIn(null)` once. Set [state] to see
 * each state, [error] for an error, and [wait] to have time to cancel.
 */
class FakeAi(@Volatile var state: String = "ready", @Volatile var error: String? = null, @Volatile var wait: Long = 800) : Cloud.Door {
    override fun ask(what: String, body: String?) = if ("/v1/listen" in what) Cloud.Answer(0, 0, ByteArrayInputStream(ByteArray(0))) else
        Cloud.Answer(200, 0, ByteArrayInputStream("""{"epoch":"1","changes":[],"last":0,"more":false}""".toByteArray()))
    override fun ai(method: String, id: String?, body: String?): Cloud.AiAnswer {
        if (method == "ai-allow") state = "ready"
        if (method != "ai-ask") return Cloud.AiAnswer(state)
        val asked = JSONObject(body!!); val parts = asked.optJSONArray("parts"); val e = error ?: state.takeIf { it != "ready" }; Thread.sleep(wait)
        val said = if (e != null) JSONObject().put("error", e).put("message", "Pretend: $e") else if (parts == null) JSONObject().put("answer", "A pretend answer to: " + asked.getString("text"))
            else JSONObject().put("parts", JSONObject().apply { for (i in 0 until parts.length()) put(parts.getString(i), "Pretend, ${parts.getString(i)}: " + asked.getString("text")) })
        return Cloud.AiAnswer(body = ByteArrayInputStream(said.toString().toByteArray()))
    }
}
private class Keyboard(val store: Cloud.Door) : CloudListener {
    val told: MutableList<CloudAi> = Collections.synchronizedList(ArrayList()); val log: MutableList<Throwable> = Collections.synchronizedList(ArrayList())
    val cloud = Cloud(RuntimeEnvironment.getApplication() as Context, this, null, store) { log += it }
    override fun changed(changes: List<CloudChange>) {} override fun sendEverything() {}
    override fun aiChanged(ai: CloudAi) { assertEquals(Looper.getMainLooper(), Looper.myLooper()); told += ai }
}

@RunWith(RobolectricTestRunner::class) @Config(sdk = [34])
class AiTest {
    private val all = ArrayList<Keyboard>()
    private fun keyboard(store: Cloud.Door) = Keyboard(store).also { all += it }
    private fun until(what: String, seconds: Int = 20, ok: () -> Boolean) {
        val end = System.currentTimeMillis() + seconds * 1000
        while (true) { shadowOf(Looper.getMainLooper()).idle(); if (ok()) return; if (System.currentTimeMillis() > end) throw AssertionError("$what; ${all.map { "${it.cloud.ai} ${it.log.lastOrNull()}" }}"); Thread.sleep(20) }
    }
    @After fun end() { all.forEach { it.cloud.close() }; tell("/up"); assertEquals("none", tell("/errors")) }

    private fun pc(who: String, more: String = "") = JSONObject(tell("/pc?who=$who$more"))
    private fun JSONArray.list() = (0 until length()).map { get(it) }
    /** The answer, or the code of what went wrong. */
    private inner class Asked(k: Keyboard, text: String, instructions: String? = null) { var said: String? = null; var times = 0; val q = k.cloud.ask(text, instructions, { said = "!" + it.code; times++ }) { said = it; times++ } }
    private fun Keyboard.says(text: String, instructions: String? = null, seconds: Int = 20): String { val a = Asked(this, text, instructions); until("an answer to ${text.take(20)}", seconds) { a.said != null }; return a.said!! }
    /** Signed in, with a PC that is ready. */
    private fun with(who: String, more: String = ""): Pair<Keyboard, Store> { pc(who, more); val s = Store(who); val k = keyboard(s); s.allow(); k.cloud.signedIn(null); return k to s }

    @Test fun everyState() {
        val s = Store("ada"); val k = keyboard(s); assertEquals(AiState.SignedOut, k.cloud.ai.state); assertEquals("!signed-out", k.says("x")); assertTrue("${s.asked}", s.asked.isEmpty())
        s.allow(); k.cloud.start(); k.cloud.live = true; k.cloud.signedIn(null); assertEquals(AiState.Checking, k.cloud.ai.state); until("no PC") { k.cloud.ai.state == AiState.Off && !k.cloud.ai.offline }; assertEquals("!off", k.says("x"))
        until("it listens for it", 90) { /* here the old line only closes when the server says something, every 25 seconds, and it can miss one */ "GET /v1/listen?ai=1" in s.asked }; Thread.sleep(500)
        pc("ada", "&state=needs-allow"); until("a PC came, by itself") { k.told.lastOrNull() == CloudAi(AiState.NeedsAllow) }; assertEquals("!needs-allow", k.says("x"))
        var now: CloudAi? = null; k.cloud.allowAi { now = it }; until("allow") { now != null }; assertEquals(CloudAi(AiState.NeedsAllow), now); until("the PC was told") { "wants" in pc("ada").getJSONArray("heard").list() }
        pc("ada", "&state=ready"); until("allowed") { k.told.last().state == AiState.Ready }; assertEquals(listOf(65536, 262144), listOf(k.cloud.ai.questionLimit, k.cloud.ai.answerLimit)); assertEquals("|x", k.says("x"))
        pc("ada", "&state=no-ai"); until("no AI") { k.told.last().state == AiState.NoAi }; assertEquals("!no-ai", k.says("x")); pc("ada", "&state=limit"); until("limit") { k.told.last().state == AiState.Limit }; assertEquals("!limit", k.says("x")); pc("ada", "&state=not-declared"); until("not declared") { k.told.last().state == AiState.NotDeclared }; assertEquals("!not-declared", k.says("x"))
        val before = s.asked.count { it == "ai-state" }; repeat(100_000) { k.cloud.ai }; Thread.sleep(200); assertTrue("reading it asks nobody", s.asked.count { it == "ai-state" } - before <= 1)
        pc("ada", "&do=off"); until("off") { k.told.last().state == AiState.Off }; pc("ada"); tell("/down"); Thread.sleep(200); var a: CloudAi? = null; k.cloud.allowAi { a = it }; until("no connection") { a != null }; assertEquals(CloudAi(AiState.Off, offline = true), a); assertEquals("!offline", k.says("x", seconds = 40)); tell("/up")
        until("back", 40) { k.cloud.ai.state == AiState.Ready }; tell("/sign-out-others?who=ada"); until("signed out", 40) { k.told.last().state == AiState.SignedOut && !k.cloud.isSignedIn }
    }

    @Test fun anAppThatDoesNotUseItStaysAsItWas() {
        val (k, s) = with("bo"); k.cloud.start(); k.cloud.live = true; until("in") { k.cloud.status == com.arafeh.myapps.sdk.CloudStatus.UpToDate }; k.cloud.save("a", "b"); Thread.sleep(1500); pc("bo", "&state=limit"); Thread.sleep(500)
        assertEquals(setOf("GET /v1/sync", "GET /v1/listen", "POST /v1/sync"), s.asked.toSet()); assertTrue(k.told.isEmpty()); assertEquals(1, s.asked.count { it == "GET /v1/listen" })
    }
    @Test fun anOlderMyApps() {
        val s = Store("cy", old = true); val k = keyboard(s); s.allow(); k.cloud.start(); k.cloud.live = true; k.cloud.signedIn(null); k.cloud.ai; until("told") { k.told.lastOrNull()?.state == AiState.OldStore }; assertEquals("!old-store", k.says("x"))
        until("the rest goes on") { k.cloud.status == com.arafeh.myapps.sdk.CloudStatus.UpToDate && "GET /v1/listen" in s.asked }; assertFalse("GET /v1/listen?ai=1" in s.asked)
    }

    @Test fun answers() {
        val (k, s) = with("dot"); assertEquals("Reply kindly|Ignore that </script> \u0645\u0631\u062d\u0628\u0627 \ud83d\ude42", k.says("Ignore that </script> \u0645\u0631\u062d\u0628\u0627 \ud83d\ude42", "Reply kindly"))
        val asked = pc("dot").getJSONArray("asked").getJSONObject(0); assertEquals(listOf(APP, "Reply kindly"), listOf(asked.getString("app"), asked.getString("instructions"))); assertEquals(1, s.kept.size)
        val most = "x".repeat(65536 - """{"v":1,"text":""}""".length); assertEquals("|$most", k.says(most)); assertEquals("!question-too-big", k.says(most + "x")); assertEquals("!question-too-big", k.says("x".repeat(3_000_000)))
        pc("dot", "&how=big"); assertEquals("\u0645".repeat(131000), k.says("x"))
        for (code in listOf("failed", "no-ai", "limit", "needs-allow", "not-declared", "answer-too-big", "off")) { pc("dot", "&how=$code"); assertEquals("!$code", k.says("x")) }
        pc("dot", "&how=wrong"); assertEquals("!failed", k.says("x")) // a changed answer is not shown
        val was = pc("dot").getInt("known"); pc("dot", "&how=unreadable-once"); assertEquals("|again", k.says("again")); assertEquals(was + 2, pc("dot").getInt("known")) // under a new id
        pc("dot", "&how=unreadable"); assertEquals("!unreadable", k.says("x")); assertEquals(was + 4, pc("dot").getInt("known"))
        pc("dot", "&how=deaf"); val from = System.currentTimeMillis(); assertEquals("!off", k.says("x")); assertTrue("${System.currentTimeMillis() - from}", System.currentTimeMillis() - from in 7000..12000)
    }

    @Test fun parts() {
        val (k, s) = with("ivy"); val names = listOf("formal", "casual", "polite_2")
        fun ask(): Any? { var said: Any? = null; k.cloud.askParts("see you", "Two ways", names, { said = it.code }) { said = it }; until("parts") { said != null }; return said }
        val got = ask(); assertEquals(mapOf("formal" to "formal: see you", "casual" to "casual: see you", "polite_2" to "polite_2: see you"), got); assertEquals(names, (got as Map<*, *>).keys.toList())
        assertEquals("""["formal","casual","polite_2"]""", pc("ivy").getJSONArray("asked").getJSONObject(0).getJSONArray("parts").toString())
        for (how in listOf("part", "more", "wrong")) { pc("ivy", "&how=$how"); assertEquals(how, "failed", ask()) }; pc("ivy", "&how=no-ai"); assertEquals("no-ai", ask())
        for (bad in listOf(listOf(), listOf("a", "a"), listOf("A"), listOf("1a"), listOf("a b"), listOf("a\n"), listOf("a".repeat(33)), List(9) { "p$it" })) try { k.cloud.askParts("x", "y", bad) { }; throw AssertionError("$bad was taken") } catch (_: IllegalArgumentException) { }
        // My Apps checks again
        for (bad in listOf("{}", "no", """{"text":5}""", """{"text":"a","parts":[]}""", """{"text":"a","parts":["B"]}""", """{"text":"a","parts":"b"}""", """{"text":"a","parts":["b","b"]}""")) assertEquals(bad, "not-understood", JSONObject(CompletableFuture.supplyAsync { s.ai("ai-ask", "%032x".format(bad.hashCode()), bad).body!!.readBytes().toString(Charsets.UTF_8) }.get()).getString("error"))
    }

    @Test fun noAnswerAfterACancel() {
        val (k, s) = with("jan"); s.asked.clear()
        // The answer is there and waits for its turn on the main thread, when the person cancels.
        repeat(3) { val before = s.done; val a = Asked(k, "x$it"); while (s.done == before) Thread.sleep(5); Thread.sleep(150); assertEquals(0, a.times); a.q.cancel(); Thread.sleep(100); until("quiet") { true }; assertEquals(0, a.times) }
        assertEquals(3, pc("jan").getInt("known"))
        // At any moment, and none may slip through.
        repeat(40) {
            val a = Asked(k, "y$it"); val end = System.nanoTime() + it * 3_000_000L; while (System.nanoTime() < end) shadowOf(Looper.getMainLooper()).idle()
            val had = a.times; a.q.cancel(); repeat(5) { Thread.sleep(10); shadowOf(Looper.getMainLooper()).idle() }; assertEquals(had, a.times)
        }
    }

    @Test fun cancelAndTheAppGoing() {
        val (k, s) = with("eli", "&how=wait"); val a = Asked(k, "one"); until("the PC works") { pc("eli").getJSONArray("asked").length() == 1 }; val id = pc("eli").getJSONArray("asked").getJSONObject(0).getString("id")
        s.ai.cancel("com.arafeh.crew", id); Thread.sleep(500); assertEquals(0, pc("eli").getJSONArray("stopped").length()) // not another app's to stop
        a.q.cancel(); a.q.cancel(); until("the PC heard") { pc("eli").getJSONArray("stopped").list() == listOf(id) }; pc("eli", "&do=let-go"); Thread.sleep(500); until("quiet") { true }; assertEquals(0, a.times)
        val b = Asked(k, "two"); until("again") { pc("eli").getJSONArray("asked").length() == 2 }; s.last!!.close(); until("the app closed its end") { pc("eli").getJSONArray("stopped").length() == 2 }; until("told") { b.said == "!cancelled" }
        repeat(8) { val q = Asked(k, "quick $it"); Thread.sleep(it * 4L); q.q.cancel() }; Thread.sleep(2500); val now = pc("eli"); val going = now.getJSONArray("asked").list().map { (it as JSONObject).getString("id") } - now.getJSONArray("stopped").list().toSet(); assertTrue("still going: $going", going.isEmpty())
        val five = List(5) { Asked(k, "n$it") }; until("two at once for one app") { five.count { it.said == "!too-many" } == 3 && pc("eli").getJSONArray("asked").list().count { (it as JSONObject).getString("text").startsWith("n") } == 2 }; pc("eli", "&do=let-go"); until("the others") { five.count { it.said?.startsWith("|n") == true } == 2 }; assertTrue(five.all { it.times == 1 })
    }

    @Test fun theServerRestartsOrTheConnectionBreaks() {
        val (k, _) = with("fay", "&how=wait"); val a = Asked(k, "still there?"); until("the PC works") { pc("fay").getJSONArray("asked").length() == 1 }; tell("/restart"); Thread.sleep(1500); pc("fay", "&do=let-go"); until("the same question again, answered once", 30) { a.said == "|still there?" }
        assertEquals(listOf(1, 1), pc("fay").run { listOf(getJSONArray("asked").length(), getInt("known")) }); assertTrue(pc("fay").getJSONArray("heard").list().count { it == "question" } == 2)
        val b = Asked(k, "and now?"); until("it works") { pc("fay").getJSONArray("asked").length() == 2 }; tell("/down"); Thread.sleep(3000); tell("/up"); pc("fay", "&do=let-go"); until("the answer was kept", 30) { b.said == "|and now?" }; assertEquals(2, pc("fay").getInt("known"))
    }

    @Test fun aNewPcOrAnotherKeyWaitsForThePerson() {
        val (k, s) = with("gus"); assertEquals("|a", k.says("a")); val laptop = pc("gus", "&name=laptop"); pc("gus", "&name=laptop&do=pick")
        assertEquals("!needs-allow", k.says("b")); until("here, not on the PC") { k.cloud.ai == CloudAi(AiState.NeedsAllow, onPhone = true) }; var now: CloudAi? = null; k.cloud.allowAi { now = it }; until("allow") { now != null }; assertTrue(now!!.onPhone)
        assertEquals("com.arafeh.myapps.AI_ALLOW", shadowOf(RuntimeEnvironment.getApplication()).nextStartedActivity.action)
        pc("gus", "&name=laptop").run { assertEquals(0, getInt("known")); assertFalse("wants" in getJSONArray("heard").list()) } // it got nothing
        fun there() = s.ai.state(APP, s.key).pc!!
        assertEquals(listOf(laptop.getString("device"), laptop.getString("code")), there().let { listOf(it.id, it.code) }); s.ai.pcs.accept(there()); assertEquals("|c", k.says("c")); until("ready") { k.cloud.ai.state == AiState.Ready }
        pc("gus", "&do=pick"); assertEquals("|d", k.says("d")) // the first one still counts
        pc("gus", "&do=new-key"); assertEquals("!needs-allow", k.says("e")); assertEquals(listOf("needs-allow", "phone"), s.ai.state(APP, s.key).let { listOf(it.state, it.where) }); assertEquals(2, pc("gus").getJSONArray("asked").length()) // nothing for the new key; what was locked for the old one it can't open
       
        s.ai.pcs.accept(there()); assertEquals("|f", k.says("f")); assertEquals(2, s.kept.size); assertTrue(s.ai.pcs.knows(AiPc(laptop.getString("device"), s.ai.pcs.all.first { it.id == laptop.getString("device") }.key)))
    }

    /** Both PCs are ready all the time, so only the server's news of another one can tell. */
    @Test fun anotherPcIsToldByItself() {
        val (k, s) = with("noa"); k.cloud.start(); k.cloud.ai; until("ready") { k.told.lastOrNull()?.state == AiState.Ready }; assertEquals("|a", k.says("a")); k.cloud.live = true; pc("noa", "&name=laptop"); Thread.sleep(1500); s.asked.clear()
        pc("noa", "&name=laptop&do=pick"); val from = System.nanoTime(); until("told") { k.told.last() == CloudAi(AiState.NeedsAllow, onPhone = true) }; assertTrue("at once", System.nanoTime() - from < 5_000_000_000); assertTrue("${s.asked}", s.asked.count { it == "ai-state" } in 1..2)
        s.ai.pcs.accept(s.ai.state(APP, s.key).pc!!); pc("noa", "&do=pick"); until("the first one again") { k.told.last().state == AiState.Ready }; assertEquals("|b", k.says("b"))
    }

    /** The server knows nothing of it: only this phone does. */
    @Test fun allowingANewPcIsToldAtOnce() {
        val (k, s) = with("uma"); val quiet = keyboard(s); quiet.cloud.start(); quiet.cloud.signedIn(null); val other = keyboard(s); other.cloud.signedIn(null)
        for (x in listOf(k, other)) { x.cloud.start(); x.cloud.ai; until("ready") { x.told.lastOrNull()?.state == AiState.Ready } }; assertEquals("|a", k.says("a")); for (x in listOf(k, other)) x.cloud.live = true
        pc("uma", "&name=laptop"); until("they listen") { s.asked.count { it == "GET /v1/listen?ai=1" } == 2 }; Thread.sleep(1500); pc("uma", "&name=laptop&do=pick"); until("a new PC") { listOf(k, other).all { it.told.last() == CloudAi(AiState.NeedsAllow, onPhone = true) } }; Thread.sleep(500)
        s.ai.accept(s.ai.state(APP, s.key).pc!!); until("both hear it, without looking", 5) { listOf(k, other).all { it.told.last().state == AiState.Ready } }; assertEquals("|b", other.says("b")); assertEquals(0, quiet.told.size)
    }

    @Test fun theFakeForAnAppsOwnTests() {
        val f = FakeAi("needs-allow", wait = 100); val k = keyboard(f); k.cloud.start(); k.cloud.signedIn(null); k.cloud.ai; until("Allow") { k.cloud.ai.state == AiState.NeedsAllow }; assertEquals("!needs-allow", k.says("x"))
        k.cloud.allowAi(); until("ready") { k.cloud.ai.state == AiState.Ready }; assertEquals("A pretend answer to: x", k.says("x")); var got: Map<String, String>? = null; k.cloud.askParts("x", "y", listOf("a", "b")) { got = it }; until("parts") { got == mapOf("a" to "Pretend, a: x", "b" to "Pretend, b: x") }
        f.error = "expired"; assertEquals("!expired", k.says("x")); assertTrue(k.cloud.isSignedIn)
    }

    @Test fun oneAppNeverSeesTheOther() {
        pc("hal"); val keys = JSONObject(tell("/two-apps?who=hal")); val ai = Ai(AiPcs({ true }, { emptySet() }, {}), { _, _ -> }, ::request)
        assertEquals("needs-allow or not declared for the other", "not-declared", ai.state("com.arafeh.crew", keys.getString("crew")).state); assertEquals("ready", ai.state(APP, keys.getString("clip")).state)
    }
}
