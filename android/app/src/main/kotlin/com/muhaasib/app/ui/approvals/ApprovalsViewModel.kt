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

private data class ApprovalListQuery(
    val decision: String?,
    val operationType: String?,
    val branchId: String?,
)

data class ApprovalsUiState(
    val session: StoredSession? = null,
    val activeBranch: BranchEntity? = null,
    val selectedFilter: ApprovalFilterTab = ApprovalFilterTab.PENDING,
    val selectedOperationType: String? = null,
    val branchScoped: Boolean = false,
    val items: List<ApprovalRequestDto> = emptyList(),
    val totalCount: Int = 0,
    val pendingCount: Int = 0,
    val pendingCountStale: Boolean = false,
    val page: Int = 1,
    val pageSize: Int = ApprovalsRepository.DEFAULT_PAGE_SIZE,
    val selectedDetail: ApprovalRequestDto? = null,
    val isLoading: Boolean = false,
    val isLoadingMore: Boolean = false,
    val isLoadingDetail: Boolean = false,
    val detailReloadRequired: Boolean = false,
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
        val loadedQuery: ApprovalListQuery? = null,
        val items: List<ApprovalRequestDto> = emptyList(),
        val totalCount: Int = 0,
        val pendingCount: Int = 0,
        val pendingCountStale: Boolean = false,
        val page: Int = 1,
        val selectedDetail: ApprovalRequestDto? = null,
        val isLoading: Boolean = false,
        val isLoadingMore: Boolean = false,
        val isLoadingDetail: Boolean = false,
        val detailReloadRequired: Boolean = false,
        val decidingIds: Set<String> = emptySet(),
        val error: ApiError? = null,
        val actionError: ApiError? = null,
    )

    private val local = MutableStateFlow(LocalApprovalsState())
    private val _events = Channel<ApprovalEvent>(Channel.BUFFERED)
    val events = _events.receiveAsFlow()

    @Volatile
    private var listRequestSeq: Long = 0L

    // Single monotonic sequence shared by both unfiltered Pending list refreshes and
    // standalone badge count fetches so an older response can never overwrite a newer count.
    @Volatile
    private var pendingCountRequestSeq: Long = 0L

    @Volatile
    private var lastAppliedPendingCountSeq: Long = 0L

    @Volatile
    private var detailRequestSeq: Long = 0L

    private sealed interface BranchOverride {
        data object UseObserved : BranchOverride
        data class Explicit(val branchId: String?) : BranchOverride
    }

    private var lastIdentityKey: Triple<Pair<String?, String?>, Boolean, Long>? = null
    private var lastEffectiveBranchId: String? = null
    private var hasObservedBranch: Boolean = false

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
            pendingCountStale = l.pendingCountStale,
            page = l.page,
            selectedDetail = l.selectedDetail,
            isLoading = l.isLoading,
            isLoadingMore = l.isLoadingMore,
            isLoadingDetail = l.isLoadingDetail,
            detailReloadRequired = l.detailReloadRequired,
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
            // Observe sessionGeneration and branches alongside session so:
            // 1) refresh() never captures a stale generation during saveNewSession
            // 2) branch changes while branchScoped is true invalidate and reload page 1
            combine(
                authRepository.session,
                authRepository.sessionGeneration,
                authRepository.observeBranches(),
            ) { session, generation, branches ->
                val identityKey = Triple(session?.userId to session?.tenantId, session?.isOwner == true, generation)
                val effectiveBranchId = AuthRepository.resolveDisplayedActiveBranch(session, branches)?.id
                    ?: session?.activeBranchId
                identityKey to effectiveBranchId
            }
                .distinctUntilChanged()
                .collect { (identityKey, effectiveBranchId) ->
                    val (_, isOwner, _) = identityKey
                    val identityChanged = identityKey != lastIdentityKey
                    val branchChanged = effectiveBranchId != lastEffectiveBranchId
                    lastIdentityKey = identityKey
                    lastEffectiveBranchId = effectiveBranchId
                    hasObservedBranch = true

                    if (identityChanged) {
                        listRequestSeq += 1
                        pendingCountRequestSeq += 1
                        lastAppliedPendingCountSeq = 0L
                        detailRequestSeq += 1
                        local.value = LocalApprovalsState()
                        if (isOwner) {
                            refreshInternal(BranchOverride.Explicit(effectiveBranchId))
                        }
                    } else if (branchChanged && isOwner && local.value.branchScoped) {
                        resetPaginationForQueryChange()
                        refreshInternal(BranchOverride.Explicit(effectiveBranchId))
                    }
                }
        }
    }

    fun selectFilter(filter: ApprovalFilterTab) {
        if (local.value.selectedFilter == filter) return
        local.update { it.copy(selectedFilter = filter, error = null) }
        resetPaginationForQueryChange()
        refresh()
    }

    fun selectOperationType(operationType: String?) {
        val normalized = operationType?.trim()?.takeIf { it.isNotEmpty() }
        if (local.value.selectedOperationType == normalized) return
        local.update { it.copy(selectedOperationType = normalized, error = null) }
        resetPaginationForQueryChange()
        refresh()
    }

    fun setBranchScoped(scoped: Boolean) {
        if (local.value.branchScoped == scoped) return
        local.update { it.copy(branchScoped = scoped, error = null) }
        resetPaginationForQueryChange()
        refresh()
    }

    private fun resetPaginationForQueryChange() {
        listRequestSeq += 1
        local.update {
            it.copy(
                loadedQuery = null,
                items = emptyList(),
                totalCount = 0,
                page = 1,
                isLoadingMore = false,
            )
        }
    }

    private fun buildCurrentQuery(
        session: StoredSession,
        branchOverride: BranchOverride = BranchOverride.UseObserved,
    ): ApprovalListQuery {
        val state = local.value
        val branchId = if (state.branchScoped) {
            when (branchOverride) {
                is BranchOverride.Explicit -> branchOverride.branchId
                BranchOverride.UseObserved -> if (hasObservedBranch) {
                    lastEffectiveBranchId
                } else {
                    uiState.value.activeBranch?.id ?: session.activeBranchId
                }
            }
        } else {
            null
        }
        return ApprovalListQuery(
            decision = state.selectedFilter.decisionParam,
            operationType = state.selectedOperationType,
            branchId = branchId,
        )
    }

    fun refresh() {
        refreshInternal(BranchOverride.UseObserved)
    }

    @androidx.annotation.VisibleForTesting
    internal fun refreshWithObservedBranch(branchId: String?) {
        refreshInternal(BranchOverride.Explicit(branchId))
    }

    private fun refreshInternal(branchOverride: BranchOverride) {
        val (gen, session) = currentOwnerSession() ?: return
        val query = buildCurrentQuery(session, branchOverride = branchOverride)
        val seq = ++listRequestSeq
        val isUnfilteredPending = query.decision == ApprovalDecisions.PENDING &&
            query.operationType == null &&
            query.branchId == null
        val listCountSeq = if (isUnfilteredPending) ++pendingCountRequestSeq else null

        // Preserve existing rows only when retrying the same query.
        local.update { current ->
            val sameQuery = current.loadedQuery == query
            current.copy(
                items = if (sameQuery) current.items else emptyList(),
                totalCount = if (sameQuery) current.totalCount else 0,
                page = if (sameQuery) current.page else 1,
                isLoading = true,
                isLoadingMore = false,
                error = null,
            )
        }

        // Refresh owner-wide pending badge independently when viewing a filtered list so a failed
        // filtered query never suppresses badge updates.
        if (!isUnfilteredPending) {
            viewModelScope.launch {
                refreshPendingCountInternal(gen)
            }
        }

        viewModelScope.launch {
            val result = approvalsRepository.listRequests(
                decision = query.decision,
                operationType = query.operationType,
                branchId = query.branchId,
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
                    val shouldUpdatePending = isUnfilteredPending &&
                        listCountSeq != null &&
                        listCountSeq >= lastAppliedPendingCountSeq
                    if (shouldUpdatePending) {
                        lastAppliedPendingCountSeq = listCountSeq
                    }
                    local.update {
                        it.copy(
                            loadedQuery = query,
                            items = loaded,
                            totalCount = total,
                            pendingCount = if (shouldUpdatePending) total else it.pendingCount,
                            pendingCountStale = if (shouldUpdatePending) false else it.pendingCountStale,
                            page = 1,
                            isLoading = false,
                            error = null,
                        )
                    }
                }
                is AppResult.Failure -> {
                    local.update {
                        it.copy(
                            isLoading = false,
                            pendingCountStale = if (isUnfilteredPending) true else it.pendingCountStale,
                            error = result.error,
                        )
                    }
                }
            }
        }
    }

    fun loadMore() {
        val (gen, session) = currentOwnerSession() ?: return
        val state = local.value
        val query = buildCurrentQuery(session)
        // Refuse to paginate unless page 1 of the active query has succeeded.
        if (state.loadedQuery != query || state.isLoading || state.isLoadingMore || state.items.size >= state.totalCount) return
        val nextPage = state.page + 1
        val seq = listRequestSeq

        local.update { it.copy(isLoadingMore = true, error = null) }
        viewModelScope.launch {
            val result = approvalsRepository.listRequests(
                decision = query.decision,
                operationType = query.operationType,
                branchId = query.branchId,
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
                        if (current.loadedQuery != query) return@update current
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
        val seq = ++pendingCountRequestSeq
        val result = approvalsRepository.getPendingCount(expectedGeneration = expectedGeneration)
        if (!isCurrentGeneration(expectedGeneration) || seq < lastAppliedPendingCountSeq) return
        when (result) {
            is AppResult.Success -> {
                lastAppliedPendingCountSeq = seq
                local.update { it.copy(pendingCount = result.value, pendingCountStale = false) }
            }
            is AppResult.Failure -> {
                if (seq == pendingCountRequestSeq) {
                    local.update { it.copy(pendingCountStale = true) }
                }
            }
        }
    }

    fun retrySelectedDetailReload() {
        val (gen, _) = currentOwnerSession() ?: return
        val id = local.value.selectedDetail?.id?.takeIf { it.isNotBlank() } ?: return
        if (local.value.isLoadingDetail) return
        reloadDetailPreservingError(id, gen)
    }

    private fun reloadDetailPreservingError(id: String, expectedGeneration: Long) {
        val seq = ++detailRequestSeq
        local.update { it.copy(isLoadingDetail = true, detailReloadRequired = true) }
        viewModelScope.launch {
            val result = approvalsRepository.getRequestById(id, expectedGeneration = expectedGeneration)
            if (!isCurrentGeneration(expectedGeneration) || seq != detailRequestSeq) return@launch
            if (local.value.selectedDetail?.id != id) return@launch
            when (result) {
                is AppResult.Success -> local.update {
                    it.copy(
                        selectedDetail = result.value,
                        isLoadingDetail = false,
                        detailReloadRequired = false,
                    )
                }
                is AppResult.Failure -> local.update {
                    it.copy(
                        isLoadingDetail = false,
                        detailReloadRequired = true,
                    )
                }
            }
        }
    }

    fun openDetail(item: ApprovalRequestDto) {
        val (gen, _) = currentOwnerSession() ?: return
        local.update {
            it.copy(
                selectedDetail = item,
                actionError = null,
                isLoadingDetail = false,
                detailReloadRequired = false,
            )
        }
        val id = item.id?.takeIf { it.isNotBlank() } ?: return
        val seq = ++detailRequestSeq
        local.update { it.copy(isLoadingDetail = true) }
        viewModelScope.launch {
            val result = approvalsRepository.getRequestById(id, expectedGeneration = gen)
            if (!isCurrentGeneration(gen) || seq != detailRequestSeq) return@launch
            if (local.value.selectedDetail?.id != id) return@launch
            when (result) {
                is AppResult.Success -> local.update {
                    it.copy(
                        selectedDetail = result.value,
                        isLoadingDetail = false,
                        detailReloadRequired = false,
                    )
                }
                is AppResult.Failure -> local.update {
                    it.copy(
                        isLoadingDetail = false,
                        detailReloadRequired = true,
                        actionError = result.error,
                    )
                }
            }
        }
    }

    fun closeDetail() {
        detailRequestSeq += 1
        local.update {
            it.copy(
                selectedDetail = null,
                isLoadingDetail = false,
                detailReloadRequired = false,
                actionError = null,
            )
        }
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
        val snapshot = local.value
        if (id in snapshot.decidingIds) return
        // Block stale retries while the open detail is still reloading or failed to reload.
        if (snapshot.selectedDetail?.id == id && (snapshot.isLoadingDetail || snapshot.detailReloadRequired)) return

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
                            detailReloadRequired = if (nextDetail == null) false else current.detailReloadRequired,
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
                    val stale = result.error.isStaleApprovalConflict()
                    val shouldReloadDetail = stale && local.value.selectedDetail?.id == id
                    local.update {
                        it.copy(
                            decidingIds = it.decidingIds - id,
                            detailReloadRequired = if (shouldReloadDetail) true else it.detailReloadRequired,
                            actionError = result.error,
                        )
                    }
                    if (stale) {
                        if (shouldReloadDetail) {
                            reloadDetailPreservingError(id, gen)
                        }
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
