package com.muhaasib.app.ui.customers

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.CreditBalanceDto
import com.muhaasib.app.api.generated.models.CustomerDetailDto
import com.muhaasib.app.api.generated.models.CustomerLedgerEntryDto
import com.muhaasib.app.api.generated.models.OverdueBillsReportDto
import com.muhaasib.app.api.generated.models.PaymentReminderDraftDto
import com.muhaasib.app.api.generated.models.PaymentReminderDto
import com.muhaasib.app.api.generated.models.SaleSummaryDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.offline.OfflineEnqueueOutcome
import com.muhaasib.app.data.offline.OfflineSyncScheduler
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.repository.AttemptAcquisition
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CustomerRepository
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
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.util.UUID
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference
import javax.inject.Inject

data class CustomerAccountView(
    val detail: CustomerDetailDto,
    val creditBalance: CreditBalanceDto?,
    val sales: List<SaleSummaryDto>,
    val ledger: List<CustomerLedgerEntryDto>,
    val reminders: List<PaymentReminderDto> = emptyList(),
    val balanceError: ApiError? = null,
    val salesError: ApiError? = null,
    val ledgerError: ApiError? = null,
    val remindersError: ApiError? = null,
    val requiresBalanceRefresh: Boolean = false,
    val accountRefreshError: ApiError? = null,
)

data class ReminderComposerState(
    val customerId: String,
    val customerName: String,
    val customerPhone: String?,
    val saleId: String?,
    val invoiceNumber: String?,
    val message: String,
    val channel: String = PaymentReminderChannels.WHATSAPP,
    val notes: String = "",
    val isLoading: Boolean = false,
    val isLogging: Boolean = false,
    val handoffAttempted: Boolean = false,
    val logIdempotencyKey: UUID = UUID.randomUUID(),
    val error: ApiError? = null,
)

data class CustomersUiState(
    val isOnline: Boolean = true,
    val isSyncing: Boolean = false,
    val searchQuery: String = "",
    val showOverdueTab: Boolean = false,
    val includeUpcoming: Boolean = false,
    val includeWithoutDueDate: Boolean = false,
    val isLoadingOverdue: Boolean = false,
    val overdueReport: OverdueBillsReportDto? = null,
    val overdueError: ApiError? = null,
    val customers: List<CustomerCacheEntity> = emptyList(),
    val lastSyncedMs: Long? = null,
    val selectedAccount: CustomerAccountView? = null,
    val isLoadingAccount: Boolean = false,
    val isSubmittingPayment: Boolean = false,
    val pendingPayments: Map<String, PendingPaymentDraft> = emptyMap(),
    val reminderComposer: ReminderComposerState? = null,
    val listRefreshError: ApiError? = null,
    val createError: ApiError? = null,
    val paymentDialogError: ApiError? = null,
    val lastPaymentSuccessSeq: Long = 0L,
    val lastPaymentSuccessSaleId: String? = null,
    val error: ApiError? = null,
)

