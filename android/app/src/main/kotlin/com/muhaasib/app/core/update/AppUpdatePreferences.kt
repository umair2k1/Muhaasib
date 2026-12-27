package com.muhaasib.app.core.update

import android.content.Context
import android.content.SharedPreferences
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Lightweight local persistence for update check throttling, dismissed version banners,
 * and pending cached APK metadata (non-sensitive device preferences only).
 */
@Singleton
class AppUpdatePreferences @Inject constructor(
    @ApplicationContext context: Context,
) {
    private val prefs: SharedPreferences =
        context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)

    var lastCheckEpochMs: Long
        get() = prefs.getLong(KEY_LAST_CHECK_EPOCH_MS, 0L)
        set(value) {
            prefs.edit().putLong(KEY_LAST_CHECK_EPOCH_MS, value.coerceAtLeast(0L)).apply()
        }

    var dismissedVersionCode: Int
        get() = prefs.getInt(KEY_DISMISSED_VERSION_CODE, 0)
        set(value) {
            prefs.edit().putInt(KEY_DISMISSED_VERSION_CODE, value.coerceAtLeast(0)).apply()
        }

    fun clearDismissedIfOlderThan(versionCode: Int) {
        if (dismissedVersionCode in 1 until versionCode) {
            dismissedVersionCode = 0
        }
    }

    var pendingApkVersionCode: Int
        get() = prefs.getInt(KEY_PENDING_APK_VERSION_CODE, 0)
        set(value) {
            prefs.edit().putInt(KEY_PENDING_APK_VERSION_CODE, value.coerceAtLeast(0)).apply()
        }

    fun clearPendingApk() {
        prefs.edit().remove(KEY_PENDING_APK_VERSION_CODE).apply()
    }

    companion object {
        private const val PREFS_NAME = "muhaasib_app_update_prefs"
        private const val KEY_LAST_CHECK_EPOCH_MS = "last_check_epoch_ms"
        private const val KEY_DISMISSED_VERSION_CODE = "dismissed_version_code"
        private const val KEY_PENDING_APK_VERSION_CODE = "pending_apk_version_code"
    }
}
