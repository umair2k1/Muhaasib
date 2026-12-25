package com.muhaasib.app.ui.employeeadvances

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.CancelEmployeeAdvanceBody
import com.muhaasib.app.api.generated.models.CreateEmployeeAdvanceBody
import com.muhaasib.app.api.generated.models.DisburseEmployeeAdvanceBody
import com.muhaasib.app.api.generated.models.EmployeeAdvanceDetailDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceLedgerEntryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.RecordEmployeeAdvanceRepaymentBody
import com.muhaasib.app.api.generated.models.ReverseEmployeeAdvanceEntryBody
import com.muhaasib.app.api.generated.models.WasooliWorkerOptionDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.security.KeyValueVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CashRepository
import com.muhaasib.app.data.repository.EmployeeAdvanceLedgerEntryTypes
import com.muhaasib.app.data.repository.EmployeeAdvanceLimits
import com.muhaasib.app.data.repository.EmployeeAdvanceStatuses
import com.muhaasib.app.data.repository.EmployeeAdvanceTypes
import com.muhaasib.app.data.repository.EmployeeAdvancesRepository
import com.muhaasib.app.data.repository.ExpenseDto
import com.muhaasib.app.data.repository.ExpensePaymentModes
import com.muhaasib.app.data.repository.ExpensesRepository
import com.muhaasib.app.data.repository.WasooliRepository
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import java.math.BigDecimal
import java.security.MessageDigest
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.util.UUID
import javax.inject.Inject

enum class EmployeeAdvancesTab {
    ADVANCES,
    BY_EMPLOYEE,
}

enum class EmployeeAdvancesEvent {
    ADVANCE_CREATED,
    ADVANCE_DISBURSED,
    REPAYMENT_RECORDED,
    SALARY_DEDUCTION_RECORDED,
    ENTRY_REVERSED,
    ADVANCE_CANCELLED,
}

data class EmployeeAdvanceSummaryRow(
    val employeeUserId: String,
    val employeeName: String,
    val approvedCount: Int,
    val activeCount: Int,
    val settledCount: Int,
    val totalDisbursed: BigDecimal,
    val totalCashRepaid: BigDecimal,
    val totalSalaryDeducted: BigDecimal,
    val totalOutstanding: BigDecimal,
)

data class EmployeeAdvancesTotals(
    val totalAwaitingDisbursement: BigDecimal = BigDecimal.ZERO,
    val totalDisbursed: BigDecimal = BigDecimal.ZERO,
    val totalRepaid: BigDecimal = BigDecimal.ZERO,
    val totalSalaryDeducted: BigDecimal = BigDecimal.ZERO,
    val totalOutstanding: BigDecimal = BigDecimal.ZERO,
)

data class CreateAdvanceDraft(
    val employeeUserId: String = "",
    val advanceType: String = EmployeeAdvanceTypes.SALARY_ADVANCE,
    val principalAmountText: String = "",
    val advanceDateText: String = "",
    val branchId: String? = null,
    val notes: String = "",
    val idempotencyKey: String? = null,
    val headerBranchId: String? = null,
    val isLockedForRetry: Boolean = false,
    val restoredFromDisk: Boolean = false,
    val lastError: ApiError? = null,
)

data class DisburseAdvanceDraft(
    val advanceId: String,
    val employeeName: String,
    val advanceType: String,
    val principalAmount: BigDecimal,
    val advanceDate: String?,
    val expectedRowVersion: Int?,
    val paymentMode: String = ExpensePaymentModes.CASH,
    val disbursementDateText: String = "",
    val branchId: String? = null,
    val paymentAccountId: String? = null,
    val reference: String = "",
    val notes: String = "",
    val idempotencyKey: String? = null,
    val headerBranchId: String? = null,
    val isLockedForRetry: Boolean = false,
    val restoredFromDisk: Boolean = false,
    val lastError: ApiError? = null,
)

data class RecordRepaymentDraft(
    val advanceId: String,
    val employeeName: String,
    val outstandingBalance: BigDecimal,
    val disbursementDate: String?,
    val expectedRowVersion: Int?,
    val entryType: String = EmployeeAdvanceLedgerEntryTypes.REPAYMENT,
    val amountText: String = "",
    val entryDateText: String = "",
    val paymentMode: String = ExpensePaymentModes.CASH,
    val branchId: String? = null,
    val paymentAccountId: String? = null,
    val linkedExpenseId: String? = null,
    val reference: String = "",
    val notes: String = "",
    val idempotencyKey: String? = null,
    val headerBranchId: String? = null,
    val isLockedForRetry: Boolean = false,
    val restoredFromDisk: Boolean = false,
    val lastError: ApiError? = null,
)

data class ReverseEntryDraft(
    val advanceId: String,
    val entryId: String,
    val entryType: String,
    val entryAmount: BigDecimal,
    val entryDate: String?,
    val expectedRowVersion: Int?,
    val reason: String = "",
    val reversalDateText: String = "",
    val idempotencyKey: String? = null,
    val headerBranchId: String? = null,
    val isLockedForRetry: Boolean = false,
    val restoredFromDisk: Boolean = false,
    val lastError: ApiError? = null,
)

data class CancelAdvanceDraft(
    val advanceId: String,
    val employeeName: String,
    val principalAmount: BigDecimal,
    val expectedRowVersion: Int?,
    val reason: String = "",
    val idempotencyKey: String? = null,
    val headerBranchId: String? = null,
    val isLockedForRetry: Boolean = false,
    val restoredFromDisk: Boolean = false,
    val lastError: ApiError? = null,
)

@Serializable
private data class PersistedApiError(
    val code: String,
    val message: String,
    val httpStatus: Int? = null,
    val correlationId: String? = null,
    val isNetworkError: Boolean = false,
) {
    fun toApiError(): ApiError = ApiError(
        code = code,
        message = message,
        httpStatus = httpStatus,
        correlationId = correlationId,
        isNetworkError = isNetworkError,
    )

    companion object {
        fun from(error: ApiError?): PersistedApiError? = error?.let {
            PersistedApiError(
                code = it.code,
                message = it.message,
                httpStatus = it.httpStatus,
                correlationId = it.correlationId,
                isNetworkError = it.isNetworkError,
            )
        }
    }
}

@Serializable
private data class PersistedCreateAdvanceDraft(
    val employeeUserId: String,
    val advanceType: String,
    val principalAmountText: String,
    val advanceDateText: String,
    val branchId: String? = null,
    val notes: String = "",
    val idempotencyKey: String,
    val headerBranchId: String? = null,
    val lastError: PersistedApiError? = null,
)

@Serializable
private data class PersistedDisburseAdvanceDraft(
    val advanceId: String,
    val employeeName: String,
    val advanceType: String,
    val principalAmount: String,
    val advanceDate: String? = null,
    val expectedRowVersion: Int? = null,
    val paymentMode: String,
    val disbursementDateText: String,
    val branchId: String? = null,
    val paymentAccountId: String? = null,
    val reference: String = "",
    val notes: String = "",
    val idempotencyKey: String,
    val headerBranchId: String? = null,
    val lastError: PersistedApiError? = null,
)

@Serializable
private data class PersistedRecordRepaymentDraft(
    val advanceId: String,
    val employeeName: String,
    val outstandingBalance: String,
    val disbursementDate: String? = null,
    val expectedRowVersion: Int? = null,
    val entryType: String,
    val amountText: String,
    val entryDateText: String,
    val paymentMode: String,
    val branchId: String? = null,
    val paymentAccountId: String? = null,
    val linkedExpenseId: String? = null,
    val reference: String = "",
    val notes: String = "",
    val idempotencyKey: String,
    val headerBranchId: String? = null,
    val lastError: PersistedApiError? = null,
)

@Serializable
private data class PersistedReverseEntryDraft(
    val advanceId: String,
    val entryId: String,
    val entryType: String,
    val entryAmount: String,
    val entryDate: String? = null,
    val expectedRowVersion: Int? = null,
    val reason: String,
    val reversalDateText: String,
    val idempotencyKey: String,
    val headerBranchId: String? = null,
    val lastError: PersistedApiError? = null,
)

@Serializable
private data class PersistedCancelAdvanceDraft(
    val advanceId: String,
    val employeeName: String,
    val principalAmount: String,
    val expectedRowVersion: Int? = null,
    val reason: String,
    val idempotencyKey: String,
    val headerBranchId: String? = null,
    val lastError: PersistedApiError? = null,
)

@Serializable
private data class PersistedAdvanceDrafts(
    val create: PersistedCreateAdvanceDraft? = null,
    val disburse: PersistedDisburseAdvanceDraft? = null,
    val repayment: PersistedRecordRepaymentDraft? = null,
    val reverse: PersistedReverseEntryDraft? = null,
    val cancel: PersistedCancelAdvanceDraft? = null,
)

