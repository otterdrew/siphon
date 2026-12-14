package app.siphon.android.ui

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.widget.Toast
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.ArrowUpward
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.ContentCopy
import androidx.compose.material.icons.rounded.ContentPaste
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.DeleteSweep
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.Image
import androidx.compose.material.icons.automirrored.rounded.InsertDriveFile
import androidx.compose.material.icons.automirrored.rounded.Login
import androidx.compose.material.icons.automirrored.rounded.Logout
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.material.icons.rounded.Movie
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material.icons.rounded.Share
import androidx.compose.material.icons.rounded.Stop
import androidx.compose.material.icons.rounded.SystemUpdate
import androidx.compose.material.icons.rounded.Timeline
import androidx.compose.material.icons.rounded.VideoLibrary
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import app.siphon.android.AppUpdate
import app.siphon.android.BuildConfig
import app.siphon.android.Downloads
import app.siphon.android.Engine
import app.siphon.android.EngineHost
import app.siphon.android.ItemState
import app.siphon.android.QueueItem
import app.siphon.android.SavedItem
import app.siphon.android.SignInActivity
import app.siphon.android.Store
import coil.compose.AsyncImage
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.text.DateFormat
import java.util.Date

enum class Tab(val label: String, val icon: ImageVector) {
    Download("Download", Icons.Rounded.Download), Library("Library", Icons.Rounded.VideoLibrary),
    Activity("Activity", Icons.Rounded.Timeline), Settings("Settings", Icons.Rounded.Settings),
}

@Composable
fun SiphonRoot(tab: Tab, onTab: (Tab) -> Unit) {
    val settings by Store.settings.collectAsState()
    val busy by Downloads.busy.collectAsState()
    SiphonBackground {
        Box(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.statusBars)) {
            AnimatedContent(tab, transitionSpec = { fadeIn(androidx.compose.animation.core.tween(220)) togetherWith fadeOut(androidx.compose.animation.core.tween(160)) }, label = "tab") { t ->
                when (t) {
                    Tab.Download -> DownloadScreen()
                    Tab.Library -> LibraryScreen()
                    Tab.Activity -> ActivityScreen()
                    Tab.Settings -> SettingsScreen()
                }
            }
            NavPill(tab, onTab, busy, !settings.reduceMotion, Modifier.align(Alignment.BottomCenter).windowInsetsPadding(WindowInsets.navigationBars).padding(bottom = 14.dp))
        }
    }
}

