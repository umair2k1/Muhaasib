package com.muhaasib.app.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

private val MuhaasibLightColors = lightColorScheme(
    primary = Color(0xFF0F4C5C),
    onPrimary = Color.White,
    primaryContainer = Color(0xFFD2ECEF),
    onPrimaryContainer = Color(0xFF062932),
    secondary = Color(0xFF2B6CB0),
    onSecondary = Color.White,
    secondaryContainer = Color(0xFFDCEAFE),
    onSecondaryContainer = Color(0xFF0D2D52),
    tertiary = Color(0xFF2E7D32),
    error = Color(0xFFB3261E),
    background = Color(0xFFF6F8FA),
    surface = Color.White,
    surfaceVariant = Color(0xFFEAF0F5),
)

@Composable
fun MuhaasibTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = MuhaasibLightColors,
        content = content,
    )
}
