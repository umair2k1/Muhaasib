package com.muhaasib.app.ui.expenses

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.DocumentAttachmentDto
import com.muhaasib.app.api.generated.models.ExpenseCategoryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.ExpenseApprovalMetadata
import com.muhaasib.app.data.repository.ExpenseAttachmentValidator
import com.muhaasib.app.data.repository.ExpenseDto
import com.muhaasib.app.data.repository.ExpensePaymentModes
import com.muhaasib.app.data.repository.ExpensesRepository
import com.muhaasib.app.data.repository.MonthlyExpenseTotalDto
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.math.BigDecimal
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeParseException
import java.util.UUID
import javax.inject.Inject

enum class ExpensesTab {
    EXPENSES,
    CATEGORIES,
}

enum class ExpenseStatusFilter {
    ALL,
    APPROVED,
    PENDING_APPROVAL,
}

enum class ExpenseEvent {
    EXPENSE_CREATED,
    EXPENSE_CREATED_ATTACHMENT_FAILED,
    ATTACHMENT_UPLOADED,
    APPROVAL_REQUESTED,
    CATEGORY_CREATED,
    CATEGORY_UPDATED,
    CATEGORY_DEACTIVATED,
    CATEGORY_ACTIVATED,
}

private object ExpenseErrorSections {
    const val EXPENSES = "expenses"
    const val MONTHLY_TOTAL = "monthly_total"
    const val CATEGORIES = "categories"
    const val ACCOUNTS = "accounts"
    const val PENDING_APPROVALS = "pending_approvals"
    const val APPROVED_APPROVALS = "approved_approvals"
    const val CONSUMED_APPROVALS = "consumed_approvals"
}

data class PendingReceiptAttachment(
    val fileName: String,
    val contentType: String,
    val bytes: ByteArray,
) {
    override fun equals(other: Any?): Boolean {
        if (this === other) return true
        if (other !is PendingReceiptAttachment) return false
        return fileName == other.fileName &&
            contentType == other.contentType &&
            bytes.contentEquals(other.bytes)
    }

    override fun hashCode(): Int {
        var result = fileName.hashCode()
        result = 31 * result + contentType.hashCode()
        result = 31 * result + bytes.contentHashCode()
        return result
    }
}

data class QuickExpenseDraft(
    val description: String = "",
    val amountText: String = "",
    val categoryId: String? = null,
    val categoryName: String = "",
    val expenseDate: String = "",
    val paymentMode: String = ExpensePaymentModes.CASH,
    val paymentAccountId: String? = null,
    val notes: String = "",
    val approvalRequestId: String? = null,
    val approvalBranchId: String? = null,
    val attachment: PendingReceiptAttachment? = null,
    val approvalRequiredMessage: String? = null,
    val approvalReason: String = "",
    val createdExpenseIdPendingAttachment: String? = null,
    val isOutcomeUnresolved: Boolean = false,
    val createIdempotencyKey: String = UUID.randomUUID().toString(),
    val attachmentIdempotencyKey: String = UUID.randomUUID().toString(),
) {
    val isApprovalLocked: Boolean get() = !approvalRequestId.isNullOrBlank()
    val hasPreservedAttempt: Boolean get() = isOutcomeUnresolved || !createdExpenseIdPendingAttachment.isNullOrBlank()
}

data class ExpensesUiState(
    val session: StoredSession? = null,
    val activeBranchId: String? = null,
    val selectedTab: ExpensesTab = ExpensesTab.EXPENSES,
    val statusFilter: ExpenseStatusFilter = ExpenseStatusFilter.ALL,
    val branchScoped: Boolean = true,
    val fromDate: String = "",
    val toDate: String = "",
    val selectedCategoryFilter: String? = null,
    val expenses: List<ExpenseDto> = emptyList(),
    val totalCount: Int = 0,
    val page: Int = 1,
    val pageSize: Int = ExpensesRepository.DEFAULT_PAGE_SIZE,
    val monthlyTotal: MonthlyExpenseTotalDto? = null,
    val pendingApprovals: List<ApprovalRequestDto> = emptyList(),
    val pendingApprovalsTotalCount: Int = 0,
    val pendingApprovalsPage: Int = 1,
    val approvedApprovals: List<ApprovalRequestDto> = emptyList(),
    val approvedApprovalsTotalCount: Int = 0,
    val approvedApprovalsPage: Int = 1,
    val knownUsedApprovalIds: Set<String> = emptySet(),
    val categories: List<ExpenseCategoryDto> = emptyList(),
    val paymentAccounts: List<FinancialAccountDto> = emptyList(),
    val isLoading: Boolean = false,
    val isLoadingMore: Boolean = false,
    val isLoadingMoreApprovals: Boolean = false,
    val isSubmitting: Boolean = false,
    val isCategoriesLoading: Boolean = false,
    val error: ApiError? = null,
    val sectionErrors: Map<String, ApiError> = emptyMap(),
    val actionError: ApiError? = null,
    val showCreateDialog: Boolean = false,
    val createDraft: QuickExpenseDraft = QuickExpenseDraft(),
    val selectedExpense: ExpenseDto? = null,
    val selectedExpenseAttachments: List<DocumentAttachmentDto> = emptyList(),
    val isAttachmentsLoading: Boolean = false,
    val isUploadingAttachment: Boolean = false,
    val detailAttachmentError: ApiError? = null,
    val detailPendingAttachment: PendingReceiptAttachment? = null,
    val detailAttachmentIdempotencyKey: String = UUID.randomUUID().toString(),
    val showCategoryDialog: Boolean = false,
    val editingCategory: ExpenseCategoryDto? = null,
    val categoryNameInput: String = "",
    val categoryIdempotencyKey: String = UUID.randomUUID().toString(),
) {
    val isOwner: Boolean get() = session?.isOwner == true
    val hasMore: Boolean get() = expenses.size < totalCount
    val hasMorePendingApprovals: Boolean get() = pendingApprovals.size < pendingApprovalsTotalCount
    val hasMoreApprovedApprovals: Boolean get() = approvedApprovals.size < approvedApprovalsTotalCount
    val activeCategories: List<ExpenseCategoryDto> get() = categories.filter { it.isActive == true }
    val effectiveError: ApiError? get() = error ?: sectionErrors.values.firstOrNull()
    val usedApprovalIds: Set<String>
        get() = knownUsedApprovalIds +
            expenses.mapNotNull { it.approvalRequestId?.trim()?.takeIf(String::isNotEmpty) }
    val pendingApprovalCount: Int get() = maxOf(pendingApprovalsTotalCount, pendingApprovals.size)
    val effectiveDraftBranchId: String? get() = createDraft.approvalBranchId ?: activeBranchId
    val compatibleAccountsForDraft: List<FinancialAccountDto>
        get() = paymentAccounts.filter {
            ExpensePaymentModes.isAccountCompatible(it, createDraft.paymentMode, effectiveDraftBranchId)
        }
}

