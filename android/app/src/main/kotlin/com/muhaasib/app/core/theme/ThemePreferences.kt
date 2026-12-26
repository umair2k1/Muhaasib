package com.muhaasib.app.core.theme

import com.muhaasib.app.core.security.KeyValueVault
import com.muhaasib.app.ui.theme.ThemeMode
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import javax.inject.Inject
import javax.inject.Singleton

data class ThemePreferenceState(
    val themeMode: ThemeMode = ThemeMode.SYSTEM,
    val dynamicColor: Boolean = false,
)

/**
 * Persists device appearance preferences (System / Light / Dark + optional Material You dynamic
 * color on Android 12+) in [KeyValueVault] so choices survive restarts and apply on login too.
 */
@Singleton
class ThemePreferences @Inject constructor(
    private val vault: KeyValueVault,
) {
    private val _state = MutableStateFlow(readStoredState())
    val state: StateFlow<ThemePreferenceState> = _state.asStateFlow()

    @Synchronized
    fun setThemeMode(mode: ThemeMode): Boolean {
        val current = _state.value
        val persisted = vault.commitBatch(puts = mapOf(KEY_THEME_MODE to mode.storageKey))
        if (persisted) {
            _state.value = current.copy(themeMode = mode)
        }
        return persisted
    }

    @Synchronized
    fun setDynamicColor(enabled: Boolean): Boolean {
        val current = _state.value
        val persisted = vault.commitBatch(puts = mapOf(KEY_DYNAMIC_COLOR to enabled.toString()))
        if (persisted) {
            _state.value = current.copy(dynamicColor = enabled)
        }
        return persisted
    }

    private fun readStoredState(): ThemePreferenceState {
        val mode = ThemeMode.fromStorageKey(vault.getString(KEY_THEME_MODE))
        val dynamic = vault.getString(KEY_DYNAMIC_COLOR)?.equals("true", ignoreCase = true) ?: false
        return ThemePreferenceState(themeMode = mode, dynamicColor = dynamic)
    }

    companion object {
        internal const val KEY_THEME_MODE = "app_theme_mode_v1"
        internal const val KEY_DYNAMIC_COLOR = "app_dynamic_color_v1"
    }
}
