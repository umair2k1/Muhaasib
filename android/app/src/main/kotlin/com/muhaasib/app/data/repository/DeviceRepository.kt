package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.ApproveDeviceBody
import com.muhaasib.app.api.generated.models.DeviceDecisionReasonBody
import com.muhaasib.app.api.generated.models.DeviceDto
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
open class DeviceRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    open suspend fun listDevices(status: String? = null): AppResult<List<DeviceDto>> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.devicesApi().devicesList(status = status) }
    }

    suspend fun approveDevice(
        id: String,
        friendlyName: String? = null,
        expectedRowVersion: Int? = null,
    ): AppResult<DeviceDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.devicesApi().devicesApprove(
                id = id,
                approveDeviceBody = ApproveDeviceBody(
                    friendlyName = friendlyName?.takeIf { it.isNotBlank() },
                    expectedRowVersion = expectedRowVersion,
                ),
            )
        }
    }

    suspend fun rejectDevice(
        id: String,
        reason: String?,
        expectedRowVersion: Int? = null,
    ): AppResult<DeviceDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.devicesApi().devicesReject(
                id = id,
                deviceDecisionReasonBody = DeviceDecisionReasonBody(
                    reason = reason?.takeIf { it.isNotBlank() },
                    expectedRowVersion = expectedRowVersion,
                ),
            )
        }
    }

    suspend fun revokeDevice(
        id: String,
        reason: String?,
        expectedRowVersion: Int? = null,
    ): AppResult<DeviceDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.devicesApi().devicesRevoke(
                id = id,
                deviceDecisionReasonBody = DeviceDecisionReasonBody(
                    reason = reason?.takeIf { it.isNotBlank() },
                    expectedRowVersion = expectedRowVersion,
                ),
            )
        }
    }

    suspend fun deleteDevice(
        id: String,
        reason: String? = null,
        expectedRowVersion: Int? = null,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.devicesApi().devicesDelete(
                id = id,
                expectedRowVersion = expectedRowVersion,
                reason = reason?.takeIf { it.isNotBlank() },
            )
        }
    }
}
