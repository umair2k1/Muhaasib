package com.muhaasib.app.ui.liabilities

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.LiabilitiesRepository
import com.muhaasib.app.data.repository.LiabilityAdminDto
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.math.BigDecimal
import java.util.UUID
import javax.inject.Inject

sealed interface LiabilitiesEvent {
    data object LiabilityCreated : LiabilitiesEvent
    data object LiabilityUpdated : LiabilitiesEvent
    data object RepaymentRecorded : LiabilitiesEvent
}

data class LiabilitiesUiState(
    val isOwner: Boolean = false,
    val isLoadingList: Boolean = false,
    val isLoadingDetail: Boolean = false,
    val isSubmitting: Boolean = false,
    val activeBranchId: String? = null,
    val page: Int = 1,
    val pageSize: Int = 50,
    val totalCount: Int = 0,
    val items: List<LiabilityAdminDto> = emptyList(),
    val selectedLiability: LiabilityAdminDto? = null,
    val paymentAccounts: List<FinancialAccountDto> = emptyList(),
    val listError: ApiError? = null,
    val actionError: ApiError? = null,
) {
    val hasMore: Boolean get() = page * pageSize < totalCount
}

@HiltViewModel
class LiabilitiesViewModel @Inject constructor(
    private val liabilitiesRepo: LiabilitiesRepository,
    private val authRepo: AuthRepository,
) : ViewModel() {

    private val _uiState = MutableStateFlow(LiabilitiesUiState())
    val uiState: StateFlow<LiabilitiesUiState> = _uiState.asStateFlow()

    private val _events = Channel<LiabilitiesEvent>(Channel.BUFFERED)
    val events: Flow<LiabilitiesEvent> = _events.receiveAsFlow()

    private var pendingCreateKey: String? = null
    private var pendingCreateFingerprint: String? = null
    private var pendingRepaymentKey: String? = null
    private var pendingRepaymentFingerprint: String? = null

    init {
        val session = authRepo.sessionSnapshotWithGeneration().second
        val isOwner = session?.isOwner == true
        _uiState.update { it.copy(isOwner = isOwner, activeBranchId = session?.activeBranchId) }
        if (isOwner) {
            loadLiabilities(page = 1)
            loadPaymentAccounts()
        }
    }

    fun refresh() {
        loadLiabilities(page = _uiState.value.page)
        loadPaymentAccounts()
        _uiState.value.selectedLiability?.id?.let { openDetail(it) }
    }

    fun loadLiabilities(page: Int = 1) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true) {
            _uiState.update { it.copy(isOwner = false) }
            return
        }
        val safePage = page.coerceAtLeast(1)
        _uiState.update {
            it.copy(isLoadingList = true, listError = null, page = safePage, activeBranchId = session.activeBranchId)
        }
        viewModelScope.launch {
            when (
                val res = liabilitiesRepo.listLiabilities(
                    page = safePage,
                    pageSize = _uiState.value.pageSize,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    _uiState.update {
                        it.copy(
                            isLoadingList = false,
                            items = res.value.items,
                            totalCount = res.value.totalCount,
                            page = res.value.page,
                            pageSize = res.value.pageSize,
                            listError = null,
                        )
                    }
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isLoadingList = false, listError = res.error) }
                }
            }
        }
    }

    fun openDetail(id: String) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true) return
        _uiState.update { it.copy(isLoadingDetail = true, actionError = null) }
        viewModelScope.launch {
            when (val res = liabilitiesRepo.getLiabilityById(id, expectedGeneration = gen)) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isLoadingDetail = false, selectedLiability = res.value) }
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isLoadingDetail = false, actionError = res.error) }
                }
            }
        }
    }

    fun closeDetail() = _uiState.update { it.copy(selectedLiability = null) }

    fun loadPaymentAccounts() {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true) return
        viewModelScope.launch {
            when (val res = liabilitiesRepo.loadPaymentAccounts(branchId = session.activeBranchId, expectedGeneration = gen)) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(paymentAccounts = res.value, activeBranchId = session.activeBranchId) }
                }
                is AppResult.Failure -> Unit
            }
        }
    }

    fun createLiability(
        title: String,
        type: String,
        lenderName: String?,
        totalPrincipal: BigDecimal,
        dueDate: String?,
        notes: String?,
        onSuccess: () -> Unit = {},
    ) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isSubmitting) return
        val fingerprint = listOf(title, type, lenderName, totalPrincipal.toPlainString(), dueDate, notes)
            .joinToString("|") { it?.trim().orEmpty() }
        val key = if (pendingCreateFingerprint == fingerprint && pendingCreateKey != null) {
            pendingCreateKey!!
        } else {
            UUID.randomUUID().toString().also {
                pendingCreateFingerprint = fingerprint
                pendingCreateKey = it
            }
        }
        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = liabilitiesRepo.createLiability(
                    title = title,
                    type = type,
                    lenderName = lenderName,
                    totalPrincipal = totalPrincipal,
                    dueDate = dueDate,
                    notes = notes,
                    idempotencyKey = key,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    pendingCreateKey = null
                    pendingCreateFingerprint = null
                    _uiState.update { it.copy(isSubmitting = false, actionError = null) }
                    _events.trySend(LiabilitiesEvent.LiabilityCreated)
                    onSuccess()
                    loadLiabilities(page = 1)
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    if (res.error.isDefinitivePreCommitRejection()) {
                        pendingCreateKey = null
                        pendingCreateFingerprint = null
                    }
                    _uiState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun updateLiability(
        id: String,
        title: String,
        lenderName: String?,
        dueDate: String?,
        status: String?,
        notes: String?,
        onSuccess: () -> Unit = {},
    ) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isSubmitting) return
        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = liabilitiesRepo.updateLiability(
                    id = id,
                    title = title,
                    lenderName = lenderName,
                    dueDate = dueDate,
                    status = status,
                    notes = notes,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isSubmitting = false, actionError = null) }
                    _events.trySend(LiabilitiesEvent.LiabilityUpdated)
                    onSuccess()
                    loadLiabilities(page = _uiState.value.page)
                    openDetail(id)
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun recordRepayment(
        liabilityId: String,
        amount: BigDecimal,
        paymentMode: String,
        paymentDate: String,
        notes: String?,
        paymentAccountId: String?,
        onSuccess: () -> Unit = {},
    ) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isSubmitting) return
        val fingerprint = listOf(liabilityId, amount.toPlainString(), paymentMode, paymentDate, notes, paymentAccountId)
            .joinToString("|") { it?.trim().orEmpty() }
        val key = if (pendingRepaymentFingerprint == fingerprint && pendingRepaymentKey != null) {
            pendingRepaymentKey!!
        } else {
            UUID.randomUUID().toString().also {
                pendingRepaymentFingerprint = fingerprint
                pendingRepaymentKey = it
            }
        }
        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = liabilitiesRepo.recordRepayment(
                    liabilityId = liabilityId,
                    amount = amount,
                    paymentMode = paymentMode,
                    paymentDate = paymentDate,
                    notes = notes,
                    paymentAccountId = paymentAccountId,
                    idempotencyKey = key,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    pendingRepaymentKey = null
                    pendingRepaymentFingerprint = null
                    _uiState.update { it.copy(isSubmitting = false, actionError = null) }
                    _events.trySend(LiabilitiesEvent.RepaymentRecorded)
                    onSuccess()
                    loadLiabilities(page = _uiState.value.page)
                    openDetail(liabilityId)
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    if (res.error.isDefinitivePreCommitRejection()) {
                        pendingRepaymentKey = null
                        pendingRepaymentFingerprint = null
                    }
                    _uiState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun dismissListError() = _uiState.update { it.copy(listError = null) }
    fun dismissActionError() = _uiState.update { it.copy(actionError = null) }

    private fun isCurrentSession(expectedGen: Long): Boolean {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        return gen == expectedGen && session?.isOwner == true
    }
}
