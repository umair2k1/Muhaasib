package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.CheckoutCartLine
import com.muhaasib.app.api.generated.models.CheckoutCommand
import com.muhaasib.app.api.generated.models.CheckoutPayment
import com.muhaasib.app.api.generated.models.CheckoutResult
import com.muhaasib.app.api.generated.models.ReconcilePaymentBody
import com.muhaasib.app.api.generated.models.ReconcilePaymentResult
import com.muhaasib.app.api.generated.models.RecordPaymentBody
import com.muhaasib.app.api.generated.models.RecordPaymentResult
import com.muhaasib.app.api.generated.models.SaleDetailDto
import com.muhaasib.app.api.generated.models.SaleDueDateResult
import com.muhaasib.app.api.generated.models.SetSaleDueDateBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.data.local.SaleCacheEntity
import com.muhaasib.app.data.local.SaleDao
import com.muhaasib.app.data.local.SyncMetadataDao
import com.muhaasib.app.data.local.SyncMetadataEntity
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.withContext
import java.math.BigDecimal
import javax.inject.Inject
import javax.inject.Singleton

data class RecordedPaymentOutcome(
    val result: RecordPaymentResult,
    val replayed: Boolean,
)

data class CartItemInput(
    val productId: String,
    val qty: Int,
    val imei: String? = null,
    val isGift: Boolean = false,
    val overridePricePerUnit: BigDecimal? = null,
    val productVariantId: String? = null,
)

data class PaymentInput(
    val paymentMode: String,
    val amount: BigDecimal,
)

