package app.siphon.android

import android.content.ContentValues
import android.content.Context
import android.media.MediaScannerConnection
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.webkit.CookieManager
import android.webkit.MimeTypeMap
import androidx.core.content.FileProvider
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

data class Settings(
    val format: Int = Engine.AUTO,
    val quality: Int = 0,
    val mp3Quality: Int = 0,
    val subtitles: Boolean = false,
    val thumbnail: Boolean = false,
    val sortByType: Boolean = false,
    val signedIn: Boolean = true,
    val autoUpdate: Boolean = true,
    val checkUpdates: Boolean = true,
    val nightly: Boolean = false,
    val reduceMotion: Boolean = false,
    val autoStart: Boolean = true,
)

data class SavedItem(
    val title: String,
    val name: String,
    val uri: String,
    val mime: String,
    val kind: String,
    val platform: String,
    val size: Long,
    val time: Long,
    val thumbnail: String?,
    val source: String,
    val folder: String,
)

/** A site you can sign in to so Siphon can save private, age-restricted or login-only posts. */
data class SignInSite(val name: String, val loginUrl: String, val cookieUrls: List<String>, val domains: List<String>, val sessionCookies: List<String>)

object Store {
    private lateinit var app: Context
    private val prefs by lazy { app.getSharedPreferences("siphon", Context.MODE_PRIVATE) }

    private val _settings = MutableStateFlow(Settings())
    val settings: StateFlow<Settings> = _settings.asStateFlow()
    private val _library = MutableStateFlow<List<SavedItem>>(emptyList())
    val library: StateFlow<List<SavedItem>> = _library.asStateFlow()
    private val _log = MutableStateFlow<List<String>>(emptyList())
    val log: StateFlow<List<String>> = _log.asStateFlow()

    val SITES = listOf(
        SignInSite("Instagram", "https://www.instagram.com/accounts/login/", listOf("https://www.instagram.com"), listOf(".instagram.com"), listOf("sessionid")),
        SignInSite("X", "https://x.com/i/flow/login", listOf("https://x.com", "https://twitter.com"), listOf(".x.com", ".twitter.com"), listOf("auth_token")),
        SignInSite("Facebook", "https://m.facebook.com/login/", listOf("https://www.facebook.com", "https://m.facebook.com"), listOf(".facebook.com"), listOf("c_user")),
        SignInSite("TikTok", "https://www.tiktok.com/login", listOf("https://www.tiktok.com"), listOf(".tiktok.com"), listOf("sessionid", "sid_tt")),
        SignInSite("Reddit", "https://www.reddit.com/login/", listOf("https://www.reddit.com"), listOf(".reddit.com"), listOf("reddit_session", "token_v2")),
        SignInSite("Threads", "https://www.threads.net/login", listOf("https://www.threads.net", "https://www.threads.com"), listOf(".threads.net", ".threads.com"), listOf("sessionid")),
        SignInSite("Pinterest", "https://www.pinterest.com/login/", listOf("https://www.pinterest.com"), listOf(".pinterest.com"), listOf("_pinterest_sess")),
        SignInSite("Twitch", "https://www.twitch.tv/login", listOf("https://www.twitch.tv"), listOf(".twitch.tv"), listOf("auth-token")),
        SignInSite("Vimeo", "https://vimeo.com/log_in", listOf("https://vimeo.com"), listOf(".vimeo.com"), listOf("vimeo")),
        SignInSite("Bilibili", "https://passport.bilibili.com/login", listOf("https://www.bilibili.com"), listOf(".bilibili.com"), listOf("SESSDATA")),
    )

    fun init(context: Context) {
        app = context.applicationContext
        val p = prefs
        _settings.value = Settings(
            format = p.getInt("format", Engine.AUTO).coerceIn(0, Engine.FORMATS.size - 1),
            quality = p.getInt("quality", 0).coerceIn(0, Engine.HEIGHTS.size - 1),
            mp3Quality = p.getInt("mp3Quality", 0).coerceIn(0, 3),
            subtitles = p.getBoolean("subtitles", false), thumbnail = p.getBoolean("thumbnail", false),
            sortByType = p.getBoolean("sortByType", false), signedIn = p.getBoolean("signedIn", true),
            autoUpdate = p.getBoolean("autoUpdate", true), checkUpdates = p.getBoolean("checkUpdates", true), nightly = p.getBoolean("nightly", false),
            reduceMotion = p.getBoolean("reduceMotion", false), autoStart = p.getBoolean("autoStart", true),
        )
        _library.value = loadLibrary()
    }

