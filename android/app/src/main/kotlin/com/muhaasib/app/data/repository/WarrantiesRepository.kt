package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.ActivateWarrantyBody
import com.muhaasib.app.api.generated.models.AttachSerialBody
import com.muhaasib.app.api.generated.models.PagedResultOfWarrantyRegistrationDto
import com.muhaasib.app.api.generated.models.WarrantyRegistrationDto
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Canonical serial registration statuses aligned with `Muhaasib.Domain.Sales.SerialRegistrationStatus`.
 */
object SerialRegistrationStatuses {
    const val NOT_REQUIRED = "NotRequired"
    const val AWAITING_REGISTRATION = "AwaitingRegistration"
    const val REGISTERED = "Registered"
    const val VOIDED = "Voided"

    val filterable: List<String> = listOf(
        AWAITING_REGISTRATION,
        REGISTERED,
        NOT_REQUIRED,
        VOIDED,
    )
}

/**
 * Canonical warranty statuses aligned with `Muhaasib.Domain.Sales.WarrantyStatus`.
 */
object WarrantyStatuses {
    const val NOT_APPLICABLE = "NotApplicable"
    const val PENDING_SERIAL = "PendingSerial"
    const val PENDING_ACTIVATION = "PendingActivation"
    const val ACTIVE = "Active"
    const val VOIDED = "Voided"

    val filterable: List<String> = listOf(
        PENDING_SERIAL,
        PENDING_ACTIVATION,
        ACTIVE,
        NOT_APPLICABLE,
        VOIDED,
    )

    const val MAX_WARRANTY_MONTHS = 1200
}

@Singleton
class WarrantiesRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun listWarranties(
        serialStatus: String? = null,
        warrantyStatus: String? = null,
        branchId: String? = null,
        customerId: String? = null,
        saleId: String? = null,
        search: String? = null,
        missingSerialsOnly: Boolean? = null,
        page: Int = 1,
        pageSize: Int = 50,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfWarrantyRegistrationDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.warrantiesApi(expectedGeneration = gen, branchId = branchId).warrantiesList(
                serialStatus = serialStatus?.takeIf { it.isNotBlank() },
                warrantyStatus = warrantyStatus?.takeIf { it.isNotBlank() },
                branchId = branchId?.takeIf { it.isNotBlank() },
                customerId = customerId?.takeIf { it.isNotBlank() },
                saleId = saleId?.takeIf { it.isNotBlank() },
                search = search?.trim()?.takeIf { it.isNotEmpty() },
                missingSerialsOnly = missingSerialsOnly,
                page = page,
                pageSize = pageSize,
            )
        }
    }

    suspend fun listMissingSerials(
        branchId: String? = null,
        customerId: String? = null,
        search: String? = null,
        page: Int = 1,
        pageSize: Int = 50,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfWarrantyRegistrationDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.warrantiesApi(expectedGeneration = gen, branchId = branchId).warrantiesMissingSerials(
                branchId = branchId?.takeIf { it.isNotBlank() },
                customerId = customerId?.takeIf { it.isNotBlank() },
                search = search?.trim()?.takeIf { it.isNotEmpty() },
                page = page,
                pageSize = pageSize,
            )
        }
    }

    suspend fun getWarrantyById(
        id: String,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<WarrantyRegistrationDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.warrantiesApi(expectedGeneration = gen, branchId = branchId).warrantiesGetById(id)
        }
    }

    suspend fun attachSerial(
        id: String,
        serialNumber: String,
        activateWarranty: Boolean = true,
        branchId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<WarrantyRegistrationDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.warrantiesApi(expectedGeneration = gen, branchId = branchId).warrantiesAttachSerial(
                id = id,
                attachSerialBody = AttachSerialBody(
                    serialNumber = serialNumber.trim(),
                    activateWarranty = activateWarranty,
                ),
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun activateWarranty(
        id: String,
        warrantyMonthsOverride: Int? = null,
        branchId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<WarrantyRegistrationDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.warrantiesApi(expectedGeneration = gen, branchId = branchId).warrantiesActivateWarranty(
                id = id,
                idempotencyKey = idempotencyKey,
                activateWarrantyBody = ActivateWarrantyBody(
                    warrantyMonthsOverride = warrantyMonthsOverride,
                ),
            )
        }
    }
}
