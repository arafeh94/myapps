import android.app.Application
import android.content.Context
import android.os.Looper
import com.arafeh.myapps.sdk.Cloud
import com.arafeh.myapps.sdk.CloudChange
import com.arafeh.myapps.sdk.CloudException
import com.arafeh.myapps.sdk.CloudFile
import com.arafeh.myapps.sdk.CloudListener
import com.arafeh.myapps.sdk.CloudSource
import com.arafeh.myapps.sdk.CloudSpace
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import java.io.File
import java.net.URL
import kotlin.random.Random

private val server = System.getenv("FILES_SERVER")!!
private val control = System.getenv("FILES_CONTROL")!!
private fun tell(path: String) = URL(control + path).readText()
private const val MB = 1024 * 1024

@RunWith(RobolectricTestRunner::class) @Config(sdk = [34])
class FilesTest {
    private val app = (RuntimeEnvironment.getApplication() as Application).also { shadowOf(it).grantPermissions("android.permission.INTERNET") }; private val clouds = ArrayList<Cloud>()
    private inner class Device(who: String, machine: String, allowed: Regex = TestDoor.MAY, signedIn: Boolean = true) : CloudListener {
        val door = TestDoor(who, machine, server, control, allowed = allowed); val cloud = Cloud(app as Context, this, null, door)
        val files = cloud.files.also { it.server = server }; val seen = ArrayList<Long>(); var code: String? = null; var done: CloudFile? = null; var got: File? = null
        init { clouds.add(cloud); if (signedIn) { door.allow(); cloud.signedIn(null) } }
        override fun changed(changes: List<CloudChange>) {}
        override fun sendEverything() {}
        fun up(id: String, from: File, days: Int = 7, moved: (Long) -> Unit = {}) = files.upload(id, CloudSource.of(from), "video/mp4", days, progress = { n, _ -> seen.add(n); moved(n) }, failed = { code = it.code }) { done = it }
        fun down(id: String, to: File, moved: (Long) -> Unit = {}) = files.download(id, to, progress = { n, _ -> seen.add(n); moved(n) }, failed = { code = it.code }) { got = it }
        fun space(): CloudSpace { var s: CloudSpace? = null; files.space({ code = it.code }) { s = it }; until("the space") { s != null }; return s!! }
    }
    private fun until(what: String, seconds: Int = 60, ok: () -> Boolean) {
        val end = System.currentTimeMillis() + seconds * 1000
        while (true) { shadowOf(Looper.getMainLooper()).idle(); if (ok()) return; assertTrue(what, System.currentTimeMillis() < end); Thread.sleep(5) }
    }
    private fun file(name: String, size: Int) = File(app.cacheDir, name).also { it.writeBytes(Random.nextBytes(size)) }
    @After fun end() { clouds.forEach { it.close() }; tell("/up"); tell("/files-people?list=*"); tell("/files-small?megabytes=10240"); assertEquals("none", tell("/errors")) }

    @Test fun fromOneDeviceToAnotherWithBreaks() {
        val a = Device("ann", "phone"); val b = Device("ann", "tablet"); val from = file("a.mp4", 30 * MB + 5); val id = a.files.newId(); var broke = 0
        a.up(id, from) { n -> if (n > (broke + 1) * 9L * MB && broke < 2) { broke++; tell("/break") } }
        until("up") { a.done != null || a.code != null }; assertEquals(null, a.code); val f = a.done!!; assertEquals(listOf<Any>(id, from.length(), true, "video/mp4", 2), listOf(f.id, f.size, f.done, f.type, broke)); assertTrue(f.until > System.currentTimeMillis() + 6 * 86400_000L)
        assertEquals(from.length(), a.seen.last())
        val to = File(app.cacheDir, "b.mp4").also { it.writeText("old") }; broke = 0
        b.down(id, to) { n -> if (n > 5L * MB && n < to.length() + from.length() && broke == 0) { broke++; tell("/break") } }
        until("down") { b.got != null || b.code != null }; assertEquals(null, b.code); assertArrayEquals(from.readBytes(), to.readBytes()); assertFalse(File(app.cacheDir, "b.mp4.$id.part").exists())
        val s = b.space(); assertEquals(listOf<Any>(from.length(), 10240L * MB, 4096L * MB, 1), listOf<Any>(s.used, s.limit, s.biggest, s.files.size))
        var gone = false; b.files.delete(id) { gone = true }; until("deleted") { gone }; gone = false; b.files.delete(id) { gone = true }; until("twice") { gone }; b.down(id, to); until("it is gone") { b.code == "gone" }
    }

