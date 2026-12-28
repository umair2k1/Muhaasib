package com.muhaasib.app.ui.sync

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.FlagPaymentVerificationExceptionBody
import com.muhaasib.app.api.generated.models.PaymentVerificationDto
import com.muhaasib.app.api.generated.models.VerifyPaymentVerificationBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.data.local.CachedInvoiceRangeEntity
import com.muhaasib.app.data.local.OutboxOperationEntity
import com.muhaasib.app.data.offline.GlobalSyncStatus
import com.muhaasib.app.data.offline.OfflineSyncScheduler
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CashRepository
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.math.BigDecimal
import java.util.UUID
import javax.inject.Inject

data class SyncQueueUiState(
    val globalStatus: GlobalSyncStatus = GlobalSyncStatus(),
    val operations: List<OutboxOperationEntity> = emptyList(),
    val isOwner: Boolean = false,
    val remainingInvoiceNumbers: Int = 0,
    val isAllocatingRange: Boolean = false,
    val paymentVerifications: List<PaymentVerificationDto> = emptyList(),
    val pendingVerificationCount: Int = 0,
    val pendingVerificationTotal: BigDecimal = BigDecimal.ZERO,
    val settlementAccounts: List<FinancialAccountDto> = emptyList(),
    val isLoadingVerifications: Boolean = false,
    val isManualSyncing: Boolean = false,
    val lastError: ApiError? = null,
    val statusMessage: String? = null,
)

