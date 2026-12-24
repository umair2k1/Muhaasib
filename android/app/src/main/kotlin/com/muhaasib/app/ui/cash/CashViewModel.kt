package com.muhaasib.app.ui.cash

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.DailyCashSessionDetailDto
import com.muhaasib.app.api.generated.models.DailyCashSessionDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.FinancialAccountLedgerResponseDto
import com.muhaasib.app.api.generated.models.InternalTransferDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CashAccountTypes
import com.muhaasib.app.data.repository.CashRepository
import com.muhaasib.app.data.repository.CashSessionStatuses
import com.muhaasib.app.ui.components.parseBoundedNonNegativeMoney
import com.muhaasib.app.ui.components.parsePositivePaymentAmount
import com.muhaasib.app.ui.navigation.BackendPermissions
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.math.BigDecimal
import java.time.LocalDate
import java.util.UUID
import javax.inject.Inject

enum class CashTab {
    ACCOUNTS,
    TRANSFERS,
    DAILY_CLOSE,
}

data class TransferConfirmationDraft(
    val fromAccount: FinancialAccountDto,
    val toAccount: FinancialAccountDto,
    val amount: BigDecimal,
    val transferDate: String? = null,
    val reference: String? = null,
    val notes: String? = null,
)

data class CashUiState(
    val session: StoredSession? = null,
    val branches: List<BranchEntity> = emptyList(),
    val activeBranch: BranchEntity? = null,
    val selectedTab: CashTab = CashTab.ACCOUNTS,
    val includeInactiveAccounts: Boolean = false,
    val accounts: List<FinancialAccountDto> = emptyList(),
    val transfers: List<InternalTransferDto> = emptyList(),
    val sessions: List<DailyCashSessionDto> = emptyList(),
    val selectedAccountLedger: FinancialAccountLedgerResponseDto? = null,
    val isLoadingLedger: Boolean = false,
    val selectedTransfer: InternalTransferDto? = null,
    val pendingTransferConfirmation: TransferConfirmationDraft? = null,
    val selectedSessionDetail: DailyCashSessionDetailDto? = null,
    val isLoadingSessionDetail: Boolean = false,
    val isLoading: Boolean = false,
    val isSubmitting: Boolean = false,
    val error: ApiError? = null,
    val actionError: ApiError? = null,
    val actionSuccessSeq: Long = 0L,
) {
    val isOwner: Boolean get() = session?.isOwner == true
    val canCreateTransfer: Boolean
        get() = isOwner || session?.permissions?.contains(BackendPermissions.EXPENSES_MANAGE) == true
    val transferableAccounts: List<FinancialAccountDto>
        get() = accounts.filter { it.isActive == true && it.accountType in CashAccountTypes.transferable }
    val pendingApprovalCount: Int
        get() = sessions.count { it.status == CashSessionStatuses.PENDING_APPROVAL }
}

private class IdempotencyKeySlot {
    private var fingerprint: String? = null
    private var key: UUID? = null

    fun keyFor(newFingerprint: String): UUID {
        val current = key
        if (current != null && fingerprint == newFingerprint) {
            return current
        }
        val created = UUID.randomUUID()
        fingerprint = newFingerprint
        key = created
        return created
    }

    fun onResult(result: AppResult<*>) {
        if (result is AppResult.Success || (result is AppResult.Failure && result.error.isDefinitivePreCommitRejection())) {
            clear()
        }
    }

    fun clear() {
        fingerprint = null
        key = null
    }
}

