package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.DeviceEnrollmentResult
import com.muhaasib.app.api.generated.models.EnrollDeviceBody
import com.muhaasib.app.api.generated.models.LoginCommand
import com.muhaasib.app.api.generated.models.MeResult
import com.muhaasib.app.api.generated.models.RefreshTokenBody
import com.muhaasib.app.api.generated.models.TenantPublicProfileResponse
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchDao
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.local.SyncMetadataDao
import com.muhaasib.app.data.local.SyncMetadataEntity
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.withContext
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
class AuthRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    private val sessionVault: SessionVault,
    private val deviceIdentityProvider: DeviceIdentityProvider,
    private val branchDao: BranchDao,
    private val syncMetadataDao: SyncMetadataDao,
    private val database: MuhaasibDatabase,
    private val clock: ClockProvider,
    private val cacheCoordinator: SessionCacheCoordinator,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    val session: StateFlow<StoredSession?> = sessionVault.sessionFlow
    val sessionGeneration: StateFlow<Long> = sessionVault.generationFlow

    fun currentServerUrl(): String = sessionVault.getServerBaseUrl()

    fun updateServerUrl(rawUrl: String): Result<String> {
        val validated = apiProvider.validateServerUrl(rawUrl)
        validated.onSuccess { sessionVault.setServerBaseUrl(it) }
        return validated
    }

    fun deviceId(): String = deviceIdentityProvider.deviceId()
    fun deviceFriendlyName(): String = deviceIdentityProvider.friendlyName()

    suspend fun fetchPublicProfile(): AppResult<TenantPublicProfileResponse> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.manifestApi().manifestGetPublicProfile() }
    }

    suspend fun login(email: String, password: String): AppResult<StoredSession> = withContext(ioDispatcher) {
        val requestServerUrl = currentServerUrl()
        val deviceId = deviceIdentityProvider.deviceId()
        val cmd = LoginCommand(
            email = email.trim(),
            password = password,
            deviceId = deviceId,
            deviceName = deviceIdentityProvider.friendlyName(),
            platform = deviceIdentityProvider.platform(),
        )
        when (val result = safeApiCall { apiProvider.authApi().authLogin(cmd) }) {
            is AppResult.Failure -> result
            is AppResult.Success -> {
                val dto = result.value
                val access = dto.accessToken
                val refresh = dto.refreshToken
                if (access.isNullOrBlank() || refresh.isNullOrBlank() || dto.userId.isNullOrBlank() || dto.tenantId.isNullOrBlank()) {
                    return@withContext AppResult.Failure(
                        ApiError(
                            code = "invalid_login_response",
                            message = "Server login response is missing required token fields.",
                        ),
                    )
                }

                val stored = StoredSession(
                    accessToken = access,
                    refreshToken = refresh,
                    expiresAt = dto.expiresAt?.toString().orEmpty(),
                    userId = dto.userId,
                    displayName = dto.displayName.orEmpty(),
                    tenantId = dto.tenantId,
                    allBranches = dto.allBranches ?: false,
                    branchIds = dto.branchIds.orEmpty(),
                    permissions = dto.permissions.orEmpty(),
                    isOwner = dto.isOwner ?: false,
                    deviceId = dto.deviceId ?: deviceId,
                )

                val savedGeneration = cacheCoordinator.withCacheLock {
                    if (currentServerUrl() != SessionVault.normalizeBaseUrl(requestServerUrl)) {
                        return@withCacheLock null
                    }
                    database.clearAllCachedData()
                    sessionVault.saveNewSession(stored, expectedServerUrl = requestServerUrl)
                } ?: return@withContext AppResult.Failure(
                    ApiError(
                        code = "server_url_changed",
                        message = "Server URL changed while sign-in was in progress.",
                    ),
                )

                val effective = sessionVault.getSession() ?: stored
                syncBranchesInternal(expectedGeneration = savedGeneration)
                AppResult.Success(sessionVault.getSession() ?: effective)
            }
        }
    }

    suspend fun enrollDevice(email: String, password: String): AppResult<DeviceEnrollmentResult> =
        withContext(ioDispatcher) {
            val body = EnrollDeviceBody(
                email = email.trim(),
                password = password,
                friendlyName = deviceIdentityProvider.friendlyName(),
                platform = deviceIdentityProvider.platform(),
                deviceId = deviceIdentityProvider.deviceId(),
            )
            safeApiCall { apiProvider.devicesApi().devicesEnroll(body) }
        }

    suspend fun refreshSessionFromServer(): AppResult<MeResult> = withContext(ioDispatcher) {
        val capturedGeneration = sessionVault.currentGeneration()
        when (val result = safeApiCall { apiProvider.authApi().authMe() }) {
            is AppResult.Failure -> result
            is AppResult.Success -> {
                val me = result.value
                sessionVault.updateSessionMetadataIfGeneration(capturedGeneration) { current ->
                    current.copy(
                        allBranches = me.allBranches ?: current.allBranches,
                        branchIds = me.branchIds?.toList() ?: current.branchIds,
                        permissions = me.permissions?.toList() ?: current.permissions,
                        isOwner = me.isOwner ?: current.isOwner,
                        deviceId = me.deviceId ?: current.deviceId,
                    )
                }
                result
            }
        }
    }

    fun observeBranches(): Flow<List<BranchEntity>> = branchDao.observeActiveBranches()

    fun observeBranchesSync(): Flow<SyncMetadataEntity?> =
        syncMetadataDao.observeScope(BranchDao.SCOPE_BRANCHES)

    suspend fun syncBranches(): AppResult<List<BranchEntity>> = withContext(ioDispatcher) {
        syncBranchesInternal()
    }

    private suspend fun syncBranchesInternal(expectedGeneration: Long? = null): AppResult<List<BranchEntity>> {
        val (capturedGen, initialSession) = sessionVault.snapshotWithGeneration()
        if (initialSession == null || (expectedGeneration != null && capturedGen != expectedGeneration)) {
            return AppResult.Failure(ApiError(code = "unauthenticated", message = "Sign in before syncing branches."))
        }
        return when (val res = safeApiCall { apiProvider.branchesApi().branchesList() }) {
            is AppResult.Failure -> res
            is AppResult.Success -> {
                val now = clock.nowEpochMs()
                val entities = res.value.mapNotNull { dto ->
                    val id = dto.id ?: return@mapNotNull null
                    BranchEntity(
                        id = id,
                        code = dto.code.orEmpty(),
                        name = dto.name.orEmpty(),
                        address = dto.address,
                        phone = dto.phone,
                        locationType = dto.locationType ?: "Shop",
                        maintainsCashBalance = dto.maintainsCashBalance ?: true,
                        holdsInventory = dto.holdsInventory ?: true,
                        isActive = dto.isActive ?: true,
                        lastSyncedAtEpochMs = now,
                    )
                }
                val committed = cacheCoordinator.commitIfGenerationActive(sessionVault, capturedGen) {
                    branchDao.replaceAllWithSync(entities, now, syncMetadataDao)
                    val current = sessionVault.getSession()
                    if (current != null) {
                        val allowedEntities = if (current.allBranches) {
                            entities
                        } else {
                            entities.filter { it.id in current.branchIds }
                        }
                        val activeValid = allowedEntities.any { it.id == current.activeBranchId }
                        if (!activeValid) {
                            val preferred = allowedEntities.firstOrNull { it.maintainsCashBalance && it.isActive }
                                ?: allowedEntities.firstOrNull { it.isActive }
                            if (preferred != null) {
                                sessionVault.updateSessionMetadataIfGeneration(capturedGen) { latest ->
                                    latest.copy(activeBranchId = preferred.id)
                                }
                            }
                        }
                    }
                }
                if (!committed) {
                    AppResult.Failure(ApiError(code = "session_retired", message = "Session changed while syncing branches."))
                } else {
                    AppResult.Success(entities)
                }
            }
        }
    }

    fun selectBranch(branchId: String) {
        sessionVault.updateActiveBranch(branchId)
    }

    fun reloadSessionState() {
        sessionVault.reloadFromVault()
    }

    suspend fun logout() = withContext(ioDispatcher) {
        val (capturedGen, initial) = apiProvider.tokenAuthenticator.withRefreshLock {
            sessionVault.snapshotWithGeneration()
        }
        if (initial != null && initial.refreshToken.isNotBlank()) {
            runCatching {
                apiProvider.authApi().authLogout(RefreshTokenBody(refreshToken = initial.refreshToken))
            }
            // If logout's 401 triggered a refresh rotation, also revoke the newly rotated successor token.
            val (postGen, postSession) = apiProvider.tokenAuthenticator.withRefreshLock {
                sessionVault.snapshotWithGeneration()
            }
            if (postGen == capturedGen
                && postSession != null
                && postSession.refreshToken.isNotBlank()
                && postSession.refreshToken != initial.refreshToken
            ) {
                runCatching {
                    apiProvider.authApi().authLogout(RefreshTokenBody(refreshToken = postSession.refreshToken))
                }
            }
        }
        clearLocalState(expectedGeneration = capturedGen)
    }

    suspend fun clearLocalState(expectedGeneration: Long? = null) = withContext(ioDispatcher) {
        if (expectedGeneration != null) {
            sessionVault.clearSessionIfGeneration(expectedGeneration)
        } else {
            sessionVault.clearSession()
        }
        cacheCoordinator.withCacheLock {
            if (sessionVault.getSession() == null) {
                database.clearAllCachedData()
            }
        }
    }

    suspend fun purgeCacheIfSignedOut() = withContext(ioDispatcher) {
        cacheCoordinator.withCacheLock {
            if (sessionVault.getSession() == null) {
                database.clearAllCachedData()
            }
        }
    }
}
