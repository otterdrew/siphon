package app.siphon.android

import android.net.Uri
import android.text.Html
import com.yausername.youtubedl_android.YoutubeDL
import com.yausername.youtubedl_android.YoutubeDLException
import com.yausername.youtubedl_android.YoutubeDLRequest
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.io.RandomAccessFile
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.net.URLDecoder
import java.util.Locale
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong
import kotlin.coroutines.coroutineContext
import kotlin.math.max
import kotlin.math.min

/** A message meant for the person using the app (already friendly). */
class SiphonException(message: String) : Exception(message)

data class MediaInfo(
    val title: String,
    val platform: String,
    val kind: String,
    val duration: Double = 0.0,
    val thumbnail: String? = null,
    val uploader: String = "",
    val count: Int = 1,
    val direct: Boolean = false,
    val directUrl: String? = null,
    /** Address the engine should use when it differs from the pasted link (a Vimeo player link). */
    val sourceUrl: String? = null,
    val size: Long = -1,
    /** What the engine said about this link, so the download doesn't have to read the page a second time. */
    val engineJson: String? = null,
) {
    val label: String get() = "$platform · $kind" + if (count > 1) " ×$count" else ""
}

/** What to make. Format index into [Engine.FORMATS]. */
data class DownloadOptions(
    val format: Int,
    val quality: Int,
    val mp3Quality: Int,
    val subtitles: Boolean,
    val thumbnail: Boolean,
    val cookies: File?,
    val auto: Boolean = false,
    val info: MediaInfo? = null,
)

sealed class EngineEvent {
    data class Title(val text: String) : EngineEvent()
    data class Progress(val percent: Double, val text: String) : EngineEvent()
    data class Phase(val text: String) : EngineEvent()
    data class Log(val text: String) : EngineEvent()
}

object Engine {
    // 0 is Auto, 1-4 are video, 5 and up are audio. Nothing is re-encoded on the phone except audio extraction.
    const val AUTO = 0; const val MP4 = 1; const val MKV = 2; const val WEBM = 3; const val MOV = 4
    const val MP3 = 5; const val M4A = 6; const val OPUS = 7; const val OGG = 8; const val FLAC = 9; const val WAV = 10
    val FORMATS = listOf("Auto", "MP4 video", "MKV video", "WEBM video", "MOV video", "MP3 audio", "M4A audio", "OPUS audio", "OGG audio", "FLAC audio", "WAV audio")
    val FORMAT_SHORT = listOf("Auto", "MP4", "MKV", "WEBM", "MOV", "MP3", "M4A", "OPUS", "OGG", "FLAC", "WAV")
    fun isAudio(format: Int) = format >= MP3
    /** MP3 and OGG are always encoded, so their bitrate can be chosen. */
    fun hasBitrate(format: Int) = format == MP3 || format == OGG || format == AUTO
    val QUALITY_NAMES = listOf("Best available", "8K / 4320p", "4K / 2160p", "2K / 1440p", "Full HD / 1080p", "HD / 720p", "SD / 480p", "360p", "240p", "144p")
    val QUALITY_SHORT = listOf("Best", "8K", "4K", "1440p", "1080p", "720p", "480p", "360p", "240p", "144p")
    val HEIGHTS = intArrayOf(0, 4320, 2160, 1440, 1080, 720, 480, 360, 240, 144)
    val MP3_QUALITY = listOf("Best / variable bitrate", "320 kbps", "192 kbps", "128 kbps")
    private val MP3_ARGS = listOf("0", "320K", "192K", "128K")
    private val OGG_ARGS = listOf("0", "256K", "192K", "128K")

    fun describe(format: Int): String = when (format) {
        AUTO -> "Audio is saved as MP3, video as MP4, and images or files exactly as they are."
        MP4 -> "The site's best video as is, in an MP4. Never re-encoded, so it's fast. 1440p and 4K are usually VP9."
        MKV -> "Original streams in MKV. Never re-encoded; some players need VLC."
        WEBM -> "Original VP9/AV1 and Opus streams in WebM when the site has them; otherwise saved as MKV. Never re-encoded."
        MOV -> "Original H.264 and AAC streams in a QuickTime .mov, for iPhone and Mac editing apps. Never re-encoded."
        MP3 -> "Audio only, as MP3. Plays everywhere. Resolution does not apply."
        M4A -> "Audio only, as M4A (AAC). Usually saved without re-encoding, so it's fast."
        OPUS -> "Audio only, as Opus. Small files that sound great; YouTube audio is Opus already, so it's fast."
        OGG -> "Audio only, as Ogg Vorbis. An open format games and Linux apps like. The audio is re-encoded."
        FLAC -> "Lossless FLAC. Saves the source exactly, but can't restore detail a compressed source never had."
        else -> "Uncompressed WAV. Large files; converting compressed audio cannot restore lost detail."
    }

    private val VIDEO_EXT = setOf("mp4", "m4v", "webm", "mov", "mkv", "avi", "wmv", "flv", "ts", "m2ts", "3gp", "mpg", "mpeg")
    private val AUDIO_EXT = setOf("mp3", "m4a", "aac", "wav", "flac", "ogg", "oga", "opus", "aiff", "aif", "wma", "alac")
    private val IMAGE_EXT = setOf("jpg", "jpeg", "png", "gif", "webp", "avif", "bmp", "tif", "tiff", "heic", "svg")
    private val FILE_EXT = setOf("zip", "rar", "7z", "tar", "gz", "pdf", "psd", "clip", "kra", "blend", "fbx", "obj", "glb", "gltf", "stl", "rbxm", "rbxl", "txt", "json", "exe", "msi", "apk", "iso", "srt", "vtt", "ttf", "otf", "docx", "xlsx", "pptx", "csv")

