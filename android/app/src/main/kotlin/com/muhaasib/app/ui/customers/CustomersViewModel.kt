package com.muhaasib.app.ui.customers

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.CreditBalanceDto
import com.muhaasib.app.api.generated.models.CustomerDetailDto
import com.muhaasib.app.api.generated.models.CustomerLedgerEntryDto
import com.muhaasib.app.api.generated.models.SaleSummaryDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.data.local.CustomerCacheEntity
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
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import javax.inject.Inject

data class CustomerAccountView(
    val detail: CustomerDetailDto,
    val creditBalance: CreditBalanceDto?,
    val sales: List<SaleSummaryDto>,
    val ledger: List<CustomerLedgerEntryDto>,
    val balanceError: ApiError? = null,
    val salesError: ApiError? = null,
    val ledgerError: ApiError? = null,
    val requiresBalanceRefresh: Boolean = false,
    val accountRefreshError: ApiError? = null,
)

data class CustomersUiState(
    val isOnline: Boolean = true,
    val isSyncing: Boolean = false,
    val searchQuery: String = "",
    val customers: List<CustomerCacheEntity> = emptyList(),
    val lastSyncedMs: Long? = null,
    val selectedAccount: CustomerAccountView? = null,
    val isLoadingAccount: Boolean = false,
    val isSubmittingPayment: Boolean = false,
    val pendingPayments: Map<String, PendingPaymentDraft> = emptyMap(),
    val listRefreshError: ApiError? = null,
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
    networkMonitor: NetworkMonitor,
) : ViewModel() {

    private val searchQuery = MutableStateFlow("")
    private val localState = MutableStateFlow(LocalCustomerUiState())
    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()
    private var accountRequestGeneration: Long = 0L

    private data class LocalCustomerUiState(
        val isSyncing: Boolean = false,
        val isLoadingAccount: Boolean = false,
        val isSubmittingPayment: Boolean = false,
        val selectedAccount: CustomerAccountView? = null,
        val listRefreshError: ApiError? = null,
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
            customers = customers,
            lastSyncedMs = syncMeta?.lastSyncedAtEpochMs,
            selectedAccount = local.selectedAccount,
            isLoadingAccount = local.isLoadingAccount,
            isSubmittingPayment = local.isSubmittingPayment,
            pendingPayments = pendingPayments,
            listRefreshError = local.listRefreshError,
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
    }

    fun syncCustomers() {
        viewModelScope.launch {
            localState.update { it.copy(isSyncing = true, error = null, listRefreshError = null) }
            when (val res = customerRepository.syncCustomers()) {
                is AppResult.Success -> localState.update { it.copy(isSyncing = false) }
                is AppResult.Failure -> localState.update { it.copy(isSyncing = false, error = res.error) }
            }
        }
    }

    fun createCustomer(name: String, phone: String?, gstin: String?) {
        if (name.isBlank()) {
            localState.update {
                it.copy(error = ApiError(code = "validation_error", message = "Customer name is required."))
            }
            return
        }
        viewModelScope.launch {
            localState.update { it.copy(isSyncing = true, error = null, listRefreshError = null) }
            when (val res = customerRepository.createCustomer(name, phone, gstin)) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(
                            isSyncing = false,
                            listRefreshError = res.value.refreshError,
                        )
                    }
                    _messages.trySend("Customer created.")
                }
                is AppResult.Failure -> localState.update { it.copy(isSyncing = false, error = res.error) }
            }
        }
    }

    fun openCustomerAccount(customerId: String) {
        if (localState.value.isSubmittingPayment && localState.value.selectedAccount?.detail?.id == customerId) return
        paymentCoordinator.refreshExpiry()
        val requestGen = ++accountRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingAccount = true, error = null) }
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
                            balanceError = (balanceRes as? AppResult.Failure)?.error,
                            salesError = (salesRes as? AppResult.Failure)?.error,
                            ledgerError = (ledgerRes as? AppResult.Failure)?.error,
                            requiresBalanceRefresh = mustKeepStaleLock,
                            accountRefreshError = refreshError,
                        ),
                    )
                }
            }
        }
    }

    fun recordBillPayment(customerId: String, saleId: String, amountText: String, paymentMode: String) {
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
        val submitDetailGen = accountRequestGeneration
        val invoiceLabel = localState.value.selectedAccount?.sales
            ?.firstOrNull { it.id == saleId }
            ?.invoiceNumber
            ?.takeIf { it.isNotBlank() }
            ?: saleId
        val attempt = when (val acq = paymentCoordinator.acquireAttempt(saleId, amount, paymentMode)) {
            is AttemptAcquisition.Acquired -> acq.attempt
            else -> {
                val err = acq.toBlockingApiError()!!
                if (submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId) {
                    localState.update { it.copy(paymentDialogError = err) }
                } else {
                    _messages.trySend("Payment for $invoiceLabel cannot proceed: ${err.message}")
                }
                return
            }
        }
        viewModelScope.launch {
            localState.update {
                it.copy(
                    isSubmittingPayment = true,
                    paymentDialogError = null,
                    error = null,
                )
            }
            val res = posAndSalesRepository.recordBillPayment(
                saleId = saleId,
                amount = amount,
                paymentMode = paymentMode,
                idempotencyKey = attempt.idempotencyKey,
                branchId = attempt.branchId,
            )
            when (res) {
                is AppResult.Success -> {
                    paymentCoordinator.markSucceeded(attempt.sessionGeneration, saleId, attempt.idempotencyKey)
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
                    val listSyncRes = customerRepository.syncCustomers()
                    val listRefreshErr = (listSyncRes as? AppResult.Failure)?.error
                    if (listRefreshErr != null) {
                        localState.update { it.copy(listRefreshError = listRefreshErr) }
                    }
                    val shouldRefreshOpenAccount =
                        submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId
                    if (shouldRefreshOpenAccount) {
                        val refreshGen = ++accountRequestGeneration
                        localState.update { it.copy(isLoadingAccount = true) }
                        loadCustomerAccountIntoState(customerId, refreshGen, isPostPaymentRefresh = true)
                    }
                    localState.update { it.copy(isSubmittingPayment = false) }
                }
                is AppResult.Failure -> {
                    paymentCoordinator.markFailedOrUncertain(
                        expectedGeneration = attempt.sessionGeneration,
                        saleId = saleId,
                        idempotencyKey = attempt.idempotencyKey,
                        isDefinitivePreCommitRejection = res.error.isDefinitivePreCommitRejection(),
                    )
                    val stillOnSameDetail =
                        submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId
                    if (stillOnSameDetail) {
                        localState.update {
                            it.copy(
                                isSubmittingPayment = false,
                                paymentDialogError = res.error,
                            )
                        }
                    } else {
                        localState.update { it.copy(isSubmittingPayment = false) }
                        _messages.trySend("Payment for $invoiceLabel failed: ${res.error.message}")
                    }
                }
            }
        }
    }

    fun reconcilePendingPayment(customerId: String, saleId: String) {
        if (localState.value.isSubmittingPayment) return
        val target = when (val start = paymentCoordinator.beginReconciliation(saleId)) {
            is ReconciliationStartResult.Ready -> start.target
            ReconciliationStartResult.InFlightElsewhere -> {
                localState.update {
                    it.copy(paymentDialogError = AttemptAcquisition.InFlightElsewhere(PendingPaymentDraft(saleId, "", "")).toBlockingApiError())
                }
                return
            }
            ReconciliationStartResult.NotFound -> return
        }
        val submitDetailGen = accountRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isSubmittingPayment = true, paymentDialogError = null) }
            when (val detailRes = posAndSalesRepository.getSaleDetail(saleId)) {
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmittingPayment = false, paymentDialogError = detailRes.error) }
                }
                is AppResult.Success -> {
                    val found = detailRes.value.payments.orEmpty().any { it.operationId == target.idempotencyKey }
                    val outcome = paymentCoordinator.applyReconciliationResult(
                        expectedGeneration = target.sessionGeneration,
                        saleId = saleId,
                        idempotencyKey = target.idempotencyKey,
                        foundOnServer = found,
                    )
                    when (outcome) {
                        ReconciliationOutcome.CONFIRMED_ON_SERVER -> {
                            _messages.trySend("Confirmed: original payment was already recorded on the server.")
                            val listSyncRes = customerRepository.syncCustomers()
                            (listSyncRes as? AppResult.Failure)?.let { fail ->
                                localState.update { it.copy(listRefreshError = fail.error) }
                            }
                            if (submitDetailGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId) {
                                val refreshGen = ++accountRequestGeneration
                                localState.update {
                                    it.copy(
                                        isLoadingAccount = true,
                                        lastPaymentSuccessSeq = it.lastPaymentSuccessSeq + 1L,
                                        lastPaymentSuccessSaleId = saleId,
                                    )
                                }
                                loadCustomerAccountIntoState(customerId, refreshGen, isPostPaymentRefresh = true)
                            }
                            localState.update { it.copy(isSubmittingPayment = false, paymentDialogError = null) }
                        }
                        ReconciliationOutcome.EXPIRED_AND_CLEARED -> {
                            _messages.trySend("Server check confirmed the expired attempt was not recorded; cleared for new payment.")
                            localState.update { it.copy(isSubmittingPayment = false, paymentDialogError = null) }
                        }
                        ReconciliationOutcome.RECONCILED_NOT_RECORDED -> {
                            _messages.trySend("Server check found no recorded payment for this key. You may retry or discard.")
                            localState.update { it.copy(isSubmittingPayment = false, paymentDialogError = null) }
                        }
                        ReconciliationOutcome.STALE -> {
                            localState.update { it.copy(isSubmittingPayment = false) }
                        }
                    }
                }
            }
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

    fun dismissPaymentDialogError() {
        localState.update { it.copy(paymentDialogError = null) }
    }

    fun dismissListRefreshError() {
        localState.update { it.copy(listRefreshError = null) }
    }

    fun dismissError() {
        localState.update { it.copy(error = null) }
    }
}
