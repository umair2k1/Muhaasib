package com.muhaasib.app.ui.theme

import android.os.Build
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialExpressiveTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.MotionScheme
import androidx.compose.material3.dynamicDarkColorScheme
import androidx.compose.material3.dynamicLightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.platform.LocalContext

/**
 * User-selectable appearance mode persisted locally in [com.muhaasib.app.core.theme.ThemePreferences].
 */
enum class ThemeMode(val storageKey: String) {
    SYSTEM("system"),
    LIGHT("light"),
    DARK("dark"),
    ;

    companion object {
        fun fromStorageKey(raw: String?): ThemeMode =
            entries.firstOrNull { it.storageKey.equals(raw?.trim(), ignoreCase = true) } ?: SYSTEM
    }
}

private val LocalMuhaasibSemanticColors = staticCompositionLocalOf { MuhaasibLightSemanticColors }
private val LocalMuhaasibIsDarkTheme = staticCompositionLocalOf { false }

object MuhaasibThemeTokens {
    val semanticColors: MuhaasibSemanticColors
        @Composable
        @ReadOnlyComposable
        get() = LocalMuhaasibSemanticColors.current

    val isDark: Boolean
        @Composable
        @ReadOnlyComposable
        get() = LocalMuhaasibIsDarkTheme.current
}

@Composable
fun MuhaasibTheme(
    themeMode: ThemeMode = ThemeMode.SYSTEM,
    dynamicColor: Boolean = false,
    content: @Composable () -> Unit,
) {
    val useDark = when (themeMode) {
        ThemeMode.SYSTEM -> isSystemInDarkTheme()
        ThemeMode.LIGHT -> false
        ThemeMode.DARK -> true
    }

    val colorScheme = when {
        dynamicColor && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S -> {
            val context = LocalContext.current
            if (useDark) dynamicDarkColorScheme(context) else dynamicLightColorScheme(context)
        }
        useDark -> MuhaasibDarkColorScheme
        else -> MuhaasibLightColorScheme
    }

    val semanticColors = if (useDark) MuhaasibDarkSemanticColors else MuhaasibLightSemanticColors

    CompositionLocalProvider(
        LocalMuhaasibSemanticColors provides semanticColors,
        LocalMuhaasibIsDarkTheme provides useDark,
    ) {
        MaterialExpressiveTheme(
            colorScheme = colorScheme,
            motionScheme = MotionScheme.expressive(),
            shapes = MuhaasibShapes,
            typography = MuhaasibTypography,
            content = content,
        )
    }
}

/**
 * Convenience alias exposing active Material color scheme when migrating existing helpers.
 */
@Composable
@ReadOnlyComposable
fun muhaasibSurfaceContainerColor() = MaterialTheme.colorScheme.surfaceContainerLow