    // ---------- Links ----------
    fun validUrl(value: String?): Boolean {
        if (value.isNullOrBlank() || value.any { it.isWhitespace() }) return false
        return try {
            val u = URI(value)
            (u.scheme == "https" || u.scheme == "http") && !u.host.isNullOrBlank() && u.host.contains('.') && u.userInfo == null
        } catch (_: Exception) { false }
    }

    /** Accepts links pasted without a scheme (youtube.com/..., www.tiktok.com/...). */
    fun normalize(raw: String): String {
        var v = raw.trim().trim('<', '>', '"', '\'')
        if (v.isNotEmpty() && !v.contains("://") && Regex("^(www\\.)?[a-z0-9-]+(\\.[a-z0-9-]+)+(/|$)", RegexOption.IGNORE_CASE).containsMatchIn(v)) v = "https://$v"
        return v
    }

    private val LINK = Regex("https?://[^\\s<>\"'«»“”]+", RegexOption.IGNORE_CASE)

    /** Pulls every link out of typed or shared text ("Watch this! https://youtu.be/x via TikTok"). */
    fun extractLinks(text: String): List<String> {
        val found = LINK.findAll(text).map { it.value.trimEnd('.', ',', ')', ']', '!', '?', ';') }.toMutableList()
        if (found.isEmpty()) text.split(Regex("\\s+")).map { normalize(it) }.filter { validUrl(it) }.forEach { found.add(it) }
        return found.filter { validUrl(it) }.distinct()
    }

    private fun host(url: String): String = try { URI(url).host?.lowercase(Locale.ROOT) ?: "" } catch (_: Exception) { "" }
    private fun hostIs(host: String, domain: String) = host == domain || host.endsWith(".$domain")

    private val SITES = listOf(
        listOf("YouTube Music", "music.youtube.com"), listOf("YouTube", "youtube.com", "youtu.be", "youtube-nocookie.com"),
        listOf("SoundCloud", "soundcloud.com", "snd.sc"), listOf("Vimeo", "vimeo.com"), listOf("Dailymotion", "dailymotion.com", "dai.ly"),
        listOf("Twitch", "twitch.tv"), listOf("Rumble", "rumble.com"), listOf("Bilibili", "bilibili.com", "bilibili.tv", "b23.tv"),
        listOf("VK Video", "vk.com", "vk.ru", "vkvideo.ru"), listOf("X", "x.com", "twitter.com", "t.co", "fxtwitter.com", "vxtwitter.com", "fixupx.com"),
        listOf("Facebook", "facebook.com", "fb.watch", "fb.com"), listOf("Instagram", "instagram.com", "instagr.am"), listOf("Threads", "threads.net", "threads.com"),
        listOf("TikTok", "tiktok.com"), listOf("Reddit", "reddit.com", "redd.it"), listOf("Pinterest", "pinterest.com", "pin.it"), listOf("Tumblr", "tumblr.com"),
        listOf("Bandcamp", "bandcamp.com"), listOf("Mixcloud", "mixcloud.com"), listOf("Discord", "discord.com", "discordapp.com", "discordapp.net", "discord.gg"),
        listOf("Spotify", "spotify.com", "spotify.link"), listOf("Streamable", "streamable.com"), listOf("Imgur", "imgur.com"), listOf("Kick", "kick.com"),
        listOf("Bluesky", "bsky.app"), listOf("Internet Archive", "archive.org"), listOf("Niconico", "nicovideo.jp"), listOf("OK.ru", "ok.ru"),
        listOf("Telegram", "t.me"), listOf("Google Drive", "drive.google.com"), listOf("Dropbox", "dropbox.com"), listOf("Catbox", "catbox.moe"),
    )

    fun platformFromUrl(url: String): String {
        if (!validUrl(url)) return "Link"
        val h = host(url)
        for (s in SITES) for (i in 1 until s.size) if (hostIs(h, s[i])) return s[0]
        if (Regex("(^|\\.)pinterest\\.[a-z.]{2,8}$").containsMatchIn(h)) return "Pinterest"
        return h.removePrefix("www.")
    }

    /** Stops links that cannot work, with an explanation of what to do instead. */
    fun precheck(url: String) {
        val h = host(url); val path = try { URI(url).path?.lowercase(Locale.ROOT) ?: "" } catch (_: Exception) { "" }
        if (listOf("spotify.com", "spotify.link", "music.apple.com", "tidal.com", "deezer.com", "music.amazon.com").any { hostIs(h, it) })
            throw SiphonException("Music streaming services lock their audio with DRM, so it can't be downloaded. Share the same song from YouTube, SoundCloud or Bandcamp instead.")
        if (listOf("netflix.com", "disneyplus.com", "primevideo.com", "hulu.com", "max.com", "crunchyroll.com").any { hostIs(h, it) })
            throw SiphonException("This streaming service is DRM-protected, so it can't be downloaded.")
        if (((hostIs(h, "discord.com") || hostIs(h, "discordapp.com")) && (path.startsWith("/channels/") || path.startsWith("/invite/"))) || hostIs(h, "discord.gg"))
            throw SiphonException("Discord message links need your Discord login. In Discord, long-press the video or file, tap Copy Media Link, and paste that cdn.discordapp.com link here.")
    }

    private fun extension(url: String): String = try {
        val p = URI(url).path ?: ""; val name = p.substringAfterLast('/'); if (name.contains('.')) name.substringAfterLast('.').lowercase(Locale.ROOT) else ""
    } catch (_: Exception) { "" }

    fun kindFromExtension(ext: String): String? = when (ext) {
        in VIDEO_EXT -> "Video"; in AUDIO_EXT -> "Audio"; in IMAGE_EXT -> "Image"; in FILE_EXT -> "File"; else -> null
    }

    fun isDirectFile(url: String): Boolean {
        if (!validUrl(url)) return false
        val h = host(url); val path = try { URI(url).path ?: "" } catch (_: Exception) { "" }
        if ((hostIs(h, "discordapp.com") || hostIs(h, "discordapp.net")) && path.startsWith("/attachments/")) return true
        return kindFromExtension(extension(url)) != null
    }

