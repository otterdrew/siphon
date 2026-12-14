package app.siphon.android

import android.content.Context
import android.content.Intent
import android.net.Uri
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL

/** A newer Siphon release found on GitHub. */
data class AppRelease(val version: String, val pageUrl: String, val apkUrl: String?)

/**
 * Checks Siphon's GitHub releases for a newer version of the app (not the download engine).
 * Android only lets the user install an APK themselves, so this only tells them and opens the download.
 * Checks at most twice a day; the last answer is cached so the banner survives restarts without the network.
 */
object AppUpdate {
    const val REPO = "otterdrew/siphon"
    private const val API = "https://api.github.com/repos/$REPO/releases/latest"
    private const val EVERY_MS = 12L * 3600_000

    private val _available = MutableStateFlow<AppRelease?>(null)
    /** The newer release, or null when Siphon is up to date or the user said "Later" to that version. */
    val available: StateFlow<AppRelease?> = _available.asStateFlow()
    private val _checking = MutableStateFlow(false)
    val checking: StateFlow<Boolean> = _checking.asStateFlow()

    private lateinit var app: Context
    private val prefs by lazy { app.getSharedPreferences("siphon-update", Context.MODE_PRIVATE) }

    fun start(context: Context) {
        app = context.applicationContext
        publish(cached(), manual = false)
        if (Store.settings.value.checkUpdates && System.currentTimeMillis() - prefs.getLong("checkedAt", 0) > EVERY_MS) {
            EngineHost.scope.launch { checkNow() }
        }
    }

    /** Asks GitHub now. Returns a short message for the Settings screen. */
    suspend fun checkNow(manual: Boolean = false): String {
        if (_checking.value) return "Already checking."
        _checking.value = true
        return try {
            val release = fetch()
            prefs.edit().putLong("checkedAt", System.currentTimeMillis())
                .putString("version", release.version).putString("page", release.pageUrl).putString("apk", release.apkUrl).apply()
            publish(release, manual)
            if (isNewer(release.version, BuildConfig.VERSION_NAME)) "Siphon ${release.version} is out." else "Siphon is up to date (${BuildConfig.VERSION_NAME})."
        } catch (e: Throwable) {
            Store.log("Update check failed: ${e.message ?: e.javaClass.simpleName}")
            "Couldn't reach GitHub. Check your connection and try again."
        } finally { _checking.value = false }
    }

    /** Hides the banner for this version; a later version shows it again. */
    fun later() {
        _available.value?.let { prefs.edit().putString("skipped", it.version).apply() }
        _available.value = null
    }

    /** Opens the APK download (or the release page) in the browser. */
    fun open(context: Context, release: AppRelease) {
        val url = release.apkUrl ?: release.pageUrl
        context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    private fun publish(release: AppRelease?, manual: Boolean) {
        _available.value = release?.takeIf {
            isNewer(it.version, BuildConfig.VERSION_NAME) && (manual || it.version != prefs.getString("skipped", null))
        }
        if (manual && release != null) prefs.edit().remove("skipped").apply()
    }

    private fun cached(): AppRelease? {
        val v = prefs.getString("version", null) ?: return null
        return AppRelease(v, prefs.getString("page", null) ?: "https://github.com/$REPO/releases/latest", prefs.getString("apk", null))
    }

    private fun fetch(): AppRelease {
        val c = URL(API).openConnection() as HttpURLConnection
        c.connectTimeout = 10_000; c.readTimeout = 15_000
        c.setRequestProperty("Accept", "application/vnd.github+json")
        c.setRequestProperty("User-Agent", "Siphon-Android/" + BuildConfig.VERSION_NAME)
        try {
            if (c.responseCode != 200) throw IllegalStateException("GitHub answered ${c.responseCode}")
            return parse(c.inputStream.bufferedReader().use { it.readText() })
        } finally { c.disconnect() }
    }

    fun parse(json: String): AppRelease {
        val o = JSONObject(json)
        val assets = o.optJSONArray("assets")
        var apk: String? = null
        if (assets != null) for (i in 0 until assets.length()) {
            val a = assets.getJSONObject(i)
            if (a.optString("name").endsWith(".apk", ignoreCase = true)) { apk = a.optString("browser_download_url").ifBlank { null }; break }
        }
        return AppRelease(o.getString("tag_name").trim().removePrefix("v").removePrefix("V"), o.optString("html_url", "https://github.com/$REPO/releases/latest"), apk)
    }

    /** True when [candidate] is a higher version than [current], e.g. 1.0.2 > 1.0.1 and 1.10 > 1.9. */
    fun isNewer(candidate: String, current: String): Boolean {
        fun parts(v: String) = v.trim().removePrefix("v").split('.', '-', '+').map { p -> p.takeWhile { it.isDigit() }.toIntOrNull() ?: 0 }
        val a = parts(candidate); val b = parts(current)
        for (i in 0 until maxOf(a.size, b.size)) {
            val x = a.getOrElse(i) { 0 }; val y = b.getOrElse(i) { 0 }
            if (x != y) return x > y
        }
        return false
    }
}