data class EmployeeAdvancesUiState(
    val isOwner: Boolean = false,
    val activeBranchId: String? = null,
    val branches: List<BranchEntity> = emptyList(),
    val selectedTab: EmployeeAdvancesTab = EmployeeAdvancesTab.ADVANCES,
    // Filters
    val branchScoped: Boolean = false,
    val employeeFilterId: String? = null,
    val typeFilter: String? = null,
    val statusFilter: String? = null,
    // Advances list
    val advances: List<EmployeeAdvanceDto> = emptyList(),
    val totalCount: Int = 0,
    val currentPage: Int = 1,
    val pageSize: Int = DEFAULT_PAGE_SIZE,
    val isLoadingList: Boolean = false,
    val isLoadingMore: Boolean = false,
    val listError: ApiError? = null,
    // Supporting pickers
    val workers: List<WasooliWorkerOptionDto> = emptyList(),
    val isLoadingWorkers: Boolean = false,
    val workersError: ApiError? = null,
    val paymentAccounts: List<FinancialAccountDto> = emptyList(),
    val isLoadingAccounts: Boolean = false,
    val accountsError: ApiError? = null,
    val recentExpenses: List<ExpenseDto> = emptyList(),
    val isLoadingExpenses: Boolean = false,
    val expensesError: ApiError? = null,
    // Detail modal
    val selectedAdvanceId: String? = null,
    val selectedDetail: EmployeeAdvanceDetailDto? = null,
    val isLoadingDetail: Boolean = false,
    val detailError: ApiError? = null,
    // Action dialogs
    val createDraft: CreateAdvanceDraft? = null,
    val disburseDraft: DisburseAdvanceDraft? = null,
    val repaymentDraft: RecordRepaymentDraft? = null,
    val reverseDraft: ReverseEntryDraft? = null,
    val cancelDraft: CancelAdvanceDraft? = null,
    val isSubmittingAction: Boolean = false,
    val actionError: ApiError? = null,
) {
    val hasMoreAdvances: Boolean
        get() = advances.size < totalCount

    val hasActiveFilters: Boolean
        get() = branchScoped || employeeFilterId != null || typeFilter != null || statusFilter != null

    val totals: EmployeeAdvancesTotals
        get() {
            var awaiting = BigDecimal.ZERO
            var disbursed = BigDecimal.ZERO
            var repaid = BigDecimal.ZERO
            var deducted = BigDecimal.ZERO
            var outstanding = BigDecimal.ZERO
            for (adv in advances) {
                if (adv.status == EmployeeAdvanceStatuses.APPROVED) {
                    awaiting += adv.principalAmount ?: BigDecimal.ZERO
                }
                disbursed += adv.totalDisbursed ?: BigDecimal.ZERO
                repaid += adv.totalRepaid ?: BigDecimal.ZERO
                deducted += adv.totalSalaryDeducted ?: BigDecimal.ZERO
                outstanding += adv.outstandingBalance ?: BigDecimal.ZERO
            }
            return EmployeeAdvancesTotals(
                totalAwaitingDisbursement = awaiting,
                totalDisbursed = disbursed,
                totalRepaid = repaid,
                totalSalaryDeducted = deducted,
                totalOutstanding = outstanding,
            )
        }

    val employeeSummaries: List<EmployeeAdvanceSummaryRow>
        get() = advances
            .groupBy { it.employeeUserId.orEmpty() }
            .filterKeys { it.isNotBlank() }
            .map { (empId, items) ->
                var approved = 0
                var active = 0
                var settled = 0
                var disbursed = BigDecimal.ZERO
                var repaid = BigDecimal.ZERO
                var deducted = BigDecimal.ZERO
                var outstanding = BigDecimal.ZERO
                for (adv in items) {
                    when (adv.status) {
                        EmployeeAdvanceStatuses.APPROVED -> approved++
                        EmployeeAdvanceStatuses.DISBURSED -> active++
                        EmployeeAdvanceStatuses.SETTLED -> settled++
                    }
                    disbursed += adv.totalDisbursed ?: BigDecimal.ZERO
                    repaid += adv.totalRepaid ?: BigDecimal.ZERO
                    deducted += adv.totalSalaryDeducted ?: BigDecimal.ZERO
                    outstanding += adv.outstandingBalance ?: BigDecimal.ZERO
                }
                EmployeeAdvanceSummaryRow(
                    employeeUserId = empId,
                    employeeName = items.firstNotNullOfOrNull { it.employeeName?.takeIf { n -> n.isNotBlank() } } ?: empId,
                    approvedCount = approved,
                    activeCount = active,
                    settledCount = settled,
                    totalDisbursed = disbursed,
                    totalCashRepaid = repaid,
                    totalSalaryDeducted = deducted,
                    totalOutstanding = outstanding,
                )
            }
            .sortedWith(
                compareByDescending<EmployeeAdvanceSummaryRow> { it.totalOutstanding }
                    .thenBy { it.employeeName.lowercase() },
            )

    companion object {
        const val DEFAULT_PAGE_SIZE = 50
    }
}

private fun ApiError.isAmbiguousOutcome(): Boolean {
    val status = httpStatus
    return isNetworkError || status == null || status in 200..299 ||
        status == 408 || status == 429 || status >= 500
}

private fun ApiError.isDefinitiveValidationRejection(): Boolean =
    httpStatus in setOf(400, 422) &&
        code != "idempotency_in_progress" &&
        code != "idempotency_key_reuse"

/**
 * Determines whether a failed mutation attempt must remain locked with its original
 * idempotency key and request payload. Once a draft is uncertain ([wasLocked]), only
 * explicit validation rejections (400/422) release the lock automatically; non-definitive
 * errors (401/403/404/409/stale_state/in_progress/key_reuse/network/5xx/2xx-empty)
 * keep the retry lock so a committed write is never accidentally re-issued with a new key.
 */
private fun ApiError.keepsRetryLock(wasLocked: Boolean): Boolean {
    if (isAmbiguousOutcome() || code == "idempotency_in_progress" || code == "idempotency_key_reuse") {
        return true
    }
    if (wasLocked) {
        return !isDefinitiveValidationRejection()
    }
    return false
}

private val PLAIN_ADVANCE_MONEY_REGEX = Regex("""^\d{1,16}(?:\.\d{1,2})?$""")

private fun parsePositiveMoney(raw: String): BigDecimal? {
    val trimmed = raw.trim()
    if (trimmed.isEmpty() || !PLAIN_ADVANCE_MONEY_REGEX.matches(trimmed)) return null
    val value = trimmed.toBigDecimalOrNull() ?: return null
    if (value <= BigDecimal.ZERO) return null
    if (value > EmployeeAdvanceLimits.MAX_AMOUNT) return null
    return value
}

private fun parseOptionalIsoDate(raw: String): Result<String?> {
    val trimmed = raw.trim()
    if (trimmed.isEmpty()) return Result.success(null)
    return runCatching { LocalDate.parse(trimmed).toString() }
}

private fun isStaleStateError(error: ApiError): Boolean =
    error.code.equals("employee_advance_stale_state", ignoreCase = true)

private fun persistenceFailureError(): ApiError = ApiError(
    code = "persistence_failed",
    message = "Could not securely save recovery state before sending. Please retry.",
)

private fun pendingDraftStorageKey(session: StoredSession): String {
    val raw = "${session.serverBaseUrl.trim().trimEnd('/')}|${session.tenantId}|${session.userId}"
    val digest = MessageDigest.getInstance("SHA-256").digest(raw.toByteArray(Charsets.UTF_8))
    val hex = digest.joinToString("") { "%02x".format(it) }.take(32)
    return "ea_pending_drafts_$hex"
}

