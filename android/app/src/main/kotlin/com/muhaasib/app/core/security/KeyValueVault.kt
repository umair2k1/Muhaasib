package com.muhaasib.app.core.security

import android.annotation.SuppressLint
import android.content.Context
import android.content.SharedPreferences
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import javax.inject.Singleton

interface KeyValueVault {
    fun getString(key: String): String?
    fun putString(key: String, value: String)
    fun putStringSync(key: String, value: String): Boolean
    fun commitBatch(puts: Map<String, String> = emptyMap(), removes: Set<String> = emptySet()): Boolean {
        var ok = true
        for ((k, v) in puts) {
            if (!putStringSync(k, v)) ok = false
        }
        for (k in removes) {
            if (!remove(k)) ok = false
        }
        return ok
    }
    fun remove(key: String): Boolean
    fun clear(): Boolean
}

@Singleton
class EncryptedPrefsKeyValueVault @Inject constructor(
    @ApplicationContext context: Context,
) : KeyValueVault {

    private val masterKey: MasterKey by lazy {
        MasterKey.Builder(context)
            .setKeyScheme(MasterKey.KeyScheme.AES256_GCM)
            .build()
    }

    private val prefs: SharedPreferences by lazy {
        EncryptedSharedPreferences.create(
            context,
            PREFS_FILE_NAME,
            masterKey,
            EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
            EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM,
        )
    }

    private val sessionPrefs: SharedPreferences by lazy {
        EncryptedSharedPreferences.create(
            context,
            SESSION_PREFS_FILE_NAME,
            masterKey,
            EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
            EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM,
        )
    }

    private fun prefsForKey(key: String): SharedPreferences =
        if (key in SESSION_KEYS) sessionPrefs else prefs

    override fun getString(key: String): String? = prefsForKey(key).getString(key, null)

    override fun putString(key: String, value: String) {
        prefsForKey(key).edit().putString(key, value).apply()
    }

    @SuppressLint("ApplySharedPref")
    override fun putStringSync(key: String, value: String): Boolean =
        prefsForKey(key).edit().putString(key, value).commit()

    @SuppressLint("ApplySharedPref")
    override fun commitBatch(puts: Map<String, String>, removes: Set<String>): Boolean {
        val allKeys = puts.keys + removes
        if (allKeys.isEmpty()) return true
        val byStore = allKeys.groupBy { prefsForKey(it) }
        var allCommitted = true
        for ((store, storeKeys) in byStore) {
            val editor = store.edit()
            for (k in storeKeys) {
                if (k in puts) {
                    editor.putString(k, puts.getValue(k))
                } else if (k in removes) {
                    editor.remove(k)
                }
            }
            if (!editor.commit()) {
                allCommitted = false
            }
        }
        return allCommitted
    }

    @SuppressLint("ApplySharedPref")
    override fun remove(key: String): Boolean = prefsForKey(key).edit().remove(key).commit()

    @SuppressLint("ApplySharedPref")
    override fun clear(): Boolean {
        val clearedMain = prefs.edit().clear().commit()
        val clearedSession = sessionPrefs.edit().clear().commit()
        return clearedMain && clearedSession
    }

    companion object {
        private const val PREFS_FILE_NAME = "muhaasib_secure_vault_v1"
        private const val SESSION_PREFS_FILE_NAME = "muhaasib_secure_session_v1"
        private val SESSION_KEYS = setOf("session_v1", "pending_durable_clear_v1")
    }
}
