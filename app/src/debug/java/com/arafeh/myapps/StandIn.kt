package com.arafeh.myapps

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.net.URL

/** Test builds against a server on this PC (-Pserver and -Pgoogle) ask its stand-in for Google who the person is. */
object StandIn {
    val used get() = BuildConfig.STAND_IN.isNotEmpty()
    suspend fun token(nonce: String): String = withContext(Dispatchers.IO) { URL("${BuildConfig.STAND_IN}/token?who=sam&nonce=$nonce").openConnection().run { connectTimeout = 10_000; readTimeout = 10_000; getInputStream().use { it.reader().readText() } } }
}
