package com.arafeh.myapps

import android.graphics.BitmapFactory
import android.util.LruCache
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.util.lerp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException

object Icons {
    private fun line(name: String, vararg paths: String, width: Float = 2.2f) = ImageVector.Builder(name, 24.dp, 24.dp, 24f, 24f).apply {
        paths.forEach { addPath(PathParser().parsePathString(it).toNodes(), stroke = SolidColor(Color.Black), strokeLineWidth = width, strokeLineCap = StrokeCap.Round, strokeLineJoin = StrokeJoin.Round) }
    }.build()
    private fun solid(name: String, path: String) = ImageVector.Builder(name, 24.dp, 24.dp, 24f, 24f).apply {
        addPath(PathParser().parsePathString(path).toNodes(), fill = SolidColor(Color.Black))
    }.build()
    val Back = line("Back", "M15 5 L8 12 L15 19")
    val Arrow = line("Arrow", "M5 12 H19 M13 6 L19 12 L13 18")
    val Search = line("Search", "M17 11 A6.5 6.5 0 1 1 4 11 A6.5 6.5 0 1 1 17 11 M15.5 16 L20 20.5")
    val Next = line("Next", "M9 5 L16 12 L9 19")
    val Check = line("Check", "M5 12.5 L10 17.5 L19 7", width = 3f)
    val Phone = line("Phone", "M9 2.5 H15 A2.5 2.5 0 0 1 17.5 5 V19 A2.5 2.5 0 0 1 15 21.5 H9 A2.5 2.5 0 0 1 6.5 19 V5 A2.5 2.5 0 0 1 9 2.5 Z M11 18 H13", width = 1.8f)
    val Computer = line("Computer", "M5 4 H19 A2 2 0 0 1 21 6 V14 A2 2 0 0 1 19 16 H5 A2 2 0 0 1 3 14 V6 A2 2 0 0 1 5 4 Z M8.5 20 H15.5", width = 1.8f)
    val Close = line("Close", "M6 6 L18 18 M18 6 L6 18")
    val Download = line("Download", "M12 4 V15 M6.5 10 L12 15.5 L17.5 10 M5 20 H19")
    val Settings = line("Settings", "M3 7 H12 M18 7 H21 M3 17 H6 M12 17 H21 M15 4 A3 3 0 1 1 15 10 A3 3 0 1 1 15 4 M9 14 A3 3 0 1 1 9 20 A3 3 0 1 1 9 14")
    private fun sq(x: Int, y: Int) = "M${x + 2} $y H${x + 6} A2 2 0 0 1 ${x + 8} ${y + 2} V${y + 6} A2 2 0 0 1 ${x + 6} ${y + 8} H${x + 2} A2 2 0 0 1 $x ${y + 6} V${y + 2} A2 2 0 0 1 ${x + 2} $y Z"
    val Apps = solid("Apps", sq(3, 3) + sq(13, 3) + sq(3, 13) + sq(13, 13))
}

@Composable fun Words(text: String, size: Int = 14, color: Color = LocalPalette.current.text, bold: Boolean = false, modifier: Modifier = Modifier, lines: Int = Int.MAX_VALUE, align: TextAlign? = null) =
    Text(text, modifier, color, fontSize = size.sp, fontWeight = if (bold) FontWeight.SemiBold else FontWeight.Normal, lineHeight = (size * 1.35f).sp, maxLines = lines, overflow = TextOverflow.Ellipsis, textAlign = align)

enum class Kind { Main, Soft, Outline, Off }

/** 40dp to look at, at least 48dp to touch. */
@Composable fun Pill(text: String, modifier: Modifier = Modifier, kind: Kind = Kind.Main, onClick: () -> Unit) {
    val p = LocalPalette.current
    val (back, front) = when (kind) {
        Kind.Main -> p.accent to p.onAccent; Kind.Soft -> p.tonal to p.onTonal; Kind.Outline -> Color.Transparent to p.accent; Kind.Off -> p.card to p.muted
    }
    Box(modifier.heightIn(min = 48.dp).clickable(enabled = kind != Kind.Off, role = Role.Button, indication = null, interactionSource = null, onClick = onClick), Alignment.Center) {
        Box(Modifier.clip(CircleShape).background(back).then(if (kind == Kind.Outline) Modifier.border(1.dp, p.muted, CircleShape) else Modifier)
            .clickable(enabled = kind != Kind.Off, role = Role.Button, onClick = onClick).fillMaxWidth().heightIn(min = 40.dp).padding(horizontal = 14.dp, vertical = 9.dp), Alignment.Center) {
            Words(text, 14, front, true, lines = 1)
        }
    }
}

/** A ring of [across] in the middle, with the part from [start] degrees drawn in the accent colour. */
fun DrawScope.ring(p: Palette, across: Float, start: Float, sweep: Float, alpha: Float = 1f) {
    val b = 4.dp.toPx(); val z = Size(across - b, across - b); val at = Offset((size.width - z.width) / 2, (size.height - z.height) / 2)
    drawArc(p.line, 0f, 360f, false, at, z, alpha, Stroke(b))
    if (sweep > 0) drawArc(p.accent, start, sweep, false, at, z, alpha, Stroke(b, cap = StrokeCap.Round))
}

