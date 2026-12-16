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
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.PosAndSalesRepository
import com.muhaasib.app.ui.components.PendingPaymentDraft
import com.muhaasib.app.ui.components.PendingPaymentKeyTracker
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
    val pendingPayment: PendingPaymentDraft? = null,
    val error: ApiError? = null,
)

@OptIn(ExperimentalCoroutinesApi::class)
@HiltViewModel
class CustomersViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val customerRepository: CustomerRepository,
    private val posAndSalesRepository: PosAndSalesRepository,
    networkMonitor: NetworkMonitor,
) : ViewModel() {

    private val searchQuery = MutableStateFlow("")
    private val localState = MutableStateFlow(LocalCustomerUiState())
    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()
    private val paymentKeyTracker = PendingPaymentKeyTracker()
    private var accountRequestGeneration: Long = 0L

    private data class LocalCustomerUiState(
        val isSyncing: Boolean = false,
        val isLoadingAccount: Boolean = false,
        val isSubmittingPayment: Boolean = false,
        val pendingPayment: PendingPaymentDraft? = null,
        val selectedAccount: CustomerAccountView? = null,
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
        localState,
    ) { isOnline, q, customers, syncMeta, local ->
        CustomersUiState(
            isOnline = isOnline,
            isSyncing = local.isSyncing,
            searchQuery = q,
            customers = customers,
            lastSyncedMs = syncMeta?.lastSyncedAtEpochMs,
            selectedAccount = local.selectedAccount,
            isLoadingAccount = local.isLoadingAccount,
            isSubmittingPayment = local.isSubmittingPayment,
            pendingPayment = local.pendingPayment,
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
            localState.update { it.copy(isSyncing = true, error = null) }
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
            localState.update { it.copy(isSyncing = true, error = null) }
            when (val res = customerRepository.createCustomer(name, phone, gstin)) {
                is AppResult.Success -> {
                    localState.update { it.copy(isSyncing = false) }
                    _messages.trySend("Customer created.")
                }
                is AppResult.Failure -> localState.update { it.copy(isSyncing = false, error = res.error) }
            }
        }
    }

    fun openCustomerAccount(customerId: String) {
        val requestGen = ++accountRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingAccount = true, error = null) }
            when (val detailRes = customerRepository.getCustomerDetail(customerId)) {
                is AppResult.Failure -> {
                    if (requestGen == accountRequestGeneration) {
                        localState.update { it.copy(isLoadingAccount = false, error = detailRes.error) }
                    }
                }
                is AppResult.Success -> {
                    val balanceRes = customerRepository.getCreditBalance(customerId)
                    val salesRes = customerRepository.getCustomerSales(customerId)
                    val activeBranchId = authRepository.session.value?.activeBranchId
                    val ledgerRes = customerRepository.getCustomerLedger(customerId, activeBranchId)
                    if (requestGen != accountRequestGeneration) {
                        return@launch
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
                            ),
                        )
                    }
                }
            }
        }
    }

    fun recordBillPayment(customerId: String, saleId: String, amountText: String, paymentMode: String) {
        if (localState.value.isSubmittingPayment) return
        val amount = parsePositivePaymentAmount(amountText)
        if (amount == null) {
            localState.update {
                it.copy(error = ApiError(code = "validation_error", message = "Enter a valid positive payment amount."))
            }
            return
        }
        val attempt = paymentKeyTracker.acquireAttempt(saleId, amount, paymentMode, amountText)
        val openGen = accountRequestGeneration
        viewModelScope.launch {
            localState.update {
                it.copy(
                    isSubmittingPayment = true,
                    isLoadingAccount = true,
                    pendingPayment = attempt.draft,
                    error = null,
                )
            }
            val res = posAndSalesRepository.recordBillPayment(
                saleId = saleId,
                amount = amount,
                paymentMode = paymentMode,
                idempotencyKey = attempt.idempotencyKey,
            )
            when (res) {
                is AppResult.Success -> {
                    paymentKeyTracker.markSucceeded()
                    localState.update {
                        it.copy(
                            isSubmittingPayment = false,
                            isLoadingAccount = false,
                            pendingPayment = null,
                        )
                    }
                    _messages.trySend("Payment recorded. Remaining due: ₹${res.value.newBalance?.toPlainString() ?: "0.00"}")
                    customerRepository.syncCustomers()
                    if (openGen == accountRequestGeneration && localState.value.selectedAccount?.detail?.id == customerId) {
                        openCustomerAccount(customerId)
                    }
                }
                is AppResult.Failure -> {
                    localState.update {
                        it.copy(
                            isSubmittingPayment = false,
                            isLoadingAccount = false,
                            pendingPayment = attempt.draft,
                            error = res.error,
                        )
                    }
                }
            }
        }
    }

    fun closeCustomerAccount() {
        accountRequestGeneration++
        localState.update { it.copy(selectedAccount = null, isLoadingAccount = false) }
    }

    fun dismissError() {
        localState.update { it.copy(error = null) }
    }
}
