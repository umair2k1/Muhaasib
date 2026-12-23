package com.muhaasib.app.core.i18n

import com.muhaasib.app.core.security.KeyValueVault
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Persists selected UI locale per user ID in [KeyValueVault] so signing out or switching users
 * preserves each user's chosen language, while falling back to the last selected locale on the
 * signed-out login screen and defaulting to [AppLocale.ENGLISH].
 */
@Singleton
class LocalePreferences @Inject constructor(
    private val vault: KeyValueVault,
) {
    private val _activeLocale = MutableStateFlow(readStoredLocale(userId = null))
    val activeLocale: StateFlow<AppLocale> = _activeLocale.asStateFlow()

    @Synchronized
    fun activateUser(userId: String?): AppLocale {
        val resolved = readStoredLocale(userId)
        _activeLocale.value = resolved
        return resolved
    }

    @Synchronized
    fun setLocale(locale: AppLocale, userId: String?): Boolean {
        val puts = buildMap {
            put(KEY_LAST_LOCALE, locale.tag)
            userKey(userId)?.let { put(it, locale.tag) }
        }
        val persisted = vault.commitBatch(puts = puts)
        _activeLocale.value = locale
        return persisted
    }

    @Synchronized
    fun storedLocaleForUser(userId: String?): AppLocale = readStoredLocale(userId)

    private fun readStoredLocale(userId: String?): AppLocale {
        val perUserTag = userKey(userId)?.let { vault.getString(it) }
        if (!perUserTag.isNullOrBlank()) {
            return AppLocale.fromTag(perUserTag)
        }
        return AppLocale.fromTag(vault.getString(KEY_LAST_LOCALE))
    }

    private fun userKey(userId: String?): String? {
        val trimmed = userId?.trim()?.takeIf { it.isNotEmpty() } ?: return null
        return "$KEY_USER_LOCALE_PREFIX$trimmed"
    }

    companion object {
        internal const val KEY_LAST_LOCALE = "app_locale_last_v1"
        internal const val KEY_USER_LOCALE_PREFIX = "app_locale_user_v1_"
    }
}