@OptIn(ExperimentalCoroutinesApi::class)
@HiltViewModel
class SyncQueueViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val outboxRepository: OutboxRepository,
    private val offlineSyncScheduler: OfflineSyncScheduler,
    private val apiProvider: MuhaasibApiProvider,
    private val cashRepository: CashRepository,
) : ViewModel() {

    private val localState = MutableStateFlow(LocalSyncUiState())
    private val pendingVerificationActionKeys = mutableMapOf<String, String>()
    private val inFlightVerificationIds = mutableSetOf<String>()

    suspend fun buildReceiptCopy(op: OutboxOperationEntity) = outboxRepository.buildReceiptCopy(op)

    private data class LocalSyncUiState(
        val isManualSyncing: Boolean = false,
        val isAllocatingRange: Boolean = false,
        val isLoadingVerifications: Boolean = false,
        val paymentVerifications: List<PaymentVerificationDto> = emptyList(),
        val pendingVerificationCount: Int = 0,
        val pendingVerificationTotal: BigDecimal = BigDecimal.ZERO,
        val settlementAccounts: List<FinancialAccountDto> = emptyList(),
        val lastError: ApiError? = null,
        val statusMessage: String? = null,
    )

    private val globalStatusFlow = authRepository.session.flatMapLatest { session ->
        outboxRepository.observeGlobalSyncStatus(session?.activeBranchId)
    }

    val uiState: StateFlow<SyncQueueUiState> = combine(
        authRepository.session,
        globalStatusFlow,
        outboxRepository.observeAllOperations(),
        outboxRepository.observeInvoiceRanges(),
        localState,
    ) { session, global, ops, ranges, local ->
        val activeBranchId = session?.activeBranchId
        val activeDeviceId = session?.deviceId
        val currentSeriesKey = outboxRepository.currentFinancialYearSeriesKey()
        val remaining = ranges
            .filter {
                (activeBranchId == null || it.branchId == activeBranchId) &&
                    (activeDeviceId == null || it.deviceId == activeDeviceId) &&
                    it.seriesKey == currentSeriesKey &&
                    it.status == "Active" &&
                    it.nextSeq <= it.rangeEnd
            }
            .sumOf { (it.rangeEnd - it.nextSeq + 1).coerceAtLeast(0) }
        SyncQueueUiState(
            globalStatus = global,
            operations = ops,
            isOwner = session?.isOwner == true,
            remainingInvoiceNumbers = remaining,
            isAllocatingRange = local.isAllocatingRange,
            paymentVerifications = local.paymentVerifications,
            pendingVerificationCount = local.pendingVerificationCount,
            pendingVerificationTotal = local.pendingVerificationTotal,
            settlementAccounts = local.settlementAccounts,
            isLoadingVerifications = local.isLoadingVerifications,
            isManualSyncing = local.isManualSyncing,
            lastError = local.lastError,
            statusMessage = local.statusMessage,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), SyncQueueUiState())

    init {
        refreshPaymentVerifications()
    }

    fun reserveInvoiceRange() {
        val branchId = authRepository.session.value?.activeBranchId
        viewModelScope.launch {
            localState.update { it.copy(isAllocatingRange = true, lastError = null) }
            when (val res = outboxRepository.refreshInvoiceRangeIfLow(branchId, forceNew = true)) {
                is AppResult.Failure -> localState.update { it.copy(isAllocatingRange = false, lastError = res.error) }
                is AppResult.Success -> {
                    val range = res.value
                    localState.update {
                        it.copy(
                            isAllocatingRange = false,
                            statusMessage = "Reserved invoice range ${range.branchCode}/${range.financialYearLabel}/${range.rangeStart.toString().padStart(6, '0')}–${range.rangeEnd.toString().padStart(6, '0')}.",
                        )
                    }
                }
            }
        }
    }

    fun refreshPaymentVerifications() {
        if (!uiState.value.globalStatus.isOnline || authRepository.session.value == null) return
        viewModelScope.launch {
            localState.update { it.copy(isLoadingVerifications = true) }
            val pvRes = safeApiCall {
                apiProvider.paymentVerificationsApi().paymentVerificationsList()
            }
            val accountsRes = cashRepository.getAccounts(headerBranchId = null)
            val eligibleAccounts = (accountsRes as? AppResult.Success)?.value
                .orEmpty()
                .filter {
                    it.isActive == true &&
                        (it.accountType == "Bank" || it.accountType == "Upi" || it.accountType == "CardClearing")
                }
            val accountsError = (accountsRes as? AppResult.Failure)?.error
            when (pvRes) {
                is AppResult.Success -> {
                    val summary = pvRes.value
                    localState.update {
                        it.copy(
                            isLoadingVerifications = false,
                            paymentVerifications = summary.items.orEmpty(),
                            pendingVerificationCount = summary.pendingCount ?: 0,
                            pendingVerificationTotal = summary.pendingTotal ?: BigDecimal.ZERO,
                            settlementAccounts = if (accountsRes is AppResult.Success) eligibleAccounts else it.settlementAccounts,
                            lastError = accountsError,
                        )
                    }
                }
                is AppResult.Failure -> {
                    localState.update {
                        it.copy(
                            isLoadingVerifications = false,
                            settlementAccounts = if (accountsRes is AppResult.Success) eligibleAccounts else it.settlementAccounts,
                            lastError = pvRes.error,
                        )
                    }
                }
            }
        }
    }

    fun verifyPayment(
        verificationId: String,
        settlementAccountId: String,
        evidence: String,
        paymentReference: String?,
    ) {
        if (!inFlightVerificationIds.add(verificationId)) return
        val normalizedRef = paymentReference?.trim()?.takeIf { it.isNotEmpty() }
        val normalizedEvidence = evidence.trim()
        val keyScope = "verify:$verificationId:$settlementAccountId:$normalizedEvidence:${normalizedRef.orEmpty()}"
        val idempotencyKey = pendingVerificationActionKeys.getOrPut(keyScope) { UUID.randomUUID().toString() }
        viewModelScope.launch {
            try {
                localState.update { it.copy(isLoadingVerifications = true, lastError = null) }
                val res = safeApiCall {
                    apiProvider.paymentVerificationsApi().paymentVerificationsVerify(
                        id = verificationId,
                        verifyPaymentVerificationBody = VerifyPaymentVerificationBody(
                            settlementAccountId = settlementAccountId,
                            evidence = normalizedEvidence,
                            paymentReference = normalizedRef,
                        ),
                        idempotencyKey = idempotencyKey,
                    )
                }
                when (res) {
                    is AppResult.Failure -> localState.update { it.copy(isLoadingVerifications = false, lastError = res.error) }
                    is AppResult.Success -> {
                        pendingVerificationActionKeys.remove(keyScope)
                        localState.update {
                            it.copy(
                                isLoadingVerifications = false,
                                statusMessage = "Payment verified and settled from CLR-PENDING.",
                            )
                        }
                        refreshPaymentVerifications()
                    }
                }
            } finally {
                inFlightVerificationIds.remove(verificationId)
            }
        }
    }

    fun flagPaymentMismatch(
        verificationId: String,
        exceptionStatus: String,
        reason: String,
        evidence: String,
        actualSettledAmount: BigDecimal?,
    ) {
        if (!inFlightVerificationIds.add(verificationId)) return
        val normalizedReason = reason.trim()
        val normalizedEvidence = evidence.trim()
        val keyScope = "flag:$verificationId:$exceptionStatus:$normalizedReason:$normalizedEvidence:${actualSettledAmount?.toPlainString().orEmpty()}"
        val idempotencyKey = pendingVerificationActionKeys.getOrPut(keyScope) { UUID.randomUUID().toString() }
        viewModelScope.launch {
            try {
                localState.update { it.copy(isLoadingVerifications = true, lastError = null) }
                val res = safeApiCall {
                    apiProvider.paymentVerificationsApi().paymentVerificationsFlagMismatch(
                        id = verificationId,
                        flagPaymentVerificationExceptionBody = FlagPaymentVerificationExceptionBody(
                            exceptionStatus = exceptionStatus,
                            reason = normalizedReason,
                            evidence = normalizedEvidence,
                            actualSettledAmount = actualSettledAmount,
                        ),
                        idempotencyKey = idempotencyKey,
                    )
                }
                when (res) {
                    is AppResult.Failure -> localState.update { it.copy(isLoadingVerifications = false, lastError = res.error) }
                    is AppResult.Success -> {
                        pendingVerificationActionKeys.remove(keyScope)
                        localState.update {
                            it.copy(
                                isLoadingVerifications = false,
                                statusMessage = "Exception raised ($exceptionStatus) for owner review.",
                            )
                        }
                        refreshPaymentVerifications()
                    }
                }
            } finally {
                inFlightVerificationIds.remove(verificationId)
            }
        }
    }

    fun syncNow() {
        if (localState.value.isManualSyncing) return
        viewModelScope.launch {
            localState.update { it.copy(isManualSyncing = true, lastError = null, statusMessage = null) }
            val result = offlineSyncScheduler.syncNow()
            localState.update {
                it.copy(
                    isManualSyncing = false,
                    statusMessage = if (result.skippedOffline) {
                        "Device is offline. Queued operations remain intact and will sync when online."
                    } else {
                        "Sync run complete: ${result.syncedCount} synced, " +
                            "${result.needsAttentionCount} needs attention, ${result.transientRetryCount} queued for retry."
                    },
                )
            }
        }
    }

    fun retryOperation(operationId: String) {
        viewModelScope.launch {
            localState.update { it.copy(lastError = null) }
            when (val res = outboxRepository.retryOperation(operationId)) {
                is AppResult.Failure -> localState.update { it.copy(lastError = res.error) }
                is AppResult.Success -> {
                    offlineSyncScheduler.scheduleImmediateSync()
                    if (uiState.value.globalStatus.isOnline) {
                        offlineSyncScheduler.syncNow()
                    }
                }
            }
        }
    }

    fun requestOwnerReview(operationId: String) {
        viewModelScope.launch {
            localState.update { it.copy(lastError = null) }
            when (val res = outboxRepository.requestOwnerReviewForOperation(operationId)) {
                is AppResult.Failure -> localState.update { it.copy(lastError = res.error) }
                is AppResult.Success -> localState.update {
                    it.copy(statusMessage = "Owner review requested (#${res.value.approvalRequestId}).")
                }
            }
        }
    }

    fun dismissError() {
        localState.update { it.copy(lastError = null) }
    }

    fun dismissStatusMessage() {
        localState.update { it.copy(statusMessage = null) }
    }
}
