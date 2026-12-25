package com.muhaasib.app.data.offline

import androidx.room.withTransaction
import com.muhaasib.app.api.generated.models.CreateApprovalBody
import com.muhaasib.app.api.generated.models.OfflineQueueLimitRuleDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.data.local.BranchDao
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.CustomerDao
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.local.OutboxDao
import com.muhaasib.app.data.local.OutboxOperationEntity
import com.muhaasib.app.data.local.OutboxOperationTypes
import com.muhaasib.app.data.local.OutboxStatuses
import com.muhaasib.app.data.local.PaymentVerificationStatuses
import com.muhaasib.app.data.local.ProvisionalInventoryDao
import com.muhaasib.app.data.local.ProvisionalInventoryMovementEntity
import com.muhaasib.app.data.local.QueueLimitCacheDao
import com.muhaasib.app.data.local.QueueLimitCacheEntity
import com.muhaasib.app.data.local.SaleCacheEntity
import com.muhaasib.app.data.local.SaleDao
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import java.math.BigDecimal
import java.math.RoundingMode
import java.time.Instant
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter
import java.util.UUID
import java.util.concurrent.atomic.AtomicInteger
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
class OutboxRepository @Inject constructor(
    private val db: MuhaasibDatabase,
    private val outboxDao: OutboxDao,
    private val provisionalInventoryDao: ProvisionalInventoryDao,
    private val queueLimitCacheDao: QueueLimitCacheDao,
    private val customerDao: CustomerDao,
    private val saleDao: SaleDao,
    private val branchDao: BranchDao,
    private val apiProvider: MuhaasibApiProvider,
    private val deviceIdentityProvider: DeviceIdentityProvider,
    private val networkMonitor: NetworkMonitor,
    private val clock: ClockProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    private val offlineInvoiceSeq = AtomicInteger(1)

    fun observeAllOperations(): Flow<List<OutboxOperationEntity>> = outboxDao.observeAll()

    fun observeProvisionalMovements(branchId: String): Flow<List<ProvisionalInventoryMovementEntity>> =
        provisionalInventoryDao.observeForBranch(branchId)

    fun observeQueueLimits(branchId: String?): Flow<QueueLimitCacheEntity?> =
        queueLimitCacheDao.observe(limitScopeKey(branchId))

    fun observeGlobalSyncStatus(branchId: String?): Flow<GlobalSyncStatus> =
        combine(
            networkMonitor.isOnline,
            outboxDao.observeAll(),
            queueLimitCacheDao.observe(limitScopeKey(branchId)),
        ) { isOnline, ops, limits ->
            val syncingCount = ops.count { it.status == OutboxStatuses.SYNCING }
            val pendingCount = ops.count { it.status == OutboxStatuses.PENDING_SYNC }
            val needsAttentionCount = ops.count { it.status == OutboxStatuses.NEEDS_ATTENTION }
            val failedCount = ops.count { it.status == OutboxStatuses.FAILED }
            val pendingVerificationCount = ops.count {
                it.paymentVerificationStatus == PaymentVerificationStatuses.PENDING_VERIFICATION
            }

            val activeOps = ops.filter {
                it.status == OutboxStatuses.PENDING_SYNC ||
                    it.status == OutboxStatuses.SYNCING ||
                    it.status == OutboxStatuses.NEEDS_ATTENTION
            }
            val pendingValue = activeOps.fold(BigDecimal.ZERO) { acc, op ->
                acc + (op.amount ?: BigDecimal.ZERO)
            }
            val oldestSince = activeOps.minOfOrNull { it.offlineSinceEpochMs }

            val evaluation = evaluateAgainstLimits(
                activeOps = activeOps,
                additionalAmount = BigDecimal.ZERO,
                additionalCount = 0,
                limits = limits,
                nowEpochMs = clock.nowEpochMs(),
            )

            val badgeState = when {
                !isOnline -> GlobalSyncBadgeState.OFFLINE
                syncingCount > 0 -> GlobalSyncBadgeState.SYNCING
                needsAttentionCount > 0 || failedCount > 0 -> GlobalSyncBadgeState.NEEDS_ATTENTION
                pendingCount > 0 -> GlobalSyncBadgeState.PENDING_SYNC
                ops.any { it.status == OutboxStatuses.SYNCED } -> GlobalSyncBadgeState.ALL_SYNCED
                else -> GlobalSyncBadgeState.ONLINE
            }

            GlobalSyncStatus(
                isOnline = isOnline,
                badgeState = badgeState,
                syncingCount = syncingCount,
                pendingCount = pendingCount,
                needsAttentionCount = needsAttentionCount,
                failedCount = failedCount,
                pendingVerificationCount = pendingVerificationCount,
                pendingValue = pendingValue,
                oldestPendingSinceEpochMs = oldestSince,
                warningMessage = evaluation.warningMessage,
                hardLimitBreached = evaluation.hardLimitBreached,
            )
        }

    suspend fun recoverInterruptedSyncing(): Int = withContext(ioDispatcher) {
        outboxDao.recoverInterruptedSyncing(clock.nowEpochMs())
    }

    suspend fun evaluateCurrentQueuePolicy(
        branchId: String?,
        additionalAmount: BigDecimal = BigDecimal.ZERO,
    ): QueuePolicyEvaluation = withContext(ioDispatcher) {
        val activeOps = getActiveOps()
        val limits = getEffectiveLimits(branchId)
        evaluateAgainstLimits(
            activeOps = activeOps,
            additionalAmount = additionalAmount,
            additionalCount = 1,
            limits = limits,
            nowEpochMs = clock.nowEpochMs(),
        )
    }

    suspend fun enqueueSaleCheckout(
        branchId: String,
        lines: List<OfflineCheckoutLinePayload>,
        customerId: String?,
        walkInCustomerName: String?,
        invoiceDiscount: BigDecimal,
        payments: List<OfflinePaymentLinePayload>,
        description: String?,
        estimatedGrandTotal: BigDecimal,
        saveWithOwnerReview: Boolean = false,
        dueDate: String? = null,
    ): OfflineEnqueueOutcome = withContext(ioDispatcher) {
        val session = apiProvider.sessionVault.getSession()
            ?: return@withContext OfflineEnqueueOutcome.Error(
                ApiError(code = "unauthenticated", message = "Sign in before saving offline sales."),
            )
        if (lines.isEmpty()) {
            return@withContext OfflineEnqueueOutcome.Error(
                ApiError(code = "empty_cart", message = "Add at least one item before saving."),
            )
        }

        val now = clock.nowEpochMs()
        val activeOps = getActiveOps()
        val limits = getEffectiveLimits(branchId)
        val evaluation = evaluateAgainstLimits(
            activeOps = activeOps,
            additionalAmount = estimatedGrandTotal,
            additionalCount = 1,
            limits = limits,
            nowEpochMs = now,
        )
        if (evaluation.hardLimitBreached && !saveWithOwnerReview) {
            return@withContext OfflineEnqueueOutcome.HardLimitBlocked(
                reason = evaluation.reason ?: "Offline queue hard limit reached.",
                breachedDimensions = evaluation.breachedDimensions,
                pendingValue = activeOps.fold(BigDecimal.ZERO) { acc, o -> acc + (o.amount ?: BigDecimal.ZERO) } + estimatedGrandTotal,
                pendingCount = activeOps.size + 1,
            )
        }

        val operationId = UUID.randomUUID().toString()
        val localSaleId = "$LOCAL_SALE_PREFIX$operationId"
        val branchCode = branchDao.getActiveBranches().firstOrNull { it.id == branchId }?.code
            ?: branchId.take(4).uppercase()
        val deviceId = deviceIdentityProvider.deviceId()
        val localInvoiceNumber = generateOfflineInvoiceNumber(branchCode, deviceId, now)

        val resolvedCustomerResolution = resolveLocalCustomerDependency(customerId)
        val totalPaid = payments.fold(BigDecimal.ZERO) { acc, p -> acc + p.amount }
        val balance = (estimatedGrandTotal - totalPaid).max(BigDecimal.ZERO)

        val hasUnverifiedElectronicPayment = payments.any {
            it.amount > BigDecimal.ZERO && isElectronicPaymentMode(it.paymentMode)
        }
        val paymentVerificationStatus = if (hasUnverifiedElectronicPayment) {
            PaymentVerificationStatuses.PENDING_VERIFICATION
        } else {
            PaymentVerificationStatuses.NOT_REQUIRED
        }

        val primaryPaymentMode = payments.firstOrNull { it.amount > BigDecimal.ZERO }?.paymentMode ?: "Credit"
        val payload = OfflineCheckoutPayload(
            localSaleId = localSaleId,
            localInvoiceNumber = localInvoiceNumber,
            branchId = branchId,
            lines = lines,
            customerId = resolvedCustomerResolution.effectiveCustomerId,
            walkInCustomerName = walkInCustomerName?.takeIf { it.isNotBlank() },
            invoiceDiscount = invoiceDiscount,
            invoiceType = "TaxInvoice",
            payments = payments,
            description = description?.takeIf { it.isNotBlank() },
            estimatedGrandTotal = estimatedGrandTotal,
            totalPaid = totalPaid,
            dueDate = dueDate?.trim()?.takeIf { it.isNotEmpty() },
        )

        val customerNameForDisplay = when {
            !walkInCustomerName.isNullOrBlank() -> walkInCustomerName.trim()
            !resolvedCustomerResolution.effectiveCustomerId.isNullOrBlank() ->
                customerDao.getById(resolvedCustomerResolution.effectiveCustomerId)?.name ?: "Customer"
            else -> "Walk-in"
        }

        val outboxEntity = OutboxOperationEntity(
            operationId = operationId,
            operationType = OutboxOperationTypes.SALE_CHECKOUT,
            status = OutboxStatuses.PENDING_SYNC,
            branchId = branchId,
            customerId = resolvedCustomerResolution.effectiveCustomerId,
            userId = session.userId,
            deviceId = deviceId,
            title = "Sale $localInvoiceNumber",
            summary = "$customerNameForDisplay • ${lines.sumOf { it.qty }} items",
            amount = estimatedGrandTotal,
            paymentMode = primaryPaymentMode,
            paymentVerificationStatus = paymentVerificationStatus,
            payloadJson = MuhaasibJson.instance.encodeToString(payload),
            dependencyOperationId = resolvedCustomerResolution.dependencyOperationId,
            createdAtEpochMs = now,
            updatedAtEpochMs = now,
            lastAttemptAtEpochMs = null,
            nextAttemptAtEpochMs = null,
            retryCount = 0,
            lastErrorCode = null,
            lastErrorMessage = if (saveWithOwnerReview) evaluation.reason else null,
            conflictReasonCode = if (saveWithOwnerReview) CONFLICT_QUEUE_LIMIT_BREACH else null,
            needsOwnerReview = saveWithOwnerReview,
            approvalRequestId = null,
            approvalRequestedAtEpochMs = null,
            approvalStatus = if (saveWithOwnerReview) "Required" else null,
            serverEntityId = null,
            serverReference = localInvoiceNumber,
            syncedAtEpochMs = null,
            offlineSinceEpochMs = activeOps.minOfOrNull { it.offlineSinceEpochMs } ?: now,
        )

        val saleCacheEntity = SaleCacheEntity(
            id = localSaleId,
            branchId = branchId,
            invoiceNumber = localInvoiceNumber,
            saleDateIso = Instant.ofEpochMilli(now).toString(),
            customerName = customerNameForDisplay,
            grandTotal = estimatedGrandTotal,
            amountPaid = totalPaid,
            balance = balance,
            hasDue = balance > BigDecimal.ZERO,
            status = "PendingSync",
            invoiceType = "TaxInvoice",
            paymentMode = primaryPaymentMode,
            lastSyncedAtEpochMs = now,
        )

        val provisionalMovements = lines.map { line ->
            ProvisionalInventoryMovementEntity(
                operationId = operationId,
                branchId = branchId,
                productId = line.productId,
                productName = line.productName,
                qtyDelta = line.qty.negate(),
                createdAtEpochMs = now,
            )
        }

        db.withTransaction {
            outboxDao.upsert(outboxEntity)
            saleDao.upsert(saleCacheEntity)
            if (provisionalMovements.isNotEmpty()) {
                provisionalInventoryDao.insertAll(provisionalMovements)
            }
        }

        OfflineEnqueueOutcome.Enqueued(
            operationId = operationId,
            localEntityId = localSaleId,
            localReference = localInvoiceNumber,
            triggeredImmediateSync = networkMonitor.isOnline.value,
            warningMessage = evaluation.warningMessage,
        )
    }

    suspend fun enqueueCustomerCreate(
        branchId: String?,
        name: String,
        phone: String?,
        gstin: String?,
    ): OfflineEnqueueOutcome = withContext(ioDispatcher) {
        val trimmedName = name.trim()
        if (trimmedName.isBlank()) {
            return@withContext OfflineEnqueueOutcome.Error(
                ApiError(code = "customer_name_required", message = "Customer name is required."),
            )
        }
        val session = apiProvider.sessionVault.getSession()
            ?: return@withContext OfflineEnqueueOutcome.Error(
                ApiError(code = "unauthenticated", message = "Sign in before creating customers."),
            )

        val now = clock.nowEpochMs()
        val operationId = UUID.randomUUID().toString()
        val localCustomerId = "$LOCAL_CUSTOMER_PREFIX$operationId"
        val deviceId = deviceIdentityProvider.deviceId()
        val activeOps = getActiveOps()

        val payload = OfflineCustomerCreatePayload(
            localCustomerId = localCustomerId,
            name = trimmedName,
            phone = phone?.trim()?.takeIf { it.isNotEmpty() },
            gstin = gstin?.trim()?.takeIf { it.isNotEmpty() },
        )

        val outboxEntity = OutboxOperationEntity(
            operationId = operationId,
            operationType = OutboxOperationTypes.CUSTOMER_CREATE,
            status = OutboxStatuses.PENDING_SYNC,
            branchId = branchId,
            customerId = localCustomerId,
            userId = session.userId,
            deviceId = deviceId,
            title = "New Customer: $trimmedName",
            summary = payload.phone ?: "Quick offline customer",
            amount = null,
            paymentMode = null,
            paymentVerificationStatus = PaymentVerificationStatuses.NOT_REQUIRED,
            payloadJson = MuhaasibJson.instance.encodeToString(payload),
            dependencyOperationId = null,
            createdAtEpochMs = now,
            updatedAtEpochMs = now,
            lastAttemptAtEpochMs = null,
            nextAttemptAtEpochMs = null,
            retryCount = 0,
            lastErrorCode = null,
            lastErrorMessage = null,
            conflictReasonCode = null,
            needsOwnerReview = false,
            approvalRequestId = null,
            approvalRequestedAtEpochMs = null,
            approvalStatus = null,
            serverEntityId = null,
            serverReference = localCustomerId,
            syncedAtEpochMs = null,
            offlineSinceEpochMs = activeOps.minOfOrNull { it.offlineSinceEpochMs } ?: now,
        )

        val customerCacheEntity = CustomerCacheEntity(
            id = localCustomerId,
            name = trimmedName,
            phone = payload.phone,
            totalPurchases = BigDecimal.ZERO,
            currentCreditBalance = BigDecimal.ZERO,
            lastSyncedAtEpochMs = now,
        )

        db.withTransaction {
            outboxDao.upsert(outboxEntity)
            customerDao.insertAll(listOf(customerCacheEntity))
        }

        OfflineEnqueueOutcome.Enqueued(
            operationId = operationId,
            localEntityId = localCustomerId,
            localReference = trimmedName,
            triggeredImmediateSync = networkMonitor.isOnline.value,
        )
    }

    suspend fun enqueueSalePayment(
        saleId: String,
        branchId: String,
        amount: BigDecimal,
        paymentMode: String,
        paymentReferenceDetail: String? = null,
        saveWithOwnerReview: Boolean = false,
    ): OfflineEnqueueOutcome = withContext(ioDispatcher) {
        if (amount <= BigDecimal.ZERO) {
            return@withContext OfflineEnqueueOutcome.Error(
                ApiError(code = "invalid_payment_amount", message = "Enter a valid positive payment amount."),
            )
        }
        val session = apiProvider.sessionVault.getSession()
            ?: return@withContext OfflineEnqueueOutcome.Error(
                ApiError(code = "unauthenticated", message = "Sign in before recording payments."),
            )

        val now = clock.nowEpochMs()
        val activeOps = getActiveOps()
        val limits = getEffectiveLimits(branchId)
        val evaluation = evaluateAgainstLimits(
            activeOps = activeOps,
            additionalAmount = amount,
            additionalCount = 1,
            limits = limits,
            nowEpochMs = now,
        )
        if (evaluation.hardLimitBreached && !saveWithOwnerReview) {
            return@withContext OfflineEnqueueOutcome.HardLimitBlocked(
                reason = evaluation.reason ?: "Offline queue hard limit reached.",
                breachedDimensions = evaluation.breachedDimensions,
                pendingValue = activeOps.fold(BigDecimal.ZERO) { acc, o -> acc + (o.amount ?: BigDecimal.ZERO) } + amount,
                pendingCount = activeOps.size + 1,
            )
        }

        val operationId = UUID.randomUUID().toString()
        val deviceId = deviceIdentityProvider.deviceId()
        val saleResolution = resolveLocalSaleDependency(saleId)
        val cachedSale = saleDao.getById(saleResolution.effectiveSaleId) ?: saleDao.getById(saleId)
        val localRef = "PAY-${operationId.take(8).uppercase()}"
        val verificationStatus = if (isElectronicPaymentMode(paymentMode)) {
            PaymentVerificationStatuses.PENDING_VERIFICATION
        } else {
            PaymentVerificationStatuses.NOT_REQUIRED
        }

        val payload = OfflineSalePaymentPayload(
            saleId = saleResolution.effectiveSaleId,
            branchId = branchId,
            amount = amount,
            paymentMode = paymentMode,
            localPaymentReference = localRef,
            paymentReferenceDetail = paymentReferenceDetail?.trim()?.takeIf { it.isNotEmpty() },
        )

        val outboxEntity = OutboxOperationEntity(
            operationId = operationId,
            operationType = OutboxOperationTypes.SALE_PAYMENT,
            status = OutboxStatuses.PENDING_SYNC,
            branchId = branchId,
            customerId = null,
            userId = session.userId,
            deviceId = deviceId,
            title = "Payment ${cachedSale?.invoiceNumber ?: saleId.take(8)}",
            summary = "${paymentMode} • ₹${amount.toPlainString()}",
            amount = amount,
            paymentMode = paymentMode,
            paymentVerificationStatus = verificationStatus,
            payloadJson = MuhaasibJson.instance.encodeToString(payload),
            dependencyOperationId = saleResolution.dependencyOperationId,
            createdAtEpochMs = now,
            updatedAtEpochMs = now,
            lastAttemptAtEpochMs = null,
            nextAttemptAtEpochMs = null,
            retryCount = 0,
            lastErrorCode = null,
            lastErrorMessage = if (saveWithOwnerReview) evaluation.reason else null,
            conflictReasonCode = if (saveWithOwnerReview) CONFLICT_QUEUE_LIMIT_BREACH else null,
            needsOwnerReview = saveWithOwnerReview,
            approvalRequestId = null,
            approvalRequestedAtEpochMs = null,
            approvalStatus = if (saveWithOwnerReview) "Required" else null,
            serverEntityId = null,
            serverReference = cachedSale?.invoiceNumber ?: localRef,
            syncedAtEpochMs = null,
            offlineSinceEpochMs = activeOps.minOfOrNull { it.offlineSinceEpochMs } ?: now,
        )

        db.withTransaction {
            outboxDao.upsert(outboxEntity)
            if (cachedSale != null) {
                val updatedPaid = cachedSale.amountPaid + amount
                val updatedBalance = (cachedSale.grandTotal - updatedPaid).max(BigDecimal.ZERO)
                saleDao.upsert(
                    cachedSale.copy(
                        amountPaid = updatedPaid,
                        balance = updatedBalance,
                        hasDue = updatedBalance > BigDecimal.ZERO,
                        lastSyncedAtEpochMs = now,
                    ),
                )
            }
        }

        OfflineEnqueueOutcome.Enqueued(
            operationId = operationId,
            localEntityId = localRef,
            localReference = cachedSale?.invoiceNumber ?: localRef,
            triggeredImmediateSync = networkMonitor.isOnline.value,
            warningMessage = evaluation.warningMessage,
        )
    }

    suspend fun refreshQueueLimits(branchId: String?, expectedGeneration: Long? = null): AppResult<QueueLimitCacheEntity> = withContext(ioDispatcher) {
        val res = safeApiCall { apiProvider.offlineSyncApi(expectedGeneration).offlineSyncGetLimits(branchId) }
        when (res) {
            is AppResult.Failure -> res
            is AppResult.Success -> {
                val dto = res.value
                val effective = dto.effective ?: OfflineQueueLimitRuleDto()
                val now = clock.nowEpochMs()
                val entity = QueueLimitCacheEntity(
                    scopeKey = limitScopeKey(branchId),
                    effectiveScope = dto.effectiveScope,
                    maxPendingValue = effective.maxPendingValue,
                    maxPendingCount = effective.maxPendingCount,
                    maxOfflineDurationMinutes = effective.maxOfflineDurationMinutes,
                    warningPercent = effective.warningPercent,
                    syncedAtEpochMs = now,
                )
                queueLimitCacheDao.upsert(entity)
                AppResult.Success(entity)
            }
        }
    }

    suspend fun requestOwnerReviewForOperation(
        operationId: String,
        reason: String? = null,
    ): AppResult<OutboxOperationEntity> = withContext(ioDispatcher) {
        if (!networkMonitor.isOnline.value) {
            return@withContext AppResult.Failure(
                ApiError(code = "offline", message = "Owner review requests require an internet connection."),
            )
        }
        val op = outboxDao.getById(operationId)
            ?: return@withContext AppResult.Failure(
                ApiError(code = "operation_not_found", message = "Queued operation not found."),
            )

        val approvalType = when {
            op.lastErrorCode == CONFLICT_DUPLICATE_SALE || op.conflictReasonCode == CONFLICT_DUPLICATE_SALE ->
                APPROVAL_OFFLINE_DUPLICATE_SALE
            else -> APPROVAL_OFFLINE_QUEUE_LIMIT_BREACH
        }
        val requestBody = CreateApprovalBody(
            operationType = approvalType,
            entityType = "OfflineOperation",
            entityId = op.operationId,
            branchId = op.branchId,
            requestedValue = op.amount,
            requestReason = reason?.takeIf { it.isNotBlank() }
                ?: op.lastErrorMessage
                ?: "Owner review requested for offline operation ${op.serverReference ?: op.operationId}",
            isOffline = false,
        )

        when (val res = safeApiCall { apiProvider.approvalsApi().approvalsCreate(requestBody) }) {
            is AppResult.Failure -> res
            is AppResult.Success -> {
                val now = clock.nowEpochMs()
                val statusLabel = if (approvalType == APPROVAL_OFFLINE_DUPLICATE_SALE) {
                    "${res.value.decision ?: "Pending"} (Duplicate)"
                } else {
                    "${res.value.decision ?: "Pending"} (Queue Limit)"
                }
                val updated = op.copy(
                    status = OutboxStatuses.NEEDS_ATTENTION,
                    needsOwnerReview = true,
                    approvalRequestId = res.value.id,
                    approvalRequestedAtEpochMs = now,
                    approvalStatus = statusLabel,
                    updatedAtEpochMs = now,
                )
                outboxDao.upsert(updated)
                AppResult.Success(updated)
            }
        }
    }

    suspend fun retryOperation(operationId: String): AppResult<OutboxOperationEntity> = withContext(ioDispatcher) {
        val op = outboxDao.getById(operationId)
            ?: return@withContext AppResult.Failure(
                ApiError(code = "operation_not_found", message = "Queued operation not found."),
            )
        val now = clock.nowEpochMs()
        val updated = op.copy(
            status = OutboxStatuses.PENDING_SYNC,
            nextAttemptAtEpochMs = null,
            updatedAtEpochMs = now,
        )
        val restoredMovements = if (
            op.status == OutboxStatuses.FAILED &&
            op.operationType == OutboxOperationTypes.SALE_CHECKOUT
        ) {
            runCatching {
                val payload = MuhaasibJson.instance.decodeFromString<OfflineCheckoutPayload>(op.payloadJson)
                payload.lines.map { line ->
                    ProvisionalInventoryMovementEntity(
                        operationId = op.operationId,
                        branchId = payload.branchId,
                        productId = line.productId,
                        productName = line.productName,
                        qtyDelta = line.qty.negate(),
                        createdAtEpochMs = op.createdAtEpochMs,
                    )
                }
            }.getOrDefault(emptyList())
        } else {
            emptyList()
        }
        db.withTransaction {
            outboxDao.upsert(updated)
            if (restoredMovements.isNotEmpty()) {
                provisionalInventoryDao.insertAll(restoredMovements)
            }
        }
        AppResult.Success(updated)
    }

    private suspend fun getActiveOps(): List<OutboxOperationEntity> =
        outboxDao.getAll().filter {
            it.status == OutboxStatuses.PENDING_SYNC ||
                it.status == OutboxStatuses.SYNCING ||
                it.status == OutboxStatuses.NEEDS_ATTENTION
        }

    private suspend fun getEffectiveLimits(branchId: String?): QueueLimitCacheEntity? =
        queueLimitCacheDao.get(limitScopeKey(branchId)) ?: queueLimitCacheDao.get(DEFAULT_LIMIT_SCOPE_KEY)

    private fun evaluateAgainstLimits(
        activeOps: List<OutboxOperationEntity>,
        additionalAmount: BigDecimal,
        additionalCount: Int,
        limits: QueueLimitCacheEntity?,
        nowEpochMs: Long,
    ): QueuePolicyEvaluation {
        if (limits == null) {
            return QueuePolicyEvaluation(
                allowNormalEnqueue = true,
                warning = false,
                hardLimitBreached = false,
                breachedDimensions = emptyList(),
                reason = null,
                warningMessage = null,
                effectiveLimits = null,
            )
        }

        val projectedCount = activeOps.size + additionalCount
        val projectedValue = activeOps.fold(BigDecimal.ZERO) { acc, op ->
            acc + (op.amount ?: BigDecimal.ZERO)
        } + additionalAmount
        val oldestSince = activeOps.minOfOrNull { it.offlineSinceEpochMs }
        val durationMs = if (oldestSince != null && activeOps.isNotEmpty()) {
            (nowEpochMs - oldestSince).coerceAtLeast(0L)
        } else {
            0L
        }

        val warnPct = BigDecimal(limits.warningPercent ?: 80)
        val hundred = BigDecimal(100)
        val breached = mutableListOf<String>()
        var warning = false

        limits.maxPendingCount?.takeIf { it > 0 }?.let { maxCount ->
            if (projectedCount > maxCount) {
                breached += "pending_count"
            } else if (BigDecimal(projectedCount * 100) >= BigDecimal(maxCount) * warnPct) {
                warning = true
            }
        }

        limits.maxPendingValue?.takeIf { it > BigDecimal.ZERO }?.let { maxVal ->
            if (projectedValue > maxVal) {
                breached += "pending_value"
            } else {
                val pct = projectedValue.multiply(hundred).divide(maxVal, 2, RoundingMode.HALF_UP)
                if (pct >= warnPct) {
                    warning = true
                }
            }
        }

        limits.maxOfflineDurationMinutes?.takeIf { it > 0 }?.let { maxMin ->
            val maxDurationMs = maxMin.toLong() * 60_000L
            if (durationMs > maxDurationMs) {
                breached += "offline_duration"
            } else if (BigDecimal(durationMs) * hundred >= BigDecimal(maxDurationMs) * warnPct) {
                warning = true
            }
        }

        val hardBreached = breached.isNotEmpty()
        val reason = if (hardBreached) {
            "Offline queue limit reached (${breached.joinToString(", ")}). " +
                "Connect to sync or save with Owner Review."
        } else {
            null
        }
        val warningMessage = when {
            hardBreached -> reason
            warning -> "Offline queue approaching configured limit ($projectedCount pending, ₹${projectedValue.toPlainString()})."
            else -> null
        }

        return QueuePolicyEvaluation(
            allowNormalEnqueue = !hardBreached,
            warning = warning || hardBreached,
            hardLimitBreached = hardBreached,
            breachedDimensions = breached,
            reason = reason,
            warningMessage = warningMessage,
            effectiveLimits = limits,
        )
    }

    private suspend fun resolveLocalCustomerDependency(customerId: String?): CustomerDependencyResolution {
        if (customerId.isNullOrBlank() || !customerId.startsWith(LOCAL_CUSTOMER_PREFIX)) {
            return CustomerDependencyResolution(customerId?.takeIf { it.isNotBlank() }, null)
        }
        val depOpId = customerId.removePrefix(LOCAL_CUSTOMER_PREFIX)
        val depOp = outboxDao.getById(depOpId)
        val serverId = depOp?.serverEntityId
        return if (!serverId.isNullOrBlank()) {
            CustomerDependencyResolution(serverId, null)
        } else {
            CustomerDependencyResolution(customerId, depOpId)
        }
    }

    private suspend fun resolveLocalSaleDependency(saleId: String): SaleDependencyResolution {
        if (!saleId.startsWith(LOCAL_SALE_PREFIX)) {
            return SaleDependencyResolution(saleId, null)
        }
        val depOpId = saleId.removePrefix(LOCAL_SALE_PREFIX)
        val depOp = outboxDao.getById(depOpId)
        val serverId = depOp?.serverEntityId
        return if (!serverId.isNullOrBlank()) {
            SaleDependencyResolution(serverId, null)
        } else {
            SaleDependencyResolution(saleId, depOpId)
        }
    }

    private fun generateOfflineInvoiceNumber(branchCode: String, deviceId: String, nowEpochMs: Long): String {
        val cleanBranch = branchCode.filter { it.isLetterOrDigit() }.uppercase().ifEmpty { "BR" }.take(4)
        val cleanDevice = deviceId.filter { it.isLetterOrDigit() }.uppercase().ifEmpty { "DEV" }.take(4)
        val stamp = OFFLINE_INVOICE_TIME_FMT.format(Instant.ofEpochMilli(nowEpochMs).atOffset(ZoneOffset.UTC))
        val seq = offlineInvoiceSeq.getAndIncrement() % 1000
        return "OFF-$cleanBranch-$cleanDevice-$stamp-${seq.toString().padStart(3, '0')}"
    }

    private data class CustomerDependencyResolution(
        val effectiveCustomerId: String?,
        val dependencyOperationId: String?,
    )

    private data class SaleDependencyResolution(
        val effectiveSaleId: String,
        val dependencyOperationId: String?,
    )

    companion object {
        const val LOCAL_CUSTOMER_PREFIX = "local-cust-"
        const val LOCAL_SALE_PREFIX = "local-sale-"
        const val DEFAULT_LIMIT_SCOPE_KEY = "default"
        const val CONFLICT_QUEUE_LIMIT_BREACH = "offline_queue_limit_breach"
        const val CONFLICT_DUPLICATE_SALE = "offline_duplicate_sale_suspected"
        const val APPROVAL_OFFLINE_QUEUE_LIMIT_BREACH = "OfflineQueueLimitBreach"
        const val APPROVAL_OFFLINE_DUPLICATE_SALE = "OfflineDuplicateSale"

        private val OFFLINE_INVOICE_TIME_FMT = DateTimeFormatter.ofPattern("yyMMddHHmmss")

        fun limitScopeKey(branchId: String?): String =
            if (branchId.isNullOrBlank()) DEFAULT_LIMIT_SCOPE_KEY else "branch:$branchId"

        fun isElectronicPaymentMode(mode: String): Boolean =
            mode.equals("UPI", ignoreCase = true) || mode.equals("Card", ignoreCase = true)
    }
}
