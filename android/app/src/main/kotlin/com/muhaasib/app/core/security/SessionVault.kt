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
import java.security.MessageDigest
import java.util.Locale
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
        val marker = vault.getString(KEY_PENDING_DURABLE_CLEAR)
        val diskRaw = vault.getString(KEY_SESSION_JSON)
        if (marker != null) {
            if (diskRaw == null) {
                vault.remove(KEY_PENDING_DURABLE_CLEAR)
                pendingDurableClear = false
            } else if (marker == LEGACY_PENDING_CLEAR_MARKER || marker == sessionFingerprint(diskRaw)) {
                if (vault.commitBatch(removes = setOf(KEY_SESSION_JSON, KEY_PENDING_DURABLE_CLEAR))) {
                    pendingDurableClear = false
                } else {
                    pendingDurableClear = true
                }
            } else {
                // Marker belonged to a retired predecessor session; preserve the replacement session.
                vault.remove(KEY_PENDING_DURABLE_CLEAR)
                pendingDurableClear = false
                restoreExistingSessionLocked(diskRaw)
            }
        } else if (diskRaw != null) {
            restoreExistingSessionLocked(diskRaw)
        }
        _generationFlow.value = sessionGeneration
    }

    private fun restoreExistingSessionLocked(raw: String) {
        val existing = runCatching { json.decodeFromString<StoredSession>(raw) }.getOrNull()
        if (existing != null) {
            sessionGeneration = 1L
            val reconciled = reconcileSessionBranches(existing, fallbackActiveBranch = existing.activeBranchId)
            cachedSession = reconciled
            _sessionFlow.value = reconciled
        }
    }

    @Synchronized
    fun getOrCreateDeviceId(): String {
        val existing = vault.getString(KEY_DEVICE_ID)?.trim()
        if (!existing.isNullOrEmpty()) return existing
        val generated = "android-${UUID.randomUUID()}"
        if (!vault.putStringSync(KEY_DEVICE_ID, generated)) {
            vault.putString(KEY_DEVICE_ID, generated)
        }
        return generated
    }

    @Synchronized
    fun getServerBaseUrl(): String =
        vault.getString(KEY_SERVER_URL)?.trim()?.takeIf { it.isNotEmpty() } ?: BuildConfig.DEFAULT_BASE_URL

    @Synchronized
    fun setServerBaseUrl(url: String) {
        val normalized = normalizeBaseUrl(url)
        if (!vault.putStringSync(KEY_SERVER_URL, normalized)) {
            vault.putString(KEY_SERVER_URL, normalized)
        }
    }

    @Synchronized
    fun currentGeneration(): Long = sessionGeneration

    @Synchronized
    fun snapshotWithGeneration(): Pair<Long, StoredSession?> = sessionGeneration to cachedSession

    @Synchronized
    fun getSession(): StoredSession? = cachedSession

    @Synchronized
    fun reloadFromVault(): StoredSession? {
        val marker = vault.getString(KEY_PENDING_DURABLE_CLEAR)
        val diskRaw = vault.getString(KEY_SESSION_JSON)
        if (pendingDurableClear && marker == null && diskRaw == null) {
            pendingDurableClear = false
        }
        if (marker != null) {
            if (diskRaw == null || marker == LEGACY_PENDING_CLEAR_MARKER || marker == sessionFingerprint(diskRaw)) {
                return cachedSession
            }
        }
        val loaded = diskRaw?.let { runCatching { json.decodeFromString<StoredSession>(it) }.getOrNull() }
        cachedSession = loaded
        _sessionFlow.value = loaded
        return loaded
    }

    /**
     * Persists a newly authenticated login session, advancing the session generation.
     * Returns null if [expectedServerUrl] no longer matches the configured server base URL
     * or if durable persistence fails.
     */
    @Synchronized
    fun saveNewSession(session: StoredSession, expectedServerUrl: String? = null): Long? {
        if (expectedServerUrl != null && getServerBaseUrl() != normalizeBaseUrl(expectedServerUrl)) {
            return null
        }
        val pinnedUrl = normalizeBaseUrl(session.serverBaseUrl.ifBlank { getServerBaseUrl() })
        val next = reconcileSessionBranches(session.copy(serverBaseUrl = pinnedUrl), fallbackActiveBranch = null)
        if (!writeSessionLocked(next)) {
            return null
        }
        sessionGeneration += 1L
        _generationFlow.value = sessionGeneration
        return sessionGeneration
    }

    @Synchronized
    fun saveSession(session: StoredSession) {
        val existing = cachedSession
        val pinnedUrl = normalizeBaseUrl(session.serverBaseUrl.ifBlank { existing?.serverBaseUrl?.ifBlank { getServerBaseUrl() } ?: getServerBaseUrl() })
        val next = reconcileSessionBranches(session.copy(serverBaseUrl = pinnedUrl), fallbackActiveBranch = existing?.activeBranchId)
        if (!writeSessionLocked(next)) {
            return
        }
        if (existing == null || existing.userId != session.userId || existing.tenantId != session.tenantId) {
            sessionGeneration += 1L
            _generationFlow.value = sessionGeneration
        }
    }

    enum class RefreshSaveOutcome {
        SAVED,
        STALE_OR_MISMATCH,
        PERSISTENCE_FAILED,
    }

    @Synchronized
    fun saveRefreshedSessionIfGeneration(expectedGeneration: Long, updated: StoredSession): Boolean =
        saveRefreshedSessionWithOutcomeIfGeneration(expectedGeneration, updated) == RefreshSaveOutcome.SAVED

    @Synchronized
    fun saveRefreshedSessionWithOutcomeIfGeneration(
        expectedGeneration: Long,
        updated: StoredSession,
    ): RefreshSaveOutcome {
        val existing = cachedSession ?: return RefreshSaveOutcome.STALE_OR_MISMATCH
        if (sessionGeneration != expectedGeneration) {
            return RefreshSaveOutcome.STALE_OR_MISMATCH
        }
        val expectedUrl = existing.serverBaseUrl.takeIf { it.isNotBlank() }?.let(::normalizeBaseUrl)
        if (expectedUrl != null && normalizeBaseUrl(getServerBaseUrl()) != expectedUrl) {
            return RefreshSaveOutcome.STALE_OR_MISMATCH
        }
        // Prefer the latest stored activeBranchId so a user branch switch while refresh is in flight is preserved.
        val candidate = updated.copy(
            activeBranchId = existing.activeBranchId ?: updated.activeBranchId,
            serverBaseUrl = existing.serverBaseUrl.ifBlank { updated.serverBaseUrl },
        )
        val next = reconcileSessionBranches(candidate, fallbackActiveBranch = existing.activeBranchId)
        if (writeSessionLocked(next)) {
            return RefreshSaveOutcome.SAVED
        }
        // Server already rotated existing.refreshToken; fence local state so the stale token cannot trigger reuse detection.
        val markerValue = vault.getString(KEY_SESSION_JSON)?.let(::sessionFingerprint)
            ?: sessionFingerprint(json.encodeToString(existing))
        val removed = vault.commitBatch(
            removes = setOf(KEY_SESSION_JSON, KEY_PENDING_DURABLE_CLEAR),
        )
        if (removed) {
            pendingDurableClear = false
        } else {
            pendingDurableClear = true
            vault.putStringSync(KEY_PENDING_DURABLE_CLEAR, markerValue)
        }
        cachedSession = null
        sessionGeneration += 1L
        _generationFlow.value = sessionGeneration
        _sessionFlow.value = null
        return RefreshSaveOutcome.PERSISTENCE_FAILED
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
        return if (writeSessionLocked(next)) next else null
    }

    sealed interface BranchReconcileOutcome {
        data class Reconciled(val session: StoredSession) : BranchReconcileOutcome
        data object GenerationMismatch : BranchReconcileOutcome
        data object PersistenceFailed : BranchReconcileOutcome
    }

    @Synchronized
    fun reconcileActiveBranchFromSync(
        expectedGeneration: Long,
        activeAllowedBranchIds: List<String>,
        preferredBranchId: String?,
    ): StoredSession? =
        (reconcileActiveBranchFromSyncWithOutcome(expectedGeneration, activeAllowedBranchIds, preferredBranchId) as? BranchReconcileOutcome.Reconciled)?.session

    @Synchronized
    fun reconcileActiveBranchFromSyncWithOutcome(
        expectedGeneration: Long,
        activeAllowedBranchIds: List<String>,
        preferredBranchId: String?,
    ): BranchReconcileOutcome {
        val existing = cachedSession ?: return BranchReconcileOutcome.GenerationMismatch
        if (sessionGeneration != expectedGeneration) {
            return BranchReconcileOutcome.GenerationMismatch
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
            return BranchReconcileOutcome.Reconciled(existing)
        }
        val updated = existing.copy(activeBranchId = nextActive)
        return if (writeSessionLocked(updated)) {
            BranchReconcileOutcome.Reconciled(updated)
        } else {
            BranchReconcileOutcome.PersistenceFailed
        }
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

    enum class ClearSessionOutcome {
        CLEARED,
        ALREADY_SIGNED_OUT,
        GENERATION_MISMATCH,
        PERSISTENCE_FAILED,
    }

    @Synchronized
    fun clearSession(): Boolean = clearSessionWithOutcome() == ClearSessionOutcome.CLEARED

    @Synchronized
    fun clearSessionWithOutcome(): ClearSessionOutcome {
        if (cachedSession == null && !pendingDurableClear && vault.getString(KEY_PENDING_DURABLE_CLEAR) == null) {
            return ClearSessionOutcome.ALREADY_SIGNED_OUT
        }
        val markerValue = retiredMarkerValueLocked()
        if (!vault.commitBatch(removes = setOf(KEY_SESSION_JSON, KEY_PENDING_DURABLE_CLEAR))) {
            pendingDurableClear = true
            vault.putStringSync(KEY_PENDING_DURABLE_CLEAR, markerValue)
            return ClearSessionOutcome.PERSISTENCE_FAILED
        }
        pendingDurableClear = false
        cachedSession = null
        sessionGeneration += 1L
        _generationFlow.value = sessionGeneration
        _sessionFlow.value = null
        return ClearSessionOutcome.CLEARED
    }

    @Synchronized
    fun clearSessionIfGeneration(expectedGeneration: Long): Boolean =
        clearSessionWithOutcomeIfGeneration(expectedGeneration) == ClearSessionOutcome.CLEARED

    @Synchronized
    fun clearSessionWithOutcomeIfGeneration(expectedGeneration: Long): ClearSessionOutcome {
        if (sessionGeneration != expectedGeneration) {
            return ClearSessionOutcome.GENERATION_MISMATCH
        }
        if (cachedSession == null && !pendingDurableClear) {
            return ClearSessionOutcome.ALREADY_SIGNED_OUT
        }
        val markerValue = retiredMarkerValueLocked()
        if (!vault.commitBatch(removes = setOf(KEY_SESSION_JSON, KEY_PENDING_DURABLE_CLEAR))) {
            pendingDurableClear = true
            vault.putStringSync(KEY_PENDING_DURABLE_CLEAR, markerValue)
            return ClearSessionOutcome.PERSISTENCE_FAILED
        }
        pendingDurableClear = false
        cachedSession = null
        sessionGeneration += 1L
        _generationFlow.value = sessionGeneration
        _sessionFlow.value = null
        return ClearSessionOutcome.CLEARED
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
        val markerValue = retiredMarkerValueLocked()
        val removed = vault.commitBatch(removes = setOf(KEY_SESSION_JSON, KEY_PENDING_DURABLE_CLEAR))
        val fenced = if (removed) {
            pendingDurableClear = false
            true
        } else {
            pendingDurableClear = true
            vault.putStringSync(KEY_PENDING_DURABLE_CLEAR, markerValue)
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
        val marker = vault.getString(KEY_PENDING_DURABLE_CLEAR)
        if (!pendingDurableClear && marker == null) {
            return true
        }
        if (cachedSession != null) {
            // A replacement session is now active; do not delete it or report an old retired cleanup failure.
            pendingDurableClear = false
            vault.remove(KEY_PENDING_DURABLE_CLEAR)
            return true
        }
        val diskRaw = vault.getString(KEY_SESSION_JSON)
        if (marker != null && diskRaw != null && marker != LEGACY_PENDING_CLEAR_MARKER && marker != sessionFingerprint(diskRaw)) {
            pendingDurableClear = false
            vault.remove(KEY_PENDING_DURABLE_CLEAR)
            return true
        }
        return if (vault.commitBatch(removes = setOf(KEY_SESSION_JSON, KEY_PENDING_DURABLE_CLEAR))) {
            pendingDurableClear = false
            true
        } else {
            pendingDurableClear = true
            val nextMarker = marker ?: retiredMarkerValueLocked()
            vault.putStringSync(KEY_PENDING_DURABLE_CLEAR, nextMarker)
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

    private fun writeSessionLocked(session: StoredSession): Boolean {
        val encoded = json.encodeToString(session)
        val previousRaw = vault.getString(KEY_SESSION_JSON)
        val previousMarker = vault.getString(KEY_PENDING_DURABLE_CLEAR)
        val committed = vault.commitBatch(
            puts = mapOf(KEY_SESSION_JSON to encoded),
            removes = setOf(KEY_PENDING_DURABLE_CLEAR),
        )
        if (!committed) {
            val rollbackPuts = buildMap<String, String> {
                if (previousRaw != null) put(KEY_SESSION_JSON, previousRaw)
                if (previousMarker != null) put(KEY_PENDING_DURABLE_CLEAR, previousMarker)
            }
            val rollbackRemoves = buildSet<String> {
                if (previousRaw == null) add(KEY_SESSION_JSON)
                if (previousMarker == null) add(KEY_PENDING_DURABLE_CLEAR)
            }
            vault.commitBatch(puts = rollbackPuts, removes = rollbackRemoves)
            return false
        }
        pendingDurableClear = false
        cachedSession = session
        _sessionFlow.value = session
        return true
    }

    private fun retiredMarkerValueLocked(): String =
        vault.getString(KEY_SESSION_JSON)?.let(::sessionFingerprint)
            ?: cachedSession?.let { sessionFingerprint(json.encodeToString(it)) }
            ?: LEGACY_PENDING_CLEAR_MARKER

    private fun sessionFingerprint(rawJson: String): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(rawJson.toByteArray(Charsets.UTF_8))
        return "v2:" + digest.joinToString("") { b -> "%02x".format(Locale.ROOT, b) }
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
        private const val LEGACY_PENDING_CLEAR_MARKER = "1"

        fun normalizeBaseUrl(raw: String): String {
            val trimmed = raw.trim().trimEnd('/')
            return if (trimmed.isEmpty()) BuildConfig.DEFAULT_BASE_URL else trimmed
        }

        fun canonicalEndpointKey(raw: String): String {
            val normalized = normalizeBaseUrl(raw)
            val parsed = normalized.toHttpUrlOrNull() ?: return normalized.lowercase(Locale.ROOT)
            val trimmedPath = parsed.encodedPath.trimEnd('/')
            return "${parsed.scheme}://${parsed.host}:${parsed.port}$trimmedPath"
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
