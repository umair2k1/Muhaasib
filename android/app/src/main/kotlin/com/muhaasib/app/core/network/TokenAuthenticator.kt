package com.muhaasib.app.core.network

import com.muhaasib.app.BuildConfig
import com.muhaasib.app.api.generated.models.RefreshResponse
import com.muhaasib.app.api.generated.models.RefreshTokenBody
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.serialization.encodeToString
import okhttp3.Authenticator
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import okhttp3.Route
import java.util.UUID
import java.util.concurrent.TimeUnit
import javax.inject.Inject
import javax.inject.Singleton

data class SessionExpiredEvent(val generation: Long, val reason: String)

@Singleton
class SessionEventBus @Inject constructor() {
    private val _sessionExpired = MutableSharedFlow<String>(extraBufferCapacity = 4)
    val sessionExpired: SharedFlow<String> = _sessionExpired.asSharedFlow()

    private val _sessionExpiredEvents = MutableSharedFlow<SessionExpiredEvent>(extraBufferCapacity = 4)
    val sessionExpiredEvents: SharedFlow<SessionExpiredEvent> = _sessionExpiredEvents.asSharedFlow()

    fun notifyExpired(reason: String, generation: Long = 0L) {
        _sessionExpiredEvents.tryEmit(SessionExpiredEvent(generation = generation, reason = reason))
        _sessionExpired.tryEmit(reason)
    }
}

/**
 * Thread-safe OkHttp Authenticator handling 401 token refresh rotation with single-flight locking.
 * Clears session and emits a session-expired signal on reuse detection or device revocation.
 */
