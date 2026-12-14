package app.siphon.android

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import app.siphon.android.ui.C
import app.siphon.android.ui.SiphonRoot
import app.siphon.android.ui.Tab

class MainActivity : ComponentActivity() {
    private var tab by mutableStateOf(Tab.Download)
    private val askPermission = registerForActivityResult(ActivityResultContracts.RequestPermission()) {}

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge(SystemBarStyle.dark(android.graphics.Color.TRANSPARENT), SystemBarStyle.dark(android.graphics.Color.TRANSPARENT))
        super.onCreate(savedInstanceState)
        setContent {
            MaterialTheme(colorScheme = darkColorScheme(primary = C.Aqua, secondary = C.Violet, background = C.Bg, surface = C.Card2, onSurface = C.Text)) {
                BackHandler(tab != Tab.Download) { tab = Tab.Download }
                SiphonRoot(tab) { tab = it }
            }
        }
        if (Build.VERSION.SDK_INT >= 33 && ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
            askPermission.launch(Manifest.permission.POST_NOTIFICATIONS)
        if (Build.VERSION.SDK_INT < 29 && ContextCompat.checkSelfPermission(this, Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED)
            askPermission.launch(Manifest.permission.WRITE_EXTERNAL_STORAGE)
        if (savedInstanceState == null) handle(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handle(intent)
    }

    /** Links shared from other apps (Share → Siphon) or selected text (Download with Siphon) start straight away. */
    private fun handle(intent: Intent?) {
        val text = when (intent?.action) {
            Intent.ACTION_SEND -> listOfNotNull(intent.getStringExtra(Intent.EXTRA_TEXT), intent.getStringExtra(Intent.EXTRA_SUBJECT)).joinToString("\n")
            Intent.ACTION_PROCESS_TEXT -> intent.getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT)?.toString()
            Intent.ACTION_VIEW -> intent.dataString
            else -> null
        } ?: return
        intent?.action = null
        val links = Engine.extractLinks(text)
        tab = Tab.Download
        if (links.isEmpty()) { Toast.makeText(this, "No link found in what you shared.", Toast.LENGTH_LONG).show(); return }
        val blocked = links.mapNotNull { l -> try { Engine.precheck(l); null } catch (e: Exception) { e.message } }
        if (blocked.size == links.size) { Toast.makeText(this, blocked.first(), Toast.LENGTH_LONG).show(); return }
        val added = Downloads.add(this, links.filter { l -> try { Engine.precheck(l); true } catch (_: Exception) { false } })
        Toast.makeText(this, if (added == 0) "Already in your downloads." else if (added == 1) "Siphon is grabbing it." else "Siphon is grabbing $added links.", Toast.LENGTH_SHORT).show()
    }
}