/** Moves on to each new amount instead of jumping there. */
@Composable fun filled(amount: Float) = animateFloatAsState(amount, tween(250, easing = LinearEasing), label = "filled")

/**
 * What a button turns into while its app downloads: it shrinks to a ring that fills, with a square to stop.
 * [shape] goes from 0 (the button) to 1 (the ring). Without an [amount] a short arc turns instead.
 */
@Composable fun RingButton(label: String, shape: Float, amount: Float?, button: Color, modifier: Modifier = Modifier, onClick: () -> Unit) {
    val p = LocalPalette.current
    val fill by filled(amount ?: 0f)
    val turn = if (amount == null) rememberInfiniteTransition(label = "turn").animateFloat(0f, 360f, infiniteRepeatable(tween(1_100, easing = LinearEasing)), label = "turn") else null
    Box(modifier.heightIn(min = 48.dp), Alignment.Center) {
        // Not before it is a ring: the second tap of a double tap on Update would stop it.
        Box(Modifier.size(48.dp).clip(CircleShape).clickable(enabled = shape == 1f, role = Role.Button, onClick = onClick).semantics {
            contentDescription = label
            progressBarRangeInfo = if (amount == null) ProgressBarRangeInfo.Indeterminate else ProgressBarRangeInfo(amount, 0f..1f)
        })
        Canvas(Modifier.fillMaxWidth().height(40.dp)) {
            val d = size.height
            if (shape < 1f) {
                val w = lerp(size.width, d, shape)
                drawRoundRect(button, Offset((size.width - w) / 2, 0f), Size(w, d), CornerRadius(d / 2), alpha = 1f - shape * shape)
            }
            val seen = ((shape - .5f) * 2).coerceIn(0f, 1f)
            if (seen > 0f) {
                if (turn == null) ring(p, d, -90f, 360f * fill, seen) else ring(p, d, turn.value - 90f, 90f, seen)
                val q = 10.dp.toPx()
                drawRoundRect(p.accent, Offset((size.width - q) / 2, (d - q) / 2), Size(q, q), CornerRadius(2.5.dp.toPx()), alpha = seen)
            }
        }
    }
}

@Composable fun Card(modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) =
    Column(modifier.fillMaxWidth().padding(horizontal = 12.dp).clip(RoundedCornerShape(24.dp)).background(LocalPalette.current.card).padding(vertical = 14.dp), content = content)

@Composable fun Heading(text: String, modifier: Modifier = Modifier, onClick: (() -> Unit)? = null) =
    Row(modifier.fillMaxWidth().then(if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier).padding(horizontal = 14.dp, vertical = 4.dp), Arrangement.SpaceBetween, Alignment.CenterVertically) {
        Words(text, 18, bold = true)
        if (onClick != null) Glyph(Icons.Arrow, null, LocalPalette.current.muted, 22.dp)
    }

@Composable fun Glyph(icon: ImageVector, label: String?, color: Color = LocalPalette.current.text, size: Dp = 24.dp) =
    androidx.compose.material3.Icon(icon, label, Modifier.size(size), color)

@Composable fun IconTap(icon: ImageVector, label: String, onClick: () -> Unit) =
    Box(Modifier.size(48.dp).clip(CircleShape).clickable(role = Role.Button, onClick = onClick), Alignment.Center) { Glyph(icon, label) }

private val memory = object : LruCache<String, ImageBitmap>(48 * 1024 * 1024) { override fun sizeOf(key: String, value: ImageBitmap) = value.width * value.height * 4 }

/** A picture from the store. Its address changes when the picture does, so it is kept on the phone. */
@Composable fun Picture(path: String?, modifier: Modifier = Modifier, label: String? = null, scale: ContentScale = ContentScale.Crop) {
    val context = LocalContext.current.applicationContext
    val image by produceState(path?.let { memory[it] }, path) {
        if (path != null && value == null) value = withContext(Dispatchers.IO) {
            try {
                val file = File(context.cacheDir, "pictures/" + path.replace(Regex("[^A-Za-z0-9.]"), "_"))
                if (!file.exists()) {
                    file.parentFile!!.mkdirs()
                    val part = File.createTempFile("picture", null, file.parentFile)
                    Store.connect(path).inputStream.use { i -> part.outputStream().use { i.copyTo(it) } }
                    part.renameTo(file)
                }
                BitmapFactory.decodeFile(file.path)?.asImageBitmap()?.also { memory.put(path, it) }
            } catch (_: IOException) { null }
        }
    }
    Box(modifier.background(LocalPalette.current.line)) { image?.let { Image(it, label, Modifier.matchParentSize(), contentScale = scale) } }
}

@Composable fun AppIcon(app: StoreApp, size: Dp, modifier: Modifier = Modifier) = Picture(app.icon, modifier.size(size).clip(RoundedCornerShape(size * .21f)))
