package com.muhaasib.app.ui.sales

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.SaleDetailDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.SaleCacheEntity
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.PendingPaymentCoordinator
import com.muhaasib.app.data.repository.PosAndSalesRepository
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
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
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
    networkMonitor: NetworkMonitor,
) : ViewModel() {

    private val searchQuery = MutableStateFlow("")
    private val dueOnly = MutableStateFlow(false)
    private val localState = MutableStateFlow(LocalSalesUiState())
    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()
    private var detailRequestGeneration: Long = 0L

    private data class LocalSalesUiState(
        val isSyncing: Boolean = false,
        val isLoadingDetail: Boolean = false,
        val isSubmittingPayment: Boolean = false,
        val selectedSale: SaleDetailDto? = null,
        val isDetailBalanceStale: Boolean = false,
        val detailError: ApiError? = null,
        val paymentDialogError: ApiError? = null,
        val lastPaymentSuccessSeq: Long = 0L,
        val lastPaymentSuccessSaleId: String? = null,
        val error: ApiError? = null,
    )

    private val activeBranchFlow = combine(
        authRepository.session,
        authRepository.observeBranches(),
    ) { session, branches ->
        branches.firstOrNull { it.id == session?.activeBranchId }
            ?: branches.firstOrNull { it.maintainsCashBalance && it.isActive }
            ?: branches.firstOrNull()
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
        localState.update { it.copy(isSyncing = true, error = null) }
        when (val res = posAndSalesRepository.syncSalesForBranch(branchId)) {
            is AppResult.Success -> localState.update { it.copy(isSyncing = false) }
            is AppResult.Failure -> localState.update { it.copy(isSyncing = false, error = res.error) }
        }
    }

    fun openSaleDetail(saleId: String) {
        if (localState.value.isSubmittingPayment && localState.value.selectedSale?.id == saleId) return
        val requestGen = ++detailRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingDetail = true, detailError = null, error = null) }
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

    fun recordPayment(saleId: String, amountText: String, paymentMode: String) {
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
        val attempt = paymentCoordinator.acquireAttempt(saleId, amount, paymentMode)
        val submitDetailGen = detailRequestGeneration
        val wasOpenForSameSale = localState.value.selectedSale?.id == saleId
        val invoiceLabel = localState.value.selectedSale
            ?.takeIf { it.id == saleId }
            ?.invoiceNumber
            ?.takeIf { it.isNotBlank() }
            ?: uiState.value.sales.firstOrNull { it.id == saleId }?.invoiceNumber?.takeIf { it.isNotBlank() }
            ?: saleId
        if (attempt.originalBranchUnavailable) {
            val branchErr = ApiError(
                code = "original_branch_unavailable",
                message = "Original branch (${attempt.branchId}) is unavailable for this account. Switch back to that branch or ask an owner for access before retrying.",
            )
            val stillOwnsDetail = submitDetailGen == detailRequestGeneration
                && (!wasOpenForSameSale || localState.value.selectedSale?.id == saleId)
            if (stillOwnsDetail) {
                localState.update { it.copy(paymentDialogError = branchErr) }
            } else {
                _messages.trySend("Payment for $invoiceLabel cannot replay: ${branchErr.message}")
            }
            return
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
                    paymentCoordinator.markSucceeded(attempt.sessionGeneration, saleId)
                    val newBalance = res.value.newBalance
                    val stillOwnsDetail = submitDetailGen == detailRequestGeneration
                        && (!wasOpenForSameSale || localState.value.selectedSale?.id == saleId)
                    localState.update { current ->
                        val updatedSale = if (stillOwnsDetail) {
                            current.selectedSale?.let { existing ->
                                if (existing.id == saleId) {
                                    existing.copy(
                                        amountPaid = res.value.newAmountPaid ?: existing.amountPaid,
                                        balance = newBalance ?: existing.balance,
                                    )
                                } else {
                                    existing
                                }
                            }
                        } else {
                            current.selectedSale
                        }
                        current.copy(
                            selectedSale = updatedSale,
                            isDetailBalanceStale = if (stillOwnsDetail) updatedSale != null && newBalance == null else current.isDetailBalanceStale,
                            paymentDialogError = if (stillOwnsDetail) null else current.paymentDialogError,
                            lastPaymentSuccessSeq = current.lastPaymentSuccessSeq + 1L,
                            lastPaymentSuccessSaleId = saleId,
                        )
                    }
                    _messages.trySend("Payment recorded for $invoiceLabel. Remaining due: ₹${newBalance?.toPlainString() ?: "0.00"}")
                    uiState.value.activeBranch?.id?.let { syncSales(it) }
                    if (submitDetailGen == detailRequestGeneration
                        && (!wasOpenForSameSale || localState.value.selectedSale?.id == saleId)
                    ) {
                        val refreshGen = ++detailRequestGeneration
                        localState.update { it.copy(isLoadingDetail = true) }
                        loadSaleDetailIntoState(saleId, refreshGen)
                    }
                    localState.update { it.copy(isSubmittingPayment = false) }
                }
                is AppResult.Failure -> {
                    val stillOwnsDetail = submitDetailGen == detailRequestGeneration
                        && (!wasOpenForSameSale || localState.value.selectedSale?.id == saleId)
                    if (stillOwnsDetail) {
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

    fun discardPendingRetry(saleId: String) {
        if (localState.value.isSubmittingPayment) return
        paymentCoordinator.discardRetry(saleId)
        localState.update { it.copy(paymentDialogError = null) }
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

    fun dismissPaymentDialogError() {
        localState.update { it.copy(paymentDialogError = null) }
    }

    fun dismissError() {
        localState.update { it.copy(error = null) }
    }
}
