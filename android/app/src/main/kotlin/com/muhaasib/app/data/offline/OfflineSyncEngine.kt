package com.muhaasib.app.data.offline

import androidx.room.withTransaction
import com.muhaasib.app.api.generated.models.CheckoutCartLine
import com.muhaasib.app.api.generated.models.CheckoutCommand
import com.muhaasib.app.api.generated.models.CheckoutPayment
import com.muhaasib.app.api.generated.models.CreateApprovalBody
import com.muhaasib.app.api.generated.models.CreateCustomerCommand
import com.muhaasib.app.api.generated.models.EvaluateOfflineQueuePolicyBody
import com.muhaasib.app.api.generated.models.RecordPaymentBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.CustomerDao
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.local.OutboxDao
import com.muhaasib.app.data.local.OutboxOperationEntity
import com.muhaasib.app.data.local.OutboxOperationTypes
import com.muhaasib.app.data.local.OutboxStatuses
import com.muhaasib.app.data.local.ProvisionalInventoryDao
import com.muhaasib.app.data.local.SaleCacheEntity
import com.muhaasib.app.data.local.SaleDao
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import retrofit2.Response
import java.io.IOException
import java.math.BigDecimal
import java.time.Instant
import java.time.OffsetDateTime
import java.time.ZoneOffset
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.math.min
import kotlin.random.Random

data class SyncBatchResult(
    val attemptedCount: Int = 0,
    val syncedCount: Int = 0,
    val needsAttentionCount: Int = 0,
    val failedCount: Int = 0,
    val transientRetryCount: Int = 0,
)

