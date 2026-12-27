package com.arafeh.myapps

import com.arafeh.myapps.ai.Ai
import com.arafeh.myapps.ai.AiLock
import com.arafeh.myapps.ai.AiPc
import com.arafeh.myapps.ai.AiPcs
import com.arafeh.myapps.ai.AiProblem
import com.arafeh.myapps.ai.readQuestion
import org.json.JSONObject
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.security.KeyFactory
import java.security.spec.PKCS8EncodedKeySpec
import java.util.Base64
import javax.crypto.Cipher

/** Against docs/ai-vectors.json, which the PC's side is checked against too. */
class AiLockTest {
    private val v = JSONObject(File("../docs/ai-vectors.json").readText()); private fun of(name: String): String = v.getString(name)
    private val where = AiLock.Where(of("id"), of("app"), of("pc")); private val k = Base64.getDecoder().decode(of("k"))
    private fun bytes(box: String) = Base64.getDecoder().decode(box); private fun text(b: ByteArray) = Base64.getEncoder().encodeToString(b)

    /** What the PC does. */
    private fun openQuestion(box: String, at: AiLock.Where = where): Pair<ByteArray, String> {
        val all = bytes(box); val secret = KeyFactory.getInstance("RSA").generatePrivate(PKCS8EncodedKeySpec(bytes(v.getJSONObject("testOnlyPrivateKey").getString("pkcs8"))))
        val k = Cipher.getInstance("RSA/ECB/OAEPwithSHA-256andMGF1Padding").apply { init(Cipher.DECRYPT_MODE, secret, AiLock.OAEP) }.doFinal(all, 1, 384)
        return k to String(AiLock.unlock("question", k, at, all, 385))
    }

