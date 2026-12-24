package com.muhaasib.app.ui.approvals

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.ApprovalsRepository
import com.muhaasib.app.data.repository.AuthRepository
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
import javax.inject.Inject

enum class ApprovalFilterTab(val decisionParam: String?) {
    PENDING(ApprovalDecisions.PENDING),
    APPROVED(ApprovalDecisions.APPROVED),
    REJECTED(ApprovalDecisions.REJECTED),
    CANCELLED(ApprovalDecisions.CANCELLED),
    ALL(null),
}

enum class ApprovalEvent {
    APPROVED,
    REJECTED,
}

data class ApprovalsUiState(
    val session: StoredSession? = null,
    val activeBranch: BranchEntity? = null,
    val selectedFilter: ApprovalFilterTab = ApprovalFilterTab.PENDING,
    val selectedOperationType: String? = null,
    val branchScoped: Boolean = false,
    val items: List<ApprovalRequestDto> = emptyList(),
    val totalCount: Int = 0,
    val pendingCount: Int = 0,
    val page: Int = 1,
    val pageSize: Int = ApprovalsRepository.DEFAULT_PAGE_SIZE,
    val selectedDetail: ApprovalRequestDto? = null,
    val isLoading: Boolean = false,
    val isLoadingMore: Boolean = false,
    val isLoadingDetail: Boolean = false,
    val decidingIds: Set<String> = emptySet(),
    val error: ApiError? = null,
    val actionError: ApiError? = null,
) {
    val isOwner: Boolean get() = session?.isOwner == true
    val hasMore: Boolean get() = items.size < totalCount
    val isSubmitting: Boolean get() = decidingIds.isNotEmpty()
}

