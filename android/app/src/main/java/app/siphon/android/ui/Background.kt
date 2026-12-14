package app.siphon.android.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color

object C {
    val Bg = Color(0xFF0B0D16); val Bg2 = Color(0xFF090A10)
    val Card = Color(0xFF151824); val Card2 = Color(0xFF1D2132); val Card3 = Color(0xFF212538)
    val Line = Color(0xFF292E44); val Line2 = Color(0xFF3D4562)
    val Text = Color(0xFFE9ECF5); val Sub = Color(0xFF9CA3B8); val Dim = Color(0xFF676E86)
    val Aqua = Color(0xFF2DE2C0); val Violet = Color(0xFF7C6CFF); val Lilac = Color(0xFFA39BFF); val Blue = Color(0xFF5B4BF0); val Sky = Color(0xFF7DD3FC)
    val Red = Color(0xFFF2546E); val Amber = Color(0xFFE2C26A); val Green = Color(0xFF4BE3A2)
}

/** Dark navy background with soft aqua and violet light, like the desktop window. */
@Composable
fun SiphonBackground(content: @Composable BoxScope.() -> Unit) {
    Box(Modifier.fillMaxSize().background(C.Bg)) {
        Canvas(Modifier.fillMaxSize()) {
            drawCircle(Brush.radialGradient(listOf(Color(0x332DE2C0), Color.Transparent), center = Offset(size.width * .05f, size.height * .08f), radius = size.width * .8f), radius = size.width * .8f, center = Offset(size.width * .05f, size.height * .08f))
            drawCircle(Brush.radialGradient(listOf(Color(0x407C6CFF), Color.Transparent), center = Offset(size.width * .95f, size.height * .2f), radius = size.width * .9f), radius = size.width * .9f, center = Offset(size.width * .95f, size.height * .2f))
            drawRect(Brush.verticalGradient(listOf(Color.Transparent, Color(0xCC090A10)), startY = size.height * .55f, endY = size.height))
        }
        content()
    }
}
