package com.arafeh.myapps.ai

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.net.HttpURLConnection
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/** Why there is no answer. [code] is one of docs/ai.md, section 1; the message is for people. */
class AiProblem(val code: String, message: String = words(code)) : Exception(message) {
    companion object {
        fun words(code: String) = when (code) {
            "off" -> "Your PC is off."; "no-ai" -> "Set up AI on your PC."; "needs-allow" -> "Allow it in My Apps first."; "not-declared" -> "This app may not ask the AI."; "limit" -> "That was enough for today. Try again tomorrow."
            "expired" -> "The AI took too long. Try again."; "cancelled" -> "It was stopped."; "question-too-big" -> "That is too long to ask."; "answer-too-big" -> "The answer is too long."
            "too-many" -> "Too many questions at once. Wait for one of them."; "not-understood" -> "My Apps did not understand that."; "signed-out" -> "Sign in first."; "offline" -> "Can't reach My Apps. Check the connection and try again."; "busy", "slow-down" -> "Busy. Try again in a moment."
            else -> "The AI did not answer. Try again."
        }
    }
}

/** A PC that answers. [key] is its public key, as the server hands it out. */
data class AiPc(val id: String, val key: String) { val code get() = AiLock.code(key) }

/** What an app may do now. [where] says who still has to allow it: "pc", or "phone" when this phone doesn't know the PC yet. [offline]: it is "off" because the server can't be reached. */
data class AiLook(val state: String, val where: String? = null, val pc: AiPc? = null, val question: Int = 64 * 1024, val answer: Int = 256 * 1024, val offline: Boolean = false)

/**
 * The PCs this phone gives questions to, for the account that is signed in. The very first one of this phone counts by itself, which is what
 * [first] says: that no account here ever had one. After that a new PC, a new key of a known one, and the first one of another account wait until the person
 * accepts them: the server hands out the keys, and somebody who took it over could hand out their own. So nothing that it says may lead to another list, or to an empty one.
 */
class AiPcs(private val first: () -> Boolean, private val read: () -> Set<String>, private val write: (Set<String>) -> Unit) {
    val all @Synchronized get() = read().map { AiPc(it.substringBefore(' '), it.substringAfter(' ')) }
    /** Also true while there is no first one yet. */
    @Synchronized fun knows(pc: AiPc) = pc in all || first()
    /** Called before a question is locked for it. */
    @Synchronized fun use(pc: AiPc): Boolean { if (first()) accept(pc); return knows(pc) }
    /** The person said yes. An older key of the same PC no longer counts. */
    @Synchronized fun accept(pc: AiPc) = write((all.filter { it.id != pc.id } + pc).mapTo(HashSet()) { "${it.id} ${it.key}" })
}

/**
 * What an app asks, from its pipe, [most] bytes of it. It has a place among the open questions already, so it gets [within] milliseconds for all of it.
 * [comes] waits so many milliseconds at most, and says whether there is something to read, or the end.
 */
fun readQuestion(from: InputStream, most: Int, within: Long = 10_000, comes: (Int) -> Boolean): ByteArray {
    val end = System.nanoTime() + within * 1_000_000; val out = ByteArrayOutputStream(); val buffer = ByteArray(32 * 1024)
    while (true) {
        val left = (end - System.nanoTime()) / 1_000_000; if (left <= 0) throw AiProblem("expired")
        if (!comes(left.toInt())) continue
        val n = from.read(buffer); if (n < 0) return out.toByteArray()
        if (out.size() + n > most) throw AiProblem("question-too-big"); out.write(buffer, 0, n)
    }
}

/**
 * The phone's side of "AI for apps": docs/ai.md, sections 3 to 5. Locks what an app asks, waits for the PC's answer and unlocks it. An app names only
 * its own questions, by its package. This folder knows nothing of the rest of the app: cloud/test/sdk-android builds it too. Nothing in here may log or keep a question or an answer.
 */
class Ai(val pcs: AiPcs, private val ended: (String, String) -> Unit, private val request: (String, String, String?, ByteArray?) -> HttpURLConnection) {
    private class Seen(val key: String, val at: Long, val look: AiLook)
    /** What was ready a moment ago, so that a question needn't ask first. By package. */
    private val seen = ConcurrentHashMap<String, Seen>()
    private val open = HashMap<String, Question>()

    /** Which apps hear about it when something changes here. */
    val lines = AiLines()
    /** The person said yes to this PC. */
    fun accept(pc: AiPc) { pcs.accept(pc); lines.tell() }

    // ---------------- the state

    /** Asks the server. Never throws: whatever goes wrong is "off", or "signed-out". */
    fun state(pkg: String, key: String?): AiLook = quietly { look(pkg, key ?: throw AiProblem("signed-out")) }