@OptIn(ExperimentalCoroutinesApi::class)
@HiltViewModel
class CustomersViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val customerRepository: CustomerRepository,
    private val posAndSalesRepository: PosAndSalesRepository,
    private val paymentCoordinator: PendingPaymentCoordinator,
    private val networkMonitor: NetworkMonitor,
    private val outboxRepository: OutboxRepository,
    private val offlineSyncScheduler: OfflineSyncScheduler,
) : ViewModel() {

    private val searchQuery = MutableStateFlow("")
    private val localState = MutableStateFlow(LocalCustomerUiState())
    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()
    private var accountRequestGeneration: Long = 0L
    private var overdueRequestGeneration: Long = 0L
    private var composerRequestGeneration: Long = 0L
    private val dueDateEditGenerations = mutableMapOf<String, Long>()
    private var listSyncSequence: Long = 0L
    private val activeListSyncCount = AtomicInteger(0)

    private data class LocalCustomerUiState(
        val isSyncing: Boolean = false,
        val isLoadingAccount: Boolean = false,
        val isSubmittingPayment: Boolean = false,
        val showOverdueTab: Boolean = false,
        val includeUpcoming: Boolean = false,
        val includeWithoutDueDate: Boolean = false,
        val isLoadingOverdue: Boolean = false,
        val overdueReport: OverdueBillsReportDto? = null,
        val overdueError: ApiError? = null,
        val selectedAccount: CustomerAccountView? = null,
        val reminderComposer: ReminderComposerState? = null,
        val listRefreshError: ApiError? = null,
        val createError: ApiError? = null,
        val paymentDialogError: ApiError? = null,
        val lastPaymentSuccessSeq: Long = 0L,
        val lastPaymentSuccessSaleId: String? = null,
        val error: ApiError? = null,
    )

    private val customersFlow = searchQuery.flatMapLatest { q ->
        customerRepository.observeCustomers(q)
    }

    val uiState: StateFlow<CustomersUiState> = combine(
        networkMonitor.isOnline,
        searchQuery,
        customersFlow,
        customerRepository.observeCustomersSync(),
        paymentCoordinator.observePendingDrafts(),
        localState,
    ) { values ->
        @Suppress("UNCHECKED_CAST")
        val isOnline = values[0] as Boolean
        val q = values[1] as String
        @Suppress("UNCHECKED_CAST")
        val customers = values[2] as List<CustomerCacheEntity>
        val syncMeta = values[3] as com.muhaasib.app.data.local.SyncMetadataEntity?
        @Suppress("UNCHECKED_CAST")
        val pendingPayments = values[4] as Map<String, PendingPaymentDraft>
        val local = values[5] as LocalCustomerUiState

        CustomersUiState(
            isOnline = isOnline,
            isSyncing = local.isSyncing,
            searchQuery = q,
            showOverdueTab = local.showOverdueTab,
            includeUpcoming = local.includeUpcoming,
            includeWithoutDueDate = local.includeWithoutDueDate,
            isLoadingOverdue = local.isLoadingOverdue,
            overdueReport = local.overdueReport,
            overdueError = local.overdueError,
            customers = customers,
            lastSyncedMs = syncMeta?.lastSyncedAtEpochMs,
            selectedAccount = local.selectedAccount,
            isLoadingAccount = local.isLoadingAccount,
            isSubmittingPayment = local.isSubmittingPayment,
            pendingPayments = pendingPayments,
            reminderComposer = local.reminderComposer,
            listRefreshError = local.listRefreshError,
            createError = local.createError,
            paymentDialogError = local.paymentDialogError,
            lastPaymentSuccessSeq = local.lastPaymentSuccessSeq,
            lastPaymentSuccessSaleId = local.lastPaymentSuccessSaleId,
            error = local.error,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), CustomersUiState())

    init {
        syncCustomers()
    }

    fun onSearchQueryChanged(query: String) {
        searchQuery.value = query
        if (localState.value.showOverdueTab) {
            loadOverdueBills()
        }
    }

    fun syncCustomers() {
        val seq = ++listSyncSequence
        viewModelScope.launch {
            localState.update { it.copy(isSyncing = true, error = null, listRefreshError = null) }
            syncCustomersSafely(seq = seq, updateListRefreshWarningOnFailure = false, reportErrorOnFailure = true)
        }
    }

    fun createCustomer(name: String, phone: String?, gstin: String?) {
        if (name.isBlank()) {
            localState.update {
                it.copy(createError = ApiError(code = "validation_error", message = "Customer name is required."))
            }
            return
        }
        val seq = ++listSyncSequence
        viewModelScope.launch {
            activeListSyncCount.incrementAndGet()
            localState.update { it.copy(isSyncing = true, createError = null, listRefreshError = null) }
            try {
                if (!networkMonitor.isOnline.value) {
                    val branchId = authRepository.session.value?.activeBranchId
                    when (val res = outboxRepository.enqueueCustomerCreate(branchId, name, phone, gstin)) {
                        is OfflineEnqueueOutcome.Enqueued -> {
                            offlineSyncScheduler.scheduleImmediateSync()
                            _messages.trySend("Customer saved offline (pending sync).")
                        }
                        is OfflineEnqueueOutcome.HardLimitBlocked -> {
                            localState.update {
                                it.copy(createError = ApiError(code = "offline_queue_limit_breach", message = res.reason))
                            }
                        }
                        is OfflineEnqueueOutcome.Error -> {
                            localState.update { it.copy(createError = res.error) }
                        }
                    }
                    return@launch
                }
                when (val res = customerRepository.createCustomer(name, phone, gstin)) {
                    is AppResult.Success -> {
                        _messages.trySend("Customer created.")
                        if (seq == listSyncSequence) {
                            localState.update { it.copy(listRefreshError = res.value.refreshError) }
                        }
                    }
                    is AppResult.Failure -> {
                        localState.update { it.copy(createError = res.error) }
                    }
                }
            } finally {
                val remaining = activeListSyncCount.decrementAndGet().coerceAtLeast(0)
                localState.update { it.copy(isSyncing = remaining > 0) }
            }
        }
    }

    fun openCustomerAccount(customerId: String) {
        if (localState.value.isSubmittingPayment && localState.value.selectedAccount?.detail?.id == customerId) return
        val requestGen = ++accountRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingAccount = true, error = null) }
            paymentCoordinator.refreshExpiryOffMain()
            loadCustomerAccountIntoState(customerId, requestGen, isPostPaymentRefresh = false)
        }
    }

    private suspend fun loadCustomerAccountIntoState(
        customerId: String,
        requestGen: Long,
        isPostPaymentRefresh: Boolean,
    ) {
        when (val detailRes = customerRepository.getCustomerDetail(customerId)) {
            is AppResult.Failure -> {
                if (requestGen != accountRequestGeneration) return
                val currentOpen = localState.value.selectedAccount
                if (currentOpen?.detail?.id == customerId) {
                    localState.update {
                        it.copy(
                            isLoadingAccount = false,
                            selectedAccount = currentOpen.copy(
                                requiresBalanceRefresh = isPostPaymentRefresh || currentOpen.requiresBalanceRefresh,
                                accountRefreshError = detailRes.error,
                            ),
                        )
                    }
                } else {
                    localState.update { it.copy(isLoadingAccount = false, error = detailRes.error) }
                }
            }
            is AppResult.Success -> {
                val balanceRes = customerRepository.getCreditBalance(customerId)
                val salesRes = customerRepository.getCustomerSales(customerId)
                val activeBranchId = authRepository.session.value?.activeBranchId
                val ledgerRes = customerRepository.getCustomerLedger(customerId, activeBranchId)
                val remindersRes = customerRepository.getCustomerPaymentReminders(customerId)
                if (requestGen != accountRequestGeneration) return

                val previousOpen = localState.value.selectedAccount?.takeIf { it.detail.id == customerId }
                val mustKeepStaleLock = (isPostPaymentRefresh || previousOpen?.requiresBalanceRefresh == true)
                    && (balanceRes is AppResult.Failure || salesRes is AppResult.Failure)
                val refreshError = if (mustKeepStaleLock) {
                    (balanceRes as? AppResult.Failure)?.error ?: (salesRes as? AppResult.Failure)?.error
                } else {
                    null
                }
                localState.update {
                    it.copy(
                        isLoadingAccount = false,
                        selectedAccount = CustomerAccountView(
                            detail = detailRes.value,
                            creditBalance = (balanceRes as? AppResult.Success)?.value,
                            sales = (salesRes as? AppResult.Success)?.value.orEmpty(),
                            ledger = (ledgerRes as? AppResult.Success)?.value.orEmpty(),
                            reminders = (remindersRes as? AppResult.Success)?.value.orEmpty(),
                            balanceError = (balanceRes as? AppResult.Failure)?.error,
                            salesError = (salesRes as? AppResult.Failure)?.error,
                            ledgerError = (ledgerRes as? AppResult.Failure)?.error,
                            remindersError = (remindersRes as? AppResult.Failure)?.error,
                            requiresBalanceRefresh = mustKeepStaleLock,
                            accountRefreshError = refreshError,
                        ),
                    )
                }
            }
        }
    }

    fun recordBillPayment(
        customerId: String,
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
            val branchId = authRepository.session.value?.activeBranchId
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
        val submitDetailGen = accountRequestGeneration
        val invoiceLabel = localState.value.selectedAccount?.sales
            ?.firstOrNull { it.id == saleId }
            ?.invoiceNumber
            ?.takeIf { it.isNotBlank() }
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
                        if (submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId) {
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
                    val stillOnSameDetail =
                        submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId
                    localState.update { current ->
                        val updatedAccount = if (stillOnSameDetail) {
                            current.selectedAccount?.let { acc ->
                                if (acc.detail.id == customerId && !isHistoricalReplay && newBalance != null) {
                                    acc.copy(
                                        sales = acc.sales.map { s ->
                                            if (s.id == saleId) {
                                                s.copy(
                                                    amountPaid = outcome.result.newAmountPaid ?: s.amountPaid,
                                                    balance = newBalance,
                                                )
                                            } else {
                                                s
                                            }
                                        },
                                    )
                                } else if (acc.detail.id == customerId && isHistoricalReplay) {
                                    acc.copy(requiresBalanceRefresh = true)
                                } else {
                                    acc
                                }
                            }
                        } else {
                            current.selectedAccount
                        }
                        current.copy(
                            selectedAccount = updatedAccount,
                            paymentDialogError = if (stillOnSameDetail) null else current.paymentDialogError,
                            lastPaymentSuccessSeq = current.lastPaymentSuccessSeq + 1L,
                            lastPaymentSuccessSaleId = saleId,
                        )
                    }
                    if (isHistoricalReplay) {
                        _messages.trySend("Payment confirmed for $invoiceLabel. Refreshing current balance…")
                    } else {
                        _messages.trySend("Payment recorded for $invoiceLabel. Remaining due: ₹${newBalance?.toPlainString() ?: "0.00"}")
                    }
                    syncCustomersSafely()
                    val shouldRefreshOpenAccount =
                        submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId
                    if (shouldRefreshOpenAccount) {
                        val refreshGen = ++accountRequestGeneration
                        localState.update { it.copy(isLoadingAccount = true) }
                        loadCustomerAccountIntoState(customerId, refreshGen, isPostPaymentRefresh = true)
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
                    val stillOnSameDetail =
                        submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId
                    if (stillOnSameDetail) {
                        localState.update { it.copy(paymentDialogError = res.error) }
                    } else {
                        _messages.trySend("Payment for $invoiceLabel failed: ${res.error.message}")
                    }
                }
            }
        }
    }

    fun reconcilePendingPayment(customerId: String, saleId: String) {
        if (localState.value.isSubmittingPayment) return
        val launchGeneration = authRepository.sessionGeneration.value
        val submitDetailGen = accountRequestGeneration
        val invoiceLabel = localState.value.selectedAccount?.sales
            ?.firstOrNull { it.id == saleId }
            ?.invoiceNumber
            ?.takeIf { it.isNotBlank() }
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
                    val stillOwnsDetail =
                        submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId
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
                    when (outcome) {
                        ReconciliationOutcome.CONFIRMED_ON_SERVER -> {
                            _messages.trySend("Confirmed: original payment for $invoiceLabel was already recorded on the server.")
                            refreshCustomerAfterReconcile(customerId, saleId, submitDetailGen)
                        }
                        ReconciliationOutcome.EXPIRED_AND_CLEARED,
                        ReconciliationOutcome.ABORTED_AND_CLEARED -> {
                            _messages.trySend("Verified: original payment for $invoiceLabel was not recorded and its retry key was cancelled.")
                            refreshCustomerAfterReconcile(customerId, saleId, submitDetailGen)
                        }
                        ReconciliationOutcome.STALE -> {
                            if (committedOnServer == null) {
                                val stillOwnsDetail =
                                    submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId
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

    private suspend fun refreshCustomerAfterReconcile(
        customerId: String,
        saleId: String,
        submitDetailGen: Long,
    ) {
        val ownsDetailBeforeRefresh =
            submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId
        if (ownsDetailBeforeRefresh) {
            localState.update { current ->
                current.copy(
                    selectedAccount = current.selectedAccount?.copy(requiresBalanceRefresh = true),
                    paymentDialogError = null,
                    lastPaymentSuccessSeq = current.lastPaymentSuccessSeq + 1L,
                    lastPaymentSuccessSaleId = saleId,
                )
            }
        }
        syncCustomersSafely()
        if (submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId) {
            val refreshGen = ++accountRequestGeneration
            localState.update { it.copy(isLoadingAccount = true) }
            loadCustomerAccountIntoState(customerId, refreshGen, isPostPaymentRefresh = true)
        }
    }

    private suspend fun syncCustomersSafely(
        seq: Long = ++listSyncSequence,
        updateListRefreshWarningOnFailure: Boolean = true,
        reportErrorOnFailure: Boolean = false,
    ): AppResult<Int> {
        activeListSyncCount.incrementAndGet()
        localState.update { it.copy(isSyncing = true) }
        try {
            val result = try {
                customerRepository.syncCustomers()
            } catch (c: CancellationException) {
                throw c
            } catch (e: Exception) {
                AppResult.Failure(
                    ApiError(
                        code = "cache_write_failed",
                        message = e.message ?: "Saved payment, but customer cache refresh failed.",
                    ),
                )
            }
            if (seq == listSyncSequence) {
                when (result) {
                    is AppResult.Success -> localState.update { it.copy(listRefreshError = null) }
                    is AppResult.Failure -> {
                        if (updateListRefreshWarningOnFailure) {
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

    fun discardPendingRetry(saleId: String) {
        if (localState.value.isSubmittingPayment) return
        val blocking = paymentCoordinator.discardRetry(saleId).toBlockingApiError()
        localState.update { it.copy(paymentDialogError = blocking) }
    }

    fun closeCustomerAccount() {
        accountRequestGeneration++
        localState.update {
            it.copy(
                selectedAccount = null,
                isLoadingAccount = false,
                paymentDialogError = null,
            )
        }
    }

    fun selectOverdueTab(showOverdue: Boolean) {
        localState.update { it.copy(showOverdueTab = showOverdue) }
        if (showOverdue) {
            loadOverdueBills()
        }
    }

    fun setOverdueFilters(includeUpcoming: Boolean, includeWithoutDueDate: Boolean) {
        localState.update {
            it.copy(
                includeUpcoming = includeUpcoming,
                includeWithoutDueDate = includeWithoutDueDate,
            )
        }
        loadOverdueBills()
    }

    fun loadOverdueBills() {
        val snapshot = localState.value
        val activeBranchId = authRepository.session.value?.activeBranchId
        val search = searchQuery.value
        val capturedGen = ++overdueRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingOverdue = true, overdueError = null) }
            when (
                val res = customerRepository.getOverdueBills(
                    branchId = activeBranchId,
                    includeUpcoming = snapshot.includeUpcoming,
                    includeWithoutDueDate = snapshot.includeWithoutDueDate,
                    search = search,
                    page = 1,
                )
            ) {
                is AppResult.Success -> {
                    if (capturedGen != overdueRequestGeneration) return@launch
                    localState.update {
                        it.copy(
                            isLoadingOverdue = false,
                            overdueReport = res.value,
                            overdueError = null,
                        )
                    }
                }
                is AppResult.Failure -> {
                    if (capturedGen != overdueRequestGeneration) return@launch
                    localState.update {
                        it.copy(
                            isLoadingOverdue = false,
                            overdueError = res.error,
                        )
                    }
                }
            }
        }
    }

    fun loadMoreOverdueBills() {
        val snapshot = localState.value
        val currentReport = snapshot.overdueReport ?: return
        val loadedItems = currentReport.items.orEmpty()
        val total = currentReport.totalCount ?: loadedItems.size
        if (snapshot.isLoadingOverdue || loadedItems.size >= total) return
        val nextPage = (currentReport.page ?: 1) + 1
        val activeBranchId = authRepository.session.value?.activeBranchId
        val search = searchQuery.value
        val capturedGen = ++overdueRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingOverdue = true, overdueError = null) }
            when (
                val res = customerRepository.getOverdueBills(
                    branchId = activeBranchId,
                    includeUpcoming = snapshot.includeUpcoming,
                    includeWithoutDueDate = snapshot.includeWithoutDueDate,
                    search = search,
                    page = nextPage,
                )
            ) {
                is AppResult.Success -> {
                    if (capturedGen != overdueRequestGeneration) return@launch
                    val seen = loadedItems.mapNotNull { it.saleId }.toMutableSet()
                    val appended = res.value.items.orEmpty().filter { item ->
                        val id = item.saleId
                        id == null || seen.add(id)
                    }
                    localState.update {
                        it.copy(
                            isLoadingOverdue = false,
                            overdueReport = res.value.copy(items = loadedItems + appended),
                            overdueError = null,
                        )
                    }
                }
                is AppResult.Failure -> {
                    if (capturedGen != overdueRequestGeneration) return@launch
                    localState.update {
                        it.copy(
                            isLoadingOverdue = false,
                            overdueError = res.error,
                        )
                    }
                }
            }
        }
    }

    fun openReminderComposer(
        customerId: String,
        customerName: String,
        customerPhone: String?,
        saleId: String? = null,
        invoiceNumber: String? = null,
        prefilledMessage: String? = null,
        initialChannel: String = PaymentReminderChannels.WHATSAPP,
    ) {
        val capturedGen = ++composerRequestGeneration
        val initial = ReminderComposerState(
            customerId = customerId,
            customerName = customerName,
            customerPhone = customerPhone,
            saleId = saleId,
            invoiceNumber = invoiceNumber,
            message = prefilledMessage.orEmpty(),
            channel = initialChannel,
            isLoading = prefilledMessage.isNullOrBlank(),
            logIdempotencyKey = UUID.randomUUID(),
        )
        localState.update { it.copy(reminderComposer = initial) }
        if (!prefilledMessage.isNullOrBlank()) return

        viewModelScope.launch {
            when (val res = customerRepository.getPaymentReminderDraft(customerId, saleId)) {
                is AppResult.Success -> {
                    if (capturedGen != composerRequestGeneration) return@launch
                    val draft: PaymentReminderDraftDto = res.value
                    localState.update { cur ->
                        val active = cur.reminderComposer ?: return@update cur
                        cur.copy(
                            reminderComposer = active.copy(
                                customerName = draft.customerName ?: active.customerName,
                                customerPhone = draft.customerPhone ?: active.customerPhone,
                                invoiceNumber = draft.invoiceNumber ?: active.invoiceNumber,
                                message = draft.message.orEmpty(),
                                isLoading = false,
                                error = null,
                            ),
                        )
                    }
                }
                is AppResult.Failure -> {
                    if (capturedGen != composerRequestGeneration) return@launch
                    localState.update { cur ->
                        val active = cur.reminderComposer ?: return@update cur
                        cur.copy(
                            reminderComposer = active.copy(
                                isLoading = false,
                                error = res.error,
                            ),
                        )
                    }
                }
            }
        }
    }

    fun updateReminderComposer(channel: String? = null, message: String? = null, notes: String? = null) {
        localState.update { cur ->
            val active = cur.reminderComposer ?: return@update cur
            val nextChannel = channel ?: active.channel
            val nextNotes = notes ?: active.notes
            // Changing log payload after a failed attempt starts a fresh logical log key.
            val payloadChanged = nextChannel != active.channel || nextNotes != active.notes
            cur.copy(
                reminderComposer = active.copy(
                    channel = nextChannel,
                    message = message ?: active.message,
                    notes = nextNotes,
                    handoffAttempted = if (payloadChanged) false else active.handoffAttempted,
                    logIdempotencyKey = if (payloadChanged) UUID.randomUUID() else active.logIdempotencyKey,
                    error = null,
                ),
            )
        }
    }

    fun logSentReminder(composer: ReminderComposerState, channel: String) {
        if (!networkMonitor.isOnline.value) {
            _messages.trySend("Opened app. Connect online to log reminder history.")
            localState.update { cur ->
                val active = cur.reminderComposer ?: return@update cur
                cur.copy(reminderComposer = active.copy(handoffAttempted = true, error = ApiError("offline", "Connect online to log this reminder.")))
            }
            return
        }
        val capturedGen = composerRequestGeneration
        val idempotencyKey = composer.logIdempotencyKey
        viewModelScope.launch {
            localState.update { cur ->
                val active = cur.reminderComposer ?: return@update cur
                cur.copy(reminderComposer = active.copy(isLogging = true, handoffAttempted = true, error = null))
            }
            when (
                val res = customerRepository.logPaymentReminder(
                    customerId = composer.customerId,
                    channel = channel,
                    saleId = composer.saleId,
                    notes = composer.notes,
                    idempotencyKey = idempotencyKey,
                )
            ) {
                is AppResult.Success -> {
                    _messages.trySend("Reminder sent and logged ($channel).")
                    localState.update { cur ->
                        val updatedAccount = cur.selectedAccount?.let { acc ->
                            if (acc.detail.id == composer.customerId) {
                                val existing = acc.reminders
                                val nextList = if (existing.any { it.id == res.value.id }) existing else listOf(res.value) + existing
                                acc.copy(reminders = nextList)
                            } else {
                                acc
                            }
                        }
                        val nextComposer = if (capturedGen == composerRequestGeneration) null else cur.reminderComposer
                        cur.copy(
                            selectedAccount = updatedAccount,
                            reminderComposer = nextComposer,
                        )
                    }
                    if (localState.value.showOverdueTab) {
                        loadOverdueBills()
                    }
                }
                is AppResult.Failure -> {
                    if (capturedGen != composerRequestGeneration) return@launch
                    localState.update { cur ->
                        val active = cur.reminderComposer ?: return@update cur
                        cur.copy(reminderComposer = active.copy(isLogging = false, handoffAttempted = true, error = res.error))
                    }
                }
            }
        }
    }

    fun closeReminderComposer() {
        composerRequestGeneration++
        localState.update { it.copy(reminderComposer = null) }
    }

    fun updateSaleDueDate(customerId: String, saleId: String, dueDate: String?) {
        val cleaned = dueDate?.trim()?.takeIf { it.isNotEmpty() }
        if (cleaned != null && !PaymentReminderHelper.isValidIsoDate(cleaned)) {
            _messages.trySend("Enter due date in YYYY-MM-DD format.")
            return
        }
        val editGen = (dueDateEditGenerations[saleId] ?: 0L) + 1L
        dueDateEditGenerations[saleId] = editGen
        viewModelScope.launch {
            when (val res = posAndSalesRepository.setSaleDueDate(saleId, cleaned)) {
                is AppResult.Success -> {
                    if (dueDateEditGenerations[saleId] != editGen) return@launch
                    _messages.trySend("Due date updated.")
                    localState.update { cur ->
                        val updatedAccount = cur.selectedAccount?.let { acc ->
                            if (acc.detail.id == customerId) {
                                acc.copy(
                                    sales = acc.sales.map { s ->
                                        if (s.id == saleId) s.copy(dueDate = res.value.dueDate) else s
                                    },
                                )
                            } else {
                                acc
                            }
                        }
                        cur.copy(selectedAccount = updatedAccount)
                    }
                    if (localState.value.showOverdueTab) {
                        loadOverdueBills()
                    }
                }
                is AppResult.Failure -> {
                    if (dueDateEditGenerations[saleId] != editGen) return@launch
                    _messages.trySend(res.error.message)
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

    fun dismissCreateError() {
        localState.update { it.copy(createError = null) }
    }

    fun dismissError() {
        localState.update { it.copy(error = null) }
    }

    @androidx.annotation.VisibleForTesting
    internal fun isSubmittingPaymentForTest(): Boolean = localState.value.isSubmittingPayment
}
