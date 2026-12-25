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
import com.muhaasib.app.ui.reports.ExportCacheCleaner
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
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
    private val exportCacheCleaner: ExportCacheCleaner = ExportCacheCleaner { true },
) {
    val session: StateFlow<StoredSession?> = sessionVault.sessionFlow
    val sessionGeneration: StateFlow<Long> = sessionVault.generationFlow
    private val _pendingCleanupError = MutableStateFlow<ApiError?>(null)
    val pendingCleanupError: StateFlow<ApiError?> = _pendingCleanupError.asStateFlow()

    @androidx.annotation.VisibleForTesting
    internal var beforeLocalClearInSignOut: (() -> Unit)? = null

    @androidx.annotation.VisibleForTesting
    internal var onBeforeCleanupLockInPurge: (() -> Unit)? = null

    fun sessionSnapshotWithGeneration(): Pair<Long, StoredSession?> = sessionVault.snapshotWithGeneration()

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
                    serverBaseUrl = SessionVault.normalizeBaseUrl(requestServerUrl),
                )

                val savedGeneration = cacheCoordinator.withCacheLock {
                    if (currentServerUrl() != SessionVault.normalizeBaseUrl(requestServerUrl)) {
                        return@withCacheLock -1L
                    }
                    database.clearAllCachedData()
                    sessionVault.saveNewSession(stored, expectedServerUrl = requestServerUrl) ?: -2L
                }
                if (savedGeneration == -1L) {
                    return@withContext AppResult.Failure(
                        ApiError(
                            code = "server_url_changed",
                            message = "Server URL changed while sign-in was in progress.",
                        ),
                    )
                }
                if (savedGeneration < 0L) {
                    return@withContext AppResult.Failure(
                        ApiError(
                            code = "local_credential_save_failed",
                            message = "Could not securely store sign-in credentials on this device.",
                        ),
                    )
                }

                syncBranchesInternal(expectedGeneration = savedGeneration)
                val (postGen, postSession) = sessionVault.snapshotWithGeneration()
                if (postSession == null || postGen != savedGeneration) {
                    return@withContext AppResult.Failure(
                        ApiError(
                            code = "session_retired",
                            message = "Session was revoked or replaced during sign-in.",
                        ),
                    )
                }
                _pendingCleanupError.value = null
                AppResult.Success(postSession)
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
        val fetchSeq = cacheCoordinator.beginScopeFetch(BranchDao.SCOPE_BRANCHES)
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
                var branchPersistFailed = false
                var branchGenMismatch = false
                val commitResult = cacheCoordinator.commitScopeIfLatest(
                    sessionVault = sessionVault,
                    capturedGeneration = capturedGen,
                    scopeKey = BranchDao.SCOPE_BRANCHES,
                    fetchSequence = fetchSeq,
                ) {
                    branchDao.replaceAllWithSync(entities, now, syncMetadataDao)
                    val current = sessionVault.getSession()
                    if (current != null) {
                        // Pass all active branches ordered cash-handling first so SessionVault selects
                        // the first currently permitted shop under its synchronized grant check.
                        val orderedActiveIds = entities
                            .filter { it.isActive }
                            .sortedByDescending { it.maintainsCashBalance }
                            .map { it.id }
                        when (
                            sessionVault.reconcileActiveBranchFromSyncWithOutcome(
                                expectedGeneration = capturedGen,
                                activeAllowedBranchIds = orderedActiveIds,
                                preferredBranchId = null,
                            )
                        ) {
                            is SessionVault.BranchReconcileOutcome.PersistenceFailed -> branchPersistFailed = true
                            is SessionVault.BranchReconcileOutcome.GenerationMismatch -> branchGenMismatch = true
                            is SessionVault.BranchReconcileOutcome.Reconciled -> Unit
                        }
                    }
                }
                val (postGen, postSession) = sessionVault.snapshotWithGeneration()
                when {
                    commitResult == ScopeCommitResult.SESSION_RETIRED ||
                        branchGenMismatch ||
                        postGen != capturedGen ||
                        postSession == null ->
                        AppResult.Failure(ApiError(code = "session_retired", message = "Session changed while syncing branches."))
                    branchPersistFailed ->
                        AppResult.Failure(
                            ApiError(
                                code = "branch_reconciliation_failed",
                                message = "Branches synced from server, but saving the active branch failed locally. Please retry branch sync.",
                            ),
                        )
                    else -> AppResult.Success(entities)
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

    suspend fun logout(): AppResult<Unit> = withContext(ioDispatcher) {
        val (capturedGen, initial) = apiProvider.tokenAuthenticator.beginSignOut()
        var refreshRevoked = false
        var cleanupFailure: ApiError? = null
        try {
            if (initial != null && initial.refreshToken.isNotBlank()) {
                val logoutResp = try {
                    apiProvider.authApi().authLogout(RefreshTokenBody(refreshToken = initial.refreshToken))
                } catch (c: CancellationException) {
                    throw c
                } catch (_: Exception) {
                    null
                }
                if (logoutResp?.isSuccessful == true) {
                    refreshRevoked = true
                } else if (logoutResp?.code() == 401) {
                    refreshRevoked = apiProvider.tokenAuthenticator.refreshAndRevokeOnLogout(capturedGen, initial)
                }
            }
        } finally {
            withContext(NonCancellable + ioDispatcher) {
                if (refreshRevoked) {
                    apiProvider.tokenAuthenticator.markRefreshRevoked(capturedGen)
                }
                try {
                    beforeLocalClearInSignOut?.invoke()
                    when (val cleanup = clearLocalStateInternal(expectedGeneration = capturedGen)) {
                        is AppResult.Success -> Unit
                        is AppResult.Failure -> cleanupFailure = cleanup.error
                    }
                } finally {
                    apiProvider.tokenAuthenticator.finishSignOut(capturedGen)
                }
            }
        }
        val (postGen, postSession) = sessionVault.snapshotWithGeneration()
        val cleanupErr = cleanupFailure
        when {
            postSession != null && postGen == capturedGen -> AppResult.Failure(
                ApiError(
                    code = "local_signout_failed",
                    message = "Could not securely clear saved device credentials. Please try signing out again.",
                ),
            )
            cleanupErr != null -> AppResult.Failure(cleanupErr)
            else -> AppResult.Success(Unit)
        }
    }

    suspend fun clearLocalState(expectedGeneration: Long? = null): AppResult<Unit> = withContext(ioDispatcher) {
        clearLocalStateInternal(expectedGeneration)
    }

    private suspend fun clearLocalStateInternal(expectedGeneration: Long?): AppResult<Unit> =
        cacheCoordinator.withCacheLock {
            val outcome = if (expectedGeneration != null) {
                sessionVault.clearSessionWithOutcomeIfGeneration(expectedGeneration)
            } else {
                sessionVault.clearSessionWithOutcome()
            }
            when (outcome) {
                SessionVault.ClearSessionOutcome.PERSISTENCE_FAILED -> {
                    val err = ApiError(
                        code = "local_signout_failed",
                        message = "Could not securely clear saved device credentials. Please try signing out again.",
                    )
                    _pendingCleanupError.value = err
                    AppResult.Failure(err)
                }
                SessionVault.ClearSessionOutcome.GENERATION_MISMATCH -> {
                    // A replacement session has taken over; do not publish a sign-out error or wipe its cache.
                    if (sessionVault.getSession() != null) {
                        AppResult.Success(Unit)
                    } else {
                        finalizeSignedOutCleanupLocked()
                    }
                }
                SessionVault.ClearSessionOutcome.CLEARED,
                SessionVault.ClearSessionOutcome.ALREADY_SIGNED_OUT -> finalizeSignedOutCleanupLocked()
            }
        }

    suspend fun purgeCacheIfSignedOut(): AppResult<Unit> = withContext(ioDispatcher) {
        onBeforeCleanupLockInPurge?.invoke()
        cacheCoordinator.withCacheLock {
            if (sessionVault.getSession() != null) {
                _pendingCleanupError.value = null
                return@withCacheLock AppResult.Success(Unit)
            }
            finalizeSignedOutCleanupLocked()
        }
    }

    private suspend fun finalizeSignedOutCleanupLocked(): AppResult<Unit> {
        val credentialsCleared = sessionVault.retryPendingDurableClear()
        val cacheResult = purgeCacheUnsafeLocked()
        if (sessionVault.getSession() != null) {
            _pendingCleanupError.value = null
            return AppResult.Success(Unit)
        }
        val err = when {
            cacheResult is AppResult.Failure -> cacheResult.error
            !credentialsCleared -> ApiError(
                code = "local_credential_clear_failed",
                message = "Signed out, but saved credentials could not be cleared from storage. Tap Retry Cleanup.",
            )
            else -> null
        }
        _pendingCleanupError.value = err
        return if (err == null) AppResult.Success(Unit) else AppResult.Failure(err)
    }

    private suspend fun purgeCacheUnsafeLocked(): AppResult<Unit> {
        if (sessionVault.getSession() != null) {
            return AppResult.Success(Unit)
        }
        sessionVault.setPendingCachePurge(true)
        return try {
            database.clearAllCachedData()
            if (!exportCacheCleaner.clearCachedExports()) {
                return AppResult.Failure(
                    ApiError(
                        code = "local_cache_purge_failed",
                        message = "Signed out, but cached export files could not be cleared cleanly. Tap Retry Cleanup.",
                    ),
                )
            }
            sessionVault.setPendingCachePurge(false)
            AppResult.Success(Unit)
        } catch (c: CancellationException) {
            throw c
        } catch (_: Exception) {
            AppResult.Failure(
                ApiError(
                    code = "local_cache_purge_failed",
                    message = "Signed out, but cached shop data could not be cleared cleanly. Tap Retry Cleanup.",
                ),
            )
        }
    }

    companion object {
        fun resolveDisplayedActiveBranch(
            session: StoredSession?,
            branches: List<BranchEntity>,
        ): BranchEntity? {
            if (session == null) return null
            val requestedId = session.activeBranchId?.trim()?.takeIf { it.isNotEmpty() } ?: return null
            return branches.firstOrNull { branch ->
                branch.id == requestedId &&
                    branch.isActive &&
                    (session.allBranches || branch.id in session.branchIds)
            }
        }
    }
}
