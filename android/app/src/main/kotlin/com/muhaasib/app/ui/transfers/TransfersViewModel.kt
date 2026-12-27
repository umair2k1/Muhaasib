package com.muhaasib.app.ui.transfers

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.InventoryTransferDetailDto
import com.muhaasib.app.api.generated.models.InventoryTransferDto
import com.muhaasib.app.api.generated.models.ReceiveTransferRequest
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.uom.QuantityUtils
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.InventoryCacheEntity
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.TransferDirections
import com.muhaasib.app.data.repository.TransferStatuses
import com.muhaasib.app.data.repository.TransfersRepository
import com.muhaasib.app.data.repository.parseTransferImeis
import com.muhaasib.app.ui.navigation.BackendPermissions
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.util.UUID
import javax.inject.Inject

enum class TransferEvent {
    CREATED_DRAFT,
    CREATED_DISPATCHED,
    DISPATCHED,
    RECEIVED,
    DISCREPANCY_CLOSED,
}

enum class ImeiOutcome {
    UNASSIGNED,
    RECEIVED,
    DAMAGED,
    SHORT,
}

data class CreateTransferDraft(
    val sourceBranchId: String,
    val toBranchId: String? = null,
    val productId: String? = null,
    val productVariantId: String? = null,
    val productName: String? = null,
    val productSearch: String = "",
    val qtyText: String = "1",
    val imeiText: String = "",
    val dispatchImmediately: Boolean = true,
    val idempotencyKey: String? = null,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
) {
    val parsedQty: java.math.BigDecimal? get() = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(qtyText)
    val parsedImeis: List<String> get() = parseTransferImeis(imeiText)
}

data class ReceiveTransferDraft(
    val transferId: String,
    val destinationBranchId: String,
    val remainingInTransitQty: java.math.BigDecimal,
    val isSerialized: Boolean,
    val inTransitImeis: List<String>,
    val receivedQtyText: String,
    val damagedQtyText: String = "0",
    val shortQtyText: String = "0",
    val closeRemainderAsShortage: Boolean = false,
    val discrepancyReason: String = "",
    val notes: String = "",
    val imeiOutcomes: Map<String, ImeiOutcome> = emptyMap(),
    val idempotencyKey: String? = null,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
) {
    val parsedReceivedQty: java.math.BigDecimal
        get() = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(receivedQtyText, allowZero = true) ?: java.math.BigDecimal(-1)
    val parsedDamagedQty: java.math.BigDecimal
        get() = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(damagedQtyText, allowZero = true) ?: java.math.BigDecimal(-1)
    val parsedShortQty: java.math.BigDecimal
        get() = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(shortQtyText, allowZero = true) ?: java.math.BigDecimal(-1)

    val effectiveShortQty: java.math.BigDecimal
        get() {
            val r = parsedReceivedQty.max(java.math.BigDecimal.ZERO)
            val d = parsedDamagedQty.max(java.math.BigDecimal.ZERO)
            val s = parsedShortQty.max(java.math.BigDecimal.ZERO)
            return if (closeRemainderAsShortage) {
                s.add(remainingInTransitQty.subtract(r).subtract(d).subtract(s).max(java.math.BigDecimal.ZERO))
            } else {
                s
            }
        }

    val totalProcessed: java.math.BigDecimal
        get() = parsedReceivedQty.max(java.math.BigDecimal.ZERO)
            .add(parsedDamagedQty.max(java.math.BigDecimal.ZERO))
            .add(effectiveShortQty)

    val requiresReason: Boolean
        get() = parsedDamagedQty > java.math.BigDecimal.ZERO || effectiveShortQty > java.math.BigDecimal.ZERO || closeRemainderAsShortage
}