    fun update(change: (Settings) -> Settings) {
        val s = change(_settings.value); _settings.value = s
        prefs.edit().putInt("format", s.format).putInt("quality", s.quality).putInt("mp3Quality", s.mp3Quality)
            .putBoolean("subtitles", s.subtitles).putBoolean("thumbnail", s.thumbnail).putBoolean("sortByType", s.sortByType)
            .putBoolean("signedIn", s.signedIn).putBoolean("autoUpdate", s.autoUpdate).putBoolean("checkUpdates", s.checkUpdates).putBoolean("nightly", s.nightly)
            .putBoolean("reduceMotion", s.reduceMotion).putBoolean("autoStart", s.autoStart).apply()
    }

    var lastEngineUpdate: Long
        get() = prefs.getLong("lastEngineUpdate", 0)
        set(v) { prefs.edit().putLong("lastEngineUpdate", v).apply() }

    // ---------- Activity log ----------
    private val stamp = SimpleDateFormat("HH:mm:ss", Locale.US)
    fun log(line: String) {
        if (line.isBlank()) return
        val entry = "${stamp.format(Date())}  ${line.trimEnd()}"
        _log.update { (it + entry).takeLast(1500) }
    }
    fun clearLog() { _log.value = emptyList() }

    // ---------- Library ----------
    private val libraryFile get() = File(app.filesDir, "library.json")

    private fun loadLibrary(): List<SavedItem> = try {
        val arr = JSONArray(libraryFile.readText())
        (0 until arr.length()).map { i ->
            val o = arr.getJSONObject(i)
            SavedItem(o.optString("title"), o.optString("name"), o.optString("uri"), o.optString("mime"), o.optString("kind"), o.optString("platform"),
                o.optLong("size"), o.optLong("time"), o.optString("thumbnail").ifEmpty { null }, o.optString("source"), o.optString("folder"))
        }
    } catch (_: Exception) { emptyList() }

    private fun saveLibrary(list: List<SavedItem>) {
        val arr = JSONArray()
        list.forEach { s ->
            arr.put(JSONObject().put("title", s.title).put("name", s.name).put("uri", s.uri).put("mime", s.mime).put("kind", s.kind).put("platform", s.platform)
                .put("size", s.size).put("time", s.time).put("thumbnail", s.thumbnail ?: "").put("source", s.source).put("folder", s.folder))
        }
        val tmp = File(libraryFile.path + ".new"); tmp.writeText(arr.toString()); tmp.renameTo(libraryFile)
    }

    fun addSaved(item: SavedItem) { _library.update { listOf(item) + it }; saveLibrary(_library.value) }
    fun removeSaved(item: SavedItem) { _library.update { l -> l.filterNot { it.uri == item.uri } }; saveLibrary(_library.value) }

