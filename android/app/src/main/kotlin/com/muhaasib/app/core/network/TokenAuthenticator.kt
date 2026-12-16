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

@Singleton
class SessionEventBus @Inject constructor() {
    private val _sessionExpired = MutableSharedFlow<String>(extraBufferCapacity = 4)
    val sessionExpired: SharedFlow<String> = _sessionExpired.asSharedFlow()

    fun notifyExpired(reason: String) {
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

    private val refreshClient: OkHttpClient by lazy {
        OkHttpClient.Builder()
            .connectTimeout(15, TimeUnit.SECONDS)
            .readTimeout(20, TimeUnit.SECONDS)
            .writeTimeout(20, TimeUnit.SECONDS)
            .build()
    }

    override fun authenticate(route: Route?, response: Response): Request? {
        if (responseCount(response) >= MAX_AUTH_RETRIES) {
            return null
        }

        val path = response.request.url.encodedPath
        if (path.startsWith("/api/auth/login")
            || path.startsWith("/api/auth/refresh")
            || path.startsWith("/api/devices/enroll")
        ) {
            return null
        }

        val requestAuthHeader = response.request.header("Authorization")

        synchronized(lock) {
            val currentSession = sessionVault.getSession() ?: return null

            // Another concurrent request already rotated the token while waiting for the lock.
            if (requestAuthHeader != null && requestAuthHeader != "Bearer ${currentSession.accessToken}") {
                return response.request.newBuilder()
                    .header("Authorization", "Bearer ${currentSession.accessToken}")
                    .build()
            }

            if (currentSession.refreshToken.isBlank()) {
                sessionVault.clearSession()
                sessionEventBus.notifyExpired("Session expired. Please sign in again.")
                return null
            }

            val refreshed = executeRefreshCall(currentSession)
            if (refreshed == null) {
                return null
            }

            return response.request.newBuilder()
                .header("Authorization", "Bearer ${refreshed.accessToken}")
                .build()
        }
    }

    private fun executeRefreshCall(current: StoredSession): StoredSession? {
        val baseUrl = sessionVault.getServerBaseUrl().trimEnd('/')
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
                    if (resp.code == 401 || resp.code == 403) {
                        sessionVault.clearSession()
                        sessionEventBus.notifyExpired(problem.message)
                    }
                    return null
                }

                val bodyString = resp.body?.string() ?: return null
                val dto = MuhaasibJson.instance.decodeFromString<RefreshResponse>(bodyString)
                val nextAccess = dto.accessToken
                val nextRefresh = dto.refreshToken
                if (nextAccess.isNullOrBlank() || nextRefresh.isNullOrBlank()) {
                    sessionVault.clearSession()
                    sessionEventBus.notifyExpired("Invalid refresh response from server.")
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
                    activeBranchId = current.activeBranchId,
                )
                sessionVault.saveSession(updated)
                updated
            }
        } catch (_: Exception) {
            null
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
