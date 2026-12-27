package com.arafeh.myapps.ai

import java.io.IOException
import java.io.OutputStream
import java.util.concurrent.CopyOnWriteArraySet
import kotlin.concurrent.thread

/**
 * The lines on which this phone's apps listen, of those that asked for news about the AI. The server writes on them; what only this phone knows, that the
 * person accepted a PC, My Apps adds itself. For the app it is the server's own "event: ai": it looks at the state again.
 */
class AiLines {
    private val open = CopyOnWriteArraySet<Line>()
    /** Around [app], the way to the app. Close it when the line ends. */
    fun open(app: OutputStream): OutputStream = Line(app).also { open += it }
    /** To everybody who listens. Doesn't wait for them: an app that stopped reading must not hold up the others. */
    fun tell() = open.forEach { thread(name = "My Apps AI news") { it.tell() } }

    private inner class Line(private val app: OutputStream) : OutputStream() {
        /** The last two bytes, which are two line ends between two events: only there something can come in between. */
        private var before = '\n'.code; private var last = '\n'.code; private var waits = false
        override fun write(b: Int) = write(byteArrayOf(b.toByte()))
        @Synchronized override fun write(b: ByteArray, off: Int, len: Int) {
            if (len == 0) return
            app.write(b, off, len); before = if (len > 1) b[off + len - 2].toInt() else last; last = b[off + len - 1].toInt(); if (waits) say()
        }
        @Synchronized fun tell() { waits = true; try { say() } catch (_: IOException) { /* that app is gone */ } }
        private fun say() { if (before == '\n'.code && last == '\n'.code) { waits = false; app.write(NEWS); app.flush() } }
        override fun flush() = app.flush()
        override fun close() { open -= this; app.close() }
    }
    private companion object { val NEWS = "event: ai\ndata: {}\n\n".toByteArray() }
}