@Singleton
class TokenAuthenticator @Inject constructor(
    private val sessionVault: SessionVault,
    private val deviceIdentityProvider: DeviceIdentityProvider,
    private val sessionEventBus: SessionEventBus,
) : Authenticator {

    private val lock = Any()
    private val signingOutGenerations = mutableSetOf<Long>()
    private val revokedRefreshGenerations = mutableSetOf<Long>()

    private val refreshClient: OkHttpClient by lazy {
        OkHttpClient.Builder()
            .connectTimeout(15, TimeUnit.SECONDS)
            .readTimeout(20, TimeUnit.SECONDS)
            .writeTimeout(20, TimeUnit.SECONDS)
            .build()
    }

    fun <T> withRefreshLock(block: () -> T): T = synchronized(lock) { block() }

    /**
     * Marks the current active session generation as signing out under [lock] so concurrent
     * background reads getting 401 cannot call `/api/auth/refresh` while logout revokes the token.
     */
    fun beginSignOut(): Pair<Long, StoredSession?> = synchronized(lock) {
        val snapshot = sessionVault.snapshotWithGeneration()
        if (snapshot.first > 0L && snapshot.second != null) {
            signingOutGenerations.add(snapshot.first)
        }
        snapshot
    }

    fun markRefreshRevoked(generation: Long) {
        if (generation <= 0L) return
        synchronized(lock) {
            revokedRefreshGenerations.add(generation)
        }
    }

    fun finishSignOut(generation: Long) {
        synchronized(lock) {
            signingOutGenerations.remove(generation)
        }
    }

    /**
     * Controlled revocation fallback used only by sign-out if `/api/auth/logout` itself rejects
     * an unauthenticated/expired-access request with 401. Executes under [lock] so no background
     * request can race with rotation, then revokes the rotated successor token directly.
     */
    fun refreshAndRevokeOnLogout(expectedGeneration: Long, initial: StoredSession): Boolean {
        synchronized(lock) {
            val (currentGen, currentSession) = sessionVault.snapshotWithGeneration()
            if (currentGen != expectedGeneration || currentSession == null || currentSession.refreshToken.isBlank()) {
                return false
            }
            val refreshed = executeRefreshCall(
                current = currentSession,
                capturedGeneration = expectedGeneration,
                notifyOnFailure = false,
                persistSession = false,
            ) ?: return false
            revokedRefreshGenerations.add(expectedGeneration)
            sessionVault.saveRefreshedSessionIfGeneration(expectedGeneration, refreshed)
            val baseUrl = currentSession.serverBaseUrl.trim().takeIf { it.isNotEmpty() }?.trimEnd('/')
                ?: sessionVault.getServerBaseUrl().trimEnd('/')
            val payload = MuhaasibJson.instance.encodeToString(RefreshTokenBody(refreshToken = refreshed.refreshToken))
            val request = Request.Builder()
                .url("$baseUrl/api/auth/logout")
                .post(payload.toRequestBody("application/json; charset=utf-8".toMediaType()))
                .header("Authorization", "Bearer ${refreshed.accessToken}")
                .header("X-Device-Id", deviceIdentityProvider.deviceId())
                .header("X-Client-Platform", "android")
                .header("X-App-Version", BuildConfig.VERSION_NAME)
                .header("X-Correlation-ID", UUID.randomUUID().toString())
                .build()
            return runCatching {
                refreshClient.newCall(request).execute().use { it.isSuccessful }
            }.getOrDefault(false)
        }
    }

    override fun authenticate(route: Route?, response: Response): Request? {
        if (responseCount(response) >= MAX_AUTH_RETRIES) {
            return null
        }

        val effectiveBaseUrl = sessionVault.getSession()?.serverBaseUrl?.takeIf { it.isNotBlank() }
            ?: sessionVault.getServerBaseUrl()
        val path = apiRelativePath(response.request.url, effectiveBaseUrl)
        if (matchesApiPrefix(path, "/api/auth/login")
            || matchesApiPrefix(path, "/api/auth/refresh")
            || matchesApiPrefix(path, "/api/auth/logout")
            || matchesApiPrefix(path, "/api/devices/enroll")
        ) {
            return null
        }

        val requestAuthHeader = response.request.header("Authorization")
        val requestGeneration = response.request.tag(SessionGenerationTag::class.java)?.generation

        synchronized(lock) {
            if (requestGeneration != null && (requestGeneration in signingOutGenerations || requestGeneration in revokedRefreshGenerations)) {
                return null
            }

            val (capturedGen, currentSession) = sessionVault.snapshotWithGeneration()
            if (currentSession == null || capturedGen in signingOutGenerations || capturedGen in revokedRefreshGenerations) {
                return null
            }

            if (requestGeneration != null && requestGeneration != capturedGen) {
                return null
            }
            if (!SessionVault.matchesSessionOrigin(response.request.url, currentSession.serverBaseUrl)) {
                return null
            }

            // Another concurrent request in the SAME session generation already rotated the token while waiting for the lock.
            if (requestAuthHeader != null && requestAuthHeader != "Bearer ${currentSession.accessToken}") {
                return if (requestGeneration == null) {
                    null
                } else {
                    response.request.newBuilder()
                        .header("Authorization", "Bearer ${currentSession.accessToken}")
                        .build()
                }
            }

            if (currentSession.refreshToken.isBlank()) {
                expireAndNotify(capturedGen, "Session expired. Please sign in again.")
                return null
            }

            val refreshed = executeRefreshCall(currentSession, capturedGen, notifyOnFailure = true)
            if (refreshed == null) {
                return null
            }

            return response.request.newBuilder()
                .header("Authorization", "Bearer ${refreshed.accessToken}")
                .build()
        }
    }

    private fun executeRefreshCall(
        current: StoredSession,
        capturedGeneration: Long,
        notifyOnFailure: Boolean,
        persistSession: Boolean = true,
    ): StoredSession? {
        val baseUrl = current.serverBaseUrl.trim().takeIf { it.isNotEmpty() }?.trimEnd('/')
            ?: sessionVault.getServerBaseUrl().trimEnd('/')
        val payload = MuhaasibJson.instance.encodeToString(RefreshTokenBody(refreshToken = current.refreshToken))
        val request = Request.Builder()
            .url("$baseUrl/api/auth/refresh")
            .post(payload.toRequestBody("application/json; charset=utf-8".toMediaType()))
            .header("X-Device-Id", deviceIdentityProvider.deviceId())
            .header("X-Client-Platform", "android")
            .header("X-App-Version", BuildConfig.VERSION_NAME)
            .header("X-Correlation-ID", UUID.randomUUID().toString())
            .build()

        return try {
            refreshClient.newCall(request).execute().use { resp ->
                if (!resp.isSuccessful) {
                    val problem = ApiProblemParser.parseHttpError(resp.code, resp.body?.string())
                    if (notifyOnFailure && (resp.code == 401 || resp.code == 403)) {
                        expireAndNotify(capturedGeneration, problem.message)
                    }
                    return null
                }

                val bodyString = resp.body?.string() ?: return null
                val dto = MuhaasibJson.instance.decodeFromString<RefreshResponse>(bodyString)
                val nextAccess = dto.accessToken
                val nextRefresh = dto.refreshToken
                if (nextAccess.isNullOrBlank() || nextRefresh.isNullOrBlank()) {
                    if (notifyOnFailure) {
                        expireAndNotify(capturedGeneration, "Invalid refresh response from server.")
                    }
                    return null
                }

                val updated = StoredSession(
                    accessToken = nextAccess,
                    refreshToken = nextRefresh,
                    expiresAt = dto.expiresAt?.toString() ?: current.expiresAt,
                    userId = dto.userId ?: current.userId,
                    displayName = dto.displayName ?: current.displayName,
                    tenantId = dto.tenantId ?: current.tenantId,
                    allBranches = dto.allBranches ?: current.allBranches,
                    branchIds = dto.branchIds ?: current.branchIds,
                    permissions = dto.permissions ?: current.permissions,
                    isOwner = dto.isOwner ?: current.isOwner,
                    deviceId = dto.deviceId ?: current.deviceId,
                    activeBranchId = null,
                    serverBaseUrl = current.serverBaseUrl,
                )
                if (persistSession) {
                    when (sessionVault.saveRefreshedSessionWithOutcomeIfGeneration(capturedGeneration, updated)) {
                        SessionVault.RefreshSaveOutcome.SAVED -> Unit
                        SessionVault.RefreshSaveOutcome.STALE_OR_MISMATCH -> return null
                        SessionVault.RefreshSaveOutcome.PERSISTENCE_FAILED -> {
                            sessionEventBus.notifyExpired(
                                reason = "Could not securely store refreshed credentials. Please sign in again.",
                                generation = capturedGeneration,
                            )
                            return null
                        }
                    }
                }
                updated
            }
        } catch (_: Exception) {
            null
        }
    }

    private fun expireAndNotify(generation: Long, baseReason: String) {
        val result = sessionVault.expireSessionIfGeneration(generation)
        if (result.generationMatched) {
            val reason = when {
                result.durableRemoved -> baseReason
                result.isDurablyFenced -> "$baseReason Saved device credentials still require cleanup."
                else -> "$baseReason Local credential lock could not be flushed to disk."
            }
            sessionEventBus.notifyExpired(reason, generation)
        }
    }

    private fun responseCount(response: Response): Int {
        var count = 1
        var prior = response.priorResponse
        while (prior != null) {
            count++
            prior = prior.priorResponse
        }
        return count
    }

    companion object {
        private const val MAX_AUTH_RETRIES = 2
    }
}
