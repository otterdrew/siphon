package app.siphon.android

import android.content.Context
import android.content.Intent
import android.net.Uri
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.withContext
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import java.io.File
import java.util.concurrent.atomic.AtomicLong

enum class ItemState { Waiting, Detecting, Downloading, Saving, Saved, Failed, Stopped }

data class QueueItem(
    val id: Long,
    val url: String,
    val title: String,
    val platform: String,
    val state: ItemState = ItemState.Waiting,
    val detail: String = "Waiting",
    val percent: Double = -1.0,
    val thumbnail: String? = null,
    val label: String? = null,
    val saved: List<SavedItem> = emptyList(),
)

/** The download queue. The UI watches [items]; [DownloadService] runs it so it keeps going in the background. */
object Downloads {
    private val ids = AtomicLong()
    private val _items = MutableStateFlow<List<QueueItem>>(emptyList())
    val items: StateFlow<List<QueueItem>> = _items.asStateFlow()
    private val _busy = MutableStateFlow(false)
    val busy: StateFlow<Boolean> = _busy.asStateFlow()
    /** Last finished state for the status line: "READY", "SAVED", "FAILED", "STOPPED". */
    private val _outcome = MutableStateFlow("READY")
    val outcome: StateFlow<String> = _outcome.asStateFlow()
    @Volatile private var job: Job? = null

    /** Adds links (dropping ones already waiting) and starts. Returns how many were added. */
    fun add(context: Context, urls: List<String>): Int {
        val existing = _items.value.filter { it.state != ItemState.Saved && it.state != ItemState.Failed && it.state != ItemState.Stopped }.map { it.url }.toSet()
        val fresh = urls.filter { it !in existing }.distinct()
        if (fresh.isEmpty()) return 0
        _items.update { list ->
            val kept = list.filter { it.state == ItemState.Waiting || it.state == ItemState.Detecting || it.state == ItemState.Downloading || it.state == ItemState.Saving } +
                list.filter { it.state == ItemState.Saved || it.state == ItemState.Failed || it.state == ItemState.Stopped }.take(12)
            fresh.reversed().map { QueueItem(ids.incrementAndGet(), it, it, Engine.platformFromUrl(it), detail = Engine.platformFromUrl(it) + " · Waiting") } + kept
        }
        start(context)
        return fresh.size
    }

    fun start(context: Context) {
        if (_busy.value) return
        ContextCompat.startForegroundService(context, Intent(context, DownloadService::class.java))
    }

    fun retry(context: Context, id: Long? = null) {
        _items.update { l -> l.map { if ((id == null || it.id == id) && (it.state == ItemState.Failed || it.state == ItemState.Stopped)) it.copy(state = ItemState.Waiting, detail = it.platform + " · Waiting", percent = -1.0) else it } }
        start(context)
    }

    fun stop() {
        job?.cancel()
        _items.update { l -> l.map { if (it.state == ItemState.Waiting) it.copy(state = ItemState.Stopped, detail = "Stopped before it started. Tap Retry.") else it } }
    }

    fun dismiss(id: Long) { _items.update { l -> l.filterNot { it.id == id && (it.state == ItemState.Saved || it.state == ItemState.Failed || it.state == ItemState.Stopped) } } }
    fun clearFinished() { _items.update { l -> l.filter { it.state == ItemState.Waiting || it.state == ItemState.Detecting || it.state == ItemState.Downloading || it.state == ItemState.Saving } } }

    private fun set(id: Long, change: (QueueItem) -> QueueItem) { _items.update { l -> l.map { if (it.id == id) change(it) else it } } }
    fun current(): QueueItem? = _items.value.firstOrNull { it.state == ItemState.Detecting || it.state == ItemState.Downloading || it.state == ItemState.Saving }

    /** Runs every waiting item in turn. Called by the service. */
    suspend fun runQueue(context: Context, job: Job, notify: (QueueItem?, Int, Int) -> Unit): Pair<Int, Int> {
        this.job = job
        _busy.value = true
        var saved = 0; var failed = 0
        try {
            if (!EngineHost.ready.await()) {
                _items.update { l -> l.map { if (it.state == ItemState.Waiting) it.copy(state = ItemState.Failed, detail = EngineHost.status.value) else it } }
                _outcome.value = "FAILED"; return 0 to 1
            }
            while (true) {
                val item = _items.value.lastOrNull { it.state == ItemState.Waiting } ?: break
                val ok = runOne(context, item) { notify(it, saved, failed) }
                if (ok == true) saved++ else if (ok == false) failed++ else break
            }
            _outcome.value = when { job.isCancelled -> "STOPPED"; failed > 0 -> "FAILED"; saved > 0 -> "SAVED"; else -> "READY" }
        } finally {
            _busy.value = false; this.job = null
        }
        return saved to failed
    }