    @Test fun cancelledAndGoingOn() {
        val a = Device("bob", "phone"); val from = file("c.mp4", 24 * MB); val id = a.files.newId(); var t = a.up(id, from); until("some of it") { a.seen.any { it > 8 * MB } }
        t.cancel(); val at = a.seen.size; Thread.sleep(600); shadowOf(Looper.getMainLooper()).idle(); assertEquals(at, a.seen.size)
        a.seen.clear(); a.up(id, from); until("up") { a.done != null || a.code != null }; assertEquals(null, a.code); assertTrue("it began at ${a.seen}", a.seen.first() >= 8 * MB)
        a.seen.clear(); val to = File(app.cacheDir, "d.mp4"); t = a.down(id, to); until("some of it") { a.seen.any { it > 0 } }; t.cancel(); val part = File(app.cacheDir, "d.mp4.$id.part")
        a.down(id, to); a.down(id, to); until("one at a time") { a.code == "going" }; until("down") { a.got != null }; assertArrayEquals(from.readBytes(), to.readBytes()); assertFalse(part.exists())
    }

    @Test fun whatGoesWrongIsSaid() {
        val a = Device("cat", "phone"); val b = Device("dan", "phone"); val small = file("e.mp4", 100_000); val id = a.files.newId(); a.up(id, small, 1); until("up") { a.done != null }
        b.down(id, File(app.cacheDir, "f")); until("somebody else's") { b.code == "gone" }
        a.up(id, file("e2.mp4", 100_001), 1); until("another file") { a.code == "id-used" }
        tell("/files-small?megabytes=1"); a.up(a.files.newId(), file("g.mp4", 2 * MB)); until("too big") { a.code == "file-too-big" }
        a.done = null; a.up(a.files.newId(), file("h.mp4", 1000_000)); until("room was made") { a.done != null }; assertEquals(listOf(id), a.done!!.removed); tell("/files-small?megabytes=10240")
        a.files.upload(a.files.newId(), CloudSource(5000) { ByteArray(4000).inputStream() }, "video/mp4", failed = { a.code = it.code }) { throw AssertionError() }; until("it got shorter") { a.code == "changed" }
        a.down(a.done!!.id, File(app.cacheDir, "no/such/folder/x")); until("nowhere to write") { a.code == "disk" }
        val kept = a.done!!.id; tell("/files-people?list=bob@example.com"); a.code = null; a.up(a.files.newId(), small); until("not for this account") { a.code == "no-files" }; a.code = null; a.down(kept, File(app.cacheDir, "k")); until("nor down") { a.code == "no-files" }
        a.code = null; a.files.space({ a.code = it.code }) { throw AssertionError() }; until("nor the space") { a.code == "no-files" }; assertTrue(a.cloud.isSignedIn)
        var away = false; a.files.delete(kept) { away = true }; until("one's own can go") { away }; tell("/files-people?list=*"); a.done = null; a.up(a.files.newId(), small); until("and in again") { a.done != null }
        val old = Device("eve", "phone", TestDoor.BEFORE_FILES); old.up(id, small); until("an older My Apps") { old.code == "old-store" }
        val out = Device("fay", "phone", signedIn = false); out.up(id, small); until("signed out") { out.code == "signed-out" }
        shadowOf(app).denyPermissions("android.permission.INTERNET"); a.down(id, small); until("no permission") { a.code == "no-internet-permission" }; shadowOf(app).grantPermissions("android.permission.INTERNET")
        for (bad in listOf("http://example.com", "http://10.0.2.2.example.com", "ftp://x")) try { a.files.server = bad; throw AssertionError(bad) } catch (_: IllegalArgumentException) { }
    }

    @Test fun offline() {
        val a = Device("gus", "phone"); val from = file("i.mp4", 9 * MB); val id = a.files.newId(); a.up(id, from) { n -> if (n > MB && a.code == null) tell("/down") }
        until("it gives up in the end", 120) { a.code == "offline" }; tell("/up"); a.up(id, from); until("and goes on") { a.done != null }
    }
}
