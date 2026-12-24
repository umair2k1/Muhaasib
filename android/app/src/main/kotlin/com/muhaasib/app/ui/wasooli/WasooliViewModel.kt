package com.muhaasib.app.ui.wasooli

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.WasooliAssignmentDto
import com.muhaasib.app.api.generated.models.WasooliAssignmentItemInput
import com.muhaasib.app.api.generated.models.WasooliCollectionDto
import com.muhaasib.app.api.generated.models.WasooliDepositDto
import com.muhaasib.app.api.generated.models.WasooliWorkerOptionDto
import com.muhaasib.app.api.generated.models.WasooliWorkerReportDto
import com.muhaasib.app.api.generated.models.WorkerCashLedgerResultDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.WasooliAssignmentStatuses
import com.muhaasib.app.data.repository.WasooliLimits
import com.muhaasib.app.data.repository.WasooliPaymentModes
import com.muhaasib.app.data.repository.WasooliRepository
import com.muhaasib.app.ui.navigation.BackendPermissions
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.math.BigDecimal
import java.time.LocalDate
import java.util.UUID
import javax.inject.Inject

enum class WasooliTab {
    ASSIGNMENTS,
    COLLECTIONS,
    DEPOSITS,
    CASH_AND_REPORT,
}

enum class WasooliEvent {
    ASSIGNMENT_CREATED,
    ASSIGNMENT_UPDATED,
    ASSIGNMENT_COMPLETED,
    ASSIGNMENT_CANCELLED,
    COLLECTION_RECORDED,
    DIRECT_COLLECTION_RECORDED,
    DEPOSIT_SUBMITTED,
    DEPOSIT_VERIFIED,
    DEPOSIT_REJECTED,
}