@Singleton
class OfflineSyncEngine @Inject constructor(
    private val db: MuhaasibDatabase,
    private val outboxDao: OutboxDao,
    private val provisionalInventoryDao: ProvisionalInventoryDao,
    private val customerDao: CustomerDao,
    private val saleDao: SaleDao,
    private val outboxRepository: OutboxRepository,
    private val apiProvider: MuhaasibApiProvider,
    private val networkMonitor: NetworkMonitor,
    private val clock: ClockProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    private val syncMutex = Mutex()

    suspend fun syncPendingOperations(forceManual: Boolean = false): SyncBatchResult = withContext(ioDispatcher) {
        syncMutex.withLock {
            val now = clock.nowEpochMs()
            // Any operation still marked SYNCING while we hold syncMutex was interrupted by process death.
            outboxDao.recoverInterruptedSyncing(now)

            val session = apiProvider.sessionVault.getSession() ?: return@withLock SyncBatchResult()
            if (!networkMonitor.isOnline.value && !forceManual) {
                return@withLock SyncBatchResult()
            }

            runCatching { outboxRepository.refreshQueueLimits(session.activeBranchId) }

            var attempted = 0
            var synced = 0
            var needsAttention = 0
            var failed = 0
            var transientRetry = 0

            val maxPasses = (outboxDao.getAll().size).coerceAtLeast(1)
            for (pass in 0 until maxPasses) {
                var passSynced = 0
                val allOps = outboxDao.getAll()
                for (op in allOps) {
                    if (op.status != OutboxStatuses.PENDING_SYNC) continue
                    val nextAttempt = op.nextAttemptAtEpochMs
                    if (!forceManual && nextAttempt != null && nextAttempt > now) continue

                    val depOutcome = checkDependency(op, now)
                    if (depOutcome == DependencyCheck.WAIT) continue
                    if (depOutcome == DependencyCheck.PARENT_FAILED) {
                        failed += 1
                        continue
                    }

                    if (op.needsOwnerReview && op.conflictReasonCode == OutboxRepository.CONFLICT_QUEUE_LIMIT_BREACH) {
                        val policyOk = evaluateAndHandleQueueLimitException(op, allOps, now)
                        if (!policyOk) {
                            needsAttention += 1
                            continue
                        }
                    }

                    val claimed = outboxDao.claimForSync(op.operationId, listOf(OutboxStatuses.PENDING_SYNC), now)
                    if (claimed == 0) continue

                    attempted += 1
                    when (dispatchOperation(op, now)) {
                        DispatchOutcome.SYNCED -> {
                            synced += 1
                            passSynced += 1
                        }
                        DispatchOutcome.NEEDS_ATTENTION -> needsAttention += 1
                        DispatchOutcome.FAILED -> failed += 1
                        DispatchOutcome.TRANSIENT_RETRY -> transientRetry += 1
                    }
                }
                if (passSynced == 0) break
            }

            SyncBatchResult(
                attemptedCount = attempted,
                syncedCount = synced,
                needsAttentionCount = needsAttention,
                failedCount = failed,
                transientRetryCount = transientRetry,
            )
        }
    }

    private enum class DependencyCheck { READY, WAIT, PARENT_FAILED }

    private suspend fun checkDependency(op: OutboxOperationEntity, now: Long): DependencyCheck {
        val depId = op.dependencyOperationId ?: return DependencyCheck.READY
        val parent = outboxDao.getById(depId)
        if (parent == null || parent.status == OutboxStatuses.FAILED) {
            val reason = parent?.lastErrorMessage ?: "Required parent operation failed or is missing."
            db.withTransaction {
                outboxDao.upsert(
                    op.copy(
                        status = OutboxStatuses.FAILED,
                        lastErrorCode = "dependency_failed",
                        lastErrorMessage = reason,
                        updatedAtEpochMs = now,
                    ),
                )
                provisionalInventoryDao.deleteForOperation(op.operationId)
            }
            return DependencyCheck.PARENT_FAILED
        }
        if (parent.status != OutboxStatuses.SYNCED || parent.serverEntityId.isNullOrBlank()) {
            return DependencyCheck.WAIT
        }
        return DependencyCheck.READY
    }

    private suspend fun evaluateAndHandleQueueLimitException(
        op: OutboxOperationEntity,
        allOps: List<OutboxOperationEntity>,
        now: Long,
    ): Boolean {
        val activeOps = allOps.filter {
            it.status == OutboxStatuses.PENDING_SYNC ||
                it.status == OutboxStatuses.SYNCING ||
                it.status == OutboxStatuses.NEEDS_ATTENTION
        }
        val totalValue = activeOps.fold(BigDecimal.ZERO) { acc, o -> acc + (o.amount ?: BigDecimal.ZERO) }
        val oldestSince = activeOps.minOfOrNull { it.offlineSinceEpochMs } ?: op.offlineSinceEpochMs

        val evalRes = safeApiCall {
            apiProvider.offlineSyncApi().offlineSyncEvaluatePolicy(
                EvaluateOfflineQueuePolicyBody(
                    operationId = op.operationId,
                    branchId = op.branchId,
                    pendingValue = totalValue,
                    pendingCount = activeOps.size,
                    offlineSince = OffsetDateTime.ofInstant(Instant.ofEpochMilli(oldestSince), ZoneOffset.UTC),
                ),
            )
        }

        val decision = when (evalRes) {
            is AppResult.Success -> evalRes.value
            is AppResult.Failure -> {
                // Network or transient issue while checking policy; keep PENDING_SYNC for next retry
                return false
            }
        }

        if (!decision.approvedExceptionId.isNullOrBlank() ||
            decision.decision.equals("Allowed", ignoreCase = true)
        ) {
            return true
        }

        var approvalId = decision.pendingApprovalRequestId ?: op.approvalRequestId
        var approvalRequestedAt = op.approvalRequestedAtEpochMs
        if (approvalId.isNullOrBlank()) {
            val createRes = safeApiCall {
                apiProvider.approvalsApi().approvalsCreate(
                    CreateApprovalBody(
                        operationType = OutboxRepository.APPROVAL_OFFLINE_QUEUE_LIMIT_BREACH,
                        entityType = "OfflineOperation",
                        entityId = op.operationId,
                        branchId = op.branchId,
                        requestedValue = op.amount,
                        requestReason = decision.reason ?: "Offline queue limit exception for ${op.title}",
                        isOffline = false,
                    ),
                )
            }
            if (createRes is AppResult.Success) {
                approvalId = createRes.value.id
                approvalRequestedAt = now
            }
        }

        outboxDao.upsert(
            op.copy(
                status = OutboxStatuses.NEEDS_ATTENTION,
                conflictReasonCode = OutboxRepository.CONFLICT_QUEUE_LIMIT_BREACH,
                lastErrorCode = OutboxRepository.CONFLICT_QUEUE_LIMIT_BREACH,
                lastErrorMessage = decision.reason ?: "Owner approval required for offline queue limit breach.",
                approvalRequestId = approvalId,
                approvalRequestedAtEpochMs = approvalRequestedAt,
                approvalStatus = "Pending",
                updatedAtEpochMs = now,
            ),
        )
        return false
    }

    private enum class DispatchOutcome { SYNCED, NEEDS_ATTENTION, FAILED, TRANSIENT_RETRY }

    private suspend fun dispatchOperation(op: OutboxOperationEntity, now: Long): DispatchOutcome {
        return try {
            when (op.operationType) {
                OutboxOperationTypes.CUSTOMER_CREATE -> dispatchCustomerCreate(op, now)
                OutboxOperationTypes.SALE_CHECKOUT -> dispatchSaleCheckout(op, now)
                OutboxOperationTypes.SALE_PAYMENT -> dispatchSalePayment(op, now)
                else -> markPermanentFailure(
                    op = op,
                    now = now,
                    code = "unsupported_operation_type",
                    message = "Unsupported outbox operation type: ${op.operationType}",
                )
            }
        } catch (ce: CancellationException) {
            throw ce
        } catch (io: IOException) {
            markTransientRetry(op, now, "network_error", io.message ?: "Network error while syncing.")
        } catch (ex: Exception) {
            markPermanentFailure(op, now, "payload_error", ex.message ?: "Invalid local operation payload.")
        }
    }

    private suspend fun dispatchCustomerCreate(op: OutboxOperationEntity, now: Long): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineCustomerCreatePayload>(op.payloadJson)
        val response = apiProvider.offlineSyncWriteApi().syncCreateCustomer(
            createCustomerCommand = CreateCustomerCommand(
                name = payload.name,
                phone = payload.phone,
                gstin = payload.gstin,
            ),
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            retryCount = op.retryCount,
        )
        return handleResponse(op, response, now) { body ->
            val serverId = body.id ?: op.operationId
            db.withTransaction {
                outboxDao.upsert(
                    op.copy(
                        status = OutboxStatuses.SYNCED,
                        serverEntityId = serverId,
                        serverReference = payload.name,
                        syncedAtEpochMs = now,
                        updatedAtEpochMs = now,
                        lastErrorCode = null,
                        lastErrorMessage = null,
                    ),
                )
                customerDao.deleteById(payload.localCustomerId)
                customerDao.insertAll(
                    listOf(
                        CustomerCacheEntity(
                            id = serverId,
                            name = payload.name,
                            phone = payload.phone,
                            totalPurchases = BigDecimal.ZERO,
                            currentCreditBalance = BigDecimal.ZERO,
                            lastSyncedAtEpochMs = now,
                        ),
                    ),
                )
            }
        }
    }

    private suspend fun dispatchSaleCheckout(op: OutboxOperationEntity, now: Long): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineCheckoutPayload>(op.payloadJson)
        val resolvedCustomerId = resolveCustomerIdForSync(payload.customerId, op.dependencyOperationId)
        val command = CheckoutCommand(
            lines = payload.lines.map {
                CheckoutCartLine(
                    productId = it.productId,
                    qty = it.qty,
                    imei = it.imei,
                    isGift = it.isGift,
                    overridePricePerUnit = it.overridePricePerUnit,
                )
            },
            customerId = resolvedCustomerId,
            walkInCustomerName = payload.walkInCustomerName,
            invoiceDiscount = payload.invoiceDiscount,
            invoiceType = payload.invoiceType,
            payments = payload.payments.map { CheckoutPayment(paymentMode = it.paymentMode, amount = it.amount) },
            description = payload.description,
        )

        val response = apiProvider.offlineSyncWriteApi().syncPosCheckout(
            checkoutCommand = command,
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )

        return handleResponse(op, response, now) { body ->
            val serverSaleId = body.saleId ?: op.operationId
            val invoiceNumber = body.invoiceNumber ?: payload.localInvoiceNumber
            val grandTotal = body.grandTotal ?: payload.estimatedGrandTotal
            val amountPaid = body.amountPaid ?: payload.totalPaid
            val balance = body.balance ?: (grandTotal - amountPaid).max(BigDecimal.ZERO)

            db.withTransaction {
                outboxDao.upsert(
                    op.copy(
                        status = OutboxStatuses.SYNCED,
                        serverEntityId = serverSaleId,
                        serverReference = invoiceNumber,
                        syncedAtEpochMs = now,
                        updatedAtEpochMs = now,
                        lastErrorCode = null,
                        lastErrorMessage = null,
                        conflictReasonCode = null,
                        needsOwnerReview = false,
                    ),
                )
                provisionalInventoryDao.deleteForOperation(op.operationId)
                val existingLocal = saleDao.getById(payload.localSaleId)
                val customerName = existingLocal?.customerName ?: payload.walkInCustomerName ?: "Walk-in"
                val primaryMode = existingLocal?.paymentMode
                    ?: payload.payments.firstOrNull { it.amount > BigDecimal.ZERO }?.paymentMode
                    ?: "Credit"
                saleDao.upsert(
                    SaleCacheEntity(
                        id = serverSaleId,
                        branchId = payload.branchId,
                        invoiceNumber = invoiceNumber,
                        saleDateIso = body.saleDate?.toString() ?: existingLocal?.saleDateIso ?: Instant.ofEpochMilli(now).toString(),
                        customerName = customerName,
                        grandTotal = grandTotal,
                        amountPaid = amountPaid,
                        balance = balance,
                        hasDue = balance > BigDecimal.ZERO,
                        status = "Completed",
                        invoiceType = payload.invoiceType,
                        paymentMode = primaryMode,
                        lastSyncedAtEpochMs = now,
                    ),
                )
            }
        }
    }

    private suspend fun dispatchSalePayment(op: OutboxOperationEntity, now: Long): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineSalePaymentPayload>(op.payloadJson)
        val resolvedSaleId = resolveSaleIdForSync(payload.saleId, op.dependencyOperationId)
        val response = apiProvider.offlineSyncWriteApi().syncSalesRecordPayment(
            id = resolvedSaleId,
            recordPaymentBody = RecordPaymentBody(
                amount = payload.amount,
                paymentMode = payload.paymentMode,
            ),
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )

        return handleResponse(op, response, now) { body ->
            val serverPaymentId = body.paymentId ?: op.operationId
            db.withTransaction {
                outboxDao.upsert(
                    op.copy(
                        status = OutboxStatuses.SYNCED,
                        serverEntityId = serverPaymentId,
                        syncedAtEpochMs = now,
                        updatedAtEpochMs = now,
                        lastErrorCode = null,
                        lastErrorMessage = null,
                        conflictReasonCode = null,
                        needsOwnerReview = false,
                    ),
                )
                val existingSale = saleDao.getById(resolvedSaleId)
                if (existingSale != null && body.newAmountPaid != null && body.newBalance != null) {
                    saleDao.upsert(
                        existingSale.copy(
                            amountPaid = body.newAmountPaid,
                            balance = body.newBalance,
                            hasDue = body.newBalance > BigDecimal.ZERO,
                            lastSyncedAtEpochMs = now,
                        ),
                    )
                }
            }
        }
    }

    private suspend fun resolveCustomerIdForSync(customerId: String?, dependencyOpId: String?): String? {
        if (customerId.isNullOrBlank()) return null
        if (!customerId.startsWith(OutboxRepository.LOCAL_CUSTOMER_PREFIX)) return customerId
        val depId = dependencyOpId ?: customerId.removePrefix(OutboxRepository.LOCAL_CUSTOMER_PREFIX)
        return outboxDao.getById(depId)?.serverEntityId ?: customerId
    }

    private suspend fun resolveSaleIdForSync(saleId: String, dependencyOpId: String?): String {
        if (!saleId.startsWith(OutboxRepository.LOCAL_SALE_PREFIX)) return saleId
        val depId = dependencyOpId ?: saleId.removePrefix(OutboxRepository.LOCAL_SALE_PREFIX)
        return outboxDao.getById(depId)?.serverEntityId ?: saleId
    }

    private suspend fun <T> handleResponse(
        op: OutboxOperationEntity,
        response: Response<T>,
        now: Long,
        onSuccess: suspend (T) -> Unit,
    ): DispatchOutcome {
        if (response.isSuccessful) {
            val body = response.body()
            if (body != null) {
                onSuccess(body)
                return DispatchOutcome.SYNCED
            }
            return markPermanentFailure(op, now, "empty_response", "Server returned empty response.")
        }

        val httpCode = response.code()
        val errorBody = response.errorBody()?.string()
        val apiError = ApiProblemParser.parseHttpError(httpCode, errorBody)

        return when {
            httpCode == 408 || httpCode == 429 || httpCode >= 500 -> {
                markTransientRetry(op, now, apiError.code, apiError.message)
            }
            httpCode == 401 || httpCode == 403 -> {
                markNeedsAttention(
                    op = op,
                    now = now,
                    error = apiError,
                    needsOwnerReview = false,
                )
            }
            httpCode == 409 || httpCode == 422 -> {
                val requiresOwnerReview = apiError.code == OutboxRepository.CONFLICT_DUPLICATE_SALE ||
                    apiError.code == OutboxRepository.CONFLICT_QUEUE_LIMIT_BREACH
                markNeedsAttention(
                    op = op,
                    now = now,
                    error = apiError,
                    needsOwnerReview = requiresOwnerReview,
                )
            }
            else -> {
                markPermanentFailure(op, now, apiError.code, apiError.message)
            }
        }
    }

    private suspend fun markTransientRetry(
        op: OutboxOperationEntity,
        now: Long,
        code: String,
        message: String,
    ): DispatchOutcome {
        val nextRetry = op.retryCount + 1
        val delayMs = computeBackoffMs(nextRetry)
        outboxDao.upsert(
            op.copy(
                status = OutboxStatuses.PENDING_SYNC,
                retryCount = nextRetry,
                nextAttemptAtEpochMs = now + delayMs,
                lastErrorCode = code,
                lastErrorMessage = message,
                updatedAtEpochMs = now,
            ),
        )
        return DispatchOutcome.TRANSIENT_RETRY
    }

    private suspend fun markNeedsAttention(
        op: OutboxOperationEntity,
        now: Long,
        error: ApiError,
        needsOwnerReview: Boolean,
    ): DispatchOutcome {
        outboxDao.upsert(
            op.copy(
                status = OutboxStatuses.NEEDS_ATTENTION,
                conflictReasonCode = error.code,
                lastErrorCode = error.code,
                lastErrorMessage = error.message,
                needsOwnerReview = needsOwnerReview || op.needsOwnerReview,
                updatedAtEpochMs = now,
            ),
        )
        return DispatchOutcome.NEEDS_ATTENTION
    }

    private suspend fun markPermanentFailure(
        op: OutboxOperationEntity,
        now: Long,
        code: String,
        message: String,
    ): DispatchOutcome {
        db.withTransaction {
            outboxDao.upsert(
                op.copy(
                    status = OutboxStatuses.FAILED,
                    lastErrorCode = code,
                    lastErrorMessage = message,
                    updatedAtEpochMs = now,
                ),
            )
            provisionalInventoryDao.deleteForOperation(op.operationId)
        }
        return DispatchOutcome.FAILED
    }

    companion object {
        private const val BASE_BACKOFF_MS = 5_000L
        private const val MAX_BACKOFF_MS = 300_000L

        fun computeBackoffMs(retryCount: Int): Long {
            val exp = min(retryCount.coerceAtLeast(1) - 1, 6)
            val base = min(MAX_BACKOFF_MS, BASE_BACKOFF_MS * (1L shl exp))
            val jitter = Random.nextLong(0L, (base / 5L).coerceAtLeast(1L) + 1L)
            return min(MAX_BACKOFF_MS, base + jitter)
        }
    }
}
