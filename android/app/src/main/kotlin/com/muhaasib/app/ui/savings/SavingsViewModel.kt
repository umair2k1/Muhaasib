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
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SavingsCloseDraft(
    val customerId: String,
    val customerName: String,
    val currentBalance: BigDecimal,
    val reason: String = "",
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

    // Action state & dialogs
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
                    _uiState.update {
                        it.copy(
                            isOwner = session?.isOwner == true,
                            activeBranchId = session?.activeBranchId,
                            branches = branches,
                        )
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
            SavingsTab.APPROVALS -> loadApprovals()
            SavingsTab.POLICY -> {
                loadPolicy()
                loadProducts()
            }
        }
    }

    fun refreshAll() {
        val gen = currentGeneration()
        loadAccounts(gen)
        loadPolicy(gen)
        loadPaymentAccounts(gen)
        loadGifts(gen)
        loadApprovals(gen)
        if (_uiState.value.selectedTab == SavingsTab.POLICY || _uiState.value.giftDraft != null) {
            loadProducts()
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
        val state = _uiState.value
        _uiState.update { it.copy(isLoadingAccounts = true, accountsError = null) }
        viewModelScope.launch {
            val result = savingsRepository.getAccounts(
                status = state.statusFilter,
                search = state.searchQuery,
                expectedGeneration = expectedGen,
            )
            if (expectedGen != currentGeneration()) return@launch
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
        _uiState.update {
            it.copy(
                selectedCustomerId = null,
                selectedCustomerNameHint = null,
                selectedCustomerNotEnrolled = false,
                selectedSummary = null,
                selectedLedger = emptyList(),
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
        val state = _uiState.value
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
            if (expectedGen != currentGeneration() || _uiState.value.selectedCustomerId != customerId) return@launch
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
                        fromDate = state.ledgerFromDate.trim().takeIf { it.isNotEmpty() },
                        toDate = state.ledgerToDate.trim().takeIf { it.isNotEmpty() },
                        expectedGeneration = expectedGen,
                    )
                    if (expectedGen != currentGeneration() || _uiState.value.selectedCustomerId != customerId) return@launch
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
        val customerFilter = _uiState.value.giftsCustomerFilterId
        _uiState.update { it.copy(isLoadingGifts = true, giftsError = null) }
        viewModelScope.launch {
            val result = savingsRepository.getGifts(
                customerId = customerFilter,
                expectedGeneration = expectedGen,
            )
            if (expectedGen != currentGeneration()) return@launch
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

    fun loadApprovals(expectedGen: Long = currentGeneration()) {
        val state = _uiState.value
        _uiState.update { it.copy(isLoadingApprovals = true, approvalsError = null) }
        viewModelScope.launch {
            val result = savingsRepository.listSavingsApprovals(
                decision = state.approvalDecisionFilter,
                operationType = state.approvalOperationFilter,
                expectedGeneration = expectedGen,
            )
            if (expectedGen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    val savingsOps = SavingsLimits.approvalOperationTypes.toSet()
                    val filtered = result.value.items.orEmpty().filter { req ->
                        req.operationType in savingsOps
                    }
                    _uiState.update {
                        it.copy(approvals = filtered, isLoadingApprovals = false, approvalsError = null)
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingApprovals = false, approvalsError = result.error)
                }
            }
        }
    }

    fun setApprovalDecisionFilter(decision: String?) {
        _uiState.update { it.copy(approvalDecisionFilter = decision) }
        loadApprovals()
    }

    fun setApprovalOperationFilter(operationType: String?) {
        _uiState.update { it.copy(approvalOperationFilter = operationType) }
        loadApprovals()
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
        val branchId = _uiState.value.activeBranchId
        viewModelScope.launch {
            val result = cashRepository.getAccounts(
                branchId = branchId,
                includeInactive = false,
                expectedGeneration = expectedGen,
            )
            if (expectedGen != currentGeneration()) return@launch
            if (result is AppResult.Success) {
                _uiState.update { it.copy(paymentAccounts = result.value) }
            }
        }
    }

    fun loadProducts(search: String? = null) {
        val expectedGen = currentGeneration()
        _uiState.update { it.copy(isLoadingProducts = true, productsError = null) }
        viewModelScope.launch {
            val result = savingsRepository.listProductsForSavings(search = search)
            if (expectedGen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> _uiState.update {
                    it.copy(products = result.value, isLoadingProducts = false, productsError = null)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingProducts = false, productsError = result.error)
                }
            }
        }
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
        _uiState.update { it.copy(enrollDraft = SavingsEnrollDraft(customerId = preselectedCustomerId)) }
    }

    fun updateEnrollCustomer(customerId: String) {
        _uiState.update { st ->
            st.copy(enrollDraft = st.enrollDraft?.copy(customerId = customerId, lastError = null))
        }
    }

    fun dismissEnrollDialog() {
        _uiState.update { it.copy(enrollDraft = null) }
    }

    fun submitEnroll(customerIdOverride: String? = null, isReopen: Boolean = false) {
        val draft = _uiState.value.enrollDraft
        val customerId = customerIdOverride?.trim()?.takeIf { it.isNotEmpty() }
            ?: draft?.customerId?.trim()?.takeIf { it.isNotEmpty() }
            ?: run {
                _uiState.update { st ->
                    st.copy(enrollDraft = st.enrollDraft?.copy(lastError = localValidationError("Select a customer to enroll.")))
                }
                return
            }
        val key = draft?.idempotencyKey ?: UUID.randomUUID().toString()
        val gen = currentGeneration()
        _uiState.update { it.copy(isSubmittingAction = true, actionError = null) }
        viewModelScope.launch {
            val result = savingsRepository.enroll(customerId, idempotencyKey = key, expectedGeneration = gen)
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(isSubmittingAction = false, enrollDraft = null)
                    }
                    _events.tryEmit(if (isReopen) SavingsEvent.ACCOUNT_REOPENED else SavingsEvent.CUSTOMER_ENROLLED)
                    loadAccounts(gen)
                    loadCustomerDetail(customerId, result.value.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    st.copy(
                        isSubmittingAction = false,
                        actionError = if (draft == null) result.error else null,
                        enrollDraft = st.enrollDraft?.copy(isLockedForRetry = lock, lastError = result.error),
                    )
                }
            }
        }
    }

    fun openCloseDialog(summary: CustomerSavingsSummaryDto) {
        if (!_uiState.value.isOwner) return
        val customerId = summary.customerId ?: return
        _uiState.update {
            it.copy(
                closeDraft = SavingsCloseDraft(
                    customerId = customerId,
                    customerName = summary.customerName.orEmpty(),
                    currentBalance = summary.reconciliation?.balance ?: BigDecimal.ZERO,
                ),
            )
        }
    }

    fun updateCloseReason(reason: String) {
        _uiState.update { st ->
            st.copy(closeDraft = st.closeDraft?.copy(reason = reason, lastError = null))
        }
    }

    fun dismissCloseDialog() {
        _uiState.update { it.copy(closeDraft = null) }
    }

    fun submitCloseAccount() {
        val draft = _uiState.value.closeDraft ?: return
        if (!_uiState.value.isOwner) return
        if (draft.currentBalance.compareTo(BigDecimal.ZERO) > 0) {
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
                idempotencyKey = draft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update { it.copy(isSubmittingAction = false, closeDraft = null) }
                    _events.tryEmit(SavingsEvent.ACCOUNT_CLOSED)
                    loadAccounts(gen)
                    loadCustomerDetail(draft.customerId, draft.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    st.copy(
                        isSubmittingAction = false,
                        closeDraft = st.closeDraft?.copy(isLockedForRetry = lock, lastError = result.error),
                    )
                }
            }
        }
    }

    // --- Deposit ---

    fun openDepositDialog(summary: CustomerSavingsSummaryDto) {
        val customerId = summary.customerId ?: return
        _uiState.update {
            it.copy(
                depositDraft = SavingsDepositDraft(
                    customerId = customerId,
                    customerName = summary.customerName.orEmpty(),
                    branchId = it.activeBranchId,
                ),
            )
        }
    }

    fun updateDepositDraft(transform: (SavingsDepositDraft) -> SavingsDepositDraft) {
        _uiState.update { st ->
            val current = st.depositDraft ?: return@update st
            if (current.isLockedForRetry) return@update st
            st.copy(depositDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissDepositDialog() {
        _uiState.update { it.copy(depositDraft = null) }
    }

    fun discardDepositRetry() {
        _uiState.update { st ->
            val current = st.depositDraft ?: return@update st
            st.copy(
                depositDraft = current.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitDeposit() {
        val draft = _uiState.value.depositDraft ?: return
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
                    _uiState.update { it.copy(isSubmittingAction = false, depositDraft = null) }
                    _events.tryEmit(SavingsEvent.DEPOSIT_RECORDED)
                    loadAccounts(gen)
                    loadCustomerDetail(draft.customerId, draft.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    st.copy(
                        isSubmittingAction = false,
                        depositDraft = st.depositDraft?.copy(isLockedForRetry = lock, lastError = result.error),
                    )
                }
            }
        }
    }

    // --- Bonus (Owner-only) ---

    fun openBonusDialog(summary: CustomerSavingsSummaryDto) {
        if (!_uiState.value.isOwner) return
        val customerId = summary.customerId ?: return
        _uiState.update {
            it.copy(
                bonusDraft = SavingsBonusDraft(
                    customerId = customerId,
                    customerName = summary.customerName.orEmpty(),
                    branchId = it.activeBranchId,
                ),
            )
        }
    }

    fun updateBonusDraft(transform: (SavingsBonusDraft) -> SavingsBonusDraft) {
        _uiState.update { st ->
            val current = st.bonusDraft ?: return@update st
            if (current.isLockedForRetry) return@update st
            st.copy(bonusDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissBonusDialog() {
        _uiState.update { it.copy(bonusDraft = null) }
    }

    fun discardBonusRetry() {
        _uiState.update { st ->
            val current = st.bonusDraft ?: return@update st
            st.copy(
                bonusDraft = current.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitBonus() {
        val draft = _uiState.value.bonusDraft ?: return
        if (!_uiState.value.isOwner) return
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
                    _uiState.update { it.copy(isSubmittingAction = false, bonusDraft = null) }
                    _events.tryEmit(SavingsEvent.BONUS_RECORDED)
                    loadAccounts(gen)
                    loadCustomerDetail(draft.customerId, draft.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    st.copy(
                        isSubmittingAction = false,
                        bonusDraft = st.bonusDraft?.copy(isLockedForRetry = lock, lastError = result.error),
                    )
                }
            }
        }
    }

    // --- Withdrawal (Owner executes directly; non-owner requests approval or executes approved) ---

    fun openWithdrawalDialog(summary: CustomerSavingsSummaryDto) {
        val accountId = summary.accountId ?: return
        val customerId = summary.customerId ?: return
        _uiState.update {
            it.copy(
                withdrawalDraft = SavingsWithdrawalDraft(
                    savingsAccountId = accountId,
                    customerId = customerId,
                    customerName = summary.customerName.orEmpty(),
                    availableBalance = summary.reconciliation?.balance ?: BigDecimal.ZERO,
                    branchId = it.activeBranchId,
                ),
            )
        }
    }

    fun updateWithdrawalDraft(transform: (SavingsWithdrawalDraft) -> SavingsWithdrawalDraft) {
        _uiState.update { st ->
            val current = st.withdrawalDraft ?: return@update st
            if (current.isLockedForRetry) return@update st
            st.copy(withdrawalDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissWithdrawalDialog() {
        _uiState.update { it.copy(withdrawalDraft = null) }
    }

    fun discardWithdrawalRetry() {
        _uiState.update { st ->
            val current = st.withdrawalDraft ?: return@update st
            st.copy(
                withdrawalDraft = current.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitWithdrawal(requestApprovalOnly: Boolean = false) {
        val draft = _uiState.value.withdrawalDraft ?: return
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
            if (requestApprovalOnly) {
                val result = savingsRepository.requestSavingsApproval(
                    operationType = ApprovalOperationTypes.SAVINGS_WITHDRAWAL,
                    savingsAccountId = draft.savingsAccountId,
                    customerName = draft.customerName,
                    amount = amount!!,
                    branchId = draft.branchId,
                    reason = draft.notes,
                    paymentMode = draft.paymentMode,
                    expectedGeneration = gen,
                )
                if (gen != currentGeneration()) return@launch
                when (result) {
                    is AppResult.Success -> {
                        _uiState.update { it.copy(isSubmittingAction = false, withdrawalDraft = null) }
                        _events.tryEmit(SavingsEvent.APPROVAL_REQUESTED)
                        loadApprovals(gen)
                    }
                    is AppResult.Failure -> _uiState.update { st ->
                        st.copy(
                            isSubmittingAction = false,
                            withdrawalDraft = st.withdrawalDraft?.copy(lastError = result.error),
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
                    _uiState.update { it.copy(isSubmittingAction = false, withdrawalDraft = null) }
                    _events.tryEmit(SavingsEvent.WITHDRAWAL_RECORDED)
                    loadAccounts(gen)
                    loadApprovals(gen)
                    loadCustomerDetail(draft.customerId, draft.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    st.copy(
                        isSubmittingAction = false,
                        withdrawalDraft = st.withdrawalDraft?.copy(isLockedForRetry = lock, lastError = result.error),
                    )
                }
            }
        }
    }

    // --- Transfer (C2C) ---

    fun openTransferDialog(summary: CustomerSavingsSummaryDto) {
        val accountId = summary.accountId ?: return
        val customerId = summary.customerId ?: return
        _uiState.update {
            it.copy(
                transferDraft = SavingsTransferDraft(
                    fromAccountId = accountId,
                    fromCustomerId = customerId,
                    fromCustomerName = summary.customerName.orEmpty(),
                    availableBalance = summary.reconciliation?.balance ?: BigDecimal.ZERO,
                    branchId = it.activeBranchId,
                ),
            )
        }
    }

    fun updateTransferDraft(transform: (SavingsTransferDraft) -> SavingsTransferDraft) {
        _uiState.update { st ->
            val current = st.transferDraft ?: return@update st
            if (current.isLockedForRetry) return@update st
            st.copy(transferDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissTransferDialog() {
        _uiState.update { it.copy(transferDraft = null) }
    }

    fun discardTransferRetry() {
        _uiState.update { st ->
            val current = st.transferDraft ?: return@update st
            st.copy(
                transferDraft = current.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitTransfer(requestApprovalOnly: Boolean = false) {
        val draft = _uiState.value.transferDraft ?: return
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
            if (requestApprovalOnly) {
                val result = savingsRepository.requestSavingsApproval(
                    operationType = ApprovalOperationTypes.SAVINGS_TRANSFER,
                    savingsAccountId = draft.fromAccountId,
                    customerName = draft.fromCustomerName,
                    amount = amount!!,
                    branchId = draft.branchId,
                    reason = draft.notes,
                    toCustomerId = draft.toCustomerId,
                    toCustomerName = draft.toCustomerName,
                    expectedGeneration = gen,
                )
                if (gen != currentGeneration()) return@launch
                when (result) {
                    is AppResult.Success -> {
                        _uiState.update { it.copy(isSubmittingAction = false, transferDraft = null) }
                        _events.tryEmit(SavingsEvent.APPROVAL_REQUESTED)
                        loadApprovals(gen)
                    }
                    is AppResult.Failure -> _uiState.update { st ->
                        st.copy(
                            isSubmittingAction = false,
                            transferDraft = st.transferDraft?.copy(lastError = result.error),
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
                    _uiState.update { it.copy(isSubmittingAction = false, transferDraft = null) }
                    _events.tryEmit(SavingsEvent.TRANSFER_RECORDED)
                    loadAccounts(gen)
                    loadApprovals(gen)
                    loadCustomerDetail(draft.fromCustomerId, draft.fromCustomerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    st.copy(
                        isSubmittingAction = false,
                        transferDraft = st.transferDraft?.copy(isLockedForRetry = lock, lastError = result.error),
                    )
                }
            }
        }
    }

    // --- Settle Against Udhaar ---

    fun openUdhaarSettlementDialog(summary: CustomerSavingsSummaryDto) {
        val accountId = summary.accountId ?: return
        val customerId = summary.customerId ?: return
        val udhaar = summary.udhaarBalance ?: BigDecimal.ZERO
        val savings = summary.reconciliation?.balance ?: BigDecimal.ZERO
        _uiState.update {
            it.copy(
                udhaarSettlementDraft = SavingsUdhaarSettlementDraft(
                    savingsAccountId = accountId,
                    customerId = customerId,
                    customerName = summary.customerName.orEmpty(),
                    availableSavings = savings,
                    outstandingUdhaar = udhaar,
                    branchId = it.activeBranchId,
                ),
            )
        }
    }

    fun updateUdhaarSettlementDraft(transform: (SavingsUdhaarSettlementDraft) -> SavingsUdhaarSettlementDraft) {
        _uiState.update { st ->
            val current = st.udhaarSettlementDraft ?: return@update st
            if (current.isLockedForRetry) return@update st
            st.copy(udhaarSettlementDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissUdhaarSettlementDialog() {
        _uiState.update { it.copy(udhaarSettlementDraft = null) }
    }

    fun discardUdhaarSettlementRetry() {
        _uiState.update { st ->
            val current = st.udhaarSettlementDraft ?: return@update st
            st.copy(
                udhaarSettlementDraft = current.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitUdhaarSettlement(requestApprovalOnly: Boolean = false) {
        val draft = _uiState.value.udhaarSettlementDraft ?: return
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
            if (requestApprovalOnly) {
                val result = savingsRepository.requestSavingsApproval(
                    operationType = ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT,
                    savingsAccountId = draft.savingsAccountId,
                    customerName = draft.customerName,
                    amount = amount!!,
                    branchId = draft.branchId,
                    reason = draft.notes,
                    expectedGeneration = gen,
                )
                if (gen != currentGeneration()) return@launch
                when (result) {
                    is AppResult.Success -> {
                        _uiState.update { it.copy(isSubmittingAction = false, udhaarSettlementDraft = null) }
                        _events.tryEmit(SavingsEvent.APPROVAL_REQUESTED)
                        loadApprovals(gen)
                    }
                    is AppResult.Failure -> _uiState.update { st ->
                        st.copy(
                            isSubmittingAction = false,
                            udhaarSettlementDraft = st.udhaarSettlementDraft?.copy(lastError = result.error),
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
                    _uiState.update { it.copy(isSubmittingAction = false, udhaarSettlementDraft = null) }
                    _events.tryEmit(SavingsEvent.UDHAAR_SETTLED)
                    loadAccounts(gen)
                    loadApprovals(gen)
                    loadCustomerDetail(draft.customerId, draft.customerName, gen)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    st.copy(
                        isSubmittingAction = false,
                        udhaarSettlementDraft = st.udhaarSettlementDraft?.copy(isLockedForRetry = lock, lastError = result.error),
                    )
                }
            }
        }
    }

    // --- Execute Approved Savings Request ---

    fun openExecuteApprovedRequest(request: ApprovalRequestDto) {
        if (!request.decision.equals(ApprovalDecisions.APPROVED, ignoreCase = true)) return
        val approvalId = request.id ?: return
        val accountId = request.entityId ?: return
        val account = _uiState.value.accounts.firstOrNull { it.id == accountId }
        val customerId = account?.customerId
            ?: _uiState.value.selectedSummary?.takeIf { it.accountId == accountId }?.customerId
        if (customerId.isNullOrBlank()) {
            _uiState.update {
                it.copy(actionError = localValidationError("Savings account for this approval could not be found. Refresh Accounts and try again."))
            }
            return
        }
        val customerName = account?.customerName
            ?: _uiState.value.selectedSummary?.customerName
            ?: extractMetadataString(request.metadataJson, "customerName").orEmpty()
        val amountText = request.requestedValue?.stripTrailingZeros()?.toPlainString().orEmpty()
        val availableBalance = account?.balance ?: _uiState.value.selectedSummary?.reconciliation?.balance ?: BigDecimal.ZERO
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
                val udhaar = account?.udhaarBalance
                    ?: _uiState.value.selectedSummary?.udhaarBalance
                    ?: BigDecimal.ZERO
                _uiState.update {
                    it.copy(
                        udhaarSettlementDraft = SavingsUdhaarSettlementDraft(
                            savingsAccountId = accountId,
                            customerId = customerId,
                            customerName = customerName,
                            availableSavings = availableBalance,
                            outstandingUdhaar = udhaar,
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
        if (_uiState.value.products.isEmpty()) {
            loadProducts()
        }
        _uiState.update {
            it.copy(
                giftDraft = SavingsGiftDraft(
                    customerId = customerId,
                    customerName = customerName,
                    branchId = it.activeBranchId,
                ),
            )
        }
    }

    fun updateGiftDraft(transform: (SavingsGiftDraft) -> SavingsGiftDraft) {
        _uiState.update { st ->
            val current = st.giftDraft ?: return@update st
            if (current.isLockedForRetry) return@update st
            st.copy(giftDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissGiftDialog() {
        _uiState.update { it.copy(giftDraft = null) }
    }

    fun discardGiftRetry() {
        _uiState.update { st ->
            val current = st.giftDraft ?: return@update st
            st.copy(
                giftDraft = current.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    isLockedForRetry = false,
                    lastError = null,
                ),
            )
        }
    }

    fun submitGift() {
        val draft = _uiState.value.giftDraft ?: return
        val quantity = draft.quantityText.trim().toIntOrNull()
        val estValue = parseNonNegativeMoney(draft.estimatedValueText)
        val validationMsg = when {
            draft.customerId.isBlank() -> "Select a customer."
            draft.branchId.isNullOrBlank() -> "Select a shop/branch."
            draft.itemDescription.trim().isEmpty() -> "Enter a gift item description."
            draft.itemDescription.length > SavingsLimits.MAX_ITEM_DESCRIPTION_LENGTH ->
                "Item description must be at most ${SavingsLimits.MAX_ITEM_DESCRIPTION_LENGTH} characters."
            quantity == null || quantity <= 0 -> "Enter a positive quantity."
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
                    _uiState.update { it.copy(isSubmittingAction = false, giftDraft = null) }
                    _events.tryEmit(SavingsEvent.GIFT_RECORDED)
                    loadGifts(gen)
                    if (_uiState.value.selectedCustomerId == draft.customerId) {
                        loadCustomerDetail(draft.customerId, draft.customerName, gen)
                    }
                }
                is AppResult.Failure -> _uiState.update { st ->
                    val lock = isIndeterminateError(result.error)
                    st.copy(
                        isSubmittingAction = false,
                        giftDraft = st.giftDraft?.copy(isLockedForRetry = lock, lastError = result.error),
                    )
                }
            }
        }
    }

    // --- Policy Settings (Owner-only) ---

    fun openPolicyDialog() {
        if (!_uiState.value.isOwner) return
        val current = _uiState.value.policy
        _uiState.update {
            it.copy(
                policyDraft = SavingsPolicyDraft(
                    benefitDiscountPercentText = (current.benefitDiscountPercent ?: SavingsLimits.DEFAULT_BENEFIT_DISCOUNT_PERCENT)
                        .toPlainString(),
                    allowDiscountStacking = current.allowDiscountStacking == true,
                ),
            )
        }
    }

    fun updatePolicyDraft(transform: (SavingsPolicyDraft) -> SavingsPolicyDraft) {
        _uiState.update { st ->
            val current = st.policyDraft ?: return@update st
            st.copy(policyDraft = transform(current).copy(lastError = null))
        }
    }

    fun dismissPolicyDialog() {
        _uiState.update { it.copy(policyDraft = null) }
    }

    fun submitPolicy() {
        val draft = _uiState.value.policyDraft ?: return
        if (!_uiState.value.isOwner) return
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
                        )
                    }
                    _events.tryEmit(SavingsEvent.POLICY_UPDATED)
                }
                is AppResult.Failure -> _uiState.update { st ->
                    st.copy(
                        isSubmittingAction = false,
                        policyDraft = st.policyDraft?.copy(lastError = result.error),
                    )
                }
            }
        }
    }

    // --- Special Product Price (Owner-only) ---

    fun openSpecialPriceDialog(product: ProductDto, variant: ProductVariantDto? = null) {
        if (!_uiState.value.isOwner) return
        val productId = product.id ?: return
        val currentPrice = variant?.savingsSpecialPrice ?: product.savingsSpecialPrice
        _uiState.update {
            it.copy(
                specialPriceDraft = SavingsSpecialPriceDraft(
                    productId = productId,
                    productName = product.name.orEmpty(),
                    productVariantId = variant?.id,
                    variantName = variant?.name,
                    regularSellPrice = variant?.sellPrice ?: product.sellPrice,
                    specialPriceText = currentPrice?.toPlainString().orEmpty(),
                ),
            )
        }
    }

    fun updateSpecialPriceText(text: String) {
        _uiState.update { st ->
            st.copy(specialPriceDraft = st.specialPriceDraft?.copy(specialPriceText = text, lastError = null))
        }
    }

    fun dismissSpecialPriceDialog() {
        _uiState.update { it.copy(specialPriceDraft = null) }
    }

    fun submitSpecialPrice(clearPrice: Boolean = false) {
        val draft = _uiState.value.specialPriceDraft ?: return
        if (!_uiState.value.isOwner) return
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
                idempotencyKey = draft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update { it.copy(isSubmittingAction = false, specialPriceDraft = null) }
                    _events.tryEmit(SavingsEvent.SPECIAL_PRICE_UPDATED)
                    loadProducts()
                }
                is AppResult.Failure -> _uiState.update { st ->
                    st.copy(
                        isSubmittingAction = false,
                        specialPriceDraft = st.specialPriceDraft?.copy(lastError = result.error),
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
