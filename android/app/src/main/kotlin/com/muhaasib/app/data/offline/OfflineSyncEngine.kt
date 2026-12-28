package com.muhaasib.app.data.offline

import androidx.room.withTransaction
import com.muhaasib.app.api.generated.models.CheckoutCartLine
import com.muhaasib.app.api.generated.models.CheckoutCommand
import com.muhaasib.app.api.generated.models.CheckoutPayment
import com.muhaasib.app.api.generated.models.CreateApprovalBody
import com.muhaasib.app.api.generated.models.CreateCustomerCommand
import com.muhaasib.app.api.generated.models.CreateExpenseCommand
import com.muhaasib.app.api.generated.models.EvaluateOfflineQueuePolicyBody
import com.muhaasib.app.api.generated.models.ExchangeSaleBody
import com.muhaasib.app.api.generated.models.ReceiveTransferRequest
import com.muhaasib.app.api.generated.models.RecordPaymentBody
import com.muhaasib.app.api.generated.models.RecordSupplierTransactionBody
import com.muhaasib.app.api.generated.models.RecordWasooliCollectionBody
import com.muhaasib.app.api.generated.models.RefundSaleBody
import com.muhaasib.app.api.generated.models.StockInCommand
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionGenerationMismatchException
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.core.update.ActiveWriteCoordinator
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
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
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
    val earliestNextAttemptEpochMs: Long? = null,
    val skippedOffline: Boolean = false,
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
    private val activeWriteCoordinator: ActiveWriteCoordinator = ActiveWriteCoordinator(),
) {
    private val syncMutex = Mutex()
    private val _isSyncInFlight = MutableStateFlow(false)
    val isSyncInFlight: StateFlow<Boolean> = _isSyncInFlight.asStateFlow()

    suspend fun syncPendingOperations(forceManual: Boolean = false): SyncBatchResult = withContext(ioDispatcher) {
        activeWriteCoordinator.withSyncRun {
        syncMutex.withLock {
            _isSyncInFlight.value = true
            try {
            val now = clock.nowEpochMs()
            // Any operation still marked SYNCING while we hold syncMutex was interrupted by process death.
            outboxDao.recoverInterruptedSyncing(now)

            val (capturedGen, session) = apiProvider.sessionVault.snapshotWithGeneration()
            if (session == null) return@withLock SyncBatchResult()
            if (!networkMonitor.isOnline.value && !forceManual) {
                return@withLock SyncBatchResult(skippedOffline = true)
            }

            runCatching { outboxRepository.refreshQueueLimits(session.activeBranchId, capturedGen) }
            runCatching { outboxRepository.refreshInvoiceRangeIfLow(session.activeBranchId, expectedGeneration = capturedGen) }

            var attempted = 0
            var synced = 0
            var needsAttention = 0
            var failed = 0
            var transientRetry = 0
            val attemptedInThisRun = mutableSetOf<String>()

            val maxPasses = (outboxDao.getAll().size).coerceAtLeast(1)
            for (pass in 0 until maxPasses) {
                if (apiProvider.sessionVault.currentGeneration() != capturedGen) {
                    break
                }
                var passSynced = 0
                val allOps = outboxDao.getAll()
                for (op in allOps) {
                    if (apiProvider.sessionVault.currentGeneration() != capturedGen) {
                        break
                    }
                    if (op.status != OutboxStatuses.PENDING_SYNC) continue
                    val nextAttempt = op.nextAttemptAtEpochMs
                    val bypassDeadline = forceManual && op.operationId !in attemptedInThisRun
                    if (!bypassDeadline && nextAttempt != null && nextAttempt > now) continue

                    val depOutcome = checkDependency(op, now)
                    if (depOutcome == DependencyCheck.WAIT) continue
                    if (depOutcome == DependencyCheck.PARENT_FAILED) {
                        failed += 1
                        continue
                    }

                    if (op.needsOwnerReview && op.conflictReasonCode == OutboxRepository.CONFLICT_QUEUE_LIMIT_BREACH) {
                        when (evaluateAndHandleQueueLimitException(op, allOps, now, capturedGen)) {
                            PolicyCheckResult.PROCEED -> Unit
                            PolicyCheckResult.HELD_FOR_REVIEW -> {
                                needsAttention += 1
                                continue
                            }
                            PolicyCheckResult.TRANSIENT_FAILURE -> {
                                attemptedInThisRun += op.operationId
                                transientRetry += 1
                                continue
                            }
                            PolicyCheckResult.SESSION_RETIRED -> {
                                return@withLock buildBatchResult(attempted, synced, needsAttention, failed, transientRetry)
                            }
                        }
                    }

                    val claimed = outboxDao.claimForSync(op.operationId, listOf(OutboxStatuses.PENDING_SYNC), now)
                    if (claimed == 0) continue

                    attempted += 1
                    attemptedInThisRun += op.operationId
                    val outcome = try {
                        dispatchOperation(op, now, capturedGen)
                    } catch (ce: CancellationException) {
                        withContext(NonCancellable) {
                            outboxDao.releaseClaimToPending(op.operationId, clock.nowEpochMs())
                        }
                        throw ce
                    }
                    when (outcome) {
                        DispatchOutcome.SYNCED -> {
                            synced += 1
                            passSynced += 1
                        }
                        DispatchOutcome.NEEDS_ATTENTION -> needsAttention += 1
                        DispatchOutcome.FAILED -> failed += 1
                        DispatchOutcome.TRANSIENT_RETRY -> transientRetry += 1
                        DispatchOutcome.SESSION_RETIRED -> {
                            outboxDao.recoverInterruptedSyncing(clock.nowEpochMs())
                            return@withLock buildBatchResult(attempted, synced, needsAttention, failed, transientRetry)
                        }
                    }
                }
                if (passSynced == 0) break
            }

            buildBatchResult(attempted, synced, needsAttention, failed, transientRetry)
            } finally {
                _isSyncInFlight.value = false
            }
        }
        }
    }

    private suspend fun buildBatchResult(
        attempted: Int,
        synced: Int,
        needsAttention: Int,
        failed: Int,
        transientRetry: Int,
    ): SyncBatchResult {
        val earliestRetry = outboxDao.getAll()
            .asSequence()
            .filter { it.status == OutboxStatuses.PENDING_SYNC }
            .mapNotNull { it.nextAttemptAtEpochMs }
            .minOrNull()
        return SyncBatchResult(
            attemptedCount = attempted,
            syncedCount = synced,
            needsAttentionCount = needsAttention,
            failedCount = failed,
            transientRetryCount = transientRetry,
            earliestNextAttemptEpochMs = earliestRetry,
        )
    }

    private enum class DependencyCheck { READY, WAIT, PARENT_FAILED }

    private enum class PolicyCheckResult { PROCEED, HELD_FOR_REVIEW, TRANSIENT_FAILURE, SESSION_RETIRED }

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
        expectedGeneration: Long,
    ): PolicyCheckResult {
        val activeOps = allOps.filter {
            it.status == OutboxStatuses.PENDING_SYNC ||
                it.status == OutboxStatuses.SYNCING ||
                it.status == OutboxStatuses.NEEDS_ATTENTION
        }
        val totalValue = activeOps.fold(BigDecimal.ZERO) { acc, o -> acc + (o.amount ?: BigDecimal.ZERO) }
        val oldestSince = activeOps.minOfOrNull { it.offlineSinceEpochMs } ?: op.offlineSinceEpochMs

        val evalRes = safeApiCall {
            apiProvider.offlineSyncApi(expectedGeneration).offlineSyncEvaluatePolicy(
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
                if (apiProvider.sessionVault.currentGeneration() != expectedGeneration) {
                    return PolicyCheckResult.SESSION_RETIRED
                }
                val err = evalRes.error
                val status = err.httpStatus
                return when {
                    err.isNetworkError || status == null || status == 408 || status == 429 || status >= 500 -> {
                        markTransientRetry(op, now, err.code, err.message)
                        PolicyCheckResult.TRANSIENT_FAILURE
                    }
                    status == 401 || status == 403 || status == 409 || status == 422 -> {
                        markNeedsAttention(op, now, err, needsOwnerReview = op.needsOwnerReview)
                        PolicyCheckResult.HELD_FOR_REVIEW
                    }
                    else -> {
                        markPermanentFailure(op, now, err.code, err.message)
                        PolicyCheckResult.HELD_FOR_REVIEW
                    }
                }
            }
        }

        val decisionName = decision.decision.orEmpty()
        val isNonBlocking = !decision.approvedExceptionId.isNullOrBlank() ||
            decisionName.equals("within_limit", ignoreCase = true) ||
            decisionName.equals("warning", ignoreCase = true) ||
            decisionName.equals("Allowed", ignoreCase = true) ||
            (decision.hardLimitBreached == false && !decisionName.equals("owner_review_required", ignoreCase = true))
        if (isNonBlocking) {
            return PolicyCheckResult.PROCEED
        }

        val existingQueueLimitApprovalId = op.approvalRequestId
            ?.takeIf { op.approvalStatus?.contains("Duplicate", ignoreCase = true) != true }
        var approvalId = decision.pendingApprovalRequestId ?: existingQueueLimitApprovalId
        var approvalRequestedAt = op.approvalRequestedAtEpochMs
        if (approvalId.isNullOrBlank()) {
            val createRes = safeApiCall {
                apiProvider.approvalsApi(expectedGeneration).approvalsCreate(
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
            } else if (apiProvider.sessionVault.currentGeneration() != expectedGeneration) {
                return PolicyCheckResult.SESSION_RETIRED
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
                approvalStatus = if (!approvalId.isNullOrBlank()) "Pending (Queue Limit)" else op.approvalStatus,
                lastAttemptAtEpochMs = now,
                updatedAtEpochMs = now,
            ),
        )
        return PolicyCheckResult.HELD_FOR_REVIEW
    }

    private enum class DispatchOutcome { SYNCED, NEEDS_ATTENTION, FAILED, TRANSIENT_RETRY, SESSION_RETIRED }

    private suspend fun dispatchOperation(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        return try {
            when (op.operationType) {
                OutboxOperationTypes.CUSTOMER_CREATE -> dispatchCustomerCreate(op, now, expectedGeneration)
                OutboxOperationTypes.SALE_CHECKOUT -> dispatchSaleCheckout(op, now, expectedGeneration)
                OutboxOperationTypes.SALE_PAYMENT -> dispatchSalePayment(op, now, expectedGeneration)
                OutboxOperationTypes.PURCHASE_CREATE -> dispatchPurchaseCreate(op, now, expectedGeneration)
                OutboxOperationTypes.EXPENSE_CREATE -> dispatchExpenseCreate(op, now, expectedGeneration)
                OutboxOperationTypes.WASOOLI_COLLECTION -> dispatchWasooliCollection(op, now, expectedGeneration)
                OutboxOperationTypes.SALE_RETURN -> dispatchSaleReturn(op, now, expectedGeneration)
                OutboxOperationTypes.SALE_EXCHANGE -> dispatchSaleExchange(op, now, expectedGeneration)
                OutboxOperationTypes.SUPPLIER_PAYMENT -> dispatchSupplierPayment(op, now, expectedGeneration)
                OutboxOperationTypes.TRANSFER_DISPATCH -> dispatchTransferDispatch(op, now, expectedGeneration)
                OutboxOperationTypes.TRANSFER_RECEIPT -> dispatchTransferReceipt(op, now, expectedGeneration)
                else -> markPermanentFailure(
                    op = op,
                    now = now,
                    code = "unsupported_operation_type",
                    message = "Unsupported outbox operation type: ${op.operationType}",
                )
            }
        } catch (ce: CancellationException) {
            throw ce
        } catch (_: SessionGenerationMismatchException) {
            DispatchOutcome.SESSION_RETIRED
        } catch (io: IOException) {
            markTransientRetry(op, now, "network_error", io.message ?: "Network error while syncing.")
        } catch (ex: Exception) {
            markPermanentFailure(op, now, "payload_error", ex.message ?: "Invalid local operation payload.")
        }
    }

    private suspend fun dispatchCustomerCreate(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineCustomerCreatePayload>(op.payloadJson)
        val response = apiProvider.offlineSyncWriteApi(expectedGeneration).syncCreateCustomer(
            createCustomerCommand = CreateCustomerCommand(
                name = payload.name,
                phone = payload.phone,
                gstin = payload.gstin,
            ),
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            retryCount = op.retryCount,
        )
        return handleResponse(op, response, now, expectedGeneration) { body ->
            val serverId = body.id ?: op.operationId
            db.withTransaction {
                outboxDao.upsert(
                    op.copy(
                        status = OutboxStatuses.SYNCED,
                        serverEntityId = serverId,
                        serverReference = payload.name,
                        syncedAtEpochMs = now,
                        lastAttemptAtEpochMs = now,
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

    private suspend fun dispatchSaleCheckout(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineCheckoutPayload>(op.payloadJson)
        val resolvedCustomerId = resolveCustomerIdForSync(payload.customerId, op.dependencyOperationId)
        val command = CheckoutCommand(
            lines = payload.lines.map {
                CheckoutCartLine(
                    productId = it.productId,
                    qty = it.enteredQty ?: it.qty,
                    imei = it.imei,
                    isGift = it.isGift,
                    overridePricePerUnit = it.overridePricePerUnit,
                    productVariantId = it.productVariantId,
                    unit = it.enteredUnit ?: it.unit,
                    priceTier = it.priceTier,
                    discountPercent = it.discountPercent,
                    discountAmount = it.discountAmount,
                )
            },
            customerId = resolvedCustomerId,
            walkInCustomerName = payload.walkInCustomerName,
            invoiceDiscount = payload.invoiceDiscount,
            invoiceDiscountPercent = payload.invoiceDiscountPercent,
            invoiceType = payload.invoiceType,
            payments = payload.payments.map {
                CheckoutPayment(
                    paymentMode = it.paymentMode,
                    amount = it.amount,
                    paymentReference = it.paymentReference,
                    maskedPayerDetails = it.maskedPayerDetails,
                )
            },
            description = payload.description,
            dueDate = payload.dueDate?.trim()?.takeIf { it.isNotEmpty() },
            reservedInvoiceNumber = payload.reservedInvoiceNumber,
        )

        val response = apiProvider.offlineSyncWriteApi(expectedGeneration).syncPosCheckout(
            checkoutCommand = command,
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )

        return handleResponse(op, response, now, expectedGeneration) { body ->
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
                        lastAttemptAtEpochMs = now,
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
                if (payload.localSaleId != serverSaleId) {
                    saleDao.deleteById(payload.localSaleId)
                }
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

    private suspend fun dispatchSalePayment(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineSalePaymentPayload>(op.payloadJson)
        val resolvedSaleId = resolveSaleIdForSync(payload.saleId, op.dependencyOperationId)
        val response = apiProvider.offlineSyncWriteApi(expectedGeneration).syncSalesRecordPayment(
            id = resolvedSaleId,
            recordPaymentBody = RecordPaymentBody(
                amount = payload.amount,
                paymentMode = payload.paymentMode,
                paymentReference = payload.paymentReferenceDetail,
                maskedPayerDetails = payload.maskedPayerDetails,
            ),
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )

        return handleResponse(op, response, now, expectedGeneration) { body ->
            val serverPaymentId = body.paymentId ?: op.operationId
            db.withTransaction {
                outboxDao.upsert(
                    op.copy(
                        status = OutboxStatuses.SYNCED,
                        serverEntityId = serverPaymentId,
                        syncedAtEpochMs = now,
                        lastAttemptAtEpochMs = now,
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

    private suspend fun dispatchPurchaseCreate(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflinePurchaseCreatePayload>(op.payloadJson)
        val response = apiProvider.offlineSyncWriteApi(expectedGeneration).syncPurchaseCreate(
            command = StockInCommand(
                productId = payload.productId,
                qty = payload.qty,
                purchaseRate = payload.purchaseRate,
                supplierId = payload.supplierId,
                supplierName = payload.supplierName,
                supplierPhone = payload.supplierPhone,
                supplierAddress = payload.supplierAddress,
                purchaseDate = payload.purchaseDate,
                supplierInvoiceNo = payload.supplierInvoiceNo,
                imeis = payload.imeis,
                productVariantId = payload.productVariantId,
                freight = payload.freight,
                purchaseDiscount = payload.purchaseDiscount,
                nonCreditableTax = payload.nonCreditableTax,
                otherAdjustments = payload.otherAdjustments,
                amountPaid = payload.amountPaid,
                paymentMode = payload.paymentMode,
                paymentAccountId = payload.paymentAccountId,
                documentClassification = payload.documentClassification,
            ),
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )
        return handleResponse(op, response, now, expectedGeneration) { body ->
            markSynced(op, body.purchaseId ?: op.operationId, op.serverReference, now)
        }
    }

    private suspend fun dispatchExpenseCreate(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineExpenseCreatePayload>(op.payloadJson)
        val response = apiProvider.offlineSyncWriteApi(expectedGeneration).syncExpenseCreate(
            command = CreateExpenseCommand(
                description = payload.description,
                amount = payload.amount,
                category = payload.category,
                expenseDate = payload.expenseDate,
                branchId = payload.branchId,
                notes = payload.notes,
                paymentMode = payload.paymentMode,
                paymentAccountId = payload.paymentAccountId,
                categoryId = payload.categoryId,
                approvalRequestId = payload.approvalRequestId,
            ),
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )
        return handleResponse(op, response, now, expectedGeneration) { body ->
            markSynced(op, body.id ?: op.operationId, op.serverReference, now)
        }
    }

    private suspend fun dispatchWasooliCollection(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineWasooliCollectionPayload>(op.payloadJson)
        val resolvedCustomerId = resolveCustomerIdForSync(payload.customerId, op.dependencyOperationId)
            ?: payload.customerId
        val response = apiProvider.offlineSyncWriteApi(expectedGeneration).syncWasooliCollection(
            body = RecordWasooliCollectionBody(
                customerId = resolvedCustomerId,
                amount = payload.amount,
                paymentMode = payload.paymentMode,
                branchId = payload.branchId,
                assignmentId = payload.assignmentId,
                reference = payload.reference,
                notes = payload.notes,
            ),
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )
        return handleResponse(op, response, now, expectedGeneration) { body ->
            markSynced(op, body.collectionId ?: op.operationId, op.serverReference, now)
        }
    }

    private suspend fun dispatchSaleReturn(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineSaleReturnPayload>(op.payloadJson)
        val resolvedSaleId = resolveSaleIdForSync(payload.saleId, op.dependencyOperationId)
        val response = apiProvider.offlineSyncWriteApi(expectedGeneration).syncSaleReturn(
            id = resolvedSaleId,
            body = RefundSaleBody(
                saleItemIds = payload.saleItemIds,
                reason = payload.reason,
                refundAmount = payload.refundAmount,
                returnBranchId = payload.returnBranchId,
                damagedSaleItemIds = payload.damagedSaleItemIds,
            ),
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )
        if (apiProvider.sessionVault.currentGeneration() != expectedGeneration) {
            return DispatchOutcome.SESSION_RETIRED
        }
        return if (response.isSuccessful) {
            try {
                markSynced(op, resolvedSaleId, op.serverReference, now)
                DispatchOutcome.SYNCED
            } catch (ce: CancellationException) {
                throw ce
            } catch (ex: Exception) {
                markTransientRetry(
                    op = op,
                    now = now,
                    code = "local_reconcile_error",
                    message = ex.message ?: "Local reconciliation failed; will replay idempotently.",
                )
            }
        } else {
            handleErrorResponse(op, response.code(), response.errorBody()?.string(), now)
        }
    }

    private suspend fun dispatchSaleExchange(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineSaleExchangePayload>(op.payloadJson)
        val resolvedSaleId = resolveSaleIdForSync(payload.saleId, op.dependencyOperationId)
        val response = apiProvider.offlineSyncWriteApi(expectedGeneration).syncSaleExchange(
            id = resolvedSaleId,
            body = ExchangeSaleBody(
                returnSaleItemIds = payload.returnSaleItemIds,
                replacementLines = payload.replacementLines.map {
                    CheckoutCartLine(
                        productId = it.productId,
                        qty = it.enteredQty ?: it.qty,
                        imei = it.imei,
                        isGift = it.isGift,
                        overridePricePerUnit = it.overridePricePerUnit,
                        productVariantId = it.productVariantId,
                        unit = it.enteredUnit ?: it.unit,
                    )
                },
                reason = payload.reason,
                returnAmount = payload.returnAmount,
                damagedSaleItemIds = payload.damagedSaleItemIds,
                returnBranchId = payload.returnBranchId,
                replacementInvoiceDiscount = payload.replacementInvoiceDiscount,
                settlementPayments = payload.settlementPayments.map {
                    CheckoutPayment(
                        paymentMode = it.paymentMode,
                        amount = it.amount,
                        paymentReference = it.paymentReference,
                        maskedPayerDetails = it.maskedPayerDetails,
                    )
                },
                refundSettlementAmount = payload.refundSettlementAmount,
                refundSettlementPaymentMode = payload.refundSettlementPaymentMode,
                description = payload.description,
            ),
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )
        return handleResponse(op, response, now, expectedGeneration) { body ->
            markSynced(
                op,
                body.exchangeId ?: op.operationId,
                body.replacementInvoiceNumber ?: op.serverReference,
                now,
            )
        }
    }

    private suspend fun dispatchSupplierPayment(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineSupplierPaymentPayload>(op.payloadJson)
        val response = apiProvider.offlineSyncWriteApi(expectedGeneration).syncSupplierPayment(
            id = payload.supplierId,
            body = RecordSupplierTransactionBody(
                type = payload.type,
                amount = payload.amount,
                paymentMode = payload.paymentMode,
                referenceNo = payload.referenceNo,
                txnDate = payload.txnDate,
                notes = payload.notes,
                paymentAccountId = payload.paymentAccountId,
                approvalRequestId = payload.approvalRequestId,
            ),
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )
        return handleResponse(op, response, now, expectedGeneration) { body ->
            markSynced(op, body.id ?: op.operationId, op.serverReference, now)
        }
    }

    private suspend fun dispatchTransferDispatch(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineTransferDispatchPayload>(op.payloadJson)
        val response = apiProvider.offlineSyncWriteApi(expectedGeneration).syncTransferDispatch(
            id = payload.transferId,
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )
        return handleResponse(op, response, now, expectedGeneration) {
            markSynced(op, payload.transferId, op.serverReference, now)
        }
    }

    private suspend fun dispatchTransferReceipt(
        op: OutboxOperationEntity,
        now: Long,
        expectedGeneration: Long,
    ): DispatchOutcome {
        val payload = MuhaasibJson.instance.decodeFromString<OfflineTransferReceiptPayload>(op.payloadJson)
        val response = apiProvider.offlineSyncWriteApi(expectedGeneration).syncTransferReceipt(
            id = payload.transferId,
            body = ReceiveTransferRequest(
                receivedQty = payload.receivedQty,
                damagedQty = payload.damagedQty,
                shortQty = payload.shortQty,
                closeRemainderAsShortage = payload.closeRemainderAsShortage,
                discrepancyReason = payload.discrepancyReason,
                notes = payload.notes,
                receivedImeiStrings = payload.receivedImeiStrings,
                damagedImeiStrings = payload.damagedImeiStrings,
                shortImeiStrings = payload.shortImeiStrings,
            ),
            idempotencyKey = op.operationId,
            operationId = op.operationId,
            branchId = payload.branchId,
            retryCount = op.retryCount,
        )
        return handleResponse(op, response, now, expectedGeneration) {
            markSynced(op, payload.transferId, op.serverReference, now)
        }
    }

    private suspend fun markSynced(
        op: OutboxOperationEntity,
        serverEntityId: String,
        serverReference: String?,
        now: Long,
    ) {
        outboxDao.upsert(
            op.copy(
                status = OutboxStatuses.SYNCED,
                serverEntityId = serverEntityId,
                serverReference = serverReference,
                syncedAtEpochMs = now,
                lastAttemptAtEpochMs = now,
                updatedAtEpochMs = now,
                lastErrorCode = null,
                lastErrorMessage = null,
                conflictReasonCode = null,
                needsOwnerReview = false,
            ),
        )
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
        expectedGeneration: Long,
        onSuccess: suspend (T) -> Unit,
    ): DispatchOutcome {
        if (apiProvider.sessionVault.currentGeneration() != expectedGeneration) {
            return DispatchOutcome.SESSION_RETIRED
        }
        if (response.isSuccessful) {
            val body = response.body()
                ?: return markPermanentFailure(op, now, "empty_response", "Server returned empty response.")
            return try {
                onSuccess(body)
                DispatchOutcome.SYNCED
            } catch (ce: CancellationException) {
                throw ce
            } catch (ex: Exception) {
                markTransientRetry(
                    op = op,
                    now = now,
                    code = "local_reconcile_error",
                    message = ex.message ?: "Local reconciliation failed; will replay idempotently.",
                )
            }
        }

        val httpCode = response.code()
        val errorBody = response.errorBody()?.string()
        return handleErrorResponse(op, httpCode, errorBody, now)
    }

    private suspend fun handleErrorResponse(
        op: OutboxOperationEntity,
        httpCode: Int,
        errorBody: String?,
        now: Long,
    ): DispatchOutcome {
        val apiError = ApiProblemParser.parseHttpError(httpCode, errorBody)

        return when {
            httpCode == 408 || httpCode == 429 || httpCode >= 500 -> {
                markTransientRetry(op, now, apiError.code, apiError.message)
            }
            httpCode == 409 && apiError.code == "serialization_conflict" -> {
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
                lastAttemptAtEpochMs = now,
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
        val preservedConflictCode = if (op.conflictReasonCode == OutboxRepository.CONFLICT_QUEUE_LIMIT_BREACH) {
            op.conflictReasonCode
        } else {
            error.code
        }
        outboxDao.upsert(
            op.copy(
                status = OutboxStatuses.NEEDS_ATTENTION,
                conflictReasonCode = preservedConflictCode,
                lastErrorCode = error.code,
                lastErrorMessage = error.message,
                needsOwnerReview = needsOwnerReview || op.needsOwnerReview,
                lastAttemptAtEpochMs = now,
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
                    lastAttemptAtEpochMs = now,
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