    /** The person pressed Allow in the app: their PC asks there. A PC this phone doesn't know is accepted here first, which is the screen's work. */
    fun allow(pkg: String, key: String?): AiLook = quietly {
        val now = look(pkg, key ?: throw AiProblem("signed-out")); if (now.state != "needs-allow" || now.where == "phone") return@quietly now
        val said = ask(null, "POST", "/v1/ai/allow", pkg, key, "{}".toByteArray())
        if (said.status != 200) now else now.copy(state = said.json.optString("state"), where = if (said.json.optString("state") == "needs-allow") "pc" else null)
    }
    private fun quietly(what: () -> AiLook) = try { what() } catch (_: IOException) { AiLook("off", offline = true) } catch (e: AiProblem) { AiLook(if (e.code == "signed-out") e.code else "off") }

    private fun look(pkg: String, key: String, q: Question? = null): AiLook {
        val r = ask(q, "GET", "/v1/ai", pkg, key); val j = r.json; if (r.status != 200) throw AiProblem(r.code)
        val pc = j.optJSONObject("pc")?.let { AiPc(it.optString("id"), it.optString("key")) }; val limits = j.optJSONObject("limits"); var state = j.optString("state"); var where: String? = null
        if (pc == null) state = "off"
        else if ((state == "ready" || state == "needs-allow") && !pcs.knows(pc)) { state = "needs-allow"; where = "phone" }
        else if (state == "needs-allow") where = "pc"
        val usual = AiLook(state); val l = AiLook(state, where, pc, limits?.optInt("question", usual.question) ?: usual.question, limits?.optInt("answer", usual.answer) ?: usual.answer)
        if (state == "ready") seen[pkg] = Seen(key, System.nanoTime(), l) else seen.remove(pkg)
        return l
    }

    // ---------------- asking

    /** A new question of [pkg], which the server knows as [name]. [id] is the app's: 32 hex digits. Throws an [AiProblem] when there are too many: one app gets half of the places. */
    fun question(pkg: String, name: String, key: String, id: String) = Question(pkg, name, key, id).also { synchronized(open) {
        if (it.place in open) throw AiProblem("failed"); if (open.size >= MOST_OPEN || open.values.count { it.pkg == pkg } >= MOST_OF_ONE) throw AiProblem("too-many"); open[it.place] = it
    } }
    /** Stops a question of this app. One of another app looks like one that isn't there. */
    fun cancel(pkg: String, id: String) { synchronized(open) { open["$pkg $id"] }?.cancel() }

