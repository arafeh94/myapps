package com.arafeh.myapps

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.compositeOver

/** Every colour in the app comes from here. Values are those of Designs/my-apps/My Apps.figcraft. */
data class Palette(
    val background: Color, val header: Color, val card: Color, val text: Color, val muted: Color, val line: Color,
    val accent: Color, val onAccent: Color, val tonal: Color, val onTonal: Color, val bar: Color, val selected: Color, val alert: Color = Color(0xFFC5221F),
)

val Light = Palette(Color(0xFFD9E6DF), Color(0xFFBCD6C9), Color(0xFFEEF5F1), Color(0xFF17211C), Color(0xFF47534D), Color(0xFFC3D3CA),
    Color(0xFF00654A), Color.White, Color(0xFFBFDDCF), Color(0xFF00452F), Color(0xFFC9DBD1), Color(0xFF9CCBB4))
val Dark = Palette(Color(0xFF131415), Color(0xFF131415), Color(0xFF232627), Color(0xFFE8EAED), Color(0xFFA5AAB0), Color(0xFF303336),
    Color(0xFF5BD0A5), Color(0xFF00301F), Color(0xFF204438), Color(0xFFB5EED8), Color(0xFF1B1E1E), Color(0xFF2A5A48), Color(0xFFF2B8B5))

/** The top of an app page: the app's own dark colour, with light text on it. */
fun headerPalette(color: Color) = Dark.copy(background = color, header = color, card = Color.White.copy(alpha = .1f).compositeOver(color),
    text = Color.White, muted = Color(0xFFCDD1DE), line = Color.White.copy(alpha = .2f))

val LocalPalette = staticCompositionLocalOf { Light }

@Composable fun StoreTheme(content: @Composable () -> Unit) {
    val dark = isSystemInDarkTheme(); val p = if (dark) Dark else Light
    val scheme = if (dark) darkColorScheme(primary = p.accent, onPrimary = p.onAccent, surface = p.background, onSurface = p.text)
        else lightColorScheme(primary = p.accent, onPrimary = p.onAccent, surface = p.background, onSurface = p.text)
    MaterialTheme(colorScheme = scheme) { CompositionLocalProvider(LocalPalette provides p, content = content) }
}
