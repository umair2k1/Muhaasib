package com.muhaasib.app.ui.savings

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.CustomerSavingsAccountDto
import com.muhaasib.app.api.generated.models.CustomerSavingsLedgerEntryDto
import com.muhaasib.app.api.generated.models.CustomerSavingsSummaryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.ProductDto
import com.muhaasib.app.api.generated.models.ProductVariantDto
import com.muhaasib.app.api.generated.models.RecordSavingsBonusBody
import com.muhaasib.app.api.generated.models.RecordSavingsDepositBody
import com.muhaasib.app.api.generated.models.RecordSavingsGiftBody
import com.muhaasib.app.api.generated.models.RecordSavingsWithdrawalBody
import com.muhaasib.app.api.generated.models.SavingsGiftDto
import com.muhaasib.app.api.generated.models.SavingsSchemePolicyDto
import com.muhaasib.app.api.generated.models.SettleSavingsAgainstUdhaarBody
import com.muhaasib.app.api.generated.models.TransferCustomerSavingsBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.ApprovalOperationTypes
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CashRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.SavingsAccountStatuses
import com.muhaasib.app.data.repository.SavingsGiftTypes
import com.muhaasib.app.data.repository.SavingsLimits
import com.muhaasib.app.data.repository.SavingsPaymentModes
import com.muhaasib.app.data.repository.SavingsRepository
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonPrimitive
import java.math.BigDecimal
import java.time.LocalDate
import java.time.format.DateTimeParseException
import java.util.UUID
import java.util.concurrent.atomic.AtomicLong
import javax.inject.Inject

enum class SavingsTab {
    ACCOUNTS,
    GIFTS,
    APPROVALS,
    POLICY,
}

enum class SavingsEvent {
    CUSTOMER_ENROLLED,
    ACCOUNT_CLOSED,
    ACCOUNT_REOPENED,
    DEPOSIT_RECORDED,
    BONUS_RECORDED,
    WITHDRAWAL_RECORDED,
    TRANSFER_RECORDED,
    UDHAAR_SETTLED,
    APPROVAL_REQUESTED,
    GIFT_RECORDED,
    POLICY_UPDATED,
    SPECIAL_PRICE_UPDATED,
}