@HiltViewModel
class ApprovalsViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val approvalsRepository: ApprovalsRepository,
) : ViewModel() {

    private data class LocalApprovalsState(
        val selectedFilter: ApprovalFilterTab = ApprovalFilterTab.PENDING,
        val selectedOperationType: String? = null,
        val branchScoped: Boolean = false,
        val items: List<ApprovalRequestDto> = emptyList(),
        val totalCount: Int = 0,
        val pendingCount: Int = 0,
        val page: Int = 1,
        val selectedDetail: ApprovalRequestDto? = null,
        val isLoading: Boolean = false,
        val isLoadingMore: Boolean = false,
        val isLoadingDetail: Boolean = false,
        val decidingIds: Set<String> = emptySet(),
        val error: ApiError? = null,
        val actionError: ApiError? = null,
    )

    private val local = MutableStateFlow(LocalApprovalsState())
    private val _events = Channel<ApprovalEvent>(Channel.BUFFERED)
    val events = _events.receiveAsFlow()

    @Volatile
    private var listRequestSeq: Long = 0L

    @Volatile
    private var badgeRequestSeq: Long = 0L

    @Volatile
    private var detailRequestSeq: Long = 0L

    val uiState: StateFlow<ApprovalsUiState> = combine(
        authRepository.session,
        authRepository.observeBranches(),
        local,
    ) { session, branches, l ->
        val activeBranch = AuthRepository.resolveDisplayedActiveBranch(session, branches)
        ApprovalsUiState(
            session = session,
            activeBranch = activeBranch,
            selectedFilter = l.selectedFilter,
            selectedOperationType = l.selectedOperationType,
            branchScoped = l.branchScoped,
            items = l.items,
            totalCount = l.totalCount,
            pendingCount = l.pendingCount,
            page = l.page,
            selectedDetail = l.selectedDetail,
            isLoading = l.isLoading,
            isLoadingMore = l.isLoadingMore,
            isLoadingDetail = l.isLoadingDetail,
            decidingIds = l.decidingIds,
            error = l.error,
            actionError = l.actionError,
        )
    }.stateIn(
        scope = viewModelScope,
        started = SharingStarted.Eagerly,
        initialValue = ApprovalsUiState(session = authRepository.session.value),
    )

    init {
        viewModelScope.launch {
            // Observe sessionGeneration alongside session so refresh() never captures the old
            // generation when saveNewSession publishes _sessionFlow before incrementing generation.
            combine(
                authRepository.session,
                authRepository.sessionGeneration,
            ) { session, generation ->
                Triple(session?.userId to session?.tenantId, session?.isOwner == true, generation)
            }
                .distinctUntilChanged()
                .collect { (_, isOwner, _) ->
                    listRequestSeq += 1
                    badgeRequestSeq += 1
                    detailRequestSeq += 1
                    local.value = LocalApprovalsState()
                    if (isOwner) {
                        refresh()
                    }
                }
        }
    }

    fun selectFilter(filter: ApprovalFilterTab) {
        if (local.value.selectedFilter == filter) return
        local.update { it.copy(selectedFilter = filter, error = null) }
        refresh()
    }

    fun selectOperationType(operationType: String?) {
        val normalized = operationType?.trim()?.takeIf { it.isNotEmpty() }
        if (local.value.selectedOperationType == normalized) return
        local.update { it.copy(selectedOperationType = normalized, error = null) }
        refresh()
    }

    fun setBranchScoped(scoped: Boolean) {
        if (local.value.branchScoped == scoped) return
        local.update { it.copy(branchScoped = scoped, error = null) }
        refresh()
    }

    fun refresh() {
        val (gen, session) = currentOwnerSession() ?: return
        val filter = local.value.selectedFilter
        val opType = local.value.selectedOperationType
        val branchId = if (local.value.branchScoped) uiState.value.activeBranch?.id ?: session.activeBranchId else null
        val seq = ++listRequestSeq

        local.update { it.copy(isLoading = true, isLoadingMore = false, error = null) }
        viewModelScope.launch {
            val result = approvalsRepository.listRequests(
                decision = filter.decisionParam,
                operationType = opType,
                branchId = branchId,
                page = 1,
                pageSize = ApprovalsRepository.DEFAULT_PAGE_SIZE,
                expectedGeneration = gen,
            )
            if (!isCurrentGeneration(gen) || seq != listRequestSeq) return@launch
            when (result) {
                is AppResult.Success -> {
                    val page = result.value
                    val loaded = page.items.orEmpty()
                    val total = page.totalCount ?: loaded.size
                    val isUnfilteredPending = filter == ApprovalFilterTab.PENDING && opType == null && branchId == null
                    local.update {
                        it.copy(
                            items = loaded,
                            totalCount = total,
                            pendingCount = if (isUnfilteredPending) total else it.pendingCount,
                            page = 1,
                            isLoading = false,
                            error = null,
                        )
                    }
                    if (!isUnfilteredPending) {
                        refreshPendingCountInternal(gen)
                    }
                }
                is AppResult.Failure -> {
                    local.update { it.copy(isLoading = false, error = result.error) }
                }
            }
        }
    }

    fun loadMore() {
        val (gen, session) = currentOwnerSession() ?: return
        val state = local.value
        if (state.isLoading || state.isLoadingMore || state.items.size >= state.totalCount) return
        val nextPage = state.page + 1
        val filter = state.selectedFilter
        val opType = state.selectedOperationType
        val branchId = if (state.branchScoped) uiState.value.activeBranch?.id ?: session.activeBranchId else null
        val seq = listRequestSeq

        local.update { it.copy(isLoadingMore = true, error = null) }
        viewModelScope.launch {
            val result = approvalsRepository.listRequests(
                decision = filter.decisionParam,
                operationType = opType,
                branchId = branchId,
                page = nextPage,
                pageSize = ApprovalsRepository.DEFAULT_PAGE_SIZE,
                expectedGeneration = gen,
            )
            if (!isCurrentGeneration(gen) || seq != listRequestSeq) return@launch
            when (result) {
                is AppResult.Success -> {
                    val page = result.value
                    val newItems = page.items.orEmpty()
                    local.update { current ->
                        val existingIds = current.items.mapNotNull { it.id }.toSet()
                        val merged = current.items + newItems.filter { it.id == null || it.id !in existingIds }
                        current.copy(
                            items = merged,
                            totalCount = page.totalCount ?: merged.size,
                            page = nextPage,
                            isLoadingMore = false,
                            error = null,
                        )
                    }
                }
                is AppResult.Failure -> {
                    local.update { it.copy(isLoadingMore = false, error = result.error) }
                }
            }
        }
    }

    fun refreshPendingCount() {
        val (gen, _) = currentOwnerSession() ?: return
        viewModelScope.launch {
            refreshPendingCountInternal(gen)
        }
    }

    private suspend fun refreshPendingCountInternal(expectedGeneration: Long) {
        val seq = ++badgeRequestSeq
        val result = approvalsRepository.getPendingCount(expectedGeneration = expectedGeneration)
        if (!isCurrentGeneration(expectedGeneration) || seq != badgeRequestSeq) return
        if (result is AppResult.Success) {
            local.update { it.copy(pendingCount = result.value) }
        }
    }

    fun openDetail(item: ApprovalRequestDto) {
        val (gen, _) = currentOwnerSession() ?: return
        local.update { it.copy(selectedDetail = item, actionError = null, isLoadingDetail = false) }
        val id = item.id?.takeIf { it.isNotBlank() } ?: return
        val seq = ++detailRequestSeq
        local.update { it.copy(isLoadingDetail = true) }
        viewModelScope.launch {
            val result = approvalsRepository.getRequestById(id, expectedGeneration = gen)
            if (!isCurrentGeneration(gen) || seq != detailRequestSeq) return@launch
            if (local.value.selectedDetail?.id != id) return@launch
            when (result) {
                is AppResult.Success -> local.update { it.copy(selectedDetail = result.value, isLoadingDetail = false) }
                is AppResult.Failure -> local.update { it.copy(isLoadingDetail = false, actionError = result.error) }
            }
        }
    }

    fun closeDetail() {
        detailRequestSeq += 1
        local.update { it.copy(selectedDetail = null, isLoadingDetail = false, actionError = null) }
    }

    fun approve(item: ApprovalRequestDto, comment: String? = null) {
        decide(item = item, approve = true, comment = comment)
    }

    fun reject(item: ApprovalRequestDto, comment: String? = null) {
        decide(item = item, approve = false, comment = comment)
    }

    private fun decide(item: ApprovalRequestDto, approve: Boolean, comment: String?) {
        val (gen, _) = currentOwnerSession() ?: return
        val id = item.id?.takeIf { it.isNotBlank() } ?: return
        if (id in local.value.decidingIds) return

        local.update { it.copy(decidingIds = it.decidingIds + id, actionError = null) }
        viewModelScope.launch {
            val result = if (approve) {
                approvalsRepository.approve(
                    id = id,
                    comment = comment,
                    expectedRowVersion = item.rowVersion,
                    expectedGeneration = gen,
                )
            } else {
                approvalsRepository.reject(
                    id = id,
                    comment = comment,
                    expectedRowVersion = item.rowVersion,
                    expectedGeneration = gen,
                )
            }
            if (!isCurrentGeneration(gen)) return@launch

            when (result) {
                is AppResult.Success -> {
                    val updated = result.value
                    local.update { current ->
                        val nextDetail = if (current.selectedDetail?.id == id) null else current.selectedDetail
                        current.copy(
                            decidingIds = current.decidingIds - id,
                            selectedDetail = nextDetail,
                            actionError = null,
                            items = if (current.selectedFilter == ApprovalFilterTab.PENDING) {
                                current.items.filterNot { it.id == id }
                            } else {
                                current.items.map { if (it.id == id) updated else it }
                            },
                        )
                    }
                    _events.trySend(if (approve) ApprovalEvent.APPROVED else ApprovalEvent.REJECTED)
                    refresh()
                }
                is AppResult.Failure -> {
                    local.update { it.copy(decidingIds = it.decidingIds - id, actionError = result.error) }
                    if (result.error.isStaleApprovalConflict()) {
                        refresh()
                    }
                }
            }
        }
    }

    fun dismissError() {
        local.update { it.copy(error = null) }
    }

    fun dismissActionError() {
        local.update { it.copy(actionError = null) }
    }

    private fun currentOwnerSession(): Pair<Long, StoredSession>? {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null || !session.isOwner) return null
        return gen to session
    }

    private fun isCurrentGeneration(expectedGeneration: Long): Boolean {
        val (currentGen, session) = authRepository.sessionSnapshotWithGeneration()
        return currentGen == expectedGeneration && session?.isOwner == true
    }

    private fun ApiError.isStaleApprovalConflict(): Boolean =
        httpStatus == 409 || code == "approval_stale_state" || code == "approval_not_pending"
}