@Composable
private fun NavPill(tab: Tab, onTab: (Tab) -> Unit, busy: Boolean, motion: Boolean, modifier: Modifier) {
    Row(
        modifier.clip(CircleShape).background(Color(0xF010121B)).border(1.dp, C.Line, CircleShape).padding(6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Tab.entries.forEach { t ->
            val on = t == tab
            Row(
                Modifier.clip(CircleShape)
                    .background(if (on) Brush.horizontalGradient(listOf(C.Violet.copy(alpha = .35f), C.Aqua.copy(alpha = .22f))) else SolidColor(Color.Transparent))
                    .clickable { onTab(t) }.padding(horizontal = if (on) 14.dp else 11.dp, vertical = 10.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(t.icon, t.label, tint = if (on) Color(0xFFF2F4FA) else Color(0xFF959CB2), modifier = Modifier.size(20.dp))
                if (on) { Spacer(Modifier.width(6.dp)); Text(t.label, color = Color(0xFFF2F4FA), fontSize = 13.sp, fontWeight = FontWeight.Bold) }
            }
        }
    }
}

private val PLACEHOLDERS = listOf(
    "What should we grab today?", "Paste a YouTube video or Short…", "Drop a TikTok, Reel or X post…", "SoundCloud, Bandcamp or Mixcloud track…",
    "A Discord attachment link works too…", "Twitch clip, Vimeo, Reddit, Bilibili…", "Any page with a video, song or image…",
)

private fun toast(context: Context, text: String) = Toast.makeText(context, text, Toast.LENGTH_SHORT).show()

private fun open(context: Context, item: SavedItem) {
    try { context.startActivity(Downloads.openIntent(item)) }
    catch (_: ActivityNotFoundException) { toast(context, "No app on this phone can open ${item.name}.") }
    catch (_: Exception) { toast(context, "That file was moved or deleted.") }
}

@Composable
fun DownloadScreen() {
    val context = LocalContext.current
    val clipboard = LocalClipboardManager.current
    val settings by Store.settings.collectAsState()
    val items by Downloads.items.collectAsState()
    val busy by Downloads.busy.collectAsState()
    val outcome by Downloads.outcome.collectAsState()
    val engine by EngineHost.status.collectAsState()
    val newRelease by AppUpdate.available.collectAsState()
    var text by remember { mutableStateOf("") }
    var hint by remember { mutableStateOf<String?>(null) }
    var placeholder by remember { mutableIntStateOf(0) }
    val motion = !settings.reduceMotion

    fun go(auto: Boolean) {
        val links = Engine.extractLinks(text)
        if (links.isEmpty()) { if (!auto) hint = if (text.isBlank()) "Paste a link first." else "That doesn't look like a link yet. Paste a full address."; return }
        links.forEach { Engine.precheckSafe(it)?.let { msg -> hint = msg } }
        val ok = links.filter { Engine.precheckSafe(it) == null }
        if (ok.isEmpty()) return
        Downloads.add(context, ok); text = ""; hint = null
    }

    LaunchedEffect(motion) { while (motion) { delay(3200); placeholder = (placeholder + 1) % PLACEHOLDERS.size } }
    LaunchedEffect(text, settings.autoStart) {
        val links = Engine.extractLinks(text)
        hint = if (text.isNotBlank() && links.isEmpty()) "That doesn't look like a link yet. Paste a full address, one per line." else null
        if (links.isNotEmpty() && settings.autoStart) { delay(700); go(true) }
    }

    val status = when {
        busy -> "WORKING" to C.Lilac
        engine != "Ready" -> "STARTING" to C.Amber
        outcome == "SAVED" -> "SAVED" to C.Aqua
        outcome == "FAILED" -> "FAILED" to C.Red
        outcome == "STOPPED" -> "STOPPED" to C.Amber
        else -> "READY" to C.Aqua
    }

    LazyColumn(Modifier.fillMaxSize(), contentPadding = ContentPadding, verticalArrangement = Arrangement.spacedBy(14.dp)) {
        item {
            Row(Modifier.fillMaxWidth().padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                Text("Siphon", color = C.Text, fontSize = 22.sp, fontWeight = FontWeight.Black)
                Spacer(Modifier.weight(1f))
                StatusChip(status.first, status.second)
            }
        }
        newRelease?.let { release ->
            item {
                Panel(padding = 16.dp) {
                    Text("Siphon ${release.version} is out", color = C.Text, fontSize = 15.sp, fontWeight = FontWeight.Bold)
                    Text(
                        "You have ${BuildConfig.VERSION_NAME}. Download the new version and open it to install. Your settings and sign-ins stay.",
                        color = C.Sub, fontSize = 12.5.sp, lineHeight = 17.sp, modifier = Modifier.padding(top = 2.dp, bottom = 10.dp),
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        ActionButton("Download", Icons.Rounded.Download, primary = true, modifier = Modifier.weight(1f)) { AppUpdate.open(context, release) }
                        ActionButton("Later", color = C.Sub) { AppUpdate.later() }
                    }
                }
            }
        }
        item {
            Column(Modifier.fillMaxWidth().padding(top = 28.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Text(
                    "Grab anything.", fontSize = 36.sp, fontWeight = FontWeight.Black, textAlign = TextAlign.Center,
                    style = TextStyle(brush = Brush.horizontalGradient(listOf(C.Text, C.Lilac, C.Aqua))),
                )
                Text(
                    "Share a link to Siphon from any app, or paste it here. YouTube, TikTok, X, Instagram, SoundCloud, Discord and 1,800+ other sites.",
                    color = C.Sub, fontSize = 14.sp, lineHeight = 20.sp, textAlign = TextAlign.Center, modifier = Modifier.padding(top = 6.dp, start = 8.dp, end = 8.dp),
                )
                if (engine != "Ready") Text(engine, color = C.Amber, fontSize = 12.sp, modifier = Modifier.padding(top = 8.dp), textAlign = TextAlign.Center)
            }
        }
        item {
            PromptCard(
                text = text, onText = { text = it }, placeholder = PLACEHOLDERS[placeholder], busy = busy,
                format = settings.format, quality = settings.quality,
                onPaste = {
                    val clip = clipboard.getText()?.text.orEmpty()
                    if (clip.isBlank()) toast(context, "Your clipboard is empty. Copy a link first.") else text = clip.trim()
                },
                onGo = { go(false) },
            )
        }
        item {
            Text(hint ?: Engine.describe(settings.format), color = if (hint != null) C.Amber else C.Dim, fontSize = 12.5.sp, lineHeight = 17.sp, modifier = Modifier.padding(horizontal = 6.dp))
        }
        item {
            Row(Modifier.fillMaxWidth().padding(top = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                SectionTitle("Downloads")
                Spacer(Modifier.weight(1f))
                if (busy) Chip("Stop all", Icons.Rounded.Stop, color = C.Red) { Downloads.stop() }
                else if (items.isNotEmpty()) Chip("Clear", Icons.Rounded.DeleteSweep, color = C.Sub) { Downloads.clearFinished() }
            }
        }
        if (items.isEmpty()) item {
            Panel {
                Text("Your downloads will land here.", color = C.Text, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                Text(
                    "Tip: in YouTube, TikTok, Instagram or your browser, tap Share and pick Siphon. It starts by itself. Files go to Download/Siphon and show up in Gallery and your music app.",
                    color = C.Sub, fontSize = 13.sp, lineHeight = 18.sp, modifier = Modifier.padding(top = 4.dp),
                )
            }
        }
        items(items, key = { it.id }) { QueueCard(it) }
    }
}

private fun Engine.precheckSafe(url: String): String? = try { precheck(url); null } catch (e: Exception) { e.message }

@Composable
private fun PromptCard(text: String, onText: (String) -> Unit, placeholder: String, busy: Boolean, format: Int, quality: Int, onPaste: () -> Unit, onGo: () -> Unit) {
    val audio = Engine.isAudio(format)
    Box(Modifier.fillMaxWidth()) {
        // Halo behind the card. Soft radial gradients instead of blur: Android clips a blurred layer to a
        // rectangle, which left hard square corners sticking out past the card's rounded border.
        Canvas(Modifier.matchParentSize()) {
            val r = size.width * .5f
            drawCircle(Brush.radialGradient(0f to C.Aqua.copy(alpha = .32f), .45f to C.Aqua.copy(alpha = .12f), 1f to Color.Transparent, center = Offset(size.width * .12f, size.height * .5f), radius = r), radius = r, center = Offset(size.width * .12f, size.height * .5f))
            drawCircle(Brush.radialGradient(0f to C.Violet.copy(alpha = .4f), .45f to C.Violet.copy(alpha = .15f), 1f to Color.Transparent, center = Offset(size.width * .88f, size.height * .5f), radius = r), radius = r, center = Offset(size.width * .88f, size.height * .5f))
        }
        Column(
            Modifier.fillMaxWidth().clip(RoundedCornerShape(26.dp)).background(Color(0xF2141724))
                .border(1.dp, Brush.horizontalGradient(listOf(C.Aqua.copy(alpha = .55f), C.Line, C.Violet.copy(alpha = .6f))), RoundedCornerShape(26.dp))
                .padding(16.dp),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("/  ANY LINK", color = C.Dim, fontSize = 11.sp, fontWeight = FontWeight.Bold, letterSpacing = 1.4.sp)
                Spacer(Modifier.weight(1f))
                val links = remember(text) { Engine.extractLinks(text) }
                AnimatedVisibility(links.isNotEmpty()) {
                    StatusChip(Engine.platformFromUrl(links.firstOrNull() ?: "") + if (links.size > 1) " +${links.size - 1}" else "", C.Aqua)
                }
            }
            Box(Modifier.fillMaxWidth().padding(top = 10.dp, bottom = 12.dp).heightIn(min = 52.dp)) {
                if (text.isEmpty()) Text(placeholder, color = C.Dim, fontSize = 17.sp)
                BasicTextField(
                    value = text, onValueChange = onText, modifier = Modifier.fillMaxWidth(),
                    textStyle = TextStyle(color = C.Text, fontSize = 17.sp, lineHeight = 23.sp), cursorBrush = SolidColor(C.Aqua), maxLines = 6,
                )
            }
            Row(verticalAlignment = Alignment.CenterVertically) {
                Row(Modifier.weight(1f).horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Chip("Paste", Icons.Rounded.ContentPaste, color = C.Aqua, onClick = onPaste)
                    PickerChip(Engine.FORMAT_SHORT[format], Engine.FORMATS, format) { f -> Store.update { it.copy(format = f) } }
                    if (!audio) PickerChip(Engine.QUALITY_SHORT[quality], Engine.QUALITY_NAMES, quality) { q -> Store.update { it.copy(quality = q) } }
                }
                Spacer(Modifier.width(10.dp))
                Box(
                    Modifier.size(48.dp).clip(CircleShape).background(Brush.linearGradient(listOf(C.Aqua, C.Sky, C.Violet))).clickable(onClick = onGo),
                    contentAlignment = Alignment.Center,
                ) { Icon(Icons.Rounded.ArrowUpward, "Download", tint = C.Bg, modifier = Modifier.size(24.dp)) }
            }
        }
    }
}

private fun kindIcon(kind: String): ImageVector = when (kind) {
    "Video" -> Icons.Rounded.Movie; "Audio" -> Icons.Rounded.MusicNote; "Image" -> Icons.Rounded.Image; else -> Icons.AutoMirrored.Rounded.InsertDriveFile
}

@Composable
private fun Thumb(url: String?, kind: String, modifier: Modifier) {
    Box(modifier.clip(RoundedCornerShape(12.dp)).background(Brush.linearGradient(listOf(C.Card3, Color(0xFF252A3D)))), contentAlignment = Alignment.Center) {
        Icon(kindIcon(kind), null, tint = C.Dim, modifier = Modifier.size(22.dp))
        if (url != null) AsyncImage(url, null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize())
    }
}

@Composable
private fun QueueCard(item: QueueItem) {
    val context = LocalContext.current
    val (label, color) = when (item.state) {
        ItemState.Waiting -> "WAITING" to C.Sub
        ItemState.Detecting -> "READING" to C.Lilac
        ItemState.Downloading -> "DOWNLOADING" to C.Lilac
        ItemState.Saving -> "SAVING" to C.Sky
        ItemState.Saved -> "SAVED" to C.Green
        ItemState.Failed -> "FAILED" to C.Red
        ItemState.Stopped -> "STOPPED" to C.Amber
    }
    val active = item.state == ItemState.Detecting || item.state == ItemState.Downloading || item.state == ItemState.Saving
    Panel(padding = 14.dp) {
        Row(verticalAlignment = Alignment.Top) {
            Thumb(item.thumbnail, item.saved.firstOrNull()?.kind ?: "Video", Modifier.width(96.dp).aspectRatio(16f / 10f))
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text(item.title, color = C.Text, fontSize = 14.5.sp, fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis, lineHeight = 19.sp)
                Text(item.label ?: item.platform, color = C.Sub, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 2.dp))
                Spacer(Modifier.height(6.dp))
                StatusChip(label, color)
            }
        }
        if (active) GradientProgress(item.percent, Modifier.padding(top = 12.dp))
        Text(item.detail, color = if (item.state == ItemState.Failed) Color(0xFFF27C8E) else C.Sub, fontSize = 12.5.sp, lineHeight = 17.sp, modifier = Modifier.padding(top = 8.dp))
        Row(Modifier.fillMaxWidth().padding(top = 10.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            when (item.state) {
                ItemState.Saved -> {
                    val main = item.saved.firstOrNull { it.kind != "File" } ?: item.saved.firstOrNull()
                    if (main != null) {
                        ActionButton("Open", Icons.Rounded.PlayArrow, primary = true, modifier = Modifier.weight(1f)) { open(context, main) }
                        ActionButton("Share", Icons.Rounded.Share, modifier = Modifier.weight(1f)) { context.startActivity(Downloads.shareIntent(main)) }
                    }
                    ActionButton("", Icons.Rounded.Close, color = C.Sub) { Downloads.dismiss(item.id) }
                }
                ItemState.Failed, ItemState.Stopped -> {
                    ActionButton("Retry", Icons.Rounded.Refresh, primary = true, modifier = Modifier.weight(1f)) { Downloads.retry(context, item.id) }
                    ActionButton("Dismiss", Icons.Rounded.Close, color = C.Sub, modifier = Modifier.weight(1f)) { Downloads.dismiss(item.id) }
                }
                else -> ActionButton("Stop", Icons.Rounded.Stop, color = C.Red, modifier = Modifier.weight(1f)) { Downloads.stop() }
            }
        }
    }
}

// ---------- Library ----------
@Composable
fun LibraryScreen() {
    val context = LocalContext.current
    val library by Store.library.collectAsState()
    var filter by remember { mutableIntStateOf(0) }
    var confirm by remember { mutableStateOf<SavedItem?>(null) }
    val filters = listOf("All", "Video", "Audio", "Image", "File")
    val shown = library.filter { filter == 0 || it.kind == filters[filter] }
    LazyColumn(Modifier.fillMaxSize(), contentPadding = ContentPadding, verticalArrangement = Arrangement.spacedBy(10.dp)) {
        item {
            Column(Modifier.padding(top = 6.dp, bottom = 4.dp)) {
                Text("Library", color = C.Text, fontSize = 28.sp, fontWeight = FontWeight.Black)
                Text("${library.size} saved · Internal storage › Download › Siphon", color = C.Sub, fontSize = 13.sp)
                Row(Modifier.padding(top = 12.dp).horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    filters.forEachIndexed { i, f ->
                        Chip(if (f == "File") "Files" else f, color = if (i == filter) C.Bg else C.Text, background = if (i == filter) C.Aqua else C.Card3, border = if (i == filter) C.Aqua else C.Line) { filter = i }
                    }
                }
            }
        }
        if (shown.isEmpty()) item {
            Panel { Text("Nothing saved yet.", color = C.Text, fontWeight = FontWeight.SemiBold); Text("Downloads you finish appear here. Tap one to play or open it.", color = C.Sub, fontSize = 13.sp) }
        }
        items(shown, key = { it.uri }) { s ->
            var menu by remember { mutableStateOf(false) }
            Row(
                Modifier.fillMaxWidth().clip(RoundedCornerShape(18.dp)).background(C.Card.copy(alpha = .9f)).border(1.dp, C.Line, RoundedCornerShape(18.dp))
                    .clickable { open(context, s) }.padding(10.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Thumb(s.thumbnail, s.kind, Modifier.width(84.dp).aspectRatio(16f / 10f))
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(s.title, color = C.Text, fontSize = 14.sp, fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis)
                    Text(
                        "${s.platform} · ${s.name.substringAfterLast('.', "").uppercase()} · ${Engine.size(s.size.toDouble())} · ${DateFormat.getDateInstance(DateFormat.MEDIUM).format(Date(s.time))}",
                        color = C.Sub, fontSize = 11.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 2.dp),
                    )
                }
                Box {
                    Icon(Icons.Rounded.MoreVert, "More", tint = C.Sub, modifier = Modifier.clip(CircleShape).clickable { menu = true }.padding(8.dp))
                    DropdownMenu(menu, { menu = false }, modifier = Modifier.background(C.Card2)) {
                        DropdownMenuItem({ Text("Open", color = C.Text) }, { menu = false; open(context, s) }, leadingIcon = { Icon(Icons.Rounded.PlayArrow, null, tint = C.Sub) })
                        DropdownMenuItem({ Text("Share", color = C.Text) }, { menu = false; context.startActivity(Downloads.shareIntent(s)) }, leadingIcon = { Icon(Icons.Rounded.Share, null, tint = C.Sub) })
                        DropdownMenuItem({ Text("Remove from list", color = C.Text) }, { menu = false; Store.removeSaved(s) }, leadingIcon = { Icon(Icons.Rounded.Close, null, tint = C.Sub) })
                        DropdownMenuItem({ Text("Delete file", color = C.Red) }, { menu = false; confirm = s }, leadingIcon = { Icon(Icons.Rounded.Delete, null, tint = C.Red) })
                    }
                }
            }
        }
    }
    confirm?.let { s ->
        AlertDialog(
            onDismissRequest = { confirm = null }, containerColor = C.Card2,
            title = { Text("Delete this file?", color = C.Text) },
            text = { Text("${s.name} will be deleted from ${s.folder}. This can't be undone.", color = C.Sub) },
            confirmButton = { TextButton({ confirm = null; if (!Store.deleteFile(s)) toast(context, "Couldn't delete it. It may already be gone, or it was saved before Siphon was reinstalled; delete it in My Files.") }) { Text("Delete", color = C.Red) } },
            dismissButton = { TextButton({ confirm = null }) { Text("Cancel", color = C.Sub) } },
        )
    }
}

// ---------- Activity ----------
@Composable
fun ActivityScreen() {
    val context = LocalContext.current
    val clipboard = LocalClipboardManager.current
    val log by Store.log.collectAsState()
    val state = rememberLazyListState()
    LaunchedEffect(log.size) { if (log.isNotEmpty()) state.scrollToItem(log.size) }
    LazyColumn(Modifier.fillMaxSize(), state = state, contentPadding = ContentPadding, verticalArrangement = Arrangement.spacedBy(2.dp)) {
        item {
            Column(Modifier.padding(top = 6.dp, bottom = 10.dp)) {
                Text("Activity", color = C.Text, fontSize = 28.sp, fontWeight = FontWeight.Black)
                Text("What the download engine is doing. Copy this if something fails.", color = C.Sub, fontSize = 13.sp)
                Row(Modifier.padding(top = 12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Chip("Copy all", Icons.Rounded.ContentCopy, color = C.Aqua) { clipboard.setText(AnnotatedString(log.joinToString("\n"))); toast(context, "Activity copied.") }
                    Chip("Clear", Icons.Rounded.DeleteSweep, color = C.Sub) { Store.clearLog() }
                }
            }
        }
        if (log.isEmpty()) item { Text("Nothing yet.", color = C.Dim, fontSize = 13.sp) }
        items(log) { line ->
            val color = when {
                line.contains("ERROR") || line.contains("FAILED") -> Color(0xFFF27C8E)
                line.contains("WARNING") -> C.Amber
                line.contains("Saved:") || line.contains("Engine") -> C.Aqua
                else -> C.Sub
            }
            Text(line, color = color, fontSize = 11.sp, fontFamily = FontFamily.Monospace, lineHeight = 15.sp)
        }
    }
}

// ---------- Settings ----------
@Composable
fun SettingsScreen() {
    val context = LocalContext.current
    val settings by Store.settings.collectAsState()
    val version by EngineHost.version.collectAsState()
    val updating by EngineHost.updating.collectAsState()
    val engine by EngineHost.status.collectAsState()
    var refresh by remember { mutableIntStateOf(0) }
    var updateMsg by remember { mutableStateOf<String?>(null) }
    val checkingApp by AppUpdate.checking.collectAsState()
    var appMsg by remember { mutableStateOf<String?>(null) }
    val scope = rememberCoroutineScope()
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { refresh++ }
    val audio = Engine.isAudio(settings.format)

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(ContentPadding), verticalArrangement = Arrangement.spacedBy(14.dp)) {
        Text("Settings", color = C.Text, fontSize = 28.sp, fontWeight = FontWeight.Black, modifier = Modifier.padding(top = 6.dp))

        SectionTitle("Downloads")
        Panel(padding = 16.dp) {
            SettingRow("Save as", Engine.describe(settings.format)) { PickerChip(Engine.FORMAT_SHORT[settings.format], Engine.FORMATS, settings.format) { f -> Store.update { it.copy(format = f) } } }
            if (!audio) SettingRow("Highest video quality", "Siphon picks the best version up to this size.") { PickerChip(Engine.QUALITY_SHORT[settings.quality], Engine.QUALITY_NAMES, settings.quality) { q -> Store.update { it.copy(quality = q) } } }
            if (Engine.hasBitrate(settings.format)) SettingRow(if (settings.format == Engine.OGG) "OGG quality" else "MP3 quality") { PickerChip(Engine.MP3_QUALITY[settings.mp3Quality].substringBefore(" /"), Engine.MP3_QUALITY, settings.mp3Quality) { q -> Store.update { it.copy(mp3Quality = q) } } }
            Toggle("Start as soon as a link is pasted", "Shared links always start by themselves.", settings.autoStart) { v -> Store.update { it.copy(autoStart = v) } }
            Toggle("English subtitles", "Saves .srt subtitle files next to videos when the site has them.", settings.subtitles) { v -> Store.update { it.copy(subtitles = v) } }
            Toggle("Save the thumbnail", "Also saves the cover image as a .jpg.", settings.thumbnail) { v -> Store.update { it.copy(thumbnail = v) } }
            Toggle(
                "Sort into Movies, Music and Pictures",
                if (settings.sortByType) "Videos → Movies/Siphon, audio → Music/Siphon, images → Pictures/Siphon, everything else → Download/Siphon." else "Everything goes to Download/Siphon.",
                settings.sortByType,
            ) { v -> Store.update { it.copy(sortByType = v) } }
        }

        SectionTitle("Signed-in downloads")
        Panel(padding = 16.dp) {
            Text(
                "For private, age-restricted or login-only posts. Sign in once inside Siphon; your login stays on this phone and is only sent to that site.",
                color = C.Sub, fontSize = 12.5.sp, lineHeight = 17.sp,
            )
            Toggle("Use my sign-ins", null, settings.signedIn) { v -> Store.update { it.copy(signedIn = v) } }
            val r = refresh
            Store.SITES.forEach { site ->
                val signed = remember(r, site) { Store.isSignedIn(site) }
                SettingRow(site.name, if (signed) "Signed in" else "Not signed in") {
                    if (signed) Chip("Sign out", Icons.AutoMirrored.Rounded.Logout, color = C.Sub) { Store.signOut(site); refresh++ }
                    else Chip("Sign in", Icons.AutoMirrored.Rounded.Login, color = C.Aqua) { context.startActivity(Intent(context, SignInActivity::class.java).putExtra("site", site.name)) }
                }
            }
            Text("Google blocks sign-in inside apps, so age-restricted YouTube videos may still fail.", color = C.Dim, fontSize = 11.5.sp, modifier = Modifier.padding(top = 4.dp))
            Spacer(Modifier.height(8.dp))
            ActionButton("Sign out of everything", Icons.AutoMirrored.Rounded.Logout, color = C.Red) { Store.signOutAll(); refresh++; toast(context, "Signed out of every site.") }
        }

        SectionTitle("Download engine")
        Panel(padding = 16.dp) {
            SettingRow("yt-dlp ${version ?: "…"}", if (engine == "Ready") "Update when a site stops working. Sites change often." else engine) {
                if (updating) CircularProgressIndicator(Modifier.size(24.dp), color = C.Aqua, strokeWidth = 2.5.dp)
            }
            if (updateMsg != null) Text(updateMsg!!, color = C.Aqua, fontSize = 12.5.sp)
            Spacer(Modifier.height(6.dp))
            ActionButton(if (updating) "Updating…" else "Update engine now", Icons.Rounded.SystemUpdate, primary = true, enabled = !updating, modifier = Modifier.fillMaxWidth()) {
                updateMsg = null; EngineHost.updateInBackground { updateMsg = it }
            }
            Toggle("Update automatically every week", null, settings.autoUpdate) { v -> Store.update { it.copy(autoUpdate = v) } }
            Toggle("Use nightly builds", "Newest site fixes, a little less tested.", settings.nightly) { v -> Store.update { it.copy(nightly = v) } }
        }

        SectionTitle("Look")
        Panel(padding = 16.dp) {
            Toggle("Reduce motion", "Stops the placeholder animations.", settings.reduceMotion) { v -> Store.update { it.copy(reduceMotion = v) } }
        }

        SectionTitle("About")
        Panel(padding = 16.dp) {
            Text("Siphon " + BuildConfig.VERSION_NAME + " for Android", color = C.Text, fontWeight = FontWeight.Bold)
            Text("Grab anything, from anywhere.", color = C.Sub, fontSize = 12.sp)
            Spacer(Modifier.height(10.dp))
            if (appMsg != null) Text(appMsg!!, color = C.Aqua, fontSize = 12.5.sp, modifier = Modifier.padding(bottom = 6.dp))
            ActionButton(if (checkingApp) "Checking…" else "Check for a new Siphon", Icons.Rounded.SystemUpdate, enabled = !checkingApp, modifier = Modifier.fillMaxWidth()) {
                appMsg = null; scope.launch { appMsg = AppUpdate.checkNow(manual = true) }
            }
            Toggle("Tell me when a new Siphon is out", "Checks Siphon's GitHub page twice a day at most.", settings.checkUpdates) { v -> Store.update { it.copy(checkUpdates = v) } }
            Text(
                "Built on yt-dlp (Unlicense), Python (PSF), FFmpeg (LGPL/GPL), QuickJS (MIT) and youtubedl-android (GPL-3.0). " +
                    "Not supported: DRM services (Spotify, Apple Music, Netflix…), Discord message links (use the attachment link), whole playlists and profiles.",
                color = C.Dim, fontSize = 11.5.sp, lineHeight = 16.sp, modifier = Modifier.padding(top = 10.dp),
            )
        }
    }
}
