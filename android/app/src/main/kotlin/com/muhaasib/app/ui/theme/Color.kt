package com.muhaasib.app.ui.theme

import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Immutable
import androidx.compose.ui.graphics.Color

// Brand Light Palette — calm, confident deep teal adapted for high-contrast retail counters.
val BrandTealLight = Color(0xFF0B5D6B)
val BrandOnTealLight = Color(0xFFFFFFFF)
val BrandTealContainerLight = Color(0xFFCBEFF5)
val BrandOnTealContainerLight = Color(0xFF002026)

val BrandSlateLight = Color(0xFF436170)
val BrandOnSlateLight = Color(0xFFFFFFFF)
val BrandSlateContainerLight = Color(0xFFD6E7F0)
val BrandOnSlateContainerLight = Color(0xFF0C2531)

val BrandAmberLight = Color(0xFF8A5300)
val BrandOnAmberLight = Color(0xFFFFFFFF)
val BrandAmberContainerLight = Color(0xFFFFE7C2)
val BrandOnAmberContainerLight = Color(0xFF321B00)

val BrandErrorLight = Color(0xFFB3261E)
val BrandOnErrorLight = Color(0xFFFFFFFF)
val BrandErrorContainerLight = Color(0xFFFCE8E6)
val BrandOnErrorContainerLight = Color(0xFF410E0B)

// Brand Dark Palette — Google Recorder-inspired rich obsidian/charcoal tonal hierarchy.
val BrandTealDark = Color(0xFF7CD6E6)
val BrandOnTealDark = Color(0xFF003640)
val BrandTealContainerDark = Color(0xFF004E5C)
val BrandOnTealContainerDark = Color(0xFFB8EEFA)

val BrandSlateDark = Color(0xFFB4CAD6)
val BrandOnSlateDark = Color(0xFF1F333D)
val BrandSlateContainerDark = Color(0xFF304652)
val BrandOnSlateContainerDark = Color(0xFFD0E6F2)

val BrandAmberDark = Color(0xFFF6BD6C)
val BrandOnAmberDark = Color(0xFF4A2800)
val BrandAmberContainerDark = Color(0xFF693C00)
val BrandOnAmberContainerDark = Color(0xFFFFDDB0)

val BrandErrorDark = Color(0xFFF2B8B5)
val BrandOnErrorDark = Color(0xFF601410)
val BrandErrorContainerDark = Color(0xFF8C1D18)
val BrandOnErrorContainerDark = Color(0xFFF9DEDC)

val MuhaasibLightColorScheme = lightColorScheme(
    primary = BrandTealLight,
    onPrimary = BrandOnTealLight,
    primaryContainer = BrandTealContainerLight,
    onPrimaryContainer = BrandOnTealContainerLight,
    secondary = BrandSlateLight,
    onSecondary = BrandOnSlateLight,
    secondaryContainer = BrandSlateContainerLight,
    onSecondaryContainer = BrandOnSlateContainerLight,
    tertiary = BrandAmberLight,
    onTertiary = BrandOnAmberLight,
    tertiaryContainer = BrandAmberContainerLight,
    onTertiaryContainer = BrandOnAmberContainerLight,
    error = BrandErrorLight,
    onError = BrandOnErrorLight,
    errorContainer = BrandErrorContainerLight,
    onErrorContainer = BrandOnErrorContainerLight,
    background = Color(0xFFF5F7F8),
    onBackground = Color(0xFF171C1E),
    surface = Color(0xFFF5F7F8),
    onSurface = Color(0xFF171C1E),
    surfaceVariant = Color(0xFFDCE4E7),
    onSurfaceVariant = Color(0xFF3F484B),
    surfaceContainerLowest = Color(0xFFFFFFFF),
    surfaceContainerLow = Color(0xFFEFF3F5),
    surfaceContainer = Color(0xFFE9EEF0),
    surfaceContainerHigh = Color(0xFFE3E9EC),
    surfaceContainerHighest = Color(0xFFDDE4E7),
    outline = Color(0xFF6E797D),
    outlineVariant = Color(0xFFBFC8CC),
    inverseSurface = Color(0xFF2B3134),
    inverseOnSurface = Color(0xFFECF1F3),
    inversePrimary = BrandTealDark,
)