    private fun kindFromContentType(ct: String?, url: String): String {
        val c = (ct ?: "").lowercase(Locale.ROOT)
        if (c.startsWith("video/") || c.contains("mpegurl")) return "Video"
        if (c.startsWith("audio/")) return "Audio"
        if (c.startsWith("image/")) return "Image"
        return kindFromExtension(extension(url)) ?: "File"
    }

    // ---------- yt-dlp metadata ----------
    private fun JSONObject.str(key: String): String = if (has(key) && !isNull(key)) opt(key)?.toString() ?: "" else ""

    private fun bestThumbnail(data: JSONObject?): String? {
        if (data == null) return null
        var best: String? = null
        data.optJSONArray("thumbnails")?.let { arr ->
            for (i in 0 until arr.length()) {
                val u = arr.optJSONObject(i)?.str("url") ?: continue
                if (u.startsWith("http") && !u.contains(".webp") && !u.contains("/vi_webp/")) best = u
            }
        }
        val single = data.str("thumbnail")
        if (best == null && single.startsWith("http") && !single.contains(".webp")) best = single
        val id = data.str("id")
        if (best == null && data.str("extractor").startsWith("youtube") && id.length == 11) best = "https://i.ytimg.com/vi/$id/hqdefault.jpg"
        return best
    }

    fun parseMedia(json: String, url: String): MediaInfo {
        val data = JSONObject(json)
        val extractor = data.str("extractor").lowercase(Locale.ROOT); val key = data.str("extractor_key")
        val entries: JSONArray? = data.optJSONArray("entries")
        val first: JSONObject? = entries?.let { e -> (0 until e.length()).asSequence().mapNotNull { e.optJSONObject(it) }.firstOrNull() }
        var count = 1
        if (first != null || data.str("_type") == "playlist") {
            val total = data.str("playlist_count").toIntOrNull() ?: 0
            if (Regex("Tab|Playlist|Set$|User|Channel|Album|Profile|Search|Favorites|Likes|Feed|Collection|Mix|Discography|Artist", RegexOption.IGNORE_CASE).containsMatchIn(key) || total > 30)
                throw SiphonException("That's a whole playlist, album or profile" + (if (total > 0) " ($total items)" else "") + ". Share a link to one video or track.")
            if (first == null) throw SiphonException("This post has no downloadable media.")
            count = max(1, total)
        }
        val main = first ?: data
        var platform = platformFromUrl(url)
        if (platform == "Link" || platform.contains(".")) {
            platform = when {
                extractor.startsWith("soundcloud") -> "SoundCloud"
                extractor.startsWith("youtube") -> "YouTube"
                key.isNotEmpty() && key != "Generic" -> key
                else -> platform
            }
        }
        var video = false; var audio = false
        fun classify(f: JSONObject) {
            val vc = f.str("vcodec"); val ac = f.str("acodec"); val ext = f.str("ext").lowercase(Locale.ROOT)
            val h = f.optDouble("height", 0.0).let { if (it.isNaN()) 0.0 else it }; val w = f.optDouble("width", 0.0).let { if (it.isNaN()) 0.0 else it }
            if ((vc.isNotEmpty() && vc != "none") || h > 0 || w > 0) video = true
            if ((ac.isNotEmpty() && ac != "none") || ext in AUDIO_EXT) audio = true
        }
        classify(main)
        main.optJSONArray("formats")?.let { arr ->
            for (i in 0 until arr.length()) {
                val f = arr.optJSONObject(i) ?: continue
                if (f.str("format_note").lowercase(Locale.ROOT) != "storyboard" && f.str("ext") != "mhtml") classify(f)
            }
        }
        if (extractor.startsWith("soundcloud") || extractor.startsWith("bandcamp") || extractor.startsWith("mixcloud")) { audio = true; if (!extractor.startsWith("bandcamp:weekly")) video = false }
        val duration = main.optDouble("duration", 0.0).let { if (it.isNaN()) 0.0 else it }
        val title = data.str("title").ifEmpty { main.str("title") }
        val uploader = main.str("uploader").ifEmpty { main.str("channel") }
        return MediaInfo(
            title = title.ifEmpty { platform }, platform = platform, kind = if (video) "Video" else if (audio) "Audio" else "Unknown",
            duration = duration, thumbnail = bestThumbnail(main) ?: bestThumbnail(data), uploader = uploader, count = count,
        )
    }

    // ---------- Plain HTTP: direct files and page scanning ----------
    private const val BROWSER_AGENT = "Mozilla/5.0 (Linux; Android 14; SM-S921B) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36"

    class WebFailure(val code: Int, message: String) : Exception(message)

    private fun open(url: String, method: String, accept: String = "*/*"): HttpURLConnection {
        var current = url
        repeat(10) {
            val c = URL(current).openConnection() as HttpURLConnection
            c.requestMethod = method; c.instanceFollowRedirects = false
            c.connectTimeout = 30000; c.readTimeout = 60000
            c.setRequestProperty("User-Agent", BROWSER_AGENT); c.setRequestProperty("Accept", accept)
            c.setRequestProperty("Accept-Language", "en-US,en;q=0.9")
            val code = try { c.responseCode } catch (e: Exception) { c.disconnect(); throw WebFailure(0, "Could not reach the site. ${e.message ?: ""}".trim()) }
            if (code in 300..399) {
                val loc = c.getHeaderField("Location"); c.disconnect()
                if (loc.isNullOrBlank()) throw WebFailure(code, "The site answered HTTP $code.")
                current = URL(URL(current), loc).toString(); return@repeat
            }
            if (code >= 400) { c.disconnect(); throw WebFailure(code, "The site answered HTTP $code.") }
            return c
        }
        throw WebFailure(0, "Too many redirects.")
    }