@HiltViewModel
class EmployeeAdvancesViewModel internal constructor(
    private val authRepository: AuthRepository,
    private val advancesRepository: EmployeeAdvancesRepository,
    private val wasooliRepository: WasooliRepository,
    private val cashRepository: CashRepository,
    private val expensesRepository: ExpensesRepository,
    private val clockProvider: ClockProvider,
    private val keyValueVault: KeyValueVault,
    private val zoneId: ZoneId,
) : ViewModel() {

    @Inject
    constructor(
        authRepository: AuthRepository,
        advancesRepository: EmployeeAdvancesRepository,
        wasooliRepository: WasooliRepository,
        cashRepository: CashRepository,
        expensesRepository: ExpensesRepository,
        clockProvider: ClockProvider,
        keyValueVault: KeyValueVault,
    ) : this(
        authRepository = authRepository,
        advancesRepository = advancesRepository,
        wasooliRepository = wasooliRepository,
        cashRepository = cashRepository,
        expensesRepository = expensesRepository,
        clockProvider = clockProvider,
        keyValueVault = keyValueVault,
        zoneId = ZoneId.systemDefault(),
    )

    private val _uiState = MutableStateFlow(EmployeeAdvancesUiState())
    val uiState: StateFlow<EmployeeAdvancesUiState> = _uiState

    private val _events = MutableSharedFlow<EmployeeAdvancesEvent>(extraBufferCapacity = 8)
    val events: SharedFlow<EmployeeAdvancesEvent> = _events.asSharedFlow()

    private var observedGeneration: Long = -1L
    private var activeStorageKey: String? = null
    private var listSeq = 0L
    private var detailSeq = 0L
    private var workersSeq = 0L
    private var accountsSeq = 0L
    private var expensesSeq = 0L

    init {
        viewModelScope.launch {
            combine(
                authRepository.session,
                authRepository.sessionGeneration,
                authRepository.observeBranches(),
            ) { session, gen, branches ->
                Triple(session, gen, branches)
            }.collect { (session, gen, branches) ->
                if (gen != observedGeneration) {
                    observedGeneration = gen
                    listSeq++
                    detailSeq++
                    workersSeq++
                    accountsSeq++
                    expensesSeq++
                    activeStorageKey = if (session != null && session.isOwner) pendingDraftStorageKey(session) else null
                    val baseState = EmployeeAdvancesUiState(
                        isOwner = session?.isOwner == true,
                        activeBranchId = session?.activeBranchId,
                        branches = branches,
                    )
                    _uiState.value = if (session != null && session.isOwner) {
                        restorePersistedDrafts(baseState)
                    } else {
                        baseState
                    }
                    if (session != null && session.isOwner) {
                        refreshAll()
                    }
                    return@collect
                }

                val prevBranch = _uiState.value.activeBranchId
                val prevOwner = _uiState.value.isOwner
                val nowOwner = session?.isOwner == true
                val nowBranch = session?.activeBranchId
                activeStorageKey = if (session != null && nowOwner) pendingDraftStorageKey(session) else null
                _uiState.update {
                    it.copy(
                        isOwner = nowOwner,
                        activeBranchId = nowBranch,
                        branches = branches,
                    )
                }

                if (!prevOwner && nowOwner) {
                    _uiState.update { restorePersistedDrafts(it) }
                    refreshAll()
                } else if (nowOwner && prevBranch != nowBranch && _uiState.value.branchScoped) {
                    reloadForNewQuery()
                }
            }
        }
    }

    private fun readPersistedDrafts(): PersistedAdvanceDrafts {
        val key = activeStorageKey ?: return PersistedAdvanceDrafts()
        val raw = keyValueVault.getString(key)?.takeIf { it.isNotBlank() } ?: return PersistedAdvanceDrafts()
        return runCatching {
            MuhaasibJson.instance.decodeFromString(PersistedAdvanceDrafts.serializer(), raw)
        }.getOrElse { PersistedAdvanceDrafts() }
    }

    private fun writePersistedDrafts(update: (PersistedAdvanceDrafts) -> PersistedAdvanceDrafts): Boolean {
        val key = activeStorageKey ?: return false
        val next = update(readPersistedDrafts())
        val isEmpty = next.create == null &&
            next.disburse == null &&
            next.repayment == null &&
            next.reverse == null &&
            next.cancel == null
        return if (isEmpty) {
            keyValueVault.remove(key)
        } else {
            val encoded = MuhaasibJson.instance.encodeToString(PersistedAdvanceDrafts.serializer(), next)
            keyValueVault.putStringSync(key, encoded)
        }
    }

    private fun restorePersistedDrafts(base: EmployeeAdvancesUiState): EmployeeAdvancesUiState {
        val persisted = readPersistedDrafts()
        val create = persisted.create?.let {
            CreateAdvanceDraft(
                employeeUserId = it.employeeUserId,
                advanceType = it.advanceType,
                principalAmountText = it.principalAmountText,
                advanceDateText = it.advanceDateText,
                branchId = it.branchId,
                notes = it.notes,
                idempotencyKey = it.idempotencyKey,
                headerBranchId = it.headerBranchId,
                isLockedForRetry = true,
                restoredFromDisk = true,
                lastError = it.lastError?.toApiError(),
            )
        }
        val disburse = persisted.disburse?.let {
            DisburseAdvanceDraft(
                advanceId = it.advanceId,
                employeeName = it.employeeName,
                advanceType = it.advanceType,
                principalAmount = it.principalAmount.toBigDecimalOrNull() ?: BigDecimal.ZERO,
                advanceDate = it.advanceDate,
                expectedRowVersion = it.expectedRowVersion,
                paymentMode = it.paymentMode,
                disbursementDateText = it.disbursementDateText,
                branchId = it.branchId,
                paymentAccountId = it.paymentAccountId,
                reference = it.reference,
                notes = it.notes,
                idempotencyKey = it.idempotencyKey,
                headerBranchId = it.headerBranchId,
                isLockedForRetry = true,
                restoredFromDisk = true,
                lastError = it.lastError?.toApiError(),
            )
        }
        val repayment = persisted.repayment?.let {
            RecordRepaymentDraft(
                advanceId = it.advanceId,
                employeeName = it.employeeName,
                outstandingBalance = it.outstandingBalance.toBigDecimalOrNull() ?: BigDecimal.ZERO,
                disbursementDate = it.disbursementDate,
                expectedRowVersion = it.expectedRowVersion,
                entryType = it.entryType,
                amountText = it.amountText,
                entryDateText = it.entryDateText,
                paymentMode = it.paymentMode,
                branchId = it.branchId,
                paymentAccountId = it.paymentAccountId,
                linkedExpenseId = it.linkedExpenseId,
                reference = it.reference,
                notes = it.notes,
                idempotencyKey = it.idempotencyKey,
                headerBranchId = it.headerBranchId,
                isLockedForRetry = true,
                restoredFromDisk = true,
                lastError = it.lastError?.toApiError(),
            )
        }
        val reverse = persisted.reverse?.let {
            ReverseEntryDraft(
                advanceId = it.advanceId,
                entryId = it.entryId,
                entryType = it.entryType,
                entryAmount = it.entryAmount.toBigDecimalOrNull() ?: BigDecimal.ZERO,
                entryDate = it.entryDate,
                expectedRowVersion = it.expectedRowVersion,
                reason = it.reason,
                reversalDateText = it.reversalDateText,
                idempotencyKey = it.idempotencyKey,
                headerBranchId = it.headerBranchId,
                isLockedForRetry = true,
                restoredFromDisk = true,
                lastError = it.lastError?.toApiError(),
            )
        }
        val cancel = persisted.cancel?.let {
            CancelAdvanceDraft(
                advanceId = it.advanceId,
                employeeName = it.employeeName,
                principalAmount = it.principalAmount.toBigDecimalOrNull() ?: BigDecimal.ZERO,
                expectedRowVersion = it.expectedRowVersion,
                reason = it.reason,
                idempotencyKey = it.idempotencyKey,
                headerBranchId = it.headerBranchId,
                isLockedForRetry = true,
                restoredFromDisk = true,
                lastError = it.lastError?.toApiError(),
            )
        }
        val restoredAdvanceId = disburse?.advanceId
            ?: repayment?.advanceId
            ?: reverse?.advanceId
            ?: cancel?.advanceId
        return base.copy(
            createDraft = base.createDraft ?: create,
            disburseDraft = base.disburseDraft ?: disburse,
            repaymentDraft = base.repaymentDraft ?: repayment,
            reverseDraft = base.reverseDraft ?: reverse,
            cancelDraft = base.cancelDraft ?: cancel,
            selectedAdvanceId = base.selectedAdvanceId ?: restoredAdvanceId,
        )
    }

    private fun todayIso(): String =
        Instant.ofEpochMilli(clockProvider.nowEpochMs()).atZone(zoneId).toLocalDate().toString()

    private fun effectiveBranchFilter(): String? =
        if (_uiState.value.branchScoped) _uiState.value.activeBranchId else null

    fun selectTab(tab: EmployeeAdvancesTab) {
        _uiState.update { it.copy(selectedTab = tab) }
    }

    fun refreshAll() {
        if (!_uiState.value.isOwner) return
        loadAdvances(page = 1, append = false)
        loadWorkers()
        loadPaymentAccounts()
        val openId = _uiState.value.selectedAdvanceId
        if (!openId.isNullOrBlank()) {
            loadAdvanceDetail(openId)
        }
    }

    private fun reloadForNewQuery() {
        _uiState.update {
            it.copy(
                advances = emptyList(),
                totalCount = 0,
                currentPage = 1,
                listError = null,
            )
        }
        loadAdvances(page = 1, append = false)
    }

    fun setBranchScoped(scoped: Boolean) {
        if (_uiState.value.branchScoped == scoped) return
        _uiState.update { it.copy(branchScoped = scoped) }
        reloadForNewQuery()
    }

    fun setEmployeeFilter(employeeUserId: String?) {
        val normalized = employeeUserId?.trim()?.takeIf { it.isNotEmpty() }
        if (_uiState.value.employeeFilterId == normalized) return
        _uiState.update { it.copy(employeeFilterId = normalized) }
        reloadForNewQuery()
    }

    fun filterByEmployeeAndShowAdvances(employeeUserId: String) {
        val changed = _uiState.value.employeeFilterId != employeeUserId
        _uiState.update {
            it.copy(
                selectedTab = EmployeeAdvancesTab.ADVANCES,
                employeeFilterId = employeeUserId,
            )
        }
        if (changed) {
            reloadForNewQuery()
        }
    }

    fun setTypeFilter(advanceType: String?) {
        val normalized = advanceType?.trim()?.takeIf { it.isNotEmpty() }
        if (_uiState.value.typeFilter == normalized) return
        _uiState.update { it.copy(typeFilter = normalized) }
        reloadForNewQuery()
    }

    fun setStatusFilter(status: String?) {
        val normalized = status?.trim()?.takeIf { it.isNotEmpty() }
        if (_uiState.value.statusFilter == normalized) return
        _uiState.update { it.copy(statusFilter = normalized) }
        reloadForNewQuery()
    }

    fun clearFilters() {
        if (!_uiState.value.hasActiveFilters) return
        _uiState.update {
            it.copy(
                branchScoped = false,
                employeeFilterId = null,
                typeFilter = null,
                statusFilter = null,
            )
        }
        reloadForNewQuery()
    }

    fun loadAdvances(page: Int = 1, append: Boolean = false) {
        if (!_uiState.value.isOwner) return
        val expectedGen = authRepository.sessionSnapshotWithGeneration().first
        val reqSeq = ++listSeq
        val snapshot = _uiState.value
        val branchFilter = effectiveBranchFilter()
        val targetPage = page.coerceAtLeast(1)

        _uiState.update {
            if (append) {
                it.copy(isLoadingMore = true, listError = null)
            } else {
                it.copy(isLoadingList = true, isLoadingMore = false, listError = null)
            }
        }

        viewModelScope.launch {
            val result = advancesRepository.listAdvances(
                employeeUserId = snapshot.employeeFilterId,
                branchId = branchFilter,
                advanceType = snapshot.typeFilter,
                status = snapshot.statusFilter,
                page = targetPage,
                pageSize = snapshot.pageSize,
                headerBranchId = branchFilter,
                expectedGeneration = expectedGen,
            )
            if (reqSeq != listSeq || authRepository.sessionSnapshotWithGeneration().first != expectedGen) {
                return@launch
            }
            when (result) {
                is AppResult.Success -> {
                    val incoming = result.value.items.orEmpty()
                    _uiState.update { cur ->
                        val merged = if (append) {
                            val seen = cur.advances.mapNotNull { it.id }.toMutableSet()
                            cur.advances + incoming.filter { item ->
                                val id = item.id
                                id == null || seen.add(id)
                            }
                        } else {
                            incoming
                        }
                        cur.copy(
                            advances = merged,
                            totalCount = result.value.totalCount ?: merged.size,
                            currentPage = result.value.page ?: targetPage,
                            isLoadingList = false,
                            isLoadingMore = false,
                            listError = null,
                        )
                    }
                }
                is AppResult.Failure -> {
                    _uiState.update {
                        it.copy(
                            isLoadingList = false,
                            isLoadingMore = false,
                            listError = result.error,
                        )
                    }
                }
            }
        }
    }

    fun loadMore() {
        val cur = _uiState.value
        if (cur.isLoadingList || cur.isLoadingMore || !cur.hasMoreAdvances) return
        loadAdvances(page = cur.currentPage + 1, append = true)
    }

    fun loadWorkers() {
        if (!_uiState.value.isOwner) return
        val expectedGen = authRepository.sessionSnapshotWithGeneration().first
        val reqSeq = ++workersSeq
        _uiState.update { it.copy(isLoadingWorkers = true, workersError = null) }
        viewModelScope.launch {
            val result = wasooliRepository.listWorkers(
                includeInactive = true,
                expectedGeneration = expectedGen,
            )
            if (reqSeq != workersSeq || authRepository.sessionSnapshotWithGeneration().first != expectedGen) {
                return@launch
            }
            when (result) {
                is AppResult.Success -> _uiState.update {
                    it.copy(
                        workers = result.value,
                        isLoadingWorkers = false,
                        workersError = null,
                    )
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isLoadingWorkers = false,
                        workersError = result.error,
                    )
                }
            }
        }
    }

    fun loadPaymentAccounts() {
        if (!_uiState.value.isOwner) return
        val expectedGen = authRepository.sessionSnapshotWithGeneration().first
        val reqSeq = ++accountsSeq
        _uiState.update { it.copy(isLoadingAccounts = true, accountsError = null) }
        viewModelScope.launch {
            val result = cashRepository.getAccounts(
                includeInactive = false,
                headerBranchId = null,
                expectedGeneration = expectedGen,
            )
            if (reqSeq != accountsSeq || authRepository.sessionSnapshotWithGeneration().first != expectedGen) {
                return@launch
            }
            when (result) {
                is AppResult.Success -> _uiState.update {
                    it.copy(
                        paymentAccounts = result.value,
                        isLoadingAccounts = false,
                        accountsError = null,
                    )
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isLoadingAccounts = false,
                        accountsError = result.error,
                    )
                }
            }
        }
    }

    fun loadRecentExpensesForSalaryLink(branchId: String? = null) {
        if (!_uiState.value.isOwner) return
        val expectedGen = authRepository.sessionSnapshotWithGeneration().first
        val reqSeq = ++expensesSeq
        _uiState.update { it.copy(isLoadingExpenses = true, expensesError = null) }
        viewModelScope.launch {
            val result = expensesRepository.listExpenses(
                branchId = branchId,
                page = 1,
                pageSize = 50,
                expectedGeneration = expectedGen,
            )
            if (reqSeq != expensesSeq || authRepository.sessionSnapshotWithGeneration().first != expectedGen) {
                return@launch
            }
            when (result) {
                is AppResult.Success -> _uiState.update {
                    it.copy(
                        recentExpenses = result.value.items,
                        isLoadingExpenses = false,
                        expensesError = null,
                    )
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isLoadingExpenses = false,
                        expensesError = result.error,
                    )
                }
            }
        }
    }

    // ─── Detail Dialog ───────────────────────────────────────────────────────

    fun openAdvanceDetail(advanceId: String) {
        if (!_uiState.value.isOwner || advanceId.isBlank()) return
        _uiState.update {
            it.copy(
                selectedAdvanceId = advanceId,
                selectedDetail = if (it.selectedDetail?.advance?.id == advanceId) it.selectedDetail else null,
                detailError = null,
            )
        }
        loadAdvanceDetail(advanceId)
    }

    fun loadAdvanceDetail(advanceId: String) {
        if (!_uiState.value.isOwner || advanceId.isBlank()) return
        val expectedGen = authRepository.sessionSnapshotWithGeneration().first
        val reqSeq = ++detailSeq
        _uiState.update { it.copy(isLoadingDetail = true, detailError = null) }
        viewModelScope.launch {
            val result = advancesRepository.getAdvanceById(
                id = advanceId,
                expectedGeneration = expectedGen,
            )
            if (reqSeq != detailSeq || authRepository.sessionSnapshotWithGeneration().first != expectedGen) {
                return@launch
            }
            when (result) {
                is AppResult.Success -> _uiState.update { cur ->
                    if (cur.selectedAdvanceId != advanceId) cur
                    else cur.copy(
                        selectedDetail = result.value,
                        isLoadingDetail = false,
                        detailError = null,
                    )
                }
                is AppResult.Failure -> _uiState.update { cur ->
                    if (cur.selectedAdvanceId != advanceId) cur
                    else cur.copy(
                        isLoadingDetail = false,
                        detailError = result.error,
                    )
                }
            }
        }
    }

    fun closeAdvanceDetail() {
        detailSeq++
        _uiState.update {
            it.copy(
                selectedAdvanceId = null,
                selectedDetail = null,
                isLoadingDetail = false,
                detailError = null,
            )
        }
    }

    // ─── Create Advance ──────────────────────────────────────────────────────

    fun openCreateDialog() {
        if (!_uiState.value.isOwner) return
        val existing = _uiState.value.createDraft
        if (existing?.isLockedForRetry == true) return
        val activeWorkerId = _uiState.value.employeeFilterId
            ?: _uiState.value.workers.firstOrNull { it.isActive == true }?.id.orEmpty()
        _uiState.update {
            it.copy(
                createDraft = CreateAdvanceDraft(
                    employeeUserId = activeWorkerId,
                    advanceType = EmployeeAdvanceTypes.SALARY_ADVANCE,
                    advanceDateText = todayIso(),
                    branchId = it.activeBranchId ?: it.branches.firstOrNull { b -> b.isActive }?.id,
                ),
                actionError = null,
            )
        }
    }

    fun updateCreateDraft(transform: (CreateAdvanceDraft) -> CreateAdvanceDraft) {
        _uiState.update { cur ->
            val draft = cur.createDraft ?: return@update cur
            if (draft.isLockedForRetry) return@update cur
            cur.copy(createDraft = transform(draft).copy(lastError = null))
        }
    }

    fun dismissCreateDialog() {
        val cur = _uiState.value.createDraft ?: return
        if (_uiState.value.isSubmittingAction || cur.isLockedForRetry) return
        _uiState.update { it.copy(createDraft = null) }
    }

    fun discardCreateRetry() {
        if (_uiState.value.isSubmittingAction) return
        writePersistedDrafts { it.copy(create = null) }
        _uiState.update { it.copy(createDraft = null, actionError = null) }
    }

    fun submitCreateAdvance() {
        val cur = _uiState.value
        val draft = cur.createDraft ?: return
        if (!cur.isOwner || cur.isSubmittingAction) return

        val employeeId = draft.employeeUserId.trim()
        if (employeeId.isEmpty()) {
            setCreateError("invalid_employee_user_id", "Please select an employee.")
            return
        }
        if (draft.advanceType !in EmployeeAdvanceTypes.all) {
            setCreateError("invalid_advance_type", "Select Salary Advance or Employee Loan.")
            return
        }
        val amount = parsePositiveMoney(draft.principalAmountText)
        if (amount == null) {
            setCreateError("invalid_advance_amount", "Enter a valid positive amount (up to 2 decimal places).")
            return
        }
        val parsedDate = parseOptionalIsoDate(draft.advanceDateText)
        if (parsedDate.isFailure) {
            setCreateError("invalid_advance_date", "Advance date must be in YYYY-MM-DD format.")
            return
        }
        val notes = draft.notes.trim().ifEmpty { null }
        if (notes != null && notes.length > EmployeeAdvanceLimits.MAX_NOTES_LENGTH) {
            setCreateError("invalid_advance_notes", "Notes cannot exceed ${EmployeeAdvanceLimits.MAX_NOTES_LENGTH} characters.")
            return
        }

        // Bind the effective branch explicitly on the first submit so UI, body, and header always match on retries.
        val wasLocked = draft.isLockedForRetry
        val effectiveBranchId = if (wasLocked) {
            draft.branchId?.trim()?.takeIf { it.isNotEmpty() }
        } else {
            draft.branchId?.trim()?.takeIf { it.isNotEmpty() } ?: cur.activeBranchId
        }
        val headerBranchId = if (wasLocked) draft.headerBranchId else effectiveBranchId
        val idempotencyKey = draft.idempotencyKey ?: UUID.randomUUID().toString()
        val expectedGen = authRepository.sessionSnapshotWithGeneration().first

        val persistedRecord = PersistedCreateAdvanceDraft(
            employeeUserId = employeeId,
            advanceType = draft.advanceType,
            principalAmountText = draft.principalAmountText,
            advanceDateText = draft.advanceDateText,
            branchId = effectiveBranchId,
            notes = draft.notes,
            idempotencyKey = idempotencyKey,
            headerBranchId = headerBranchId,
            lastError = null,
        )
        if (!writePersistedDrafts { it.copy(create = persistedRecord) }) {
            _uiState.update { state ->
                state.copy(createDraft = state.createDraft?.copy(lastError = persistenceFailureError()))
            }
            return
        }

        _uiState.update {
            it.copy(
                isSubmittingAction = true,
                createDraft = draft.copy(
                    branchId = effectiveBranchId,
                    idempotencyKey = idempotencyKey,
                    headerBranchId = headerBranchId,
                    isLockedForRetry = true,
                    lastError = null,
                ),
            )
        }

        viewModelScope.launch {
            val result = advancesRepository.createAdvance(
                body = CreateEmployeeAdvanceBody(
                    employeeUserId = employeeId,
                    advanceType = draft.advanceType,
                    principalAmount = amount,
                    advanceDate = parsedDate.getOrNull(),
                    branchId = effectiveBranchId,
                    notes = notes,
                ),
                headerBranchId = headerBranchId,
                idempotencyKey = idempotencyKey,
                pinBranchHeader = true,
                expectedGeneration = expectedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != expectedGen) return@launch
            when (result) {
                is AppResult.Success -> {
                    writePersistedDrafts { it.copy(create = null) }
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            createDraft = null,
                            actionError = null,
                        )
                    }
                    _events.tryEmit(EmployeeAdvancesEvent.ADVANCE_CREATED)
                    loadAdvances(page = 1, append = false)
                }
                is AppResult.Failure -> {
                    val keepLocked = result.error.keepsRetryLock(wasLocked)
                    if (keepLocked) {
                        writePersistedDrafts {
                            it.copy(create = persistedRecord.copy(lastError = PersistedApiError.from(result.error)))
                        }
                    } else {
                        writePersistedDrafts { it.copy(create = null) }
                    }
                    _uiState.update { state ->
                        state.copy(
                            isSubmittingAction = false,
                            createDraft = state.createDraft?.copy(
                                isLockedForRetry = keepLocked,
                                lastError = result.error,
                            ),
                        )
                    }
                }
            }
        }
    }

    private fun setCreateError(code: String, message: String) {
        _uiState.update { cur ->
            cur.copy(createDraft = cur.createDraft?.copy(lastError = ApiError(code = code, message = message)))
        }
    }

    // ─── Disburse Advance ────────────────────────────────────────────────────

    fun openDisburseDialog(advance: EmployeeAdvanceDto) {
        if (!_uiState.value.isOwner) return
        val advanceId = advance.id?.takeIf { it.isNotBlank() } ?: return
        if (advance.status != EmployeeAdvanceStatuses.APPROVED) return
        if (_uiState.value.disburseDraft?.isLockedForRetry == true) return
        val branchId = advance.branchId ?: _uiState.value.activeBranchId
        _uiState.update {
            it.copy(
                disburseDraft = DisburseAdvanceDraft(
                    advanceId = advanceId,
                    employeeName = advance.employeeName.orEmpty(),
                    advanceType = advance.advanceType.orEmpty(),
                    principalAmount = advance.principalAmount ?: BigDecimal.ZERO,
                    advanceDate = advance.advanceDate,
                    expectedRowVersion = advance.rowVersion,
                    paymentMode = ExpensePaymentModes.CASH,
                    disbursementDateText = todayIso(),
                    branchId = branchId,
                ),
                actionError = null,
            )
        }
    }

    fun updateDisburseDraft(transform: (DisburseAdvanceDraft) -> DisburseAdvanceDraft) {
        _uiState.update { cur ->
            val draft = cur.disburseDraft ?: return@update cur
            if (draft.isLockedForRetry) return@update cur
            val updated = transform(draft)
            val compatibleAccount = updated.paymentAccountId?.takeIf { acctId ->
                val account = cur.paymentAccounts.firstOrNull { it.id == acctId } ?: return@takeIf false
                ExpensePaymentModes.isAccountCompatible(account, updated.paymentMode, updated.branchId)
            }
            cur.copy(
                disburseDraft = updated.copy(
                    paymentAccountId = compatibleAccount,
                    lastError = null,
                ),
            )
        }
    }

    fun dismissDisburseDialog() {
        val cur = _uiState.value.disburseDraft ?: return
        if (_uiState.value.isSubmittingAction || cur.isLockedForRetry) return
        _uiState.update { it.copy(disburseDraft = null) }
    }

    fun discardDisburseRetry() {
        if (_uiState.value.isSubmittingAction) return
        writePersistedDrafts { it.copy(disburse = null) }
        _uiState.update { it.copy(disburseDraft = null, actionError = null) }
    }

    fun submitDisburseAdvance() {
        val cur = _uiState.value
        val draft = cur.disburseDraft ?: return
        if (!cur.isOwner || cur.isSubmittingAction) return

        if (draft.paymentMode !in ExpensePaymentModes.all) {
            setDisburseError("invalid_payment_mode", "Please select a valid payment mode.")
            return
        }
        val parsedDate = parseOptionalIsoDate(draft.disbursementDateText)
        if (parsedDate.isFailure) {
            setDisburseError("invalid_disbursement_date", "Disbursement date must be in YYYY-MM-DD format.")
            return
        }
        val dateStr = parsedDate.getOrNull()
        val advDateStr = draft.advanceDate
        if (dateStr != null && !advDateStr.isNullOrBlank()) {
            val disbDate = runCatching { LocalDate.parse(dateStr) }.getOrNull()
            val advDate = runCatching { LocalDate.parse(advDateStr) }.getOrNull()
            if (disbDate != null && advDate != null && disbDate.isBefore(advDate)) {
                setDisburseError(
                    "disbursement_date_before_advance_date",
                    "Disbursement date cannot be earlier than the advance date ($advDateStr).",
                )
                return
            }
        }
        val ref = draft.reference.trim().ifEmpty { null }
        if (ref != null && ref.length > EmployeeAdvanceLimits.MAX_REFERENCE_LENGTH) {
            setDisburseError("invalid_advance_reference", "Reference cannot exceed ${EmployeeAdvanceLimits.MAX_REFERENCE_LENGTH} characters.")
            return
        }
        val notes = draft.notes.trim().ifEmpty { null }
        if (notes != null && notes.length > EmployeeAdvanceLimits.MAX_NOTES_LENGTH) {
            setDisburseError("invalid_advance_notes", "Notes cannot exceed ${EmployeeAdvanceLimits.MAX_NOTES_LENGTH} characters.")
            return
        }

        val wasLocked = draft.isLockedForRetry
        val branchId = draft.branchId?.trim()?.takeIf { it.isNotEmpty() }
        val headerBranchId = if (wasLocked) draft.headerBranchId else (branchId ?: cur.activeBranchId)
        val accountId = draft.paymentAccountId?.trim()?.takeIf { it.isNotEmpty() }
        val idempotencyKey = draft.idempotencyKey ?: UUID.randomUUID().toString()
        val expectedGen = authRepository.sessionSnapshotWithGeneration().first

        val persistedRecord = PersistedDisburseAdvanceDraft(
            advanceId = draft.advanceId,
            employeeName = draft.employeeName,
            advanceType = draft.advanceType,
            principalAmount = draft.principalAmount.toPlainString(),
            advanceDate = draft.advanceDate,
            expectedRowVersion = draft.expectedRowVersion,
            paymentMode = draft.paymentMode,
            disbursementDateText = draft.disbursementDateText,
            branchId = branchId,
            paymentAccountId = accountId,
            reference = draft.reference,
            notes = draft.notes,
            idempotencyKey = idempotencyKey,
            headerBranchId = headerBranchId,
            lastError = null,
        )
        if (!writePersistedDrafts { it.copy(disburse = persistedRecord) }) {
            _uiState.update { state ->
                state.copy(disburseDraft = state.disburseDraft?.copy(lastError = persistenceFailureError()))
            }
            return
        }

        _uiState.update {
            it.copy(
                isSubmittingAction = true,
                disburseDraft = draft.copy(
                    idempotencyKey = idempotencyKey,
                    headerBranchId = headerBranchId,
                    isLockedForRetry = true,
                    lastError = null,
                ),
            )
        }

        viewModelScope.launch {
            val result = advancesRepository.disburseAdvance(
                id = draft.advanceId,
                body = DisburseEmployeeAdvanceBody(
                    paymentMode = draft.paymentMode,
                    disbursementDate = dateStr,
                    branchId = branchId,
                    paymentAccountId = accountId,
                    reference = ref,
                    notes = notes,
                    expectedRowVersion = draft.expectedRowVersion,
                ),
                headerBranchId = headerBranchId,
                idempotencyKey = idempotencyKey,
                pinBranchHeader = true,
                expectedGeneration = expectedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != expectedGen) return@launch
            when (result) {
                is AppResult.Success -> {
                    writePersistedDrafts { it.copy(disburse = null) }
                    // Invalidate any pending detail GET before installing the authoritative mutation result.
                    detailSeq++
                    _uiState.update { state ->
                        val matchesOpen = state.selectedAdvanceId == draft.advanceId
                        state.copy(
                            isSubmittingAction = false,
                            disburseDraft = null,
                            actionError = null,
                            selectedDetail = if (matchesOpen) result.value else state.selectedDetail,
                            isLoadingDetail = if (matchesOpen) false else state.isLoadingDetail,
                            detailError = if (matchesOpen) null else state.detailError,
                        )
                    }
                    _events.tryEmit(EmployeeAdvancesEvent.ADVANCE_DISBURSED)
                    loadAdvances(page = 1, append = false)
                }
                is AppResult.Failure -> {
                    val keepLocked = result.error.keepsRetryLock(wasLocked)
                    val closeStale = isStaleStateError(result.error) && !keepLocked
                    if (keepLocked) {
                        writePersistedDrafts {
                            it.copy(disburse = persistedRecord.copy(lastError = PersistedApiError.from(result.error)))
                        }
                    } else {
                        writePersistedDrafts { it.copy(disburse = null) }
                    }
                    _uiState.update { state ->
                        state.copy(
                            isSubmittingAction = false,
                            disburseDraft = if (closeStale) null else state.disburseDraft?.copy(
                                isLockedForRetry = keepLocked,
                                lastError = result.error,
                            ),
                            actionError = if (closeStale) result.error else state.actionError,
                        )
                    }
                    if (closeStale) {
                        loadAdvanceDetail(draft.advanceId)
                        loadAdvances(page = 1, append = false)
                    }
                }
            }
        }
    }

    private fun setDisburseError(code: String, message: String) {
        _uiState.update { cur ->
            cur.copy(disburseDraft = cur.disburseDraft?.copy(lastError = ApiError(code = code, message = message)))
        }
    }

    // ─── Record Repayment / Salary Deduction ─────────────────────────────────

    fun openRepaymentDialog(advance: EmployeeAdvanceDto) {
        if (!_uiState.value.isOwner) return
        val advanceId = advance.id?.takeIf { it.isNotBlank() } ?: return
        if (advance.status != EmployeeAdvanceStatuses.DISBURSED) return
        if (_uiState.value.repaymentDraft?.isLockedForRetry == true) return
        val branchId = advance.branchId ?: _uiState.value.activeBranchId
        _uiState.update {
            it.copy(
                repaymentDraft = RecordRepaymentDraft(
                    advanceId = advanceId,
                    employeeName = advance.employeeName.orEmpty(),
                    outstandingBalance = advance.outstandingBalance ?: BigDecimal.ZERO,
                    disbursementDate = advance.disbursementDate,
                    expectedRowVersion = advance.rowVersion,
                    entryType = EmployeeAdvanceLedgerEntryTypes.REPAYMENT,
                    entryDateText = todayIso(),
                    paymentMode = ExpensePaymentModes.CASH,
                    branchId = branchId,
                ),
                actionError = null,
            )
        }
        // Backend accepts linking any tenant expense regardless of branch (e.g. HQ salary payroll).
        loadRecentExpensesForSalaryLink(branchId = null)
    }

    fun updateRepaymentDraft(transform: (RecordRepaymentDraft) -> RecordRepaymentDraft) {
        _uiState.update { cur ->
            val draft = cur.repaymentDraft ?: return@update cur
            if (draft.isLockedForRetry) return@update cur
            val updated = transform(draft)
            val isSalaryDeduction = updated.entryType == EmployeeAdvanceLedgerEntryTypes.SALARY_DEDUCTION
            val nextMode = if (isSalaryDeduction) ExpensePaymentModes.CASH else updated.paymentMode
            val nextAccount = if (isSalaryDeduction) {
                null
            } else {
                updated.paymentAccountId?.takeIf { acctId ->
                    val account = cur.paymentAccounts.firstOrNull { it.id == acctId } ?: return@takeIf false
                    ExpensePaymentModes.isAccountCompatible(account, nextMode, updated.branchId)
                }
            }
            val nextExpenseId = if (isSalaryDeduction) updated.linkedExpenseId else null
            cur.copy(
                repaymentDraft = updated.copy(
                    paymentMode = nextMode,
                    paymentAccountId = nextAccount,
                    linkedExpenseId = nextExpenseId,
                    lastError = null,
                ),
            )
        }
    }

    fun dismissRepaymentDialog() {
        val cur = _uiState.value.repaymentDraft ?: return
        if (_uiState.value.isSubmittingAction || cur.isLockedForRetry) return
        _uiState.update { it.copy(repaymentDraft = null) }
    }

    fun discardRepaymentRetry() {
        if (_uiState.value.isSubmittingAction) return
        writePersistedDrafts { it.copy(repayment = null) }
        _uiState.update { it.copy(repaymentDraft = null, actionError = null) }
    }

    fun submitRepayment() {
        val cur = _uiState.value
        val draft = cur.repaymentDraft ?: return
        if (!cur.isOwner || cur.isSubmittingAction) return

        val isSalaryDeduction = draft.entryType == EmployeeAdvanceLedgerEntryTypes.SALARY_DEDUCTION
        if (draft.entryType !in EmployeeAdvanceLedgerEntryTypes.repayableTypes) {
            setRepaymentError("invalid_advance_ledger_entry_type", "Select Repayment or Salary Deduction.")
            return
        }
        val amount = parsePositiveMoney(draft.amountText)
        if (amount == null) {
            setRepaymentError("invalid_advance_amount", "Enter a valid positive amount (up to 2 decimal places).")
            return
        }
        if (amount > draft.outstandingBalance) {
            setRepaymentError(
                "repayment_exceeds_outstanding",
                "Amount cannot exceed the outstanding balance (${draft.outstandingBalance.toPlainString()}).",
            )
            return
        }
        if (!isSalaryDeduction && draft.paymentMode !in ExpensePaymentModes.all) {
            setRepaymentError("invalid_payment_mode", "Please select a valid payment mode.")
            return
        }
        val parsedDate = parseOptionalIsoDate(draft.entryDateText)
        if (parsedDate.isFailure) {
            setRepaymentError("invalid_entry_date", "Entry date must be in YYYY-MM-DD format.")
            return
        }
        val dateStr = parsedDate.getOrNull()
        val disbDateStr = draft.disbursementDate
        if (dateStr != null && !disbDateStr.isNullOrBlank()) {
            val entryDate = runCatching { LocalDate.parse(dateStr) }.getOrNull()
            val disbDate = runCatching { LocalDate.parse(disbDateStr) }.getOrNull()
            if (entryDate != null && disbDate != null && entryDate.isBefore(disbDate)) {
                setRepaymentError(
                    "repayment_date_before_disbursement",
                    "Entry date cannot be earlier than the disbursement date ($disbDateStr).",
                )
                return
            }
        }
        val ref = draft.reference.trim().ifEmpty { null }
        if (ref != null && ref.length > EmployeeAdvanceLimits.MAX_REFERENCE_LENGTH) {
            setRepaymentError("invalid_advance_reference", "Reference cannot exceed ${EmployeeAdvanceLimits.MAX_REFERENCE_LENGTH} characters.")
            return
        }
        val notes = draft.notes.trim().ifEmpty { null }
        if (notes != null && notes.length > EmployeeAdvanceLimits.MAX_NOTES_LENGTH) {
            setRepaymentError("invalid_advance_notes", "Notes cannot exceed ${EmployeeAdvanceLimits.MAX_NOTES_LENGTH} characters.")
            return
        }

        val wasLocked = draft.isLockedForRetry
        val branchId = draft.branchId?.trim()?.takeIf { it.isNotEmpty() }
        val headerBranchId = if (wasLocked) draft.headerBranchId else (branchId ?: cur.activeBranchId)
        val paymentMode = if (isSalaryDeduction) null else draft.paymentMode
        val paymentAccountId = if (isSalaryDeduction) null else draft.paymentAccountId?.trim()?.takeIf { it.isNotEmpty() }
        val linkedExpenseId = if (isSalaryDeduction) draft.linkedExpenseId?.trim()?.takeIf { it.isNotEmpty() } else null
        val idempotencyKey = draft.idempotencyKey ?: UUID.randomUUID().toString()
        val expectedGen = authRepository.sessionSnapshotWithGeneration().first

        val persistedRecord = PersistedRecordRepaymentDraft(
            advanceId = draft.advanceId,
            employeeName = draft.employeeName,
            outstandingBalance = draft.outstandingBalance.toPlainString(),
            disbursementDate = draft.disbursementDate,
            expectedRowVersion = draft.expectedRowVersion,
            entryType = draft.entryType,
            amountText = draft.amountText,
            entryDateText = draft.entryDateText,
            paymentMode = draft.paymentMode,
            branchId = branchId,
            paymentAccountId = paymentAccountId,
            linkedExpenseId = linkedExpenseId,
            reference = draft.reference,
            notes = draft.notes,
            idempotencyKey = idempotencyKey,
            headerBranchId = headerBranchId,
            lastError = null,
        )
        if (!writePersistedDrafts { it.copy(repayment = persistedRecord) }) {
            _uiState.update { state ->
                state.copy(repaymentDraft = state.repaymentDraft?.copy(lastError = persistenceFailureError()))
            }
            return
        }

        _uiState.update {
            it.copy(
                isSubmittingAction = true,
                repaymentDraft = draft.copy(
                    idempotencyKey = idempotencyKey,
                    headerBranchId = headerBranchId,
                    isLockedForRetry = true,
                    lastError = null,
                ),
            )
        }

        viewModelScope.launch {
            val result = advancesRepository.recordRepayment(
                id = draft.advanceId,
                body = RecordEmployeeAdvanceRepaymentBody(
                    entryType = draft.entryType,
                    amount = amount,
                    entryDate = dateStr,
                    paymentMode = paymentMode,
                    branchId = branchId,
                    paymentAccountId = paymentAccountId,
                    linkedExpenseId = linkedExpenseId,
                    reference = ref,
                    notes = notes,
                    expectedRowVersion = draft.expectedRowVersion,
                ),
                headerBranchId = headerBranchId,
                idempotencyKey = idempotencyKey,
                pinBranchHeader = true,
                expectedGeneration = expectedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != expectedGen) return@launch
            when (result) {
                is AppResult.Success -> {
                    writePersistedDrafts { it.copy(repayment = null) }
                    detailSeq++
                    _uiState.update { state ->
                        val matchesOpen = state.selectedAdvanceId == draft.advanceId
                        state.copy(
                            isSubmittingAction = false,
                            repaymentDraft = null,
                            actionError = null,
                            selectedDetail = if (matchesOpen) result.value else state.selectedDetail,
                            isLoadingDetail = if (matchesOpen) false else state.isLoadingDetail,
                            detailError = if (matchesOpen) null else state.detailError,
                        )
                    }
                    _events.tryEmit(
                        if (isSalaryDeduction) {
                            EmployeeAdvancesEvent.SALARY_DEDUCTION_RECORDED
                        } else {
                            EmployeeAdvancesEvent.REPAYMENT_RECORDED
                        },
                    )
                    loadAdvances(page = 1, append = false)
                }
                is AppResult.Failure -> {
                    val keepLocked = result.error.keepsRetryLock(wasLocked)
                    val closeStale = isStaleStateError(result.error) && !keepLocked
                    if (keepLocked) {
                        writePersistedDrafts {
                            it.copy(repayment = persistedRecord.copy(lastError = PersistedApiError.from(result.error)))
                        }
                    } else {
                        writePersistedDrafts { it.copy(repayment = null) }
                    }
                    _uiState.update { state ->
                        state.copy(
                            isSubmittingAction = false,
                            repaymentDraft = if (closeStale) null else state.repaymentDraft?.copy(
                                isLockedForRetry = keepLocked,
                                lastError = result.error,
                            ),
                            actionError = if (closeStale) result.error else state.actionError,
                        )
                    }
                    if (closeStale) {
                        loadAdvanceDetail(draft.advanceId)
                        loadAdvances(page = 1, append = false)
                    }
                }
            }
        }
    }

    private fun setRepaymentError(code: String, message: String) {
        _uiState.update { cur ->
            cur.copy(repaymentDraft = cur.repaymentDraft?.copy(lastError = ApiError(code = code, message = message)))
        }
    }

    // ─── Reverse Ledger Entry ────────────────────────────────────────────────

    fun openReverseEntryDialog(advance: EmployeeAdvanceDto, entry: EmployeeAdvanceLedgerEntryDto) {
        if (!_uiState.value.isOwner) return
        val advanceId = advance.id?.takeIf { it.isNotBlank() } ?: return
        val entryId = entry.id?.takeIf { it.isNotBlank() } ?: return
        val entryType = entry.entryType.orEmpty()
        if (entryType in EmployeeAdvanceLedgerEntryTypes.reversalTypes || entry.isReversed == true) return
        if (_uiState.value.reverseDraft?.isLockedForRetry == true) return
        val amount = if (entryType in EmployeeAdvanceLedgerEntryTypes.debitTypes) {
            entry.debit ?: BigDecimal.ZERO
        } else {
            entry.credit ?: BigDecimal.ZERO
        }
        _uiState.update {
            it.copy(
                reverseDraft = ReverseEntryDraft(
                    advanceId = advanceId,
                    entryId = entryId,
                    entryType = entryType,
                    entryAmount = amount,
                    entryDate = entry.entryDate,
                    expectedRowVersion = advance.rowVersion,
                    reversalDateText = todayIso(),
                    headerBranchId = entry.branchId ?: advance.branchId ?: it.activeBranchId,
                ),
                actionError = null,
            )
        }
    }

    fun updateReverseDraft(transform: (ReverseEntryDraft) -> ReverseEntryDraft) {
        _uiState.update { cur ->
            val draft = cur.reverseDraft ?: return@update cur
            if (draft.isLockedForRetry) return@update cur
            cur.copy(reverseDraft = transform(draft).copy(lastError = null))
        }
    }

    fun dismissReverseDialog() {
        val cur = _uiState.value.reverseDraft ?: return
        if (_uiState.value.isSubmittingAction || cur.isLockedForRetry) return
        _uiState.update { it.copy(reverseDraft = null) }
    }

    fun discardReverseRetry() {
        if (_uiState.value.isSubmittingAction) return
        writePersistedDrafts { it.copy(reverse = null) }
        _uiState.update { it.copy(reverseDraft = null, actionError = null) }
    }

    fun submitReverseEntry() {
        val cur = _uiState.value
        val draft = cur.reverseDraft ?: return
        if (!cur.isOwner || cur.isSubmittingAction) return

        val reason = draft.reason.trim()
        if (reason.isEmpty()) {
            setReverseError("reversal_reason_required", "A reason is required to reverse a ledger entry.")
            return
        }
        if (reason.length > EmployeeAdvanceLimits.MAX_REASON_LENGTH) {
            setReverseError("invalid_reversal_reason", "Reason cannot exceed ${EmployeeAdvanceLimits.MAX_REASON_LENGTH} characters.")
            return
        }
        val parsedDate = parseOptionalIsoDate(draft.reversalDateText)
        if (parsedDate.isFailure) {
            setReverseError("invalid_reversal_date", "Reversal date must be in YYYY-MM-DD format.")
            return
        }
        val dateStr = parsedDate.getOrNull()
        val origDateStr = draft.entryDate
        if (dateStr != null && !origDateStr.isNullOrBlank()) {
            val revDate = runCatching { LocalDate.parse(dateStr) }.getOrNull()
            val origDate = runCatching { LocalDate.parse(origDateStr) }.getOrNull()
            if (revDate != null && origDate != null && revDate.isBefore(origDate)) {
                setReverseError(
                    "reversal_date_before_entry",
                    "Reversal date cannot be earlier than the original entry date ($origDateStr).",
                )
                return
            }
        }

        val wasLocked = draft.isLockedForRetry
        val idempotencyKey = draft.idempotencyKey ?: UUID.randomUUID().toString()
        val headerBranchId = if (wasLocked) draft.headerBranchId else (draft.headerBranchId ?: cur.activeBranchId)
        val expectedGen = authRepository.sessionSnapshotWithGeneration().first

        val persistedRecord = PersistedReverseEntryDraft(
            advanceId = draft.advanceId,
            entryId = draft.entryId,
            entryType = draft.entryType,
            entryAmount = draft.entryAmount.toPlainString(),
            entryDate = draft.entryDate,
            expectedRowVersion = draft.expectedRowVersion,
            reason = draft.reason,
            reversalDateText = draft.reversalDateText,
            idempotencyKey = idempotencyKey,
            headerBranchId = headerBranchId,
            lastError = null,
        )
        if (!writePersistedDrafts { it.copy(reverse = persistedRecord) }) {
            _uiState.update { state ->
                state.copy(reverseDraft = state.reverseDraft?.copy(lastError = persistenceFailureError()))
            }
            return
        }

        _uiState.update {
            it.copy(
                isSubmittingAction = true,
                reverseDraft = draft.copy(
                    idempotencyKey = idempotencyKey,
                    headerBranchId = headerBranchId,
                    isLockedForRetry = true,
                    lastError = null,
                ),
            )
        }

        viewModelScope.launch {
            val result = advancesRepository.reverseEntry(
                id = draft.advanceId,
                entryId = draft.entryId,
                body = ReverseEmployeeAdvanceEntryBody(
                    reason = reason,
                    reversalDate = dateStr,
                    expectedRowVersion = draft.expectedRowVersion,
                ),
                headerBranchId = headerBranchId,
                idempotencyKey = idempotencyKey,
                pinBranchHeader = true,
                expectedGeneration = expectedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != expectedGen) return@launch
            when (result) {
                is AppResult.Success -> {
                    writePersistedDrafts { it.copy(reverse = null) }
                    detailSeq++
                    _uiState.update { state ->
                        val matchesOpen = state.selectedAdvanceId == draft.advanceId
                        state.copy(
                            isSubmittingAction = false,
                            reverseDraft = null,
                            actionError = null,
                            selectedDetail = if (matchesOpen) result.value else state.selectedDetail,
                            isLoadingDetail = if (matchesOpen) false else state.isLoadingDetail,
                            detailError = if (matchesOpen) null else state.detailError,
                        )
                    }
                    _events.tryEmit(EmployeeAdvancesEvent.ENTRY_REVERSED)
                    loadAdvances(page = 1, append = false)
                }
                is AppResult.Failure -> {
                    val keepLocked = result.error.keepsRetryLock(wasLocked)
                    val closeStale = isStaleStateError(result.error) && !keepLocked
                    if (keepLocked) {
                        writePersistedDrafts {
                            it.copy(reverse = persistedRecord.copy(lastError = PersistedApiError.from(result.error)))
                        }
                    } else {
                        writePersistedDrafts { it.copy(reverse = null) }
                    }
                    _uiState.update { state ->
                        state.copy(
                            isSubmittingAction = false,
                            reverseDraft = if (closeStale) null else state.reverseDraft?.copy(
                                isLockedForRetry = keepLocked,
                                lastError = result.error,
                            ),
                            actionError = if (closeStale) result.error else state.actionError,
                        )
                    }
                    if (closeStale) {
                        loadAdvanceDetail(draft.advanceId)
                        loadAdvances(page = 1, append = false)
                    }
                }
            }
        }
    }

    private fun setReverseError(code: String, message: String) {
        _uiState.update { cur ->
            cur.copy(reverseDraft = cur.reverseDraft?.copy(lastError = ApiError(code = code, message = message)))
        }
    }

    // ─── Cancel Approved Advance ─────────────────────────────────────────────

    fun openCancelDialog(advance: EmployeeAdvanceDto) {
        if (!_uiState.value.isOwner) return
        val advanceId = advance.id?.takeIf { it.isNotBlank() } ?: return
        if (advance.status != EmployeeAdvanceStatuses.APPROVED) return
        if (_uiState.value.cancelDraft?.isLockedForRetry == true) return
        _uiState.update {
            it.copy(
                cancelDraft = CancelAdvanceDraft(
                    advanceId = advanceId,
                    employeeName = advance.employeeName.orEmpty(),
                    principalAmount = advance.principalAmount ?: BigDecimal.ZERO,
                    expectedRowVersion = advance.rowVersion,
                    headerBranchId = advance.branchId ?: it.activeBranchId,
                ),
                actionError = null,
            )
        }
    }

    fun updateCancelDraft(transform: (CancelAdvanceDraft) -> CancelAdvanceDraft) {
        _uiState.update { cur ->
            val draft = cur.cancelDraft ?: return@update cur
            if (draft.isLockedForRetry) return@update cur
            cur.copy(cancelDraft = transform(draft).copy(lastError = null))
        }
    }

    fun dismissCancelDialog() {
        val cur = _uiState.value.cancelDraft ?: return
        if (_uiState.value.isSubmittingAction || cur.isLockedForRetry) return
        _uiState.update { it.copy(cancelDraft = null) }
    }

    fun discardCancelRetry() {
        if (_uiState.value.isSubmittingAction) return
        writePersistedDrafts { it.copy(cancel = null) }
        _uiState.update { it.copy(cancelDraft = null, actionError = null) }
    }

    fun submitCancelAdvance() {
        val cur = _uiState.value
        val draft = cur.cancelDraft ?: return
        if (!cur.isOwner || cur.isSubmittingAction) return

        val reason = draft.reason.trim()
        if (reason.isEmpty()) {
            setCancelError("cancel_reason_required", "A cancellation reason is required.")
            return
        }
        if (reason.length > EmployeeAdvanceLimits.MAX_REASON_LENGTH) {
            setCancelError("invalid_cancel_reason", "Reason cannot exceed ${EmployeeAdvanceLimits.MAX_REASON_LENGTH} characters.")
            return
        }

        val wasLocked = draft.isLockedForRetry
        val idempotencyKey = draft.idempotencyKey ?: UUID.randomUUID().toString()
        val headerBranchId = if (wasLocked) draft.headerBranchId else (draft.headerBranchId ?: cur.activeBranchId)
        val expectedGen = authRepository.sessionSnapshotWithGeneration().first

        val persistedRecord = PersistedCancelAdvanceDraft(
            advanceId = draft.advanceId,
            employeeName = draft.employeeName,
            principalAmount = draft.principalAmount.toPlainString(),
            expectedRowVersion = draft.expectedRowVersion,
            reason = draft.reason,
            idempotencyKey = idempotencyKey,
            headerBranchId = headerBranchId,
            lastError = null,
        )
        if (!writePersistedDrafts { it.copy(cancel = persistedRecord) }) {
            _uiState.update { state ->
                state.copy(cancelDraft = state.cancelDraft?.copy(lastError = persistenceFailureError()))
            }
            return
        }

        _uiState.update {
            it.copy(
                isSubmittingAction = true,
                cancelDraft = draft.copy(
                    idempotencyKey = idempotencyKey,
                    headerBranchId = headerBranchId,
                    isLockedForRetry = true,
                    lastError = null,
                ),
            )
        }

        viewModelScope.launch {
            val result = advancesRepository.cancelAdvance(
                id = draft.advanceId,
                body = CancelEmployeeAdvanceBody(
                    reason = reason,
                    expectedRowVersion = draft.expectedRowVersion,
                ),
                headerBranchId = headerBranchId,
                idempotencyKey = idempotencyKey,
                pinBranchHeader = true,
                expectedGeneration = expectedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != expectedGen) return@launch
            when (result) {
                is AppResult.Success -> {
                    writePersistedDrafts { it.copy(cancel = null) }
                    _uiState.update {
                        it.copy(
                            isSubmittingAction = false,
                            cancelDraft = null,
                            actionError = null,
                        )
                    }
                    _events.tryEmit(EmployeeAdvancesEvent.ADVANCE_CANCELLED)
                    loadAdvances(page = 1, append = false)
                    if (_uiState.value.selectedAdvanceId == draft.advanceId) {
                        loadAdvanceDetail(draft.advanceId)
                    }
                }
                is AppResult.Failure -> {
                    val keepLocked = result.error.keepsRetryLock(wasLocked)
                    val closeStale = isStaleStateError(result.error) && !keepLocked
                    if (keepLocked) {
                        writePersistedDrafts {
                            it.copy(cancel = persistedRecord.copy(lastError = PersistedApiError.from(result.error)))
                        }
                    } else {
                        writePersistedDrafts { it.copy(cancel = null) }
                    }
                    _uiState.update { state ->
                        state.copy(
                            isSubmittingAction = false,
                            cancelDraft = if (closeStale) null else state.cancelDraft?.copy(
                                isLockedForRetry = keepLocked,
                                lastError = result.error,
                            ),
                            actionError = if (closeStale) result.error else state.actionError,
                        )
                    }
                    if (closeStale) {
                        loadAdvanceDetail(draft.advanceId)
                        loadAdvances(page = 1, append = false)
                    }
                }
            }
        }
    }

    private fun setCancelError(code: String, message: String) {
        _uiState.update { cur ->
            cur.copy(cancelDraft = cur.cancelDraft?.copy(lastError = ApiError(code = code, message = message)))
        }
    }

    fun dismissListError() {
        _uiState.update { it.copy(listError = null) }
    }

    fun dismissWorkersError() {
        _uiState.update { it.copy(workersError = null) }
    }

    fun dismissAccountsError() {
        _uiState.update { it.copy(accountsError = null) }
    }

    fun dismissExpensesError() {
        _uiState.update { it.copy(expensesError = null) }
    }

    fun dismissDetailError() {
        _uiState.update { it.copy(detailError = null) }
    }

    fun dismissActionError() {
        _uiState.update { it.copy(actionError = null) }
    }
}