data class CloseDiscrepancyDraft(
    val transferId: String,
    val branchId: String,
    val remainingInTransitQty: java.math.BigDecimal,
    val reason: String = "",
    val idempotencyKey: String? = null,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class TransfersUiState(
    val canManageInventory: Boolean = false,
    val isOwner: Boolean = false,
    val allBranchesAccess: Boolean = false,
    val activeBranch: BranchEntity? = null,
    val branches: List<BranchEntity> = emptyList(),
    val isOnline: Boolean = true,
    val statusFilter: String? = null,
    val directionFilter: String = TransferDirections.ALL,
    val branchScoped: Boolean = true,
    val transfers: List<InventoryTransferDto> = emptyList(),
    val totalCount: Int = 0,
    val page: Int = 1,
    val pageSize: Int = 50,
    val hasLoadedCurrentQuery: Boolean = false,
    val isLoading: Boolean = false,
    val isLoadingMore: Boolean = false,
    val isSubmitting: Boolean = false,
    val listError: ApiError? = null,
    val actionError: ApiError? = null,
    val detailError: ApiError? = null,
    val selectedTransfer: InventoryTransferDetailDto? = null,
    val isLoadingDetail: Boolean = false,
    val createDraft: CreateTransferDraft? = null,
    val receiveDraft: ReceiveTransferDraft? = null,
    val closeDiscrepancyDraft: CloseDiscrepancyDraft? = null,
    val pendingCreateDraft: CreateTransferDraft? = null,
    val pendingReceiveDrafts: Map<String, ReceiveTransferDraft> = emptyMap(),
    val pendingCloseDiscrepancyDrafts: Map<String, CloseDiscrepancyDraft> = emptyMap(),
    val products: List<ProductCacheEntity> = emptyList(),
    val branchInventory: List<InventoryCacheEntity> = emptyList(),
    val barcodeMessage: String? = null,
    val pendingDispatchKeyByTransferId: Map<String, String> = emptyMap(),
) {
    val hasMore: Boolean get() = hasLoadedCurrentQuery && transfers.size < totalCount
    val hasPendingCreateRetry: Boolean get() = pendingCreateDraft?.isLockedForRetry == true

    fun hasPendingReceiveRetry(transferId: String?): Boolean =
        transferId != null && pendingReceiveDrafts[transferId]?.isLockedForRetry == true

    fun hasPendingCloseRetry(transferId: String?): Boolean =
        transferId != null && pendingCloseDiscrepancyDrafts[transferId]?.isLockedForRetry == true

    val availableDestinations: List<BranchEntity>
        get() {
            val activeId = activeBranch?.id
            return branches.filter { it.isActive && it.holdsInventory && it.id != activeId }
        }

    fun branchName(id: String?): String {
        if (id.isNullOrBlank()) return "—"
        return branches.firstOrNull { it.id == id }?.name ?: id.take(8)
    }

    fun stockQtyForProduct(productId: String): java.math.BigDecimal? =
        branchInventory.firstOrNull { it.productId == productId }?.stockQty
}

@OptIn(ExperimentalCoroutinesApi::class)
@HiltViewModel
class TransfersViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val transfersRepository: TransfersRepository,
    private val catalogueRepository: CatalogueAndInventoryRepository,
    private val barcodeRepository: BarcodeRepository,
    networkMonitor: NetworkMonitor,
) : ViewModel() {

    private val _uiState = MutableStateFlow(TransfersUiState())
    val uiState: StateFlow<TransfersUiState> = _uiState.asStateFlow()

    private val _events = MutableSharedFlow<TransferEvent>(extraBufferCapacity = 8)
    val events: SharedFlow<TransferEvent> = _events.asSharedFlow()

    private var listLoadSeq = 0L
    private var detailLoadSeq = 0L
    private var createDraftSessionSeq = 0L
    private var createProductSelectionSeq = 0L
    private var lastObservedBranchId: String? = null

    init {
        viewModelScope.launch {
            networkMonitor.isOnline.collect { online ->
                _uiState.update { it.copy(isOnline = online) }
            }
        }

        viewModelScope.launch {
            combine(
                authRepository.session,
                authRepository.observeBranches(),
            ) { session, branches ->
                session to branches
            }.collect { (session, branches) ->
                val activeBranch = AuthRepository.resolveDisplayedActiveBranch(session, branches)
                val canManage = session != null && (session.isOwner || BackendPermissions.INVENTORY_MANAGE in session.permissions)
                val canViewAll = session != null && (session.isOwner || session.allBranches)
                val branchChanged = lastObservedBranchId != activeBranch?.id
                lastObservedBranchId = activeBranch?.id

                _uiState.update { current ->
                    val resetForBranch = branchChanged && current.branchScoped
                    current.copy(
                        canManageInventory = canManage,
                        isOwner = session?.isOwner == true,
                        allBranchesAccess = canViewAll,
                        activeBranch = activeBranch,
                        branches = branches,
                        branchScoped = if (!canViewAll) true else current.branchScoped,
                        transfers = if (resetForBranch) emptyList() else current.transfers,
                        totalCount = if (resetForBranch) 0 else current.totalCount,
                        page = if (resetForBranch) 1 else current.page,
                        hasLoadedCurrentQuery = if (resetForBranch) false else current.hasLoadedCurrentQuery,
                    )
                }

                if (canManage && (branchChanged || !_uiState.value.hasLoadedCurrentQuery)) {
                    refresh()
                }
            }
        }

        viewModelScope.launch {
            catalogueRepository.observeProducts("").collect { products ->
                _uiState.update { it.copy(products = products) }
            }
        }

        viewModelScope.launch {
            combine(
                authRepository.session,
                authRepository.observeBranches(),
            ) { session, branches ->
                AuthRepository.resolveDisplayedActiveBranch(session, branches)?.id
            }.flatMapLatest { branchId ->
                if (branchId.isNullOrBlank()) {
                    flowOf(emptyList())
                } else {
                    catalogueRepository.observeBranchInventory(branchId, category = null, query = "")
                }
            }.collect { inventory ->
                _uiState.update { it.copy(branchInventory = inventory) }
            }
        }
    }

    fun selectStatusFilter(status: String?) {
        val normalized = status?.takeIf { it.isNotBlank() }
        if (_uiState.value.statusFilter == normalized) return
        _uiState.update {
            it.copy(
                statusFilter = normalized,
                transfers = emptyList(),
                totalCount = 0,
                page = 1,
                hasLoadedCurrentQuery = false,
                listError = null,
            )
        }
        loadTransfers(page = 1, append = false)
    }

    fun selectDirectionFilter(direction: String) {
        if (_uiState.value.directionFilter == direction) return
        _uiState.update {
            it.copy(
                directionFilter = direction,
                transfers = emptyList(),
                totalCount = 0,
                page = 1,
                hasLoadedCurrentQuery = false,
                listError = null,
            )
        }
        loadTransfers(page = 1, append = false)
    }

    fun setBranchScoped(scoped: Boolean) {
        if (!_uiState.value.allBranchesAccess) return
        if (_uiState.value.branchScoped == scoped) return
        _uiState.update {
            it.copy(
                branchScoped = scoped,
                transfers = emptyList(),
                totalCount = 0,
                page = 1,
                hasLoadedCurrentQuery = false,
                listError = null,
            )
        }
        loadTransfers(page = 1, append = false)
    }

    fun refresh() {
        loadTransfers(page = 1, append = false)
    }

    fun loadMore() {
        val state = _uiState.value
        if (state.isLoading || state.isLoadingMore || !state.hasLoadedCurrentQuery || !state.hasMore) return
        loadTransfers(page = state.page + 1, append = true)
    }

    fun loadTransfers(page: Int = 1, append: Boolean = false) {
        val state = _uiState.value
        if (append && !state.hasLoadedCurrentQuery) return
        if (!state.canManageInventory) {
            _uiState.update {
                it.copy(
                    isLoading = false,
                    isLoadingMore = false,
                    transfers = emptyList(),
                    totalCount = 0,
                    page = 1,
                    hasLoadedCurrentQuery = false,
                )
            }
            return
        }

        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        val requestBranchId = when {
            state.branchScoped -> state.activeBranch?.id
            state.directionFilter != TransferDirections.ALL -> state.activeBranch?.id
            else -> null
        }
        if (state.directionFilter != TransferDirections.ALL && requestBranchId.isNullOrBlank()) {
            _uiState.update {
                it.copy(
                    transfers = emptyList(),
                    totalCount = 0,
                    page = 1,
                    hasLoadedCurrentQuery = false,
                    isLoading = false,
                    isLoadingMore = false,
                )
            }
            return
        }

        val seq = ++listLoadSeq
        _uiState.update {
            it.copy(
                isLoading = !append,
                isLoadingMore = append,
                listError = null,
            )
        }

        viewModelScope.launch {
            val res = transfersRepository.listTransfers(
                status = state.statusFilter,
                direction = if (requestBranchId != null) state.directionFilter else TransferDirections.ALL,
                branchId = requestBranchId,
                page = page,
                pageSize = state.pageSize,
                expectedGeneration = capturedGen,
            )
            if (seq != listLoadSeq || authRepository.sessionSnapshotWithGeneration().first != capturedGen) {
                return@launch
            }
            when (res) {
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isLoading = false,
                        isLoadingMore = false,
                        listError = res.error,
                    )
                }
                is AppResult.Success -> {
                    val fetched = res.value.items.orEmpty()
                    val merged = if (append) {
                        val existingIds = _uiState.value.transfers.mapNotNull { it.id }.toSet()
                        _uiState.value.transfers + fetched.filter { it.id == null || it.id !in existingIds }
                    } else {
                        fetched
                    }
                    _uiState.update {
                        it.copy(
                            isLoading = false,
                            isLoadingMore = false,
                            transfers = merged,
                            totalCount = res.value.totalCount ?: merged.size,
                            page = res.value.page ?: page,
                            hasLoadedCurrentQuery = true,
                        )
                    }
                }
            }
        }
    }

    fun openDetail(transferId: String) {
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        val branchId = _uiState.value.activeBranch?.id
        val seq = ++detailLoadSeq
        _uiState.update {
            it.copy(
                isLoadingDetail = true,
                detailError = null,
                actionError = null,
                selectedTransfer = if (it.selectedTransfer?.id == transferId) it.selectedTransfer else null,
            )
        }
        viewModelScope.launch {
            val res = transfersRepository.getTransferById(
                id = transferId,
                branchId = branchId,
                expectedGeneration = capturedGen,
            )
            if (seq != detailLoadSeq || authRepository.sessionSnapshotWithGeneration().first != capturedGen) {
                return@launch
            }
            when (res) {
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingDetail = false, detailError = res.error)
                }
                is AppResult.Success -> _uiState.update {
                    it.copy(isLoadingDetail = false, selectedTransfer = res.value)
                }
            }
        }
    }

    fun closeDetail() {
        val state = _uiState.value
        if (state.isSubmitting) return
        detailLoadSeq++
        _uiState.update { current ->
            val savedReceives = current.receiveDraft
                ?.takeIf { it.isLockedForRetry }
                ?.let { current.pendingReceiveDrafts + (it.transferId to it) }
                ?: current.pendingReceiveDrafts
            val savedCloses = current.closeDiscrepancyDraft
                ?.takeIf { it.isLockedForRetry }
                ?.let { current.pendingCloseDiscrepancyDrafts + (it.transferId to it) }
                ?: current.pendingCloseDiscrepancyDrafts
            current.copy(
                selectedTransfer = null,
                isLoadingDetail = false,
                detailError = null,
                receiveDraft = null,
                closeDiscrepancyDraft = null,
                pendingReceiveDrafts = savedReceives,
                pendingCloseDiscrepancyDrafts = savedCloses,
            )
        }
    }

    fun openCreateDialog() {
        val state = _uiState.value
        val preserved = state.pendingCreateDraft
        if (preserved != null && preserved.isLockedForRetry) {
            createDraftSessionSeq++
            createProductSelectionSeq++
            _uiState.update {
                it.copy(
                    actionError = preserved.lastError,
                    barcodeMessage = null,
                    createDraft = preserved,
                )
            }
            return
        }
        val active = state.activeBranch ?: return
        val defaultDest = state.availableDestinations.firstOrNull()?.id
        createDraftSessionSeq++
        createProductSelectionSeq++
        _uiState.update {
            it.copy(
                actionError = null,
                barcodeMessage = null,
                createDraft = CreateTransferDraft(
                    sourceBranchId = active.id,
                    toBranchId = defaultDest,
                ),
            )
        }
    }

    fun updateCreateDraft(transform: (CreateTransferDraft) -> CreateTransferDraft) {
        _uiState.update { state ->
            val current = state.createDraft ?: return@update state
            if (state.isSubmitting || current.isLockedForRetry) return@update state
            val next = transform(current)
            if (next.productId != current.productId || next.productSearch != current.productSearch) {
                createProductSelectionSeq++
            }
            state.copy(createDraft = next, actionError = null, barcodeMessage = null)
        }
    }

    fun dismissCreateDialog() {
        if (_uiState.value.isSubmitting) return
        createDraftSessionSeq++
        createProductSelectionSeq++
        _uiState.update { state ->
            val current = state.createDraft
            val preserved = if (current != null && current.isLockedForRetry) {
                current.copy(lastError = state.actionError ?: current.lastError)
            } else {
                state.pendingCreateDraft
            }
            state.copy(
                createDraft = null,
                pendingCreateDraft = preserved,
                actionError = null,
                barcodeMessage = null,
            )
        }
    }

    fun discardCreateRetryAttempt() {
        if (_uiState.value.isSubmitting) return
        createProductSelectionSeq++
        _uiState.update { state ->
            val current = state.createDraft ?: return@update state
            state.copy(
                createDraft = current.copy(idempotencyKey = null, isLockedForRetry = false, lastError = null),
                pendingCreateDraft = null,
                actionError = null,
            )
        }
    }

    fun scanBarcodeForCreateProduct(rawCode: String) {
        val code = rawCode.trim()
        if (code.isEmpty()) return
        val state = _uiState.value
        val draft = state.createDraft ?: return
        if (state.isSubmitting || draft.isLockedForRetry) return
        val branchId = draft.sourceBranchId
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        val capturedDraftSeq = createDraftSessionSeq
        val capturedSelectionSeq = ++createProductSelectionSeq

        viewModelScope.launch {
            val res = barcodeRepository.resolveBarcode(code, branchId, state.isOnline)
            val currentState = _uiState.value
            val currentDraft = currentState.createDraft
            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen ||
                createDraftSessionSeq != capturedDraftSeq ||
                createProductSelectionSeq != capturedSelectionSeq ||
                currentDraft == null ||
                currentState.isSubmitting ||
                currentDraft.isLockedForRetry
            ) {
                return@launch
            }
            when (res) {
                is AppResult.Failure -> _uiState.update { it.copy(actionError = res.error) }
                is AppResult.Success -> {
                    val match = res.value.firstOrNull()
                    if (match?.productId == null) {
                        _uiState.update { it.copy(barcodeMessage = "not_found:$code") }
                    } else {
                        val displayName = listOfNotNull(match.productName, match.variantName)
                            .filter { it.isNotBlank() }
                            .joinToString(" — ")
                            .ifBlank { match.sku ?: match.productId }
                        _uiState.update { s ->
                            val cur = s.createDraft ?: return@update s
                            if (s.isSubmitting || cur.isLockedForRetry) return@update s
                            s.copy(
                                barcodeMessage = null,
                                actionError = null,
                                createDraft = cur.copy(
                                    productId = match.productId,
                                    productVariantId = match.productVariantId,
                                    productName = displayName,
                                    productSearch = displayName,
                                ),
                            )
                        }
                    }
                }
            }
        }
    }

    fun appendImeiToCreateDraft(rawCode: String) {
        val code = rawCode.trim()
        if (code.isEmpty()) return
        _uiState.update { state ->
            val current = state.createDraft ?: return@update state
            if (state.isSubmitting || current.isLockedForRetry) return@update state
            val existing = parseTransferImeis(current.imeiText)
            if (existing.any { it.equals(code, ignoreCase = true) }) {
                return@update state.copy(barcodeMessage = "added:$code")
            }
            val nextImeis = existing + code
            state.copy(
                barcodeMessage = "added:$code",
                actionError = null,
                createDraft = current.copy(
                    imeiText = nextImeis.joinToString("\n"),
                    qtyText = java.math.BigDecimal.valueOf(nextImeis.size.toLong()).max(current.parsedQty ?: java.math.BigDecimal.ONE).stripTrailingZeros().toPlainString(),
                ),
            )
        }
    }

    fun submitCreateTransfer() {
        val state = _uiState.value
        val draft = state.createDraft ?: return
        if (state.isSubmitting) return

        val toBranchId = draft.toBranchId?.takeIf { it.isNotBlank() }
            ?: run {
                _uiState.update {
                    it.copy(actionError = ApiError(code = "invalid_transfer_destination", message = "Select a destination location."))
                }
                return
            }
        val productId = draft.productId?.takeIf { it.isNotBlank() }
            ?: run {
                _uiState.update {
                    it.copy(actionError = ApiError(code = "product_required", message = "Select a product to transfer."))
                }
                return
            }
        val qty = draft.parsedQty
            ?: run {
                _uiState.update {
                    it.copy(actionError = ApiError(code = "invalid_quantity", message = "Quantity must be a positive number (up to 3 decimals)."))
                }
                return
            }
        val imeis = draft.parsedImeis
        if (imeis.isNotEmpty() && java.math.BigDecimal.valueOf(imeis.size.toLong()).compareTo(qty) != 0) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "imei_count_mismatch",
                        message = "IMEI count (${imeis.size}) must match quantity ($qty).",
                    ),
                )
            }
            return
        }

        val idemKey = draft.idempotencyKey ?: UUID.randomUUID().toString()
        val frozenDraft = draft.copy(idempotencyKey = idemKey, isLockedForRetry = true, lastError = null)
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        createProductSelectionSeq++
        _uiState.update {
            it.copy(
                isSubmitting = true,
                actionError = null,
                createDraft = frozenDraft,
                pendingCreateDraft = frozenDraft,
            )
        }

        viewModelScope.launch {
            val res = transfersRepository.createTransfer(
                toBranchId = toBranchId,
                productId = productId,
                qty = qty,
                productVariantId = draft.productVariantId,
                imeiStrings = imeis.takeIf { it.isNotEmpty() },
                dispatchImmediately = draft.dispatchImmediately,
                sourceBranchId = draft.sourceBranchId,
                idempotencyKey = idemKey,
                expectedGeneration = capturedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen) {
                _uiState.update { it.copy(isSubmitting = false) }
                return@launch
            }
            when (res) {
                is AppResult.Failure -> {
                    val retainForRetry = !res.error.isDefinitivePreCommitRejection()
                    val updatedDraft = frozenDraft.copy(
                        idempotencyKey = if (retainForRetry) idemKey else null,
                        isLockedForRetry = retainForRetry,
                        lastError = if (retainForRetry) res.error else null,
                    )
                    _uiState.update { s ->
                        s.copy(
                            isSubmitting = false,
                            actionError = res.error,
                            createDraft = if (s.createDraft != null) updatedDraft else null,
                            pendingCreateDraft = if (retainForRetry) updatedDraft else null,
                        )
                    }
                }
                is AppResult.Success -> {
                    createDraftSessionSeq++
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            createDraft = null,
                            pendingCreateDraft = null,
                            actionError = null,
                            barcodeMessage = null,
                        )
                    }
                    _events.tryEmit(
                        if (draft.dispatchImmediately) TransferEvent.CREATED_DISPATCHED else TransferEvent.CREATED_DRAFT,
                    )
                    refresh()
                    res.value.id?.let { openDetail(it) }
                }
            }
        }
    }

    fun dispatchSelectedTransfer() {
        val state = _uiState.value
        val detail = state.selectedTransfer ?: return
        val transferId = detail.id ?: return
        val sourceBranchId = detail.fromBranchId ?: return
        if (state.isSubmitting) return
        if (state.activeBranch?.id != sourceBranchId) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "invalid_dispatch_branch",
                        message = "Switch to ${state.branchName(sourceBranchId)} to dispatch this transfer.",
                    ),
                )
            }
            return
        }

        val idemKey = state.pendingDispatchKeyByTransferId[transferId] ?: UUID.randomUUID().toString()
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        _uiState.update {
            it.copy(
                isSubmitting = true,
                actionError = null,
                pendingDispatchKeyByTransferId = it.pendingDispatchKeyByTransferId + (transferId to idemKey),
            )
        }

        viewModelScope.launch {
            val res = transfersRepository.dispatchTransfer(
                transferId = transferId,
                sourceBranchId = sourceBranchId,
                idempotencyKey = idemKey,
                expectedGeneration = capturedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen) {
                _uiState.update { it.copy(isSubmitting = false) }
                return@launch
            }
            when (res) {
                is AppResult.Failure -> {
                    val retainKey = !res.error.isDefinitivePreCommitRejection()
                    _uiState.update { s ->
                        s.copy(
                            isSubmitting = false,
                            actionError = res.error,
                            pendingDispatchKeyByTransferId = if (retainKey) {
                                s.pendingDispatchKeyByTransferId
                            } else {
                                s.pendingDispatchKeyByTransferId - transferId
                            },
                        )
                    }
                }
                is AppResult.Success -> {
                    _uiState.update { s ->
                        s.copy(
                            isSubmitting = false,
                            actionError = null,
                            pendingDispatchKeyByTransferId = s.pendingDispatchKeyByTransferId - transferId,
                        )
                    }
                    _events.tryEmit(TransferEvent.DISPATCHED)
                    refresh()
                    openDetail(transferId)
                }
            }
        }
    }

    fun openReceiveDialog(prefillFull: Boolean = false) {
        val state = _uiState.value
        val detail = state.selectedTransfer ?: return
        val transferId = detail.id ?: return
        val preserved = state.pendingReceiveDrafts[transferId]
        if (preserved != null && preserved.isLockedForRetry) {
            _uiState.update {
                it.copy(
                    actionError = preserved.lastError,
                    barcodeMessage = null,
                    receiveDraft = preserved,
                )
            }
            return
        }

        val destBranchId = detail.toBranchId ?: return
        val remaining = detail.remainingInTransitQty ?: java.math.BigDecimal.ZERO
        if (remaining <= java.math.BigDecimal.ZERO) return

        // Use transfer-scoped receivable eligibility rather than live IMEI InTransit status
        val receivableImeis = detail.imeis.orEmpty()
            .filter { it.isReceivableOnTransfer == true && !it.imei.isNullOrBlank() }
            .map { it.imei!! }
        val isSerialized = receivableImeis.isNotEmpty()
        val initialOutcomes = if (isSerialized && prefillFull) {
            receivableImeis.associateWith { ImeiOutcome.RECEIVED }
        } else {
            receivableImeis.associateWith { ImeiOutcome.UNASSIGNED }
        }

        _uiState.update {
            it.copy(
                actionError = null,
                barcodeMessage = null,
                receiveDraft = ReceiveTransferDraft(
                    transferId = transferId,
                    destinationBranchId = destBranchId,
                    remainingInTransitQty = remaining,
                    isSerialized = isSerialized,
                    inTransitImeis = receivableImeis,
                    receivedQtyText = if (prefillFull) QuantityUtils.format(remaining) else "0",
                    imeiOutcomes = initialOutcomes,
                ),
            )
        }
    }

    fun updateReceiveDraft(transform: (ReceiveTransferDraft) -> ReceiveTransferDraft) {
        _uiState.update { state ->
            val current = state.receiveDraft ?: return@update state
            if (state.isSubmitting || current.isLockedForRetry) return@update state
            state.copy(receiveDraft = transform(current), actionError = null, barcodeMessage = null)
        }
    }

    fun setReceiveImeiOutcome(imei: String, outcome: ImeiOutcome) {
        _uiState.update { state ->
            val current = state.receiveDraft ?: return@update state
            if (state.isSubmitting || current.isLockedForRetry) return@update state
            val nextOutcomes = current.imeiOutcomes.toMutableMap().apply {
                this[imei] = outcome
            }
            val receivedCount = nextOutcomes.values.count { it == ImeiOutcome.RECEIVED }
            val damagedCount = nextOutcomes.values.count { it == ImeiOutcome.DAMAGED }
            val shortCount = nextOutcomes.values.count { it == ImeiOutcome.SHORT }
            state.copy(
                actionError = null,
                barcodeMessage = null,
                receiveDraft = current.copy(
                    imeiOutcomes = nextOutcomes,
                    receivedQtyText = receivedCount.toString(),
                    damagedQtyText = damagedCount.toString(),
                    shortQtyText = shortCount.toString(),
                ),
            )
        }
    }

    fun scanImeiForReceive(rawCode: String) {
        val code = rawCode.trim()
        if (code.isEmpty()) return
        val state = _uiState.value
        val draft = state.receiveDraft ?: return
        if (state.isSubmitting || draft.isLockedForRetry) return
        val matched = draft.inTransitImeis.firstOrNull { it.equals(code, ignoreCase = true) }
        if (matched == null) {
            _uiState.update { it.copy(barcodeMessage = "imei_not_on_transfer:$code") }
            return
        }
        setReceiveImeiOutcome(matched, ImeiOutcome.RECEIVED)
        _uiState.update { it.copy(barcodeMessage = "added:$matched") }
    }

    fun prefillReceiveFull() {
        _uiState.update { state ->
            val current = state.receiveDraft ?: return@update state
            if (state.isSubmitting || current.isLockedForRetry) return@update state
            val outcomes = if (current.isSerialized) {
                current.inTransitImeis.associateWith { ImeiOutcome.RECEIVED }
            } else {
                current.imeiOutcomes
            }
            state.copy(
                actionError = null,
                receiveDraft = current.copy(
                    receivedQtyText = QuantityUtils.format(current.remainingInTransitQty),
                    damagedQtyText = "0",
                    shortQtyText = "0",
                    closeRemainderAsShortage = false,
                    imeiOutcomes = outcomes,
                ),
            )
        }
    }

    fun dismissReceiveDialog() {
        if (_uiState.value.isSubmitting) return
        _uiState.update { state ->
            val current = state.receiveDraft
            val nextPending = if (current != null && current.isLockedForRetry) {
                state.pendingReceiveDrafts + (current.transferId to current.copy(lastError = state.actionError ?: current.lastError))
            } else {
                state.pendingReceiveDrafts
            }
            state.copy(
                receiveDraft = null,
                pendingReceiveDrafts = nextPending,
                actionError = null,
                barcodeMessage = null,
            )
        }
    }

    fun discardReceiveRetryAttempt() {
        if (_uiState.value.isSubmitting) return
        _uiState.update { state ->
            val current = state.receiveDraft ?: return@update state
            state.copy(
                receiveDraft = current.copy(idempotencyKey = null, isLockedForRetry = false, lastError = null),
                pendingReceiveDrafts = state.pendingReceiveDrafts - current.transferId,
                actionError = null,
            )
        }
    }

    fun submitReceiveTransfer() {
        val state = _uiState.value
        val draft = state.receiveDraft ?: return
        val detail = state.selectedTransfer
        if (state.isSubmitting) return

        if (state.activeBranch?.id != draft.destinationBranchId) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "invalid_receiving_branch",
                        message = "Switch to ${state.branchName(draft.destinationBranchId)} to receive this transfer.",
                    ),
                )
            }
            return
        }

        val receivedQty = draft.parsedReceivedQty
        val damagedQty = draft.parsedDamagedQty
        val shortQty = draft.parsedShortQty
        if (receivedQty < java.math.BigDecimal.ZERO || damagedQty < java.math.BigDecimal.ZERO || shortQty < java.math.BigDecimal.ZERO) {
            _uiState.update {
                it.copy(actionError = ApiError(code = "invalid_quantity", message = "Receipt quantities cannot be negative."))
            }
            return
        }

        val effectiveOutcomes = if (draft.isSerialized && draft.closeRemainderAsShortage) {
            draft.imeiOutcomes.mapValues { (_, outcome) ->
                if (outcome == ImeiOutcome.UNASSIGNED) ImeiOutcome.SHORT else outcome
            }
        } else {
            draft.imeiOutcomes
        }
        val receivedImeis = if (draft.isSerialized) {
            effectiveOutcomes.filterValues { it == ImeiOutcome.RECEIVED }.keys.toList()
        } else {
            null
        }
        val damagedImeis = if (draft.isSerialized) {
            effectiveOutcomes.filterValues { it == ImeiOutcome.DAMAGED }.keys.toList()
        } else {
            null
        }
        val shortImeis = if (draft.isSerialized) {
            effectiveOutcomes.filterValues { it == ImeiOutcome.SHORT }.keys.toList()
        } else {
            null
        }

        val effReceived = if (draft.isSerialized) java.math.BigDecimal.valueOf(receivedImeis!!.size.toLong()) else receivedQty
        val effDamaged = if (draft.isSerialized) java.math.BigDecimal.valueOf(damagedImeis!!.size.toLong()) else damagedQty
        val effShort = if (draft.isSerialized) {
            java.math.BigDecimal.valueOf(shortImeis!!.size.toLong())
        } else if (draft.closeRemainderAsShortage) {
            shortQty.add(draft.remainingInTransitQty.subtract(effReceived).subtract(effDamaged).subtract(shortQty).max(java.math.BigDecimal.ZERO))
        } else {
            shortQty
        }

        val totalProcessed = effReceived.add(effDamaged).add(effShort)
        if (totalProcessed <= java.math.BigDecimal.ZERO) {
            _uiState.update {
                it.copy(actionError = ApiError(code = "invalid_quantity", message = "Enter at least one unit to receive, damage, or mark short."))
            }
            return
        }
        if (totalProcessed > draft.remainingInTransitQty) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "transfer_receipt_exceeds_remaining",
                        message = "Cannot process $totalProcessed units; only ${draft.remainingInTransitQty} remain in transit.",
                    ),
                )
            }
            return
        }
        if ((effDamaged > java.math.BigDecimal.ZERO || effShort > java.math.BigDecimal.ZERO) && draft.discrepancyReason.isBlank()) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "discrepancy_reason_required",
                        message = "A reason is required when recording damaged or short stock.",
                    ),
                )
            }
            return
        }

        val isUnambiguousFullGood = effDamaged.compareTo(java.math.BigDecimal.ZERO) == 0 &&
            effShort.compareTo(java.math.BigDecimal.ZERO) == 0 &&
            effReceived.compareTo(draft.remainingInTransitQty) == 0 &&
            (detail?.damagedQty ?: java.math.BigDecimal.ZERO).compareTo(java.math.BigDecimal.ZERO) == 0 &&
            (detail?.shortQty ?: java.math.BigDecimal.ZERO).compareTo(java.math.BigDecimal.ZERO) == 0

        val request = ReceiveTransferRequest(
            receivedQty = effReceived,
            damagedQty = effDamaged,
            shortQty = if (draft.closeRemainderAsShortage && !draft.isSerialized) shortQty else effShort,
            closeRemainderAsShortage = draft.closeRemainderAsShortage,
            discrepancyReason = draft.discrepancyReason.trim().takeIf { it.isNotEmpty() },
            notes = draft.notes.trim().takeIf { it.isNotEmpty() },
            receivedImeiStrings = if (draft.isSerialized && (!isUnambiguousFullGood || !receivedImeis.isNullOrEmpty())) {
                receivedImeis
            } else {
                null
            },
            damagedImeiStrings = if (draft.isSerialized && !damagedImeis.isNullOrEmpty()) damagedImeis else null,
            shortImeiStrings = if (draft.isSerialized && !shortImeis.isNullOrEmpty()) shortImeis else null,
        )

        val idemKey = draft.idempotencyKey ?: UUID.randomUUID().toString()
        val frozenDraft = draft.copy(idempotencyKey = idemKey, isLockedForRetry = true, lastError = null)
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        _uiState.update {
            it.copy(
                isSubmitting = true,
                actionError = null,
                receiveDraft = frozenDraft,
                pendingReceiveDrafts = it.pendingReceiveDrafts + (draft.transferId to frozenDraft),
            )
        }

        viewModelScope.launch {
            val res = transfersRepository.receiveTransfer(
                transferId = draft.transferId,
                destinationBranchId = draft.destinationBranchId,
                request = request,
                idempotencyKey = idemKey,
                expectedGeneration = capturedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen) {
                _uiState.update { it.copy(isSubmitting = false) }
                return@launch
            }
            when (res) {
                is AppResult.Failure -> {
                    val retainForRetry = !res.error.isDefinitivePreCommitRejection()
                    val updatedDraft = frozenDraft.copy(
                        idempotencyKey = if (retainForRetry) idemKey else null,
                        isLockedForRetry = retainForRetry,
                        lastError = if (retainForRetry) res.error else null,
                    )
                    _uiState.update { s ->
                        s.copy(
                            isSubmitting = false,
                            actionError = res.error,
                            receiveDraft = if (s.receiveDraft?.transferId == draft.transferId) updatedDraft else s.receiveDraft,
                            pendingReceiveDrafts = if (retainForRetry) {
                                s.pendingReceiveDrafts + (draft.transferId to updatedDraft)
                            } else {
                                s.pendingReceiveDrafts - draft.transferId
                            },
                        )
                    }
                }
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            receiveDraft = null,
                            pendingReceiveDrafts = it.pendingReceiveDrafts - draft.transferId,
                            actionError = null,
                            barcodeMessage = null,
                        )
                    }
                    _events.tryEmit(TransferEvent.RECEIVED)
                    refresh()
                    openDetail(draft.transferId)
                }
            }
        }
    }

    fun openCloseDiscrepancyDialog() {
        val state = _uiState.value
        val detail = state.selectedTransfer ?: return
        val transferId = detail.id ?: return
        val preserved = state.pendingCloseDiscrepancyDrafts[transferId]
        if (preserved != null && preserved.isLockedForRetry) {
            _uiState.update {
                it.copy(
                    actionError = preserved.lastError,
                    closeDiscrepancyDraft = preserved,
                )
            }
            return
        }

        val branchId = state.activeBranch?.id ?: return
        val remaining = detail.remainingInTransitQty ?: java.math.BigDecimal.ZERO
        if (remaining <= java.math.BigDecimal.ZERO) return

        _uiState.update {
            it.copy(
                actionError = null,
                closeDiscrepancyDraft = CloseDiscrepancyDraft(
                    transferId = transferId,
                    branchId = branchId,
                    remainingInTransitQty = remaining,
                ),
            )
        }
    }

    fun updateCloseDiscrepancyReason(reason: String) {
        _uiState.update { state ->
            val current = state.closeDiscrepancyDraft ?: return@update state
            if (state.isSubmitting || current.isLockedForRetry) return@update state
            state.copy(closeDiscrepancyDraft = current.copy(reason = reason), actionError = null)
        }
    }

    fun dismissCloseDiscrepancyDialog() {
        if (_uiState.value.isSubmitting) return
        _uiState.update { state ->
            val current = state.closeDiscrepancyDraft
            val nextPending = if (current != null && current.isLockedForRetry) {
                state.pendingCloseDiscrepancyDrafts + (
                    current.transferId to current.copy(lastError = state.actionError ?: current.lastError)
                    )
            } else {
                state.pendingCloseDiscrepancyDrafts
            }
            state.copy(
                closeDiscrepancyDraft = null,
                pendingCloseDiscrepancyDrafts = nextPending,
                actionError = null,
            )
        }
    }

    fun discardCloseDiscrepancyRetryAttempt() {
        if (_uiState.value.isSubmitting) return
        _uiState.update { state ->
            val current = state.closeDiscrepancyDraft ?: return@update state
            state.copy(
                closeDiscrepancyDraft = current.copy(idempotencyKey = null, isLockedForRetry = false, lastError = null),
                pendingCloseDiscrepancyDrafts = state.pendingCloseDiscrepancyDrafts - current.transferId,
                actionError = null,
            )
        }
    }

    fun submitCloseDiscrepancy() {
        val state = _uiState.value
        val draft = state.closeDiscrepancyDraft ?: return
        if (state.isSubmitting) return
        if (draft.reason.isBlank()) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "discrepancy_reason_required",
                        message = "A reason is required to close remaining in-transit stock as a discrepancy.",
                    ),
                )
            }
            return
        }

        val idemKey = draft.idempotencyKey ?: UUID.randomUUID().toString()
        val frozenDraft = draft.copy(idempotencyKey = idemKey, isLockedForRetry = true, lastError = null)
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        _uiState.update {
            it.copy(
                isSubmitting = true,
                actionError = null,
                closeDiscrepancyDraft = frozenDraft,
                pendingCloseDiscrepancyDrafts = it.pendingCloseDiscrepancyDrafts + (draft.transferId to frozenDraft),
            )
        }

        viewModelScope.launch {
            val res = transfersRepository.closeDiscrepancy(
                transferId = draft.transferId,
                branchId = draft.branchId,
                reason = draft.reason,
                idempotencyKey = idemKey,
                expectedGeneration = capturedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen) {
                _uiState.update { it.copy(isSubmitting = false) }
                return@launch
            }
            when (res) {
                is AppResult.Failure -> {
                    val retainForRetry = !res.error.isDefinitivePreCommitRejection()
                    val updatedDraft = frozenDraft.copy(
                        idempotencyKey = if (retainForRetry) idemKey else null,
                        isLockedForRetry = retainForRetry,
                        lastError = if (retainForRetry) res.error else null,
                    )
                    _uiState.update { s ->
                        s.copy(
                            isSubmitting = false,
                            actionError = res.error,
                            closeDiscrepancyDraft = if (s.closeDiscrepancyDraft?.transferId == draft.transferId) {
                                updatedDraft
                            } else {
                                s.closeDiscrepancyDraft
                            },
                            pendingCloseDiscrepancyDrafts = if (retainForRetry) {
                                s.pendingCloseDiscrepancyDrafts + (draft.transferId to updatedDraft)
                            } else {
                                s.pendingCloseDiscrepancyDrafts - draft.transferId
                            },
                        )
                    }
                }
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            closeDiscrepancyDraft = null,
                            pendingCloseDiscrepancyDrafts = it.pendingCloseDiscrepancyDrafts - draft.transferId,
                            actionError = null,
                        )
                    }
                    _events.tryEmit(TransferEvent.DISCREPANCY_CLOSED)
                    refresh()
                    openDetail(draft.transferId)
                }
            }
        }
    }

    fun dismissListError() {
        _uiState.update { it.copy(listError = null) }
    }

    fun dismissDetailError() {
        _uiState.update { it.copy(detailError = null) }
    }

    fun dismissActionError() {
        _uiState.update { it.copy(actionError = null) }
    }

    fun syncProductsForPicker() {
        viewModelScope.launch {
            catalogueRepository.syncProducts()
            _uiState.value.activeBranch?.id?.let { catalogueRepository.syncBranchInventory(it) }
        }
    }
}