    /** Deletes the file itself (only works for files Siphon saved since it was installed). */
    fun deleteFile(item: SavedItem): Boolean {
        val ok = try {
            val uri = Uri.parse(item.uri)
            if (uri.scheme == "content" && uri.authority?.endsWith(".files") != true) app.contentResolver.delete(uri, null, null) > 0
            else File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), "Siphon/${item.name}").delete()
        } catch (_: Exception) { false }
        if (ok) removeSaved(item)
        return ok
    }

    fun exists(item: SavedItem): Boolean = try {
        app.contentResolver.openFileDescriptor(Uri.parse(item.uri), "r")?.use { true } ?: false
    } catch (_: Exception) { false }

    fun mimeOf(name: String): String {
        val ext = name.substringAfterLast('.', "").lowercase(Locale.ROOT)
        return when (ext) {
            "srt" -> "application/x-subrip"; "mkv" -> "video/x-matroska"; "m4a" -> "audio/mp4"; "opus" -> "audio/ogg"; "ogg" -> "audio/ogg"; "flac" -> "audio/flac"; "webm" -> "video/webm"; "mov" -> "video/quicktime"
            else -> MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext) ?: "application/octet-stream"
        }
    }

    fun kindOf(mime: String): String = when {
        mime.startsWith("video/") -> "Video"; mime.startsWith("audio/") -> "Audio"; mime.startsWith("image/") -> "Image"; else -> "File"
    }

    /** Copies a finished file into public storage (Download/Siphon, or Movies/Music/Pictures/Siphon). Returns (uri, shown folder). */
    fun publish(file: File, sortByType: Boolean): Pair<Uri, String> {
        val mime = mimeOf(file.name); val kind = kindOf(mime)
        val base = if (!sortByType) Environment.DIRECTORY_DOWNLOADS else when (kind) {
            "Video" -> Environment.DIRECTORY_MOVIES; "Audio" -> Environment.DIRECTORY_MUSIC; "Image" -> Environment.DIRECTORY_PICTURES; else -> Environment.DIRECTORY_DOWNLOADS
        }
        val folder = "$base/Siphon"
        if (Build.VERSION.SDK_INT >= 29) {
            val collection = when (base) {
                Environment.DIRECTORY_MOVIES -> MediaStore.Video.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
                Environment.DIRECTORY_MUSIC -> MediaStore.Audio.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
                Environment.DIRECTORY_PICTURES -> MediaStore.Images.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
                else -> MediaStore.Downloads.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
            }
            val values = ContentValues().apply {
                put(MediaStore.MediaColumns.DISPLAY_NAME, file.name)
                put(MediaStore.MediaColumns.MIME_TYPE, mime)
                put(MediaStore.MediaColumns.RELATIVE_PATH, folder)
                put(MediaStore.MediaColumns.IS_PENDING, 1)
            }
            val resolver = app.contentResolver
            val uri = resolver.insert(collection, values) ?: throw SiphonException("Couldn't create the file in $folder. Is your storage full?")
            try {
                resolver.openOutputStream(uri)?.use { out -> file.inputStream().use { it.copyTo(out, 1 shl 16) } } ?: throw SiphonException("Couldn't write to $folder.")
                resolver.update(uri, ContentValues().apply { put(MediaStore.MediaColumns.IS_PENDING, 0) }, null, null)
            } catch (e: Exception) { resolver.delete(uri, null, null); throw e }
            return uri to folder
        }
        @Suppress("DEPRECATION")
        val dir = File(Environment.getExternalStoragePublicDirectory(base), "Siphon").apply { mkdirs() }
        var target = File(dir, file.name); var i = 2
        while (target.exists()) { target = File(dir, file.nameWithoutExtension + " ($i)." + file.extension); i++ }
        file.copyTo(target)
        MediaScannerConnection.scanFile(app, arrayOf(target.absolutePath), arrayOf(mime), null)
        return FileProvider.getUriForFile(app, app.packageName + ".files", target) to folder
    }

    // ---------- Signed-in downloads ----------
    fun isSignedIn(site: SignInSite): Boolean {
        val cm = CookieManager.getInstance()
        return site.cookieUrls.any { u -> val c = cm.getCookie(u) ?: ""; site.sessionCookies.any { c.contains("$it=") } }
    }

    fun anySignedIn(): Boolean = SITES.any { isSignedIn(it) }

    fun signOut(site: SignInSite) {
        val cm = CookieManager.getInstance()
        site.cookieUrls.forEach { u ->
            (cm.getCookie(u) ?: "").split(';').map { it.substringBefore('=').trim() }.filter { it.isNotEmpty() }.forEach { name ->
                site.domains.forEach { d -> cm.setCookie(u, "$name=; Max-Age=0; Domain=$d; Path=/"); cm.setCookie(u, "$name=; Max-Age=0; Path=/") }
            }
        }
        cm.flush()
    }

    fun signOutAll() { CookieManager.getInstance().removeAllCookies(null); CookieManager.getInstance().flush() }

    /** Writes the sign-ins made inside Siphon as a cookies.txt for the engine, or null when there are none. */
    fun cookiesFile(): File? {
        if (!_settings.value.signedIn) return null
        val cm = CookieManager.getInstance(); val sb = StringBuilder("# Netscape HTTP Cookie File\n"); var count = 0
        val expiry = System.currentTimeMillis() / 1000 + 180L * 86400
        for (site in SITES) {
            if (!isSignedIn(site)) continue
            site.cookieUrls.forEachIndexed { i, u ->
                val domain = site.domains.getOrElse(i) { site.domains[0] }
                (cm.getCookie(u) ?: "").split(';').forEach { pair ->
                    val name = pair.substringBefore('=').trim(); val value = pair.substringAfter('=', "").trim()
                    if (name.isNotEmpty()) { sb.append("$domain\tTRUE\t/\tTRUE\t$expiry\t$name\t$value\n"); count++ }
                }
            }
        }
        if (count == 0) return null
        val f = File(app.filesDir, "cookies.txt"); f.writeText(sb.toString()); return f
    }
}