@HiltViewModel
class ExpensesViewModel internal constructor(
    private val authRepository: AuthRepository,
    private val expensesRepository: ExpensesRepository,
    private val clockProvider: ClockProvider,
    private val zoneId: ZoneId,
) : ViewModel() {

    @Inject
    constructor(
        authRepository: AuthRepository,
        expensesRepository: ExpensesRepository,
        clockProvider: ClockProvider,
    ) : this(authRepository, expensesRepository, clockProvider, ZoneId.systemDefault())

    private val _uiState = MutableStateFlow(
        run {
            val today = todayDate()
            ExpensesUiState(
                fromDate = today.withDayOfMonth(1).toString(),
                toDate = today.toString(),
            )
        },
    )
    val uiState: StateFlow<ExpensesUiState> = _uiState.asStateFlow()

    private val _events = MutableSharedFlow<ExpenseEvent>(extraBufferCapacity = 8)
    val events: SharedFlow<ExpenseEvent> = _events.asSharedFlow()

    // Independent per-section sequence counters so a narrow filter/mutation never clobbers or discards other sections.
    private var expenseListSeq = 0L
    private var monthlyTotalSeq = 0L
    private var categorySeq = 0L
    private var accountsSeq = 0L
    private var approvalsSeq = 0L
    private var consumedApprovalsSeq = 0L
    private var detailRequestSeq = 0L

    // In-session receipt retention keyed by ApprovalRequestId so workers do not lose captured receipts
    // between requesting ExpenseThreshold approval and posting once the Owner approves.
    private val retainedApprovalReceipts = mutableMapOf<String, PendingReceiptAttachment>()

    private var lastObservedUserId: String? = null
    private var lastObservedBranchId: String? = null

    init {
        viewModelScope.launch {
            authRepository.session
                .collect {
                    val (gen, session) = authRepository.sessionSnapshotWithGeneration()
                    if (session == null) {
                        lastObservedUserId = null
                        lastObservedBranchId = null
                        retainedApprovalReceipts.clear()
                        invalidateAllSequences()
                        _uiState.update {
                            val today = todayDate()
                            ExpensesUiState(
                                fromDate = today.withDayOfMonth(1).toString(),
                                toDate = today.toString(),
                            )
                        }
                        return@collect
                    }

                    val userChanged = lastObservedUserId != session.userId
                    val branchChanged = lastObservedBranchId != session.activeBranchId
                    val roleChanged = _uiState.value.session?.isOwner != session.isOwner
                    lastObservedUserId = session.userId
                    lastObservedBranchId = session.activeBranchId

                    if (userChanged) {
                        retainedApprovalReceipts.clear()
                    }

                    _uiState.update { current ->
                        val effectiveTab = if (!session.isOwner && current.selectedTab == ExpensesTab.CATEGORIES) {
                            ExpensesTab.EXPENSES
                        } else {
                            current.selectedTab
                        }
                        if (!userChanged && !branchChanged) {
                            // Metadata/role refresh only: update live session without wiping loaded lists.
                            return@update current.copy(session = session, selectedTab = effectiveTab)
                        }
                        val nextDraft = when {
                            userChanged -> QuickExpenseDraft()
                            current.createDraft.hasPreservedAttempt -> current.createDraft
                            !current.createDraft.approvalBranchId.isNullOrBlank() -> current.createDraft
                            else -> current.createDraft.copy(
                                paymentAccountId = current.createDraft.paymentAccountId?.takeIf { acctId ->
                                    current.paymentAccounts.any { acct ->
                                        acct.id == acctId &&
                                            ExpensePaymentModes.isAccountCompatible(
                                                acct,
                                                current.createDraft.paymentMode,
                                                session.activeBranchId,
                                            )
                                    }
                                },
                            )
                        }
                        current.copy(
                            session = session,
                            activeBranchId = session.activeBranchId,
                            selectedTab = effectiveTab,
                            createDraft = nextDraft,
                            expenses = emptyList(),
                            totalCount = 0,
                            page = 1,
                            monthlyTotal = null,
                            pendingApprovals = emptyList(),
                            pendingApprovalsTotalCount = 0,
                            pendingApprovalsPage = 1,
                            approvedApprovals = emptyList(),
                            approvedApprovalsTotalCount = 0,
                            approvedApprovalsPage = 1,
                            knownUsedApprovalIds = emptySet(),
                            paymentAccounts = emptyList(),
                            isLoadingMore = false,
                            isLoadingMoreApprovals = false,
                            selectedExpense = null,
                            selectedExpenseAttachments = emptyList(),
                            detailPendingAttachment = null,
                            detailAttachmentError = null,
                            error = null,
                            sectionErrors = emptyMap(),
                            actionError = null,
                        )
                    }

                    if (userChanged || branchChanged) {
                        loadAll(expectedGen = gen)
                    } else if (roleChanged && _uiState.value.selectedTab == ExpensesTab.CATEGORIES) {
                        loadCategories(includeInactive = session.isOwner)
                    }
                }
        }
    }

    private fun invalidateAllSequences() {
        expenseListSeq++
        monthlyTotalSeq++
        categorySeq++
        accountsSeq++
        approvalsSeq++
        consumedApprovalsSeq++
        detailRequestSeq++
    }

    private fun todayDate(): LocalDate =
        Instant.ofEpochMilli(clockProvider.nowEpochMs()).atZone(zoneId).toLocalDate()

    fun selectTab(tab: ExpensesTab) {
        if (tab == ExpensesTab.CATEGORIES && !_uiState.value.isOwner) return
        _uiState.update { it.copy(selectedTab = tab, actionError = null) }
        if (tab == ExpensesTab.CATEGORIES) {
            loadCategories(includeInactive = true)
        }
    }

    fun selectStatusFilter(filter: ExpenseStatusFilter) {
        _uiState.update { it.copy(statusFilter = filter, error = null) }
        if (filter == ExpenseStatusFilter.PENDING_APPROVAL) {
            refreshApprovalsAndConsumed()
        }
    }

    fun setBranchScoped(scoped: Boolean) {
        if (_uiState.value.branchScoped == scoped) return
        _uiState.update { it.copy(branchScoped = scoped, page = 1, isLoadingMore = false, error = null) }
        loadAll()
    }

    fun setCategoryFilter(categoryName: String?) {
        val normalized = categoryName?.trim()?.takeIf { it.isNotEmpty() }
        if (_uiState.value.selectedCategoryFilter == normalized) return
        _uiState.update { it.copy(selectedCategoryFilter = normalized, page = 1, isLoadingMore = false, error = null) }
        loadExpenses(resetPage = true)
    }

    fun setDateRange(from: String, to: String) {
        val trimmedFrom = from.trim()
        val trimmedTo = to.trim()
        val parsedFrom = parseDateOrNull(trimmedFrom)
        val parsedTo = parseDateOrNull(trimmedTo)
        if (trimmedFrom.isNotEmpty() && parsedFrom == null) {
            _uiState.update {
                it.copy(error = ApiError("invalid_date", "From date must be in YYYY-MM-DD format."))
            }
            return
        }
        if (trimmedTo.isNotEmpty() && parsedTo == null) {
            _uiState.update {
                it.copy(error = ApiError("invalid_date", "To date must be in YYYY-MM-DD format."))
            }
            return
        }
        if (parsedFrom != null && parsedTo != null && parsedFrom.isAfter(parsedTo)) {
            _uiState.update {
                it.copy(error = ApiError("invalid_date_range", "From date cannot be after To date."))
            }
            return
        }
        _uiState.update {
            it.copy(fromDate = trimmedFrom, toDate = trimmedTo, page = 1, isLoadingMore = false, error = null)
        }
        loadExpenses(resetPage = true)
        loadMonthlyTotalForRange()
    }

    fun refresh() {
        loadAll()
    }

    fun loadMore() {
        val state = _uiState.value
        if (state.isLoading || state.isLoadingMore || !state.hasMore) return
        loadExpenses(resetPage = false)
    }

    fun loadMoreApprovals(decision: String) {
        val state = _uiState.value
        if (state.isLoadingMoreApprovals) return
        val nextPage = when (decision) {
            ApprovalDecisions.PENDING -> {
                if (!state.hasMorePendingApprovals) return
                state.pendingApprovalsPage + 1
            }
            ApprovalDecisions.APPROVED -> {
                if (!state.hasMoreApprovedApprovals) return
                state.approvedApprovalsPage + 1
            }
            else -> return
        }
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val branchFilter = effectiveBranchId(state)
        val expectedBranch = state.activeBranchId
        val reqSeq = approvalsSeq

        _uiState.update { it.copy(isLoadingMoreApprovals = true) }
        viewModelScope.launch {
            val res = expensesRepository.listExpenseApprovals(
                decision = decision,
                branchId = branchFilter,
                page = nextPage,
                pageSize = state.pageSize,
                expectedGeneration = gen,
            )
            if (!isCurrentContext(gen, expectedBranch) || reqSeq != approvalsSeq) return@launch
            when (res) {
                is AppResult.Success -> _uiState.update { current ->
                    if (decision == ApprovalDecisions.PENDING) {
                        val existing = current.pendingApprovals.mapNotNullTo(mutableSetOf()) { it.id }
                        current.copy(
                            isLoadingMoreApprovals = false,
                            pendingApprovals = current.pendingApprovals + res.value.items.orEmpty().filterNot { it.id in existing },
                            pendingApprovalsTotalCount = res.value.totalCount ?: current.pendingApprovalsTotalCount,
                            pendingApprovalsPage = res.value.page ?: nextPage,
                            sectionErrors = current.sectionErrors - ExpenseErrorSections.PENDING_APPROVALS,
                        )
                    } else {
                        val existing = current.approvedApprovals.mapNotNullTo(mutableSetOf()) { it.id }
                        current.copy(
                            isLoadingMoreApprovals = false,
                            approvedApprovals = current.approvedApprovals + res.value.items.orEmpty().filterNot { it.id in existing },
                            approvedApprovalsTotalCount = res.value.totalCount ?: current.approvedApprovalsTotalCount,
                            approvedApprovalsPage = res.value.page ?: nextPage,
                            sectionErrors = current.sectionErrors - ExpenseErrorSections.APPROVED_APPROVALS,
                        )
                    }
                }
                is AppResult.Failure -> _uiState.update { current ->
                    val sectionKey = if (decision == ApprovalDecisions.PENDING) {
                        ExpenseErrorSections.PENDING_APPROVALS
                    } else {
                        ExpenseErrorSections.APPROVED_APPROVALS
                    }
                    current.copy(
                        isLoadingMoreApprovals = false,
                        sectionErrors = current.sectionErrors + (sectionKey to res.error),
                    )
                }
            }
        }
    }

    fun dismissError() {
        _uiState.update { it.copy(error = null, sectionErrors = emptyMap()) }
    }

    fun dismissActionError() {
        _uiState.update { it.copy(actionError = null) }
    }

    fun reportAttachmentError(error: ApiError, forDetail: Boolean = false) {
        _uiState.update { current ->
            if (forDetail || (!current.showCreateDialog && current.selectedExpense != null)) {
                current.copy(detailAttachmentError = error)
            } else if (current.showCreateDialog) {
                current.copy(actionError = error)
            } else {
                current.copy(error = error)
            }
        }
    }

    private fun effectiveBranchId(state: ExpensesUiState = _uiState.value): String? =
        if (state.branchScoped) state.activeBranchId?.trim()?.takeIf { it.isNotEmpty() } else null

    private fun loadAll(expectedGen: Long? = null) {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        val targetGen = expectedGen ?: gen
        if (session == null || targetGen != gen) return
        _uiState.update {
            it.copy(
                isLoading = true,
                isLoadingMore = false,
                isLoadingMoreApprovals = false,
                error = null,
            )
        }
        loadExpenses(resetPage = true, expectedGen = targetGen)
        loadMonthlyTotalForRange(expectedGen = targetGen)
        loadCategories(includeInactive = session.isOwner, expectedGen = targetGen)
        loadPaymentAccounts(expectedGen = targetGen)
        refreshApprovalsAndConsumed(expectedGen = targetGen)
    }

    private fun loadExpenses(resetPage: Boolean, expectedGen: Long? = null) {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        val targetGen = expectedGen ?: gen
        if (session == null || targetGen != gen) return
        val reqSeq = ++expenseListSeq
        val state = _uiState.value
        val expectedBranch = state.activeBranchId
        val nextPage = if (resetPage) 1 else state.page + 1
        val branchFilter = effectiveBranchId(state)

        _uiState.update {
            it.copy(
                isLoading = resetPage,
                isLoadingMore = !resetPage,
                error = if (resetPage) null else it.error,
            )
        }

        viewModelScope.launch {
            val result = expensesRepository.listExpenses(
                from = state.fromDate.takeIf { it.isNotBlank() },
                to = state.toDate.takeIf { it.isNotBlank() },
                category = state.selectedCategoryFilter,
                branchId = branchFilter,
                page = nextPage,
                pageSize = state.pageSize,
                expectedGeneration = targetGen,
            )
            if (!isCurrentContext(targetGen, expectedBranch) || reqSeq != expenseListSeq) return@launch
            when (result) {
                is AppResult.Success -> _uiState.update { current ->
                    val merged = if (resetPage) {
                        result.value.items
                    } else {
                        val existingIds = current.expenses.mapTo(mutableSetOf()) { it.id }
                        current.expenses + result.value.items.filterNot { it.id in existingIds }
                    }
                    current.copy(
                        isLoading = false,
                        isLoadingMore = false,
                        expenses = merged,
                        totalCount = result.value.totalCount,
                        page = result.value.page,
                        sectionErrors = current.sectionErrors - ExpenseErrorSections.EXPENSES,
                    )
                }
                is AppResult.Failure -> _uiState.update { current ->
                    current.copy(
                        isLoading = false,
                        isLoadingMore = false,
                        sectionErrors = current.sectionErrors + (ExpenseErrorSections.EXPENSES to result.error),
                    )
                }
            }
        }
    }

    private fun loadMonthlyTotalForRange(expectedGen: Long? = null) {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        val targetGen = expectedGen ?: gen
        if (session == null || targetGen != gen) return
        val reqSeq = ++monthlyTotalSeq
        val state = _uiState.value
        val expectedBranch = state.activeBranchId
        val refDate = parseDateOrNull(state.toDate) ?: parseDateOrNull(state.fromDate) ?: todayDate()
        val branchFilter = effectiveBranchId(state)

        viewModelScope.launch {
            val result = expensesRepository.getMonthlyTotal(
                year = refDate.year,
                month = refDate.monthValue,
                branchId = branchFilter,
                expectedGeneration = targetGen,
            )
            if (!isCurrentContext(targetGen, expectedBranch) || reqSeq != monthlyTotalSeq) return@launch
            when (result) {
                is AppResult.Success -> _uiState.update { current ->
                    current.copy(
                        monthlyTotal = result.value,
                        sectionErrors = current.sectionErrors - ExpenseErrorSections.MONTHLY_TOTAL,
                    )
                }
                is AppResult.Failure -> _uiState.update { current ->
                    current.copy(
                        sectionErrors = current.sectionErrors + (ExpenseErrorSections.MONTHLY_TOTAL to result.error),
                    )
                }
            }
        }
    }

    private fun loadPaymentAccounts(expectedGen: Long? = null) {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        val targetGen = expectedGen ?: gen
        if (session == null || targetGen != gen) return
        val reqSeq = ++accountsSeq
        val state = _uiState.value
        val expectedBranch = state.activeBranchId
        val requestBranch = if (state.branchScoped) expectedBranch else null

        viewModelScope.launch {
            val result = expensesRepository.listPaymentAccounts(
                branchId = requestBranch,
                expectedGeneration = targetGen,
            )
            if (!isCurrentContext(targetGen, expectedBranch) || reqSeq != accountsSeq) return@launch
            when (result) {
                is AppResult.Success -> _uiState.update { current ->
                    current.copy(
                        paymentAccounts = result.value,
                        sectionErrors = current.sectionErrors - ExpenseErrorSections.ACCOUNTS,
                    )
                }
                is AppResult.Failure -> _uiState.update { current ->
                    current.copy(
                        sectionErrors = current.sectionErrors + (ExpenseErrorSections.ACCOUNTS to result.error),
                    )
                }
            }
        }
    }

    private fun refreshApprovalsAndConsumed(expectedGen: Long? = null) {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        val targetGen = expectedGen ?: gen
        if (session == null || targetGen != gen) return
        val reqSeq = ++approvalsSeq
        val consumedSeq = ++consumedApprovalsSeq
        val state = _uiState.value
        val expectedBranch = state.activeBranchId
        val branchFilter = effectiveBranchId(state)

        viewModelScope.launch {
            val pendingRes = expensesRepository.listExpenseApprovals(
                decision = ApprovalDecisions.PENDING,
                branchId = branchFilter,
                page = 1,
                pageSize = state.pageSize,
                expectedGeneration = targetGen,
            )
            if (!isCurrentContext(targetGen, expectedBranch) || reqSeq != approvalsSeq) return@launch
            _uiState.update { current ->
                when (pendingRes) {
                    is AppResult.Success -> current.copy(
                        isLoadingMoreApprovals = false,
                        pendingApprovals = pendingRes.value.items.orEmpty(),
                        pendingApprovalsTotalCount = pendingRes.value.totalCount ?: pendingRes.value.items.orEmpty().size,
                        pendingApprovalsPage = pendingRes.value.page ?: 1,
                        sectionErrors = current.sectionErrors - ExpenseErrorSections.PENDING_APPROVALS,
                    )
                    is AppResult.Failure -> current.copy(
                        isLoadingMoreApprovals = false,
                        sectionErrors = current.sectionErrors + (ExpenseErrorSections.PENDING_APPROVALS to pendingRes.error),
                    )
                }
            }
        }

        viewModelScope.launch {
            val approvedRes = expensesRepository.listExpenseApprovals(
                decision = ApprovalDecisions.APPROVED,
                branchId = branchFilter,
                page = 1,
                pageSize = state.pageSize,
                expectedGeneration = targetGen,
            )
            if (!isCurrentContext(targetGen, expectedBranch) || reqSeq != approvalsSeq) return@launch
            _uiState.update { current ->
                when (approvedRes) {
                    is AppResult.Success -> current.copy(
                        approvedApprovals = approvedRes.value.items.orEmpty(),
                        approvedApprovalsTotalCount = approvedRes.value.totalCount ?: approvedRes.value.items.orEmpty().size,
                        approvedApprovalsPage = approvedRes.value.page ?: 1,
                        sectionErrors = current.sectionErrors - ExpenseErrorSections.APPROVED_APPROVALS,
                    )
                    is AppResult.Failure -> current.copy(
                        sectionErrors = current.sectionErrors + (ExpenseErrorSections.APPROVED_APPROVALS to approvedRes.error),
                    )
                }
            }
        }

        // Load approval consumption independently of active date/category/page filters.
        viewModelScope.launch {
            val consumed = mutableSetOf<String>()
            var pageNum = 1
            var failedError: ApiError? = null
            while (pageNum <= MAX_CONSUMED_SCAN_PAGES) {
                val res = expensesRepository.listExpenses(
                    from = "2000-01-01",
                    to = null,
                    category = null,
                    branchId = branchFilter,
                    page = pageNum,
                    pageSize = 100,
                    expectedGeneration = targetGen,
                )
                if (!isCurrentContext(targetGen, expectedBranch) || consumedSeq != consumedApprovalsSeq) return@launch
                when (res) {
                    is AppResult.Success -> {
                        res.value.items.mapNotNullTo(consumed) { it.approvalRequestId?.trim()?.takeIf(String::isNotEmpty) }
                        if (pageNum * 100 >= res.value.totalCount || res.value.items.isEmpty()) break
                        pageNum++
                    }
                    is AppResult.Failure -> {
                        failedError = res.error
                        break
                    }
                }
            }
            if (!isCurrentContext(targetGen, expectedBranch) || consumedSeq != consumedApprovalsSeq) return@launch
            _uiState.update { current ->
                if (failedError == null) {
                    current.copy(
                        knownUsedApprovalIds = consumed,
                        sectionErrors = current.sectionErrors - ExpenseErrorSections.CONSUMED_APPROVALS,
                    )
                } else {
                    current.copy(
                        sectionErrors = current.sectionErrors + (ExpenseErrorSections.CONSUMED_APPROVALS to failedError),
                    )
                }
            }
        }
    }

    // ─── Quick Expense Entry ──────────────────────────────────────────────────

    fun openCreateExpenseDialog() {
        val state = _uiState.value
        // Preserve any unresolved create attempt or pending receipt retry across dialog dismissal/reopen.
        if (state.createDraft.hasPreservedAttempt) {
            _uiState.update { it.copy(showCreateDialog = true) }
            return
        }
        val firstCategory = state.activeCategories.firstOrNull()
        _uiState.update {
            it.copy(
                showCreateDialog = true,
                actionError = null,
                createDraft = QuickExpenseDraft(
                    categoryId = firstCategory?.id,
                    categoryName = firstCategory?.name.orEmpty(),
                    expenseDate = todayDate().toString(),
                    paymentMode = ExpensePaymentModes.CASH,
                ),
            )
        }
    }

    fun openCreateExpenseFromApproval(approval: ApprovalRequestDto) {
        val state = _uiState.value
        // Owners do not consume ExpenseThreshold approvals in CreateExpenseHandler;
        // posting as owner would leave approvalRequestId=null and invite duplicates.
        if (state.isOwner) return
        if (state.createDraft.hasPreservedAttempt) {
            _uiState.update { it.copy(showCreateDialog = true) }
            return
        }
        val approvalId = approval.id?.trim()?.takeIf { it.isNotEmpty() } ?: return
        val metadata = ExpenseApprovalMetadata.parseOrNull(approval.metadataJson)
        val matchedCategory = state.activeCategories.firstOrNull {
            (!metadata?.categoryId.isNullOrBlank() && it.id == metadata?.categoryId) ||
                (!metadata?.category.isNullOrBlank() && it.name.equals(metadata?.category, ignoreCase = true))
        } ?: state.activeCategories.firstOrNull()
        val amountText = approval.requestedValue?.stripTrailingZeros()?.toPlainString().orEmpty()
        val mode = metadata?.paymentMode?.takeIf { it in ExpensePaymentModes.all } ?: ExpensePaymentModes.CASH
        val approvalBranch = approval.branchId?.trim()?.takeIf { it.isNotEmpty() } ?: state.activeBranchId
        val keptAccountId = metadata?.paymentAccountId?.takeIf { acctId ->
            state.paymentAccounts.any { acct ->
                acct.id == acctId && ExpensePaymentModes.isAccountCompatible(acct, mode, approvalBranch)
            }
        }
        val retainedReceipt = retainedApprovalReceipts[approvalId]

        _uiState.update {
            it.copy(
                showCreateDialog = true,
                actionError = null,
                createDraft = QuickExpenseDraft(
                    description = metadata?.description?.takeIf { s -> s.isNotBlank() }
                        ?: approval.requestReason.orEmpty(),
                    amountText = amountText,
                    categoryId = matchedCategory?.id ?: metadata?.categoryId,
                    categoryName = matchedCategory?.name ?: metadata?.category.orEmpty(),
                    expenseDate = metadata?.expenseDate?.takeIf { parseDateOrNull(it) != null } ?: todayDate().toString(),
                    paymentMode = mode,
                    paymentAccountId = keptAccountId,
                    notes = metadata?.notes.orEmpty(),
                    approvalRequestId = approvalId,
                    approvalBranchId = approvalBranch,
                    attachment = retainedReceipt,
                ),
            )
        }
    }

    fun dismissCreateDialog() {
        val state = _uiState.value
        if (state.isSubmitting) return
        // Preserve unresolved create attempts or pending receipt retries so reopening never loses the key or receipt.
        if (state.createDraft.hasPreservedAttempt) {
            _uiState.update { it.copy(showCreateDialog = false) }
            return
        }
        _uiState.update {
            it.copy(showCreateDialog = false, actionError = null, createDraft = QuickExpenseDraft())
        }
    }

    fun discardUnresolvedCreateAttempt() {
        if (_uiState.value.isSubmitting) return
        _uiState.update {
            it.copy(showCreateDialog = false, actionError = null, createDraft = QuickExpenseDraft())
        }
    }

    fun updateDraftDescription(value: String) {
        updateDraftField { it.copy(description = value, approvalRequiredMessage = null) }
    }

    fun updateDraftAmount(value: String) {
        if (_uiState.value.createDraft.isApprovalLocked) return
        updateDraftField { it.copy(amountText = value, approvalRequiredMessage = null) }
    }

    fun updateDraftCategory(categoryId: String?, categoryName: String) {
        updateDraftField { it.copy(categoryId = categoryId, categoryName = categoryName) }
    }

    fun updateDraftDate(value: String) {
        updateDraftField { it.copy(expenseDate = value) }
    }

    fun updateDraftPaymentMode(mode: String) {
        val state = _uiState.value
        val targetBranch = state.effectiveDraftBranchId
        val currentAcctId = state.createDraft.paymentAccountId
        val keepAcct = currentAcctId != null && state.paymentAccounts.any {
            it.id == currentAcctId && ExpensePaymentModes.isAccountCompatible(it, mode, targetBranch)
        }
        updateDraftField {
            it.copy(
                paymentMode = mode,
                paymentAccountId = if (keepAcct) currentAcctId else null,
            )
        }
    }

    fun updateDraftPaymentAccount(accountId: String?) {
        updateDraftField { it.copy(paymentAccountId = accountId) }
    }

    fun updateDraftNotes(value: String) {
        updateDraftField { it.copy(notes = value) }
    }

    fun updateDraftApprovalReason(value: String) {
        _uiState.update {
            it.copy(createDraft = it.createDraft.copy(approvalReason = value))
        }
    }

    fun setDraftAttachment(attachment: PendingReceiptAttachment?) {
        if (_uiState.value.createDraft.isOutcomeUnresolved) return
        if (attachment != null) {
            val validationError = ExpenseAttachmentValidator.validate(attachment.bytes, attachment.contentType)
            if (validationError != null) {
                _uiState.update { it.copy(actionError = validationError) }
                return
            }
        }
        _uiState.update {
            it.copy(
                actionError = null,
                createDraft = it.createDraft.copy(
                    attachment = attachment,
                    attachmentIdempotencyKey = UUID.randomUUID().toString(),
                ),
            )
        }
    }

    private fun updateDraftField(transform: (QuickExpenseDraft) -> QuickExpenseDraft) {
        _uiState.update { current ->
            if (current.createDraft.hasPreservedAttempt) return@update current
            val updated = transform(current.createDraft)
            current.copy(
                actionError = null,
                createDraft = updated.copy(createIdempotencyKey = UUID.randomUUID().toString()),
            )
        }
    }

    fun submitCreateExpense() {
        val state = _uiState.value
        if (state.isSubmitting) return
        val draft = state.createDraft

        // If the expense was already posted and only the receipt upload failed, retry the upload directly.
        val existingExpenseId = draft.createdExpenseIdPendingAttachment
        if (!existingExpenseId.isNullOrBlank()) {
            retryDraftAttachmentUpload(existingExpenseId)
            return
        }

        val description = draft.description.trim()
        if (description.isEmpty()) {
            _uiState.update { it.copy(actionError = ApiError("expense_description_required", "Description is required.")) }
            return
        }
        val amount = draft.amountText.trim().toBigDecimalOrNull()
        if (amount == null || amount <= BigDecimal.ZERO) {
            _uiState.update { it.copy(actionError = ApiError("expense_invalid_amount", "Enter a valid positive amount.")) }
            return
        }
        if (draft.categoryName.isBlank() && draft.categoryId.isNullOrBlank()) {
            _uiState.update { it.copy(actionError = ApiError("expense_category_required", "Select an expense category.")) }
            return
        }
        val parsedDate = parseDateOrNull(draft.expenseDate)
        if (parsedDate == null) {
            _uiState.update { it.copy(actionError = ApiError("expense_date_required", "Enter a valid date (YYYY-MM-DD).")) }
            return
        }
        val attachment = draft.attachment
        if (attachment != null) {
            val validationError = ExpenseAttachmentValidator.validate(attachment.bytes, attachment.contentType)
            if (validationError != null) {
                _uiState.update { it.copy(actionError = validationError) }
                return
            }
        }

        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val targetBranchId = draft.approvalBranchId ?: state.activeBranchId

        _uiState.update { it.copy(isSubmitting = true, actionError = null) }

        viewModelScope.launch {
            val createRes = expensesRepository.createExpense(
                description = description,
                amount = amount,
                categoryName = draft.categoryName,
                categoryId = draft.categoryId,
                expenseDate = parsedDate.toString(),
                paymentMode = draft.paymentMode,
                paymentAccountId = draft.paymentAccountId,
                branchId = targetBranchId,
                notes = draft.notes,
                approvalRequestId = draft.approvalRequestId,
                idempotencyKey = draft.createIdempotencyKey,
                expectedGeneration = gen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch

            when (createRes) {
                is AppResult.Failure -> {
                    val isApprovalRequired = createRes.error.code == "expense_approval_required"
                    val isDefinitive = createRes.error.isDefinitivePreCommitRejection()
                    _uiState.update { current ->
                        current.copy(
                            isSubmitting = false,
                            actionError = createRes.error,
                            createDraft = current.createDraft.copy(
                                isOutcomeUnresolved = !isDefinitive,
                                approvalRequiredMessage = if (isApprovalRequired) {
                                    createRes.error.message
                                } else {
                                    current.createDraft.approvalRequiredMessage
                                },
                            ),
                        )
                    }
                }
                is AppResult.Success -> {
                    val expenseId = createRes.value
                    val consumedApprovalId = draft.approvalRequestId?.trim()?.takeIf { it.isNotEmpty() }
                    if (consumedApprovalId != null) {
                        retainedApprovalReceipts.remove(consumedApprovalId)
                    }
                    if (attachment == null) {
                        _uiState.update { current ->
                            current.copy(
                                isSubmitting = false,
                                showCreateDialog = false,
                                actionError = null,
                                knownUsedApprovalIds = if (consumedApprovalId != null) {
                                    current.knownUsedApprovalIds + consumedApprovalId
                                } else {
                                    current.knownUsedApprovalIds
                                },
                                createDraft = QuickExpenseDraft(),
                            )
                        }
                        _events.tryEmit(ExpenseEvent.EXPENSE_CREATED)
                        loadAll(expectedGen = gen)
                        return@launch
                    }

                    val uploadRes = expensesRepository.uploadAttachment(
                        expenseId = expenseId,
                        fileName = attachment.fileName,
                        contentType = attachment.contentType,
                        bytes = attachment.bytes,
                        idempotencyKey = draft.attachmentIdempotencyKey,
                        expectedGeneration = gen,
                    )
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch

                    when (uploadRes) {
                        is AppResult.Success -> {
                            _uiState.update { current ->
                                current.copy(
                                    isSubmitting = false,
                                    showCreateDialog = false,
                                    actionError = null,
                                    knownUsedApprovalIds = if (consumedApprovalId != null) {
                                        current.knownUsedApprovalIds + consumedApprovalId
                                    } else {
                                        current.knownUsedApprovalIds
                                    },
                                    createDraft = QuickExpenseDraft(),
                                )
                            }
                            _events.tryEmit(ExpenseEvent.EXPENSE_CREATED)
                            loadAll(expectedGen = gen)
                        }
                        is AppResult.Failure -> {
                            _uiState.update { current ->
                                current.copy(
                                    isSubmitting = false,
                                    actionError = uploadRes.error,
                                    knownUsedApprovalIds = if (consumedApprovalId != null) {
                                        current.knownUsedApprovalIds + consumedApprovalId
                                    } else {
                                        current.knownUsedApprovalIds
                                    },
                                    createDraft = current.createDraft.copy(
                                        isOutcomeUnresolved = false,
                                        createdExpenseIdPendingAttachment = expenseId,
                                    ),
                                )
                            }
                            _events.tryEmit(ExpenseEvent.EXPENSE_CREATED_ATTACHMENT_FAILED)
                            loadAll(expectedGen = gen)
                        }
                    }
                }
            }
        }
    }

    private fun retryDraftAttachmentUpload(expenseId: String) {
        val state = _uiState.value
        val draft = state.createDraft
        val attachment = draft.attachment
        if (attachment == null) {
            _uiState.update {
                it.copy(showCreateDialog = false, actionError = null, createDraft = QuickExpenseDraft())
            }
            return
        }
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return

        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            val uploadRes = expensesRepository.uploadAttachment(
                expenseId = expenseId,
                fileName = attachment.fileName,
                contentType = attachment.contentType,
                bytes = attachment.bytes,
                idempotencyKey = draft.attachmentIdempotencyKey,
                expectedGeneration = gen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
            when (uploadRes) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            showCreateDialog = false,
                            actionError = null,
                            createDraft = QuickExpenseDraft(),
                        )
                    }
                    _events.tryEmit(ExpenseEvent.ATTACHMENT_UPLOADED)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isSubmitting = false, actionError = uploadRes.error)
                }
            }
        }
    }

    fun submitApprovalRequestForDraft() {
        val state = _uiState.value
        if (state.isSubmitting) return
        val draft = state.createDraft
        val amount = draft.amountText.trim().toBigDecimalOrNull()
        if (amount == null || amount <= BigDecimal.ZERO) {
            _uiState.update { it.copy(actionError = ApiError("expense_invalid_amount", "Enter a valid positive amount.")) }
            return
        }
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return

        val targetBranchId = draft.approvalBranchId ?: state.activeBranchId
        val metadata = ExpenseApprovalMetadata(
            description = draft.description.trim(),
            category = draft.categoryName.trim(),
            categoryId = draft.categoryId,
            expenseDate = draft.expenseDate.trim(),
            paymentMode = draft.paymentMode,
            paymentAccountId = draft.paymentAccountId,
            notes = draft.notes.trim().takeIf { it.isNotEmpty() },
        )

        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            val result = expensesRepository.requestExpenseApproval(
                amount = amount,
                branchId = targetBranchId,
                reason = draft.approvalReason.ifBlank { draft.description },
                metadata = metadata,
                expectedGeneration = gen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
            when (result) {
                is AppResult.Success -> {
                    val createdApprovalId = result.value.id?.trim()?.takeIf { it.isNotEmpty() }
                    if (createdApprovalId != null && draft.attachment != null) {
                        retainedApprovalReceipts[createdApprovalId] = draft.attachment
                    }
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            showCreateDialog = false,
                            statusFilter = ExpenseStatusFilter.PENDING_APPROVAL,
                            actionError = null,
                            createDraft = QuickExpenseDraft(),
                        )
                    }
                    _events.tryEmit(ExpenseEvent.APPROVAL_REQUESTED)
                    refreshApprovalsAndConsumed(expectedGen = gen)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isSubmitting = false, actionError = result.error)
                }
            }
        }
    }

    // ─── Expense Detail & Receipts ────────────────────────────────────────────

    fun openExpenseDetail(expense: ExpenseDto) {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val seq = ++detailRequestSeq
        _uiState.update {
            it.copy(
                selectedExpense = expense,
                selectedExpenseAttachments = emptyList(),
                isAttachmentsLoading = true,
                detailAttachmentError = null,
                detailPendingAttachment = null,
                detailAttachmentIdempotencyKey = UUID.randomUUID().toString(),
            )
        }
        viewModelScope.launch {
            val result = expensesRepository.listAttachments(expense.id, expectedGeneration = gen)
            if (authRepository.sessionSnapshotWithGeneration().first != gen || seq != detailRequestSeq) return@launch
            when (result) {
                is AppResult.Success -> _uiState.update {
                    it.copy(isAttachmentsLoading = false, selectedExpenseAttachments = result.value)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isAttachmentsLoading = false, detailAttachmentError = result.error)
                }
            }
        }
    }

    fun closeExpenseDetail() {
        detailRequestSeq++
        _uiState.update {
            it.copy(
                selectedExpense = null,
                selectedExpenseAttachments = emptyList(),
                isAttachmentsLoading = false,
                detailAttachmentError = null,
                detailPendingAttachment = null,
            )
        }
    }

    fun uploadDetailAttachment(attachment: PendingReceiptAttachment) {
        val state = _uiState.value
        val expense = state.selectedExpense ?: return
        if (state.isUploadingAttachment || state.isAttachmentsLoading) return

        val validationError = ExpenseAttachmentValidator.validate(attachment.bytes, attachment.contentType)
        if (validationError != null) {
            _uiState.update { it.copy(detailAttachmentError = validationError) }
            return
        }

        val isSameRetry = state.detailPendingAttachment == attachment
        val idemKey = if (isSameRetry) state.detailAttachmentIdempotencyKey else UUID.randomUUID().toString()
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        // Advance detailRequestSeq so any delayed initial attachment GET cannot overwrite this upload result.
        val seq = ++detailRequestSeq

        _uiState.update {
            it.copy(
                isUploadingAttachment = true,
                detailAttachmentError = null,
                detailPendingAttachment = attachment,
                detailAttachmentIdempotencyKey = idemKey,
            )
        }
        viewModelScope.launch {
            val uploadRes = expensesRepository.uploadAttachment(
                expenseId = expense.id,
                fileName = attachment.fileName,
                contentType = attachment.contentType,
                bytes = attachment.bytes,
                idempotencyKey = idemKey,
                expectedGeneration = gen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != gen || seq != detailRequestSeq) return@launch
            when (uploadRes) {
                is AppResult.Success -> {
                    _uiState.update { current ->
                        val updatedList = current.selectedExpenseAttachments
                            .filterNot { it.id == uploadRes.value.id } + uploadRes.value
                        current.copy(
                            isUploadingAttachment = false,
                            selectedExpenseAttachments = updatedList,
                            detailPendingAttachment = null,
                            detailAttachmentIdempotencyKey = UUID.randomUUID().toString(),
                        )
                    }
                    _events.tryEmit(ExpenseEvent.ATTACHMENT_UPLOADED)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isUploadingAttachment = false, detailAttachmentError = uploadRes.error)
                }
            }
        }
    }

    fun retryDetailAttachmentUpload() {
        val pending = _uiState.value.detailPendingAttachment ?: return
        uploadDetailAttachment(pending)
    }

    fun dismissDetailAttachmentError() {
        _uiState.update { it.copy(detailAttachmentError = null) }
    }

    // ─── Owner-Only Expense Categories ────────────────────────────────────────

    fun loadCategories(includeInactive: Boolean = _uiState.value.isOwner, expectedGen: Long? = null) {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        val targetGen = expectedGen ?: gen
        if (session == null || targetGen != gen) return
        val seq = ++categorySeq
        _uiState.update { it.copy(isCategoriesLoading = true) }
        viewModelScope.launch {
            val result = expensesRepository.listCategories(
                includeInactive = includeInactive && session.isOwner,
                expectedGeneration = targetGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != targetGen || seq != categorySeq) return@launch
            when (result) {
                is AppResult.Success -> _uiState.update { current ->
                    current.copy(
                        isCategoriesLoading = false,
                        categories = result.value,
                        sectionErrors = current.sectionErrors - ExpenseErrorSections.CATEGORIES,
                    )
                }
                is AppResult.Failure -> _uiState.update { current ->
                    current.copy(
                        isCategoriesLoading = false,
                        sectionErrors = current.sectionErrors + (ExpenseErrorSections.CATEGORIES to result.error),
                    )
                }
            }
        }
    }

    fun openCreateCategoryDialog() {
        if (!_uiState.value.isOwner) return
        _uiState.update {
            it.copy(
                showCategoryDialog = true,
                editingCategory = null,
                categoryNameInput = "",
                categoryIdempotencyKey = UUID.randomUUID().toString(),
                actionError = null,
            )
        }
    }

    fun openEditCategoryDialog(category: ExpenseCategoryDto) {
        if (!_uiState.value.isOwner) return
        _uiState.update {
            it.copy(
                showCategoryDialog = true,
                editingCategory = category,
                categoryNameInput = category.name.orEmpty(),
                categoryIdempotencyKey = UUID.randomUUID().toString(),
                actionError = null,
            )
        }
    }

    fun dismissCategoryDialog() {
        if (_uiState.value.isSubmitting) return
        _uiState.update {
            it.copy(showCategoryDialog = false, editingCategory = null, categoryNameInput = "", actionError = null)
        }
    }

    fun updateCategoryNameInput(value: String) {
        _uiState.update {
            it.copy(
                categoryNameInput = value,
                categoryIdempotencyKey = UUID.randomUUID().toString(),
                actionError = null,
            )
        }
    }

    fun submitCategoryDialog() {
        val state = _uiState.value
        if (!state.isOwner || state.isSubmitting) return
        val name = state.categoryNameInput.trim()
        if (name.isEmpty()) {
            _uiState.update { it.copy(actionError = ApiError("invalid_expense_category", "Category name is required.")) }
            return
        }
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null || !session.isOwner) return
        val editing = state.editingCategory
        val idemKey = state.categoryIdempotencyKey

        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            val result = if (editing?.id.isNullOrBlank()) {
                expensesRepository.createCategory(name = name, idempotencyKey = idemKey, expectedGeneration = gen)
            } else {
                expensesRepository.updateCategory(
                    id = editing!!.id!!,
                    name = name,
                    idempotencyKey = idemKey,
                    expectedGeneration = gen,
                )
            }
            if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
            when (result) {
                is AppResult.Success -> {
                    // Advance categorySeq immediately so any in-flight refresh snapshot cannot overwrite this mutation.
                    categorySeq++
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            showCategoryDialog = false,
                            editingCategory = null,
                            categoryNameInput = "",
                            actionError = null,
                        )
                    }
                    _events.tryEmit(if (editing == null) ExpenseEvent.CATEGORY_CREATED else ExpenseEvent.CATEGORY_UPDATED)
                    loadCategories(includeInactive = true, expectedGen = gen)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isSubmitting = false, actionError = result.error)
                }
            }
        }
    }

    fun toggleCategoryActive(category: ExpenseCategoryDto) {
        val state = _uiState.value
        if (!state.isOwner || state.isSubmitting) return
        val id = category.id?.trim()?.takeIf { it.isNotEmpty() } ?: return
        val deactivate = category.isActive == true
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null || !session.isOwner) return

        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            val result = if (deactivate) {
                expensesRepository.deactivateCategory(id = id, expectedGeneration = gen)
            } else {
                expensesRepository.activateCategory(id = id, expectedGeneration = gen)
            }
            if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
            when (result) {
                is AppResult.Success -> {
                    // Advance categorySeq so an older loadAll/loadCategories snapshot cannot revert this toggle.
                    categorySeq++
                    _uiState.update { current ->
                        current.copy(
                            isSubmitting = false,
                            categories = current.categories.map { if (it.id == id) result.value else it },
                        )
                    }
                    _events.tryEmit(if (deactivate) ExpenseEvent.CATEGORY_DEACTIVATED else ExpenseEvent.CATEGORY_ACTIVATED)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isSubmitting = false, actionError = result.error)
                }
            }
        }
    }

    private fun isCurrentContext(expectedGeneration: Long, expectedBranchId: String?): Boolean {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        return gen == expectedGeneration && session?.activeBranchId == expectedBranchId
    }

    private fun parseDateOrNull(raw: String): LocalDate? {
        val trimmed = raw.trim()
        if (trimmed.isEmpty()) return null
        return try {
            LocalDate.parse(trimmed)
        } catch (_: DateTimeParseException) {
            null
        }
    }

    companion object {
        private const val MAX_CONSUMED_SCAN_PAGES = 10
    }
}
