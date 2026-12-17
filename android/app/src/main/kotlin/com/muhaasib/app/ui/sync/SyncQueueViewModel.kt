package com.muhaasib.app.ui.sync

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.local.OutboxOperationEntity
import com.muhaasib.app.data.offline.GlobalSyncStatus
import com.muhaasib.app.data.offline.OfflineSyncScheduler
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.repository.AuthRepository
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
import javax.inject.Inject

data class SyncQueueUiState(
    val globalStatus: GlobalSyncStatus = GlobalSyncStatus(),
    val operations: List<OutboxOperationEntity> = emptyList(),
    val isManualSyncing: Boolean = false,
    val lastError: ApiError? = null,
    val statusMessage: String? = null,
)

@OptIn(ExperimentalCoroutinesApi::class)
@HiltViewModel
class SyncQueueViewModel @Inject constructor(
    authRepository: AuthRepository,
    private val outboxRepository: OutboxRepository,
    private val offlineSyncScheduler: OfflineSyncScheduler,
) : ViewModel() {

    private val localState = MutableStateFlow(LocalSyncUiState())

    private data class LocalSyncUiState(
        val isManualSyncing: Boolean = false,
        val lastError: ApiError? = null,
        val statusMessage: String? = null,
    )

    private val globalStatusFlow = authRepository.session.flatMapLatest { session ->
        outboxRepository.observeGlobalSyncStatus(session?.activeBranchId)
    }

    val uiState: StateFlow<SyncQueueUiState> = combine(
        globalStatusFlow,
        outboxRepository.observeAllOperations(),
        localState,
    ) { global, ops, local ->
        SyncQueueUiState(
            globalStatus = global,
            operations = ops,
            isManualSyncing = local.isManualSyncing,
            lastError = local.lastError,
            statusMessage = local.statusMessage,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), SyncQueueUiState())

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
