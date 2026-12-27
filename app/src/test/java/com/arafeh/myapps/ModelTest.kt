package com.arafeh.myapps

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class ModelTest {
    private fun release(code: Int, minSdk: Int = 26) =
        """{"versionCode":$code,"versionName":"1.$code","notes":"n","size":18000000,"sha256":"x","minOs":$minSdk,"date":"2026-12-27T10:00:00.000Z","file":"/a"}"""
    private fun app(vararg releases: String) = parseApps(
        """{"apps":[{"package":"a.b","name":"Stackfall","tagline":"Falling tiles","description":"","category":"Games","color":"#112233","icon":null,"banner":"/b","screenshots":["/s"],"releases":[${releases.joinToString()}]}]}""")

    @Test fun readsTheList() {
        val a = app(release(2), release(1)).single()
        assertEquals(2L, a.latest.versionCode); assertNull(a.icon); assertEquals("/b", a.banner); assertEquals(listOf("/s"), a.screenshots)
    }
    @Test fun skipsAppsWithoutReleases() = assertEquals(0, app().size)
    @Test fun knowsWhatToOffer() {
        val a = app(release(2)).single()
        fun has(code: Long) = Installed(code, "", 0)
        assertEquals(Status.NotInstalled, statusOf(a, null, 36))
        assertEquals(Status.UpdateReady, statusOf(a, has(1), 36))
        assertEquals(Status.UpToDate, statusOf(a, has(2), 36))
        assertEquals(Status.UpToDate, statusOf(a, has(3), 36))
        val newer = app(release(2, 36)).single()
        assertEquals(Status.NeedsNewerAndroid, statusOf(newer, null, 30))
        assertEquals(Status.UpToDate, statusOf(newer, has(1), 30)) // an update this phone can't run is not offered
    }
    @Test fun searches() {
        val a = app(release(1))
        assertEquals(1, search(a, " FALLING stack").size); assertEquals(0, search(a, "clip").size); assertEquals(1, search(a, "").size)
    }
    @Test fun writesSizesAndVersions() {
        assertEquals("18 MB", sizeText(18_000_000)); assertEquals("1.5 MB", sizeText(1_500_000))
        assertEquals("8", androidName(26)); assertEquals("12", androidName(32)); assertEquals("13", androidName(33)); assertEquals("17", androidName(37))
    }
}
