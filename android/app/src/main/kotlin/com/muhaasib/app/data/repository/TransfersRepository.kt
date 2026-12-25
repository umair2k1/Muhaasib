package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.CloseTransferDiscrepancyRequest
import com.muhaasib.app.api.generated.models.CreatedIdResponse
import com.muhaasib.app.api.generated.models.InventoryTransferDetailDto
import com.muhaasib.app.api.generated.models.InventoryTransferDto
import com.muhaasib.app.api.generated.models.PagedResultOfInventoryTransferDto
import com.muhaasib.app.api.generated.models.ReceiveTransferRequest
import com.muhaasib.app.api.generated.models.ReceiveTransferResultDto
import com.muhaasib.app.api.generated.models.TransferDispatchResponse
import com.muhaasib.app.api.generated.models.TransferOutCommand
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.math.BigDecimal
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Canonical stock transfer statuses aligned with `Muhaasib.Domain.Inventory.TransferStatus`.
 */
object TransferStatuses {
    const val DRAFT = "Draft"
    const val PENDING = "Pending"
    const val PARTIALLY_RECEIVED = "PartiallyReceived"
    const val RECEIVED = "Received"
    const val CLOSED_WITH_DISCREPANCY = "ClosedWithDiscrepancy"

    val all: List<String> = listOf(
        DRAFT,
        PENDING,
        PARTIALLY_RECEIVED,
        RECEIVED,
        CLOSED_WITH_DISCREPANCY,
    )

    fun isInTransit(status: String?): Boolean =
        status == PENDING || status == PARTIALLY_RECEIVED
}

/**
 * Direction filter values accepted by `GET /api/inventory/transfers?direction=...`.
 */
object TransferDirections {
    const val ALL = "all"
    const val INCOMING = "incoming"
    const val OUTGOING = "outgoing"
}

/**
 * Parses comma- or newline-delimited IMEI/serial inputs into distinct trimmed codes,
 * preserving entry order and rejecting blank tokens.
 */
fun parseTransferImeis(raw: String): List<String> {
    if (raw.isBlank()) return emptyList()
    val seen = linkedSetOf<String>()
    raw.split(',', '\n', '\r', ';')
        .map { it.trim() }
        .filter { it.isNotEmpty() }
        .forEach { seen.add(it) }
    return seen.toList()
}

@Singleton
class TransfersRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun listTransfers(
        status: String? = null,
        direction: String? = null,
        branchId: String? = null,
        page: Int = 1,
        pageSize: Int = 50,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfInventoryTransferDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.transfersApi(expectedGeneration = gen, branchId = branchId).transfersList(
                status = status?.takeIf { it.isNotBlank() },
                direction = direction?.takeIf { it.isNotBlank() },
                branchId = branchId?.takeIf { it.isNotBlank() },
                page = page,
                pageSize = pageSize,
            )
        }
    }

    suspend fun getPendingTransfers(
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<List<InventoryTransferDto>> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.transfersApi(expectedGeneration = gen, branchId = branchId).transfersGetPending()
        }
    }

    suspend fun getTransferById(
        id: String,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<InventoryTransferDetailDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.transfersApi(expectedGeneration = gen, branchId = branchId).transfersGetById(id)
        }
    }

    suspend fun createTransfer(
        toBranchId: String,
        productId: String,
        qty: BigDecimal,
        productVariantId: String? = null,
        imeiStrings: List<String>? = null,
        dispatchImmediately: Boolean = true,
        sourceBranchId: String,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
        unit: String? = null,
    ): AppResult<CreatedIdResponse> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        val body = TransferOutCommand(
            toBranchId = toBranchId,
            productId = productId,
            qty = qty,
            imeiStrings = imeiStrings?.takeIf { it.isNotEmpty() },
            productVariantId = productVariantId,
            dispatchImmediately = dispatchImmediately,
            unit = unit,
        )
        safeApiCall {
            apiProvider.transfersApi(expectedGeneration = gen, branchId = sourceBranchId)
                .transfersTransferOut(transferOutCommand = body, idempotencyKey = idempotencyKey)
        }
    }

    suspend fun dispatchTransfer(
        transferId: String,
        sourceBranchId: String,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<TransferDispatchResponse> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.transfersApi(expectedGeneration = gen, branchId = sourceBranchId)
                .transfersDispatch(id = transferId, idempotencyKey = idempotencyKey)
        }
    }

    suspend fun receiveTransfer(
        transferId: String,
        destinationBranchId: String,
        request: ReceiveTransferRequest,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<ReceiveTransferResultDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.transfersApi(expectedGeneration = gen, branchId = destinationBranchId)
                .transfersReceive(
                    id = transferId,
                    idempotencyKey = idempotencyKey,
                    receiveTransferRequest = request,
                )
        }
    }

    suspend fun closeDiscrepancy(
        transferId: String,
        branchId: String,
        reason: String,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<ReceiveTransferResultDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.transfersApi(expectedGeneration = gen, branchId = branchId)
                .transfersCloseDiscrepancy(
                    id = transferId,
                    closeTransferDiscrepancyRequest = CloseTransferDiscrepancyRequest(reason = reason.trim()),
                    idempotencyKey = idempotencyKey,
                )
        }
    }
}
