package com.arafeh.myapps.ai

import java.math.BigInteger
import java.security.GeneralSecurityException
import java.security.KeyFactory
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.spec.MGF1ParameterSpec
import java.security.spec.RSAPublicKeySpec
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.IvParameterSpec
import javax.crypto.spec.OAEPParameterSpec
import javax.crypto.spec.PSource
import javax.crypto.spec.SecretKeySpec

/**
 * Locks a question so that only the person's PC can open it, and opens the PC's answer: docs/ai.md, "The lock". cloud/test/ai-box.js does the same
 * in JavaScript, and docs/ai-vectors.json has examples.
 */
object AiLock {
    /** What a box is locked for: this question of this app for this PC, and nothing else. [app] is the name the server knows. */
    class Where(val id: String, val app: String, val pc: String)
    /** Keep [k]: it opens the answer. */
    class Question(val k: ByteArray, val box: String)
    /** Changed, for somebody else, or not a box at all: always the same error. */
    class Unreadable : Exception("unreadable")

    private const val VERSION: Byte = 1
    private const val KEY = 384
    private const val IV = 16
    private const val MAC = 32
    private val random = SecureRandom()
    fun fresh(size: Int) = ByteArray(size).also(random::nextBytes)
    fun hex(b: ByteArray) = b.joinToString("") { "%02x".format(it) }

    /** Throws [Unreadable] when that is no key of 3072 bits. */
    private fun modulus(key: String): ByteArray {
        val n = try { Base64.getDecoder().decode(key) } catch (_: IllegalArgumentException) { throw Unreadable() }
        if (n.size != KEY || n[0] >= 0 || n[KEY - 1].toInt() and 1 == 0) throw Unreadable()
        return n
    }

    fun isKey(key: String) = try { modulus(key); true } catch (_: Unreadable) { false }

    fun lockQuestion(pcKey: String, where: Where, text: ByteArray, k: ByteArray = fresh(32), iv: ByteArray = fresh(IV)): Question {
        val pc = KeyFactory.getInstance("RSA").generatePublic(RSAPublicKeySpec(BigInteger(1, modulus(pcKey)), BigInteger.valueOf(65537)))
        val rsa = Cipher.getInstance("RSA/ECB/OAEPwithSHA-256andMGF1Padding").apply { init(Cipher.ENCRYPT_MODE, pc, OAEP) }
        return Question(k, lock("question", k, where, byteArrayOf(VERSION) + rsa.doFinal(k), text, iv))
    }
    fun openAnswer(k: ByteArray, where: Where, box: String): String {
        val all = try { Base64.getDecoder().decode(box) } catch (_: IllegalArgumentException) { throw Unreadable() }
        return unlock("answer", k, where, all, 1).toString(Charsets.UTF_8)
    }

    /** [head] is what comes before the text's own part: the version, and in a question the locked [k]. */
    internal fun lock(what: String, k: ByteArray, where: Where, head: ByteArray, text: ByteArray, iv: ByteArray): String {
        val aes = Cipher.getInstance(AES).apply { init(Cipher.ENCRYPT_MODE, SecretKeySpec(mac(k, "$what encrypt".toByteArray()), "AES"), IvParameterSpec(iv)) }
        val all = head + iv + aes.doFinal(text)
        return Base64.getEncoder().encodeToString(all + mac(mac(k, "$what mac".toByteArray()), place(what, where), all))
    }
    internal fun unlock(what: String, k: ByteArray, where: Where, all: ByteArray, head: Int): ByteArray {
        val end = all.size - MAC; val from = head + IV
        if (end < from + 16 || (end - from) % 16 != 0 || all[0] != VERSION) throw Unreadable()
        // Nothing is decrypted before this fits. isEqual looks at all 32 bytes always.
        if (!MessageDigest.isEqual(all.copyOfRange(end, all.size), mac(mac(k, "$what mac".toByteArray()), place(what, where), all.copyOf(end)))) throw Unreadable()
        return try {
            Cipher.getInstance(AES).apply { init(Cipher.DECRYPT_MODE, SecretKeySpec(mac(k, "$what encrypt".toByteArray()), "AES"), IvParameterSpec(all, head, IV)) }.doFinal(all, from, end - from)
        } catch (_: GeneralSecurityException) { throw Unreadable() }
    }

    /** Six groups of four digits of a PC's key. Both My Apps show it, so a person can see that nobody is in between. */
    fun code(pcKey: String): String {
        val h = MessageDigest.getInstance("SHA-256").run { update("myapps ai pc key 1\n".toByteArray()); digest(modulus(pcKey)) }
        return (0..5).joinToString(" ") { "%04d".format(java.util.Locale.ROOT, ((h[2 * it].toInt() and 0xff) * 256 + (h[2 * it + 1].toInt() and 0xff)) % 10000) }
    }

    private const val AES = "AES/CBC/PKCS5Padding" // Java's name for PKCS7
    /** Said in full, because Android takes SHA-1 for MGF1 otherwise. */
    internal val OAEP = OAEPParameterSpec("SHA-256", "MGF1", MGF1ParameterSpec.SHA256, PSource.PSpecified.DEFAULT)
    private fun place(what: String, w: Where) = "myapps-ai 1\n$what\n${w.id}\n${w.app}\n${w.pc}\n".toByteArray()
    private fun mac(key: ByteArray, vararg parts: ByteArray): ByteArray = Mac.getInstance("HmacSHA256").run { init(SecretKeySpec(key, "HmacSHA256")); parts.forEach(::update); doFinal() }
}