    private val TYPE_EXT = mapOf(
        "video/mp4" to ".mp4", "video/webm" to ".webm", "video/quicktime" to ".mov", "audio/mpeg" to ".mp3", "audio/mp4" to ".m4a", "audio/ogg" to ".ogg",
        "audio/wav" to ".wav", "audio/x-wav" to ".wav", "audio/flac" to ".flac", "image/jpeg" to ".jpg", "image/png" to ".png", "image/gif" to ".gif",
        "image/webp" to ".webp", "image/avif" to ".avif", "application/zip" to ".zip", "application/pdf" to ".pdf",
    )

    fun safeName(raw: String?, contentType: String?): String {
        var name = (raw ?: "").trim()
        for (c in "\\/:*?\"<>|\u0000") name = name.replace(c, '_')
        name = name.trim(' ', '.').ifEmpty { "download" }
        val dot = name.lastIndexOf('.')
        var ext = if (dot > 0) name.substring(dot) else ""; var stem = if (dot > 0) name.substring(0, dot) else name
        val ct = (contentType ?: "").substringBefore(';').trim().lowercase(Locale.ROOT)
        if ((ext.isEmpty() || ext.length > 6) && TYPE_EXT.containsKey(ct)) { stem = name; ext = TYPE_EXT.getValue(ct) }
        if (stem.length > 120) stem = stem.substring(0, 120).trim()
        return stem.ifEmpty { "download" } + ext
    }

    private fun lastSegment(path: String?): String? = path?.substringAfterLast('/')?.takeIf { it.isNotBlank() }?.let { try { URLDecoder.decode(it, "UTF-8") } catch (_: Exception) { it } }

    private fun fileNameFor(c: HttpURLConnection, url: String): String {
        val cd = c.getHeaderField("Content-Disposition"); var name: String? = null
        if (!cd.isNullOrEmpty()) {
            Regex("filename\\*\\s*=\\s*[\\w-]*'[^']*'([^;]+)", RegexOption.IGNORE_CASE).find(cd)?.let { m -> name = try { URLDecoder.decode(m.groupValues[1].trim('"', ' '), "UTF-8") } catch (_: Exception) { null } }
            if (name.isNullOrBlank()) Regex("filename\\s*=\\s*\"?([^\";]+)\"?", RegexOption.IGNORE_CASE).find(cd)?.let { name = it.groupValues[1].trim() }
        }
        if (name.isNullOrBlank()) name = lastSegment(try { URI(url).path } catch (_: Exception) { null })
        if (name.isNullOrBlank()) name = lastSegment(c.url?.path)
        return safeName(name, c.contentType)
    }

    private fun directInfo(url: String, c: HttpURLConnection): MediaInfo {
        val name = fileNameFor(c, url); val kind = kindFromContentType(c.contentType, name)
        return MediaInfo(title = name, platform = platformFromUrl(url), kind = kind, direct = true, directUrl = url, size = c.contentLengthLong, thumbnail = if (kind == "Image") url else null)
    }

    private fun probeDirect(url: String): MediaInfo? {
        var c: HttpURLConnection? = null
        try { c = open(url, "HEAD") } catch (e: WebFailure) { if (e.code == 404 || e.code == 410) throw e }
        if (c == null) c = open(url, "GET")
        try {
            if ((c.contentType ?: "").lowercase(Locale.ROOT).contains("text/html")) return null
            return directInfo(url, c)
        } finally { c.disconnect() }
    }

    private fun uniqueFile(dir: File, name: String): File {
        var f = File(dir, name); if (!f.exists()) return f
        val dot = name.lastIndexOf('.'); val stem = if (dot > 0) name.substring(0, dot) else name; val ext = if (dot > 0) name.substring(dot) else ""
        var i = 2; while (true) { f = File(dir, "$stem ($i)$ext"); if (!f.exists()) return f; i++ }
    }

    /** Saves a plain file link into [folder], reporting progress. */
    suspend fun directDownload(url: String, folder: File, output: (EngineEvent) -> Unit): File = withContext(Dispatchers.IO) {
        folder.mkdirs()
        val c = open(url, "GET")
        try {
            val target = uniqueFile(folder, fileNameFor(c, url)); val part = File(target.path + ".part")
            val total = c.contentLengthLong; var done = 0L; var lastBytes = 0L; var lastTick = System.currentTimeMillis()
            output(EngineEvent.Title(target.name))
            try {
                if (total >= SPLIT_FROM && c.getHeaderField("Accept-Ranges")?.contains("bytes", true) == true && c.contentEncoding.isNullOrEmpty()) {
                    if (fetchInParts(c.url.toString(), part, total, output)) {
                        if (!part.renameTo(target)) throw SiphonException("Couldn't save the file.")
                        output(progressEvent(total.toDouble(), total.toDouble(), 0.0, 0.0)); return@withContext target
                    }
                    lastTick = System.currentTimeMillis()
                }
                c.inputStream.use { input -> FileOutputStream(part).use { out ->
                    val buf = ByteArray(1 shl 16)
                    while (true) {
                        coroutineContext.ensureActive()
                        val n = input.read(buf); if (n <= 0) break
                        out.write(buf, 0, n); done += n
                        val now = System.currentTimeMillis()
                        if (now - lastTick >= 300) {
                            val speed = (done - lastBytes) * 1000.0 / max(1, now - lastTick); lastBytes = done; lastTick = now
                            output(progressEvent(done.toDouble(), total.toDouble(), speed, if (speed > 0 && total > 0) (total - done) / speed else 0.0))
                        }
                    }
                } }
                if (done == 0L) throw SiphonException("The server sent an empty file.")
                if (total > 0 && done < total) throw SiphonException("The download was cut off before it finished. Try again.")
                if (!part.renameTo(target)) throw SiphonException("Couldn't save the file.")
                output(progressEvent(done.toDouble(), done.toDouble(), 0.0, 0.0))
                target
            } finally { if (part.exists()) part.delete() }
        } finally { c.disconnect() }
    }