    inner class Question internal constructor(internal val pkg: String, private val name: String, private val key: String, private val id: String) {
        internal val place = "$pkg $id"
        private val stop = CountDownLatch(1)
        private var line: HttpURLConnection? = null; private var sent: String? = null; private var parts: List<String>? = null
        /** It has ended, one way or the other. */
        @Volatile var over = false; private set
        private val until = System.nanoTime() + LONGEST

        /** Waits for the answer to [body], the JSON of the app, and gives { "answer" } or { "parts" }. Throws an [AiProblem]. Call it once. */
        fun answer(body: () -> ByteArray): JSONObject = try {
            val text = inside(body()); val now = seen[pkg]?.takeIf { it.key == key && System.nanoTime() - it.at < STILL_TRUE }?.look
            try { send(text, now ?: look(pkg, key, this), id, now != null) }
            // The PC's key is new, or what was true a moment ago isn't any more: once again, with a new state and under a new name.
            catch (_: Again) { send(text, look(pkg, key, this), AiLock.hex(AiLock.fresh(16)), false) }
        } catch (_: IOException) { throw AiProblem(if (stopped) "cancelled" else "offline")
        } catch (e: Again) { throw AiProblem(e.code)
        } finally { over = true; synchronized(open) { open.remove(place) } }

        fun cancel() {
            if (over) return
            stop.countDown(); val (l, s) = synchronized(this) { line to sent }
            thread(name = "My Apps cancel") {
                l?.disconnect()
                if (s != null) for (i in 1..3) try { ask(null, "DELETE", "/v1/ai/questions/$s", pkg, key); break } catch (_: IOException) { Thread.sleep(1000L * i) } catch (_: AiProblem) { break }
            }
        }

        private val stopped get() = stop.count == 0L
        private fun rest(ms: Long) { if (stop.await(ms, TimeUnit.MILLISECONDS)) throw AiProblem("cancelled") }
        internal fun waitsOn(c: HttpURLConnection?) = synchronized(this) { line = c; if (stopped && c != null) { c.disconnect(); throw AiProblem("cancelled") } }

        /** What goes into the box: only what the contract names. */
        private fun inside(body: ByteArray): ByteArray {
            val said = try { JSONObject(body.toString(Charsets.UTF_8)) } catch (_: JSONException) { throw AiProblem("not-understood") }
            val text = said.opt("text") as? String ?: throw AiProblem("not-understood"); val names = if (said.has("parts")) said.optJSONArray("parts")?.let { a -> List(a.length()) { a.opt(it) as? String ?: "" } }.orEmpty() else null
            if (names != null && (names.size !in 1..8 || names.toSet().size != names.size || !names.all(NAME::matches))) throw AiProblem("not-understood")
            parts = names; val instructions = said.opt("instructions") as? String
            return JSONObject().put("v", 1).put("text", text).apply { if (!instructions.isNullOrEmpty()) put("instructions", instructions); if (names != null) put("parts", JSONArray(names)) }.toString().toByteArray()
        }

        /** Exactly what was asked for, or it is no answer. */
        private fun outside(said: String): JSONObject {
            val j = JSONObject(said); val names = parts ?: return JSONObject().put("answer", j.getString("text")); val got = j.getJSONObject("parts")
            if (got.length() != names.size || names.any { (got.opt(it) as? String).isNullOrBlank() }) throw AiProblem("failed")
            return JSONObject().put("parts", got)
        }

        private fun send(text: ByteArray, now: AiLook, id: String, old: Boolean): JSONObject {
            if (now.state != "ready") throw AiProblem(now.state)
            if (text.size > now.question) throw AiProblem("question-too-big")
            val pc = now.pc!!; if (!pcs.use(pc)) throw AiProblem("needs-allow")
            val where = AiLock.Where(id, name, pc.id); val mine = try { AiLock.lockQuestion(pc.key, where, text) } catch (_: AiLock.Unreadable) { throw AiProblem("failed") }
            val body = """{"id":"$id","to":"${pc.id}","box":"${mine.box}"}""".toByteArray()
            var post = true; var arrived = false; var heard = System.nanoTime(); var pause = 500L; var back = 0L // back: until when the PC may take to return after the server restarted
            while (true) {
                if (stopped) throw AiProblem("cancelled"); if (System.nanoTime() > until) throw AiProblem("expired")
                val r = try {
                    if (post) { synchronized(this) { if (stopped) throw AiProblem("cancelled"); sent = id }; ask(this, "POST", "/v1/ai/questions", pkg, key, body) } else ask(this, "GET", "/v1/ai/questions/$id", pkg, key)
                } catch (e: IOException) { // the question goes on without this phone, so its answer can still be fetched
                    if (System.nanoTime() - heard > SILENCE) throw e
                    rest(pause); pause = minOf(pause * 2, 4000); post = false; continue
                }
                heard = System.nanoTime(); pause = 500
                if (r.status == 200) when (r.json.optString("state")) {
                    "working" -> { post = false; arrived = true }
                    "answered" -> return try { outside(AiLock.openAnswer(mine.k, where, r.json.optString("box"))) } catch (_: AiLock.Unreadable) { throw AiProblem("failed") } catch (_: JSONException) { throw AiProblem("failed") }
                    "failed" -> if (r.code == "unreadable") throw Again(r.code) else throw AiProblem(r.code)
                    else -> throw AiProblem("failed")
                } else if (r.code == "gone" && !(arrived && back != 0L)) { // it never arrived, or the server restarted: the same one once more, which the PC never answers twice
                    if (arrived) { back = System.nanoTime() + PC_BACK; arrived = false }; post = true
                } else if (r.code == "off" && back != 0L && System.nanoTime() < back) rest(1000)
                else if (r.code == "off" && old) throw Again(r.code)
                else throw AiProblem(r.code)
            }
            @Suppress("UNREACHABLE_CODE") throw AiProblem("failed")
        }
    }
    private class Again(val code: String) : Exception()

    // ---------------- talking to the server

    private class Said(val status: Int, val json: JSONObject) {
        /** An older server doesn't know the address at all. */
        val code get() = json.optString("code").ifEmpty { if (status == 404) "off" else "failed" }
    }
    private fun ask(q: Question?, method: String, path: String, pkg: String, key: String, body: ByteArray? = null): Said {
        val c = request(method, path, key, body)
        try {
            q?.waitsOn(c); val status = c.responseCode
            val text = (if (status < 400) c.inputStream else c.errorStream)?.use { it.readBytes() }?.toString(Charsets.UTF_8).orEmpty() // to its end, so the connection stays for the next one
            if (status == 401) { ended(pkg, key); throw AiProblem("signed-out") }
            return Said(status, try { JSONObject(text) } catch (_: JSONException) { throw IOException("The server answered $status") })
        } finally { q?.waitsOn(null) }
    }

    private companion object {
        val NAME = Regex("[a-z][a-z0-9_]{0,31}")
        const val MOST_OPEN = 4 // as many as the server takes from one person
        const val MOST_OF_ONE = 2
        const val SECOND = 1_000_000_000L
        const val STILL_TRUE = 60 * SECOND
        /** The server ends a question after two minutes, which this phone may hear a little later. */
        const val LONGEST = 150 * SECOND
        const val SILENCE = 20 * SECOND
        const val PC_BACK = 10 * SECOND
    }
}