@HiltViewModel
class CashViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val cashRepository: CashRepository,
) : ViewModel() {

    private data class LocalCashState(
        val selectedTab: CashTab = CashTab.ACCOUNTS,
        val includeInactiveAccounts: Boolean = false,
        val accounts: List<FinancialAccountDto> = emptyList(),
        val transfers: List<InternalTransferDto> = emptyList(),
        val sessions: List<DailyCashSessionDto> = emptyList(),
        val selectedAccountLedger: FinancialAccountLedgerResponseDto? = null,
        val isLoadingLedger: Boolean = false,
        val selectedTransfer: InternalTransferDto? = null,
        val pendingTransferConfirmation: TransferConfirmationDraft? = null,
        val selectedSessionDetail: DailyCashSessionDetailDto? = null,
        val isLoadingSessionDetail: Boolean = false,
        val isLoading: Boolean = false,
        val isSubmitting: Boolean = false,
        val error: ApiError? = null,
        val actionError: ApiError? = null,
        val actionSuccessSeq: Long = 0L,
    )

    private val localState = MutableStateFlow(LocalCashState())
    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()

    private var refreshSeq: Long = 0L
    private var ledgerSeq: Long = 0L
    private var sessionDetailSeq: Long = 0L
    private var observedBranchId: String? = null

    private val createAccountKeySlot = IdempotencyKeySlot()
    private val createTransferKeySlot = IdempotencyKeySlot()
    private val reverseTransferKeySlot = IdempotencyKeySlot()
    private val openSessionKeySlot = IdempotencyKeySlot()
    private val submitClosingKeySlot = IdempotencyKeySlot()
    private val approveClosingKeySlot = IdempotencyKeySlot()
    private val rejectClosingKeySlot = IdempotencyKeySlot()
    private val reopenSessionKeySlot = IdempotencyKeySlot()

    val uiState: StateFlow<CashUiState> = combine(
        authRepository.session,
        authRepository.observeBranches(),
        localState,
    ) { session, branches, local ->
        val activeBranch = branches.firstOrNull { it.id == session?.activeBranchId }
            ?: branches.firstOrNull()
        CashUiState(
            session = session,
            branches = branches,
            activeBranch = activeBranch,
            selectedTab = local.selectedTab,
            includeInactiveAccounts = local.includeInactiveAccounts,
            accounts = local.accounts,
            transfers = local.transfers,
            sessions = local.sessions,
            selectedAccountLedger = local.selectedAccountLedger,
            isLoadingLedger = local.isLoadingLedger,
            selectedTransfer = local.selectedTransfer,
            pendingTransferConfirmation = local.pendingTransferConfirmation,
            selectedSessionDetail = local.selectedSessionDetail,
            isLoadingSessionDetail = local.isLoadingSessionDetail,
            isLoading = local.isLoading,
            isSubmitting = local.isSubmitting,
            error = local.error,
            actionError = local.actionError,
            actionSuccessSeq = local.actionSuccessSeq,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), CashUiState())

    init {
        viewModelScope.launch {
            authRepository.session
                .map { it?.activeBranchId }
                .distinctUntilChanged()
                .collect { branchId ->
                    val branchChanged = observedBranchId != null && observedBranchId != branchId
                    observedBranchId = branchId
                    if (branchChanged) {
                        clearTransientSelectionAndKeys()
                    }
                    refreshAll()
                }
        }
    }

    fun selectTab(tab: CashTab) {
        localState.update { it.copy(selectedTab = tab) }
    }

    fun setIncludeInactiveAccounts(includeInactive: Boolean) {
        if (localState.value.includeInactiveAccounts == includeInactive) return
        localState.update { it.copy(includeInactiveAccounts = includeInactive) }
        refreshAll()
    }

    fun refreshAll() {
        val (expectedGen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val branchId = session.activeBranchId
        val includeInactive = localState.value.includeInactiveAccounts
        val seq = ++refreshSeq

        viewModelScope.launch {
            localState.update { it.copy(isLoading = true, error = null) }
            val accountsRes = cashRepository.getAccounts(
                branchId = null,
                includeInactive = includeInactive,
                headerBranchId = branchId,
                expectedGeneration = expectedGen,
            )
            val transfersRes = cashRepository.getTransfers(
                branchId = branchId,
                headerBranchId = branchId,
                expectedGeneration = expectedGen,
            )
            val sessionsRes = cashRepository.getSessions(
                branchId = branchId,
                headerBranchId = branchId,
                expectedGeneration = expectedGen,
            )

            if (seq != refreshSeq) return@launch

            val firstError = (accountsRes as? AppResult.Failure)?.error
                ?: (transfersRes as? AppResult.Failure)?.error
                ?: (sessionsRes as? AppResult.Failure)?.error

            localState.update { current ->
                current.copy(
                    isLoading = false,
                    accounts = (accountsRes as? AppResult.Success)?.value ?: current.accounts,
                    transfers = (transfersRes as? AppResult.Success)?.value ?: current.transfers,
                    sessions = (sessionsRes as? AppResult.Success)?.value ?: current.sessions,
                    error = firstError,
                )
            }
        }
    }

    // ─── Accounts ─────────────────────────────────────────────────────────────

    fun ensureDefaultAccounts() {
        if (!requireOwner("ensure default accounts")) return
        val (expectedGen, _) = authRepository.sessionSnapshotWithGeneration()
        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            when (val res = cashRepository.ensureDefaultAccounts(expectedGeneration = expectedGen)) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(
                            isSubmitting = false,
                            accounts = if (it.includeInactiveAccounts) res.value else res.value.filter { a -> a.isActive == true },
                            actionSuccessSeq = it.actionSuccessSeq + 1L,
                        )
                    }
                    _messages.trySend("Default financial accounts ensured.")
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun createAccount(
        code: String,
        name: String,
        accountType: String,
        branchId: String?,
        ownerUserId: String?,
        bankName: String?,
        accountNumberLast4: String?,
        upiVpa: String?,
    ) {
        if (!requireOwner("create financial accounts")) return
        val normalizedCode = code.trim().uppercase()
        val trimmedName = name.trim()
        val trimmedType = accountType.trim()
        val trimmedBranchId = branchId?.trim()?.takeIf { it.isNotEmpty() }
        val trimmedOwnerUserId = ownerUserId?.trim()?.takeIf { it.isNotEmpty() }
        val trimmedBank = bankName?.trim()?.takeIf { it.isNotEmpty() }
        val trimmedLast4 = accountNumberLast4?.trim()?.takeIf { it.isNotEmpty() }
        val trimmedUpi = upiVpa?.trim()?.takeIf { it.isNotEmpty() }

        when {
            normalizedCode.isEmpty() || normalizedCode.length > 32 -> {
                setActionValidationError("Account code is required (max 32 characters).")
                return
            }
            trimmedName.isEmpty() || trimmedName.length > 120 -> {
                setActionValidationError("Account name is required (max 120 characters).")
                return
            }
            trimmedType !in CashAccountTypes.creatableByOwner -> {
                setActionValidationError("Select a valid financial account type.")
                return
            }
            trimmedType == CashAccountTypes.SHOP_CASH && trimmedBranchId == null -> {
                setActionValidationError("Shop cash accounts require a shop branch.")
                return
            }
            trimmedType == CashAccountTypes.WORKER_CASH && trimmedOwnerUserId == null -> {
                setActionValidationError("Worker cash accounts require a worker user ID.")
                return
            }
            trimmedLast4 != null && trimmedLast4.length > 4 -> {
                setActionValidationError("Account number last 4 must be at most 4 characters.")
                return
            }
        }

        val (expectedGen, _) = authRepository.sessionSnapshotWithGeneration()
        val key = createAccountKeySlot.keyFor(
            listOf(normalizedCode, trimmedName, trimmedType, trimmedBranchId, trimmedOwnerUserId, trimmedBank, trimmedLast4, trimmedUpi)
                .joinToString("|"),
        )

        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            val res = cashRepository.createAccount(
                code = normalizedCode,
                name = trimmedName,
                accountType = trimmedType,
                branchId = trimmedBranchId,
                ownerUserId = trimmedOwnerUserId,
                bankName = trimmedBank,
                accountNumberLast4 = trimmedLast4,
                upiVpa = trimmedUpi,
                idempotencyKey = key,
                expectedGeneration = expectedGen,
            )
            createAccountKeySlot.onResult(res)
            when (res) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(isSubmitting = false, actionSuccessSeq = it.actionSuccessSeq + 1L)
                    }
                    _messages.trySend("Account '${res.value.name}' created.")
                    refreshAll()
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun updateAccount(
        account: FinancialAccountDto,
        name: String,
        bankName: String?,
        accountNumberLast4: String?,
        upiVpa: String?,
    ) {
        if (!requireOwner("update financial accounts")) return
        val accountId = account.id ?: return setActionValidationError("Account ID is missing.")
        val trimmedName = name.trim()
        if (trimmedName.isEmpty() || trimmedName.length > 120) {
            setActionValidationError("Account name is required (max 120 characters).")
            return
        }
        val trimmedLast4 = accountNumberLast4?.trim()?.takeIf { it.isNotEmpty() }
        if (trimmedLast4 != null && trimmedLast4.length > 4) {
            setActionValidationError("Account number last 4 must be at most 4 characters.")
            return
        }

        val (expectedGen, session) = authRepository.sessionSnapshotWithGeneration()
        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            when (
                val res = cashRepository.updateAccount(
                    accountId = accountId,
                    name = trimmedName,
                    bankName = bankName,
                    accountNumberLast4 = trimmedLast4,
                    upiVpa = upiVpa,
                    expectedRowVersion = account.rowVersion,
                    branchId = session?.activeBranchId,
                    expectedGeneration = expectedGen,
                )
            ) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(isSubmitting = false, actionSuccessSeq = it.actionSuccessSeq + 1L)
                    }
                    _messages.trySend("Account '${res.value.name}' updated.")
                    refreshAll()
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun toggleAccountStatus(account: FinancialAccountDto) {
        if (!requireOwner("change account status")) return
        val accountId = account.id ?: return setActionValidationError("Account ID is missing.")
        val targetActive = !(account.isActive ?: true)
        val (expectedGen, session) = authRepository.sessionSnapshotWithGeneration()

        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            when (
                val res = cashRepository.setAccountStatus(
                    accountId = accountId,
                    isActive = targetActive,
                    expectedRowVersion = account.rowVersion,
                    branchId = session?.activeBranchId,
                    expectedGeneration = expectedGen,
                )
            ) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(isSubmitting = false, actionSuccessSeq = it.actionSuccessSeq + 1L)
                    }
                    _messages.trySend(
                        if (targetActive) "Account '${res.value.name}' activated."
                        else "Account '${res.value.name}' deactivated.",
                    )
                    refreshAll()
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun openAccountLedger(
        accountId: String,
        fromDate: String? = null,
        toDate: String? = null,
    ) {
        val parsedFrom = parseOptionalIsoDate(fromDate, "From date") ?: return
        val parsedTo = parseOptionalIsoDate(toDate, "To date") ?: return
        val (expectedGen, session) = authRepository.sessionSnapshotWithGeneration()
        val seq = ++ledgerSeq

        viewModelScope.launch {
            localState.update { it.copy(isLoadingLedger = true, actionError = null) }
            val res = cashRepository.getAccountLedger(
                accountId = accountId,
                fromDate = parsedFrom.value,
                toDate = parsedTo.value,
                branchId = session?.activeBranchId,
                expectedGeneration = expectedGen,
            )
            if (seq != ledgerSeq) return@launch
            when (res) {
                is AppResult.Success -> {
                    localState.update { it.copy(isLoadingLedger = false, selectedAccountLedger = res.value) }
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isLoadingLedger = false, actionError = res.error) }
                }
            }
        }
    }

    fun closeAccountLedger() {
        ledgerSeq += 1L
        localState.update { it.copy(selectedAccountLedger = null, isLoadingLedger = false) }
    }

    // ─── Internal Transfers ───────────────────────────────────────────────────

    fun prepareTransferConfirmation(
        fromAccountId: String,
        toAccountId: String,
        amountText: String,
        transferDate: String? = null,
        reference: String? = null,
        notes: String? = null,
    ) {
        if (!requireCanCreateTransfer()) return
        val accounts = localState.value.accounts
        val fromAccount = accounts.firstOrNull { it.id == fromAccountId }
            ?: return setActionValidationError("Select a valid source account.")
        val toAccount = accounts.firstOrNull { it.id == toAccountId }
            ?: return setActionValidationError("Select a valid destination account.")
        if (fromAccount.id == toAccount.id) {
            setActionValidationError("Source and destination accounts must be different.")
            return
        }
        if (fromAccount.isActive != true || toAccount.isActive != true) {
            setActionValidationError("Transfers require active accounts.")
            return
        }
        if (fromAccount.accountType !in CashAccountTypes.transferable ||
            toAccount.accountType !in CashAccountTypes.transferable
        ) {
            setActionValidationError("Internal transfers are only allowed between Shop Cash, Bank, UPI, Card, and Pending Verification accounts.")
            return
        }
        val amount = parsePositivePaymentAmount(amountText)
            ?: return setActionValidationError("Enter a valid positive transfer amount (up to 2 decimal places).")
        val parsedDate = parseOptionalIsoDate(transferDate, "Transfer date") ?: return
        val cleanRef = reference?.trim()?.takeIf { it.isNotEmpty() }
        val cleanNotes = notes?.trim()?.takeIf { it.isNotEmpty() }
        if (cleanRef != null && cleanRef.length > 120) {
            setActionValidationError("Reference must be at most 120 characters.")
            return
        }
        if (cleanNotes != null && cleanNotes.length > 500) {
            setActionValidationError("Notes must be at most 500 characters.")
            return
        }

        localState.update {
            it.copy(
                actionError = null,
                pendingTransferConfirmation = TransferConfirmationDraft(
                    fromAccount = fromAccount,
                    toAccount = toAccount,
                    amount = amount,
                    transferDate = parsedDate.value,
                    reference = cleanRef,
                    notes = cleanNotes,
                ),
            )
        }
    }

    fun dismissTransferConfirmation() {
        localState.update { it.copy(pendingTransferConfirmation = null) }
    }

    fun confirmCreateTransfer() {
        if (!requireCanCreateTransfer()) return
        val draft = localState.value.pendingTransferConfirmation ?: return
        val fromId = draft.fromAccount.id ?: return
        val toId = draft.toAccount.id ?: return
        val (expectedGen, session) = authRepository.sessionSnapshotWithGeneration()
        val branchId = draft.fromAccount.branchId ?: draft.toAccount.branchId ?: session?.activeBranchId
        val key = createTransferKeySlot.keyFor(
            listOf(fromId, toId, draft.amount.toPlainString(), draft.transferDate, draft.reference, draft.notes)
                .joinToString("|"),
        )

        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            val res = cashRepository.createTransfer(
                fromAccountId = fromId,
                toAccountId = toId,
                amount = draft.amount,
                transferDate = draft.transferDate,
                reference = draft.reference,
                notes = draft.notes,
                branchId = branchId,
                idempotencyKey = key,
                expectedGeneration = expectedGen,
            )
            createTransferKeySlot.onResult(res)
            when (res) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(
                            isSubmitting = false,
                            pendingTransferConfirmation = null,
                            actionSuccessSeq = it.actionSuccessSeq + 1L,
                        )
                    }
                    _messages.trySend("Transfer ${res.value.transferNumber.orEmpty()} recorded.")
                    refreshAll()
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun openTransferDetail(transferId: String) {
        val (expectedGen, session) = authRepository.sessionSnapshotWithGeneration()
        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            when (
                val res = cashRepository.getTransferById(
                    transferId = transferId,
                    branchId = session?.activeBranchId,
                    expectedGeneration = expectedGen,
                )
            ) {
                is AppResult.Success -> {
                    localState.update { it.copy(isSubmitting = false, selectedTransfer = res.value) }
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun closeTransferDetail() {
        localState.update { it.copy(selectedTransfer = null) }
    }

    fun reverseTransfer(
        transfer: InternalTransferDto,
        reason: String,
        reversalDate: String? = null,
    ) {
        if (!requireOwner("reverse internal transfers")) return
        val transferId = transfer.id ?: return setActionValidationError("Transfer ID is missing.")
        val trimmedReason = reason.trim()
        if (trimmedReason.isEmpty() || trimmedReason.length > 500) {
            setActionValidationError("Reversal reason is required (max 500 characters).")
            return
        }
        val parsedDate = parseOptionalIsoDate(reversalDate, "Reversal date") ?: return
        val (expectedGen, session) = authRepository.sessionSnapshotWithGeneration()
        val key = reverseTransferKeySlot.keyFor("$transferId|$trimmedReason|${parsedDate.value}")

        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            val res = cashRepository.reverseTransfer(
                transferId = transferId,
                reason = trimmedReason,
                reversalDate = parsedDate.value,
                branchId = transfer.fromBranchId ?: session?.activeBranchId,
                idempotencyKey = key,
                expectedGeneration = expectedGen,
            )
            reverseTransferKeySlot.onResult(res)
            when (res) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(
                            isSubmitting = false,
                            selectedTransfer = null,
                            actionSuccessSeq = it.actionSuccessSeq + 1L,
                        )
                    }
                    _messages.trySend("Transfer reversed (${res.value.transferNumber.orEmpty()}).")
                    refreshAll()
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    // ─── Daily Cash Sessions ──────────────────────────────────────────────────

    fun openDailySession(
        openingCashText: String,
        businessDate: String? = null,
        notes: String? = null,
    ) {
        val (expectedGen, session) = authRepository.sessionSnapshotWithGeneration()
        val branchId = session?.activeBranchId
            ?: return setActionValidationError("Select a shop branch before opening a cash session.")
        val openingCash = parseBoundedNonNegativeMoney(openingCashText)
            ?: return setActionValidationError("Enter a valid non-negative opening cash amount.")
        val parsedDate = parseOptionalIsoDate(businessDate, "Business date") ?: return
        val cleanNotes = notes?.trim()?.takeIf { it.isNotEmpty() }
        if (cleanNotes != null && cleanNotes.length > 500) {
            setActionValidationError("Opening notes must be at most 500 characters.")
            return
        }
        val key = openSessionKeySlot.keyFor("$branchId|${openingCash.toPlainString()}|${parsedDate.value}|$cleanNotes")

        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            val res = cashRepository.openSession(
                branchId = branchId,
                openingCash = openingCash,
                businessDate = parsedDate.value,
                notes = cleanNotes,
                idempotencyKey = key,
                expectedGeneration = expectedGen,
            )
            openSessionKeySlot.onResult(res)
            when (res) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(isSubmitting = false, actionSuccessSeq = it.actionSuccessSeq + 1L)
                    }
                    _messages.trySend("Daily cash session opened for ${res.value.businessDate.orEmpty()}.")
                    refreshAll()
                    res.value.id?.let(::openSessionDetail)
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun openSessionDetail(sessionId: String) {
        val (expectedGen, session) = authRepository.sessionSnapshotWithGeneration()
        val seq = ++sessionDetailSeq

        viewModelScope.launch {
            localState.update { it.copy(isLoadingSessionDetail = true, actionError = null) }
            val res = cashRepository.getSessionById(
                sessionId = sessionId,
                branchId = session?.activeBranchId,
                expectedGeneration = expectedGen,
            )
            if (seq != sessionDetailSeq) return@launch
            when (res) {
                is AppResult.Success -> {
                    localState.update { it.copy(isLoadingSessionDetail = false, selectedSessionDetail = res.value) }
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isLoadingSessionDetail = false, actionError = res.error) }
                }
            }
        }
    }

    fun closeSessionDetail() {
        sessionDetailSeq += 1L
        localState.update { it.copy(selectedSessionDetail = null, isLoadingSessionDetail = false) }
    }

    fun submitClosing(
        session: DailyCashSessionDto,
        countedCashText: String,
        discrepancyReason: String?,
        liveExpectedCash: BigDecimal? = null,
    ) {
        val sessionId = session.id ?: return setActionValidationError("Session ID is missing.")
        val counted = parseBoundedNonNegativeMoney(countedCashText)
            ?: return setActionValidationError("Enter a valid non-negative counted closing cash amount.")
        val cleanReason = discrepancyReason?.trim()?.takeIf { it.isNotEmpty() }
        if (cleanReason != null && cleanReason.length > 500) {
            setActionValidationError("Discrepancy reason must be at most 500 characters.")
            return
        }
        val expected = liveExpectedCash ?: session.expectedClosingCash
        if (expected != null && counted.compareTo(expected) != 0 && cleanReason == null) {
            setActionValidationError("A discrepancy reason is required when counted cash does not match expected cash.")
            return
        }

        val (expectedGen, storedSession) = authRepository.sessionSnapshotWithGeneration()
        val branchId = session.branchId ?: storedSession?.activeBranchId
        val key = submitClosingKeySlot.keyFor("$sessionId|${counted.toPlainString()}|$cleanReason|${session.rowVersion}")

        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            val res = cashRepository.submitClosing(
                sessionId = sessionId,
                countedClosingCash = counted,
                discrepancyReason = cleanReason,
                expectedRowVersion = session.rowVersion,
                branchId = branchId,
                idempotencyKey = key,
                expectedGeneration = expectedGen,
            )
            submitClosingKeySlot.onResult(res)
            when (res) {
                is AppResult.Success -> {
                    val statusMsg = if (res.value.status == CashSessionStatuses.CLOSED) {
                        "Day closed — cash matched."
                    } else {
                        "Closing submitted for owner approval."
                    }
                    localState.update {
                        it.copy(isSubmitting = false, actionSuccessSeq = it.actionSuccessSeq + 1L)
                    }
                    _messages.trySend(statusMsg)
                    refreshAll()
                    openSessionDetail(sessionId)
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun approveClosing(session: DailyCashSessionDto, notes: String?) {
        if (!requireOwner("approve daily cash closings")) return
        val sessionId = session.id ?: return setActionValidationError("Session ID is missing.")
        val rowVersion = session.rowVersion
            ?: return setActionValidationError("Reload the session before approving (version missing).")
        val cleanNotes = notes?.trim()?.takeIf { it.isNotEmpty() }
        if (cleanNotes != null && cleanNotes.length > 500) {
            setActionValidationError("Approval notes must be at most 500 characters.")
            return
        }
        val (expectedGen, storedSession) = authRepository.sessionSnapshotWithGeneration()
        val key = approveClosingKeySlot.keyFor("$sessionId|$cleanNotes|$rowVersion")

        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            val res = cashRepository.approveClosing(
                sessionId = sessionId,
                notes = cleanNotes,
                expectedRowVersion = rowVersion,
                branchId = session.branchId ?: storedSession?.activeBranchId,
                idempotencyKey = key,
                expectedGeneration = expectedGen,
            )
            approveClosingKeySlot.onResult(res)
            when (res) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(isSubmitting = false, actionSuccessSeq = it.actionSuccessSeq + 1L)
                    }
                    _messages.trySend("Daily cash closing approved.")
                    refreshAll()
                    openSessionDetail(sessionId)
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun rejectClosing(session: DailyCashSessionDto, reason: String) {
        if (!requireOwner("reject daily cash closings")) return
        val sessionId = session.id ?: return setActionValidationError("Session ID is missing.")
        val trimmedReason = reason.trim()
        if (trimmedReason.isEmpty() || trimmedReason.length > 500) {
            setActionValidationError("Rejection reason is required (max 500 characters).")
            return
        }
        val (expectedGen, storedSession) = authRepository.sessionSnapshotWithGeneration()
        val key = rejectClosingKeySlot.keyFor("$sessionId|$trimmedReason|${session.rowVersion}")

        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            val res = cashRepository.rejectClosing(
                sessionId = sessionId,
                reason = trimmedReason,
                expectedRowVersion = session.rowVersion,
                branchId = session.branchId ?: storedSession?.activeBranchId,
                idempotencyKey = key,
                expectedGeneration = expectedGen,
            )
            rejectClosingKeySlot.onResult(res)
            when (res) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(isSubmitting = false, actionSuccessSeq = it.actionSuccessSeq + 1L)
                    }
                    _messages.trySend("Daily cash closing rejected; session reopened for recount.")
                    refreshAll()
                    openSessionDetail(sessionId)
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun reopenSession(session: DailyCashSessionDto, reason: String) {
        if (!requireOwner("reopen closed shop days")) return
        val sessionId = session.id ?: return setActionValidationError("Session ID is missing.")
        val trimmedReason = reason.trim()
        if (trimmedReason.isEmpty() || trimmedReason.length > 500) {
            setActionValidationError("Reopen reason is required (max 500 characters).")
            return
        }
        val (expectedGen, storedSession) = authRepository.sessionSnapshotWithGeneration()
        val key = reopenSessionKeySlot.keyFor("$sessionId|$trimmedReason|${session.rowVersion}")

        viewModelScope.launch {
            localState.update { it.copy(isSubmitting = true, actionError = null) }
            val res = cashRepository.reopenSession(
                sessionId = sessionId,
                reason = trimmedReason,
                expectedRowVersion = session.rowVersion,
                branchId = session.branchId ?: storedSession?.activeBranchId,
                idempotencyKey = key,
                expectedGeneration = expectedGen,
            )
            reopenSessionKeySlot.onResult(res)
            when (res) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(isSubmitting = false, actionSuccessSeq = it.actionSuccessSeq + 1L)
                    }
                    _messages.trySend("Closed day reopened.")
                    refreshAll()
                    openSessionDetail(sessionId)
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun dismissError() {
        localState.update { it.copy(error = null) }
    }

    fun dismissActionError() {
        localState.update { it.copy(actionError = null) }
    }

    private fun requireOwner(actionDescription: String): Boolean {
        if (authRepository.session.value?.isOwner == true) return true
        localState.update {
            it.copy(
                actionError = ApiError(
                    code = "forbidden",
                    message = "Only the business owner can $actionDescription.",
                ),
            )
        }
        return false
    }

    private fun requireCanCreateTransfer(): Boolean {
        val session = authRepository.session.value
        val allowed = session?.isOwner == true ||
            session?.permissions?.contains(BackendPermissions.EXPENSES_MANAGE) == true
        if (allowed) return true
        localState.update {
            it.copy(
                actionError = ApiError(
                    code = "forbidden",
                    message = "You do not have permission to create internal transfers.",
                ),
            )
        }
        return false
    }

    private fun setActionValidationError(message: String) {
        localState.update {
            it.copy(actionError = ApiError(code = "validation_error", message = message))
        }
    }

    private data class OptionalDate(val value: String?)

    private fun parseOptionalIsoDate(raw: String?, label: String): OptionalDate? {
        val trimmed = raw?.trim().orEmpty()
        if (trimmed.isEmpty()) return OptionalDate(null)
        return runCatching { LocalDate.parse(trimmed) }.fold(
            onSuccess = { OptionalDate(it.toString()) },
            onFailure = {
                setActionValidationError("$label must use YYYY-MM-DD format.")
                null
            },
        )
    }

    private fun clearTransientSelectionAndKeys() {
        ledgerSeq += 1L
        sessionDetailSeq += 1L
        createTransferKeySlot.clear()
        reverseTransferKeySlot.clear()
        openSessionKeySlot.clear()
        submitClosingKeySlot.clear()
        approveClosingKeySlot.clear()
        rejectClosingKeySlot.clear()
        reopenSessionKeySlot.clear()
        localState.update {
            it.copy(
                selectedAccountLedger = null,
                isLoadingLedger = false,
                selectedTransfer = null,
                pendingTransferConfirmation = null,
                selectedSessionDetail = null,
                isLoadingSessionDetail = false,
                actionError = null,
            )
        }
    }
}
