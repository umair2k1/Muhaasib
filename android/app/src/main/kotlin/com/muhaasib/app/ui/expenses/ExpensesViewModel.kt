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
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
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
    val attachment: PendingReceiptAttachment? = null,
    val approvalRequiredMessage: String? = null,
    val approvalReason: String = "",
    val createdExpenseIdPendingAttachment: String? = null,
    val createIdempotencyKey: String = UUID.randomUUID().toString(),
    val attachmentIdempotencyKey: String = UUID.randomUUID().toString(),
)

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
    val approvedApprovals: List<ApprovalRequestDto> = emptyList(),
    val categories: List<ExpenseCategoryDto> = emptyList(),
    val paymentAccounts: List<FinancialAccountDto> = emptyList(),
    val isLoading: Boolean = false,
    val isLoadingMore: Boolean = false,
    val isSubmitting: Boolean = false,
    val isCategoriesLoading: Boolean = false,
    val error: ApiError? = null,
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
    val activeCategories: List<ExpenseCategoryDto> get() = categories.filter { it.isActive == true }
    val usedApprovalIds: Set<String> get() = expenses.mapNotNull { it.approvalRequestId?.trim()?.takeIf(String::isNotEmpty) }.toSet()
    val pendingApprovalCount: Int get() = pendingApprovals.size
    val compatibleAccountsForDraft: List<FinancialAccountDto>
        get() = paymentAccounts.filter {
            ExpensePaymentModes.isAccountCompatible(it, createDraft.paymentMode, activeBranchId)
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

    private var listRequestSeq = 0L
    private var categoryRequestSeq = 0L
    private var detailRequestSeq = 0L

    init {
        viewModelScope.launch {
            authRepository.session
                .map { it?.userId to it?.activeBranchId }
                .distinctUntilChanged()
                .collect { (_, activeBranchId) ->
                    val (gen, session) = authRepository.sessionSnapshotWithGeneration()
                    if (session == null) {
                        _uiState.update {
                            val today = todayDate()
                            ExpensesUiState(
                                fromDate = today.withDayOfMonth(1).toString(),
                                toDate = today.toString(),
                            )
                        }
                        return@collect
                    }
                    _uiState.update {
                        val effectiveTab = if (!session.isOwner && it.selectedTab == ExpensesTab.CATEGORIES) {
                            ExpensesTab.EXPENSES
                        } else {
                            it.selectedTab
                        }
                        it.copy(
                            session = session,
                            activeBranchId = activeBranchId,
                            selectedTab = effectiveTab,
                            expenses = emptyList(),
                            totalCount = 0,
                            monthlyTotal = null,
                            pendingApprovals = emptyList(),
                            approvedApprovals = emptyList(),
                            paymentAccounts = emptyList(),
                            selectedExpense = null,
                            selectedExpenseAttachments = emptyList(),
                            error = null,
                            actionError = null,
                        )
                    }
                    loadAll(expectedGen = gen)
                }
        }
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
            refreshApprovalsOnly()
        }
    }

    fun setBranchScoped(scoped: Boolean) {
        if (_uiState.value.branchScoped == scoped) return
        _uiState.update { it.copy(branchScoped = scoped, page = 1, error = null) }
        loadAll()
    }

    fun setCategoryFilter(categoryName: String?) {
        val normalized = categoryName?.trim()?.takeIf { it.isNotEmpty() }
        if (_uiState.value.selectedCategoryFilter == normalized) return
        _uiState.update { it.copy(selectedCategoryFilter = normalized, page = 1, error = null) }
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
        _uiState.update { it.copy(fromDate = trimmedFrom, toDate = trimmedTo, page = 1, error = null) }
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

    fun dismissError() {
        _uiState.update { it.copy(error = null) }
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
        val reqSeq = ++listRequestSeq
        val state = _uiState.value
        val branchFilter = effectiveBranchId(state)
        val referenceDate = parseDateOrNull(state.toDate) ?: parseDateOrNull(state.fromDate) ?: todayDate()

        _uiState.update { it.copy(isLoading = true, error = null) }

        viewModelScope.launch {
            val expensesDeferred = async {
                expensesRepository.listExpenses(
                    from = state.fromDate.takeIf { it.isNotBlank() },
                    to = state.toDate.takeIf { it.isNotBlank() },
                    category = state.selectedCategoryFilter,
                    branchId = branchFilter,
                    page = 1,
                    pageSize = state.pageSize,
                    expectedGeneration = targetGen,
                )
            }
            val totalDeferred = async {
                expensesRepository.getMonthlyTotal(
                    year = referenceDate.year,
                    month = referenceDate.monthValue,
                    branchId = branchFilter,
                    expectedGeneration = targetGen,
                )
            }
            val categoriesDeferred = async {
                expensesRepository.listCategories(
                    includeInactive = session.isOwner,
                    expectedGeneration = targetGen,
                )
            }
            val accountsDeferred = async {
                expensesRepository.listPaymentAccounts(
                    branchId = state.activeBranchId,
                    expectedGeneration = targetGen,
                )
            }
            val pendingDeferred = async {
                expensesRepository.listExpenseApprovals(
                    decision = ApprovalDecisions.PENDING,
                    branchId = branchFilter,
                    expectedGeneration = targetGen,
                )
            }
            val approvedDeferred = async {
                expensesRepository.listExpenseApprovals(
                    decision = ApprovalDecisions.APPROVED,
                    branchId = branchFilter,
                    expectedGeneration = targetGen,
                )
            }

            val expensesRes = expensesDeferred.await()
            val totalRes = totalDeferred.await()
            val categoriesRes = categoriesDeferred.await()
            val accountsRes = accountsDeferred.await()
            val pendingRes = pendingDeferred.await()
            val approvedRes = approvedDeferred.await()

            if (!isCurrent(targetGen) || reqSeq != listRequestSeq) return@launch

            val firstError = (expensesRes as? AppResult.Failure)?.error
                ?: (totalRes as? AppResult.Failure)?.error
                ?: (categoriesRes as? AppResult.Failure)?.error

            _uiState.update { current ->
                current.copy(
                    isLoading = false,
                    expenses = (expensesRes as? AppResult.Success)?.value?.items ?: current.expenses,
                    totalCount = (expensesRes as? AppResult.Success)?.value?.totalCount ?: current.totalCount,
                    page = (expensesRes as? AppResult.Success)?.value?.page ?: current.page,
                    monthlyTotal = (totalRes as? AppResult.Success)?.value ?: current.monthlyTotal,
                    categories = (categoriesRes as? AppResult.Success)?.value ?: current.categories,
                    paymentAccounts = (accountsRes as? AppResult.Success)?.value ?: current.paymentAccounts,
                    pendingApprovals = (pendingRes as? AppResult.Success)?.value?.items ?: current.pendingApprovals,
                    approvedApprovals = (approvedRes as? AppResult.Success)?.value?.items ?: current.approvedApprovals,
                    error = firstError,
                )
            }
        }
    }

    private fun loadExpenses(resetPage: Boolean) {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val reqSeq = ++listRequestSeq
        val state = _uiState.value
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
                expectedGeneration = gen,
            )
            if (!isCurrent(gen) || reqSeq != listRequestSeq) return@launch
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
                    )
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoading = false, isLoadingMore = false, error = result.error)
                }
            }
        }
    }

    private fun loadMonthlyTotalForRange() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val refDate = parseDateOrNull(state.toDate) ?: parseDateOrNull(state.fromDate) ?: todayDate()
        val branchFilter = effectiveBranchId(state)
        viewModelScope.launch {
            val result = expensesRepository.getMonthlyTotal(
                year = refDate.year,
                month = refDate.monthValue,
                branchId = branchFilter,
                expectedGeneration = gen,
            )
            if (!isCurrent(gen)) return@launch
            if (result is AppResult.Success) {
                _uiState.update { it.copy(monthlyTotal = result.value) }
            }
        }
    }

    private fun refreshApprovalsOnly() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val branchFilter = effectiveBranchId()
        viewModelScope.launch {
            val pendingDeferred = async {
                expensesRepository.listExpenseApprovals(
                    decision = ApprovalDecisions.PENDING,
                    branchId = branchFilter,
                    expectedGeneration = gen,
                )
            }
            val approvedDeferred = async {
                expensesRepository.listExpenseApprovals(
                    decision = ApprovalDecisions.APPROVED,
                    branchId = branchFilter,
                    expectedGeneration = gen,
                )
            }
            val pendingRes = pendingDeferred.await()
            val approvedRes = approvedDeferred.await()
            if (!isCurrent(gen)) return@launch
            _uiState.update { current ->
                current.copy(
                    pendingApprovals = (pendingRes as? AppResult.Success)?.value?.items ?: current.pendingApprovals,
                    approvedApprovals = (approvedRes as? AppResult.Success)?.value?.items ?: current.approvedApprovals,
                    error = (pendingRes as? AppResult.Failure)?.error
                        ?: (approvedRes as? AppResult.Failure)?.error
                        ?: current.error,
                )
            }
        }
    }

    // ─── Quick Expense Entry ──────────────────────────────────────────────────

    fun openCreateExpenseDialog() {
        val state = _uiState.value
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
        val approvalId = approval.id?.trim()?.takeIf { it.isNotEmpty() } ?: return
        val metadata = ExpenseApprovalMetadata.parseOrNull(approval.metadataJson)
        val state = _uiState.value
        val matchedCategory = state.activeCategories.firstOrNull {
            (!metadata?.categoryId.isNullOrBlank() && it.id == metadata?.categoryId) ||
                (!metadata?.category.isNullOrBlank() && it.name.equals(metadata?.category, ignoreCase = true))
        } ?: state.activeCategories.firstOrNull()
        val amountText = approval.requestedValue?.stripTrailingZeros()?.toPlainString().orEmpty()
        val mode = metadata?.paymentMode?.takeIf { it in ExpensePaymentModes.all } ?: ExpensePaymentModes.CASH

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
                    paymentAccountId = metadata?.paymentAccountId,
                    notes = metadata?.notes.orEmpty(),
                    approvalRequestId = approvalId,
                ),
            )
        }
    }

    fun dismissCreateDialog() {
        if (_uiState.value.isSubmitting) return
        _uiState.update {
            it.copy(showCreateDialog = false, actionError = null, createDraft = QuickExpenseDraft())
        }
    }

    fun updateDraftDescription(value: String) {
        updateDraftField { it.copy(description = value, approvalRequiredMessage = null) }
    }

    fun updateDraftAmount(value: String) {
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
        val currentAcctId = state.createDraft.paymentAccountId
        val keepAcct = currentAcctId != null && state.paymentAccounts.any {
            it.id == currentAcctId && ExpensePaymentModes.isAccountCompatible(it, mode, state.activeBranchId)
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
            val updated = transform(current.createDraft)
            current.copy(
                actionError = null,
                createDraft = if (updated.createdExpenseIdPendingAttachment == null) {
                    updated.copy(createIdempotencyKey = UUID.randomUUID().toString())
                } else {
                    updated
                },
            )
        }
    }

    fun submitCreateExpense() {
        val state = _uiState.value
        if (state.isSubmitting) return
        val draft = state.createDraft

        // If the expense was already posted and only the receipt upload failed, retry the upload directly
        // so we never create a duplicate expense!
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
        val branchId = state.activeBranchId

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
                branchId = branchId,
                notes = draft.notes,
                approvalRequestId = draft.approvalRequestId,
                idempotencyKey = draft.createIdempotencyKey,
                expectedGeneration = gen,
            )
            if (!isCurrent(gen)) return@launch

            when (createRes) {
                is AppResult.Failure -> {
                    val isApprovalRequired = createRes.error.code == "expense_approval_required"
                    _uiState.update { current ->
                        current.copy(
                            isSubmitting = false,
                            actionError = createRes.error,
                            createDraft = if (isApprovalRequired) {
                                current.createDraft.copy(approvalRequiredMessage = createRes.error.message)
                            } else {
                                current.createDraft
                            },
                        )
                    }
                }
                is AppResult.Success -> {
                    val expenseId = createRes.value
                    if (attachment == null) {
                        _uiState.update {
                            it.copy(
                                isSubmitting = false,
                                showCreateDialog = false,
                                actionError = null,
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
                    if (!isCurrent(gen)) return@launch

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
                            _events.tryEmit(ExpenseEvent.EXPENSE_CREATED)
                            loadAll(expectedGen = gen)
                        }
                        is AppResult.Failure -> {
                            // Preserve the created expense ID so retrying ONLY re-uploads the receipt.
                            _uiState.update { current ->
                                current.copy(
                                    isSubmitting = false,
                                    actionError = uploadRes.error,
                                    createDraft = current.createDraft.copy(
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
            if (!isCurrent(gen)) return@launch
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
                branchId = state.activeBranchId,
                reason = draft.approvalReason.ifBlank { draft.description },
                metadata = metadata,
                expectedGeneration = gen,
            )
            if (!isCurrent(gen)) return@launch
            when (result) {
                is AppResult.Success -> {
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
                    refreshApprovalsOnly()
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
            if (!isCurrent(gen) || seq != detailRequestSeq) return@launch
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
        if (state.isUploadingAttachment) return

        val validationError = ExpenseAttachmentValidator.validate(attachment.bytes, attachment.contentType)
        if (validationError != null) {
            _uiState.update { it.copy(detailAttachmentError = validationError) }
            return
        }

        val isSameRetry = state.detailPendingAttachment == attachment
        val idemKey = if (isSameRetry) state.detailAttachmentIdempotencyKey else UUID.randomUUID().toString()
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val seq = detailRequestSeq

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
            if (!isCurrent(gen) || seq != detailRequestSeq) return@launch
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

    fun loadCategories(includeInactive: Boolean = _uiState.value.isOwner) {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val seq = ++categoryRequestSeq
        _uiState.update { it.copy(isCategoriesLoading = true, actionError = null) }
        viewModelScope.launch {
            val result = expensesRepository.listCategories(
                includeInactive = includeInactive && session.isOwner,
                expectedGeneration = gen,
            )
            if (!isCurrent(gen) || seq != categoryRequestSeq) return@launch
            when (result) {
                is AppResult.Success -> _uiState.update {
                    it.copy(isCategoriesLoading = false, categories = result.value)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isCategoriesLoading = false, actionError = result.error)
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
            if (!isCurrent(gen)) return@launch
            when (result) {
                is AppResult.Success -> {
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
                    loadCategories(includeInactive = true)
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
            if (!isCurrent(gen)) return@launch
            when (result) {
                is AppResult.Success -> {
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

    private fun isCurrent(expectedGeneration: Long): Boolean =
        authRepository.sessionSnapshotWithGeneration().first == expectedGeneration

    private fun parseDateOrNull(raw: String): LocalDate? {
        val trimmed = raw.trim()
        if (trimmed.isEmpty()) return null
        return try {
            LocalDate.parse(trimmed)
        } catch (_: DateTimeParseException) {
            null
        }
    }
}