val MuhaasibDarkColorScheme = darkColorScheme(
    primary = BrandTealDark,
    onPrimary = BrandOnTealDark,
    primaryContainer = BrandTealContainerDark,
    onPrimaryContainer = BrandOnTealContainerDark,
    secondary = BrandSlateDark,
    onSecondary = BrandOnSlateDark,
    secondaryContainer = BrandSlateContainerDark,
    onSecondaryContainer = BrandOnSlateContainerDark,
    tertiary = BrandAmberDark,
    onTertiary = BrandOnAmberDark,
    tertiaryContainer = BrandAmberContainerDark,
    onTertiaryContainer = BrandOnAmberContainerDark,
    error = BrandErrorDark,
    onError = BrandOnErrorDark,
    errorContainer = BrandErrorContainerDark,
    onErrorContainer = BrandOnErrorContainerDark,
    background = Color(0xFF0E1113),
    onBackground = Color(0xFFE2E7EA),
    surface = Color(0xFF0E1113),
    onSurface = Color(0xFFE2E7EA),
    surfaceVariant = Color(0xFF252C30),
    onSurfaceVariant = Color(0xFFBFC8CC),
    surfaceContainerLowest = Color(0xFF090C0E),
    surfaceContainerLow = Color(0xFF161A1D),
    surfaceContainer = Color(0xFF1C2124),
    surfaceContainerHigh = Color(0xFF242A2E),
    surfaceContainerHighest = Color(0xFF2E353A),
    outline = Color(0xFF8A9398),
    outlineVariant = Color(0xFF3F484B),
    inverseSurface = Color(0xFFE2E7EA),
    inverseOnSurface = Color(0xFF2B3134),
    inversePrimary = BrandTealLight,
)

@Immutable
data class MuhaasibSemanticColors(
    val success: Color,
    val onSuccess: Color,
    val successContainer: Color,
    val onSuccessContainer: Color,
    val warning: Color,
    val onWarning: Color,
    val warningContainer: Color,
    val onWarningContainer: Color,
    val info: Color,
    val onInfo: Color,
    val infoContainer: Color,
    val onInfoContainer: Color,
)

val MuhaasibLightSemanticColors = MuhaasibSemanticColors(
    success = Color(0xFF146C43),
    onSuccess = Color(0xFFFFFFFF),
    successContainer = Color(0xFFD1F2E1),
    onSuccessContainer = Color(0xFF04391F),
    warning = Color(0xFF8A5300),
    onWarning = Color(0xFFFFFFFF),
    warningContainer = Color(0xFFFFE7C2),
    onWarningContainer = Color(0xFF361E00),
    info = Color(0xFF1D5A96),
    onInfo = Color(0xFFFFFFFF),
    infoContainer = Color(0xFFD6E7FA),
    onInfoContainer = Color(0xFF082747),
)

val MuhaasibDarkSemanticColors = MuhaasibSemanticColors(
    success = Color(0xFF7ADCA5),
    onSuccess = Color(0xFF00391F),
    successContainer = Color(0xFF0B5231),
    onSuccessContainer = Color(0xFFB7F5D2),
    warning = Color(0xFFF6BD6C),
    onWarning = Color(0xFF4A2800),
    warningContainer = Color(0xFF663B00),
    onWarningContainer = Color(0xFFFFDDB0),
    info = Color(0xFF9BC8FF),
    onInfo = Color(0xFF00305E),
    infoContainer = Color(0xFF0A467D),
    onInfoContainer = Color(0xFFD4E6FF),
)
