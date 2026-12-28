package com.muhaasib.app.data.offline

import androidx.room.withTransaction
import com.muhaasib.app.api.generated.models.AllocateInvoiceNumberRangeBody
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
import com.muhaasib.app.core.printing.PrintableReceipt
import com.muhaasib.app.core.printing.PrintableReceiptLine
import com.muhaasib.app.core.printing.PrintableReceiptPayment
import com.muhaasib.app.data.local.BranchDao
import com.muhaasib.app.data.local.CachedInvoiceRangeEntity
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.CustomerDao
import com.muhaasib.app.data.local.InvoiceRangeDao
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
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap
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
    private val invoiceRangeDao: InvoiceRangeDao? = null,
    private val apiProvider: MuhaasibApiProvider,
    private val deviceIdentityProvider: DeviceIdentityProvider,
    private val networkMonitor: NetworkMonitor,
    private val clock: ClockProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    private val offlineInvoiceSeq = AtomicInteger(1)
    private val pendingRangeAllocKeys = ConcurrentHashMap<String, String>()

    fun currentFinancialYearSeriesKey(): String =
        InvoiceNumberFormatter.seriesKeyFor(InvoiceNumberFormatter.financialYearLabel(clock.nowEpochMs()))

    suspend fun buildReceiptCopy(op: OutboxOperationEntity): Result<PrintableReceipt> = withContext(ioDispatcher) {
        runCatching {
            val payload = MuhaasibJson.instance.decodeFromString<OfflineCheckoutPayload>(op.payloadJson)
            val syncedSale = op.serverEntityId?.takeIf { op.status == OutboxStatuses.SYNCED }?.let { saleDao.getById(it) }
                ?: saleDao.getById(payload.localSaleId)
            val targetSaleIds = buildSet {
                add(payload.localSaleId)
                op.serverEntityId?.let { add(it) }
            }
            val hasUnsyncedFollowUpPayment = outboxDao.getAll().any { other ->
                other.operationType == OutboxOperationTypes.SALE_PAYMENT &&
                    other.status != OutboxStatuses.SYNCED &&
                    other.status != OutboxStatuses.FAILED &&
                    runCatching {
                        MuhaasibJson.instance.decodeFromString<OfflineSalePaymentPayload>(other.payloadJson).saleId
                    }.getOrNull() in targetSaleIds
            }
            val branch = branchDao.getActiveBranches().firstOrNull { it.id == payload.branchId }
            val customerName = syncedSale?.customerName
                ?.takeIf { it.isNotBlank() }
                ?: payload.walkInCustomerName?.takeIf { it.isNotBlank() }
                ?: payload.customerId?.let { customerDao.getById(it)?.name }
                ?: "Walk-in Customer"
            val invoiceNumber = syncedSale?.invoiceNumber
                ?: op.serverReference
                ?: payload.localInvoiceNumber
            val isConfirmed = op.status == OutboxStatuses.SYNCED && syncedSale != null && !hasUnsyncedFollowUpPayment
            val grandTotal = if (isConfirmed) syncedSale.grandTotal else payload.estimatedGrandTotal
            val amountPaid = if (isConfirmed) syncedSale.amountPaid else payload.totalPaid
            val balanceDue = if (isConfirmed) {
                syncedSale.balance
            } else {
                (payload.estimatedGrandTotal - payload.totalPaid).max(BigDecimal.ZERO)
            }
            val hundred = BigDecimal(100)
            val zero2 = BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP)
            val receiptLines = payload.lines.map { line ->
                val rawUnitPrice = if (line.isGift) BigDecimal.ZERO else (line.unitPrice ?: line.overridePricePerUnit ?: BigDecimal.ZERO)
                val unitPrice = rawUnitPrice.setScale(2, RoundingMode.HALF_UP)
                val lineGross = if (line.isGift) zero2 else unitPrice.multiply(line.qty).setScale(2, RoundingMode.HALF_UP)
                val lineDiscount = if (line.isGift) {
                    zero2
                } else {
                    (
                        line.lineDiscountAmount
                            ?: line.discountAmount
                            ?: line.discountPercent?.takeIf { it > BigDecimal.ZERO }?.let { pct ->
                                lineGross.multiply(pct.min(hundred)).divide(hundred, 2, RoundingMode.HALF_UP)
                            }
                            ?: zero2
                        ).max(BigDecimal.ZERO).min(lineGross).setScale(2, RoundingMode.HALF_UP)
                }
                val lineTotal = lineGross.subtract(lineDiscount).max(BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
                PrintableReceiptLine(
                    name = line.productName,
                    qty = line.qty,
                    unitPrice = unitPrice,
                    lineTotal = lineTotal,
                    hsnCode = line.hsnCode,
                    isGift = line.isGift,
                    unitLabel = line.unit ?: line.unitOfMeasure,
                    discountAmount = lineDiscount,
                )
            }
            val subtotal = receiptLines.fold(BigDecimal.ZERO) { acc, l -> acc + l.lineTotal }
                .setScale(2, RoundingMode.HALF_UP)
            val effectiveInvoiceDiscount = when {
                payload.invoiceDiscount > BigDecimal.ZERO -> payload.invoiceDiscount.min(subtotal).setScale(2, RoundingMode.HALF_UP)
                payload.invoiceDiscountPercent != null && payload.invoiceDiscountPercent > BigDecimal.ZERO ->
                    subtotal.multiply(payload.invoiceDiscountPercent.min(hundred))
                        .divide(hundred, 2, RoundingMode.HALF_UP)
                else -> zero2
            }
            val hasStoredTaxBreakdown = (payload.cgstAmount ?: BigDecimal.ZERO) > BigDecimal.ZERO ||
                (payload.sgstAmount ?: BigDecimal.ZERO) > BigDecimal.ZERO ||
                (payload.igstAmount ?: BigDecimal.ZERO) > BigDecimal.ZERO
            val (cgstTotal, sgstTotal, igstTotal) = if (hasStoredTaxBreakdown) {
                Triple(
                    (payload.cgstAmount ?: zero2).setScale(2, RoundingMode.HALF_UP),
                    (payload.sgstAmount ?: zero2).setScale(2, RoundingMode.HALF_UP),
                    (payload.igstAmount ?: zero2).setScale(2, RoundingMode.HALF_UP),
                )
            } else {
                var cgstAcc = zero2
                var sgstAcc = zero2
                var remainingDiscount = effectiveInvoiceDiscount
                val lastPositiveIndex = receiptLines.indexOfLast { it.lineTotal > BigDecimal.ZERO }
                payload.lines.forEachIndexed { idx, line ->
                    val rLine = receiptLines[idx]
                    val rate = line.gstRate ?: BigDecimal.ZERO
                    if (line.isGift || rate <= BigDecimal.ZERO || rLine.lineTotal <= BigDecimal.ZERO) return@forEachIndexed
                    val allocatedInvDisc = if (subtotal > BigDecimal.ZERO && effectiveInvoiceDiscount > BigDecimal.ZERO) {
                        if (idx == lastPositiveIndex) {
                            remainingDiscount.max(BigDecimal.ZERO).min(rLine.lineTotal)
                        } else {
                            effectiveInvoiceDiscount.multiply(rLine.lineTotal)
                                .divide(subtotal, 2, RoundingMode.HALF_UP)
                                .min(remainingDiscount)
                                .min(rLine.lineTotal)
                        }
                    } else {
                        zero2
                    }
                    remainingDiscount = remainingDiscount.subtract(allocatedInvDisc).max(BigDecimal.ZERO)
                    val netLine = rLine.lineTotal.subtract(allocatedInvDisc).max(BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
                    val divisor = BigDecimal.ONE.add(rate.divide(hundred, 10, RoundingMode.HALF_UP))
                    val taxable = netLine.divide(divisor, 2, RoundingMode.HALF_UP)
                    val gst = netLine.subtract(taxable).max(BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
                    val cgst = gst.divide(BigDecimal(2), 2, RoundingMode.HALF_UP)
                    val sgst = gst.subtract(cgst).max(BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
                    cgstAcc = cgstAcc.add(cgst)
                    sgstAcc = sgstAcc.add(sgst)
                }
                Triple(
                    cgstAcc.setScale(2, RoundingMode.HALF_UP),
                    sgstAcc.setScale(2, RoundingMode.HALF_UP),
                    zero2,
                )
            }
            val isVerifiedOp = op.paymentVerificationStatus == PaymentVerificationStatuses.VERIFIED
            val receiptPayments = payload.payments.map { p ->
                PrintableReceiptPayment(
                    paymentMode = p.paymentMode,
                    amount = p.amount,
                    paymentReference = p.paymentReference,
                    pendingVerification = isElectronicPaymentMode(p.paymentMode) && !isVerifiedOp,
                )
            }
            val dateText = Instant.ofEpochMilli(op.createdAtEpochMs)
                .atZone(INDIA_ZONE)
                .format(DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm", Locale.ROOT))
            PrintableReceipt(
                shopName = branch?.name ?: "Muhaasib",
                branchName = branch?.name ?: op.branchId.orEmpty(),
                shopAddress = branch?.address,
                shopPhone = branch?.phone,
                shopGstin = payload.shopGstin,
                invoiceNumber = invoiceNumber,
                dateTimeText = dateText,
                customerName = customerName,
                lines = receiptLines,
                invoiceDiscount = effectiveInvoiceDiscount,
                cgstAmount = cgstTotal,
                sgstAmount = sgstTotal,
                igstAmount = igstTotal,
                grandTotal = grandTotal,
                amountPaid = amountPaid,
                balanceDue = balanceDue,
                payments = receiptPayments,
                isOfflinePendingSync = op.status != OutboxStatuses.SYNCED || hasUnsyncedFollowUpPayment,
                isProvisionalNumber = invoiceNumber.startsWith("PROV-"),
                footerNote = when {
                    hasUnsyncedFollowUpPayment -> "Follow-up payment queued — showing original sale totals"
                    isConfirmed && syncedSale.grandTotal.compareTo(payload.estimatedGrandTotal) != 0 ->
                        "Totals updated to confirmed server price"
                    else -> null
                },
            )
        }
    }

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
        invoiceDiscountPercent: BigDecimal? = null,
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
        payments.forEach { p ->
            validatePaymentMetadata(p.paymentReference, p.maskedPayerDetails)?.let {
                return@withContext OfflineEnqueueOutcome.Error(it)
            }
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
            ?: branchId.take(4).uppercase(Locale.ROOT)
        val deviceId = activeDeviceId(session.deviceId)
        val fyLabel = InvoiceNumberFormatter.financialYearLabel(now)
        val seriesKey = InvoiceNumberFormatter.seriesKeyFor(fyLabel)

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
        val customerNameForDisplay = when {
            !walkInCustomerName.isNullOrBlank() -> walkInCustomerName.trim()
            !resolvedCustomerResolution.effectiveCustomerId.isNullOrBlank() ->
                customerDao.getById(resolvedCustomerResolution.effectiveCustomerId)?.name ?: "Customer"
            else -> "Walk-in"
        }

        val offlineSince = activeOps.minOfOrNull { it.offlineSinceEpochMs } ?: now
        val (localInvoiceNumber, isProvisional) = db.withTransaction {
            val activeRange = invoiceRangeDao?.getNextActiveRange(branchId, deviceId, seriesKey)
            val allocatedNumber: String
            val provisional: Boolean
            if (activeRange != null) {
                val seq = activeRange.nextSeq
                allocatedNumber = InvoiceNumberFormatter.formatFyConsecutive(
                    activeRange.branchCode,
                    activeRange.financialYearLabel,
                    seq,
                )
                val nextAfter = seq + 1
                invoiceRangeDao.upsert(
                    activeRange.copy(
                        nextSeq = nextAfter,
                        status = if (nextAfter > activeRange.rangeEnd) "Exhausted" else "Active",
                    ),
                )
                provisional = false
            } else {
                allocatedNumber = generateProvisionalInvoiceNumber(branchCode, deviceId, now)
                provisional = true
            }

            val payload = OfflineCheckoutPayload(
                localSaleId = localSaleId,
                localInvoiceNumber = allocatedNumber,
                branchId = branchId,
                lines = lines,
                customerId = resolvedCustomerResolution.effectiveCustomerId,
                walkInCustomerName = walkInCustomerName?.takeIf { it.isNotBlank() },
                invoiceDiscount = invoiceDiscount,
                invoiceDiscountPercent = invoiceDiscountPercent,
                invoiceType = "TaxInvoice",
                payments = payments,
                description = description?.takeIf { it.isNotBlank() },
                estimatedGrandTotal = estimatedGrandTotal,
                totalPaid = totalPaid,
                dueDate = dueDate?.trim()?.takeIf { it.isNotEmpty() },
                reservedInvoiceNumber = if (provisional) null else allocatedNumber,
                isProvisionalNumber = provisional,
            )

            val outboxEntity = OutboxOperationEntity(
                operationId = operationId,
                operationType = OutboxOperationTypes.SALE_CHECKOUT,
                status = OutboxStatuses.PENDING_SYNC,
                branchId = branchId,
                customerId = resolvedCustomerResolution.effectiveCustomerId,
                userId = session.userId,
                deviceId = deviceId,
                title = "Sale $allocatedNumber",
                summary = "$customerNameForDisplay • ${lines.fold(BigDecimal.ZERO) { acc, l -> acc + l.qty }.stripTrailingZeros().toPlainString()} items",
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
                serverReference = allocatedNumber,
                syncedAtEpochMs = null,
                offlineSinceEpochMs = offlineSince,
            )

            val saleCacheEntity = SaleCacheEntity(
                id = localSaleId,
                branchId = branchId,
                invoiceNumber = allocatedNumber,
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

            outboxDao.upsert(outboxEntity)
            saleDao.upsert(saleCacheEntity)
            if (provisionalMovements.isNotEmpty()) {
                provisionalInventoryDao.insertAll(provisionalMovements)
            }
            allocatedNumber to provisional
        }

        val combinedWarning = when {
            isProvisional && evaluation.warningMessage != null ->
                "${evaluation.warningMessage} Invoice range not yet pre-allocated; provisional number used."
            isProvisional ->
                "Offline invoice number range not yet pre-allocated. Connect once to reserve permanent Rule 46(b) numbers."
            else -> evaluation.warningMessage
        }

        OfflineEnqueueOutcome.Enqueued(
            operationId = operationId,
            localEntityId = localSaleId,
            localReference = localInvoiceNumber,
            triggeredImmediateSync = networkMonitor.isOnline.value,
            warningMessage = combinedWarning,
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
        val deviceId = activeDeviceId(session.deviceId)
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
        maskedPayerDetails: String? = null,
        saveWithOwnerReview: Boolean = false,
    ): OfflineEnqueueOutcome = withContext(ioDispatcher) {
        if (amount <= BigDecimal.ZERO) {
            return@withContext OfflineEnqueueOutcome.Error(
                ApiError(code = "invalid_payment_amount", message = "Enter a valid positive payment amount."),
            )
        }
        validatePaymentMetadata(paymentReferenceDetail, maskedPayerDetails)?.let {
            return@withContext OfflineEnqueueOutcome.Error(it)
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
        val deviceId = activeDeviceId(session.deviceId)
        val saleResolution = resolveLocalSaleDependency(saleId)
        val cachedSale = saleDao.getById(saleResolution.effectiveSaleId) ?: saleDao.getById(saleId)
        val localRef = "PAY-${operationId.take(8).uppercase(Locale.ROOT)}"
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
            maskedPayerDetails = maskedPayerDetails?.trim()?.takeIf { it.isNotEmpty() },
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
        if (op.status != OutboxStatuses.NEEDS_ATTENTION && op.status != OutboxStatuses.FAILED) {
            return@withContext AppResult.Failure(
                ApiError(
                    code = "invalid_operation_state",
                    message = "Only operations needing attention or failed can be retried (current status: ${op.status}).",
                ),
            )
        }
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

    fun observeInvoiceRanges(): Flow<List<CachedInvoiceRangeEntity>> =
        invoiceRangeDao?.observeAll() ?: kotlinx.coroutines.flow.flowOf(emptyList())

    suspend fun refreshInvoiceRangeIfLow(
        branchId: String?,
        forceNew: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<CachedInvoiceRangeEntity> = withContext(ioDispatcher) {
        val dao = invoiceRangeDao
            ?: return@withContext AppResult.Failure(
                ApiError(code = "invoice_range_dao_unavailable", message = "Local invoice range storage is unavailable."),
            )
        val cleanBranch = branchId?.trim()?.takeIf { it.isNotEmpty() }
            ?: return@withContext AppResult.Failure(
                ApiError(code = "branch_context_required", message = "Select an active shop before reserving an invoice range."),
            )
        val deviceId = activeDeviceId(apiProvider.sessionVault.getSession()?.deviceId)
        val now = clock.nowEpochMs()
        val fyLabel = InvoiceNumberFormatter.financialYearLabel(now)
        val seriesKey = InvoiceNumberFormatter.seriesKeyFor(fyLabel)
        val existingRanges = dao.getForBranchAndDevice(cleanBranch, deviceId)
        val remaining = existingRanges
            .filter { it.seriesKey == seriesKey && it.status == "Active" && it.nextSeq <= it.rangeEnd }
            .sumOf { (it.rangeEnd - it.nextSeq + 1).coerceAtLeast(0) }
        if (!forceNew && remaining >= MIN_RANGE_HEADROOM) {
            val active = existingRanges.first { it.seriesKey == seriesKey && it.status == "Active" && it.nextSeq <= it.rangeEnd }
            return@withContext AppResult.Success(active)
        }
        suspend fun allocateAndMerge(requestForceNew: Boolean, idempKey: String): AppResult<CachedInvoiceRangeEntity> {
            val res = safeApiCall {
                apiProvider.offlineSyncApi(expectedGeneration).offlineSyncAllocateInvoiceRange(
                    allocateInvoiceNumberRangeBody = AllocateInvoiceNumberRangeBody(
                        branchId = cleanBranch,
                        financialYearLabel = fyLabel,
                        forceNewBlock = requestForceNew,
                    ),
                    idempotencyKey = idempKey,
                )
            }
            return when (res) {
                is AppResult.Failure -> res
                is AppResult.Success -> {
                    val dto = res.value
                    val id = dto.id ?: UUID.randomUUID().toString()
                    val mergedEntity = db.withTransaction {
                        val existingLocal = dao.getById(id)
                        val serverNext = dto.nextSeq ?: dto.rangeStart ?: 1
                        // Never move local consumed cursor backwards when refreshing an active range.
                        val mergedNext = maxOf(existingLocal?.nextSeq ?: serverNext, serverNext)
                        val end = dto.rangeEnd ?: mergedNext
                        val entity = CachedInvoiceRangeEntity(
                            id = id,
                            branchId = dto.branchId ?: cleanBranch,
                            deviceId = dto.deviceId ?: deviceId,
                            seriesKey = dto.seriesKey ?: seriesKey,
                            branchCode = dto.branchCode.orEmpty(),
                            financialYearLabel = dto.financialYearLabel ?: fyLabel,
                            rangeStart = dto.rangeStart ?: 1,
                            rangeEnd = end,
                            nextSeq = mergedNext,
                            status = if (mergedNext > end) "Exhausted" else (dto.status ?: "Active"),
                            allocatedAtEpochMs = dto.allocatedAt?.toInstant()?.toEpochMilli() ?: now,
                            syncedAtEpochMs = now,
                        )
                        dao.upsert(entity)
                        entity
                    }
                    AppResult.Success(mergedEntity)
                }
            }
        }

        val attemptScopeKey = "$cleanBranch:$deviceId:$seriesKey"
        val allocIdempotencyKey = if (forceNew) {
            UUID.randomUUID().toString()
        } else {
            pendingRangeAllocKeys.getOrPut(attemptScopeKey) { UUID.randomUUID().toString() }
        }
        val firstRes = allocateAndMerge(forceNew, allocIdempotencyKey)
        if (firstRes is AppResult.Failure) return@withContext firstRes
        if (!forceNew) {
            pendingRangeAllocKeys.remove(attemptScopeKey)
        }
        val firstEntity = (firstRes as AppResult.Success).value
        val firstRemaining = (firstEntity.rangeEnd - firstEntity.nextSeq + 1).coerceAtLeast(0)
        if (!forceNew && firstRemaining < MIN_RANGE_HEADROOM) {
            val replenishKey = UUID.randomUUID().toString()
            return@withContext allocateAndMerge(true, replenishKey)
        }
        firstRes
    }

    suspend fun getRemainingRangeCount(branchId: String): Int = withContext(ioDispatcher) {
        val dao = invoiceRangeDao ?: return@withContext 0
        val deviceId = activeDeviceId(apiProvider.sessionVault.getSession()?.deviceId)
        val seriesKey = InvoiceNumberFormatter.seriesKeyFor(InvoiceNumberFormatter.financialYearLabel(clock.nowEpochMs()))
        val ranges = dao.getForBranchAndDevice(branchId, deviceId)
        ranges.filter { it.seriesKey == seriesKey && it.status == "Active" && it.nextSeq <= it.rangeEnd }
            .sumOf { (it.rangeEnd - it.nextSeq + 1).coerceAtLeast(0) }
    }

    suspend fun enqueuePurchaseCreate(
        payload: OfflinePurchaseCreatePayload,
        title: String,
        summary: String,
        saveWithOwnerReview: Boolean = false,
    ): OfflineEnqueueOutcome {
        val baseValue = payload.purchaseRate.multiply(payload.qty.max(BigDecimal.ZERO))
        val totalValue = baseValue
            .add(payload.freight ?: BigDecimal.ZERO)
            .add(payload.nonCreditableTax ?: BigDecimal.ZERO)
            .add(payload.otherAdjustments ?: BigDecimal.ZERO)
            .subtract(payload.purchaseDiscount ?: BigDecimal.ZERO)
            .max(BigDecimal.ZERO)
        val electronic = (payload.amountPaid ?: BigDecimal.ZERO) > BigDecimal.ZERO &&
            !payload.paymentMode.isNullOrBlank() &&
            isElectronicPaymentMode(payload.paymentMode)
        return enqueueGenericOperation(
            operationType = OutboxOperationTypes.PURCHASE_CREATE,
            branchId = payload.branchId,
            customerId = null,
            title = title,
            summary = summary,
            amount = totalValue,
            paymentMode = payload.paymentMode,
            isPendingVerification = electronic,
            payloadJson = MuhaasibJson.instance.encodeToString(payload),
            saveWithOwnerReview = saveWithOwnerReview,
        )
    }

    suspend fun enqueueExpenseCreate(
        payload: OfflineExpenseCreatePayload,
        saveWithOwnerReview: Boolean = false,
    ): OfflineEnqueueOutcome {
        val businessDate = payload.expenseDate?.trim()?.takeIf { it.isNotEmpty() }
            ?: Instant.ofEpochMilli(clock.nowEpochMs())
                .atZone(java.time.ZoneId.of("Asia/Kolkata"))
                .toLocalDate()
                .toString()
        val effectivePayload = payload.copy(expenseDate = businessDate)
        val electronic = !effectivePayload.paymentMode.isNullOrBlank() && isElectronicPaymentMode(effectivePayload.paymentMode)
        return enqueueGenericOperation(
            operationType = OutboxOperationTypes.EXPENSE_CREATE,
            branchId = effectivePayload.branchId,
            customerId = null,
            title = "Expense: ${effectivePayload.description}",
            summary = "${effectivePayload.category} • ₹${effectivePayload.amount.toPlainString()}",
            amount = effectivePayload.amount,
            paymentMode = effectivePayload.paymentMode,
            isPendingVerification = electronic,
            payloadJson = MuhaasibJson.instance.encodeToString(effectivePayload),
            saveWithOwnerReview = saveWithOwnerReview,
        )
    }

    suspend fun enqueueWasooliCollection(
        payload: OfflineWasooliCollectionPayload,
        customerName: String,
        saveWithOwnerReview: Boolean = false,
    ): OfflineEnqueueOutcome {
        val res = resolveLocalCustomerDependency(payload.customerId)
        val effectivePayload = payload.copy(customerId = res.effectiveCustomerId ?: payload.customerId)
        return enqueueGenericOperation(
            operationType = OutboxOperationTypes.WASOOLI_COLLECTION,
            branchId = payload.branchId,
            customerId = res.effectiveCustomerId,
            title = "Wasooli: $customerName",
            summary = "${payload.paymentMode} • ₹${payload.amount.toPlainString()}",
            amount = payload.amount,
            paymentMode = payload.paymentMode,
            isPendingVerification = isElectronicPaymentMode(payload.paymentMode),
            payloadJson = MuhaasibJson.instance.encodeToString(effectivePayload),
            dependencyOperationId = res.dependencyOperationId,
            saveWithOwnerReview = saveWithOwnerReview,
        )
    }

    suspend fun enqueueSaleReturn(
        payload: OfflineSaleReturnPayload,
        invoiceReference: String,
        saveWithOwnerReview: Boolean = false,
    ): OfflineEnqueueOutcome {
        val saleRes = resolveLocalSaleDependency(payload.saleId)
        val effectivePayload = payload.copy(saleId = saleRes.effectiveSaleId)
        return enqueueGenericOperation(
            operationType = OutboxOperationTypes.SALE_RETURN,
            branchId = payload.branchId,
            customerId = null,
            title = "Return $invoiceReference",
            summary = "${payload.reason} • ₹${payload.refundAmount.toPlainString()}",
            amount = payload.refundAmount,
            paymentMode = null,
            isPendingVerification = false,
            payloadJson = MuhaasibJson.instance.encodeToString(effectivePayload),
            dependencyOperationId = saleRes.dependencyOperationId,
            saveWithOwnerReview = saveWithOwnerReview,
        )
    }

    suspend fun enqueueSaleExchange(
        payload: OfflineSaleExchangePayload,
        invoiceReference: String,
        saveWithOwnerReview: Boolean = false,
    ): OfflineEnqueueOutcome {
        payload.settlementPayments.forEach { p ->
            validatePaymentMetadata(p.paymentReference, p.maskedPayerDetails)?.let {
                return OfflineEnqueueOutcome.Error(it)
            }
        }
        val saleRes = resolveLocalSaleDependency(payload.saleId)
        val effectivePayload = payload.copy(saleId = saleRes.effectiveSaleId)
        val electronic = payload.settlementPayments.any {
            it.amount > BigDecimal.ZERO && isElectronicPaymentMode(it.paymentMode)
        }
        val settlementTotal = payload.settlementPayments.fold(BigDecimal.ZERO) { acc, p -> acc + p.amount }
        return enqueueGenericOperation(
            operationType = OutboxOperationTypes.SALE_EXCHANGE,
            branchId = payload.branchId,
            customerId = null,
            title = "Exchange $invoiceReference",
            summary = payload.reason,
            amount = settlementTotal.takeIf { it > BigDecimal.ZERO } ?: payload.returnAmount,
            paymentMode = payload.settlementPayments.firstOrNull()?.paymentMode ?: payload.refundSettlementPaymentMode,
            isPendingVerification = electronic,
            payloadJson = MuhaasibJson.instance.encodeToString(effectivePayload),
            dependencyOperationId = saleRes.dependencyOperationId,
            saveWithOwnerReview = saveWithOwnerReview,
        )
    }

    suspend fun enqueueSupplierPayment(
        payload: OfflineSupplierPaymentPayload,
        supplierName: String,
        saveWithOwnerReview: Boolean = false,
    ): OfflineEnqueueOutcome {
        val electronic = !payload.paymentMode.isNullOrBlank() && isElectronicPaymentMode(payload.paymentMode)
        return enqueueGenericOperation(
            operationType = OutboxOperationTypes.SUPPLIER_PAYMENT,
            branchId = payload.branchId,
            customerId = null,
            title = "Supplier Payment: $supplierName",
            summary = "${payload.paymentMode ?: "Payment"} • ₹${payload.amount.toPlainString()}",
            amount = payload.amount,
            paymentMode = payload.paymentMode,
            isPendingVerification = electronic,
            payloadJson = MuhaasibJson.instance.encodeToString(payload),
            saveWithOwnerReview = saveWithOwnerReview,
        )
    }

    suspend fun enqueueTransferDispatch(
        payload: OfflineTransferDispatchPayload,
        transferReference: String,
        saveWithOwnerReview: Boolean = false,
    ): OfflineEnqueueOutcome = enqueueGenericOperation(
        operationType = OutboxOperationTypes.TRANSFER_DISPATCH,
        branchId = payload.branchId,
        customerId = null,
        title = "Transfer Dispatch: $transferReference",
        summary = "Queued offline dispatch",
        amount = null,
        paymentMode = null,
        isPendingVerification = false,
        payloadJson = MuhaasibJson.instance.encodeToString(payload),
        saveWithOwnerReview = saveWithOwnerReview,
    )

    suspend fun enqueueTransferReceipt(
        payload: OfflineTransferReceiptPayload,
        transferReference: String,
        saveWithOwnerReview: Boolean = false,
    ): OfflineEnqueueOutcome = enqueueGenericOperation(
        operationType = OutboxOperationTypes.TRANSFER_RECEIPT,
        branchId = payload.branchId,
        customerId = null,
        title = "Transfer Receipt: $transferReference",
        summary = "Received: ${payload.receivedQty ?: "all"}, Damaged: ${payload.damagedQty}, Short: ${payload.shortQty}",
        amount = null,
        paymentMode = null,
        isPendingVerification = false,
        payloadJson = MuhaasibJson.instance.encodeToString(payload),
        saveWithOwnerReview = saveWithOwnerReview,
    )

    private suspend fun enqueueGenericOperation(
        operationType: String,
        branchId: String,
        customerId: String?,
        title: String,
        summary: String,
        amount: BigDecimal?,
        paymentMode: String?,
        isPendingVerification: Boolean,
        payloadJson: String,
        dependencyOperationId: String? = null,
        saveWithOwnerReview: Boolean = false,
    ): OfflineEnqueueOutcome = withContext(ioDispatcher) {
        val session = apiProvider.sessionVault.getSession()
            ?: return@withContext OfflineEnqueueOutcome.Error(
                ApiError(code = "unauthenticated", message = "Sign in before queuing offline operations."),
            )
        val now = clock.nowEpochMs()
        val activeOps = getActiveOps()
        val limits = getEffectiveLimits(branchId)
        val additionalAmount = amount?.max(BigDecimal.ZERO) ?: BigDecimal.ZERO
        val evaluation = evaluateAgainstLimits(
            activeOps = activeOps,
            additionalAmount = additionalAmount,
            additionalCount = 1,
            limits = limits,
            nowEpochMs = now,
        )
        if (evaluation.hardLimitBreached && !saveWithOwnerReview) {
            return@withContext OfflineEnqueueOutcome.HardLimitBlocked(
                reason = evaluation.reason ?: "Offline queue hard limit reached.",
                breachedDimensions = evaluation.breachedDimensions,
                pendingValue = activeOps.fold(BigDecimal.ZERO) { acc, o -> acc + (o.amount ?: BigDecimal.ZERO) } + additionalAmount,
                pendingCount = activeOps.size + 1,
            )
        }

        val operationId = UUID.randomUUID().toString()
        val localRef = "OFF-${operationType.take(4).uppercase(Locale.ROOT)}-${operationId.take(6).uppercase(Locale.ROOT)}"
        val outboxEntity = OutboxOperationEntity(
            operationId = operationId,
            operationType = operationType,
            status = OutboxStatuses.PENDING_SYNC,
            branchId = branchId,
            customerId = customerId,
            userId = session.userId,
            deviceId = activeDeviceId(session.deviceId),
            title = title,
            summary = summary,
            amount = amount,
            paymentMode = paymentMode,
            paymentVerificationStatus = if (isPendingVerification) {
                PaymentVerificationStatuses.PENDING_VERIFICATION
            } else {
                PaymentVerificationStatuses.NOT_REQUIRED
            },
            payloadJson = payloadJson,
            dependencyOperationId = dependencyOperationId,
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
            serverReference = localRef,
            syncedAtEpochMs = null,
            offlineSinceEpochMs = activeOps.minOfOrNull { it.offlineSinceEpochMs } ?: now,
        )
        outboxDao.upsert(outboxEntity)
        OfflineEnqueueOutcome.Enqueued(
            operationId = operationId,
            localEntityId = localRef,
            localReference = localRef,
            triggeredImmediateSync = networkMonitor.isOnline.value,
            warningMessage = evaluation.warningMessage,
        )
    }

    private fun activeDeviceId(sessionDeviceId: String?): String =
        sessionDeviceId?.takeIf { it.isNotBlank() } ?: deviceIdentityProvider.deviceId()

    private fun generateProvisionalInvoiceNumber(branchCode: String, deviceId: String, nowEpochMs: Long): String {
        val cleanBranch = branchCode.filter { it.isLetterOrDigit() }.uppercase(Locale.ROOT).ifEmpty { "BR" }.take(4)
        val cleanDevice = deviceId.filter { it.isLetterOrDigit() }.uppercase(Locale.ROOT).ifEmpty { "DEV" }.take(4)
        val stamp = OFFLINE_INVOICE_TIME_FMT.format(Instant.ofEpochMilli(nowEpochMs).atZone(INDIA_ZONE))
        val seq = offlineInvoiceSeq.getAndIncrement() % 1000
        return "PROV-$cleanBranch-$cleanDevice-$stamp-${seq.toString().padStart(3, '0')}"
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
        const val MIN_RANGE_HEADROOM = 20
        const val APPROVAL_OFFLINE_QUEUE_LIMIT_BREACH = "OfflineQueueLimitBreach"
        const val APPROVAL_OFFLINE_DUPLICATE_SALE = "OfflineDuplicateSale"

        private val INDIA_ZONE: ZoneId = ZoneId.of("Asia/Kolkata")
        private val OFFLINE_INVOICE_TIME_FMT = DateTimeFormatter.ofPattern("yyMMddHHmmss", Locale.ROOT)

        fun limitScopeKey(branchId: String?): String =
            if (branchId.isNullOrBlank()) DEFAULT_LIMIT_SCOPE_KEY else "branch:$branchId"

        const val MAX_PAYMENT_METADATA_LENGTH = 128
        private val UNMASKED_PAN_REGEX = Regex("""(?<!\d)\d(?:[\s\-]*\d){11,18}(?!\d)""")

        fun validatePaymentMetadata(reference: String?, maskedDetails: String?): ApiError? {
            val cleanRef = reference?.trim().orEmpty()
            if (cleanRef.length > MAX_PAYMENT_METADATA_LENGTH) {
                return ApiError(
                    code = "invalid_payment_reference",
                    message = "Payment reference must not exceed $MAX_PAYMENT_METADATA_LENGTH characters.",
                )
            }
            val cleanMasked = maskedDetails?.trim().orEmpty()
            if (cleanMasked.length > MAX_PAYMENT_METADATA_LENGTH) {
                return ApiError(
                    code = "invalid_masked_payer_details",
                    message = "Masked payer details must not exceed $MAX_PAYMENT_METADATA_LENGTH characters.",
                )
            }
            if (cleanMasked.isNotEmpty() && UNMASKED_PAN_REGEX.containsMatchIn(cleanMasked)) {
                return ApiError(
                    code = "unmasked_card_pan_rejected",
                    message = "Unmasked card numbers are not permitted. Store only masked payer details or last 4 digits.",
                )
            }
            return null
        }

        fun isElectronicPaymentMode(mode: String): Boolean =
            mode.equals("UPI", ignoreCase = true) ||
                mode.equals("Card", ignoreCase = true) ||
                mode.equals("DebitCard", ignoreCase = true) ||
                mode.equals("CreditCard", ignoreCase = true) ||
                mode.equals("BankTransfer", ignoreCase = true) ||
                mode.equals("Cheque", ignoreCase = true)
    }
}
