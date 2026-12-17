package com.muhaasib.app.ui.inventory

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.InventoryCacheEntity
import com.muhaasib.app.data.local.ProvisionalInventoryMovementEntity
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import javax.inject.Inject

data class InventoryUiState(
    val activeBranch: BranchEntity? = null,
    val isOnline: Boolean = true,
    val isSyncing: Boolean = false,
    val searchQuery: String = "",
    val selectedCategory: String? = null,
    val categories: List<String> = emptyList(),
    val items: List<InventoryCacheEntity> = emptyList(),
    val provisionalDeltaByBranchProduct: Map<Pair<String, String>, Int> = emptyMap(),
    val provisionalMovementCount: Int = 0,
    val lastSyncedMs: Long? = null,
    val error: ApiError? = null,
)

@OptIn(ExperimentalCoroutinesApi::class)
@HiltViewModel
class InventoryViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val catalogueRepository: CatalogueAndInventoryRepository,
    private val outboxRepository: OutboxRepository,
    networkMonitor: NetworkMonitor,
) : ViewModel() {

    private val searchQuery = MutableStateFlow("")
    private val selectedCategory = MutableStateFlow<String?>(null)
    private val isSyncing = MutableStateFlow(false)
    private val error = MutableStateFlow<ApiError?>(null)

    private val activeBranchFlow = combine(
        authRepository.session,
        authRepository.observeBranches(),
    ) { session, branches ->
        AuthRepository.resolveDisplayedActiveBranch(session, branches)
    }

    private val itemsFlow = combine(activeBranchFlow, selectedCategory, searchQuery) { branch, cat, q ->
        Triple(branch, cat, q)
    }.flatMapLatest { (branch, cat, q) ->
        if (branch == null) flowOf(emptyList())
        else catalogueRepository.observeBranchInventory(branch.id, cat, q)
    }

    private val categoriesFlow = activeBranchFlow.flatMapLatest { branch ->
        if (branch == null) flowOf(emptyList())
        else catalogueRepository.observeBranchCategories(branch.id)
    }

    private val syncMetaFlow = activeBranchFlow.flatMapLatest { branch ->
        if (branch == null) flowOf(null)
        else catalogueRepository.observeInventorySync(branch.id)
    }

    private val provisionalFlow = activeBranchFlow.flatMapLatest { branch ->
        if (branch == null) flowOf(emptyList())
        else outboxRepository.observeProvisionalMovements(branch.id)
    }

    val uiState: StateFlow<InventoryUiState> = combine(
        activeBranchFlow,
        networkMonitor.isOnline,
        isSyncing,
        searchQuery,
        selectedCategory,
        categoriesFlow,
        itemsFlow,
        syncMetaFlow,
        provisionalFlow,
        error,
    ) { values ->
        @Suppress("UNCHECKED_CAST")
        val branch = values[0] as BranchEntity?
        val online = values[1] as Boolean
        val syncing = values[2] as Boolean
        val query = values[3] as String
        val category = values[4] as String?
        @Suppress("UNCHECKED_CAST")
        val categories = values[5] as List<String>
        @Suppress("UNCHECKED_CAST")
        val items = values[6] as List<InventoryCacheEntity>
        val syncMeta = values[7] as com.muhaasib.app.data.local.SyncMetadataEntity?
        @Suppress("UNCHECKED_CAST")
        val provisional = values[8] as List<ProvisionalInventoryMovementEntity>
        val apiErr = values[9] as ApiError?

        val deltaByBranchProduct = provisional.groupBy { it.branchId to it.productId }
            .mapValues { (_, list) -> list.sumOf { it.qtyDelta } }

        InventoryUiState(
            activeBranch = branch,
            isOnline = online,
            isSyncing = syncing,
            searchQuery = query,
            selectedCategory = category,
            categories = categories,
            items = items,
            provisionalDeltaByBranchProduct = deltaByBranchProduct,
            provisionalMovementCount = provisional.size,
            lastSyncedMs = syncMeta?.lastSyncedAtEpochMs,
            error = apiErr,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), InventoryUiState())

    init {
        viewModelScope.launch {
            activeBranchFlow.collect { branch ->
                if (branch != null) {
                    syncBranch(branch.id)
                }
            }
        }
    }

    fun onSearchQueryChanged(query: String) {
        searchQuery.value = query
    }

    fun onCategorySelected(category: String?) {
        selectedCategory.value = category
    }

    fun sync() {
        val branchId = uiState.value.activeBranch?.id ?: return
        viewModelScope.launch { syncBranch(branchId) }
    }

    private suspend fun syncBranch(branchId: String) {
        isSyncing.value = true
        error.value = null
        when (val res = catalogueRepository.syncBranchInventory(branchId)) {
            is AppResult.Success -> isSyncing.value = false
            is AppResult.Failure -> {
                isSyncing.value = false
                error.value = res.error
            }
        }
    }

    fun dismissError() {
        error.value = null
    }
}
