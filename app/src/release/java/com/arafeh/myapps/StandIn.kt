package com.arafeh.myapps

/** Only test builds have a stand-in for Google. */
object StandIn {
    const val used = false
    suspend fun token(nonce: String): String = error(nonce)
}