@Singleton
class PosAndSalesRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    private val saleDao: SaleDao,
    private val syncMetadataDao: SyncMetadataDao,
    private val clock: ClockProvider,
    private val cacheCoordinator: SessionCacheCoordinator,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    fun observeSales(branchId: String, dueOnly: Boolean, query: String): Flow<List<SaleCacheEntity>> =
        saleDao.observeSalesForBranch(branchId, dueOnly, query)

    fun observeSalesSync(branchId: String): Flow<SyncMetadataEntity?> =
        syncMetadataDao.observeScope(SaleDao.scopeKey(branchId))

    suspend fun checkoutOnline(
        idempotencyKey: String,
        lines: List<CartItemInput>,
        customerId: String?,
        walkInCustomerName: String?,
        invoiceDiscount: BigDecimal,
        payments: List<PaymentInput>,
        description: String?,
        branchId: String? = null,
        expectedGeneration: Long? = null,
        dueDate: String? = null,
    ): AppResult<CheckoutResult> = withContext(ioDispatcher) {
        val command = CheckoutCommand(
            lines = lines.map {
                CheckoutCartLine(
                    productId = it.productId,
                    qty = it.qty,
                    imei = it.imei,
                    isGift = it.isGift,
                    overridePricePerUnit = it.overridePricePerUnit,
                    productVariantId = it.productVariantId,
                )
            },
            customerId = customerId,
            walkInCustomerName = walkInCustomerName?.takeIf { it.isNotBlank() },
            invoiceDiscount = invoiceDiscount,
            invoiceType = "TaxInvoice",
            payments = payments.map { CheckoutPayment(paymentMode = it.paymentMode, amount = it.amount) },
            description = description?.takeIf { it.isNotBlank() },
            dueDate = dueDate?.trim()?.takeIf { it.isNotEmpty() },
        )
        val pinnedBranchId = branchId?.takeIf { it.isNotBlank() }
        safeApiCall {
            if (pinnedBranchId != null) {
                apiProvider.branchScopedPosApi(expectedGeneration).posCheckout(
                    checkoutCommand = command,
                    idempotencyKey = idempotencyKey,
                    branchId = pinnedBranchId,
                )
            } else {
                apiProvider.posApi(expectedGeneration).posCheckout(command, idempotencyKey = idempotencyKey)
            }
        }
    }

    suspend fun syncSalesForBranch(branchId: String): AppResult<Int> = withContext(ioDispatcher) {
        val (capturedGen, session) = apiProvider.sessionVault.snapshotWithGeneration()
        if (session == null) {
            return@withContext AppResult.Failure(ApiError(code = "unauthenticated", message = "Sign in before syncing sales."))
        }
        val scopeKey = SaleDao.scopeKey(branchId)
        val fetchSeq = cacheCoordinator.beginScopeFetch(scopeKey)
        val now = clock.nowEpochMs()
        val fetched = fetchAllDisjointPages(
            pageSize = PAGE_SIZE,
            fetchPage = { page, pageSize ->
                when (
                    val res = safeApiCall {
                        apiProvider.salesApi().salesGetSales(
                            branchId = branchId,
                            page = page,
                            pageSize = pageSize,
                        )
                    }
                ) {
                    is AppResult.Failure -> res
                    is AppResult.Success -> AppResult.Success(OffsetPage(res.value.items.orEmpty(), res.value.totalCount))
                }
            },
            idOf = { it.id },
            map = { dto ->
                val id = dto.id ?: return@fetchAllDisjointPages null
                val actualBranchId = dto.branchId?.takeIf { it.isNotBlank() && it != ZERO_UUID } ?: branchId
                val balance = dto.balance ?: BigDecimal.ZERO
                SaleCacheEntity(
                    id = id,
                    branchId = actualBranchId,
                    invoiceNumber = dto.invoiceNumber.orEmpty(),
                    saleDateIso = dto.saleDate?.toString().orEmpty(),
                    customerName = dto.customerName.orEmpty(),
                    grandTotal = dto.grandTotal ?: BigDecimal.ZERO,
                    amountPaid = dto.amountPaid ?: BigDecimal.ZERO,
                    balance = balance,
                    hasDue = balance > BigDecimal.ZERO,
                    status = dto.status.orEmpty(),
                    invoiceType = dto.invoiceType.orEmpty(),
                    paymentMode = dto.paymentMode,
                    lastSyncedAtEpochMs = now,
                )
            },
        )
        when (fetched) {
            is AppResult.Failure -> fetched
            is AppResult.Success -> {
                val matchingBranch = fetched.value.filter { it.branchId == branchId }
                val commitResult = cacheCoordinator.commitScopeIfLatest(
                    sessionVault = apiProvider.sessionVault,
                    capturedGeneration = capturedGen,
                    scopeKey = scopeKey,
                    fetchSequence = fetchSeq,
                ) {
                    saleDao.replaceForBranchWithSync(branchId, matchingBranch, now, syncMetadataDao)
                }
                if (commitResult == ScopeCommitResult.SESSION_RETIRED) {
                    AppResult.Failure(ApiError(code = "session_retired", message = "Session changed before sales could be cached."))
                } else {
                    AppResult.Success(matchingBranch.size)
                }
            }
        }
    }

    companion object {
        private const val PAGE_SIZE = 100
        private const val ZERO_UUID = "00000000-0000-0000-0000-000000000000"
    }

    suspend fun getSaleDetail(saleId: String): AppResult<SaleDetailDto> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.salesApi().salesGetSaleById(saleId) }
    }

    suspend fun setSaleDueDate(
        saleId: String,
        dueDate: String?,
    ): AppResult<SaleDueDateResult> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.salesApi().salesSetSaleDueDate(
                id = saleId,
                setSaleDueDateBody = SetSaleDueDateBody(
                    dueDate = dueDate?.trim()?.takeIf { it.isNotEmpty() },
                ),
            )
        }
    }

    suspend fun reconcileBillPayment(
        saleId: String,
        operationId: String,
        idempotencyKey: String = operationId,
        expectedGeneration: Long? = null,
    ): AppResult<ReconcilePaymentResult> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.salesApi(expectedGeneration).salesReconcilePayment(
                id = saleId,
                reconcilePaymentBody = ReconcilePaymentBody(
                    operationId = operationId,
                    idempotencyKey = idempotencyKey,
                ),
            )
        }
    }

    suspend fun recordBillPayment(
        saleId: String,
        amount: BigDecimal,
        paymentMode: String,
        idempotencyKey: String,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<RecordedPaymentOutcome> = withContext(ioDispatcher) {
        val body = RecordPaymentBody(amount = amount, paymentMode = paymentMode)
        val pinnedBranchId = branchId?.takeIf { it.isNotBlank() }
        try {
            val response = if (pinnedBranchId != null) {
                apiProvider.branchScopedSalesApi(expectedGeneration).salesRecordPayment(
                    id = saleId,
                    recordPaymentBody = body,
                    idempotencyKey = idempotencyKey,
                    branchId = pinnedBranchId,
                )
            } else {
                apiProvider.salesApi(expectedGeneration).salesRecordPayment(
                    id = saleId,
                    recordPaymentBody = body,
                    idempotencyKey = idempotencyKey,
                )
            }
            if (response.isSuccessful) {
                val payload = response.body()
                if (payload != null) {
                    val replayed = response.headers()["Idempotent-Replayed"].equals("true", ignoreCase = true)
                    AppResult.Success(RecordedPaymentOutcome(result = payload, replayed = replayed))
                } else {
                    AppResult.Failure(
                        ApiError(
                            code = "empty_response",
                            message = "Server returned an empty response.",
                            httpStatus = response.code(),
                            correlationId = response.headers()["X-Correlation-ID"],
                        ),
                    )
                }
            } else {
                AppResult.Failure(
                    ApiProblemParser.parseHttpError(
                        statusCode = response.code(),
                        rawBody = response.errorBody()?.string(),
                        correlationIdHeader = response.headers()["X-Correlation-ID"],
                    ),
                )
            }
        } catch (c: CancellationException) {
            throw c
        } catch (t: Throwable) {
            AppResult.Failure(ApiProblemParser.fromException(t))
        }
    }
}
