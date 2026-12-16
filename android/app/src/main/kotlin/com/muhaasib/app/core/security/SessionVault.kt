package com.muhaasib.app.core.security

import com.muhaasib.app.BuildConfig
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

@Serializable
data class StoredSession(
    val accessToken: String,
    val refreshToken: String,
    val expiresAt: String,
    val userId: String,
    val displayName: String,
    val tenantId: String,
    val allBranches: Boolean,
    val branchIds: List<String>,
    val permissions: List<String>,
    val isOwner: Boolean,
    val deviceId: String,
    val activeBranchId: String? = null,
)

/**
 * Encrypted token and session metadata storage backed by EncryptedSharedPreferences / Keystore.
 * Never logs or exposes plaintext tokens outside authorized HTTP interceptors.
 */
@Singleton
class SessionVault @Inject constructor(
    private val vault: KeyValueVault,
) {
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }

    @Synchronized
    fun getOrCreateDeviceId(): String {
        val existing = vault.getString(KEY_DEVICE_ID)?.trim()
        if (!existing.isNullOrEmpty()) return existing
        val generated = "android-${UUID.randomUUID()}"
        vault.putString(KEY_DEVICE_ID, generated)
        return generated
    }

    @Synchronized
    fun getServerBaseUrl(): String =
        vault.getString(KEY_SERVER_URL)?.trim()?.takeIf { it.isNotEmpty() } ?: BuildConfig.DEFAULT_BASE_URL

    @Synchronized
    fun setServerBaseUrl(url: String) {
        val normalized = normalizeBaseUrl(url)
        vault.putString(KEY_SERVER_URL, normalized)
    }

    @Synchronized
    fun getSession(): StoredSession? {
        val raw = vault.getString(KEY_SESSION_JSON) ?: return null
        return runCatching { json.decodeFromString<StoredSession>(raw) }.getOrNull()
    }

    @Synchronized
    fun saveSession(session: StoredSession) {
        val currentActiveBranch = session.activeBranchId ?: getSession()?.activeBranchId
        val next = session.copy(
            activeBranchId = resolveValidActiveBranch(currentActiveBranch, session.branchIds),
        )
        vault.putString(KEY_SESSION_JSON, json.encodeToString(next))
    }

    @Synchronized
    fun updateActiveBranch(branchId: String) {
        val current = getSession() ?: return
        vault.putString(KEY_SESSION_JSON, json.encodeToString(current.copy(activeBranchId = branchId)))
    }

    @Synchronized
    fun clearSession() {
        vault.remove(KEY_SESSION_JSON)
    }

    private fun resolveValidActiveBranch(candidate: String?, allowedBranches: List<String>): String? {
        if (!candidate.isNullOrBlank()) return candidate
        return allowedBranches.firstOrNull()
    }

    companion object {
        private const val KEY_SESSION_JSON = "session_v1"
        private const val KEY_DEVICE_ID = "device_id_v1"
        private const val KEY_SERVER_URL = "server_base_url_v1"

        fun normalizeBaseUrl(raw: String): String {
            val trimmed = raw.trim().trimEnd('/')
            return if (trimmed.isEmpty()) BuildConfig.DEFAULT_BASE_URL else trimmed
        }
    }
}
