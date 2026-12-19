package com.example.windows.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp

val ObsidianBg = Color(0xFF0A0D12)
val SlateSurface = Color(0xFF131822)
val SlateSurfaceHigh = Color(0xFF1C2331)
val SlateBorder = Color(0xFF283246)
val CyanAccent = Color(0xFF00E5FF)
val CyanDim = Color(0xFF004D5A)
val EmeraldOnline = Color(0xFF00E676)
val AmberWarn = Color(0xFFFFC400)
val CoralDanger = Color(0xFFFF5252)
val TextPrimary = Color(0xFFF3F6FC)
val TextSecondary = Color(0xFF9AA7BD)

private val HighContrastDarkScheme = darkColorScheme(
    primary = CyanAccent,
    onPrimary = Color(0xFF001F24),
    primaryContainer = CyanDim,
    onPrimaryContainer = Color(0xFFB8F8FF),
    secondary = Color(0xFF69F0AE),
    onSecondary = Color(0xFF002111),
    secondaryContainer = Color(0xFF113826),
    onSecondaryContainer = Color(0xFFB9F6CA),
    tertiary = Color(0xFFB388FF),
    background = ObsidianBg,
    onBackground = TextPrimary,
    surface = SlateSurface,
    onSurface = TextPrimary,
    surfaceVariant = SlateSurfaceHigh,
    onSurfaceVariant = TextSecondary,
    outline = SlateBorder,
    error = CoralDanger,
    onError = Color(0xFF2B0003)
)

private val HubTypography = Typography(
    headlineSmall = TextStyle(
        fontFamily = FontFamily.SansSerif,
        fontWeight = FontWeight.Bold,
        fontSize = 22.sp,
        lineHeight = 28.sp
    ),
    titleMedium = TextStyle(
        fontFamily = FontFamily.SansSerif,
        fontWeight = FontWeight.SemiBold,
        fontSize = 16.sp,
        lineHeight = 22.sp
    ),
    bodyMedium = TextStyle(
        fontFamily = FontFamily.SansSerif,
        fontWeight = FontWeight.Normal,
        fontSize = 14.sp,
        lineHeight = 20.sp
    ),
    labelMedium = TextStyle(
        fontFamily = FontFamily.SansSerif,
        fontWeight = FontWeight.Medium,
        fontSize = 12.sp,
        lineHeight = 16.sp
    )
)

@Composable
fun PcControlHubTheme(
    content: @Composable () -> Unit
) {
    MaterialTheme(
        colorScheme = HighContrastDarkScheme,
        typography = HubTypography,
        content = content
    )
}