data class CreateAssignmentDraft(
    val workerUserId: String = "",
    val customerId: String = "",
    val branchId: String? = null,
    val headerBranchId: String? = null,
    val targetAmountText: String = "",
    val dueDateText: String = "",
    val notes: String = "",
    val idempotencyKey: String? = null,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class EditAssignmentDraft(
    val assignmentId: String,
    val customerName: String,
    val rowVersion: Int?,
    val targetAmountText: String = "",
    val dueDateText: String = "",
    val notes: String = "",
    val lastError: ApiError? = null,
)

data class CancelAssignmentDraft(
    val assignmentId: String,
    val customerName: String,
    val rowVersion: Int?,
    val reason: String = "",
    val lastError: ApiError? = null,
)

data class RecordCollectionDraft(
    val customerId: String = "",
    val customerName: String = "",
    val branchId: String? = null,
    val assignmentId: String? = null,
    val amountText: String = "",
    val paymentMode: String = WasooliPaymentModes.CASH,
    val reference: String = "",
    val notes: String = "",
    val idempotencyKey: UUID? = null,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class DirectOwnerCollectionDraft(
    val workerUserId: String = "",
    val customerId: String = "",
    val branchId: String? = null,
    val assignmentId: String? = null,
    val amountText: String = "",
    val paymentMode: String = WasooliPaymentModes.CASH,
    val depositImmediately: Boolean = true,
    val reference: String = "",
    val notes: String = "",
    val idempotencyKey: UUID? = null,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class SubmitDepositDraft(
    val workerUserId: String? = null,
    val branchId: String? = null,
    val declaredAmountText: String = "",
    val notes: String = "",
    val idempotencyKey: UUID? = null,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class VerifyDepositDraft(
    val depositId: String,
    val workerDisplayName: String,
    val branchId: String?,
    val declaredAmount: BigDecimal,
    val rowVersion: Int?,
    val verifiedAmountText: String,
    val notes: String = "",
    val idempotencyKey: UUID? = null,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class RejectDepositDraft(
    val depositId: String,
    val workerDisplayName: String,
    val branchId: String?,
    val declaredAmount: BigDecimal,
    val rowVersion: Int?,
    val reason: String = "",
    val idempotencyKey: UUID? = null,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class WasooliUiState(
    val activeTab: WasooliTab = WasooliTab.ASSIGNMENTS,
    val currentUserId: String? = null,
    val currentUserDisplayName: String = "",
    val isOwner: Boolean = false,
    val canManage: Boolean = false,
    val canCollect: Boolean = false,
    val canViewAllBranches: Boolean = false,
    val accessibleBranchIds: Set<String> = emptySet(),
    val activeBranchId: String? = null,
    val activeBranchName: String? = null,
    val branchScoped: Boolean = false,
    val branches: List<BranchEntity> = emptyList(),
    val customers: List<CustomerCacheEntity> = emptyList(),
    val workers: List<WasooliWorkerOptionDto> = emptyList(),
    val isLoadingWorkers: Boolean = false,
    val workersError: ApiError? = null,
    val selectedWorkerFilterId: String? = null,
    val ledgerWorkerId: String? = null,
    val isSyncingCustomers: Boolean = false,

    // Assignments
    val assignmentStatusFilter: String? = WasooliAssignmentStatuses.ACTIVE,
    val assignments: List<WasooliAssignmentDto> = emptyList(),
    val assignmentsTotalCount: Int = 0,
    val assignmentsPage: Int = 1,
    val isLoadingAssignments: Boolean = false,
    val isLoadingMoreAssignments: Boolean = false,
    val assignmentsError: ApiError? = null,
    val selectedAssignment: WasooliAssignmentDto? = null,
    val isAssignmentDetailLoading: Boolean = false,
    val assignmentDetailError: ApiError? = null,

    // Collections
    val collectionSourceFilter: String? = null,
    val collections: List<WasooliCollectionDto> = emptyList(),
    val collectionsTotalCount: Int = 0,
    val collectionsPage: Int = 1,
    val isLoadingCollections: Boolean = false,
    val isLoadingMoreCollections: Boolean = false,
    val collectionsError: ApiError? = null,

    // Deposits
    val depositStatusFilter: String? = null,
    val deposits: List<WasooliDepositDto> = emptyList(),
    val depositsTotalCount: Int = 0,
    val depositsPage: Int = 1,
    val isLoadingDeposits: Boolean = false,
    val isLoadingMoreDeposits: Boolean = false,
    val depositsError: ApiError? = null,

    // Cash Ledger & Worker Report
    val cashLedger: WorkerCashLedgerResultDto? = null,
    val isLoadingLedger: Boolean = false,
    val ledgerError: ApiError? = null,
    val submitDepositLedger: WorkerCashLedgerResultDto? = null,
    val isLoadingSubmitDepositLedger: Boolean = false,
    val submitDepositLedgerError: ApiError? = null,
    val workerReport: WasooliWorkerReportDto? = null,
    val isLoadingReport: Boolean = false,
    val reportError: ApiError? = null,

    // Dialog Drafts & Pending Idempotent Retries
    val isSubmitting: Boolean = false,
    val actionError: ApiError? = null,
    val createAssignmentDraft: CreateAssignmentDraft? = null,
    val pendingCreateAssignmentDraft: CreateAssignmentDraft? = null,
    val editAssignmentDraft: EditAssignmentDraft? = null,
    val cancelAssignmentDraft: CancelAssignmentDraft? = null,
    val recordCollectionDraft: RecordCollectionDraft? = null,
    val pendingRecordCollectionDraft: RecordCollectionDraft? = null,
    val directOwnerCollectionDraft: DirectOwnerCollectionDraft? = null,
    val pendingDirectOwnerCollectionDraft: DirectOwnerCollectionDraft? = null,
    val submitDepositDraft: SubmitDepositDraft? = null,
    val pendingSubmitDepositDraft: SubmitDepositDraft? = null,
    val verifyDepositDraft: VerifyDepositDraft? = null,
    val pendingVerifyDrafts: Map<String, VerifyDepositDraft> = emptyMap(),
    val rejectDepositDraft: RejectDepositDraft? = null,
    val pendingRejectDrafts: Map<String, RejectDepositDraft> = emptyMap(),
) {
    val hasMoreAssignments: Boolean get() = assignments.size < assignmentsTotalCount
    val hasMoreCollections: Boolean get() = collections.size < collectionsTotalCount
    val hasMoreDeposits: Boolean get() = deposits.size < depositsTotalCount
    val shopBranches: List<BranchEntity> get() = branches.filter { it.isActive && it.maintainsCashBalance }

    fun canManageDepositBranch(branchId: String?): Boolean {
        if (!canManage) return false
        if (isOwner || canViewAllBranches) return true
        return branchId != null && branchId in accessibleBranchIds
    }
}

private fun ApiError.isAmbiguousOutcome(): Boolean {
    val status = httpStatus
    return isNetworkError || status == null || status == 408 || status == 429 || status >= 500
}

private fun parsePositiveMoney(raw: String): BigDecimal? {
    val trimmed = raw.trim()
    if (trimmed.isEmpty()) return null
    val value = trimmed.toBigDecimalOrNull() ?: return null
    if (value <= BigDecimal.ZERO) return null
    if (value.scale() > 2) return null
    if (value > WasooliLimits.MAX_AMOUNT) return null
    return value
}

private fun parseOptionalIsoDate(raw: String): Result<String?> {
    val trimmed = raw.trim()
    if (trimmed.isEmpty()) return Result.success(null)
    return runCatching { LocalDate.parse(trimmed).toString() }
}

@HiltViewModel
class WasooliViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val wasooliRepository: WasooliRepository,
    private val customerRepository: CustomerRepository,
) : ViewModel() {

    private val _uiState = MutableStateFlow(WasooliUiState())
    val uiState: StateFlow<WasooliUiState> = _uiState

    private val _events = MutableSharedFlow<WasooliEvent>(extraBufferCapacity = 8)
    val events: SharedFlow<WasooliEvent> = _events.asSharedFlow()

    private var assignmentsSeq = 0L
    private var collectionsSeq = 0L
    private var depositsSeq = 0L
    private var ledgerSeq = 0L
    private var submitDepositLedgerSeq = 0L
    private var reportSeq = 0L
    private var workersSeq = 0L
    private var detailSeq = 0L
    private var initialLoadTriggered = false

    init {
        viewModelScope.launch {
            customerRepository.observeCustomers("").collect { cached ->
                _uiState.update { it.copy(customers = cached) }
            }
        }

        viewModelScope.launch {
            combine(
                authRepository.session,
                authRepository.observeBranches(),
            ) { session, branches ->
                Triple(session, branches, AuthRepository.resolveDisplayedActiveBranch(session, branches))
            }.collect { (session, branches, activeBranch) ->
                val isOwner = session?.isOwner == true
                val canManage = session != null && (isOwner || BackendPermissions.WASOOLI_MANAGE in session.permissions)
                val canCollect = session != null && (isOwner || BackendPermissions.WASOOLI_COLLECT in session.permissions || BackendPermissions.WASOOLI_MANAGE in session.permissions)
                val canViewAll = session != null && (isOwner || session.allBranches)
                val previousBranchId = _uiState.value.activeBranchId
                val branchChanged = initialLoadTriggered && previousBranchId != activeBranch?.id
                val prevUserId = _uiState.value.currentUserId
                val resolvedLedgerWorker = when {
                    !canManage -> session?.userId
                    _uiState.value.ledgerWorkerId != null && prevUserId == session?.userId -> _uiState.value.ledgerWorkerId
                    else -> session?.userId
                }

                _uiState.update {
                    val base = it.copy(
                        currentUserId = session?.userId,
                        currentUserDisplayName = session?.displayName.orEmpty(),
                        isOwner = isOwner,
                        canManage = canManage,
                        canCollect = canCollect,
                        canViewAllBranches = canViewAll,
                        accessibleBranchIds = session?.branchIds?.toSet().orEmpty(),
                        activeBranchId = activeBranch?.id,
                        activeBranchName = activeBranch?.name,
                        branches = branches,
                        ledgerWorkerId = resolvedLedgerWorker,
                        selectedWorkerFilterId = if (canManage) it.selectedWorkerFilterId else null,
                    )
                    if (branchChanged) {
                        detailSeq++
                        base.copy(
                            selectedAssignment = null,
                            isAssignmentDetailLoading = false,
                            assignmentDetailError = null,
                        )
                    } else {
                        base
                    }
                }

                if (session != null && canCollect && (!initialLoadTriggered || branchChanged)) {
                    initialLoadTriggered = true
                    refreshAll()
                    if (canManage) {
                        loadWorkers()
                    }
                    if (_uiState.value.customers.isEmpty()) {
                        syncCustomers()
                    }
                }
            }
        }
    }

    fun selectTab(tab: WasooliTab) {
        if (_uiState.value.activeTab == tab) return
        _uiState.update { it.copy(activeTab = tab) }
        when (tab) {
            WasooliTab.ASSIGNMENTS -> if (_uiState.value.assignments.isEmpty() && !_uiState.value.isLoadingAssignments) loadAssignments(1, false)
            WasooliTab.COLLECTIONS -> if (_uiState.value.collections.isEmpty() && !_uiState.value.isLoadingCollections) loadCollections(1, false)
            WasooliTab.DEPOSITS -> if (_uiState.value.deposits.isEmpty() && !_uiState.value.isLoadingDeposits) loadDeposits(1, false)
            WasooliTab.CASH_AND_REPORT -> {
                if (_uiState.value.cashLedger == null && !_uiState.value.isLoadingLedger) loadCashLedger()
                if (_uiState.value.workerReport == null && !_uiState.value.isLoadingReport) loadWorkerReport()
            }
        }
    }

    fun setBranchScoped(scoped: Boolean) {
        if (_uiState.value.branchScoped == scoped) return
        _uiState.update { it.copy(branchScoped = scoped) }
        refreshAll()
    }

    fun setWorkerFilter(workerUserId: String?) {
        val state = _uiState.value
        if (!state.canManage) return
        val normalized = workerUserId?.takeIf { it.isNotBlank() }
        if (state.selectedWorkerFilterId == normalized) return
        val nextLedgerWorker = normalized ?: state.currentUserId
        val ledgerWorkerChanged = nextLedgerWorker != state.ledgerWorkerId
        if (ledgerWorkerChanged) ledgerSeq++
        _uiState.update {
            it.copy(
                selectedWorkerFilterId = normalized,
                ledgerWorkerId = nextLedgerWorker,
                cashLedger = if (ledgerWorkerChanged) null else it.cashLedger,
                ledgerError = if (ledgerWorkerChanged) null else it.ledgerError,
            )
        }
        refreshAll()
    }

    fun setLedgerWorker(workerUserId: String) {
        val state = _uiState.value
        if (!state.canManage) return
        if (state.ledgerWorkerId == workerUserId) return
        ledgerSeq++
        _uiState.update {
            it.copy(
                ledgerWorkerId = workerUserId,
                cashLedger = null,
                ledgerError = null,
            )
        }
        loadCashLedger()
    }

    fun setAssignmentStatusFilter(status: String?) {
        if (_uiState.value.assignmentStatusFilter == status) return
        _uiState.update { it.copy(assignmentStatusFilter = status) }
        loadAssignments(page = 1, append = false)
    }

    fun setCollectionSourceFilter(source: String?) {
        if (_uiState.value.collectionSourceFilter == source) return
        _uiState.update { it.copy(collectionSourceFilter = source) }
        loadCollections(page = 1, append = false)
    }

    fun setDepositStatusFilter(status: String?) {
        if (_uiState.value.depositStatusFilter == status) return
        _uiState.update { it.copy(depositStatusFilter = status) }
        loadDeposits(page = 1, append = false)
    }

    fun refreshAll() {
        val state = _uiState.value
        if (!state.canCollect) return
        loadAssignments(page = 1, append = false)
        loadCollections(page = 1, append = false)
        loadDeposits(page = 1, append = false)
        loadCashLedger()
        loadWorkerReport()
        if (state.canManage) {
            loadWorkers()
        }
    }

    fun syncCustomers() {
        if (_uiState.value.isSyncingCustomers) return
        _uiState.update { it.copy(isSyncingCustomers = true) }
        viewModelScope.launch {
            val res = customerRepository.syncCustomers()
            _uiState.update {
                it.copy(
                    isSyncingCustomers = false,
                    actionError = if (res is AppResult.Failure) res.error else it.actionError,
                )
            }
        }
    }

    fun loadWorkers() {
        val state = _uiState.value
        if (!state.canManage) return
        val seq = ++workersSeq
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update { it.copy(isLoadingWorkers = true, workersError = null) }
        viewModelScope.launch {
            when (val res = wasooliRepository.listWorkers(includeInactive = false, expectedGeneration = gen)) {
                is AppResult.Success -> {
                    if (seq != workersSeq) return@launch
                    _uiState.update { it.copy(workers = res.value, isLoadingWorkers = false, workersError = null) }
                }
                is AppResult.Failure -> {
                    if (seq != workersSeq) return@launch
                    _uiState.update { it.copy(isLoadingWorkers = false, workersError = res.error) }
                }
            }
        }
    }

    private fun effectiveBranchFilter(): String? {
        val state = _uiState.value
        return if (state.branchScoped) state.activeBranchId else null
    }

    private fun effectiveWorkerFilter(): String? {
        val state = _uiState.value
        return if (state.canManage) state.selectedWorkerFilterId else null
    }

    fun loadAssignments(page: Int = 1, append: Boolean = false) {
        val state = _uiState.value
        if (!state.canCollect) return
        val seq = ++assignmentsSeq
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update {
            if (append) {
                it.copy(isLoadingMoreAssignments = true, assignmentsError = null)
            } else {
                it.copy(isLoadingAssignments = true, assignmentsError = null)
            }
        }
        viewModelScope.launch {
            val res = wasooliRepository.listAssignments(
                workerUserId = effectiveWorkerFilter(),
                branchId = effectiveBranchFilter(),
                status = state.assignmentStatusFilter,
                page = page,
                pageSize = PAGE_SIZE,
                expectedGeneration = gen,
            )
            if (seq != assignmentsSeq) return@launch
            when (res) {
                is AppResult.Success -> {
                    val incoming = res.value.items.orEmpty()
                    _uiState.update { cur ->
                        val merged = if (append) {
                            (cur.assignments + incoming).distinctBy { it.id }
                        } else {
                            incoming
                        }
                        cur.copy(
                            assignments = merged,
                            assignmentsTotalCount = res.value.totalCount ?: merged.size,
                            assignmentsPage = page,
                            isLoadingAssignments = false,
                            isLoadingMoreAssignments = false,
                            assignmentsError = null,
                        )
                    }
                }
                is AppResult.Failure -> {
                    _uiState.update {
                        it.copy(
                            isLoadingAssignments = false,
                            isLoadingMoreAssignments = false,
                            assignmentsError = res.error,
                        )
                    }
                }
            }
        }
    }

    fun loadMoreAssignments() {
        val state = _uiState.value
        if (state.isLoadingAssignments || state.isLoadingMoreAssignments || !state.hasMoreAssignments) return
        loadAssignments(page = state.assignmentsPage + 1, append = true)
    }

    fun openAssignmentDetail(assignment: WasooliAssignmentDto) {
        val id = assignment.id ?: return
        val seq = ++detailSeq
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update {
            it.copy(
                selectedAssignment = assignment,
                isAssignmentDetailLoading = true,
                assignmentDetailError = null,
            )
        }
        viewModelScope.launch {
            val res = wasooliRepository.getAssignmentById(id = id, recentPaymentsLimit = 20, expectedGeneration = gen)
            if (seq != detailSeq) return@launch
            when (res) {
                is AppResult.Success -> _uiState.update {
                    it.copy(
                        selectedAssignment = res.value,
                        isAssignmentDetailLoading = false,
                        assignmentDetailError = null,
                    )
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isAssignmentDetailLoading = false,
                        assignmentDetailError = res.error,
                    )
                }
            }
        }
    }

    fun closeAssignmentDetail() {
        detailSeq++
        _uiState.update {
            it.copy(
                selectedAssignment = null,
                isAssignmentDetailLoading = false,
                assignmentDetailError = null,
            )
        }
    }

    fun loadCollections(page: Int = 1, append: Boolean = false) {
        val state = _uiState.value
        if (!state.canCollect) return
        val seq = ++collectionsSeq
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update {
            if (append) {
                it.copy(isLoadingMoreCollections = true, collectionsError = null)
            } else {
                it.copy(isLoadingCollections = true, collectionsError = null)
            }
        }
        viewModelScope.launch {
            val res = wasooliRepository.listCollections(
                workerUserId = effectiveWorkerFilter(),
                branchId = effectiveBranchFilter(),
                source = state.collectionSourceFilter,
                page = page,
                pageSize = PAGE_SIZE,
                expectedGeneration = gen,
            )
            if (seq != collectionsSeq) return@launch
            when (res) {
                is AppResult.Success -> {
                    val incoming = res.value.items.orEmpty()
                    _uiState.update { cur ->
                        val merged = if (append) {
                            (cur.collections + incoming).distinctBy { it.collectionId }
                        } else {
                            incoming
                        }
                        cur.copy(
                            collections = merged,
                            collectionsTotalCount = res.value.totalCount ?: merged.size,
                            collectionsPage = page,
                            isLoadingCollections = false,
                            isLoadingMoreCollections = false,
                            collectionsError = null,
                        )
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isLoadingCollections = false,
                        isLoadingMoreCollections = false,
                        collectionsError = res.error,
                    )
                }
            }
        }
    }

    fun loadMoreCollections() {
        val state = _uiState.value
        if (state.isLoadingCollections || state.isLoadingMoreCollections || !state.hasMoreCollections) return
        loadCollections(page = state.collectionsPage + 1, append = true)
    }

    fun loadDeposits(page: Int = 1, append: Boolean = false) {
        val state = _uiState.value
        if (!state.canCollect) return
        val seq = ++depositsSeq
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update {
            if (append) {
                it.copy(isLoadingMoreDeposits = true, depositsError = null)
            } else {
                it.copy(isLoadingDeposits = true, depositsError = null)
            }
        }
        viewModelScope.launch {
            val res = wasooliRepository.listDeposits(
                workerUserId = effectiveWorkerFilter(),
                branchId = effectiveBranchFilter(),
                status = state.depositStatusFilter,
                page = page,
                pageSize = PAGE_SIZE,
                expectedGeneration = gen,
            )
            if (seq != depositsSeq) return@launch
            when (res) {
                is AppResult.Success -> {
                    val incoming = res.value.items.orEmpty()
                    _uiState.update { cur ->
                        val merged = if (append) {
                            (cur.deposits + incoming).distinctBy { it.id }
                        } else {
                            incoming
                        }
                        cur.copy(
                            deposits = merged,
                            depositsTotalCount = res.value.totalCount ?: merged.size,
                            depositsPage = page,
                            isLoadingDeposits = false,
                            isLoadingMoreDeposits = false,
                            depositsError = null,
                        )
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isLoadingDeposits = false,
                        isLoadingMoreDeposits = false,
                        depositsError = res.error,
                    )
                }
            }
        }
    }

    fun loadMoreDeposits() {
        val state = _uiState.value
        if (state.isLoadingDeposits || state.isLoadingMoreDeposits || !state.hasMoreDeposits) return
        loadDeposits(page = state.depositsPage + 1, append = true)
    }

    fun loadCashLedger() {
        val state = _uiState.value
        if (!state.canCollect) return
        val seq = ++ledgerSeq
        val gen = authRepository.sessionSnapshotWithGeneration().first
        val targetWorkerId = if (state.canManage) state.ledgerWorkerId ?: state.currentUserId else null
        _uiState.update {
            val staleLedger = it.cashLedger != null && targetWorkerId != null && it.cashLedger.workerUserId != targetWorkerId
            it.copy(
                cashLedger = if (staleLedger) null else it.cashLedger,
                isLoadingLedger = true,
                ledgerError = null,
            )
        }
        viewModelScope.launch {
            val res = wasooliRepository.getWorkerCashLedger(
                workerUserId = targetWorkerId,
                expectedGeneration = gen,
            )
            if (seq != ledgerSeq) return@launch
            when (res) {
                is AppResult.Success -> _uiState.update {
                    it.copy(cashLedger = res.value, isLoadingLedger = false, ledgerError = null)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingLedger = false, ledgerError = res.error)
                }
            }
        }
    }

    fun loadSubmitDepositLedger(workerUserId: String?) {
        val state = _uiState.value
        if (!state.canCollect) return
        val seq = ++submitDepositLedgerSeq
        val gen = authRepository.sessionSnapshotWithGeneration().first
        val targetWorkerId = if (state.canManage) workerUserId ?: state.currentUserId else null
        _uiState.update {
            it.copy(
                submitDepositLedger = null,
                isLoadingSubmitDepositLedger = true,
                submitDepositLedgerError = null,
            )
        }
        viewModelScope.launch {
            val res = wasooliRepository.getWorkerCashLedger(
                workerUserId = targetWorkerId,
                expectedGeneration = gen,
            )
            if (seq != submitDepositLedgerSeq) return@launch
            when (res) {
                is AppResult.Success -> _uiState.update {
                    it.copy(
                        submitDepositLedger = res.value,
                        isLoadingSubmitDepositLedger = false,
                        submitDepositLedgerError = null,
                    )
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isLoadingSubmitDepositLedger = false,
                        submitDepositLedgerError = res.error,
                    )
                }
            }
        }
    }

    fun loadWorkerReport() {
        val state = _uiState.value
        if (!state.canCollect) return
        val seq = ++reportSeq
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update { it.copy(isLoadingReport = true, reportError = null) }
        viewModelScope.launch {
            val res = wasooliRepository.getWorkerReport(
                workerUserId = effectiveWorkerFilter(),
                branchId = effectiveBranchFilter(),
                expectedGeneration = gen,
            )
            if (seq != reportSeq) return@launch
            when (res) {
                is AppResult.Success -> _uiState.update {
                    it.copy(workerReport = res.value, isLoadingReport = false, reportError = null)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingReport = false, reportError = res.error)
                }
            }
        }
    }

    // --- Create Assignment (Manager/Owner) ---

    fun openCreateAssignmentDialog() {
        val state = _uiState.value
        if (!state.canManage) return
        val existing = state.pendingCreateAssignmentDraft
        if (existing != null) {
            _uiState.update { it.copy(createAssignmentDraft = existing) }
            return
        }
        val defaultWorker = state.selectedWorkerFilterId ?: state.workers.firstOrNull()?.id.orEmpty()
        _uiState.update {
            it.copy(
                createAssignmentDraft = CreateAssignmentDraft(
                    workerUserId = defaultWorker,
                    branchId = null,
                    headerBranchId = state.activeBranchId,
                ),
            )
        }
    }

    fun updateCreateAssignmentDraft(transform: (CreateAssignmentDraft) -> CreateAssignmentDraft) {
        _uiState.update { cur ->
            val draft = cur.createAssignmentDraft ?: return@update cur
            if (draft.isLockedForRetry) return@update cur
            cur.copy(createAssignmentDraft = transform(draft).copy(lastError = null))
        }
    }

    fun dismissCreateAssignmentDialog() {
        _uiState.update { it.copy(createAssignmentDraft = null) }
    }

    fun discardCreateAssignmentRetry() {
        _uiState.update { it.copy(createAssignmentDraft = null, pendingCreateAssignmentDraft = null) }
    }

    fun submitCreateAssignment() {
        val state = _uiState.value
        if (!state.canManage || state.isSubmitting) return
        val draft = state.createAssignmentDraft ?: return

        if (draft.workerUserId.isBlank()) {
            _uiState.update { it.copy(createAssignmentDraft = draft.copy(lastError = ApiError("worker_required", "Select a worker."))) }
            return
        }
        if (draft.customerId.isBlank()) {
            _uiState.update { it.copy(createAssignmentDraft = draft.copy(lastError = ApiError("customer_required", "Select a customer."))) }
            return
        }
        val targetAmount = if (draft.targetAmountText.isBlank()) {
            null
        } else {
            parsePositiveMoney(draft.targetAmountText) ?: run {
                _uiState.update {
                    it.copy(createAssignmentDraft = draft.copy(lastError = ApiError("invalid_target", "Enter a valid positive target amount (up to 2 decimals).")))
                }
                return
            }
        }
        val dueDate = parseOptionalIsoDate(draft.dueDateText).getOrElse {
            _uiState.update {
                it.copy(createAssignmentDraft = draft.copy(lastError = ApiError("invalid_due_date", "Use YYYY-MM-DD format for due date.")))
            }
            return
        }
        if (draft.notes.trim().length > WasooliLimits.MAX_NOTES_LENGTH) {
            _uiState.update {
                it.copy(createAssignmentDraft = draft.copy(lastError = ApiError("notes_too_long", "Notes must be at most ${WasooliLimits.MAX_NOTES_LENGTH} characters.")))
            }
            return
        }

        val idempotencyKey = draft.idempotencyKey ?: UUID.randomUUID().toString()
        val pinnedHeaderBranchId = draft.headerBranchId ?: state.activeBranchId
        val lockedDraft = draft.copy(idempotencyKey = idempotencyKey, headerBranchId = pinnedHeaderBranchId)
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update { it.copy(isSubmitting = true, createAssignmentDraft = lockedDraft, actionError = null) }

        viewModelScope.launch {
            val res = wasooliRepository.createAssignments(
                workerUserId = lockedDraft.workerUserId,
                items = listOf(
                    WasooliAssignmentItemInput(
                        customerId = lockedDraft.customerId,
                        branchId = lockedDraft.branchId?.takeIf { it.isNotBlank() },
                        targetAmount = targetAmount,
                        dueDate = dueDate,
                        notes = lockedDraft.notes.trim().ifEmpty { null },
                    ),
                ),
                headerBranchId = pinnedHeaderBranchId,
                idempotencyKey = idempotencyKey,
                expectedGeneration = gen,
            )
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            createAssignmentDraft = null,
                            pendingCreateAssignmentDraft = null,
                        )
                    }
                    _events.tryEmit(WasooliEvent.ASSIGNMENT_CREATED)
                    loadAssignments(1, false)
                    loadWorkerReport()
                }
                is AppResult.Failure -> {
                    val ambiguous = res.error.isAmbiguousOutcome()
                    val updated = lockedDraft.copy(isLockedForRetry = ambiguous, lastError = res.error)
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            createAssignmentDraft = updated,
                            pendingCreateAssignmentDraft = if (ambiguous) updated else null,
                        )
                    }
                }
            }
        }
    }

    // --- Edit / Complete Assignment (Manager/Owner) ---

    fun openEditAssignmentDialog(assignment: WasooliAssignmentDto) {
        if (!_uiState.value.canManage) return
        val id = assignment.id ?: return
        _uiState.update {
            it.copy(
                editAssignmentDraft = EditAssignmentDraft(
                    assignmentId = id,
                    customerName = assignment.customerName.orEmpty(),
                    rowVersion = assignment.rowVersion,
                    targetAmountText = assignment.targetAmount?.stripTrailingZeros()?.toPlainString().orEmpty(),
                    dueDateText = assignment.dueDate.orEmpty(),
                    notes = assignment.notes.orEmpty(),
                ),
            )
        }
    }

    fun updateEditAssignmentDraft(transform: (EditAssignmentDraft) -> EditAssignmentDraft) {
        _uiState.update { cur ->
            val draft = cur.editAssignmentDraft ?: return@update cur
            cur.copy(editAssignmentDraft = transform(draft).copy(lastError = null))
        }
    }

    fun dismissEditAssignmentDialog() {
        _uiState.update { it.copy(editAssignmentDraft = null) }
    }

    fun submitEditAssignment(markCompleted: Boolean = false) {
        val state = _uiState.value
        if (!state.canManage || state.isSubmitting) return
        val draft = state.editAssignmentDraft ?: return

        val targetAmount = if (draft.targetAmountText.isBlank()) {
            null
        } else {
            parsePositiveMoney(draft.targetAmountText) ?: run {
                _uiState.update {
                    it.copy(editAssignmentDraft = draft.copy(lastError = ApiError("invalid_target", "Enter a valid positive target amount (up to 2 decimals).")))
                }
                return
            }
        }
        val dueDate = parseOptionalIsoDate(draft.dueDateText).getOrElse {
            _uiState.update {
                it.copy(editAssignmentDraft = draft.copy(lastError = ApiError("invalid_due_date", "Use YYYY-MM-DD format for due date.")))
            }
            return
        }
        if (draft.notes.trim().length > WasooliLimits.MAX_NOTES_LENGTH) {
            _uiState.update {
                it.copy(editAssignmentDraft = draft.copy(lastError = ApiError("notes_too_long", "Notes must be at most ${WasooliLimits.MAX_NOTES_LENGTH} characters.")))
            }
            return
        }

        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            val res = wasooliRepository.updateAssignment(
                id = draft.assignmentId,
                targetAmount = targetAmount,
                updateTargetAmount = true,
                dueDate = dueDate,
                updateDueDate = true,
                notes = draft.notes.trim().ifEmpty { null },
                updateNotes = true,
                markCompleted = markCompleted,
                expectedRowVersion = draft.rowVersion,
                expectedGeneration = gen,
            )
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            editAssignmentDraft = null,
                            selectedAssignment = if (it.selectedAssignment?.id == res.value.id) res.value else it.selectedAssignment,
                        )
                    }
                    _events.tryEmit(if (markCompleted) WasooliEvent.ASSIGNMENT_COMPLETED else WasooliEvent.ASSIGNMENT_UPDATED)
                    loadAssignments(1, false)
                    loadWorkerReport()
                }
                is AppResult.Failure -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            editAssignmentDraft = draft.copy(lastError = res.error),
                        )
                    }
                    if (res.error.code == "wasooli_assignment_stale_state") {
                        loadAssignments(1, false)
                    }
                }
            }
        }
    }

    fun markAssignmentCompleted(assignment: WasooliAssignmentDto) {
        val state = _uiState.value
        if (!state.canManage || state.isSubmitting) return
        val id = assignment.id ?: return
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            val res = wasooliRepository.updateAssignment(
                id = id,
                markCompleted = true,
                expectedRowVersion = assignment.rowVersion,
                expectedGeneration = gen,
            )
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            selectedAssignment = if (it.selectedAssignment?.id == res.value.id) res.value else it.selectedAssignment,
                        )
                    }
                    _events.tryEmit(WasooliEvent.ASSIGNMENT_COMPLETED)
                    loadAssignments(1, false)
                    loadWorkerReport()
                }
                is AppResult.Failure -> {
                    _uiState.update { it.copy(isSubmitting = false, actionError = res.error) }
                    if (res.error.code == "wasooli_assignment_stale_state") {
                        loadAssignments(1, false)
                    }
                }
            }
        }
    }

    // --- Cancel Assignment (Manager/Owner) ---

    fun openCancelAssignmentDialog(assignment: WasooliAssignmentDto) {
        if (!_uiState.value.canManage) return
        val id = assignment.id ?: return
        _uiState.update {
            it.copy(
                cancelAssignmentDraft = CancelAssignmentDraft(
                    assignmentId = id,
                    customerName = assignment.customerName.orEmpty(),
                    rowVersion = assignment.rowVersion,
                ),
            )
        }
    }

    fun updateCancelAssignmentReason(reason: String) {
        _uiState.update { cur ->
            val draft = cur.cancelAssignmentDraft ?: return@update cur
            cur.copy(cancelAssignmentDraft = draft.copy(reason = reason, lastError = null))
        }
    }

    fun dismissCancelAssignmentDialog() {
        _uiState.update { it.copy(cancelAssignmentDraft = null) }
    }

    fun submitCancelAssignment() {
        val state = _uiState.value
        if (!state.canManage || state.isSubmitting) return
        val draft = state.cancelAssignmentDraft ?: return
        if (draft.reason.trim().length > WasooliLimits.MAX_NOTES_LENGTH) {
            _uiState.update {
                it.copy(cancelAssignmentDraft = draft.copy(lastError = ApiError("reason_too_long", "Reason must be at most ${WasooliLimits.MAX_NOTES_LENGTH} characters.")))
            }
            return
        }
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            val res = wasooliRepository.cancelAssignment(
                id = draft.assignmentId,
                reason = draft.reason.trim().ifEmpty { null },
                expectedRowVersion = draft.rowVersion,
                expectedGeneration = gen,
            )
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            cancelAssignmentDraft = null,
                            selectedAssignment = if (it.selectedAssignment?.id == res.value.id) res.value else it.selectedAssignment,
                        )
                    }
                    _events.tryEmit(WasooliEvent.ASSIGNMENT_CANCELLED)
                    loadAssignments(1, false)
                    loadWorkerReport()
                }
                is AppResult.Failure -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            cancelAssignmentDraft = draft.copy(lastError = res.error),
                        )
                    }
                    if (res.error.code == "wasooli_assignment_stale_state") {
                        loadAssignments(1, false)
                    }
                }
            }
        }
    }

    // --- Record Collection (Worker / Manager) ---

    fun openRecordCollectionDialog(assignment: WasooliAssignmentDto? = null) {
        val state = _uiState.value
        if (!state.canCollect) return
        if (assignment != null && !assignment.workerUserId.isNullOrBlank() && assignment.workerUserId != state.currentUserId) {
            return
        }
        val existing = state.pendingRecordCollectionDraft
        if (existing != null) {
            _uiState.update { it.copy(recordCollectionDraft = existing) }
            return
        }
        val defaultBranch = assignment?.branchId ?: state.activeBranchId ?: state.branches.firstOrNull()?.id
        val prefillAmount = assignment?.remainingTargetAmount
            ?.takeIf { it > BigDecimal.ZERO }
            ?.stripTrailingZeros()
            ?.toPlainString()
            .orEmpty()
        _uiState.update {
            it.copy(
                recordCollectionDraft = RecordCollectionDraft(
                    customerId = assignment?.customerId.orEmpty(),
                    customerName = assignment?.customerName.orEmpty(),
                    branchId = defaultBranch,
                    assignmentId = assignment?.id,
                    amountText = prefillAmount,
                ),
            )
        }
    }

    fun updateRecordCollectionDraft(transform: (RecordCollectionDraft) -> RecordCollectionDraft) {
        _uiState.update { cur ->
            val draft = cur.recordCollectionDraft ?: return@update cur
            if (draft.isLockedForRetry) return@update cur
            cur.copy(recordCollectionDraft = transform(draft).copy(lastError = null))
        }
    }

    fun dismissRecordCollectionDialog() {
        _uiState.update { it.copy(recordCollectionDraft = null) }
    }

    fun discardRecordCollectionRetry() {
        _uiState.update { it.copy(recordCollectionDraft = null, pendingRecordCollectionDraft = null) }
    }

    fun submitRecordCollection() {
        val state = _uiState.value
        if (!state.canCollect || state.isSubmitting) return
        val draft = state.recordCollectionDraft ?: return

        if (draft.customerId.isBlank()) {
            _uiState.update { it.copy(recordCollectionDraft = draft.copy(lastError = ApiError("customer_required", "Select a customer."))) }
            return
        }
        val amount = parsePositiveMoney(draft.amountText) ?: run {
            _uiState.update { it.copy(recordCollectionDraft = draft.copy(lastError = ApiError("invalid_amount", "Enter a valid positive amount (up to 2 decimals)."))) }
            return
        }
        val branchId = draft.branchId?.takeIf { it.isNotBlank() } ?: run {
            _uiState.update { it.copy(recordCollectionDraft = draft.copy(lastError = ApiError("branch_required", "Select a branch."))) }
            return
        }
        if (draft.reference.trim().length > WasooliLimits.MAX_REFERENCE_LENGTH) {
            _uiState.update { it.copy(recordCollectionDraft = draft.copy(lastError = ApiError("reference_too_long", "Reference must be at most ${WasooliLimits.MAX_REFERENCE_LENGTH} characters."))) }
            return
        }
        if (draft.notes.trim().length > WasooliLimits.MAX_NOTES_LENGTH) {
            _uiState.update { it.copy(recordCollectionDraft = draft.copy(lastError = ApiError("notes_too_long", "Notes must be at most ${WasooliLimits.MAX_NOTES_LENGTH} characters."))) }
            return
        }

        val key = draft.idempotencyKey ?: UUID.randomUUID()
        val lockedDraft = draft.copy(idempotencyKey = key)
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update { it.copy(isSubmitting = true, recordCollectionDraft = lockedDraft, actionError = null) }

        viewModelScope.launch {
            val res = wasooliRepository.recordCollection(
                customerId = lockedDraft.customerId,
                amount = amount,
                paymentMode = lockedDraft.paymentMode,
                branchId = branchId,
                assignmentId = lockedDraft.assignmentId,
                reference = lockedDraft.reference,
                notes = lockedDraft.notes,
                idempotencyKey = key,
                expectedGeneration = gen,
            )
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            recordCollectionDraft = null,
                            pendingRecordCollectionDraft = null,
                        )
                    }
                    _events.tryEmit(WasooliEvent.COLLECTION_RECORDED)
                    loadCollections(1, false)
                    loadAssignments(1, false)
                    loadCashLedger()
                    loadWorkerReport()
                }
                is AppResult.Failure -> {
                    val ambiguous = res.error.isAmbiguousOutcome()
                    val updated = lockedDraft.copy(isLockedForRetry = ambiguous, lastError = res.error)
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            recordCollectionDraft = updated,
                            pendingRecordCollectionDraft = if (ambiguous) updated else null,
                        )
                    }
                }
            }
        }
    }

    // --- Direct Owner Collection (Owner only) ---

    fun openDirectOwnerCollectionDialog() {
        val state = _uiState.value
        if (!state.isOwner) return
        val existing = state.pendingDirectOwnerCollectionDraft
        if (existing != null) {
            _uiState.update { it.copy(directOwnerCollectionDraft = existing) }
            return
        }
        val defaultWorker = state.selectedWorkerFilterId ?: state.workers.firstOrNull()?.id.orEmpty()
        val defaultBranch = state.shopBranches.firstOrNull { it.id == state.activeBranchId }?.id
            ?: state.shopBranches.firstOrNull()?.id
            ?: state.activeBranchId
        _uiState.update {
            it.copy(
                directOwnerCollectionDraft = DirectOwnerCollectionDraft(
                    workerUserId = defaultWorker,
                    branchId = defaultBranch,
                    depositImmediately = true,
                ),
            )
        }
    }

    fun updateDirectOwnerCollectionDraft(transform: (DirectOwnerCollectionDraft) -> DirectOwnerCollectionDraft) {
        _uiState.update { cur ->
            val draft = cur.directOwnerCollectionDraft ?: return@update cur
            if (draft.isLockedForRetry) return@update cur
            cur.copy(directOwnerCollectionDraft = transform(draft).copy(lastError = null))
        }
    }

    fun dismissDirectOwnerCollectionDialog() {
        _uiState.update { it.copy(directOwnerCollectionDraft = null) }
    }

    fun discardDirectOwnerCollectionRetry() {
        _uiState.update { it.copy(directOwnerCollectionDraft = null, pendingDirectOwnerCollectionDraft = null) }
    }

    fun submitDirectOwnerCollection() {
        val state = _uiState.value
        if (!state.isOwner || state.isSubmitting) return
        val draft = state.directOwnerCollectionDraft ?: return

        if (draft.workerUserId.isBlank()) {
            _uiState.update { it.copy(directOwnerCollectionDraft = draft.copy(lastError = ApiError("worker_required", "Select a worker."))) }
            return
        }
        if (draft.customerId.isBlank()) {
            _uiState.update { it.copy(directOwnerCollectionDraft = draft.copy(lastError = ApiError("customer_required", "Select a customer."))) }
            return
        }
        val amount = parsePositiveMoney(draft.amountText) ?: run {
            _uiState.update { it.copy(directOwnerCollectionDraft = draft.copy(lastError = ApiError("invalid_amount", "Enter a valid positive amount (up to 2 decimals)."))) }
            return
        }
        val branchId = draft.branchId?.takeIf { it.isNotBlank() } ?: run {
            _uiState.update { it.copy(directOwnerCollectionDraft = draft.copy(lastError = ApiError("branch_required", "Select a shop branch."))) }
            return
        }
        val isCash = draft.paymentMode.equals(WasooliPaymentModes.CASH, ignoreCase = true)
        val depositImmediately = isCash && draft.depositImmediately
        if (depositImmediately) {
            val branch = state.branches.firstOrNull { it.id == branchId }
            if (branch != null && !branch.maintainsCashBalance) {
                _uiState.update {
                    it.copy(directOwnerCollectionDraft = draft.copy(lastError = ApiError("non_shop_location_not_allowed", "Select a shop branch that maintains a cash balance for immediate deposit.")))
                }
                return
            }
        }
        if (draft.reference.trim().length > WasooliLimits.MAX_REFERENCE_LENGTH) {
            _uiState.update { it.copy(directOwnerCollectionDraft = draft.copy(lastError = ApiError("reference_too_long", "Reference must be at most ${WasooliLimits.MAX_REFERENCE_LENGTH} characters."))) }
            return
        }
        if (draft.notes.trim().length > WasooliLimits.MAX_NOTES_LENGTH) {
            _uiState.update { it.copy(directOwnerCollectionDraft = draft.copy(lastError = ApiError("notes_too_long", "Notes must be at most ${WasooliLimits.MAX_NOTES_LENGTH} characters."))) }
            return
        }

        val key = draft.idempotencyKey ?: UUID.randomUUID()
        val lockedDraft = draft.copy(idempotencyKey = key)
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update { it.copy(isSubmitting = true, directOwnerCollectionDraft = lockedDraft, actionError = null) }

        viewModelScope.launch {
            val res = wasooliRepository.recordDirectOwnerCollection(
                workerUserId = lockedDraft.workerUserId,
                customerId = lockedDraft.customerId,
                amount = amount,
                paymentMode = lockedDraft.paymentMode,
                branchId = branchId,
                assignmentId = lockedDraft.assignmentId,
                depositImmediately = depositImmediately,
                reference = lockedDraft.reference,
                notes = lockedDraft.notes,
                idempotencyKey = key,
                expectedGeneration = gen,
            )
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            directOwnerCollectionDraft = null,
                            pendingDirectOwnerCollectionDraft = null,
                        )
                    }
                    _events.tryEmit(WasooliEvent.DIRECT_COLLECTION_RECORDED)
                    loadCollections(1, false)
                    loadDeposits(1, false)
                    loadAssignments(1, false)
                    loadCashLedger()
                    loadWorkerReport()
                }
                is AppResult.Failure -> {
                    val ambiguous = res.error.isAmbiguousOutcome()
                    val updated = lockedDraft.copy(isLockedForRetry = ambiguous, lastError = res.error)
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            directOwnerCollectionDraft = updated,
                            pendingDirectOwnerCollectionDraft = if (ambiguous) updated else null,
                        )
                    }
                }
            }
        }
    }

    // --- Submit Deposit (Worker / Manager) ---

    fun openSubmitDepositDialog() {
        val state = _uiState.value
        if (!state.canCollect) return
        val existing = state.pendingSubmitDepositDraft
        if (existing != null) {
            _uiState.update { it.copy(submitDepositDraft = existing) }
            loadSubmitDepositLedger(existing.workerUserId)
            return
        }
        val defaultBranch = state.shopBranches.firstOrNull { it.id == state.activeBranchId }?.id
            ?: state.shopBranches.firstOrNull()?.id
        val defaultWorker = if (state.canManage) state.selectedWorkerFilterId ?: state.currentUserId else state.currentUserId
        _uiState.update {
            it.copy(
                submitDepositDraft = SubmitDepositDraft(
                    workerUserId = defaultWorker,
                    branchId = defaultBranch,
                ),
            )
        }
        loadSubmitDepositLedger(defaultWorker)
    }

    fun updateSubmitDepositDraft(transform: (SubmitDepositDraft) -> SubmitDepositDraft) {
        var workerToReload: String? = null
        var shouldReload = false
        _uiState.update { cur ->
            val draft = cur.submitDepositDraft ?: return@update cur
            if (draft.isLockedForRetry) return@update cur
            val next = transform(draft).copy(lastError = null)
            if (next.workerUserId != draft.workerUserId) {
                workerToReload = next.workerUserId
                shouldReload = true
                cur.copy(
                    submitDepositDraft = next,
                    submitDepositLedger = null,
                    submitDepositLedgerError = null,
                )
            } else {
                cur.copy(submitDepositDraft = next)
            }
        }
        if (shouldReload) {
            loadSubmitDepositLedger(workerToReload)
        }
    }

    fun dismissSubmitDepositDialog() {
        submitDepositLedgerSeq++
        _uiState.update {
            it.copy(
                submitDepositDraft = null,
                submitDepositLedger = null,
                isLoadingSubmitDepositLedger = false,
                submitDepositLedgerError = null,
            )
        }
    }

    fun discardSubmitDepositRetry() {
        submitDepositLedgerSeq++
        _uiState.update {
            it.copy(
                submitDepositDraft = null,
                pendingSubmitDepositDraft = null,
                submitDepositLedger = null,
                isLoadingSubmitDepositLedger = false,
                submitDepositLedgerError = null,
            )
        }
    }

    fun submitDeposit() {
        val state = _uiState.value
        if (!state.canCollect || state.isSubmitting) return
        val draft = state.submitDepositDraft ?: return

        val amount = parsePositiveMoney(draft.declaredAmountText) ?: run {
            _uiState.update { it.copy(submitDepositDraft = draft.copy(lastError = ApiError("invalid_amount", "Enter a valid positive deposit amount (up to 2 decimals)."))) }
            return
        }
        val branchId = draft.branchId?.takeIf { it.isNotBlank() } ?: run {
            _uiState.update { it.copy(submitDepositDraft = draft.copy(lastError = ApiError("branch_required", "Select a shop branch to deposit cash."))) }
            return
        }
        val selectedBranch = state.branches.firstOrNull { it.id == branchId }
        if (selectedBranch != null && !selectedBranch.maintainsCashBalance) {
            _uiState.update { it.copy(submitDepositDraft = draft.copy(lastError = ApiError("non_shop_location_not_allowed", "Deposits must be made at a shop branch that maintains a cash balance."))) }
            return
        }
        val targetWorkerId = if (state.canManage) draft.workerUserId else null
        // Skip local available-cash preflight on locked retries so the retained idempotency key
        // reaches backend IdempotencyBehavior replay (which runs before the availability check).
        if (!draft.isLockedForRetry) {
            val ledger = state.submitDepositLedger
            val expectedWorkerId = targetWorkerId ?: state.currentUserId
            if (ledger != null && (expectedWorkerId == null || ledger.workerUserId == expectedWorkerId)) {
                val available = ledger.availableToDeposit ?: BigDecimal.ZERO
                if (amount > available) {
                    _uiState.update {
                        it.copy(submitDepositDraft = draft.copy(lastError = ApiError("insufficient_worker_cash_in_hand", "Declared deposit exceeds available cash-in-hand (${available.toPlainString()}).")))
                    }
                    return
                }
            }
        }
        if (draft.notes.trim().length > WasooliLimits.MAX_NOTES_LENGTH) {
            _uiState.update { it.copy(submitDepositDraft = draft.copy(lastError = ApiError("notes_too_long", "Notes must be at most ${WasooliLimits.MAX_NOTES_LENGTH} characters."))) }
            return
        }

        val key = draft.idempotencyKey ?: UUID.randomUUID()
        val lockedDraft = draft.copy(idempotencyKey = key)
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update { it.copy(isSubmitting = true, submitDepositDraft = lockedDraft, actionError = null) }

        viewModelScope.launch {
            val res = wasooliRepository.submitDeposit(
                declaredDepositAmount = amount,
                branchId = branchId,
                workerUserId = targetWorkerId,
                notes = lockedDraft.notes,
                idempotencyKey = key,
                expectedGeneration = gen,
            )
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            submitDepositDraft = null,
                            pendingSubmitDepositDraft = null,
                        )
                    }
                    _events.tryEmit(WasooliEvent.DEPOSIT_SUBMITTED)
                    loadDeposits(1, false)
                    loadCashLedger()
                    loadWorkerReport()
                }
                is AppResult.Failure -> {
                    val ambiguous = res.error.isAmbiguousOutcome()
                    val updated = lockedDraft.copy(isLockedForRetry = ambiguous, lastError = res.error)
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            submitDepositDraft = updated,
                            pendingSubmitDepositDraft = if (ambiguous) updated else null,
                        )
                    }
                }
            }
        }
    }

    // --- Verify Deposit (Manager/Owner) ---

    fun openVerifyDepositDialog(deposit: WasooliDepositDto) {
        val state = _uiState.value
        val id = deposit.id ?: return
        if (!state.canManageDepositBranch(deposit.branchId)) return
        val existing = state.pendingVerifyDrafts[id]
        if (existing != null) {
            _uiState.update { it.copy(verifyDepositDraft = existing) }
            return
        }
        val declared = deposit.declaredDepositAmount ?: BigDecimal.ZERO
        _uiState.update {
            it.copy(
                verifyDepositDraft = VerifyDepositDraft(
                    depositId = id,
                    workerDisplayName = deposit.workerDisplayName.orEmpty(),
                    branchId = deposit.branchId,
                    declaredAmount = declared,
                    rowVersion = deposit.rowVersion,
                    verifiedAmountText = declared.stripTrailingZeros().toPlainString(),
                ),
            )
        }
    }

    fun updateVerifyDepositDraft(transform: (VerifyDepositDraft) -> VerifyDepositDraft) {
        _uiState.update { cur ->
            val draft = cur.verifyDepositDraft ?: return@update cur
            if (draft.isLockedForRetry) return@update cur
            cur.copy(verifyDepositDraft = transform(draft).copy(lastError = null))
        }
    }

    fun dismissVerifyDepositDialog() {
        _uiState.update { it.copy(verifyDepositDraft = null) }
    }

    fun discardVerifyDepositRetry() {
        _uiState.update { cur ->
            val id = cur.verifyDepositDraft?.depositId
            cur.copy(
                verifyDepositDraft = null,
                pendingVerifyDrafts = if (id != null) cur.pendingVerifyDrafts - id else cur.pendingVerifyDrafts,
            )
        }
    }

    fun submitVerifyDeposit() {
        val state = _uiState.value
        if (state.isSubmitting) return
        val draft = state.verifyDepositDraft ?: return
        if (!state.canManageDepositBranch(draft.branchId)) return

        val verifiedAmount = parsePositiveMoney(draft.verifiedAmountText) ?: run {
            _uiState.update { it.copy(verifyDepositDraft = draft.copy(lastError = ApiError("invalid_amount", "Enter a valid positive verified amount (up to 2 decimals)."))) }
            return
        }
        if (draft.notes.trim().length > WasooliLimits.MAX_NOTES_LENGTH) {
            _uiState.update { it.copy(verifyDepositDraft = draft.copy(lastError = ApiError("notes_too_long", "Notes must be at most ${WasooliLimits.MAX_NOTES_LENGTH} characters."))) }
            return
        }

        val key = draft.idempotencyKey ?: UUID.randomUUID()
        val lockedDraft = draft.copy(idempotencyKey = key)
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update { it.copy(isSubmitting = true, verifyDepositDraft = lockedDraft, actionError = null) }

        viewModelScope.launch {
            val res = wasooliRepository.verifyDeposit(
                id = lockedDraft.depositId,
                verifiedAmount = verifiedAmount,
                branchId = lockedDraft.branchId,
                notes = lockedDraft.notes,
                expectedRowVersion = lockedDraft.rowVersion,
                idempotencyKey = key,
                expectedGeneration = gen,
            )
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            verifyDepositDraft = null,
                            pendingVerifyDrafts = it.pendingVerifyDrafts - lockedDraft.depositId,
                        )
                    }
                    _events.tryEmit(WasooliEvent.DEPOSIT_VERIFIED)
                    loadDeposits(1, false)
                    loadCashLedger()
                    loadWorkerReport()
                }
                is AppResult.Failure -> {
                    val ambiguous = res.error.isAmbiguousOutcome()
                    val updated = lockedDraft.copy(isLockedForRetry = ambiguous, lastError = res.error)
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            verifyDepositDraft = updated,
                            pendingVerifyDrafts = if (ambiguous) {
                                it.pendingVerifyDrafts + (lockedDraft.depositId to updated)
                            } else {
                                it.pendingVerifyDrafts - lockedDraft.depositId
                            },
                        )
                    }
                    if (res.error.code == "wasooli_deposit_stale_state") {
                        loadDeposits(1, false)
                    }
                }
            }
        }
    }

    // --- Reject Deposit (Manager/Owner) ---

    fun openRejectDepositDialog(deposit: WasooliDepositDto) {
        val state = _uiState.value
        val id = deposit.id ?: return
        if (!state.canManageDepositBranch(deposit.branchId)) return
        val existing = state.pendingRejectDrafts[id]
        if (existing != null) {
            _uiState.update { it.copy(rejectDepositDraft = existing) }
            return
        }
        _uiState.update {
            it.copy(
                rejectDepositDraft = RejectDepositDraft(
                    depositId = id,
                    workerDisplayName = deposit.workerDisplayName.orEmpty(),
                    branchId = deposit.branchId,
                    declaredAmount = deposit.declaredDepositAmount ?: BigDecimal.ZERO,
                    rowVersion = deposit.rowVersion,
                ),
            )
        }
    }

    fun updateRejectDepositReason(reason: String) {
        _uiState.update { cur ->
            val draft = cur.rejectDepositDraft ?: return@update cur
            if (draft.isLockedForRetry) return@update cur
            cur.copy(rejectDepositDraft = draft.copy(reason = reason, lastError = null))
        }
    }

    fun dismissRejectDepositDialog() {
        _uiState.update { it.copy(rejectDepositDraft = null) }
    }

    fun discardRejectDepositRetry() {
        _uiState.update { cur ->
            val id = cur.rejectDepositDraft?.depositId
            cur.copy(
                rejectDepositDraft = null,
                pendingRejectDrafts = if (id != null) cur.pendingRejectDrafts - id else cur.pendingRejectDrafts,
            )
        }
    }

    fun submitRejectDeposit() {
        val state = _uiState.value
        if (state.isSubmitting) return
        val draft = state.rejectDepositDraft ?: return
        if (!state.canManageDepositBranch(draft.branchId)) return

        val reason = draft.reason.trim()
        if (reason.isEmpty()) {
            _uiState.update { it.copy(rejectDepositDraft = draft.copy(lastError = ApiError("reason_required", "Enter a rejection reason."))) }
            return
        }
        if (reason.length > WasooliLimits.MAX_NOTES_LENGTH) {
            _uiState.update { it.copy(rejectDepositDraft = draft.copy(lastError = ApiError("notes_too_long", "Reason must be at most ${WasooliLimits.MAX_NOTES_LENGTH} characters."))) }
            return
        }

        val key = draft.idempotencyKey ?: UUID.randomUUID()
        val lockedDraft = draft.copy(idempotencyKey = key)
        val gen = authRepository.sessionSnapshotWithGeneration().first
        _uiState.update { it.copy(isSubmitting = true, rejectDepositDraft = lockedDraft, actionError = null) }

        viewModelScope.launch {
            val res = wasooliRepository.rejectDeposit(
                id = lockedDraft.depositId,
                reason = reason,
                branchId = lockedDraft.branchId,
                expectedRowVersion = lockedDraft.rowVersion,
                idempotencyKey = key,
                expectedGeneration = gen,
            )
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            rejectDepositDraft = null,
                            pendingRejectDrafts = it.pendingRejectDrafts - lockedDraft.depositId,
                        )
                    }
                    _events.tryEmit(WasooliEvent.DEPOSIT_REJECTED)
                    loadDeposits(1, false)
                    loadCashLedger()
                    loadWorkerReport()
                }
                is AppResult.Failure -> {
                    val ambiguous = res.error.isAmbiguousOutcome()
                    val updated = lockedDraft.copy(isLockedForRetry = ambiguous, lastError = res.error)
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            rejectDepositDraft = updated,
                            pendingRejectDrafts = if (ambiguous) {
                                it.pendingRejectDrafts + (lockedDraft.depositId to updated)
                            } else {
                                it.pendingRejectDrafts - lockedDraft.depositId
                            },
                        )
                    }
                    if (res.error.code == "wasooli_deposit_stale_state") {
                        loadDeposits(1, false)
                    }
                }
            }
        }
    }

    fun dismissAssignmentsError() = _uiState.update { it.copy(assignmentsError = null) }
    fun dismissAssignmentDetailError() = _uiState.update { it.copy(assignmentDetailError = null) }
    fun dismissCollectionsError() = _uiState.update { it.copy(collectionsError = null) }
    fun dismissDepositsError() = _uiState.update { it.copy(depositsError = null) }
    fun dismissLedgerError() = _uiState.update { it.copy(ledgerError = null) }
    fun dismissWorkersError() = _uiState.update { it.copy(workersError = null) }
    fun dismissReportError() = _uiState.update { it.copy(reportError = null) }
    fun dismissActionError() = _uiState.update { it.copy(actionError = null) }

    companion object {
        const val PAGE_SIZE = 50
    }
}