    /** Big plain files are fetched in several parts at once, because many hosts limit the speed of each connection. */
    private const val SPLIT_FROM = 12L shl 20
    private const val PARTS = 5

    fun splitRanges(total: Long, parts: Int): List<LongRange> { val size = total / parts; return (0 until parts).map { it * size..(if (it == parts - 1) total - 1 else (it + 1) * size - 1) } }

    private suspend fun fetchInParts(url: String, part: File, total: Long, output: (EngineEvent) -> Unit): Boolean = try {
        coroutineScope {
            RandomAccessFile(part, "rw").use { it.setLength(total) }
            val done = AtomicLong(); val lastTick = AtomicLong(System.currentTimeMillis()); val lastBytes = AtomicLong()
            splitRanges(total, PARTS).map { range -> async(Dispatchers.IO) {
                val c = URL(url).openConnection() as HttpURLConnection
                try {
                    c.connectTimeout = 30000; c.readTimeout = 60000
                    c.setRequestProperty("User-Agent", BROWSER_AGENT); c.setRequestProperty("Accept-Encoding", "identity"); c.setRequestProperty("Range", "bytes=${range.first}-${range.last}")
                    if (c.responseCode != 206 || c.getHeaderField("Content-Range")?.startsWith("bytes ${range.first}-") != true) throw IOException("The server ignored the range.")
                    RandomAccessFile(part, "rw").use { out -> c.inputStream.use { input ->
                        out.seek(range.first); var left = range.last - range.first + 1; val buf = ByteArray(1 shl 16)
                        while (left > 0) {
                            ensureActive()
                            val n = input.read(buf, 0, min(buf.size.toLong(), left).toInt()); if (n <= 0) throw IOException("The connection closed early.")
                            out.write(buf, 0, n); left -= n; val all = done.addAndGet(n.toLong())
                            val now = System.currentTimeMillis(); val then = lastTick.get()
                            if (now - then >= 300 && lastTick.compareAndSet(then, now)) {
                                val speed = (all - lastBytes.getAndSet(all)) * 1000.0 / (now - then)
                                output(progressEvent(all.toDouble(), total.toDouble(), speed, if (speed > 0) (total - all) / speed else 0.0))
                            }
                        }
                    } }
                } finally { c.disconnect() }
            } }.awaitAll()
            done.get() == total
        }
    } catch (e: CancellationException) { throw e } catch (_: Exception) { false }

    private fun attr(tag: String, name: String): String? {
        val m = Regex("\\b$name\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s>]+))", RegexOption.IGNORE_CASE).find(tag) ?: return null
        val v = m.groups[1]?.value ?: m.groups[2]?.value ?: m.groups[3]?.value ?: return null
        return Html.fromHtml(v, Html.FROM_HTML_MODE_LEGACY).toString()
    }

    private fun absolute(page: URI, value: String?): String? {
        if (value.isNullOrBlank()) return null
        return try { val u = page.resolve(value.trim()); if (u.scheme == "http" || u.scheme == "https") u.toString() else null } catch (_: Exception) { null }
    }

    /** Finds the best video, audio or image on an ordinary web page (Open Graph tags, video tags, linked media files). */
    fun parsePage(html: String, page: URI): MediaInfo? {
        val meta = HashMap<String, String>()
        Regex("<meta\\b[^>]*>", RegexOption.IGNORE_CASE).findAll(html).forEach { m ->
            val k = attr(m.value, "property") ?: attr(m.value, "name") ?: attr(m.value, "itemprop"); val c = attr(m.value, "content")
            if (k != null && c != null && !meta.containsKey(k.lowercase(Locale.ROOT))) meta[k.lowercase(Locale.ROOT)] = c
        }
        fun get(vararg keys: String): String? = keys.firstNotNullOfOrNull { meta[it]?.trim()?.takeIf { v -> v.isNotEmpty() } }
        var title = get("og:title", "twitter:title")
        if (title == null) Regex("<title[^>]*>([^<]{1,300})</title>", RegexOption.IGNORE_CASE).find(html)?.let { title = Html.fromHtml(it.groupValues[1], Html.FROM_HTML_MODE_LEGACY).toString().trim() }
        val image = absolute(page, get("og:image:secure_url", "og:image", "twitter:image", "twitter:image:src"))
        var found: String? = null; var kind: String? = null
        val videoType = (get("og:video:type") ?: "").lowercase(Locale.ROOT)
        for (k in listOf("og:video:secure_url", "og:video:url", "og:video", "twitter:player:stream")) {
            val v = absolute(page, get(k)) ?: continue; val kk = kindFromExtension(extension(v))
            if (kk == "Video" || kk == "Audio" || (videoType.startsWith("video/") && k != "twitter:player:stream") || k == "twitter:player:stream") { found = v; kind = kk ?: "Video"; break }
        }
        if (found == null) absolute(page, get("og:audio:secure_url", "og:audio:url", "og:audio"))?.let { found = it; kind = "Audio" }
        if (found == null) for (m in Regex("<(?:video|audio|source)\\b[^>]*>", RegexOption.IGNORE_CASE).findAll(html)) {
            val v = absolute(page, attr(m.value, "src")) ?: continue
            val kk = kindFromExtension(extension(v))
            if (kk == "Video" || kk == "Audio" || kk == null) { found = v; kind = kk ?: if (m.value.startsWith("<audio", true)) "Audio" else "Video"; break }
        }
        if (found == null) Regex("https?://[^\"'\\s<>\\\\]+?\\.(?:mp4|webm|m4v|mov|mp3|m4a|ogg|opus|wav|flac)(?:\\?[^\"'\\s<>\\\\]*)?", RegexOption.IGNORE_CASE)
            .find(html.replace("\\/", "/"))?.let { found = Html.fromHtml(it.value, Html.FROM_HTML_MODE_LEGACY).toString(); kind = kindFromExtension(extension(found!!)) ?: "Video" }
        if (found == null && image != null) { found = image; kind = "Image" }
        val f = found ?: return null
        return MediaInfo(title = title?.takeIf { it.isNotBlank() } ?: (page.host ?: "Link"), platform = platformFromUrl(page.toString()), kind = kind ?: "Video", direct = true, directUrl = f, thumbnail = image)
    }

