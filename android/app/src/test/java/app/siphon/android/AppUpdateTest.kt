package app.siphon.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class AppUpdateTest {
    @Test fun newerVersions() {
        assertTrue(AppUpdate.isNewer("1.0.2", "1.0.1"))
        assertTrue(AppUpdate.isNewer("v1.1", "1.0.9"))
        assertTrue(AppUpdate.isNewer("1.10", "1.9"))
        assertTrue(AppUpdate.isNewer("2.0", "1.9.9"))
        assertTrue(AppUpdate.isNewer("1.0.1", "1.0"))
    }

    @Test fun sameOrOlderVersions() {
        assertFalse(AppUpdate.isNewer("1.0.1", "1.0.1"))
        assertFalse(AppUpdate.isNewer("1.0", "1.0.0"))
        assertFalse(AppUpdate.isNewer("1.0", "1.0.1"))
        assertFalse(AppUpdate.isNewer("v1.0.1", "1.0.2"))
        assertFalse(AppUpdate.isNewer("nonsense", "1.0"))
    }

    @Test fun readsGitHubRelease() {
        val json = """{"tag_name":"v1.0.2","html_url":"https://github.com/otterdrew/siphon/releases/tag/v1.0.2",
            "assets":[{"name":"Siphon-1.0-Windows.zip","browser_download_url":"https://x/zip"},
                      {"name":"Siphon-Android.apk","browser_download_url":"https://x/apk"}]}"""
        val r = AppUpdate.parse(json)
        assertEquals("1.0.2", r.version)
        assertEquals("https://github.com/otterdrew/siphon/releases/tag/v1.0.2", r.pageUrl)
        assertEquals("https://x/apk", r.apkUrl)
    }

    @Test fun releaseWithoutApk() {
        val r = AppUpdate.parse("""{"tag_name":"v2.0","html_url":"https://p","assets":[]}""")
        assertEquals("2.0", r.version); assertNull(r.apkUrl)
    }
}
