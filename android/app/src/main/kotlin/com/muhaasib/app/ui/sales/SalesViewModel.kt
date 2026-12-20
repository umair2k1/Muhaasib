package com.muhaasib.app.ui.sales

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.SaleDetailDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.SaleCacheEntity
import com.muhaasib.app.data.offline.OfflineEnqueueOutcome
import com.muhaasib.app.data.offline.OfflineSyncScheduler
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.repository.AttemptAcquisition
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.PendingPaymentCoordinator
import com.muhaasib.app.data.repository.PosAndSalesRepository
import com.muhaasib.app.data.repository.ReconciliationOutcome
import com.muhaasib.app.data.repository.ReconciliationStartResult
import com.muhaasib.app.ui.components.PendingPaymentDraft
import com.muhaasib.app.ui.components.parsePositivePaymentAmount
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference
import javax.inject.Inject

data class SalesUiState(
    val activeBranch: BranchEntity? = null,
    val isOnline: Boolean = true,
    val isSyncing: Boolean = false,
    val isLoadingDetail: Boolean = false,
    val isSubmittingPayment: Boolean = false,
    val pendingPayments: Map<String, PendingPaymentDraft> = emptyMap(),
    val dueOnly: Boolean = false,
    val searchQuery: String = "",
    val sales: List<SaleCacheEntity> = emptyList(),
    val lastSyncedMs: Long? = null,
    val selectedSale: SaleDetailDto? = null,
    val isDetailBalanceStale: Boolean = false,
    val detailError: ApiError? = null,
    val listRefreshError: ApiError? = null,
    val paymentDialogError: ApiError? = null,
    val lastPaymentSuccessSeq: Long = 0L,
    val lastPaymentSuccessSaleId: String? = null,
    val error: ApiError? = null,
)

