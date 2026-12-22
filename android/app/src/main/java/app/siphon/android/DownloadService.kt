package app.siphon.android

import android.app.Notification
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.wifi.WifiManager
import android.os.Build
import android.os.IBinder
import android.os.PowerManager
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

/** Keeps downloads running when Siphon is in the background, with a progress notification. */
class DownloadService : Service() {
    companion object {
        const val CHANNEL_PROGRESS = "progress"
        const val CHANNEL_DONE = "done"
        private const val ID_PROGRESS = 1
        private const val ID_DONE = 2
        const val ACTION_STOP = "app.siphon.android.STOP"
    }

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private var running = false
    private var wake: PowerManager.WakeLock? = null
    private var wifi: WifiManager.WifiLock? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) { Downloads.stop(); return START_NOT_STICKY }
        startInForeground(progressNotification(null, 0, 0))
        if (running) return START_NOT_STICKY
        running = true
        wake = (getSystemService(POWER_SERVICE) as PowerManager).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "Siphon:download").apply { setReferenceCounted(false); acquire(6 * 60 * 60 * 1000L) }
        // Android slows Wi-Fi down when the screen is off. This keeps it at full speed until the queue is done.
        @Suppress("DEPRECATION")
        wifi = try { (applicationContext.getSystemService(WIFI_SERVICE) as? WifiManager)?.createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "Siphon:download")?.apply { setReferenceCounted(false); acquire() } } catch (_: Exception) { null }
        val nm = getSystemService(NotificationManager::class.java)
        scope.launch {
            var saved = 0; var failed = 0
            do {
                val run = launch {
                    val (s, f) = Downloads.runQueue(applicationContext, coroutineContext[kotlinx.coroutines.Job]!!) { item, s0, f0 ->
                        nm.notify(ID_PROGRESS, progressNotification(item, saved + s0, failed + f0))
                    }
                    saved += s; failed += f
                }
                run.join()
            } while (!run.isCancelled && Downloads.items.value.any { it.state == ItemState.Waiting })
            if (saved + failed > 0) nm.notify(ID_DONE, doneNotification(saved, failed))
            running = false
            releaseLocks()
            ServiceCompat.stopForeground(this@DownloadService, ServiceCompat.STOP_FOREGROUND_REMOVE)
            stopSelf()
        }
        return START_NOT_STICKY
    }

    private fun startInForeground(n: Notification) {
        val type = if (Build.VERSION.SDK_INT >= 29) ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC else 0
        ServiceCompat.startForeground(this, ID_PROGRESS, n, type)
    }

    private fun openApp(): PendingIntent = PendingIntent.getActivity(this, 0,
        Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)

    private fun progressNotification(item: QueueItem?, saved: Int, failed: Int): Notification {
        val stop = PendingIntent.getService(this, 1, Intent(this, DownloadService::class.java).setAction(ACTION_STOP), PendingIntent.FLAG_IMMUTABLE)
        val b = NotificationCompat.Builder(this, CHANNEL_PROGRESS)
            .setSmallIcon(R.drawable.ic_stat_siphon).setColor(0xFF2DE2C0.toInt())
            .setContentTitle(item?.title?.take(80) ?: "Siphon is getting ready")
            .setContentText(item?.detail ?: EngineHost.status.value)
            .setOngoing(true).setOnlyAlertOnce(true).setSilent(true)
            .setContentIntent(openApp())
            .addAction(0, "Stop", stop)
        if (saved + failed > 0) b.setSubText("$saved saved" + if (failed > 0) " · $failed failed" else "")
        val pc = item?.percent ?: -1.0
        if (pc >= 0) b.setProgress(100, pc.toInt(), false) else b.setProgress(0, 0, true)
        return b.build()
    }

    private fun doneNotification(saved: Int, failed: Int): Notification {
        val last = Store.library.value.firstOrNull()
        val text = when {
            failed == 0 && saved == 1 && last != null -> last.title
            failed == 0 -> "$saved files saved"
            saved == 0 -> "Download failed. Open Siphon for details."
            else -> "$saved saved · $failed failed"
        }
        val tap = if (failed == 0 && saved == 1 && last != null)
            PendingIntent.getActivity(this, 2, Downloads.openIntent(last), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        else openApp()
        return NotificationCompat.Builder(this, CHANNEL_DONE)
            .setSmallIcon(R.drawable.ic_stat_siphon).setColor(0xFF2DE2C0.toInt())
            .setContentTitle(if (saved > 0 && failed == 0) "Saved" else if (saved == 0) "Couldn't download" else "Finished")
            .setContentText(text).setAutoCancel(true).setContentIntent(tap).build()
    }

    private fun releaseLocks() { wake?.let { if (it.isHeld) it.release() }; wifi?.let { if (it.isHeld) it.release() } }

    override fun onDestroy() { scope.cancel(); releaseLocks(); super.onDestroy() }
}
