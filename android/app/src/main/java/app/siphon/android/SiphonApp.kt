package app.siphon.android

import android.app.Application
import android.app.NotificationChannel
import android.app.NotificationManager
import com.yausername.ffmpeg.FFmpeg
import com.yausername.youtubedl_android.YoutubeDL
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import java.io.File

class SiphonApp : Application() {
    override fun onCreate() {
        super.onCreate()
        Store.init(this)
        EngineHost.start(this)
        AppUpdate.start(this)
        val nm = getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(NotificationChannel(DownloadService.CHANNEL_PROGRESS, "Downloads in progress", NotificationManager.IMPORTANCE_LOW))
        nm.createNotificationChannel(NotificationChannel(DownloadService.CHANNEL_DONE, "Finished downloads", NotificationManager.IMPORTANCE_DEFAULT))
    }
}

/** Unpacks yt-dlp, Python, FFmpeg and QuickJS on first run and keeps the engine up to date. */
object EngineHost {
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val _status = MutableStateFlow("Warming up…")
    val status: StateFlow<String> = _status.asStateFlow()
    private val _version = MutableStateFlow<String?>(null)
    val version: StateFlow<String?> = _version.asStateFlow()
    private val _updating = MutableStateFlow(false)
    val updating: StateFlow<Boolean> = _updating.asStateFlow()
    lateinit var ready: Deferred<Boolean>
    private lateinit var app: Application

    fun start(application: Application) {
        app = application
        Engine.cacheDir = File(app.cacheDir, "yt-dlp-cache")
        ready = scope.async {
            try {
                _status.value = "Unpacking the download engine…"
                YoutubeDL.getInstance().init(app)
                FFmpeg.getInstance().init(app)
                _version.value = YoutubeDL.getInstance().version(app)
                Store.log("Engine ready: yt-dlp ${_version.value}")
                val s = Store.settings.value
                // The bundled engine ages fast; sites change weekly. Refresh on first run and then once a week.
                if (s.autoUpdate && System.currentTimeMillis() - Store.lastEngineUpdate > 7L * 86400_000) {
                    _status.value = "Updating the download engine…"
                    withTimeoutOrNull(90_000) { updateNow(quiet = true) }
                }
                _status.value = "Ready"
                true
            } catch (e: Throwable) {
                Store.log("Engine failed to start: ${e.message}")
                _status.value = "The download engine couldn't start: ${e.message}"
                false
            }
        }
    }

    /** Updates yt-dlp from its official GitHub releases. */
    suspend fun updateNow(quiet: Boolean = false): String {
        if (_updating.value) return "Already updating."
        _updating.value = true
        return try {
            val channel = if (Store.settings.value.nightly) YoutubeDL.UpdateChannel.NIGHTLY else YoutubeDL.UpdateChannel.STABLE
            val result = YoutubeDL.getInstance().updateYoutubeDL(app, channel)
            Store.lastEngineUpdate = System.currentTimeMillis()
            _version.value = YoutubeDL.getInstance().version(app)
            val msg = if (result == YoutubeDL.UpdateStatus.DONE) "Engine updated to ${_version.value}." else "The engine is up to date (${_version.value})."
            Store.log(msg); msg
        } catch (e: Throwable) {
            val msg = "Engine update failed: ${e.message ?: e.javaClass.simpleName}"
            Store.log(msg); if (!quiet) msg else msg
        } finally { _updating.value = false }
    }

    fun updateInBackground(onDone: (String) -> Unit) { scope.launch { if (ready.await()) onDone(updateNow()) } }
}