@OptIn(ExperimentalCoroutinesApi::class)
@HiltViewModel
class SalesViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val posAndSalesRepository: PosAndSalesRepository,
    private val paymentCoordinator: PendingPaymentCoordinator,
    private val networkMonitor: NetworkMonitor,
    private val outboxRepository: OutboxRepository,
    private val offlineSyncScheduler: OfflineSyncScheduler,
) : ViewModel() {

    private val searchQuery = MutableStateFlow("")
    private val dueOnly = MutableStateFlow(false)
    private val localState = MutableStateFlow(LocalSalesUiState())
    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()
    private var detailRequestGeneration: Long = 0L
    private var listSyncSequence: Long = 0L
    private val activeListSyncCount = AtomicInteger(0)

    private data class LocalSalesUiState(
        val isSyncing: Boolean = false,
        val isLoadingDetail: Boolean = false,
        val isSubmittingPayment: Boolean = false,
        val selectedSale: SaleDetailDto? = null,
        val isDetailBalanceStale: Boolean = false,
        val detailError: ApiError? = null,
        val listRefreshError: ApiError? = null,
        val paymentDialogError: ApiError? = null,
        val lastPaymentSuccessSeq: Long = 0L,
        val lastPaymentSuccessSaleId: String? = null,
        val error: ApiError? = null,
    )

    private val activeBranchFlow = combine(
        authRepository.session,
        authRepository.observeBranches(),
    ) { session, branches ->
        AuthRepository.resolveDisplayedActiveBranch(session, branches)
    }

    private val salesFlow = combine(activeBranchFlow, dueOnly, searchQuery) { branch, due, q ->
        Triple(branch, due, q)
    }.flatMapLatest { (branch, due, q) ->
        if (branch == null) flowOf(emptyList())
        else posAndSalesRepository.observeSales(branch.id, due, q)
    }

    private val syncMetaFlow = activeBranchFlow.flatMapLatest { branch ->
        if (branch == null) flowOf(null)
        else posAndSalesRepository.observeSalesSync(branch.id)
    }

    val uiState: StateFlow<SalesUiState> = combine(
        activeBranchFlow,
        networkMonitor.isOnline,
        dueOnly,
        searchQuery,
        salesFlow,
        syncMetaFlow,
        paymentCoordinator.observePendingDrafts(),
        localState,
    ) { values ->
        @Suppress("UNCHECKED_CAST")
        val branch = values[0] as BranchEntity?
        val isOnline = values[1] as Boolean
        val due = values[2] as Boolean
        val query = values[3] as String
        @Suppress("UNCHECKED_CAST")
        val sales = values[4] as List<SaleCacheEntity>
        val syncMeta = values[5] as com.muhaasib.app.data.local.SyncMetadataEntity?
        @Suppress("UNCHECKED_CAST")
        val pendingPayments = values[6] as Map<String, PendingPaymentDraft>
        val local = values[7] as LocalSalesUiState

        SalesUiState(
            activeBranch = branch,
            isOnline = isOnline,
            isSyncing = local.isSyncing,
            isLoadingDetail = local.isLoadingDetail,
            isSubmittingPayment = local.isSubmittingPayment,
            pendingPayments = pendingPayments,
            dueOnly = due,
            searchQuery = query,
            sales = sales,
            lastSyncedMs = syncMeta?.lastSyncedAtEpochMs,
            selectedSale = local.selectedSale,
            isDetailBalanceStale = local.isDetailBalanceStale,
            detailError = local.detailError,
            listRefreshError = local.listRefreshError,
            paymentDialogError = local.paymentDialogError,
            lastPaymentSuccessSeq = local.lastPaymentSuccessSeq,
            lastPaymentSuccessSaleId = local.lastPaymentSuccessSaleId,
            error = local.error,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), SalesUiState())

    init {
        viewModelScope.launch {
            activeBranchFlow.collect { branch ->
                if (branch != null) {
                    syncSales(branch.id)
                }
            }
        }
    }

    fun onSearchQueryChanged(query: String) {
        searchQuery.value = query
    }

    fun onDueOnlyChanged(value: Boolean) {
        dueOnly.value = value
    }

    fun syncSales() {
        val branchId = uiState.value.activeBranch?.id ?: return
        viewModelScope.launch { syncSales(branchId) }
    }

    private suspend fun syncSales(branchId: String) {
        val seq = ++listSyncSequence
        localState.update { it.copy(isSyncing = true, error = null, listRefreshError = null) }
        syncSalesSafely(branchId, seq = seq, updateListWarningOnFailure = false, reportErrorOnFailure = true)
    }

    private suspend fun syncSalesSafely(
        branchId: String,
        seq: Long = ++listSyncSequence,
        updateListWarningOnFailure: Boolean = true,
        reportErrorOnFailure: Boolean = false,
    ): AppResult<Int> {
        activeListSyncCount.incrementAndGet()
        localState.update { it.copy(isSyncing = true) }
        try {
            val result = try {
                posAndSalesRepository.syncSalesForBranch(branchId)
            } catch (c: CancellationException) {
                throw c
            } catch (e: Exception) {
                AppResult.Failure(
                    ApiError(
                        code = "cache_write_failed",
                        message = e.message ?: "Saved payment, but sales cache refresh failed.",
                    ),
                )
            }
            if (seq == listSyncSequence) {
                when (result) {
                    is AppResult.Success -> localState.update { it.copy(listRefreshError = null) }
                    is AppResult.Failure -> {
                        if (updateListWarningOnFailure) {
                            localState.update { it.copy(listRefreshError = result.error) }
                        }
                        if (reportErrorOnFailure) {
                            localState.update { it.copy(error = result.error) }
                        }
                    }
                }
            }
            return result
        } finally {
            val remaining = activeListSyncCount.decrementAndGet().coerceAtLeast(0)
            localState.update { it.copy(isSyncing = remaining > 0) }
        }
    }

    fun openSaleDetail(saleId: String) {
        if (localState.value.isSubmittingPayment && localState.value.selectedSale?.id == saleId) return
        val requestGen = ++detailRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingDetail = true, detailError = null, error = null) }
            paymentCoordinator.refreshExpiryOffMain()
            loadSaleDetailIntoState(saleId, requestGen)
        }
    }

    private suspend fun loadSaleDetailIntoState(saleId: String, requestGen: Long) {
        when (val res = posAndSalesRepository.getSaleDetail(saleId)) {
            is AppResult.Success -> {
                if (requestGen == detailRequestGeneration) {
                    localState.update {
                        it.copy(
                            isLoadingDetail = false,
                            selectedSale = res.value,
                            isDetailBalanceStale = false,
                            detailError = null,
                        )
                    }
                }
            }
            is AppResult.Failure -> {
                if (requestGen == detailRequestGeneration) {
                    val currentOpen = localState.value.selectedSale
                    if (currentOpen?.id == saleId) {
                        localState.update { it.copy(isLoadingDetail = false, detailError = res.error) }
                    } else {
                        localState.update { it.copy(isLoadingDetail = false, error = res.error) }
                    }
                }
            }
        }
    }

    fun recordPayment(
        saleId: String,
        amountText: String,
        paymentMode: String,
        saveWithOwnerReview: Boolean = false,
    ) {
        if (localState.value.isSubmittingPayment) return
        val amount = parsePositivePaymentAmount(amountText)
        if (amount == null) {
            localState.update {
                it.copy(
                    paymentDialogError = ApiError(
                        code = "validation_error",
                        message = "Enter a valid positive payment amount.",
                    ),
                )
            }
            return
        }
        if (!networkMonitor.isOnline.value) {
            val branchId = uiState.value.activeBranch?.id ?: authRepository.session.value?.activeBranchId
            if (branchId.isNullOrBlank()) {
                localState.update {
                    it.copy(paymentDialogError = ApiError(code = "branch_context_required", message = "Select an active branch before recording a payment."))
                }
                return
            }
            viewModelScope.launch {
                localState.update { it.copy(isSubmittingPayment = true, paymentDialogError = null) }
                when (
                    val res = outboxRepository.enqueueSalePayment(
                        saleId = saleId,
                        branchId = branchId,
                        amount = amount,
                        paymentMode = paymentMode,
                        saveWithOwnerReview = saveWithOwnerReview,
                    )
                ) {
                    is OfflineEnqueueOutcome.Enqueued -> {
                        offlineSyncScheduler.scheduleImmediateSync()
                        val verificationHint = if (OutboxRepository.isElectronicPaymentMode(paymentMode)) {
                            " (PENDING_VERIFICATION until reconciled)"
                        } else {
                            ""
                        }
                        _messages.trySend("Payment queued offline$verificationHint.")
                        localState.update {
                            it.copy(
                                isSubmittingPayment = false,
                                lastPaymentSuccessSeq = it.lastPaymentSuccessSeq + 1L,
                                lastPaymentSuccessSaleId = saleId,
                            )
                        }
                    }
                    is OfflineEnqueueOutcome.HardLimitBlocked -> {
                        localState.update {
                            it.copy(
                                isSubmittingPayment = false,
                                paymentDialogError = ApiError(code = "offline_queue_limit_breach", message = res.reason),
                            )
                        }
                    }
                    is OfflineEnqueueOutcome.Error -> {
                        localState.update { it.copy(isSubmittingPayment = false, paymentDialogError = res.error) }
                    }
                }
            }
            return
        }
        val launchGeneration = authRepository.sessionGeneration.value
        val submitDetailGen = detailRequestGeneration
        val wasOpenForSameSale = localState.value.selectedSale?.id == saleId
        val invoiceLabel = localState.value.selectedSale
            ?.takeIf { it.id == saleId }
            ?.invoiceNumber
            ?.takeIf { it.isNotBlank() }
            ?: uiState.value.sales.firstOrNull { it.id == saleId }?.invoiceNumber?.takeIf { it.isNotBlank() }
            ?: saleId
        launchGuardedPaymentOperation(clearListError = true) { scope, registerRelease, markSettled ->
            scope.ensureActive()
            val attempt = withContext(NonCancellable) {
                when (val acq = paymentCoordinator.acquireAttemptOffMain(launchGeneration, saleId, amount, paymentMode)) {
                    is AttemptAcquisition.Acquired -> {
                        val a = acq.attempt
                        registerRelease {
                            paymentCoordinator.releaseAbandonedInFlightAsync(
                                expectedGeneration = a.sessionGeneration,
                                saleId = saleId,
                                idempotencyKey = a.idempotencyKey,
                                submissionToken = a.submissionToken,
                            )
                        }
                        a
                    }
                    else -> {
                        val err = acq.toBlockingApiError()!!
                        val stillOwnsDetail = submitDetailGen == detailRequestGeneration
                            && (!wasOpenForSameSale || localState.value.selectedSale?.id == saleId)
                        if (stillOwnsDetail) {
                            localState.update { it.copy(paymentDialogError = err) }
                        } else {
                            _messages.trySend("Payment for $invoiceLabel cannot proceed: ${err.message}")
                        }
                        null
                    }
                }
            } ?: return@launchGuardedPaymentOperation
            scope.ensureActive()
            when (
                val res = posAndSalesRepository.recordBillPayment(
                    saleId = saleId,
                    amount = amount,
                    paymentMode = paymentMode,
                    idempotencyKey = attempt.idempotencyKey,
                    branchId = attempt.branchId,
                    expectedGeneration = attempt.sessionGeneration,
                )
            ) {
                is AppResult.Success -> {
                    markSettled()
                    paymentCoordinator.markSucceededOffMain(
                        expectedGeneration = attempt.sessionGeneration,
                        saleId = saleId,
                        idempotencyKey = attempt.idempotencyKey,
                        submissionToken = attempt.submissionToken,
                    )
                    val outcome = res.value
                    val isHistoricalReplay = outcome.replayed || attempt.wasPreviouslyUncertain
                    val newBalance = outcome.result.newBalance
                    val stillOwnsDetail = submitDetailGen == detailRequestGeneration
                        && (!wasOpenForSameSale || localState.value.selectedSale?.id == saleId)
                    localState.update { current ->
                        val updatedSale = if (stillOwnsDetail && !isHistoricalReplay) {
                            current.selectedSale?.let { existing ->
                                if (existing.id == saleId && newBalance != null) {
                                    existing.copy(
                                        amountPaid = outcome.result.newAmountPaid ?: existing.amountPaid,
                                        balance = newBalance,
                                    )
                                } else {
                                    existing
                                }
                            }
                        } else {
                            current.selectedSale
                        }
                        val staleBalance = if (stillOwnsDetail) {
                            updatedSale != null && (isHistoricalReplay || newBalance == null)
                        } else {
                            current.isDetailBalanceStale
                        }
                        current.copy(
                            selectedSale = updatedSale,
                            isDetailBalanceStale = staleBalance,
                            paymentDialogError = if (stillOwnsDetail) null else current.paymentDialogError,
                            lastPaymentSuccessSeq = current.lastPaymentSuccessSeq + 1L,
                            lastPaymentSuccessSaleId = saleId,
                        )
                    }
                    if (isHistoricalReplay) {
                        _messages.trySend("Payment confirmed for $invoiceLabel. Refreshing current balance…")
                    } else {
                        _messages.trySend("Payment recorded for $invoiceLabel. Remaining due: ₹${newBalance?.toPlainString() ?: "0.00"}")
                    }
                    uiState.value.activeBranch?.id?.let { syncSalesSafely(it) }
                    if (submitDetailGen == detailRequestGeneration
                        && (!wasOpenForSameSale || localState.value.selectedSale?.id == saleId)
                    ) {
                        val refreshGen = ++detailRequestGeneration
                        localState.update { it.copy(isLoadingDetail = true) }
                        loadSaleDetailIntoState(saleId, refreshGen)
                    }
                }
                is AppResult.Failure -> {
                    markSettled()
                    paymentCoordinator.markFailedOrUncertainOffMain(
                        expectedGeneration = attempt.sessionGeneration,
                        saleId = saleId,
                        idempotencyKey = attempt.idempotencyKey,
                        submissionToken = attempt.submissionToken,
                        isDefinitivePreCommitRejection = res.error.isDefinitivePreCommitRejection(),
                    )
                    val stillOwnsDetail = submitDetailGen == detailRequestGeneration
                        && (!wasOpenForSameSale || localState.value.selectedSale?.id == saleId)
                    if (stillOwnsDetail) {
                        localState.update { it.copy(paymentDialogError = res.error) }
                    } else {
                        _messages.trySend("Payment for $invoiceLabel failed: ${res.error.message}")
                    }
                }
            }
        }
    }

    fun reconcilePendingPayment(saleId: String) {
        if (localState.value.isSubmittingPayment) return
        val launchGeneration = authRepository.sessionGeneration.value
        val submitDetailGen = detailRequestGeneration
        val wasOpenForSameSale = localState.value.selectedSale?.id == saleId
        val invoiceLabel = localState.value.selectedSale
            ?.takeIf { it.id == saleId }
            ?.invoiceNumber
            ?.takeIf { it.isNotBlank() }
            ?: uiState.value.sales.firstOrNull { it.id == saleId }?.invoiceNumber?.takeIf { it.isNotBlank() }
            ?: saleId
        launchGuardedPaymentOperation(clearListError = false) { scope, registerRelease, markSettled ->
            scope.ensureActive()
            val target = withContext(NonCancellable) {
                when (val start = paymentCoordinator.beginReconciliationOffMain(launchGeneration, saleId)) {
                    is ReconciliationStartResult.Ready -> {
                        val t = start.target
                        registerRelease {
                            paymentCoordinator.releaseAbandonedInFlightAsync(
                                expectedGeneration = t.sessionGeneration,
                                saleId = saleId,
                                idempotencyKey = t.idempotencyKey,
                                submissionToken = t.submissionToken,
                            )
                        }
                        t
                    }
                    ReconciliationStartResult.InFlightElsewhere -> {
                        localState.update {
                            it.copy(paymentDialogError = AttemptAcquisition.InFlightElsewhere(PendingPaymentDraft(saleId, "", "")).toBlockingApiError())
                        }
                        null
                    }
                    ReconciliationStartResult.NotFound -> null
                }
            } ?: return@launchGuardedPaymentOperation
            scope.ensureActive()
            when (
                val reconcileRes = posAndSalesRepository.reconcileBillPayment(
                    saleId = saleId,
                    operationId = target.idempotencyKey,
                    idempotencyKey = target.idempotencyKey,
                    expectedGeneration = target.sessionGeneration,
                )
            ) {
                is AppResult.Failure -> {
                    markSettled()
                    paymentCoordinator.applyReconciliationResultOffMain(
                        expectedGeneration = target.sessionGeneration,
                        saleId = saleId,
                        idempotencyKey = target.idempotencyKey,
                        expectedToken = target.submissionToken,
                        expectedRevision = target.submissionRevision,
                        committedOnServer = null,
                    )
                    val stillOwnsDetail = submitDetailGen == detailRequestGeneration
                        && (!wasOpenForSameSale || localState.value.selectedSale?.id == saleId)
                    if (stillOwnsDetail) {
                        localState.update { it.copy(paymentDialogError = reconcileRes.error) }
                    } else {
                        _messages.trySend("Could not verify payment for $invoiceLabel: ${reconcileRes.error.message}")
                    }
                }
                is AppResult.Success -> {
                    val status = reconcileRes.value.status.orEmpty()
                    val committedOnServer = when {
                        status.equals("Committed", ignoreCase = true) -> true
                        status.equals("AbortedNotRecorded", ignoreCase = true) -> false
                        else -> null
                    }
                    markSettled()
                    val outcome = paymentCoordinator.applyReconciliationResultOffMain(
                        expectedGeneration = target.sessionGeneration,
                        saleId = saleId,
                        idempotencyKey = target.idempotencyKey,
                        expectedToken = target.submissionToken,
                        expectedRevision = target.submissionRevision,
                        committedOnServer = committedOnServer,
                    )
                    val refreshedSale = reconcileRes.value.sale
                    when (outcome) {
                        ReconciliationOutcome.CONFIRMED_ON_SERVER -> {
                            _messages.trySend("Confirmed: original payment for $invoiceLabel was already recorded on the server.")
                            applyVerifiedSaleSnapshot(saleId, refreshedSale, submitDetailGen, wasOpenForSameSale)
                            uiState.value.activeBranch?.id?.let { syncSalesSafely(it) }
                        }
                        ReconciliationOutcome.EXPIRED_AND_CLEARED,
                        ReconciliationOutcome.ABORTED_AND_CLEARED -> {
                            _messages.trySend("Verified: original payment for $invoiceLabel was not recorded and its retry key was cancelled.")
                            applyVerifiedSaleSnapshot(saleId, refreshedSale, submitDetailGen, wasOpenForSameSale)
                        }
                        ReconciliationOutcome.STALE -> {
                            if (committedOnServer == null) {
                                val stillOwnsDetail = submitDetailGen == detailRequestGeneration
                                    && (!wasOpenForSameSale || localState.value.selectedSale?.id == saleId)
                                val err = ApiError(code = "invalid_response", message = "Server returned an unrecognized reconciliation status.")
                                if (stillOwnsDetail) {
                                    localState.update { it.copy(paymentDialogError = err) }
                                } else {
                                    _messages.trySend("Could not verify payment for $invoiceLabel: ${err.message}")
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    private fun launchGuardedPaymentOperation(
        clearListError: Boolean,
        block: suspend (scope: kotlinx.coroutines.CoroutineScope, registerRelease: (() -> Unit) -> Unit, markSettled: () -> Unit) -> Unit,
    ) {
        val settled = AtomicBoolean(false)
        val releaseRef = AtomicReference<(() -> Unit)?>(null)
        val registerRelease: (() -> Unit) -> Unit = { handler -> releaseRef.set(handler) }
        val markSettled: () -> Unit = { settled.set(true) }
        val cleanupIfUnsettled = {
            if (settled.compareAndSet(false, true)) {
                releaseRef.get()?.invoke()
            }
            localState.update { it.copy(isSubmittingPayment = false) }
        }
        localState.update {
            if (clearListError) {
                it.copy(isSubmittingPayment = true, paymentDialogError = null, error = null)
            } else {
                it.copy(isSubmittingPayment = true, paymentDialogError = null)
            }
        }
        val job = viewModelScope.launch {
            try {
                block(this, registerRelease, markSettled)
            } finally {
                cleanupIfUnsettled()
            }
        }
        job.invokeOnCompletion { cause ->
            if (cause != null) {
                cleanupIfUnsettled()
            }
        }
    }

    private fun applyVerifiedSaleSnapshot(
        saleId: String,
        refreshedSale: SaleDetailDto?,
        submitDetailGen: Long,
        wasOpenForSameSale: Boolean,
    ) {
        localState.update { current ->
            val stillOwnsDetail = submitDetailGen == detailRequestGeneration
                && (!wasOpenForSameSale || current.selectedSale?.id == saleId)
            if (stillOwnsDetail) {
                current.copy(
                    selectedSale = refreshedSale ?: current.selectedSale,
                    isDetailBalanceStale = false,
                    detailError = null,
                    paymentDialogError = null,
                    lastPaymentSuccessSeq = current.lastPaymentSuccessSeq + 1L,
                    lastPaymentSuccessSaleId = saleId,
                )
            } else {
                current
            }
        }
    }

    fun discardPendingRetry(saleId: String) {
        if (localState.value.isSubmittingPayment) return
        val blocking = paymentCoordinator.discardRetry(saleId).toBlockingApiError()
        localState.update { it.copy(paymentDialogError = blocking) }
    }

    fun closeSaleDetail() {
        detailRequestGeneration++
        localState.update {
            it.copy(
                selectedSale = null,
                isLoadingDetail = false,
                isDetailBalanceStale = false,
                detailError = null,
                paymentDialogError = null,
            )
        }
    }

    fun updateSaleDueDate(saleId: String, dueDate: String?) {
        val cleaned = dueDate?.trim()?.takeIf { it.isNotEmpty() }
        if (cleaned != null && !com.muhaasib.app.ui.customers.PaymentReminderHelper.isValidIsoDate(cleaned)) {
            localState.update {
                it.copy(detailError = ApiError(code = "validation_error", message = "Enter due date in YYYY-MM-DD format."))
            }
            return
        }
        val capturedGen = ++detailRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingDetail = true, detailError = null) }
            when (val res = posAndSalesRepository.setSaleDueDate(saleId, cleaned)) {
                is AppResult.Success -> {
                    _messages.trySend("Due date updated.")
                    if (capturedGen != detailRequestGeneration) return@launch
                    localState.update { current ->
                        val matching = current.selectedSale?.takeIf { it.id == saleId }
                        current.copy(
                            isLoadingDetail = false,
                            selectedSale = if (matching != null) matching.copy(dueDate = res.value.dueDate) else current.selectedSale,
                        )
                    }
                }
                is AppResult.Failure -> {
                    if (capturedGen != detailRequestGeneration) return@launch
                    localState.update { it.copy(isLoadingDetail = false, detailError = res.error) }
                }
            }
        }
    }

    fun dismissPaymentDialogError() {
        localState.update { it.copy(paymentDialogError = null) }
    }

    fun dismissListRefreshError() {
        localState.update { it.copy(listRefreshError = null) }
    }

    fun dismissError() {
        localState.update { it.copy(error = null) }
    }

    @androidx.annotation.VisibleForTesting
    internal fun isSubmittingPaymentForTest(): Boolean = localState.value.isSubmittingPayment
}