data class SavingsEnrollDraft(
    val customerId: String = "",
    val headerBranchId: String? = null,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SavingsCloseDraft(
    val customerId: String,
    val customerName: String,
    val currentBalance: BigDecimal,
    val reason: String = "",
    val headerBranchId: String? = null,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SavingsDepositDraft(
    val customerId: String,
    val customerName: String,
    val amountText: String = "",
    val paymentMode: String = SavingsPaymentModes.CASH,
    val paymentAccountId: String? = null,
    val entryDateText: String = "",
    val branchId: String? = null,
    val reference: String = "",
    val notes: String = "",
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SavingsBonusDraft(
    val customerId: String,
    val customerName: String,
    val amountText: String = "",
    val entryDateText: String = "",
    val branchId: String? = null,
    val reference: String = "",
    val notes: String = "",
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SavingsWithdrawalDraft(
    val savingsAccountId: String,
    val customerId: String,
    val customerName: String,
    val availableBalance: BigDecimal,
    val amountText: String = "",
    val paymentMode: String = SavingsPaymentModes.CASH,
    val paymentAccountId: String? = null,
    val entryDateText: String = "",
    val branchId: String? = null,
    val reference: String = "",
    val notes: String = "",
    val approvalRequestId: String? = null,
    val approvalLocked: Boolean = false,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val approvalIdempotencyKey: String = UUID.randomUUID().toString(),
    val lockedForApprovalRetry: Boolean = false,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SavingsTransferDraft(
    val fromAccountId: String,
    val fromCustomerId: String,
    val fromCustomerName: String,
    val availableBalance: BigDecimal,
    val toCustomerId: String = "",
    val toCustomerName: String = "",
    val amountText: String = "",
    val entryDateText: String = "",
    val branchId: String? = null,
    val reference: String = "",
    val notes: String = "",
    val approvalRequestId: String? = null,
    val approvalLocked: Boolean = false,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val approvalIdempotencyKey: String = UUID.randomUUID().toString(),
    val lockedForApprovalRetry: Boolean = false,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SavingsUdhaarSettlementDraft(
    val savingsAccountId: String,
    val customerId: String,
    val customerName: String,
    val availableSavings: BigDecimal,
    val outstandingUdhaar: BigDecimal,
    val amountText: String = "",
    val entryDateText: String = "",
    val branchId: String? = null,
    val reference: String = "",
    val notes: String = "",
    val approvalRequestId: String? = null,
    val approvalLocked: Boolean = false,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val approvalIdempotencyKey: String = UUID.randomUUID().toString(),
    val lockedForApprovalRetry: Boolean = false,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SavingsGiftDraft(
    val customerId: String,
    val customerName: String,
    val giftType: String = SavingsGiftTypes.SPECIAL_OCCASION,
    val itemDescription: String = "",
    val quantityText: String = "1",
    val estimatedValueText: String = "0",
    val saleId: String = "",
    val occasionName: String = "",
    val productId: String? = null,
    val productVariantId: String? = null,
    val deductStock: Boolean = false,
    val givenDateText: String = "",
    val branchId: String? = null,
    val notes: String = "",
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SavingsPolicyDraft(
    val benefitDiscountPercentText: String = "5.00",
    val allowDiscountStacking: Boolean = false,
    val headerBranchId: String? = null,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SavingsSpecialPriceDraft(
    val productId: String,
    val productName: String,
    val productVariantId: String? = null,
    val variantName: String? = null,
    val regularSellPrice: BigDecimal? = null,
    val specialPriceText: String = "",
    val headerBranchId: String? = null,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SavingsUiState(
    val selectedTab: SavingsTab = SavingsTab.ACCOUNTS,
    val isOwner: Boolean = false,
    val activeBranchId: String? = null,
    val branches: List<BranchEntity> = emptyList(),
    val customers: List<CustomerCacheEntity> = emptyList(),
    val paymentAccounts: List<FinancialAccountDto> = emptyList(),
    val products: List<ProductDto> = emptyList(),
    val productsSearchQuery: String = "",
    val productsPage: Int = 1,
    val productsTotalCount: Int = 0,
    val productsHasMore: Boolean = false,
    val variantsByProductId: Map<String, List<ProductVariantDto>> = emptyMap(),

    // Accounts list
    val accounts: List<CustomerSavingsAccountDto> = emptyList(),
    val statusFilter: String? = SavingsAccountStatuses.ACTIVE,
    val searchQuery: String = "",
    val isLoadingAccounts: Boolean = false,
    val accountsError: ApiError? = null,

    // Selected customer detail & ledger
    val selectedCustomerId: String? = null,
    val selectedCustomerNameHint: String? = null,
    val selectedCustomerNotEnrolled: Boolean = false,
    val selectedSummary: CustomerSavingsSummaryDto? = null,
    val selectedLedger: List<CustomerSavingsLedgerEntryDto> = emptyList(),
    val ledgerFromDate: String = "",
    val ledgerToDate: String = "",
    val isLoadingDetail: Boolean = false,
    val detailError: ApiError? = null,

    // Gifts tab
    val gifts: List<SavingsGiftDto> = emptyList(),
    val giftsCustomerFilterId: String? = null,
    val isLoadingGifts: Boolean = false,
    val giftsError: ApiError? = null,

    // Approvals tab (SavingsWithdrawal, SavingsTransfer, SavingsUdhaarSettlement)
    val approvals: List<ApprovalRequestDto> = emptyList(),
    val approvalDecisionFilter: String? = null,
    val approvalOperationFilter: String? = null,
    val approvalsPage: Int = 1,
    val approvalsTotalCount: Int = 0,
    val approvalsHasMore: Boolean = false,
    val isLoadingApprovals: Boolean = false,
    val approvalsError: ApiError? = null,

    // Policy & Special Prices
    val policy: SavingsSchemePolicyDto = SavingsSchemePolicyDto(
        benefitDiscountPercent = SavingsLimits.DEFAULT_BENEFIT_DISCOUNT_PERCENT,
        allowDiscountStacking = false,
    ),
    val isLoadingPolicy: Boolean = false,
    val policyError: ApiError? = null,
    val isLoadingProducts: Boolean = false,
    val productsError: ApiError? = null,

    // Action state & visible dialogs
    val isSubmittingAction: Boolean = false,
    val actionError: ApiError? = null,
    val enrollDraft: SavingsEnrollDraft? = null,
    val closeDraft: SavingsCloseDraft? = null,
    val depositDraft: SavingsDepositDraft? = null,
    val bonusDraft: SavingsBonusDraft? = null,
    val withdrawalDraft: SavingsWithdrawalDraft? = null,
    val transferDraft: SavingsTransferDraft? = null,
    val udhaarSettlementDraft: SavingsUdhaarSettlementDraft? = null,
    val giftDraft: SavingsGiftDraft? = null,
    val policyDraft: SavingsPolicyDraft? = null,
    val specialPriceDraft: SavingsSpecialPriceDraft? = null,

    // Unresolved attempts preserved across ordinary Cancel / dialog dismiss
    val pendingEnrollDraft: SavingsEnrollDraft? = null,
    val pendingCloseDraft: SavingsCloseDraft? = null,
    val pendingDepositDraft: SavingsDepositDraft? = null,
    val pendingBonusDraft: SavingsBonusDraft? = null,
    val pendingWithdrawalDraft: SavingsWithdrawalDraft? = null,
    val pendingTransferDraft: SavingsTransferDraft? = null,
    val pendingUdhaarSettlementDraft: SavingsUdhaarSettlementDraft? = null,
    val pendingGiftDraft: SavingsGiftDraft? = null,
    val pendingPolicyDraft: SavingsPolicyDraft? = null,
    val pendingSpecialPriceDraft: SavingsSpecialPriceDraft? = null,
)

@HiltViewModel
class SavingsViewModel @Inject constructor(
    private val savingsRepository: SavingsRepository,
    private val customerRepository: CustomerRepository,
    private val cashRepository: CashRepository,
    private val authRepository: AuthRepository,
) : ViewModel() {

    private val _uiState = MutableStateFlow(SavingsUiState())
    val uiState: StateFlow<SavingsUiState> = _uiState.asStateFlow()

    private val _events = MutableSharedFlow<SavingsEvent>(extraBufferCapacity = 8)
    val events: SharedFlow<SavingsEvent> = _events.asSharedFlow()

    private var activeGeneration: Long = authRepository.sessionSnapshotWithGeneration().first
    private var initialLoadDone = false

    private val accountsLoadSeq = AtomicLong(0L)
    private val giftsLoadSeq = AtomicLong(0L)
    private val approvalsLoadSeq = AtomicLong(0L)
    private val productsLoadSeq = AtomicLong(0L)
    private val detailLoadSeq = AtomicLong(0L)
    private val paymentAccountsLoadSeq = AtomicLong(0L)

    init {
        viewModelScope.launch {
            combine(
                authRepository.session,
                authRepository.sessionGeneration,
                authRepository.observeBranches(),
            ) { session, gen, branches ->
                Triple(session, gen, branches)
            }.collect { (session, gen, branches) ->
                val generationChanged = gen != activeGeneration
                if (generationChanged) {
                    activeGeneration = gen
                    initialLoadDone = false
                    _uiState.value = SavingsUiState(
                        isOwner = session?.isOwner == true,
                        activeBranchId = session?.activeBranchId,
                        branches = branches,
                    )
                } else {
                    val previousBranchId = _uiState.value.activeBranchId
                    val nextBranchId = session?.activeBranchId
                    _uiState.update {
                        it.copy(
                            isOwner = session?.isOwner == true,
                            activeBranchId = nextBranchId,
                            branches = branches,
                        )
                    }
                    if (session != null && initialLoadDone && nextBranchId != previousBranchId) {
                        loadPaymentAccounts(gen)
                    }
                }
                if (session != null && !initialLoadDone) {
                    initialLoadDone = true
                    refreshAll()
                }
            }
        }

        viewModelScope.launch {
            customerRepository.observeCustomers("").collect { customers ->
                _uiState.update { it.copy(customers = customers) }
            }
        }
    }

    fun selectTab(tab: SavingsTab) {
        _uiState.update { it.copy(selectedTab = tab) }
        when (tab) {
            SavingsTab.ACCOUNTS -> if (_uiState.value.accounts.isEmpty() && !_uiState.value.isLoadingAccounts) loadAccounts()
            SavingsTab.GIFTS -> loadGifts()
            SavingsTab.APPROVALS -> loadApprovals(page = 1, append = false)
            SavingsTab.POLICY -> {
                loadPolicy()
                loadProducts(search = _uiState.value.productsSearchQuery, page = 1, append = false)
            }
        }
    }

    fun refreshAll() {
        val gen = currentGeneration()
        loadAccounts(gen)
        loadPolicy(gen)
        loadPaymentAccounts(gen)
        loadGifts(gen)
        loadApprovals(expectedGen = gen, page = 1, append = false)
        if (_uiState.value.selectedTab == SavingsTab.POLICY || _uiState.value.giftDraft != null) {
            loadProducts(search = _uiState.value.productsSearchQuery, page = 1, append = false)
        }
        val selectedId = _uiState.value.selectedCustomerId
        if (!selectedId.isNullOrBlank()) {
            loadCustomerDetail(selectedId, _uiState.value.selectedCustomerNameHint, gen)
        }
    }

    fun syncCustomers() {
        val gen = currentGeneration()
        viewModelScope.launch {
            val result = customerRepository.syncCustomers()
            if (gen != currentGeneration()) return@launch
            if (result is AppResult.Failure) {
                _uiState.update { it.copy(actionError = result.error) }
            }
        }
    }

    fun setStatusFilter(status: String?) {
        _uiState.update { it.copy(statusFilter = status) }
        loadAccounts()
    }

    fun setSearchQuery(query: String) {
        _uiState.update { it.copy(searchQuery = query) }
    }

    fun applySearch() {
        loadAccounts()
    }

    fun loadAccounts(expectedGen: Long = currentGeneration()) {
        val seq = accountsLoadSeq.incrementAndGet()
        val state = _uiState.value
        _uiState.update { it.copy(isLoadingAccounts = true, accountsError = null) }
        viewModelScope.launch {
            val result = savingsRepository.getAccounts(
                status = state.statusFilter,
                search = state.searchQuery,
                expectedGeneration = expectedGen,
            )
            if (expectedGen != currentGeneration() || seq != accountsLoadSeq.get()) return@launch
            when (result) {
                is AppResult.Success -> _uiState.update {
                    it.copy(accounts = result.value, isLoadingAccounts = false, accountsError = null)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingAccounts = false, accountsError = result.error)
                }
            }
        }
    }

    fun openCustomerById(customerId: String, customerName: String? = null) {
        if (customerId.isBlank()) return
        _uiState.update {
            it.copy(
                selectedTab = SavingsTab.ACCOUNTS,
                selectedCustomerId = customerId,
                selectedCustomerNameHint = customerName,
                selectedCustomerNotEnrolled = false,
                selectedSummary = null,
                selectedLedger = emptyList(),
                detailError = null,
                ledgerFromDate = "",
                ledgerToDate = "",
            )
        }
        loadCustomerDetail(customerId, customerName)
    }

    fun closeCustomerDetail() {
        detailLoadSeq.incrementAndGet()
        _uiState.update {
            it.copy(
                selectedCustomerId = null,
                selectedCustomerNameHint = null,
                selectedCustomerNotEnrolled = false,
                selectedSummary = null,
                selectedLedger = emptyList(),
                isLoadingDetail = false,
                detailError = null,
            )
        }
    }

    fun updateLedgerDateFilter(fromDate: String, toDate: String) {
        _uiState.update { it.copy(ledgerFromDate = fromDate, ledgerToDate = toDate) }
    }

    fun applyLedgerDateFilter() {
        val state = _uiState.value
        val customerId = state.selectedCustomerId ?: return
        val fromErr = validateOptionalDate(state.ledgerFromDate, "From date")
        val toErr = validateOptionalDate(state.ledgerToDate, "To date")
        val err = fromErr ?: toErr
        if (err != null) {
            _uiState.update { it.copy(detailError = localValidationError(err)) }
            return
        }
        loadCustomerDetail(customerId, state.selectedCustomerNameHint)
    }

    fun loadCustomerDetail(
        customerId: String,
        customerNameHint: String? = _uiState.value.selectedCustomerNameHint,
        expectedGen: Long = currentGeneration(),
    ) {
        val seq = detailLoadSeq.incrementAndGet()
        val state = _uiState.value
        val fromDate = state.ledgerFromDate.trim().takeIf { it.isNotEmpty() }
        val toDate = state.ledgerToDate.trim().takeIf { it.isNotEmpty() }
        _uiState.update {
            it.copy(
                selectedCustomerId = customerId,
                selectedCustomerNameHint = customerNameHint ?: it.selectedCustomerNameHint,
                isLoadingDetail = true,
                detailError = null,
                selectedCustomerNotEnrolled = false,
            )
        }
        viewModelScope.launch {
            val summaryResult = savingsRepository.getCustomerSummary(customerId, expectedGen)
            if (expectedGen != currentGeneration() || seq != detailLoadSeq.get() || _uiState.value.selectedCustomerId != customerId) {
                return@launch
            }
            when (summaryResult) {
                is AppResult.Failure -> {
                    val isNotEnrolled = summaryResult.error.code.equals("savings_account_not_found", ignoreCase = true)
                    _uiState.update {
                        it.copy(
                            isLoadingDetail = false,
                            selectedCustomerNotEnrolled = isNotEnrolled,
                            selectedSummary = null,
                            selectedLedger = emptyList(),
                            detailError = if (isNotEnrolled) null else summaryResult.error,
                        )
                    }
                }
                is AppResult.Success -> {
                    val summary = summaryResult.value
                    _uiState.update {
                        it.copy(
                            selectedSummary = summary,
                            selectedCustomerNameHint = summary.customerName ?: customerNameHint,
                            selectedCustomerNotEnrolled = false,
                            policy = summary.policy ?: it.policy,
                        )
                    }
                    val ledgerResult = savingsRepository.getCustomerLedger(
                        customerId = customerId,
                        fromDate = fromDate,
                        toDate = toDate,
                        expectedGeneration = expectedGen,
                    )
                    if (expectedGen != currentGeneration() || seq != detailLoadSeq.get() || _uiState.value.selectedCustomerId != customerId) {
                        return@launch
                    }
                    when (ledgerResult) {
                        is AppResult.Success -> _uiState.update {
                            it.copy(
                                selectedLedger = ledgerResult.value,
                                isLoadingDetail = false,
                                detailError = null,
                            )
                        }
                        is AppResult.Failure -> _uiState.update {
                            it.copy(isLoadingDetail = false, detailError = ledgerResult.error)
                        }
                    }
                }
            }
        }
    }

    fun loadGifts(expectedGen: Long = currentGeneration()) {
        val seq = giftsLoadSeq.incrementAndGet()
        val customerFilter = _uiState.value.giftsCustomerFilterId
        _uiState.update { it.copy(isLoadingGifts = true, giftsError = null) }
        viewModelScope.launch {
            val result = savingsRepository.getGifts(
                customerId = customerFilter,
                expectedGeneration = expectedGen,
            )
            if (expectedGen != currentGeneration() || seq != giftsLoadSeq.get()) return@launch
            when (result) {
                is AppResult.Success -> _uiState.update {
                    it.copy(gifts = result.value, isLoadingGifts = false, giftsError = null)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingGifts = false, giftsError = result.error)
                }
            }
        }
    }

    fun setGiftsCustomerFilter(customerId: String?) {
        _uiState.update { it.copy(giftsCustomerFilterId = customerId) }
        loadGifts()
    }

    fun loadApprovals(
        expectedGen: Long = currentGeneration(),
        page: Int = 1,
        append: Boolean = false,
    ) {
        val seq = approvalsLoadSeq.incrementAndGet()
        val state = _uiState.value
        val decision = state.approvalDecisionFilter
        val opFilter = state.approvalOperationFilter
        val targetPage = if (append) page.coerceAtLeast(1) else 1
        _uiState.update { it.copy(isLoadingApprovals = true, approvalsError = null) }
        viewModelScope.launch {
            val targetOps = if (opFilter != null) listOf(opFilter) else SavingsLimits.approvalOperationTypes
            val merged = mutableListOf<ApprovalRequestDto>()
            var totalCountSum = 0
            var anyHasMore = false
            var firstError: ApiError? = null

            for (op in targetOps) {
                val res = savingsRepository.listSavingsApprovals(
                    decision = decision,
                    operationType = op,
                    page = targetPage,
                    pageSize = APPROVALS_PAGE_SIZE,
                    expectedGeneration = expectedGen,
                )
                if (expectedGen != currentGeneration() || seq != approvalsLoadSeq.get()) return@launch
                when (res) {
                    is AppResult.Success -> {
                        val pageItems = res.value.items.orEmpty()
                        val total = res.value.totalCount ?: pageItems.size
                        merged.addAll(pageItems)
                        totalCountSum += total
                        if (targetPage * APPROVALS_PAGE_SIZE < total) {
                            anyHasMore = true
                        }
                    }
                    is AppResult.Failure -> {
                        if (firstError == null) firstError = res.error
                    }
                }
            }

            if (firstError != null && merged.isEmpty()) {
                _uiState.update { it.copy(isLoadingApprovals = false, approvalsError = firstError) }
                return@launch
            }

            _uiState.update { st ->
                val base = if (append) st.approvals else emptyList()
                val combined = (base + merged)
                    .distinctBy { it.id ?: "${it.operationType}_${it.requestedAt}_${it.entityId}" }
                    .sortedByDescending { it.requestedAt?.toInstant()?.toEpochMilli() ?: 0L }
                st.copy(
                    approvals = combined,
                    approvalsPage = targetPage,
                    approvalsTotalCount = totalCountSum.coerceAtLeast(combined.size),
                    approvalsHasMore = anyHasMore,
                    isLoadingApprovals = false,
                    approvalsError = firstError,
                )
            }
        }
    }

    fun loadMoreApprovals() {
        val st = _uiState.value
        if (st.isLoadingApprovals || !st.approvalsHasMore) return
        loadApprovals(page = st.approvalsPage + 1, append = true)
    }

    fun setApprovalDecisionFilter(decision: String?) {
        _uiState.update { it.copy(approvalDecisionFilter = decision) }
        loadApprovals(page = 1, append = false)
    }

    fun setApprovalOperationFilter(operationType: String?) {
        _uiState.update { it.copy(approvalOperationFilter = operationType) }
        loadApprovals(page = 1, append = false)
    }

    fun loadPolicy(expectedGen: Long = currentGeneration()) {
        _uiState.update { it.copy(isLoadingPolicy = true, policyError = null) }
        viewModelScope.launch {
            val result = savingsRepository.getSettings(expectedGen)
            if (expectedGen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> _uiState.update {
                    it.copy(policy = result.value, isLoadingPolicy = false, policyError = null)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingPolicy = false, policyError = result.error)
                }
            }
        }
    }

    fun loadPaymentAccounts(expectedGen: Long = currentGeneration()) {
        val seq = paymentAccountsLoadSeq.incrementAndGet()
        viewModelScope.launch {
            // Fetch all active payment accounts tenant-wide so branch dropdown overrides inside
            // Deposit/Withdrawal dialogs immediately show accounts compatible with the selected branch.
            val result = cashRepository.getAccounts(
                branchId = null,
                includeInactive = false,
                expectedGeneration = expectedGen,
            )
            if (expectedGen != currentGeneration() || seq != paymentAccountsLoadSeq.get()) return@launch
            if (result is AppResult.Success) {
                _uiState.update { it.copy(paymentAccounts = result.value) }
            }
        }
    }

    fun loadProducts(
        search: String? = _uiState.value.productsSearchQuery,
        page: Int = 1,
        append: Boolean = false,
    ) {
        val seq = productsLoadSeq.incrementAndGet()
        val expectedGen = currentGeneration()
        val normalizedSearch = search.orEmpty()
        val targetPage = if (append) page.coerceAtLeast(1) else 1
        _uiState.update {
            it.copy(
                productsSearchQuery = normalizedSearch,
                isLoadingProducts = true,
                productsError = null,
            )
        }
        viewModelScope.launch {
            val result = savingsRepository.listProductsPageForSavings(
                search = normalizedSearch,
                page = targetPage,
                pageSize = PRODUCTS_PAGE_SIZE,
            )
            if (expectedGen != currentGeneration() || seq != productsLoadSeq.get()) return@launch
            when (result) {
                is AppResult.Success -> _uiState.update { st ->
                    val pageItems = result.value.items.orEmpty()
                    val base = if (append) st.products else emptyList()
                    val merged = (base + pageItems).distinctBy { it.id ?: it.name.orEmpty() }
                    val total = result.value.totalCount ?: merged.size
                    st.copy(
                        products = merged,
                        productsPage = targetPage,
                        productsTotalCount = total,
                        productsHasMore = merged.size < total && pageItems.isNotEmpty(),
                        isLoadingProducts = false,
                        productsError = null,
                    )
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingProducts = false, productsError = result.error)
                }
            }
        }
    }

    fun loadMoreProducts() {
        val st = _uiState.value
        if (st.isLoadingProducts || !st.productsHasMore) return
        loadProducts(search = st.productsSearchQuery, page = st.productsPage + 1, append = true)
    }

    fun loadVariantsForProduct(productId: String) {
        val expectedGen = currentGeneration()
        viewModelScope.launch {
            val result = savingsRepository.listProductVariants(productId)
            if (expectedGen != currentGeneration()) return@launch
            if (result is AppResult.Success) {
                _uiState.update {
                    it.copy(variantsByProductId = it.variantsByProductId + (productId to result.value))
                }
            }
        }
    }

    // --- Enroll / Reopen / Close ---

    fun openEnrollDialog(preselectedCustomerId: String = "") {
        val st = _uiState.value
        val restored = st.pendingEnrollDraft
        _uiState.update {
            it.copy(
                enrollDraft = restored ?: SavingsEnrollDraft(
                    customerId = preselectedCustomerId,
                    headerBranchId = st.activeBranchId,
                ),
            )
        }
    }

    fun updateEnrollCustomer(customerId: String) {
        _uiState.update { st ->
            val current = st.enrollDraft ?: return@update st
            if (st.isSubmittingAction || current.isLockedForRetry) return@update st
            st.copy(enrollDraft = current.copy(customerId = customerId, lastError = null))
        }
    }

    fun dismissEnrollDialog() {
        _uiState.update { st ->
            val current = st.enrollDraft
            st.copy(
                enrollDraft = null,
                pendingEnrollDraft = if (current?.isLockedForRetry == true) current else st.pendingEnrollDraft,
            )
        }
    }

    fun discardEnrollRetry() {
        _uiState.update { st ->
            st.copy(
                pendingEnrollDraft = null,
                enrollDraft = st.enrollDraft?.copy(
                    headerBranchId = st.activeBranchId,
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitEnroll(customerIdOverride: String? = null, isReopen: Boolean = false) {
        val stBefore = _uiState.value
        if (stBefore.isSubmittingAction) return
        val draft = stBefore.enrollDraft
        val customerId = customerIdOverride?.trim()?.takeIf { it.isNotEmpty() }
            ?: draft?.customerId?.trim()?.takeIf { it.isNotEmpty() }
            ?: run {
                _uiState.update { st ->
                    st.copy(enrollDraft = st.enrollDraft?.copy(lastError = localValidationError("Select a customer to enroll.")))
                }
                return
            }
        val headerBranchId = draft?.headerBranchId ?: stBefore.activeBranchId
        val key = draft?.idempotencyKey ?: UUID.randomUUID().toString()
        val snapshot = (draft ?: SavingsEnrollDraft(customerId = customerId, headerBranchId = headerBranchId, idempotencyKey = key))
            .copy(customerId = customerId, headerBranchId = headerBranchId, idempotencyKey = key)
        val gen = currentGeneration()
        _uiState.update {
            it.copy(
                isSubmittingAction = true,
                actionError = null,
                enrollDraft = if (draft != null) snapshot else null,
            )
        }
        viewModelScope.launch {
            val result = savingsRepository.enroll(
                customerId = customerId,
                headerBranchId = headerBranchId,
                idempotencyKey = key,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            enrollDraft = null,
                            pendingEnrollDraft = null,
                        )
                    }
                    _events.tryEmit(if (isReopen) SavingsEvent.ACCOUNT_REOPENED else SavingsEvent.CUSTOMER_ENROLLED)
                    loadAccounts(gen)
                    refreshSelectedCustomerIfMatches(customerId, result.value.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    val updated = snapshot.copy(isLockedForRetry = lock, lastError = result.error)
                    st.copy(
                        isSubmittingAction = false,
                        actionError = if (draft == null) result.error else null,
                        enrollDraft = if (st.enrollDraft != null) updated else null,
                        pendingEnrollDraft = if (lock) updated else null,
                    )
                }
            }
        }
    }

    fun openCloseDialog(summary: CustomerSavingsSummaryDto) {
        val st = _uiState.value
        if (!st.isOwner) return
        val customerId = summary.customerId ?: return
        val restored = st.pendingCloseDraft
        _uiState.update {
            it.copy(
                closeDraft = restored ?: SavingsCloseDraft(
                    customerId = customerId,
                    customerName = summary.customerName.orEmpty(),
                    currentBalance = summary.reconciliation?.balance ?: BigDecimal.ZERO,
                    headerBranchId = st.activeBranchId,
                ),
            )
        }
    }

    fun updateCloseReason(reason: String) {
        _uiState.update { st ->
            val current = st.closeDraft ?: return@update st
            if (st.isSubmittingAction || current.isLockedForRetry) return@update st
            st.copy(closeDraft = current.copy(reason = reason, lastError = null))
        }
    }

    fun dismissCloseDialog() {
        _uiState.update { st ->
            val current = st.closeDraft
            st.copy(
                closeDraft = null,
                pendingCloseDraft = if (current?.isLockedForRetry == true) current else st.pendingCloseDraft,
            )
        }
    }

    fun discardCloseRetry() {
        _uiState.update { st ->
            st.copy(
                pendingCloseDraft = null,
                closeDraft = st.closeDraft?.copy(
                    headerBranchId = st.activeBranchId,
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitCloseAccount() {
        val stBefore = _uiState.value
        if (stBefore.isSubmittingAction || !stBefore.isOwner) return
        val draft = stBefore.closeDraft ?: return
        if (!draft.isLockedForRetry && draft.currentBalance.compareTo(BigDecimal.ZERO) > 0) {
            _uiState.update {
                it.copy(
                    closeDraft = draft.copy(
                        lastError = localValidationError(
                            "Cannot close account with a positive savings balance. Withdraw, transfer, or settle it first.",
                        ),
                    ),
                )
            }
            return
        }
        val gen = currentGeneration()
        _uiState.update { it.copy(isSubmittingAction = true, actionError = null) }
        viewModelScope.launch {
            val result = savingsRepository.closeAccount(
                customerId = draft.customerId,
                reason = draft.reason,
                headerBranchId = draft.headerBranchId,
                idempotencyKey = draft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            closeDraft = null,
                            pendingCloseDraft = null,
                        )
                    }
                    _events.tryEmit(SavingsEvent.ACCOUNT_CLOSED)
                    loadAccounts(gen)
                    refreshSelectedCustomerIfMatches(draft.customerId, draft.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    val updated = draft.copy(isLockedForRetry = lock, lastError = result.error)
                    st.copy(
                        isSubmittingAction = false,
                        closeDraft = if (st.closeDraft != null) updated else null,
                        pendingCloseDraft = if (lock) updated else null,
                    )
                }
            }
        }
    }

    // --- Deposit ---

    fun openDepositDialog(summary: CustomerSavingsSummaryDto) {
        val st = _uiState.value
        val customerId = summary.customerId ?: return
        val restored = st.pendingDepositDraft
        _uiState.update {
            it.copy(
                depositDraft = restored ?: SavingsDepositDraft(
                    customerId = customerId,
                    customerName = summary.customerName.orEmpty(),
                    branchId = st.activeBranchId,
                ),
            )
        }
    }

    fun updateDepositDraft(transform: (SavingsDepositDraft) -> SavingsDepositDraft) {
        _uiState.update { st ->
            val current = st.depositDraft ?: return@update st
            if (st.isSubmittingAction || current.isLockedForRetry) return@update st
            val next = transform(current)
            val compatibleAccountId = next.paymentAccountId?.takeIf { id ->
                val acc = st.paymentAccounts.firstOrNull { it.id == id }
                acc != null && isPaymentAccountCompatible(acc, next.paymentMode, next.branchId)
            }
            st.copy(depositDraft = next.copy(paymentAccountId = compatibleAccountId, lastError = null))
        }
    }

    fun dismissDepositDialog() {
        _uiState.update { st ->
            val current = st.depositDraft
            st.copy(
                depositDraft = null,
                pendingDepositDraft = if (current?.isLockedForRetry == true) current else st.pendingDepositDraft,
            )
        }
    }

    fun discardDepositRetry() {
        _uiState.update { st ->
            st.copy(
                pendingDepositDraft = null,
                depositDraft = st.depositDraft?.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitDeposit() {
        val stBefore = _uiState.value
        if (stBefore.isSubmittingAction) return
        val draft = stBefore.depositDraft ?: return
        val amount = parsePositiveMoney(draft.amountText)
        val validationMsg = when {
            amount == null -> "Enter a valid positive amount (up to 2 decimal places)."
            draft.branchId.isNullOrBlank() -> "Select a shop/branch before recording a deposit."
            validateOptionalDate(draft.entryDateText, "Entry date") != null -> validateOptionalDate(draft.entryDateText, "Entry date")
            draft.reference.length > SavingsLimits.MAX_REFERENCE_LENGTH -> "Reference must be at most ${SavingsLimits.MAX_REFERENCE_LENGTH} characters."
            draft.notes.length > SavingsLimits.MAX_NOTES_LENGTH -> "Notes must be at most ${SavingsLimits.MAX_NOTES_LENGTH} characters."
            else -> null
        }
        if (validationMsg != null) {
            _uiState.update { it.copy(depositDraft = draft.copy(lastError = localValidationError(validationMsg))) }
            return
        }
        val gen = currentGeneration()
        val body = RecordSavingsDepositBody(
            customerId = draft.customerId,
            amount = amount,
            paymentMode = draft.paymentMode,
            entryDate = draft.entryDateText.trim().takeIf { it.isNotEmpty() },
            branchId = draft.branchId,
            paymentAccountId = draft.paymentAccountId?.takeIf { it.isNotBlank() },
            reference = draft.reference.trim().takeIf { it.isNotEmpty() },
            notes = draft.notes.trim().takeIf { it.isNotEmpty() },
        )
        _uiState.update { it.copy(isSubmittingAction = true) }
        viewModelScope.launch {
            val result = savingsRepository.recordDeposit(
                body = body,
                headerBranchId = draft.branchId,
                idempotencyKey = draft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            depositDraft = null,
                            pendingDepositDraft = null,
                        )
                    }
                    _events.tryEmit(SavingsEvent.DEPOSIT_RECORDED)
                    loadAccounts(gen)
                    refreshSelectedCustomerIfMatches(draft.customerId, draft.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    val updated = draft.copy(isLockedForRetry = lock, lastError = result.error)
                    st.copy(
                        isSubmittingAction = false,
                        depositDraft = if (st.depositDraft != null) updated else null,
                        pendingDepositDraft = if (lock) updated else null,
                    )
                }
            }
        }
    }

    // --- Bonus (Owner-only) ---

    fun openBonusDialog(summary: CustomerSavingsSummaryDto) {
        val st = _uiState.value
        if (!st.isOwner) return
        val customerId = summary.customerId ?: return
        val restored = st.pendingBonusDraft
        _uiState.update {
            it.copy(
                bonusDraft = restored ?: SavingsBonusDraft(
                    customerId = customerId,
                    customerName = summary.customerName.orEmpty(),
                    branchId = st.activeBranchId,
                ),
            )
        }
    }

    fun updateBonusDraft(transform: (SavingsBonusDraft) -> SavingsBonusDraft) {
        _uiState.update { st ->
            val current = st.bonusDraft ?: return@update st
            if (st.isSubmittingAction || current.isLockedForRetry) return@update st
            st.copy(bonusDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissBonusDialog() {
        _uiState.update { st ->
            val current = st.bonusDraft
            st.copy(
                bonusDraft = null,
                pendingBonusDraft = if (current?.isLockedForRetry == true) current else st.pendingBonusDraft,
            )
        }
    }

    fun discardBonusRetry() {
        _uiState.update { st ->
            st.copy(
                pendingBonusDraft = null,
                bonusDraft = st.bonusDraft?.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitBonus() {
        val stBefore = _uiState.value
        if (stBefore.isSubmittingAction || !stBefore.isOwner) return
        val draft = stBefore.bonusDraft ?: return
        val amount = parsePositiveMoney(draft.amountText)
        val validationMsg = when {
            amount == null -> "Enter a valid positive bonus amount (up to 2 decimal places)."
            validateOptionalDate(draft.entryDateText, "Entry date") != null -> validateOptionalDate(draft.entryDateText, "Entry date")
            draft.reference.length > SavingsLimits.MAX_REFERENCE_LENGTH -> "Reference must be at most ${SavingsLimits.MAX_REFERENCE_LENGTH} characters."
            draft.notes.length > SavingsLimits.MAX_NOTES_LENGTH -> "Notes must be at most ${SavingsLimits.MAX_NOTES_LENGTH} characters."
            else -> null
        }
        if (validationMsg != null) {
            _uiState.update { it.copy(bonusDraft = draft.copy(lastError = localValidationError(validationMsg))) }
            return
        }
        val gen = currentGeneration()
        val body = RecordSavingsBonusBody(
            customerId = draft.customerId,
            amount = amount,
            entryDate = draft.entryDateText.trim().takeIf { it.isNotEmpty() },
            branchId = draft.branchId,
            reference = draft.reference.trim().takeIf { it.isNotEmpty() },
            notes = draft.notes.trim().takeIf { it.isNotEmpty() },
        )
        _uiState.update { it.copy(isSubmittingAction = true) }
        viewModelScope.launch {
            val result = savingsRepository.recordBonus(
                body = body,
                headerBranchId = draft.branchId,
                idempotencyKey = draft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            bonusDraft = null,
                            pendingBonusDraft = null,
                        )
                    }
                    _events.tryEmit(SavingsEvent.BONUS_RECORDED)
                    loadAccounts(gen)
                    refreshSelectedCustomerIfMatches(draft.customerId, draft.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    val updated = draft.copy(isLockedForRetry = lock, lastError = result.error)
                    st.copy(
                        isSubmittingAction = false,
                        bonusDraft = if (st.bonusDraft != null) updated else null,
                        pendingBonusDraft = if (lock) updated else null,
                    )
                }
            }
        }
    }

    // --- Withdrawal (Owner executes directly; non-owner requests approval or executes approved) ---

    fun openWithdrawalDialog(summary: CustomerSavingsSummaryDto) {
        val st = _uiState.value
        val accountId = summary.accountId ?: return
        val customerId = summary.customerId ?: return
        val restored = st.pendingWithdrawalDraft
        _uiState.update {
            it.copy(
                withdrawalDraft = restored ?: SavingsWithdrawalDraft(
                    savingsAccountId = accountId,
                    customerId = customerId,
                    customerName = summary.customerName.orEmpty(),
                    availableBalance = summary.reconciliation?.balance ?: BigDecimal.ZERO,
                    branchId = st.activeBranchId,
                ),
            )
        }
    }

    fun updateWithdrawalDraft(transform: (SavingsWithdrawalDraft) -> SavingsWithdrawalDraft) {
        _uiState.update { st ->
            val current = st.withdrawalDraft ?: return@update st
            if (st.isSubmittingAction || current.isLockedForRetry || current.lockedForApprovalRetry) return@update st
            val next = transform(current)
            val safeMode = if (current.approvalLocked) current.paymentMode else next.paymentMode
            val compatibleAccountId = next.paymentAccountId?.takeIf { id ->
                val acc = st.paymentAccounts.firstOrNull { it.id == id }
                acc != null && isPaymentAccountCompatible(acc, safeMode, next.branchId)
            }
            st.copy(
                withdrawalDraft = next.copy(
                    paymentMode = safeMode,
                    paymentAccountId = compatibleAccountId,
                    lastError = null,
                ),
            )
        }
    }

    fun dismissWithdrawalDialog() {
        _uiState.update { st ->
            val current = st.withdrawalDraft
            val keep = current != null && (current.isLockedForRetry || current.lockedForApprovalRetry)
            st.copy(
                withdrawalDraft = null,
                pendingWithdrawalDraft = if (keep) current else st.pendingWithdrawalDraft,
            )
        }
    }

    fun discardWithdrawalRetry() {
        _uiState.update { st ->
            st.copy(
                pendingWithdrawalDraft = null,
                withdrawalDraft = st.withdrawalDraft?.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    approvalIdempotencyKey = UUID.randomUUID().toString(),
                    lockedForApprovalRetry = false,
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitWithdrawal(requestApprovalOnly: Boolean = false) {
        val stBefore = _uiState.value
        if (stBefore.isSubmittingAction) return
        val draft = stBefore.withdrawalDraft ?: return
        val amount = parsePositiveMoney(draft.amountText)
        val validationMsg = when {
            amount == null -> "Enter a valid positive withdrawal amount (up to 2 decimal places)."
            draft.branchId.isNullOrBlank() -> "Select a shop/branch for withdrawal."
            !draft.approvalLocked && amount > draft.availableBalance -> "Amount exceeds available savings balance (${draft.availableBalance})."
            validateOptionalDate(draft.entryDateText, "Entry date") != null -> validateOptionalDate(draft.entryDateText, "Entry date")
            draft.reference.length > SavingsLimits.MAX_REFERENCE_LENGTH -> "Reference must be at most ${SavingsLimits.MAX_REFERENCE_LENGTH} characters."
            draft.notes.length > SavingsLimits.MAX_NOTES_LENGTH -> "Notes must be at most ${SavingsLimits.MAX_NOTES_LENGTH} characters."
            else -> null
        }
        if (validationMsg != null) {
            _uiState.update { it.copy(withdrawalDraft = draft.copy(lastError = localValidationError(validationMsg))) }
            return
        }
        val gen = currentGeneration()
        _uiState.update { it.copy(isSubmittingAction = true) }
        viewModelScope.launch {
            if (requestApprovalOnly || draft.lockedForApprovalRetry) {
                val result = savingsRepository.requestSavingsApproval(
                    operationType = ApprovalOperationTypes.SAVINGS_WITHDRAWAL,
                    savingsAccountId = draft.savingsAccountId,
                    customerName = draft.customerName,
                    amount = amount!!,
                    branchId = draft.branchId,
                    reason = draft.notes,
                    paymentMode = draft.paymentMode,
                    idempotencyKey = draft.approvalIdempotencyKey,
                    expectedGeneration = gen,
                )
                if (gen != currentGeneration()) return@launch
                when (result) {
                    is AppResult.Success -> {
                        _uiState.update {
                            it.copy(
                                isSubmittingAction = false,
                                withdrawalDraft = null,
                                pendingWithdrawalDraft = null,
                            )
                        }
                        _events.tryEmit(SavingsEvent.APPROVAL_REQUESTED)
                        loadApprovals(expectedGen = gen, page = 1, append = false)
                    }
                    is AppResult.Failure -> _uiState.update { st ->
                        val lock = isIndeterminateError(result.error)
                        val updated = draft.copy(lockedForApprovalRetry = lock, lastError = result.error)
                        st.copy(
                            isSubmittingAction = false,
                            withdrawalDraft = if (st.withdrawalDraft != null) updated else null,
                            pendingWithdrawalDraft = if (lock) updated else null,
                        )
                    }
                }
                return@launch
            }

            val body = RecordSavingsWithdrawalBody(
                customerId = draft.customerId,
                amount = amount,
                paymentMode = draft.paymentMode,
                approvalRequestId = draft.approvalRequestId?.takeIf { it.isNotBlank() },
                entryDate = draft.entryDateText.trim().takeIf { it.isNotEmpty() },
                branchId = draft.branchId,
                paymentAccountId = draft.paymentAccountId?.takeIf { it.isNotBlank() },
                reference = draft.reference.trim().takeIf { it.isNotEmpty() },
                notes = draft.notes.trim().takeIf { it.isNotEmpty() },
            )
            val result = savingsRepository.recordWithdrawal(
                body = body,
                headerBranchId = draft.branchId,
                idempotencyKey = draft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            withdrawalDraft = null,
                            pendingWithdrawalDraft = null,
                        )
                    }
                    _events.tryEmit(SavingsEvent.WITHDRAWAL_RECORDED)
                    loadAccounts(gen)
                    loadApprovals(expectedGen = gen, page = 1, append = false)
                    refreshSelectedCustomerIfMatches(draft.customerId, draft.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    val updated = draft.copy(isLockedForRetry = lock, lastError = result.error)
                    st.copy(
                        isSubmittingAction = false,
                        withdrawalDraft = if (st.withdrawalDraft != null) updated else null,
                        pendingWithdrawalDraft = if (lock) updated else null,
                    )
                }
            }
        }
    }

    // --- Transfer (C2C) ---

    fun openTransferDialog(summary: CustomerSavingsSummaryDto) {
        val st = _uiState.value
        val accountId = summary.accountId ?: return
        val customerId = summary.customerId ?: return
        val restored = st.pendingTransferDraft
        _uiState.update {
            it.copy(
                transferDraft = restored ?: SavingsTransferDraft(
                    fromAccountId = accountId,
                    fromCustomerId = customerId,
                    fromCustomerName = summary.customerName.orEmpty(),
                    availableBalance = summary.reconciliation?.balance ?: BigDecimal.ZERO,
                    branchId = st.activeBranchId,
                ),
            )
        }
    }

    fun updateTransferDraft(transform: (SavingsTransferDraft) -> SavingsTransferDraft) {
        _uiState.update { st ->
            val current = st.transferDraft ?: return@update st
            if (st.isSubmittingAction || current.isLockedForRetry || current.lockedForApprovalRetry) return@update st
            st.copy(transferDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissTransferDialog() {
        _uiState.update { st ->
            val current = st.transferDraft
            val keep = current != null && (current.isLockedForRetry || current.lockedForApprovalRetry)
            st.copy(
                transferDraft = null,
                pendingTransferDraft = if (keep) current else st.pendingTransferDraft,
            )
        }
    }

    fun discardTransferRetry() {
        _uiState.update { st ->
            st.copy(
                pendingTransferDraft = null,
                transferDraft = st.transferDraft?.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    approvalIdempotencyKey = UUID.randomUUID().toString(),
                    lockedForApprovalRetry = false,
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitTransfer(requestApprovalOnly: Boolean = false) {
        val stBefore = _uiState.value
        if (stBefore.isSubmittingAction) return
        val draft = stBefore.transferDraft ?: return
        val amount = parsePositiveMoney(draft.amountText)
        val validationMsg = when {
            draft.toCustomerId.isBlank() -> "Select a destination customer."
            draft.toCustomerId == draft.fromCustomerId -> "Source and destination customers must be different."
            amount == null -> "Enter a valid positive transfer amount (up to 2 decimal places)."
            !draft.approvalLocked && amount > draft.availableBalance -> "Amount exceeds source savings balance (${draft.availableBalance})."
            validateOptionalDate(draft.entryDateText, "Entry date") != null -> validateOptionalDate(draft.entryDateText, "Entry date")
            draft.reference.length > SavingsLimits.MAX_REFERENCE_LENGTH -> "Reference must be at most ${SavingsLimits.MAX_REFERENCE_LENGTH} characters."
            draft.notes.length > SavingsLimits.MAX_NOTES_LENGTH -> "Notes must be at most ${SavingsLimits.MAX_NOTES_LENGTH} characters."
            else -> null
        }
        if (validationMsg != null) {
            _uiState.update { it.copy(transferDraft = draft.copy(lastError = localValidationError(validationMsg))) }
            return
        }
        val gen = currentGeneration()
        _uiState.update { it.copy(isSubmittingAction = true) }
        viewModelScope.launch {
            if (requestApprovalOnly || draft.lockedForApprovalRetry) {
                val result = savingsRepository.requestSavingsApproval(
                    operationType = ApprovalOperationTypes.SAVINGS_TRANSFER,
                    savingsAccountId = draft.fromAccountId,
                    customerName = draft.fromCustomerName,
                    amount = amount!!,
                    branchId = draft.branchId,
                    reason = draft.notes,
                    toCustomerId = draft.toCustomerId,
                    toCustomerName = draft.toCustomerName,
                    idempotencyKey = draft.approvalIdempotencyKey,
                    expectedGeneration = gen,
                )
                if (gen != currentGeneration()) return@launch
                when (result) {
                    is AppResult.Success -> {
                        _uiState.update {
                            it.copy(
                                isSubmittingAction = false,
                                transferDraft = null,
                                pendingTransferDraft = null,
                            )
                        }
                        _events.tryEmit(SavingsEvent.APPROVAL_REQUESTED)
                        loadApprovals(expectedGen = gen, page = 1, append = false)
                    }
                    is AppResult.Failure -> _uiState.update { st ->
                        val lock = isIndeterminateError(result.error)
                        val updated = draft.copy(lockedForApprovalRetry = lock, lastError = result.error)
                        st.copy(
                            isSubmittingAction = false,
                            transferDraft = if (st.transferDraft != null) updated else null,
                            pendingTransferDraft = if (lock) updated else null,
                        )
                    }
                }
                return@launch
            }

            val body = TransferCustomerSavingsBody(
                fromCustomerId = draft.fromCustomerId,
                toCustomerId = draft.toCustomerId,
                amount = amount,
                approvalRequestId = draft.approvalRequestId?.takeIf { it.isNotBlank() },
                entryDate = draft.entryDateText.trim().takeIf { it.isNotEmpty() },
                branchId = draft.branchId,
                reference = draft.reference.trim().takeIf { it.isNotEmpty() },
                notes = draft.notes.trim().takeIf { it.isNotEmpty() },
            )
            val result = savingsRepository.transfer(
                body = body,
                headerBranchId = draft.branchId,
                idempotencyKey = draft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            transferDraft = null,
                            pendingTransferDraft = null,
                        )
                    }
                    _events.tryEmit(SavingsEvent.TRANSFER_RECORDED)
                    loadAccounts(gen)
                    loadApprovals(expectedGen = gen, page = 1, append = false)
                    refreshSelectedCustomerIfMatches(draft.fromCustomerId, draft.fromCustomerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    val updated = draft.copy(isLockedForRetry = lock, lastError = result.error)
                    st.copy(
                        isSubmittingAction = false,
                        transferDraft = if (st.transferDraft != null) updated else null,
                        pendingTransferDraft = if (lock) updated else null,
                    )
                }
            }
        }
    }

    // --- Settle Against Udhaar ---

    fun openUdhaarSettlementDialog(summary: CustomerSavingsSummaryDto) {
        val st = _uiState.value
        val accountId = summary.accountId ?: return
        val customerId = summary.customerId ?: return
        val restored = st.pendingUdhaarSettlementDraft
        val udhaar = summary.udhaarBalance ?: BigDecimal.ZERO
        val savings = summary.reconciliation?.balance ?: BigDecimal.ZERO
        _uiState.update {
            it.copy(
                udhaarSettlementDraft = restored ?: SavingsUdhaarSettlementDraft(
                    savingsAccountId = accountId,
                    customerId = customerId,
                    customerName = summary.customerName.orEmpty(),
                    availableSavings = savings,
                    outstandingUdhaar = udhaar,
                    branchId = st.activeBranchId,
                ),
            )
        }
    }

    fun updateUdhaarSettlementDraft(transform: (SavingsUdhaarSettlementDraft) -> SavingsUdhaarSettlementDraft) {
        _uiState.update { st ->
            val current = st.udhaarSettlementDraft ?: return@update st
            if (st.isSubmittingAction || current.isLockedForRetry || current.lockedForApprovalRetry) return@update st
            st.copy(udhaarSettlementDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissUdhaarSettlementDialog() {
        _uiState.update { st ->
            val current = st.udhaarSettlementDraft
            val keep = current != null && (current.isLockedForRetry || current.lockedForApprovalRetry)
            st.copy(
                udhaarSettlementDraft = null,
                pendingUdhaarSettlementDraft = if (keep) current else st.pendingUdhaarSettlementDraft,
            )
        }
    }

    fun discardUdhaarSettlementRetry() {
        _uiState.update { st ->
            st.copy(
                pendingUdhaarSettlementDraft = null,
                udhaarSettlementDraft = st.udhaarSettlementDraft?.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    approvalIdempotencyKey = UUID.randomUUID().toString(),
                    lockedForApprovalRetry = false,
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitUdhaarSettlement(requestApprovalOnly: Boolean = false) {
        val stBefore = _uiState.value
        if (stBefore.isSubmittingAction) return
        val draft = stBefore.udhaarSettlementDraft ?: return
        val amount = parsePositiveMoney(draft.amountText)
        val validationMsg = when {
            amount == null -> "Enter a valid positive settlement amount (up to 2 decimal places)."
            !draft.approvalLocked && draft.outstandingUdhaar.compareTo(BigDecimal.ZERO) <= 0 ->
                "Customer has no outstanding udhaar balance to settle."
            !draft.approvalLocked && amount > draft.availableSavings ->
                "Amount exceeds available savings balance (${draft.availableSavings})."
            !draft.approvalLocked && amount > draft.outstandingUdhaar ->
                "Amount exceeds outstanding udhaar balance (${draft.outstandingUdhaar})."
            validateOptionalDate(draft.entryDateText, "Entry date") != null -> validateOptionalDate(draft.entryDateText, "Entry date")
            draft.reference.length > SavingsLimits.MAX_REFERENCE_LENGTH -> "Reference must be at most ${SavingsLimits.MAX_REFERENCE_LENGTH} characters."
            draft.notes.length > SavingsLimits.MAX_NOTES_LENGTH -> "Notes must be at most ${SavingsLimits.MAX_NOTES_LENGTH} characters."
            else -> null
        }
        if (validationMsg != null) {
            _uiState.update { it.copy(udhaarSettlementDraft = draft.copy(lastError = localValidationError(validationMsg))) }
            return
        }
        val gen = currentGeneration()
        _uiState.update { it.copy(isSubmittingAction = true) }
        viewModelScope.launch {
            if (requestApprovalOnly || draft.lockedForApprovalRetry) {
                val result = savingsRepository.requestSavingsApproval(
                    operationType = ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT,
                    savingsAccountId = draft.savingsAccountId,
                    customerName = draft.customerName,
                    amount = amount!!,
                    branchId = draft.branchId,
                    reason = draft.notes,
                    idempotencyKey = draft.approvalIdempotencyKey,
                    expectedGeneration = gen,
                )
                if (gen != currentGeneration()) return@launch
                when (result) {
                    is AppResult.Success -> {
                        _uiState.update {
                            it.copy(
                                isSubmittingAction = false,
                                udhaarSettlementDraft = null,
                                pendingUdhaarSettlementDraft = null,
                            )
                        }
                        _events.tryEmit(SavingsEvent.APPROVAL_REQUESTED)
                        loadApprovals(expectedGen = gen, page = 1, append = false)
                    }
                    is AppResult.Failure -> _uiState.update { st ->
                        val lock = isIndeterminateError(result.error)
                        val updated = draft.copy(lockedForApprovalRetry = lock, lastError = result.error)
                        st.copy(
                            isSubmittingAction = false,
                            udhaarSettlementDraft = if (st.udhaarSettlementDraft != null) updated else null,
                            pendingUdhaarSettlementDraft = if (lock) updated else null,
                        )
                    }
                }
                return@launch
            }

            val body = SettleSavingsAgainstUdhaarBody(
                customerId = draft.customerId,
                amount = amount,
                approvalRequestId = draft.approvalRequestId?.takeIf { it.isNotBlank() },
                entryDate = draft.entryDateText.trim().takeIf { it.isNotEmpty() },
                branchId = draft.branchId,
                reference = draft.reference.trim().takeIf { it.isNotEmpty() },
                notes = draft.notes.trim().takeIf { it.isNotEmpty() },
            )
            val result = savingsRepository.settleUdhaar(
                body = body,
                headerBranchId = draft.branchId,
                idempotencyKey = draft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            udhaarSettlementDraft = null,
                            pendingUdhaarSettlementDraft = null,
                        )
                    }
                    _events.tryEmit(SavingsEvent.UDHAAR_SETTLED)
                    loadAccounts(gen)
                    loadApprovals(expectedGen = gen, page = 1, append = false)
                    refreshSelectedCustomerIfMatches(draft.customerId, draft.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    val updated = draft.copy(isLockedForRetry = lock, lastError = result.error)
                    st.copy(
                        isSubmittingAction = false,
                        udhaarSettlementDraft = if (st.udhaarSettlementDraft != null) updated else null,
                        pendingUdhaarSettlementDraft = if (lock) updated else null,
                    )
                }
            }
        }
    }

    // --- Execute Approved Savings Request ---

    fun openExecuteApprovedRequest(request: ApprovalRequestDto) {
        if (!request.decision.equals(ApprovalDecisions.APPROVED, ignoreCase = true)) return
        val accountId = request.entityId ?: return
        val st = _uiState.value
        val pendingMatches = when (request.operationType) {
            ApprovalOperationTypes.SAVINGS_WITHDRAWAL -> st.pendingWithdrawalDraft?.takeIf { it.approvalRequestId == request.id }
            ApprovalOperationTypes.SAVINGS_TRANSFER -> st.pendingTransferDraft?.takeIf { it.approvalRequestId == request.id }
            ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT -> st.pendingUdhaarSettlementDraft?.takeIf { it.approvalRequestId == request.id }
            else -> null
        }
        if (pendingMatches != null) {
            when (pendingMatches) {
                is SavingsWithdrawalDraft -> _uiState.update { it.copy(withdrawalDraft = pendingMatches) }
                is SavingsTransferDraft -> _uiState.update { it.copy(transferDraft = pendingMatches) }
                is SavingsUdhaarSettlementDraft -> _uiState.update { it.copy(udhaarSettlementDraft = pendingMatches) }
            }
            return
        }

        val cachedAccount = st.accounts.firstOrNull { it.id == accountId }
        val selectedSummary = st.selectedSummary?.takeIf { it.accountId == accountId }
        if (cachedAccount != null || selectedSummary != null) {
            openDraftForResolvedAccount(
                request = request,
                accountId = accountId,
                customerId = cachedAccount?.customerId ?: selectedSummary?.customerId.orEmpty(),
                customerName = cachedAccount?.customerName
                    ?: selectedSummary?.customerName
                    ?: extractMetadataString(request.metadataJson, "customerName").orEmpty(),
                availableBalance = cachedAccount?.balance ?: selectedSummary?.reconciliation?.balance ?: BigDecimal.ZERO,
                udhaarBalance = cachedAccount?.udhaarBalance ?: selectedSummary?.udhaarBalance ?: BigDecimal.ZERO,
            )
            return
        }

        // Resolve target account independently of the active Accounts search/status filter.
        val gen = currentGeneration()
        viewModelScope.launch {
            val res = savingsRepository.getAccounts(status = null, search = null, expectedGeneration = gen)
            if (gen != currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    val found = res.value.firstOrNull { it.id == accountId }
                    if (found?.customerId.isNullOrBlank()) {
                        _uiState.update {
                            it.copy(actionError = localValidationError("Savings account for this approval could not be found."))
                        }
                        return@launch
                    }
                    openDraftForResolvedAccount(
                        request = request,
                        accountId = accountId,
                        customerId = found!!.customerId!!,
                        customerName = found.customerName
                            ?: extractMetadataString(request.metadataJson, "customerName").orEmpty(),
                        availableBalance = found.balance ?: BigDecimal.ZERO,
                        udhaarBalance = found.udhaarBalance ?: BigDecimal.ZERO,
                    )
                }
                is AppResult.Failure -> _uiState.update { it.copy(actionError = res.error) }
            }
        }
    }

    private fun openDraftForResolvedAccount(
        request: ApprovalRequestDto,
        accountId: String,
        customerId: String,
        customerName: String,
        availableBalance: BigDecimal,
        udhaarBalance: BigDecimal,
    ) {
        val approvalId = request.id ?: return
        val amountText = request.requestedValue?.stripTrailingZeros()?.toPlainString().orEmpty()
        val branchId = request.branchId ?: _uiState.value.activeBranchId

        when (request.operationType) {
            ApprovalOperationTypes.SAVINGS_WITHDRAWAL -> {
                val mode = extractMetadataString(request.metadataJson, "paymentMode")
                    ?.takeIf { it in SavingsPaymentModes.supported }
                    ?: SavingsPaymentModes.CASH
                _uiState.update {
                    it.copy(
                        withdrawalDraft = SavingsWithdrawalDraft(
                            savingsAccountId = accountId,
                            customerId = customerId,
                            customerName = customerName,
                            availableBalance = availableBalance,
                            amountText = amountText,
                            paymentMode = mode,
                            branchId = branchId,
                            approvalRequestId = approvalId,
                            approvalLocked = true,
                        ),
                    )
                }
            }
            ApprovalOperationTypes.SAVINGS_TRANSFER -> {
                val toCustomerId = extractMetadataString(request.metadataJson, "toCustomerId").orEmpty()
                val toCustomerName = extractMetadataString(request.metadataJson, "toCustomerName")
                    ?: _uiState.value.customers.firstOrNull { it.id == toCustomerId }?.name
                    ?: ""
                _uiState.update {
                    it.copy(
                        transferDraft = SavingsTransferDraft(
                            fromAccountId = accountId,
                            fromCustomerId = customerId,
                            fromCustomerName = customerName,
                            availableBalance = availableBalance,
                            toCustomerId = toCustomerId,
                            toCustomerName = toCustomerName,
                            amountText = amountText,
                            branchId = branchId,
                            approvalRequestId = approvalId,
                            approvalLocked = true,
                        ),
                    )
                }
            }
            ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT -> {
                _uiState.update {
                    it.copy(
                        udhaarSettlementDraft = SavingsUdhaarSettlementDraft(
                            savingsAccountId = accountId,
                            customerId = customerId,
                            customerName = customerName,
                            availableSavings = availableBalance,
                            outstandingUdhaar = udhaarBalance,
                            amountText = amountText,
                            branchId = branchId,
                            approvalRequestId = approvalId,
                            approvalLocked = true,
                        ),
                    )
                }
            }
        }
    }

    // --- Gifts ---

    fun openGiftDialog(customerId: String = "", customerName: String = "") {
        val st = _uiState.value
        if (st.products.isEmpty()) {
            loadProducts(search = st.productsSearchQuery, page = 1, append = false)
        }
        val restored = st.pendingGiftDraft
        _uiState.update {
            it.copy(
                giftDraft = restored ?: SavingsGiftDraft(
                    customerId = customerId,
                    customerName = customerName,
                    branchId = st.activeBranchId,
                ),
            )
        }
    }

    fun updateGiftDraft(transform: (SavingsGiftDraft) -> SavingsGiftDraft) {
        _uiState.update { st ->
            val current = st.giftDraft ?: return@update st
            if (st.isSubmittingAction || current.isLockedForRetry) return@update st
            st.copy(giftDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissGiftDialog() {
        _uiState.update { st ->
            val current = st.giftDraft
            st.copy(
                giftDraft = null,
                pendingGiftDraft = if (current?.isLockedForRetry == true) current else st.pendingGiftDraft,
            )
        }
    }

    fun discardGiftRetry() {
        _uiState.update { st ->
            st.copy(
                pendingGiftDraft = null,
                giftDraft = st.giftDraft?.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitGift() {
        val stBefore = _uiState.value
        if (stBefore.isSubmittingAction) return
        val draft = stBefore.giftDraft ?: return
        val quantity = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(draft.quantityText)
        val estValue = parseNonNegativeMoney(draft.estimatedValueText)
        val validationMsg = when {
            draft.customerId.isBlank() -> "Select a customer."
            draft.branchId.isNullOrBlank() -> "Select a shop/branch."
            draft.itemDescription.trim().isEmpty() -> "Enter a gift item description."
            draft.itemDescription.length > SavingsLimits.MAX_ITEM_DESCRIPTION_LENGTH ->
                "Item description must be at most ${SavingsLimits.MAX_ITEM_DESCRIPTION_LENGTH} characters."
            quantity == null -> "Enter a positive quantity (up to 3 decimals)."
            estValue == null -> "Enter a valid non-negative estimated value (up to 2 decimal places)."
            draft.giftType == SavingsGiftTypes.WITH_PURCHASE && draft.saleId.trim().isEmpty() ->
                "A Sale ID is required for With Purchase gifts."
            draft.deductStock && draft.productId.isNullOrBlank() ->
                "Select a product when deducting stock."
            draft.occasionName.length > SavingsLimits.MAX_OCCASION_NAME_LENGTH ->
                "Occasion name must be at most ${SavingsLimits.MAX_OCCASION_NAME_LENGTH} characters."
            validateOptionalDate(draft.givenDateText, "Given date") != null -> validateOptionalDate(draft.givenDateText, "Given date")
            draft.notes.length > SavingsLimits.MAX_NOTES_LENGTH -> "Notes must be at most ${SavingsLimits.MAX_NOTES_LENGTH} characters."
            else -> null
        }
        if (validationMsg != null) {
            _uiState.update { it.copy(giftDraft = draft.copy(lastError = localValidationError(validationMsg))) }
            return
        }
        val gen = currentGeneration()
        val body = RecordSavingsGiftBody(
            customerId = draft.customerId,
            giftType = draft.giftType,
            itemDescription = draft.itemDescription.trim(),
            quantity = quantity,
            estimatedValue = estValue,
            saleId = draft.saleId.trim().takeIf { it.isNotEmpty() && draft.giftType == SavingsGiftTypes.WITH_PURCHASE },
            occasionName = draft.occasionName.trim().takeIf { it.isNotEmpty() },
            productId = draft.productId?.takeIf { it.isNotBlank() },
            productVariantId = draft.productVariantId?.takeIf { it.isNotBlank() },
            deductStock = draft.deductStock,
            givenDate = draft.givenDateText.trim().takeIf { it.isNotEmpty() },
            branchId = draft.branchId,
            notes = draft.notes.trim().takeIf { it.isNotEmpty() },
        )
        _uiState.update { it.copy(isSubmittingAction = true) }
        viewModelScope.launch {
            val result = savingsRepository.recordGift(
                body = body,
                headerBranchId = draft.branchId,
                idempotencyKey = draft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            giftDraft = null,
                            pendingGiftDraft = null,
                        )
                    }
                    _events.tryEmit(SavingsEvent.GIFT_RECORDED)
                    loadGifts(gen)
                    refreshSelectedCustomerIfMatches(draft.customerId, draft.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    val updated = draft.copy(isLockedForRetry = lock, lastError = result.error)
                    st.copy(
                        isSubmittingAction = false,
                        giftDraft = if (st.giftDraft != null) updated else null,
                        pendingGiftDraft = if (lock) updated else null,
                    )
                }
            }
        }
    }

    // --- Policy Settings (Owner-only) ---

    fun openPolicyDialog() {
        val st = _uiState.value
        if (!st.isOwner) return
        val restored = st.pendingPolicyDraft
        val current = st.policy
        _uiState.update {
            it.copy(
                policyDraft = restored ?: SavingsPolicyDraft(
                    benefitDiscountPercentText = (current.benefitDiscountPercent ?: SavingsLimits.DEFAULT_BENEFIT_DISCOUNT_PERCENT)
                        .toPlainString(),
                    allowDiscountStacking = current.allowDiscountStacking == true,
                    headerBranchId = st.activeBranchId,
                ),
            )
        }
    }

    fun updatePolicyDraft(transform: (SavingsPolicyDraft) -> SavingsPolicyDraft) {
        _uiState.update { st ->
            val current = st.policyDraft ?: return@update st
            if (st.isSubmittingAction || current.isLockedForRetry) return@update st
            st.copy(policyDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissPolicyDialog() {
        _uiState.update { st ->
            val current = st.policyDraft
            st.copy(
                policyDraft = null,
                pendingPolicyDraft = if (current?.isLockedForRetry == true) current else st.pendingPolicyDraft,
            )
        }
    }

    fun discardPolicyRetry() {
        _uiState.update { st ->
            st.copy(
                pendingPolicyDraft = null,
                policyDraft = st.policyDraft?.copy(
                    headerBranchId = st.activeBranchId,
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitPolicy() {
        val stBefore = _uiState.value
        if (stBefore.isSubmittingAction || !stBefore.isOwner) return
        val draft = stBefore.policyDraft ?: return
        val pct = parseNonNegativeMoney(draft.benefitDiscountPercentText)
        if (pct == null || pct > SavingsLimits.MAX_BENEFIT_DISCOUNT_PERCENT) {
            _uiState.update {
                it.copy(
                    policyDraft = draft.copy(
                        lastError = localValidationError("Benefit discount must be between 0 and 100 (up to 2 decimal places)."),
                    ),
                )
            }
            return
        }
        val gen = currentGeneration()
        _uiState.update { it.copy(isSubmittingAction = true) }
        viewModelScope.launch {
            val result = savingsRepository.updateSettings(
                benefitDiscountPercent = pct,
                allowDiscountStacking = draft.allowDiscountStacking,
                headerBranchId = draft.headerBranchId,
                idempotencyKey = draft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            policy = result.value,
                            policyDraft = null,
                            pendingPolicyDraft = null,
                        )
                    }
                    _events.tryEmit(SavingsEvent.POLICY_UPDATED)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    val updated = draft.copy(isLockedForRetry = lock, lastError = result.error)
                    st.copy(
                        isSubmittingAction = false,
                        policyDraft = if (st.policyDraft != null) updated else null,
                        pendingPolicyDraft = if (lock) updated else null,
                    )
                }
            }
        }
    }

    // --- Special Product Price (Owner-only) ---

    fun openSpecialPriceDialog(product: ProductDto, variant: ProductVariantDto? = null) {
        val st = _uiState.value
        if (!st.isOwner) return
        val productId = product.id ?: return
        val restored = st.pendingSpecialPriceDraft
        val currentPrice = variant?.savingsSpecialPrice ?: product.savingsSpecialPrice
        _uiState.update {
            it.copy(
                specialPriceDraft = restored ?: SavingsSpecialPriceDraft(
                    productId = productId,
                    productName = product.name.orEmpty(),
                    productVariantId = variant?.id,
                    variantName = variant?.name,
                    regularSellPrice = variant?.sellPrice ?: product.sellPrice,
                    specialPriceText = currentPrice?.toPlainString().orEmpty(),
                    headerBranchId = st.activeBranchId,
                ),
            )
        }
    }

    fun updateSpecialPriceText(text: String) {
        _uiState.update { st ->
            val current = st.specialPriceDraft ?: return@update st
            if (st.isSubmittingAction || current.isLockedForRetry) return@update st
            st.copy(specialPriceDraft = current.copy(specialPriceText = text, lastError = null))
        }
    }

    fun dismissSpecialPriceDialog() {
        _uiState.update { st ->
            val current = st.specialPriceDraft
            st.copy(
                specialPriceDraft = null,
                pendingSpecialPriceDraft = if (current?.isLockedForRetry == true) current else st.pendingSpecialPriceDraft,
            )
        }
    }

    fun discardSpecialPriceRetry() {
        _uiState.update { st ->
            st.copy(
                pendingSpecialPriceDraft = null,
                specialPriceDraft = st.specialPriceDraft?.copy(
                    headerBranchId = st.activeBranchId,
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitSpecialPrice(clearPrice: Boolean = false) {
        val stBefore = _uiState.value
        if (stBefore.isSubmittingAction || !stBefore.isOwner) return
        val draft = stBefore.specialPriceDraft ?: return
        val price = if (clearPrice || draft.specialPriceText.trim().isEmpty()) {
            null
        } else {
            parseNonNegativeMoney(draft.specialPriceText)
                ?: run {
                    _uiState.update {
                        it.copy(
                            specialPriceDraft = draft.copy(
                                lastError = localValidationError("Enter a valid non-negative special price (up to 2 decimal places), or leave blank to clear."),
                            ),
                        )
                    }
                    return
                }
        }
        val gen = currentGeneration()
        _uiState.update { it.copy(isSubmittingAction = true) }
        viewModelScope.launch {
            val result = savingsRepository.setProductSpecialPrice(
                productId = draft.productId,
                productVariantId = draft.productVariantId,
                specialPrice = price,
                headerBranchId = draft.headerBranchId,
                idempotencyKey = draft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            specialPriceDraft = null,
                            pendingSpecialPriceDraft = null,
                        )
                    }
                    _events.tryEmit(SavingsEvent.SPECIAL_PRICE_UPDATED)
                    loadProducts(search = _uiState.value.productsSearchQuery, page = 1, append = false)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    val updated = draft.copy(isLockedForRetry = lock, lastError = result.error)
                    st.copy(
                        isSubmittingAction = false,
                        specialPriceDraft = if (st.specialPriceDraft != null) updated else null,
                        pendingSpecialPriceDraft = if (lock) updated else null,
                    )
                }
            }
        }
    }

    // --- Error dismissals ---

    fun dismissAccountsError() = _uiState.update { it.copy(accountsError = null) }
    fun dismissDetailError() = _uiState.update { it.copy(detailError = null) }
    fun dismissGiftsError() = _uiState.update { it.copy(giftsError = null) }
    fun dismissApprovalsError() = _uiState.update { it.copy(approvalsError = null) }
    fun dismissPolicyError() = _uiState.update { it.copy(policyError = null) }
    fun dismissProductsError() = _uiState.update { it.copy(productsError = null) }
    fun dismissActionError() = _uiState.update { it.copy(actionError = null) }

    private fun refreshSelectedCustomerIfMatches(customerId: String, customerNameHint: String?, gen: Long) {
        if (_uiState.value.selectedCustomerId == customerId) {
            loadCustomerDetail(customerId, customerNameHint, gen)
        }
    }

    private fun currentGeneration(): Long = authRepository.sessionSnapshotWithGeneration().first

    private fun isIndeterminateError(error: ApiError): Boolean =
        error.isNetworkError
            || error.httpStatus == null
            || error.httpStatus >= 500
            || error.httpStatus == 408
            || error.httpStatus == 429
            || error.code == "idempotency_in_progress"

    private fun localValidationError(message: String): ApiError = ApiError(
        code = "validation_error",
        message = message,
        httpStatus = 400,
    )

    companion object {
        const val APPROVALS_PAGE_SIZE = 30
        const val PRODUCTS_PAGE_SIZE = 50

        /**
         * Matches `CashHelper.ValidateOptionalPaymentAccountAsync` compatibility rules.
         */
        fun isPaymentAccountCompatible(
            account: FinancialAccountDto,
            paymentMode: String,
            branchId: String?,
        ): Boolean {
            if (account.isActive == false) return false
            if (!account.branchId.isNullOrBlank() && !branchId.isNullOrBlank() && account.branchId != branchId) {
                return false
            }
            val accountType = account.accountType.orEmpty()
            return when {
                paymentMode.equals(SavingsPaymentModes.CASH, ignoreCase = true) ->
                    accountType.equals("ShopCash", ignoreCase = true)
                paymentMode.equals(SavingsPaymentModes.UPI, ignoreCase = true) ->
                    accountType.equals("Upi", ignoreCase = true)
                        || accountType.equals("Bank", ignoreCase = true)
                        || accountType.equals("PendingVerificationClearing", ignoreCase = true)
                paymentMode.equals(SavingsPaymentModes.DEBIT_CARD, ignoreCase = true)
                    || paymentMode.equals(SavingsPaymentModes.CREDIT_CARD, ignoreCase = true) ->
                    accountType.equals("CardClearing", ignoreCase = true)
                        || accountType.equals("Bank", ignoreCase = true)
                        || accountType.equals("PendingVerificationClearing", ignoreCase = true)
                paymentMode.equals(SavingsPaymentModes.BANK_TRANSFER, ignoreCase = true)
                    || paymentMode.equals(SavingsPaymentModes.CHEQUE, ignoreCase = true) ->
                    accountType.equals("Bank", ignoreCase = true)
                else -> true
            }
        }

        fun parsePositiveMoney(raw: String): BigDecimal? {
            val parsed = parseNonNegativeMoney(raw) ?: return null
            return if (parsed.compareTo(BigDecimal.ZERO) > 0) parsed else null
        }

        fun parseNonNegativeMoney(raw: String): BigDecimal? {
            val trimmed = raw.trim()
            if (trimmed.isEmpty()) return null
            val bd = trimmed.toBigDecimalOrNull() ?: return null
            if (bd.signum() < 0) return null
            if (bd.stripTrailingZeros().scale() > 2) return null
            if (bd > SavingsLimits.MAX_AMOUNT) return null
            return bd.setScale(2)
        }

        fun validateOptionalDate(raw: String, label: String): String? {
            val trimmed = raw.trim()
            if (trimmed.isEmpty()) return null
            return try {
                LocalDate.parse(trimmed)
                null
            } catch (_: DateTimeParseException) {
                "$label must use YYYY-MM-DD format."
            }
        }

        fun extractMetadataString(metadataJson: String?, key: String): String? {
            if (metadataJson.isNullOrBlank()) return null
            return try {
                val obj = MuhaasibJson.instance.decodeFromString(JsonObject.serializer(), metadataJson)
                obj.entries.firstOrNull { it.key.equals(key, ignoreCase = true) }
                    ?.value?.jsonPrimitive?.contentOrNull
            } catch (_: Exception) {
                null
            }
        }
    }
}
