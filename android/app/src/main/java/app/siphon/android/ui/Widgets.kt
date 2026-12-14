package app.siphon.android.ui

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.KeyboardArrowDown
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

@Composable
fun Panel(modifier: Modifier = Modifier, padding: Dp = 18.dp, content: @Composable ColumnScope.() -> Unit) {
    Column(
        modifier.fillMaxWidth().clip(RoundedCornerShape(22.dp)).background(Brush.verticalGradient(listOf(C.Card2.copy(alpha = .92f), C.Card.copy(alpha = .92f))))
            .border(1.dp, C.Line, RoundedCornerShape(22.dp)).padding(padding),
        content = content,
    )
}

@Composable
fun SectionTitle(text: String, modifier: Modifier = Modifier) {
    Text(text.uppercase(), modifier = modifier, color = C.Dim, fontSize = 11.sp, fontWeight = FontWeight.Bold, letterSpacing = 1.6.sp)
}

@Composable
fun Chip(text: String, icon: ImageVector? = null, color: Color = C.Text, background: Color = C.Card3, border: Color = C.Line, enabled: Boolean = true, onClick: (() -> Unit)? = null) {
    Row(
        Modifier.clip(CircleShape).background(background).border(1.dp, border, CircleShape)
            .then(if (onClick != null && enabled) Modifier.clickable(onClick = onClick) else Modifier)
            .padding(horizontal = 12.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (icon != null) { Icon(icon, null, tint = if (enabled) color else C.Dim, modifier = Modifier.size(16.dp)); Spacer(Modifier.width(6.dp)) }
        Text(text, color = if (enabled) color else C.Dim, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, maxLines = 1)
    }
}

/** A chip that opens a menu of choices. */
@Composable
fun PickerChip(value: String, options: List<String>, selected: Int, enabled: Boolean = true, onPick: (Int) -> Unit) {
    var open by remember { mutableStateOf(false) }
    Box {
        Row(
            Modifier.clip(CircleShape).background(C.Card3).border(1.dp, C.Line, CircleShape)
                .clickable(enabled = enabled) { open = true }.padding(start = 12.dp, end = 8.dp, top = 8.dp, bottom = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(value, color = if (enabled) C.Text else C.Dim, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, maxLines = 1)
            Icon(Icons.Rounded.KeyboardArrowDown, null, tint = C.Sub, modifier = Modifier.size(18.dp))
        }
        SiphonMenu(open, { open = false }, options, selected) { onPick(it); open = false }
    }
}

@Composable
fun SiphonMenu(open: Boolean, onDismiss: () -> Unit, options: List<String>, selected: Int, onPick: (Int) -> Unit) {
    DropdownMenu(open, onDismiss, modifier = Modifier.background(C.Card2).border(1.dp, C.Line, RoundedCornerShape(4.dp))) {
        options.forEachIndexed { i, o ->
            DropdownMenuItem(
                text = { Text(o, color = if (i == selected) C.Aqua else C.Text, fontWeight = if (i == selected) FontWeight.Bold else FontWeight.Normal) },
                onClick = { onPick(i) },
            )
        }
    }
}

@Composable
fun SettingRow(title: String, detail: String? = null, modifier: Modifier = Modifier, trailing: @Composable () -> Unit) {
    Row(modifier.fillMaxWidth().padding(vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f).padding(end = 12.dp)) {
            Text(title, color = C.Text, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
            if (detail != null) Text(detail, color = C.Sub, fontSize = 12.5.sp, lineHeight = 17.sp, modifier = Modifier.padding(top = 2.dp))
        }
        trailing()
    }
}

@Composable
fun Toggle(title: String, detail: String? = null, checked: Boolean, onChange: (Boolean) -> Unit) {
    SettingRow(title, detail, Modifier.clickable { onChange(!checked) }) {
        Switch(
            checked = checked, onCheckedChange = onChange,
            colors = SwitchDefaults.colors(checkedThumbColor = C.Bg, checkedTrackColor = C.Aqua, uncheckedThumbColor = C.Sub, uncheckedTrackColor = C.Card3, uncheckedBorderColor = C.Line2),
        )
    }
}

@Composable
fun StatusChip(text: String, color: Color) {
    val c by animateColorAsState(color, tween(300), label = "status")
    Row(
        Modifier.clip(CircleShape).background(c.copy(alpha = .12f)).border(1.dp, c.copy(alpha = .35f), CircleShape).padding(horizontal = 10.dp, vertical = 5.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(7.dp).clip(CircleShape).background(c))
        Spacer(Modifier.width(6.dp))
        Text(text, color = c, fontSize = 11.sp, fontWeight = FontWeight.Bold, letterSpacing = 1.2.sp)
    }
}

@Composable
fun ActionButton(text: String, icon: ImageVector? = null, primary: Boolean = false, color: Color = C.Text, enabled: Boolean = true, modifier: Modifier = Modifier, onClick: () -> Unit) {
    val shape = RoundedCornerShape(14.dp)
    Row(
        modifier.clip(shape)
            .background(if (primary) Brush.horizontalGradient(listOf(C.Aqua, C.Violet)) else Brush.linearGradient(listOf(C.Card3, C.Card3)))
            .border(BorderStroke(1.dp, if (primary) Color.Transparent else C.Line), shape)
            .clickable(enabled = enabled, onClick = onClick).padding(horizontal = 14.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.Center,
    ) {
        val tint = if (!enabled) C.Dim else if (primary) C.Bg else color
        if (icon != null) { Icon(icon, null, tint = tint, modifier = Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)) }
        Text(text, color = tint, fontSize = 14.sp, fontWeight = FontWeight.Bold, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
fun GradientProgress(percent: Double, modifier: Modifier = Modifier) {
    val shape = CircleShape
    Box(modifier.fillMaxWidth().height(6.dp).clip(shape).background(C.Card3)) {
        if (percent >= 0) {
            val p by animateFloatAsState((percent / 100).toFloat().coerceIn(0f, 1f), tween(350), label = "progress")
            Box(Modifier.fillMaxWidth(p).height(6.dp).clip(shape).background(Brush.horizontalGradient(listOf(C.Aqua, C.Sky, C.Violet))))
        } else {
            androidx.compose.material3.LinearProgressIndicator(Modifier.fillMaxWidth().height(6.dp), color = C.Lilac, trackColor = C.Card3)
        }
    }
}

val ContentPadding = PaddingValues(start = 18.dp, end = 18.dp, top = 8.dp, bottom = 120.dp)
