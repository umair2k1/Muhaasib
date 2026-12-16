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
    fun remove(key: String): Boolean
    fun clear(): Boolean
}

@Singleton
class EncryptedPrefsKeyValueVault @Inject constructor(
    @ApplicationContext context: Context,
) : KeyValueVault {

    private val prefs: SharedPreferences by lazy {
        val masterKey = MasterKey.Builder(context)
            .setKeyScheme(MasterKey.KeyScheme.AES256_GCM)
            .build()

        EncryptedSharedPreferences.create(
            context,
            PREFS_FILE_NAME,
            masterKey,
            EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
            EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM,
        )
    }

    override fun getString(key: String): String? = prefs.getString(key, null)

    override fun putString(key: String, value: String) {
        prefs.edit().putString(key, value).apply()
    }

    @SuppressLint("ApplySharedPref")
    override fun putStringSync(key: String, value: String): Boolean =
        prefs.edit().putString(key, value).commit()

    @SuppressLint("ApplySharedPref")
    override fun remove(key: String): Boolean = prefs.edit().remove(key).commit()

    @SuppressLint("ApplySharedPref")
    override fun clear(): Boolean = prefs.edit().clear().commit()

    companion object {
        private const val PREFS_FILE_NAME = "muhaasib_secure_vault_v1"
    }
}
