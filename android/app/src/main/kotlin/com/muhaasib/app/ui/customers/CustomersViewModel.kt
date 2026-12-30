package com.muhaasib.app.ui.customers

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.CreateCustomerUdhaariRequest
import com.muhaasib.app.api.generated.models.CreateCustomerUdhaariRequestNewCustomer
import com.muhaasib.app.api.generated.models.CreditBalanceDto
import com.muhaasib.app.api.generated.models.CustomerBalanceSummaryDto
import com.muhaasib.app.api.generated.models.CustomerDetailDto
import com.muhaasib.app.api.generated.models.CustomerLedgerEntryDto
import com.muhaasib.app.api.generated.models.CustomerPaymentsOverviewDto
import com.muhaasib.app.api.generated.models.CustomerUdhaariDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.OverdueBillsReportDto
import com.muhaasib.app.api.generated.models.PaymentAllocationLineInput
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
import com.muhaasib.app.data.repository.CashRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.CustomerUdhaariStatuses
import com.muhaasib.app.data.repository.CustomerUdhaariTypes
import com.muhaasib.app.data.repository.DuplicatePhoneMatch
import com.muhaasib.app.data.repository.PendingPaymentCoordinator
import com.muhaasib.app.data.repository.PosAndSalesRepository
import com.muhaasib.app.data.repository.ReconciliationOutcome
import com.muhaasib.app.data.repository.ReconciliationStartResult
import com.muhaasib.app.data.repository.parseDuplicatePhoneMatches
import com.muhaasib.app.ui.components.PendingPaymentDraft
import com.muhaasib.app.ui.components.parsePositivePaymentAmount
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.async
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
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
    val salesTotalCount: Int = 0,
    val salesPage: Int = 1,
    val isLoadingMoreSales: Boolean = false,
    val ledger: List<CustomerLedgerEntryDto>,
    val reminders: List<PaymentReminderDto> = emptyList(),
    val udhaari: List<CustomerUdhaariDto> = emptyList(),
    val udhaariTotalCount: Int = 0,
    val udhaariPage: Int = 1,
    val isLoadingMoreUdhaari: Boolean = false,
    val balanceSummary: CustomerBalanceSummaryDto? = null,
    val accountPaymentsOverview: CustomerPaymentsOverviewDto? = null,
    val accountPaymentsPage: Int = 1,
    val isLoadingMorePayments: Boolean = false,
    val balanceError: ApiError? = null,
    val salesError: ApiError? = null,
    val ledgerError: ApiError? = null,
    val remindersError: ApiError? = null,
    val udhaariError: ApiError? = null,
    val accountPaymentsError: ApiError? = null,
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
    val customerUdhaariId: String? = null,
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
    val openingCustomerId: String? = null,
    val openingCustomer: CustomerCacheEntity? = null,
    val isLoadingAccount: Boolean = false,
    val isSubmittingPayment: Boolean = false,
    val pendingPayments: Map<String, PendingPaymentDraft> = emptyMap(),
    val reminderComposer: ReminderComposerState? = null,
    val udhaariForm: UdhaariFormState? = null,
    val reverseUdhaariDialog: ReverseUdhaariDialogState? = null,
    val allocatePaymentDialog: AllocatePaymentDialogState? = null,
    val paymentAccounts: List<FinancialAccountDto> = emptyList(),
    val activeBranchId: String? = null,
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
    private val cashRepository: CashRepository,
) : ViewModel() {

    private val searchQuery = MutableStateFlow("")
    private val localState = MutableStateFlow(LocalCustomerUiState())
    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()
    private var accountRequestGeneration: Long = 0L
    private var accountLoadJob: Job? = null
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
        val openingCustomerId: String? = null,
        val openingCustomer: CustomerCacheEntity? = null,
        val reminderComposer: ReminderComposerState? = null,
        val udhaariForm: UdhaariFormState? = null,
        val reverseUdhaariDialog: ReverseUdhaariDialogState? = null,
        val allocatePaymentDialog: AllocatePaymentDialogState? = null,
        val paymentAccounts: List<FinancialAccountDto> = emptyList(),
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
            openingCustomerId = local.openingCustomerId,
            openingCustomer = local.openingCustomer,
            isLoadingAccount = local.isLoadingAccount,
            isSubmittingPayment = local.isSubmittingPayment,
            pendingPayments = pendingPayments,
            reminderComposer = local.reminderComposer,
            udhaariForm = local.udhaariForm,
            reverseUdhaariDialog = local.reverseUdhaariDialog,
            allocatePaymentDialog = local.allocatePaymentDialog,
            paymentAccounts = local.paymentAccounts,
            activeBranchId = authRepository.session.value?.activeBranchId,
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
        accountLoadJob?.cancel()
        val refreshingSameAccount = localState.value.selectedAccount?.detail?.id == customerId
        val cachedCustomer = if (refreshingSameAccount) {
            null
        } else {
            uiState.value.customers.firstOrNull { it.id == customerId }
        }
        // Surface loading state synchronously on tap before launching network work.
        localState.update {
            it.copy(
                isLoadingAccount = true,
                openingCustomerId = if (refreshingSameAccount) null else customerId,
                openingCustomer = cachedCustomer,
                selectedAccount = if (refreshingSameAccount) it.selectedAccount else null,
                paymentDialogError = if (refreshingSameAccount) it.paymentDialogError else null,
                error = null,
            )
        }
        accountLoadJob = viewModelScope.launch {
            paymentCoordinator.refreshExpiryOffMain()
            loadCustomerAccountIntoState(customerId, requestGen, isPostPaymentRefresh = false)
        }
    }

    private suspend fun loadCustomerAccountIntoState(
        customerId: String,
        requestGen: Long,
        isPostPaymentRefresh: Boolean,
    ) = coroutineScope {
        val activeBranchId = authRepository.session.value?.activeBranchId
        val detailDeferred = async { customerRepository.getCustomerDetail(customerId) }
        val balanceDeferred = async { customerRepository.getCreditBalance(customerId) }
        val salesDeferred = async { customerRepository.getCustomerSalesPage(customerId, page = 1, pageSize = 50) }
        val ledgerDeferred = async { customerRepository.getCustomerLedger(customerId, activeBranchId) }
        val remindersDeferred = async { customerRepository.getCustomerPaymentReminders(customerId) }
        val udhaariDeferred = async { customerRepository.getCustomerUdhaariPage(customerId, page = 1, pageSize = 50) }
        val balanceSummaryDeferred = async { customerRepository.getBalanceSummary(customerId) }
        val paymentsOverviewDeferred = async { customerRepository.getCustomerAccountPayments(customerId, page = 1, pageSize = 50) }

        when (val detailRes = detailDeferred.await()) {
            is AppResult.Failure -> {
                balanceDeferred.cancel()
                salesDeferred.cancel()
                ledgerDeferred.cancel()
                remindersDeferred.cancel()
                udhaariDeferred.cancel()
                balanceSummaryDeferred.cancel()
                paymentsOverviewDeferred.cancel()
                if (requestGen != accountRequestGeneration) return@coroutineScope
                val currentOpen = localState.value.selectedAccount
                if (currentOpen?.detail?.id == customerId) {
                    localState.update {
                        it.copy(
                            isLoadingAccount = false,
                            openingCustomerId = null,
                            openingCustomer = null,
                            selectedAccount = currentOpen.copy(
                                requiresBalanceRefresh = isPostPaymentRefresh || currentOpen.requiresBalanceRefresh,
                                accountRefreshError = detailRes.error,
                            ),
                        )
                    }
                } else {
                    localState.update {
                        it.copy(
                            isLoadingAccount = false,
                            openingCustomerId = null,
                            openingCustomer = null,
                            error = detailRes.error,
                        )
                    }
                }
            }
            is AppResult.Success -> {
                val balanceRes = balanceDeferred.await()
                val salesPageRes = salesDeferred.await()
                val ledgerRes = ledgerDeferred.await()
                val remindersRes = remindersDeferred.await()
                val udhaariPageRes = udhaariDeferred.await()
                val balanceSummaryRes = balanceSummaryDeferred.await()
                val paymentsOverviewRes = paymentsOverviewDeferred.await()
                if (requestGen != accountRequestGeneration) return@coroutineScope

                val salesPage = (salesPageRes as? AppResult.Success)?.value
                val udhaariPage = (udhaariPageRes as? AppResult.Success)?.value
                val previousOpen = localState.value.selectedAccount?.takeIf { it.detail.id == customerId }
                val mustKeepStaleLock = (isPostPaymentRefresh || previousOpen?.requiresBalanceRefresh == true)
                    && (balanceRes is AppResult.Failure || salesPageRes is AppResult.Failure)
                val refreshError = if (mustKeepStaleLock) {
                    (balanceRes as? AppResult.Failure)?.error ?: (salesPageRes as? AppResult.Failure)?.error
                } else {
                    null
                }
                localState.update {
                    it.copy(
                        isLoadingAccount = false,
                        openingCustomerId = null,
                        openingCustomer = null,
                        selectedAccount = CustomerAccountView(
                            detail = detailRes.value,
                            creditBalance = (balanceRes as? AppResult.Success)?.value,
                            sales = salesPage?.items.orEmpty(),
                            salesTotalCount = salesPage?.totalCount ?: 0,
                            salesPage = salesPage?.page ?: 1,
                            ledger = (ledgerRes as? AppResult.Success)?.value.orEmpty(),
                            reminders = (remindersRes as? AppResult.Success)?.value.orEmpty(),
                            udhaari = udhaariPage?.items.orEmpty(),
                            udhaariTotalCount = udhaariPage?.totalCount ?: 0,
                            udhaariPage = udhaariPage?.page ?: 1,
                            balanceSummary = (balanceSummaryRes as? AppResult.Success)?.value,
                            accountPaymentsOverview = (paymentsOverviewRes as? AppResult.Success)?.value,
                            accountPaymentsPage = 1,
                            balanceError = (balanceRes as? AppResult.Failure)?.error,
                            salesError = (salesPageRes as? AppResult.Failure)?.error,
                            ledgerError = (ledgerRes as? AppResult.Failure)?.error,
                            remindersError = (remindersRes as? AppResult.Failure)?.error,
                            udhaariError = (udhaariPageRes as? AppResult.Failure)?.error,
                            accountPaymentsError = (paymentsOverviewRes as? AppResult.Failure)?.error,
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
        accountLoadJob?.cancel()
        accountLoadJob = null
        localState.update {
            it.copy(
                selectedAccount = null,
                openingCustomerId = null,
                openingCustomer = null,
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
                    val seen = loadedItems.mapNotNull { it.saleId ?: it.customerUdhaariId }.toMutableSet()
                    val appended = res.value.items.orEmpty().filter { item ->
                        val id = item.saleId ?: item.customerUdhaariId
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
        customerUdhaariId: String? = null,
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
            customerUdhaariId = customerUdhaariId,
        )
        localState.update { it.copy(reminderComposer = initial) }
        if (!prefilledMessage.isNullOrBlank()) return

        viewModelScope.launch {
            when (val res = customerRepository.getPaymentReminderDraft(customerId, saleId, customerUdhaariId)) {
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
                    customerUdhaariId = composer.customerUdhaariId,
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

    // ─── Standalone Customer Udhaari (#123) ───────────────────────────────────

    private data class UnresolvedUdhaariAttempt(
        val request: CreateCustomerUdhaariRequest,
        val idempotencyKey: UUID,
        val headerBranchId: String?,
        val formSnapshot: UdhaariFormState,
    )

    private data class FifoAttempt(
        val idempotencyKey: UUID,
        val headerBranchId: String?,
    )

    private var unresolvedUdhaariAttempt: UnresolvedUdhaariAttempt? = null
    private val unresolvedSingleFifoAttempts = mutableMapOf<String, FifoAttempt>()
    private val unresolvedAllFifoAttempts = mutableMapOf<String, FifoAttempt>()

    fun loadMoreSales(customerId: String) {
        val acc = localState.value.selectedAccount?.takeIf { it.detail.id == customerId } ?: return
        if (acc.isLoadingMoreSales || acc.sales.size >= acc.salesTotalCount) return
        val capturedGen = accountRequestGeneration
        val nextPage = acc.salesPage + 1
        viewModelScope.launch {
            localState.update { cur ->
                val curAcc = cur.selectedAccount?.takeIf { it.detail.id == customerId } ?: return@update cur
                cur.copy(selectedAccount = curAcc.copy(isLoadingMoreSales = true))
            }
            when (val res = customerRepository.getCustomerSalesPage(customerId, page = nextPage, pageSize = 50)) {
                is AppResult.Success -> {
                    if (capturedGen != accountRequestGeneration) return@launch
                    localState.update { cur ->
                        val curAcc = cur.selectedAccount?.takeIf { it.detail.id == customerId } ?: return@update cur
                        val existingIds = curAcc.sales.mapNotNull { it.id }.toSet()
                        val merged = curAcc.sales + res.value.items.filter { it.id !in existingIds }
                        cur.copy(
                            selectedAccount = curAcc.copy(
                                sales = merged,
                                salesTotalCount = res.value.totalCount,
                                salesPage = res.value.page,
                                isLoadingMoreSales = false,
                                salesError = null,
                            ),
                        )
                    }
                }
                is AppResult.Failure -> {
                    if (capturedGen != accountRequestGeneration) return@launch
                    _messages.trySend(res.error.message)
                    localState.update { cur ->
                        val curAcc = cur.selectedAccount?.takeIf { it.detail.id == customerId } ?: return@update cur
                        cur.copy(selectedAccount = curAcc.copy(isLoadingMoreSales = false))
                    }
                }
            }
        }
    }

    private fun isSafeToEditAfterUdhaariRejection(error: ApiError): Boolean =
        error.isDefinitivePreCommitRejection()
            || error.code == "duplicate_customer_phone"
            || error.httpStatus == 403

    fun loadMoreUdhaari(customerId: String) {
        val acc = localState.value.selectedAccount?.takeIf { it.detail.id == customerId } ?: return
        if (acc.isLoadingMoreUdhaari || acc.udhaari.size >= acc.udhaariTotalCount) return
        val capturedGen = accountRequestGeneration
        val nextPage = acc.udhaariPage + 1
        viewModelScope.launch {
            localState.update { cur ->
                val curAcc = cur.selectedAccount?.takeIf { it.detail.id == customerId } ?: return@update cur
                cur.copy(selectedAccount = curAcc.copy(isLoadingMoreUdhaari = true))
            }
            when (val res = customerRepository.getCustomerUdhaariPage(customerId, page = nextPage, pageSize = 50)) {
                is AppResult.Success -> {
                    if (capturedGen != accountRequestGeneration) return@launch
                    localState.update { cur ->
                        val curAcc = cur.selectedAccount?.takeIf { it.detail.id == customerId } ?: return@update cur
                        val existingIds = curAcc.udhaari.mapNotNull { it.id }.toSet()
                        val merged = curAcc.udhaari + res.value.items.filter { it.id !in existingIds }
                        cur.copy(
                            selectedAccount = curAcc.copy(
                                udhaari = merged,
                                udhaariTotalCount = res.value.totalCount,
                                udhaariPage = res.value.page,
                                isLoadingMoreUdhaari = false,
                                udhaariError = null,
                            ),
                        )
                    }
                }
                is AppResult.Failure -> {
                    if (capturedGen != accountRequestGeneration) return@launch
                    _messages.trySend(res.error.message)
                    localState.update { cur ->
                        val curAcc = cur.selectedAccount?.takeIf { it.detail.id == customerId } ?: return@update cur
                        cur.copy(selectedAccount = curAcc.copy(isLoadingMoreUdhaari = false))
                    }
                }
            }
        }
    }

    fun loadMoreAccountPayments(customerId: String) {
        val acc = localState.value.selectedAccount?.takeIf { it.detail.id == customerId } ?: return
        val overview = acc.accountPaymentsOverview ?: return
        val loadedItems = overview.payments?.items.orEmpty()
        val total = overview.payments?.totalCount ?: loadedItems.size
        if (acc.isLoadingMorePayments || loadedItems.size >= total) return
        val capturedGen = accountRequestGeneration
        val nextPage = acc.accountPaymentsPage + 1
        viewModelScope.launch {
            localState.update { cur ->
                val curAcc = cur.selectedAccount?.takeIf { it.detail.id == customerId } ?: return@update cur
                cur.copy(selectedAccount = curAcc.copy(isLoadingMorePayments = true))
            }
            when (val res = customerRepository.getCustomerAccountPayments(customerId, page = nextPage, pageSize = 50)) {
                is AppResult.Success -> {
                    if (capturedGen != accountRequestGeneration) return@launch
                    localState.update { cur ->
                        val curAcc = cur.selectedAccount?.takeIf { it.detail.id == customerId } ?: return@update cur
                        val prevOverview = curAcc.accountPaymentsOverview ?: res.value
                        val prevItems = prevOverview.payments?.items.orEmpty()
                        val existingIds = prevItems.mapNotNull { it.id }.toSet()
                        val nextPageObj = res.value.payments
                        val mergedItems = prevItems + nextPageObj?.items.orEmpty().filter { it.id !in existingIds }
                        cur.copy(
                            selectedAccount = curAcc.copy(
                                accountPaymentsOverview = res.value.copy(
                                    payments = (nextPageObj ?: prevOverview.payments)?.copy(items = mergedItems),
                                ),
                                accountPaymentsPage = nextPage,
                                isLoadingMorePayments = false,
                                accountPaymentsError = null,
                            ),
                        )
                    }
                }
                is AppResult.Failure -> {
                    if (capturedGen != accountRequestGeneration) return@launch
                    _messages.trySend(res.error.message)
                    localState.update { cur ->
                        val curAcc = cur.selectedAccount?.takeIf { it.detail.id == customerId } ?: return@update cur
                        cur.copy(selectedAccount = curAcc.copy(isLoadingMorePayments = false))
                    }
                }
            }
        }
    }

    fun openAddUdhaariDialog(customerId: String? = null, customerName: String? = null) {
        val pending = unresolvedUdhaariAttempt
        localState.update {
            it.copy(
                udhaariForm = pending?.formSnapshot?.copy(isSubmitting = false, isLockedForRetry = true)
                    ?: UdhaariFormState(
                        isNewCustomer = false,
                        selectedCustomerId = customerId,
                        selectedCustomerName = customerName,
                        idempotencyKey = UUID.randomUUID(),
                    ),
            )
        }
        if (networkMonitor.isOnline.value) {
            loadPaymentAccounts()
        }
    }

    private fun loadPaymentAccounts() {
        val activeBranchId = authRepository.session.value?.activeBranchId
        viewModelScope.launch {
            when (val res = cashRepository.getAccounts(branchId = null, headerBranchId = activeBranchId, includeInactive = false)) {
                is AppResult.Success -> {
                    localState.update { cur ->
                        val form = cur.udhaariForm
                        val defaultAcct = if (form != null && form.udhaariType == CustomerUdhaariTypes.CASH_GIVEN && form.paymentAccountId.isNullOrBlank()) {
                            filterAccountsForUdhaariMode(res.value, form.paymentMode, activeBranchId).firstOrNull()?.id
                        } else {
                            form?.paymentAccountId
                        }
                        cur.copy(
                            paymentAccounts = res.value,
                            udhaariForm = form?.copy(paymentAccountId = defaultAcct),
                        )
                    }
                }
                is AppResult.Failure -> Unit
            }
        }
    }

    fun updateUdhaariForm(updated: UdhaariFormState) {
        localState.update { cur ->
            val prev = cur.udhaariForm
            if (prev?.isLockedForRetry == true || unresolvedUdhaariAttempt != null) return@update cur
            val payloadChanged = prev != null && (
                prev.isNewCustomer != updated.isNewCustomer ||
                    prev.selectedCustomerId != updated.selectedCustomerId ||
                    prev.newName.trim() != updated.newName.trim() ||
                    prev.newPhone.trim() != updated.newPhone.trim() ||
                    prev.newAddress.trim() != updated.newAddress.trim() ||
                    prev.newLabelsText.trim() != updated.newLabelsText.trim() ||
                    prev.newGstin.trim() != updated.newGstin.trim() ||
                    prev.udhaariType != updated.udhaariType ||
                    prev.amountText.trim() != updated.amountText.trim() ||
                    prev.entryDate.trim() != updated.entryDate.trim() ||
                    prev.dueDate.trim() != updated.dueDate.trim() ||
                    prev.notes.trim() != updated.notes.trim() ||
                    prev.reference.trim() != updated.reference.trim() ||
                    prev.paymentMode != updated.paymentMode ||
                    prev.paymentAccountId != updated.paymentAccountId
                )
            cur.copy(
                udhaariForm = if (payloadChanged) {
                    updated.copy(idempotencyKey = UUID.randomUUID(), confirmDuplicatePhone = false)
                } else {
                    updated
                },
            )
        }
    }

    fun useExistingCustomerForUdhaari(match: DuplicatePhoneMatch) {
        localState.update { cur ->
            val form = cur.udhaariForm ?: return@update cur
            if (form.isLockedForRetry || unresolvedUdhaariAttempt != null) return@update cur
            cur.copy(
                udhaariForm = form.copy(
                    isNewCustomer = false,
                    selectedCustomerId = match.customerId,
                    selectedCustomerName = match.name,
                    duplicateMatches = emptyList(),
                    confirmDuplicatePhone = false,
                    idempotencyKey = UUID.randomUUID(),
                    error = null,
                ),
            )
        }
    }

    fun closeAddUdhaariDialog() {
        localState.update { it.copy(udhaariForm = null) }
    }

    fun submitUdhaari(confirmDuplicate: Boolean = false) {
        val form = localState.value.udhaariForm ?: return
        if (form.isSubmitting) return
        if (!networkMonitor.isOnline.value) {
            localState.update {
                it.copy(
                    udhaariForm = form.copy(
                        error = ApiError(
                            code = "offline",
                            message = "Creating standalone udhaari is online-only. Connect to the internet and try again.",
                        ),
                    ),
                )
            }
            return
        }

        val retryAttempt = unresolvedUdhaariAttempt
        val request: CreateCustomerUdhaariRequest
        val requestKey: UUID
        val requestHeaderBranchId: String?
        val submittingSnapshot: UdhaariFormState

        if (retryAttempt != null) {
            request = retryAttempt.request
            requestKey = retryAttempt.idempotencyKey
            requestHeaderBranchId = retryAttempt.headerBranchId
            submittingSnapshot = retryAttempt.formSnapshot.copy(isSubmitting = true, isLockedForRetry = true, error = null)
        } else {
            val amount = parsePositivePaymentAmount(form.amountText)
            val trimmedNotes = form.notes.trim()
            val trimmedEntryDate = form.entryDate.trim()
            val trimmedDueDate = form.dueDate.trim().takeIf { it.isNotEmpty() }

            val validationError: String? = when {
                !form.isNewCustomer && form.selectedCustomerId.isNullOrBlank() -> "Select an existing customer or switch to New Customer."
                form.isNewCustomer && form.newName.isBlank() -> "Customer name is required."
                amount == null -> "Enter a valid positive amount (up to 2 decimal places)."
                !PaymentReminderHelper.isValidIsoDate(trimmedEntryDate) -> "Enter entry date in YYYY-MM-DD format."
                trimmedDueDate != null && !PaymentReminderHelper.isValidIsoDate(trimmedDueDate) -> "Enter due date in YYYY-MM-DD format."
                trimmedDueDate != null && trimmedDueDate < trimmedEntryDate -> "Due date cannot be earlier than entry date."
                trimmedNotes.isEmpty() -> "Notes / reason is required."
                form.udhaariType == CustomerUdhaariTypes.CASH_GIVEN && form.paymentAccountId.isNullOrBlank() ->
                    "Select a payment account for Cash Given udhaari."
                else -> null
            }

            if (validationError != null) {
                localState.update {
                    it.copy(udhaariForm = form.copy(error = ApiError(code = "validation_error", message = validationError)))
                }
                return
            }

            val labels = form.newLabelsText
                .split(',')
                .map { it.trim() }
                .filter { it.isNotEmpty() }
                .ifEmpty { null }

            request = CreateCustomerUdhaariRequest(
                udhaariType = form.udhaariType,
                amount = amount,
                notes = trimmedNotes,
                customerId = if (form.isNewCustomer) null else form.selectedCustomerId,
                newCustomer = if (form.isNewCustomer) {
                    CreateCustomerUdhaariRequestNewCustomer(
                        name = form.newName.trim(),
                        phone = form.newPhone.trim().takeIf { it.isNotEmpty() },
                        gstin = form.newGstin.trim().takeIf { it.isNotEmpty() },
                        address = form.newAddress.trim().takeIf { it.isNotEmpty() },
                        labels = labels,
                    )
                } else {
                    null
                },
                branchId = authRepository.session.value?.activeBranchId,
                entryDate = trimmedEntryDate,
                dueDate = trimmedDueDate,
                reference = form.reference.trim().takeIf { it.isNotEmpty() },
                paymentMode = if (form.udhaariType == CustomerUdhaariTypes.CASH_GIVEN) form.paymentMode else null,
                paymentAccountId = if (form.udhaariType == CustomerUdhaariTypes.CASH_GIVEN) form.paymentAccountId else null,
                confirmDuplicatePhone = confirmDuplicate || form.confirmDuplicatePhone,
            )

            requestKey = if (confirmDuplicate && !form.confirmDuplicatePhone) UUID.randomUUID() else form.idempotencyKey
            requestHeaderBranchId = authRepository.session.value?.activeBranchId
            submittingSnapshot = form.copy(
                isSubmitting = true,
                confirmDuplicatePhone = confirmDuplicate || form.confirmDuplicatePhone,
                idempotencyKey = requestKey,
                isLockedForRetry = false,
                error = null,
            )
            unresolvedUdhaariAttempt = UnresolvedUdhaariAttempt(
                request = request,
                idempotencyKey = requestKey,
                headerBranchId = requestHeaderBranchId,
                formSnapshot = submittingSnapshot.copy(isSubmitting = false, isLockedForRetry = true),
            )
        }

        val submitDetailGen = accountRequestGeneration
        val submitSelectedId = localState.value.selectedAccount?.detail?.id
        viewModelScope.launch {
            localState.update { it.copy(udhaariForm = submittingSnapshot) }
            when (
                val res = customerRepository.createUdhaari(
                    request = request,
                    idempotencyKey = requestKey,
                    headerBranchId = requestHeaderBranchId,
                    pinBranchHeader = true,
                )
            ) {
                is AppResult.Success -> {
                    unresolvedUdhaariAttempt = null
                    val outcome = res.value
                    if (outcome.status.equals(CustomerUdhaariStatuses.PENDING_APPROVAL, ignoreCase = true)) {
                        val ref = outcome.approvalRequestId?.take(8).orEmpty()
                        val msg = outcome.message ?: "Submitted for owner approval ($ref). No balance or cash posted yet."
                        _messages.trySend(msg)
                        localState.update { cur ->
                            cur.copy(
                                udhaariForm = cur.udhaariForm?.copy(
                                    isSubmitting = false,
                                    isLockedForRetry = false,
                                    duplicateMatches = emptyList(),
                                    pendingApprovalMessage = msg,
                                    error = null,
                                ),
                            )
                        }
                    } else {
                        val warningMsg = outcome.creditLimitWarning?.message
                        val udhaariNumber = outcome.udhaari?.udhaariNumber.orEmpty()
                        _messages.trySend(
                            if (warningMsg != null) "Udhaari $udhaariNumber recorded. Warning: $warningMsg"
                            else "Udhaari $udhaariNumber recorded.",
                        )
                        val targetCustomerId = outcome.udhaari?.customerId ?: request.customerId
                        localState.update { it.copy(udhaariForm = null) }
                        syncCustomersSafely()
                        if (!targetCustomerId.isNullOrBlank()
                            && submitDetailGen == accountRequestGeneration
                            && submitSelectedId == targetCustomerId
                            && localState.value.selectedAccount?.detail?.id == targetCustomerId
                        ) {
                            val refreshGen = ++accountRequestGeneration
                            localState.update { it.copy(isLoadingAccount = true) }
                            loadCustomerAccountIntoState(targetCustomerId, refreshGen, isPostPaymentRefresh = true)
                        }
                    }
                }
                is AppResult.Failure -> {
                    val safeToEdit = isSafeToEditAfterUdhaariRejection(res.error)
                    if (safeToEdit) {
                        unresolvedUdhaariAttempt = null
                    }
                    val matches = parseDuplicatePhoneMatches(res.error)
                    val updatedSnapshot = submittingSnapshot.copy(
                        isSubmitting = false,
                        isLockedForRetry = !safeToEdit,
                        duplicateMatches = matches,
                        error = res.error,
                    )
                    if (!safeToEdit) {
                        unresolvedUdhaariAttempt = UnresolvedUdhaariAttempt(request, requestKey, requestHeaderBranchId, updatedSnapshot)
                    }
                    localState.update { cur ->
                        cur.copy(
                            udhaariForm = cur.udhaariForm?.let { updatedSnapshot },
                        )
                    }
                }
            }
        }
    }

    fun openReverseUdhaariDialog(udhaari: CustomerUdhaariDto) {
        localState.update {
            it.copy(
                reverseUdhaariDialog = ReverseUdhaariDialogState(
                    udhaari = udhaari,
                    idempotencyKey = UUID.randomUUID(),
                ),
            )
        }
    }

    fun updateReverseUdhaariReason(reason: String) {
        localState.update { cur ->
            val dialog = cur.reverseUdhaariDialog ?: return@update cur
            if (dialog.isLockedForRetry) return@update cur
            val changed = dialog.reason.trim() != reason.trim()
            cur.copy(
                reverseUdhaariDialog = dialog.copy(
                    reason = reason,
                    idempotencyKey = if (changed) UUID.randomUUID() else dialog.idempotencyKey,
                    error = null,
                ),
            )
        }
    }

    fun closeReverseUdhaariDialog() {
        localState.update { it.copy(reverseUdhaariDialog = null) }
    }

    fun confirmReverseUdhaari() {
        val dialog = localState.value.reverseUdhaariDialog ?: return
        if (dialog.isSubmitting) return
        val udhaariId = dialog.udhaari.id ?: return
        val customerId = dialog.udhaari.customerId
        if (!networkMonitor.isOnline.value) {
            localState.update {
                it.copy(
                    reverseUdhaariDialog = dialog.copy(
                        error = ApiError("offline", "Reversing udhaari is online-only."),
                    ),
                )
            }
            return
        }
        val reason = dialog.lockedReason ?: dialog.reason.trim()
        if (reason.isEmpty()) {
            localState.update {
                it.copy(
                    reverseUdhaariDialog = dialog.copy(
                        error = ApiError("validation_error", "Reversal reason is required."),
                    ),
                )
            }
            return
        }
        val submitDetailGen = accountRequestGeneration
        val submitSelectedId = localState.value.selectedAccount?.detail?.id
        viewModelScope.launch {
            localState.update {
                it.copy(
                    reverseUdhaariDialog = dialog.copy(
                        isSubmitting = true,
                        lockedReason = reason,
                        error = null,
                    ),
                )
            }
            when (val res = customerRepository.reverseUdhaari(udhaariId, reason, dialog.idempotencyKey)) {
                is AppResult.Success -> {
                    _messages.trySend("Udhaari ${dialog.udhaari.udhaariNumber.orEmpty()} reversed.")
                    localState.update { it.copy(reverseUdhaariDialog = null) }
                    syncCustomersSafely()
                    if (!customerId.isNullOrBlank()
                        && submitDetailGen == accountRequestGeneration
                        && submitSelectedId == customerId
                        && localState.value.selectedAccount?.detail?.id == customerId
                    ) {
                        val refreshGen = ++accountRequestGeneration
                        localState.update { it.copy(isLoadingAccount = true) }
                        loadCustomerAccountIntoState(customerId, refreshGen, isPostPaymentRefresh = true)
                    }
                }
                is AppResult.Failure -> {
                    val safeToEdit = isSafeToEditAfterUdhaariRejection(res.error)
                    localState.update { cur ->
                        cur.copy(
                            reverseUdhaariDialog = cur.reverseUdhaariDialog?.copy(
                                isSubmitting = false,
                                isLockedForRetry = !safeToEdit,
                                lockedReason = if (safeToEdit) null else reason,
                                error = res.error,
                            ),
                        )
                    }
                }
            }
        }
    }

    fun openAllocatePaymentDialog(paymentId: String, remainingUnallocated: java.math.BigDecimal) {
        localState.update {
            it.copy(
                allocatePaymentDialog = AllocatePaymentDialogState(
                    paymentId = paymentId,
                    remainingUnallocated = remainingUnallocated,
                    idempotencyKey = UUID.randomUUID(),
                ),
            )
        }
    }

    fun closeAllocatePaymentDialog() {
        localState.update { it.copy(allocatePaymentDialog = null) }
    }

    fun submitManualAllocation(customerId: String, lines: List<PaymentAllocationLineInput>) {
        val dialog = localState.value.allocatePaymentDialog ?: return
        if (dialog.isSubmitting) return
        val effectiveLines = dialog.lockedAllocations ?: lines
        if (effectiveLines.isEmpty()) {
            localState.update {
                it.copy(
                    allocatePaymentDialog = dialog.copy(
                        error = ApiError("validation_error", "Enter at least one positive allocation amount."),
                    ),
                )
            }
            return
        }
        val submitDetailGen = accountRequestGeneration
        val submitSelectedId = localState.value.selectedAccount?.detail?.id
        viewModelScope.launch {
            localState.update {
                it.copy(
                    allocatePaymentDialog = dialog.copy(
                        isSubmitting = true,
                        lockedAllocations = effectiveLines,
                        error = null,
                    ),
                )
            }
            when (
                val res = customerRepository.allocateCustomerPayment(
                    customerId = customerId,
                    paymentId = dialog.paymentId,
                    allocations = effectiveLines,
                    idempotencyKey = dialog.idempotencyKey,
                )
            ) {
                is AppResult.Success -> {
                    _messages.trySend("Allocated ₹${res.value.allocatedAmount?.toPlainString() ?: "0.00"}.")
                    localState.update { it.copy(allocatePaymentDialog = null) }
                    if (submitDetailGen == accountRequestGeneration
                        && submitSelectedId == customerId
                        && localState.value.selectedAccount?.detail?.id == customerId
                    ) {
                        val refreshGen = ++accountRequestGeneration
                        localState.update { it.copy(isLoadingAccount = true) }
                        loadCustomerAccountIntoState(customerId, refreshGen, isPostPaymentRefresh = true)
                    }
                }
                is AppResult.Failure -> {
                    val safeToEdit = isSafeToEditAfterUdhaariRejection(res.error)
                    localState.update { cur ->
                        cur.copy(
                            allocatePaymentDialog = cur.allocatePaymentDialog?.copy(
                                isSubmitting = false,
                                isLockedForRetry = !safeToEdit,
                                lockedAllocations = if (safeToEdit) null else effectiveLines,
                                idempotencyKey = if (safeToEdit) UUID.randomUUID() else dialog.idempotencyKey,
                                error = res.error,
                            ),
                        )
                    }
                }
            }
        }
    }

    fun allocatePaymentFifo(customerId: String, paymentId: String) {
        val submitDetailGen = accountRequestGeneration
        val submitSelectedId = localState.value.selectedAccount?.detail?.id
        val attemptKey = "$customerId:$paymentId"
        val attempt = unresolvedSingleFifoAttempts.getOrPut(attemptKey) {
            FifoAttempt(
                idempotencyKey = UUID.randomUUID(),
                headerBranchId = authRepository.session.value?.activeBranchId,
            )
        }
        viewModelScope.launch {
            when (
                val res = customerRepository.allocateCustomerPaymentFifo(
                    customerId = customerId,
                    paymentId = paymentId,
                    idempotencyKey = attempt.idempotencyKey,
                    headerBranchId = attempt.headerBranchId,
                    pinBranchHeader = true,
                )
            ) {
                is AppResult.Success -> {
                    unresolvedSingleFifoAttempts.remove(attemptKey)
                    _messages.trySend("FIFO allocated ₹${res.value.allocatedAmount?.toPlainString() ?: "0.00"}.")
                    if (submitDetailGen == accountRequestGeneration
                        && submitSelectedId == customerId
                        && localState.value.selectedAccount?.detail?.id == customerId
                    ) {
                        val refreshGen = ++accountRequestGeneration
                        localState.update { it.copy(isLoadingAccount = true) }
                        loadCustomerAccountIntoState(customerId, refreshGen, isPostPaymentRefresh = true)
                    }
                }
                is AppResult.Failure -> {
                    if (isSafeToEditAfterUdhaariRejection(res.error)) {
                        unresolvedSingleFifoAttempts.remove(attemptKey)
                    }
                    _messages.trySend(res.error.message)
                }
            }
        }
    }

    fun allocateAllPaymentsFifo(customerId: String) {
        val submitDetailGen = accountRequestGeneration
        val submitSelectedId = localState.value.selectedAccount?.detail?.id
        val attempt = unresolvedAllFifoAttempts.getOrPut(customerId) {
            FifoAttempt(
                idempotencyKey = UUID.randomUUID(),
                headerBranchId = authRepository.session.value?.activeBranchId,
            )
        }
        viewModelScope.launch {
            when (
                val res = customerRepository.allocateAllCustomerPaymentsFifo(
                    customerId = customerId,
                    idempotencyKey = attempt.idempotencyKey,
                    headerBranchId = attempt.headerBranchId,
                    pinBranchHeader = true,
                )
            ) {
                is AppResult.Success -> {
                    unresolvedAllFifoAttempts.remove(customerId)
                    _messages.trySend("FIFO allocated ₹${res.value.totalAllocatedAmount?.toPlainString() ?: "0.00"}.")
                    if (submitDetailGen == accountRequestGeneration
                        && submitSelectedId == customerId
                        && localState.value.selectedAccount?.detail?.id == customerId
                    ) {
                        val refreshGen = ++accountRequestGeneration
                        localState.update { it.copy(isLoadingAccount = true) }
                        loadCustomerAccountIntoState(customerId, refreshGen, isPostPaymentRefresh = true)
                    }
                }
                is AppResult.Failure -> {
                    if (isSafeToEditAfterUdhaariRejection(res.error)) {
                        unresolvedAllFifoAttempts.remove(customerId)
                    }
                    _messages.trySend(res.error.message)
                }
            }
        }
    }

    @androidx.annotation.VisibleForTesting
    internal fun isSubmittingPaymentForTest(): Boolean = localState.value.isSubmittingPayment
}