    @Test fun theExamplesOpen() {
        assertEquals(of("answer"), AiLock.openAnswer(k, where, of("answerBox"))); assertEquals(of("code"), AiLock.code(of("pcKey")))
        val (was, said) = openQuestion(of("questionBox")); assertArrayEquals(k, was); assertEquals(of("question"), said)
        // The same key and start give the same box, up to the part that RSA makes different every time.
        val head = bytes(of("questionBox")).copyOf(385); val iv = bytes(of("questionBox")).copyOfRange(385, 401); assertEquals(of("questionBox"), AiLock.lock("question", k, where, head, of("question").toByteArray(), iv))
    }
    @Test fun whatIsLockedHereOpensOnThePc() {
        for (t in listOf("", "a", "\u0645\u0631\u062d\u0628\u0627 \ud83d\ude42", "x".repeat(65536))) { val q = AiLock.lockQuestion(of("pcKey"), where, t.toByteArray()); val (key, said) = openQuestion(q.box); assertArrayEquals(q.k, key); assertEquals(t, said) }
        val a = AiLock.lockQuestion(of("pcKey"), where, "a".toByteArray()); val b = AiLock.lockQuestion(of("pcKey"), where, "a".toByteArray()); assertFalse(a.k.contentEquals(b.k)); assertFalse(a.box == b.box)
        assertThrows(AiLock.Unreadable::class.java) { openQuestion(a.box, AiLock.Where(where.id, "com.arafeh.crew", where.pc)) }
    }
    @Test fun nothingElseOpens() {
        fun closed(what: String, box: String, key: ByteArray = k, at: AiLock.Where = where) = assertThrows(what, AiLock.Unreadable::class.java) { AiLock.openAnswer(key, at, box) }
        val good = bytes(of("answerBox")); for (i in good.indices) closed("byte $i", text(good.copyOf().also { it[i] = (it[i].toInt() xor 1).toByte() })) // the version, the start, the text and the mac
        for (n in listOf(0, 1, 48, 64, good.size - 1, good.size - 16)) closed("only $n bytes", text(good.copyOf(n))); closed("longer", text(good + ByteArray(16))); closed("not base64", "a box!")
        closed("another key", of("answerBox"), ByteArray(32)); closed("another question", of("answerBox"), at = AiLock.Where("0".repeat(32), where.app, where.pc)); closed("another app", of("answerBox"), at = AiLock.Where(where.id, "com.arafeh.crew", where.pc))
        closed("another PC", of("answerBox"), at = AiLock.Where(where.id, where.app, where.id)); closed("a question is no answer", of("questionBox"))
        for (key in listOf("", "AAAA", "no", text(ByteArray(384)), text(ByteArray(384) { 2 }))) assertThrows(AiLock.Unreadable::class.java) { AiLock.lockQuestion(key, where, ByteArray(1)) }
    }
    @Test fun aNewPcWaitsForThePerson() {
        var kept = emptySet<String>(); var any = false; fun pcs() = AiPcs({ !any }, { kept }, { kept = it; any = true })
        val a = AiPc("a", "key1"); val swapped = AiPc("a", "key2"); val b = AiPc("b", "key3")
        assertTrue(pcs().knows(a)); assertTrue(kept.isEmpty()); assertTrue(pcs().use(a)); assertEquals(setOf("a key1"), kept) // the first one, when it is used
        assertFalse(pcs().knows(swapped)); assertFalse(pcs().use(swapped)); assertFalse(pcs().use(b)); assertEquals(setOf("a key1"), kept)
        pcs().accept(b); assertTrue(pcs().use(a) && pcs().use(b)); pcs().accept(swapped); assertTrue(pcs().use(swapped) && pcs().use(b)); assertFalse(pcs().use(a)); assertEquals(2, pcs().all.size)
        kept = emptySet(); assertFalse("no list for this account, but this phone had one", pcs().knows(a) || pcs().use(a)); assertTrue(kept.isEmpty()); pcs().accept(a); assertTrue(pcs().use(a))
    }
    @Test fun newsComesBetweenTwoEvents() {
        val lines = com.arafeh.myapps.ai.AiLines(); val app = java.io.ByteArrayOutputStream(); val line = lines.open(app); val news = "event: ai\ndata: {}\n\n"; var all = ""
        fun is_(what: String) { val end = System.nanoTime() + 5_000_000_000; while (app.toString() != what && System.nanoTime() < end) Thread.sleep(5); assertEquals(what, app.toString()); all = what }
        fun tell() { lines.tell(); Thread.sleep(100) }
        tell(); is_(news); line.write("event: ready\nda".toByteArray()); tell(); is_(all + "event: ready\nda"); line.write("ta: {}\n".toByteArray()); is_(all + "ta: {}\n") // never in the middle of one
        line.write('\n'.code); is_("$all\n$news"); line.write(": still here\n\n".toByteArray()); is_("$all: still here\n\n"); tell(); is_(all + news)
        // one that is gone, and one that no longer reads, are nobody else's trouble
        lines.open(object : java.io.OutputStream() { override fun write(b: Int) = throw java.io.IOException("gone") }); lines.open(object : java.io.OutputStream() { override fun write(b: Int) = Thread.sleep(60_000) }); tell(); is_(all + news)
        line.close(); tell(); is_(all)
    }
    @Test fun aQuestionThatNeverEndsIsGivenUp() {
        val out = java.io.PipedOutputStream(); val pipe = java.io.PipedInputStream(out); val comes = { ms: Int -> val end = System.nanoTime() + ms * 1_000_000L; while (pipe.available() == 0 && System.nanoTime() < end) Thread.sleep(5); pipe.available() > 0 }
        out.write(ByteArray(10)); val from = System.nanoTime(); assertEquals("expired", assertThrows(AiProblem::class.java) { readQuestion(pipe, 100, 200, comes) }.code)
        // a byte now and then doesn't help
        val drops = kotlin.concurrent.thread { try { while (true) { out.write(1); out.flush(); Thread.sleep(20) } } catch (_: InterruptedException) { } catch (_: java.io.IOException) { } }
        assertEquals("expired", assertThrows(AiProblem::class.java) { readQuestion(pipe, 1000, 300, comes) }.code); drops.interrupt(); assertTrue(System.nanoTime() - from < 5_000_000_000)
        assertEquals("whole", String(readQuestion("whole".byteInputStream(), 5) { true })); assertEquals("question-too-big", assertThrows(AiProblem::class.java) { readQuestion("whole".byteInputStream(), 4) { true } }.code)
    }
    @Test fun oneAppCantTakeAllPlaces() {
        var kept = emptySet<String>(); val ai = Ai(AiPcs({ true }, { kept }, { kept = it }), { _, _ -> }, { _, _, _, _ -> throw java.io.IOException() }); fun ask(app: String, n: Int) = ai.question(app, app, "k", "$n".repeat(32))
        fun no(app: String, n: Int) = assertEquals("too-many", assertThrows(AiProblem::class.java) { ask(app, n) }.code)
        val first = ask("a", 1); ask("a", 2); no("a", 3); ask("b", 3); ask("b", 4); no("c", 5) // four together, as the server has it
        assertThrows(AiProblem::class.java) { first.answer { throw AiProblem("expired") } }; no("b", 6); ask("a", 7) // and the place is free again
    }
}
