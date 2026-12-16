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
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    private val _session = MutableStateFlow(sessionVault.getSession())
    val session: StateFlow<StoredSession?> = _session.asStateFlow()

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
                sessionVault.saveSession(stored)
                val effective = sessionVault.getSession() ?: stored
                _session.value = effective
                syncBranchesInternal()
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
        when (val result = safeApiCall { apiProvider.authApi().authMe() }) {
            is AppResult.Failure -> result
            is AppResult.Success -> {
                val me = result.value
                val current = sessionVault.getSession()
                if (current != null) {
                    val updated = current.copy(
                        allBranches = me.allBranches ?: current.allBranches,
                        branchIds = me.branchIds?.toList() ?: current.branchIds,
                        permissions = me.permissions?.toList() ?: current.permissions,
                        isOwner = me.isOwner ?: current.isOwner,
                        deviceId = me.deviceId ?: current.deviceId,
                    )
                    sessionVault.saveSession(updated)
                    _session.value = sessionVault.getSession() ?: updated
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

    private suspend fun syncBranchesInternal(): AppResult<List<BranchEntity>> {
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
                branchDao.replaceAllWithSync(entities, now, syncMetadataDao)
                val current = sessionVault.getSession()
                if (current != null) {
                    val activeValid = entities.any { it.id == current.activeBranchId }
                    if (!activeValid) {
                        val preferred = entities.firstOrNull { it.maintainsCashBalance && it.isActive }
                            ?: entities.firstOrNull { it.isActive }
                        if (preferred != null) {
                            sessionVault.updateActiveBranch(preferred.id)
                            _session.value = sessionVault.getSession()
                        }
                    }
                }
                AppResult.Success(entities)
            }
        }
    }

    fun selectBranch(branchId: String) {
        sessionVault.updateActiveBranch(branchId)
        _session.value = sessionVault.getSession()
    }

    fun reloadSessionState() {
        _session.value = sessionVault.getSession()
    }

    suspend fun logout() = withContext(ioDispatcher) {
        val current = sessionVault.getSession()
        if (current != null && current.refreshToken.isNotBlank()) {
            runCatching {
                apiProvider.authApi().authLogout(RefreshTokenBody(refreshToken = current.refreshToken))
            }
        }
        clearLocalState()
    }

    suspend fun clearLocalState() = withContext(ioDispatcher) {
        sessionVault.clearSession()
        database.clearAllCachedData()
        _session.value = null
    }
}