    private fun pageScan(url: String): MediaInfo? {
        val c = open(url, "GET", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8")
        try {
            if (!(c.contentType ?: "").lowercase(Locale.ROOT).contains("html")) return directInfo(url, c)
            val buf = ByteArrayOutputStream(); val chunk = ByteArray(1 shl 15)
            c.inputStream.use { s -> while (buf.size() < (4 shl 20)) { val n = s.read(chunk); if (n <= 0) break; buf.write(chunk, 0, n) } }
            return parsePage(buf.toString("UTF-8"), URI(c.url.toString()))
        } finally { c.disconnect() }
    }

    // ---------- Friendly errors ----------
    private fun needsLogin(e: String?) = Regex("sign in|log ?in|logged|cookies|authenticat|private|age.restrict|confirm your age|not a bot|members.only|NSFW|rate.?limit|429", RegexOption.IGNORE_CASE).containsMatchIn(e ?: "")
    private fun noMediaFound(e: String?) = Regex("Unsupported URL|No video|no media|There's no video|Unable to extract|No video formats|not a video|does not contain|No formats found|no downloadable", RegexOption.IGNORE_CASE).containsMatchIn(e ?: "")

    fun friendly(raw: String?, url: String, signedIn: Boolean): String {
        val error = (raw ?: "").trim(); val platform = platformFromUrl(url)
        if (Regex("DRM", RegexOption.IGNORE_CASE).containsMatchIn(error)) return "This media is DRM-protected, so it can't be downloaded."
        if (needsLogin(error)) return "$platform wants you signed in for this one. " +
            if (!signedIn) "Open Settings → Signed-in downloads, sign in to $platform, then tap Retry." else "Check you're still signed in to $platform in Settings, then retry."
        if (Regex("\\b(404|410)\\b|not found|no longer available|has been removed|deleted", RegexOption.IGNORE_CASE).containsMatchIn(error))
            return if (platform == "Discord") "That Discord link has expired. Copy a fresh link from Discord and share it again." else "The post seems to be gone (deleted, removed or the link is wrong)."
        if (Regex("\\b412\\b|IP address is blocked|data center IP", RegexOption.IGNORE_CASE).containsMatchIn(error))
            return "$platform is blocking downloads from your connection right now. Turn off any VPN, switch between Wi-Fi and mobile data, update the engine in Settings, or try later."
        if (Regex("\\b403\\b|forbidden", RegexOption.IGNORE_CASE).containsMatchIn(error))
            return if (platform == "Discord") "Discord refused the link. Attachment links expire after about a day; copy a fresh one." else "The site refused the download (403). Try signing in via Settings → Signed-in downloads, or update the engine."
        if (Regex("geo|not available in your (country|location)", RegexOption.IGNORE_CASE).containsMatchIn(error)) return "This media isn't available in your country."
        if (noMediaFound(error)) return "Couldn't find a video, song or image on that page."
        if (Regex("Unable to resolve host|Failed to resolve|Network is unreachable|No address associated|timed out", RegexOption.IGNORE_CASE).containsMatchIn(error)) return "No internet connection, or the site didn't answer. Check your connection and retry."
        return error.lineSequence().firstOrNull { it.isNotBlank() }?.take(300) ?: "Download failed. Open Activity for details."
    }

    /** Some sites block their normal page but allow their embed player. */
    fun alternateUrl(url: String): String? {
        if (!validUrl(url)) return null
        val u = URI(url); val h = (u.host ?: "").lowercase(Locale.ROOT)
        if (hostIs(h, "vimeo.com") && !h.startsWith("player.")) {
            val m = Regex("^/(?:channels/[^/]+/|groups/[^/]+/videos/)?(\\d+)(?:/([0-9a-f]{6,}))?/?$").find(u.path ?: "") ?: return null
            return "https://player.vimeo.com/video/${m.groupValues[1]}" + (m.groups[2]?.let { "?h=${it.value}" } ?: "")
        }
        return null
    }

    // ---------- Running yt-dlp ----------
    private val seq = AtomicInteger()
    var cacheDir: File? = null

    /** Runs yt-dlp; cancelling the coroutine kills the process. */
    suspend fun run(args: List<String>, url: String?, onLine: (String) -> Unit = {}): String = coroutineScope {
        val id = "siphon-${seq.incrementAndGet()}"
        val req = if (url == null) YoutubeDLRequest(emptyList<String>()) else YoutubeDLRequest(url)
        cacheDir?.let { req.addOption("--cache-dir", it.absolutePath) }
        req.addCommands(args)
        val watcher = launch { try { awaitCancellation() } finally { YoutubeDL.destroyProcessById(id) } }
        try {
            withContext(Dispatchers.IO) {
                try { YoutubeDL.execute(req, id) { _, _, line -> onLine(line) }.out }
                catch (e: YoutubeDL.CanceledException) { throw CancellationException("Stopped") }
            }
        } finally { watcher.cancel() }
    }

    private fun errorText(e: Throwable): String {
        val msg = e.message ?: e.cause?.message ?: ""
        val lines = msg.lines().filter { it.startsWith("ERROR:") }.map { it.removePrefix("ERROR:").trim() }
        return if (lines.isNotEmpty()) lines.take(2).joinToString(" ") else msg.lines().lastOrNull { it.isNotBlank() && !it.startsWith("WARNING") } ?: msg
    }

    private fun cookieArgs(o: File?): List<String> = if (o != null && o.exists()) listOf("--cookies", o.absolutePath) else emptyList()

    /** Returns json or throws with the engine's own error text. */
    private suspend fun readMetadata(url: String, cookies: File?): Result<String> {
        val a = listOf("--ignore-config", "--no-playlist", "--playlist-items", "1", "--skip-download", "--dump-single-json", "--no-colors",
            "--encoding", "utf-8", "--socket-timeout", "20", "--retries", "2", "--extractor-retries", "2") + cookieArgs(cookies) + "--"
        return try {
            val out = withTimeout(75_000) { run(a, url) }
            val json = out.lineSequence().firstOrNull { it.trimStart().startsWith("{") }
            if (json != null) Result.success(json) else Result.failure(Exception("Could not read this link."))
        } catch (e: TimeoutCancellationException) { Result.failure(Exception("Timed out while reading this link."))
        } catch (e: CancellationException) { throw e
        } catch (e: YoutubeDLException) { Result.failure(Exception(errorText(e)))
        } catch (e: Exception) { Result.failure(Exception(errorText(e))) }
    }

    suspend fun inspect(url: String, cookies: File?): MediaInfo {
        if (!validUrl(url)) throw SiphonException("Paste a full link, like https://youtube.com/watch?v=…")
        precheck(url)
        val signedIn = cookies != null
        if (isDirectFile(url)) {
            var directError: Exception? = null
            val direct = try { withContext(Dispatchers.IO) { probeDirect(url) } } catch (e: CancellationException) { throw e } catch (e: Exception) { directError = e; null }
            if (direct != null) return direct
            if (directError != null && platformFromUrl(url) == "Discord") throw SiphonException(friendly(directError.message, url, signedIn))
        }
        val first = readMetadata(url, cookies)
        first.getOrNull()?.let { return parseMedia(it, url).copy(engineJson = it) }
        val failure = first.exceptionOrNull()?.message ?: "Could not read this link."
        alternateUrl(url)?.let { alt ->
            readMetadata(alt, cookies).getOrNull()?.let { return parseMedia(it, url).copy(sourceUrl = alt, engineJson = it) }
        }
        if (!needsLogin(failure)) {
            val page = try { withContext(Dispatchers.IO) { pageScan(url) } } catch (e: CancellationException) { throw e } catch (_: Exception) { null }
            if (page != null && (page.kind != "Image" || noMediaFound(failure))) return page
        }
        throw SiphonException(friendly(failure, url, signedIn))
    }

    fun savesDirectly(o: DownloadOptions): Boolean {
        val i = o.info ?: return false
        return i.direct && (o.auto || i.kind == "Image" || i.kind == "File" || i.kind == "Unknown")
    }

    fun resolve(o: DownloadOptions, info: MediaInfo): DownloadOptions {
        var target = o.format; val auto = target == AUTO
        if (auto) target = if (info.kind == "Audio") MP3 else MP4
        else if (info.kind == "Audio" && !isAudio(target) && !info.direct) throw SiphonException("This link is audio only. Choose Auto or one of the audio formats.")
        return o.copy(format = target, auto = auto, info = info)
    }

    fun outputLabel(o: DownloadOptions): String = if (o.info?.direct == true && savesDirectly(o)) "Original file" else FORMAT_SHORT[o.format]

    /** Posts with several videos were only read in part, and some sites list subtitles only when asked, so those are read again. */
    fun canReuse(o: DownloadOptions): Boolean {
        val i = o.info ?: return false
        return !i.direct && !i.engineJson.isNullOrEmpty() && i.count == 1 && !o.subtitles && !i.engineJson.contains("\"_type\": \"playlist\"")
    }

    /** [infoFile]: link information saved by [inspect]; the engine then skips reading the page again. */
    fun arguments(o: DownloadOptions, folder: File, infoFile: File? = null): List<String> {
        val a = mutableListOf(
            "--ignore-config", "--no-playlist", "--playlist-items", "1:30", "--no-overwrites", "--continue", "--newline", "--progress", "--no-colors", "--no-quiet", "--no-simulate",
            "--encoding", "utf-8", "--windows-filenames", "--trim-filenames", "160", "--socket-timeout", "30", "--retries", "5", "--fragment-retries", "5", "--extractor-retries", "2",
            "--concurrent-fragments", "8", "--progress-delta", "0.4", "--no-mtime",
            "--paths", folder.absolutePath,
            "--output", if (isAudio(o.format)) "%(title).90B [%(id)s].%(ext)s" else "%(title).85B [%(id)s] [%(resolution)s].%(ext)s",
            "--print", "before_dl:CH_TITLE %(title)j", "--print", "after_move:CH_FILE %(filepath)j",
            "--progress-template", "download:CH_PROGRESS|%(progress.downloaded_bytes)s|%(progress.total_bytes,progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s",
        )
        a += cookieArgs(o.cookies)
        when (o.format) {
            MP3 -> a += listOf("--format", "bestaudio/best", "--extract-audio", "--audio-format", "mp3", "--audio-quality", MP3_ARGS[o.mp3Quality.coerceIn(0, 3)], "--embed-metadata")
            M4A -> a += listOf("--format", "bestaudio[ext=m4a]/bestaudio/best", "--extract-audio", "--audio-format", "m4a", "--embed-metadata")
            OPUS -> a += listOf("--format", "bestaudio/best", "--extract-audio", "--audio-format", "opus", "--embed-metadata")
            OGG -> a += listOf("--format", "bestaudio/best", "--extract-audio", "--audio-format", "vorbis", "--audio-quality", OGG_ARGS[o.mp3Quality.coerceIn(0, 3)], "--embed-metadata")
            FLAC -> a += listOf("--format", "bestaudio/best", "--extract-audio", "--audio-format", "flac", "--embed-metadata")
            WAV -> a += listOf("--format", "bestaudio/best", "--extract-audio", "--audio-format", "wav")
            else -> {
                val h = HEIGHTS[o.quality.coerceIn(0, HEIGHTS.size - 1)]; val cap = if (h == 0) "" else "[height<=$h]"
                val pick = "bv*$cap+ba/b$cap/bv*+ba/b"
                when (o.format) {
                    // WebM only holds VP8/VP9/AV1 + Opus/Vorbis: take those streams, or fall back to MKV rather than re-encode.
                    WEBM -> a += listOf("--format", "bv*[ext=webm]$cap+ba[ext=webm]/b[ext=webm]$cap/$pick", "--merge-output-format", "webm/mkv")
                    else -> {
                        val ext = when (o.format) { MKV -> "mkv"; MOV -> "mov"; else -> "mp4" }
                        a += listOf("--format", pick, "--merge-output-format", ext, "--remux-video", ext)
                        // Same resolution: prefer H.264 + AAC so Gallery (and QuickTime for MOV) can play it.
                        if (o.format == MP4 || o.format == MOV) a += listOf("--format-sort", "res,fps,vcodec:h264,acodec:m4a")
                    }
                }
            }
        }
        if (o.subtitles) a += listOf("--write-subs", "--write-auto-subs", "--sub-langs", "en.*", "--convert-subs", "srt")
        if (o.thumbnail) a += listOf("--write-thumbnail", "--convert-thumbnails", "jpg")
        if (infoFile != null) a += listOf("--load-info-json", infoFile.absolutePath) else a += "--"
        return a
    }

    private fun jsonString(s: String): String = try { JSONArray("[$s]").getString(0) } catch (_: Exception) { s.trim('"') }

    fun parse(line: String): EngineEvent = when {
        line.startsWith("CH_TITLE ") -> EngineEvent.Title(jsonString(line.substring(9)))
        line.startsWith("CH_PROGRESS|") -> {
            val p = line.split('|')
            if (p.size != 5) EngineEvent.Log(line) else progressEvent(p[1].toDoubleOrNull() ?: 0.0, p[2].toDoubleOrNull() ?: 0.0, p[3].toDoubleOrNull() ?: 0.0, p[4].toDoubleOrNull() ?: 0.0)
        }
        line.startsWith("[ExtractAudio]") || line.startsWith("[Merger]") || line.startsWith("[VideoRemuxer]") || line.startsWith("[FixupM3u8]") -> EngineEvent.Phase(
            when { line.startsWith("[ExtractAudio]") -> "Converting audio…"; line.startsWith("[Merger]") -> "Joining video and audio…"; else -> "Finishing the file…" })
        else -> EngineEvent.Log(line)
    }

    fun progressEvent(done: Double, total: Double, speed: Double, eta: Double): EngineEvent.Progress {
        val pc = if (total > 0) max(0.0, min(100.0, done / total * 100)) else -1.0
        var text = if (pc >= 0) String.format(Locale.US, "%.0f%%", pc) else size(done)
        if (speed > 0) text += "  ·  ${size(speed)}/s"
        if (eta > 0 && eta < 604800) { val s = eta.toLong(); text += "  ·  " + (if (s >= 3600) String.format(Locale.US, "%d:%02d:%02d", s / 3600, s / 60 % 60, s % 60) else String.format(Locale.US, "%d:%02d", s / 60, s % 60)) + " left" }
        return EngineEvent.Progress(pc, text)
    }

    fun size(n0: Double): String {
        var n = n0; val u = arrayOf("B", "KB", "MB", "GB"); var i = 0
        while (n >= 1024 && i < 3) { n /= 1024; i++ }
        return String.format(Locale.US, "%.1f %s", n, u[i])
    }

    /** Downloads into [folder] (a private work folder). Returns every finished file. */
    suspend fun download(url: String, o: DownloadOptions, folder: File, output: (EngineEvent) -> Unit): List<File> {
        folder.mkdirs()
        if (savesDirectly(o)) {
            return try { listOf(directDownload(o.info!!.directUrl!!, folder, output)) }
            catch (e: CancellationException) { throw e }
            catch (e: WebFailure) { throw SiphonException(friendly(e.message, url, o.cookies != null)) }
        }
        val source = o.info?.let { if (it.direct) it.directUrl else it.sourceUrl } ?: url
        val reported = mutableListOf<String>()
        val onLine = { line: String -> if (line.startsWith("CH_FILE ")) reported += jsonString(line.substring(8)); output(parse(line)) }
        try {
            val saved = if (canReuse(o)) try { File(cacheDir ?: folder.parentFile, "${folder.name}.info.json").apply { parentFile?.mkdirs(); writeText(o.info!!.engineJson!!) } } catch (_: Exception) { null } else null
            var done = false
            if (saved != null) try { run(arguments(o, folder, saved), null, onLine); done = reported.any { File(it).exists() } }
                catch (e: CancellationException) { throw e } catch (_: Exception) { done = reported.any { File(it).exists() } } finally { saved.delete() }
            if (!done) run(arguments(o, folder), source, onLine)
        } catch (e: CancellationException) { throw e
        } catch (e: Exception) {
            if (reported.none { File(it).exists() }) throw SiphonException(friendly(errorText(e), url, o.cookies != null))
        }
        val files = folder.listFiles()?.filter { it.isFile && it.length() > 0 && !it.name.endsWith(".part") && !it.name.endsWith(".ytdl") && !it.name.contains(".temp.") && !it.name.startsWith(".") }
            ?.sortedBy { it.lastModified() } ?: emptyList()
        if (files.isEmpty()) throw SiphonException("The engine did not return a finished file. Open Activity for details.")
        return files
    }
}
