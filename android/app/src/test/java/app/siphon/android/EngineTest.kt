package app.siphon.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class EngineTest {
    private val video = MediaInfo("t", "YouTube", "Video", engineJson = "{\"_type\": \"video\"}")
    private fun options(info: MediaInfo?, subtitles: Boolean = false) = DownloadOptions(Engine.MP4, 0, 0, subtitles, false, null, info = info)

    @Test fun partsCoverEveryByteOnce() {
        val r = Engine.splitRanges(103, 5)
        assertEquals(0L, r.first().first); assertEquals(102L, r.last().last)
        for (i in 1 until r.size) assertEquals(r[i - 1].last + 1, r[i].first)
    }

    @Test fun reusesOnlySingleItemsWithoutSubtitles() {
        assertTrue(Engine.canReuse(options(video)))
        assertFalse(Engine.canReuse(options(video, subtitles = true)))
        assertFalse(Engine.canReuse(options(video.copy(count = 3))))
        assertFalse(Engine.canReuse(options(video.copy(engineJson = null))))
        assertFalse(Engine.canReuse(options(video.copy(engineJson = "{\"_type\": \"playlist\"}"))))
    }

    @Test fun savedInfoReplacesTheLink() {
        val a = Engine.arguments(options(video), File("out"), File("i.json"))
        assertEquals("--load-info-json", a[a.size - 2]); assertFalse(a.contains("--"))
        assertEquals("--", Engine.arguments(options(video), File("out")).last())
        assertEquals("8", a[a.indexOf("--concurrent-fragments") + 1])
    }
}
