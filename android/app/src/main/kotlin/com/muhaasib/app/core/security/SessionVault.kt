package com.muhaasib.app.core.security

import com.muhaasib.app.BuildConfig
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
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
    val serverBaseUrl: String = "",
)

/**
 * Encrypted token and session metadata storage backed by EncryptedSharedPreferences / Keystore.
 * Never logs or exposes plaintext tokens outside authorized HTTP interceptors.
 *
 * Tracks a monotonic session generation that increments on every new login and every sign-out
 * so delayed token refreshes, HTTP retries, or background sync commits from a retired login
 * cannot overwrite or repopulate state for a signed-out or replacement session.
 */
@Singleton
class SessionVault @Inject constructor(
    private val vault: KeyValueVault,
) {
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    private var sessionGeneration: Long = 0L
    private var cachedSession: StoredSession? = null
    private var pendingDurableClear: Boolean = false
    private val _sessionFlow = MutableStateFlow<StoredSession?>(null)
    val sessionFlow: StateFlow<StoredSession?> = _sessionFlow.asStateFlow()
    private val _generationFlow = MutableStateFlow(0L)
    val generationFlow: StateFlow<Long> = _generationFlow.asStateFlow()

    init {
        if (vault.getString(KEY_PENDING_DURABLE_CLEAR) == "1") {
            if (vault.remove(KEY_SESSION_JSON)) {
                vault.remove(KEY_PENDING_DURABLE_CLEAR)
                pendingDurableClear = false
            } else {
                pendingDurableClear = true
            }
        } else {
            val existing = readSessionFromVault()
            if (existing != null) {
                sessionGeneration = 1L
                val reconciled = reconcileSessionBranches(existing, fallbackActiveBranch = existing.activeBranchId)
                cachedSession = reconciled
                _sessionFlow.value = reconciled
            }
        }
        _generationFlow.value = sessionGeneration
    }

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
    fun currentGeneration(): Long = sessionGeneration

    @Synchronized
    fun snapshotWithGeneration(): Pair<Long, StoredSession?> = sessionGeneration to cachedSession

    @Synchronized
    fun getSession(): StoredSession? = cachedSession

    @Synchronized
    fun reloadFromVault(): StoredSession? {
        if (pendingDurableClear || vault.getString(KEY_PENDING_DURABLE_CLEAR) == "1") {
            return cachedSession
        }
        val loaded = readSessionFromVault()
        cachedSession = loaded
        _sessionFlow.value = loaded
        return loaded
    }

    /**
     * Persists a newly authenticated login session, advancing the session generation.
     * Returns null if [expectedServerUrl] no longer matches the configured server base URL.
     */
    @Synchronized
    fun saveNewSession(session: StoredSession, expectedServerUrl: String? = null): Long? {
        if (expectedServerUrl != null && getServerBaseUrl() != normalizeBaseUrl(expectedServerUrl)) {
            return null
        }
        sessionGeneration += 1L
        _generationFlow.value = sessionGeneration
        val pinnedUrl = normalizeBaseUrl(session.serverBaseUrl.ifBlank { getServerBaseUrl() })
        val next = reconcileSessionBranches(session.copy(serverBaseUrl = pinnedUrl), fallbackActiveBranch = null)
        writeSessionLocked(next)
        return sessionGeneration
    }

    @Synchronized
    fun saveSession(session: StoredSession) {
        val existing = cachedSession
        if (existing == null || existing.userId != session.userId || existing.tenantId != session.tenantId) {
            sessionGeneration += 1L
            _generationFlow.value = sessionGeneration
        }
        val pinnedUrl = normalizeBaseUrl(session.serverBaseUrl.ifBlank { existing?.serverBaseUrl?.ifBlank { getServerBaseUrl() } ?: getServerBaseUrl() })
        val next = reconcileSessionBranches(session.copy(serverBaseUrl = pinnedUrl), fallbackActiveBranch = existing?.activeBranchId)
        writeSessionLocked(next)
    }

    @Synchronized
    fun saveRefreshedSessionIfGeneration(expectedGeneration: Long, updated: StoredSession): Boolean {
        val existing = cachedSession ?: return false
        if (sessionGeneration != expectedGeneration) {
            return false
        }
        val expectedUrl = existing.serverBaseUrl.takeIf { it.isNotBlank() }?.let(::normalizeBaseUrl)
        if (expectedUrl != null && normalizeBaseUrl(getServerBaseUrl()) != expectedUrl) {
            return false
        }
        // Prefer the latest stored activeBranchId so a user branch switch while refresh is in flight is preserved.
        val candidate = updated.copy(
            activeBranchId = existing.activeBranchId ?: updated.activeBranchId,
            serverBaseUrl = existing.serverBaseUrl.ifBlank { updated.serverBaseUrl },
        )
        val next = reconcileSessionBranches(candidate, fallbackActiveBranch = existing.activeBranchId)
        writeSessionLocked(next)
        return true
    }

    @Synchronized
    fun updateSessionMetadataIfGeneration(
        expectedGeneration: Long,
        transform: (StoredSession) -> StoredSession,
    ): StoredSession? {
        val existing = cachedSession ?: return null
        if (sessionGeneration != expectedGeneration) {
            return null
        }
        val transformed = transform(existing)
        val next = reconcileSessionBranches(transformed, fallbackActiveBranch = existing.activeBranchId)
        writeSessionLocked(next)
        return next
    }

    @Synchronized
    fun reconcileActiveBranchFromSync(
        expectedGeneration: Long,
        activeAllowedBranchIds: List<String>,
        preferredBranchId: String?,
    ): StoredSession? {
        val existing = cachedSession ?: return null
        if (sessionGeneration != expectedGeneration) {
            return null
        }
        val permittedActiveIds = if (existing.allBranches) {
            activeAllowedBranchIds
        } else {
            activeAllowedBranchIds.filter { it in existing.branchIds }
        }
        val currentActive = existing.activeBranchId?.trim()?.takeIf { it.isNotEmpty() }
        val nextActive = if (currentActive != null && currentActive in permittedActiveIds) {
            currentActive
        } else {
            preferredBranchId?.takeIf { it in permittedActiveIds }
                ?: permittedActiveIds.firstOrNull()
        }
        if (nextActive == existing.activeBranchId) {
            return existing
        }
        val updated = existing.copy(activeBranchId = nextActive)
        writeSessionLocked(updated)
        return updated
    }

    @Synchronized
    fun updateActiveBranch(branchId: String) {
        val current = cachedSession ?: return
        val requested = branchId.trim().takeIf { it.isNotEmpty() }
        val candidate = if (current.allBranches) {
            requested
        } else {
            if (requested != null && requested in current.branchIds) requested else current.activeBranchId
        }
        val valid = resolveValidActiveBranch(candidate, current.allBranches, current.branchIds)
        writeSessionLocked(current.copy(activeBranchId = valid))
    }

    /**
     * Retires an active session generation immediately before clearing persisted state/caches.
     */
    @Synchronized
    fun retireSessionGenerationIfMatches(expectedGeneration: Long) {
        if (sessionGeneration == expectedGeneration) {
            sessionGeneration += 1L
            _generationFlow.value = sessionGeneration
        }
    }

    @Synchronized
    fun clearSession(): Boolean {
        if (cachedSession == null && !pendingDurableClear && vault.getString(KEY_PENDING_DURABLE_CLEAR) != "1") {
            return false
        }
        if (!vault.remove(KEY_SESSION_JSON)) {
            pendingDurableClear = true
            vault.putStringSync(KEY_PENDING_DURABLE_CLEAR, "1")
            return false
        }
        pendingDurableClear = false
        vault.remove(KEY_PENDING_DURABLE_CLEAR)
        cachedSession = null
        sessionGeneration += 1L
        _generationFlow.value = sessionGeneration
        _sessionFlow.value = null
        return true
    }

    @Synchronized
    fun clearSessionIfGeneration(expectedGeneration: Long): Boolean {
        if (sessionGeneration != expectedGeneration || (cachedSession == null && !pendingDurableClear)) {
            return false
        }
        if (!vault.remove(KEY_SESSION_JSON)) {
            pendingDurableClear = true
            vault.putStringSync(KEY_PENDING_DURABLE_CLEAR, "1")
            return false
        }
        pendingDurableClear = false
        vault.remove(KEY_PENDING_DURABLE_CLEAR)
        cachedSession = null
        sessionGeneration += 1L
        _generationFlow.value = sessionGeneration
        _sessionFlow.value = null
        return true
    }

    data class SessionExpiryResult(
        val generationMatched: Boolean,
        val durableRemoved: Boolean,
        val isDurablyFenced: Boolean = durableRemoved,
    )

    /**
     * Marks an expired/rejected session invalidated in memory immediately so the UI signs out and
     * notifies listeners even when durable credential removal fails and remains pending retry.
     */
    @Synchronized
    fun expireSessionIfGeneration(expectedGeneration: Long): SessionExpiryResult {
        if (sessionGeneration != expectedGeneration || (cachedSession == null && !pendingDurableClear)) {
            return SessionExpiryResult(generationMatched = false, durableRemoved = true, isDurablyFenced = true)
        }
        val removed = vault.remove(KEY_SESSION_JSON)
        val fenced = if (removed) {
            pendingDurableClear = false
            vault.remove(KEY_PENDING_DURABLE_CLEAR)
            true
        } else {
            pendingDurableClear = true
            vault.putStringSync(KEY_PENDING_DURABLE_CLEAR, "1")
        }
        cachedSession = null
        sessionGeneration += 1L
        _generationFlow.value = sessionGeneration
        _sessionFlow.value = null
        return SessionExpiryResult(
            generationMatched = true,
            durableRemoved = removed,
            isDurablyFenced = fenced,
        )
    }

    @Synchronized
    fun retryPendingDurableClear(): Boolean {
        if (!pendingDurableClear && vault.getString(KEY_PENDING_DURABLE_CLEAR) != "1") {
            return true
        }
        if (cachedSession != null) {
            // A replacement session is now active; do not delete it or report an old retired cleanup failure.
            pendingDurableClear = false
            vault.remove(KEY_PENDING_DURABLE_CLEAR)
            return true
        }
        return if (vault.remove(KEY_SESSION_JSON)) {
            pendingDurableClear = false
            vault.remove(KEY_PENDING_DURABLE_CLEAR)
            true
        } else {
            pendingDurableClear = true
            vault.putStringSync(KEY_PENDING_DURABLE_CLEAR, "1")
            false
        }
    }

    @Synchronized
    fun setPendingCachePurge(pending: Boolean) {
        if (pending) {
            vault.putStringSync(KEY_PENDING_CACHE_PURGE, "1")
        } else {
            vault.remove(KEY_PENDING_CACHE_PURGE)
        }
    }

    @Synchronized
    fun hasPendingCachePurge(): Boolean = vault.getString(KEY_PENDING_CACHE_PURGE) == "1"

    private fun readSessionFromVault(): StoredSession? {
        val raw = vault.getString(KEY_SESSION_JSON) ?: return null
        return runCatching { json.decodeFromString<StoredSession>(raw) }.getOrNull()
    }

    private fun writeSessionLocked(session: StoredSession) {
        pendingDurableClear = false
        vault.remove(KEY_PENDING_DURABLE_CLEAR)
        cachedSession = session
        vault.putString(KEY_SESSION_JSON, json.encodeToString(session))
        _sessionFlow.value = session
    }

    private fun reconcileSessionBranches(
        session: StoredSession,
        fallbackActiveBranch: String?,
    ): StoredSession {
        val candidate = session.activeBranchId ?: fallbackActiveBranch
        return session.copy(
            activeBranchId = resolveValidActiveBranch(candidate, session.allBranches, session.branchIds),
        )
    }

    private fun resolveValidActiveBranch(
        candidate: String?,
        allBranches: Boolean,
        allowedBranches: List<String>,
    ): String? {
        val trimmed = candidate?.trim()?.takeIf { it.isNotEmpty() }
        return if (allBranches) {
            trimmed ?: allowedBranches.firstOrNull()
        } else {
            trimmed?.takeIf { it in allowedBranches } ?: allowedBranches.firstOrNull()
        }
    }

    companion object {
        private const val KEY_SESSION_JSON = "session_v1"
        private const val KEY_DEVICE_ID = "device_id_v1"
        private const val KEY_SERVER_URL = "server_base_url_v1"
        private const val KEY_PENDING_DURABLE_CLEAR = "pending_durable_clear_v1"
        private const val KEY_PENDING_CACHE_PURGE = "pending_cache_purge_v1"

        fun normalizeBaseUrl(raw: String): String {
            val trimmed = raw.trim().trimEnd('/')
            return if (trimmed.isEmpty()) BuildConfig.DEFAULT_BASE_URL else trimmed
        }

        fun matchesSessionOrigin(requestUrl: HttpUrl, sessionBaseUrl: String): Boolean {
            val trimmed = sessionBaseUrl.trim()
            if (trimmed.isEmpty()) return true
            val parsedBase = normalizeBaseUrl(trimmed).toHttpUrlOrNull() ?: return false
            val basePrefix = parsedBase.encodedPath.trimEnd('/') + "/"
            return requestUrl.scheme == parsedBase.scheme
                && requestUrl.host == parsedBase.host
                && requestUrl.port == parsedBase.port
                && (requestUrl.encodedPath == parsedBase.encodedPath
                    || requestUrl.encodedPath.startsWith(basePrefix))
        }
    }
}