    /** true = saved, false = failed, null = stopped. */
    private suspend fun runOne(context: Context, item: QueueItem, notify: (QueueItem?) -> Unit): Boolean? {
        val id = item.id
        val settings = Store.settings.value
        val work = File(context.filesDir, "work/$id").apply { deleteRecursively(); mkdirs() }
        var lastPush = 0L
        var signedIn = false
        fun push(force: Boolean = false) { val now = System.currentTimeMillis(); if (force || now - lastPush > 400) { lastPush = now; notify(_items.value.firstOrNull { it.id == id }) } }
        try {
            set(id) { it.copy(state = ItemState.Detecting, detail = it.platform + " · Reading the link…", percent = -1.0) }; push(true)
            Store.log("Link: ${item.url}")
            val cookies = withContext(Dispatchers.Main) { Store.cookiesFile() }
            signedIn = cookies != null
            val info = Engine.inspect(item.url, cookies)
            val opts = Engine.resolve(DownloadOptions(settings.format, settings.quality, settings.mp3Quality, settings.subtitles, settings.thumbnail, cookies), info)
            val label = info.label + " → " + Engine.outputLabel(opts)
            Store.log("Found: ${info.title} ($label)")
            set(id) { it.copy(title = info.title, platform = info.platform, thumbnail = info.thumbnail, label = label, state = ItemState.Downloading, detail = label, percent = -1.0) }; push(true)
            val files = Engine.download(item.url, opts, work) { ev ->
                when (ev) {
                    is EngineEvent.Title -> set(id) { it.copy(title = ev.text.ifBlank { it.title }) }
                    is EngineEvent.Progress -> { set(id) { it.copy(percent = ev.percent, detail = ev.text) }; push() }
                    is EngineEvent.Phase -> { set(id) { it.copy(percent = -1.0, detail = ev.text) }; push(true); Store.log(ev.text) }
                    is EngineEvent.Log -> if (!ev.text.startsWith("CH_")) Store.log(ev.text)
                }
            }
            set(id) { it.copy(state = ItemState.Saving, detail = "Saving to your phone…", percent = -1.0) }; push(true)
            val savedItems = files.map { f ->
                val (uri, folder) = Store.publish(f, settings.sortByType)
                val mime = Store.mimeOf(f.name)
                SavedItem(title = if (files.size == 1 || Store.kindOf(mime) == info.kind) info.title.ifBlank { f.nameWithoutExtension } else f.nameWithoutExtension,
                    name = f.name, uri = uri.toString(), mime = mime, kind = Store.kindOf(mime), platform = info.platform, size = f.length(),
                    time = System.currentTimeMillis(), thumbnail = info.thumbnail ?: if (Store.kindOf(mime) == "Image") uri.toString() else null, source = item.url, folder = folder)
            }
            // Main files first, then subtitles/thumbnails.
            savedItems.sortedBy { if (it.kind == "File" || (it.kind == "Image" && info.kind != "Image")) 1 else 0 }.reversed().forEach { Store.addSaved(it) }
            val main = savedItems.firstOrNull { it.kind == info.kind } ?: savedItems.first()
            Store.log("Saved: ${savedItems.joinToString { it.folder + "/" + it.name }}")
            set(id) { it.copy(state = ItemState.Saved, detail = "Saved to ${main.folder}" + if (savedItems.size > 1) " · ${savedItems.size} files" else "", percent = 100.0, saved = savedItems) }
            push(true)
            return true
        } catch (e: CancellationException) {
            set(id) { it.copy(state = ItemState.Stopped, detail = "Stopped. Tap Retry to try again.", percent = -1.0) }; push(true)
            Store.log("Stopped: ${item.url}")
            return null
        } catch (e: Throwable) {
            val msg = if (e is SiphonException) e.message ?: "Download failed." else Engine.friendly(e.message, item.url, signedIn)
            set(id) { it.copy(state = ItemState.Failed, detail = msg, percent = -1.0) }; push(true)
            Store.log("FAILED: $msg" + if (e !is SiphonException) " (${e.javaClass.simpleName}: ${e.message})" else "")
            return false
        } finally {
            work.deleteRecursively()
        }
    }

    fun openIntent(item: SavedItem): Intent = Intent(Intent.ACTION_VIEW).setDataAndType(Uri.parse(item.uri), item.mime)
        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)

    fun shareIntent(item: SavedItem): Intent = Intent.createChooser(
        Intent(Intent.ACTION_SEND).setType(item.mime).putExtra(Intent.EXTRA_STREAM, Uri.parse(item.uri)).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION), "Share ${item.name}"
    ).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
}
