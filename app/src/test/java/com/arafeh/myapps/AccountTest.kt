package com.arafeh.myapps

import com.arafeh.myapps.ai.AiPc
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneOffset

class AccountTest {
    private fun device(id: String, here: Boolean = false) = Device(id, "windows", id, "Windows 11", Instant.EPOCH, here)

    @Test fun readsTheAccount() {
        val a = parseAccount(JSONObject("""{"name":"Sam","devices":[{"id":"b","platform":"windows","name":"Laptop","os":"Windows 11","added":"2026-12-27T10:00:00.000Z","seen":"2026-12-27T10:00:00.000Z","thisOne":false},
            {"id":"a","platform":"android","name":"Pixel 9","os":"Android 16","added":"2026-12-27T10:00:00.000Z","seen":"2026-12-26T10:00:00.000Z","thisOne":true}],"apps":[{"package":"com.arafeh.clipvault","used":2100000},{"package":"com.arafeh.crew","used":5,"limit":104857600}]}"""))
        assertEquals(listOf("Pixel 9", "Laptop"), a.devices.map { it.name }) // this phone comes first
        assertEquals(2_100_000L, a.apps[0].used)
        assertEquals(listOf(0L, 104_857_600L), a.apps.map { it.limit }) // an older server doesn't say
    }
    @Test fun readsWhoSignedIn() {
        fun of(said: String) = googleSub("h." + java.util.Base64.getUrlEncoder().withoutPadding().encodeToString(said.toByteArray()) + ".s")
        assertEquals("1098", of("""{"sub":"1098","email":"a@b.c","name":"\u00e9\u00ff?>"}""")); for (bad in listOf("{}", """{"sub":""}""", """{"sub":5}""", "no")) assertEquals(bad, null, of(bad)); for (bad in listOf("", "a", "a.!.b")) assertEquals(bad, null, googleSub(bad))
    }
    @Test fun saysWhichPcAnswers() {
        val keys = List(2) { i -> java.util.Base64.getEncoder().encodeToString(ByteArray(384) { if (it == 0) -1 else (i * 2 + 1).toByte() }) }; val a = AiPc("a", keys[0]); val b = AiPc("b", keys[1])
        fun now(answering: String?, on: List<AiPc>, known: List<AiPc> = listOf(), devices: Set<String> = setOf("a", "b")) =
            pcNow(JSONObject().put("answering", answering ?: JSONObject.NULL).put("pcs", org.json.JSONArray(on.map { JSONObject().put("id", it.id).put("key", it.key) })), known, devices)
        assertEquals(PcNow("b", true, b), now("b", listOf(a, b))); assertEquals(PcNow("a", true, a), now(null, listOf(a, b)))
        assertEquals(PcNow("b", false, b), now("b", listOf(a), listOf(a, b))); assertEquals(PcNow("b", false, null), now("b", listOf(a))) // off: its code only when this phone knows it
        assertEquals(PcNow("a", false, a), now(null, listOf(), listOf(a))); assertEquals(null, now(null, listOf(), listOf(a), setOf("b"))); assertEquals(null, now(null, listOf(), listOf(a, b))); assertEquals(null, now(null, listOf()))
        assertEquals(null, now(null, listOf(AiPc("a", "no key")))) // never a code that isn't one
        assertEquals(PcNow("a", true, AiPc("a", keys[1])), now("a", listOf(AiPc("a", keys[1])), listOf(a))) // what it uses now, not what it was
    }
    @Test fun tellsAboutNewDevicesOnce() {
        val now = listOf(device("me", true), device("laptop"))
        assertEquals(0, newDevices(null, now).size) // just signed in: the others are not new
        assertEquals(listOf("laptop"), newDevices(setOf("me"), now).map { it.id })
        assertEquals(0, newDevices(setOf("me", "laptop"), now).size)
    }
    @Test fun appsReachOnlyTheirOwnData() {
        listOf("GET /v1/sync?after=0", "GET /v1/sync?after=12&epoch=ab12", "POST /v1/sync", "GET /v1/listen", "GET /v1/listen?ai=1", "POST /v1/sign-out", "GET /v1/files", "POST /v1/files", "POST /v1/files/${"0a".repeat(16)}/get").forEach { assertTrue(it, mayAsk(it)) }
        listOf("GET /v1/account", "POST /v1/apps", "DELETE /v1/devices/1", "POST /v1/sign-out-all", "GET /v1/sync?after=0&epoch=a/../x", "GET /v1/sync?after=0\nX: y", "GET /v1/sync/../account", "", "GET /v1/ai", "POST /v1/ai/questions", "GET /v1/ai/questions/0", "POST /v1/ai/allow", "DELETE /v1/ai/questions/0", "GET /v1/listen?ai=1/../ai", "GET /v1/listen?ai=2", "GET /v1/files/${"0a".repeat(16)}/data", "POST /v1/files/../sign-out-all", "POST /v1/files/${"0a".repeat(16)}/get/x").forEach { assertFalse(it, mayAsk(it)) }
    }
    @Test fun saysWhenAndHowMuch() {
        val today = LocalDate.of(2026, 12, 27); fun at(s: String) = usedText(Instant.parse(s), today, ZoneOffset.UTC)
        assertEquals("Used today", at("2026-12-27T00:01:00Z")); assertEquals("Used yesterday", at("2026-12-26T23:00:00Z")); assertEquals("Used 5 days ago", at("2026-12-22T10:00:00Z"))
        assertEquals("Nothing saved yet", savedText(0)); assertEquals("Encrypted, 4 KB", savedText(4200)); assertEquals("Encrypted, 2.1 MB", savedText(2_100_000))
        assertEquals("Encrypted, 2.1 MB of 100 MB", savedText(2_100_000, 104_857_600)); assertEquals("Encrypted, 4 KB of 100 MB", savedText(4200, 104_857_600)); assertEquals("Nothing saved yet", savedText(0, 104_857_600))
    }
}
