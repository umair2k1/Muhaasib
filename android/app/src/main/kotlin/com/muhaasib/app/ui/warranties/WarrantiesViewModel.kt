package com.muhaasib.app.ui.warranties

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.WarrantyRegistrationDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.WarrantiesRepository
import com.muhaasib.app.data.repository.WarrantyStatuses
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
import java.util.UUID
import javax.inject.Inject

enum class WarrantiesTab {
    MISSING_SERIALS,
    ALL,
}

enum class WarrantyEvent {
    SERIAL_ATTACHED,
    SERIAL_ATTACHED_AND_ACTIVATED,
    WARRANTY_ACTIVATED,
}

data class AttachSerialDraft(
    val registrationId: String,
    val branchId: String?,
    val serialNumber: String = "",
    val activateWarranty: Boolean = true,
    val idempotencyKey: String? = null,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class ActivateWarrantyDraft(
    val registrationId: String,
    val branchId: String?,
    val warrantyMonthsOverrideText: String = "",
    val idempotencyKey: String? = null,
    val isLockedForRetry: Boolean = false,
    val lastError: ApiError? = null,
)

data class WarrantiesUiState(
    val activeTab: WarrantiesTab = WarrantiesTab.MISSING_SERIALS,
    val canManageInventory: Boolean = false,
    val canViewAllBranches: Boolean = false,
    val activeBranchId: String? = null,
    val activeBranchName: String? = null,
    val branchScoped: Boolean = true,
    val searchQuery: String = "",
    val appliedSearchQuery: String = "",
    val selectedSerialStatus: String? = null,
    val selectedWarrantyStatus: String? = null,
    val items: List<WarrantyRegistrationDto> = emptyList(),
    val totalCount: Int = 0,
    val missingSerialsTotalCount: Int? = null,
    val page: Int = 1,
    val pageSize: Int = 50,
    val isLoading: Boolean = false,
    val isLoadingMore: Boolean = false,
    val isSubmitting: Boolean = false,
    val listError: ApiError? = null,
    val selectedWarranty: WarrantyRegistrationDto? = null,
    val isDetailLoading: Boolean = false,
    val detailError: ApiError? = null,
    val attachSerialDraft: AttachSerialDraft? = null,
    val pendingAttachDrafts: Map<String, AttachSerialDraft> = emptyMap(),
    val activateWarrantyDraft: ActivateWarrantyDraft? = null,
    val pendingActivateDrafts: Map<String, ActivateWarrantyDraft> = emptyMap(),
    val actionError: ApiError? = null,
) {
    val hasMore: Boolean get() = items.size < totalCount
}

private fun ApiError.isAmbiguousOutcome(): Boolean {
    val status = httpStatus
    return isNetworkError || status == null || status == 408 || status == 429 || status >= 500
}

@HiltViewModel
class WarrantiesViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val warrantiesRepository: WarrantiesRepository,
) : ViewModel() {

    private val _uiState = MutableStateFlow(WarrantiesUiState())
    val uiState: StateFlow<WarrantiesUiState> = _uiState

    private val _events = MutableSharedFlow<WarrantyEvent>(extraBufferCapacity = 8)
    val events: SharedFlow<WarrantyEvent> = _events.asSharedFlow()

    private var listRequestSeq = 0L
    private var detailRequestSeq = 0L
    private var initialLoadTriggered = false

    init {
        viewModelScope.launch {
            combine(
                authRepository.session,
                authRepository.observeBranches(),
            ) { session, branches ->
                session to AuthRepository.resolveDisplayedActiveBranch(session, branches)
            }.collect { (session, activeBranch) ->
                val canManage = session != null && (session.isOwner || BackendPermissions.INVENTORY_MANAGE in session.permissions)
                val canViewAll = session != null && (session.isOwner || session.allBranches)
                val previousBranchId = _uiState.value.activeBranchId
                val branchChanged = initialLoadTriggered && previousBranchId != activeBranch?.id
                val effectiveBranchScoped = if (canViewAll) _uiState.value.branchScoped else true

                _uiState.update {
                    val base = it.copy(
                        canManageInventory = canManage,
                        canViewAllBranches = canViewAll,
                        activeBranchId = activeBranch?.id,
                        activeBranchName = activeBranch?.name,
                        branchScoped = effectiveBranchScoped,
                    )
                    if (branchChanged) {
                        detailRequestSeq++
                        base.copy(
                            items = emptyList(),
                            totalCount = 0,
                            missingSerialsTotalCount = null,
                            page = 1,
                            listError = null,
                            selectedWarranty = null,
                            isDetailLoading = false,
                            detailError = null,
                        )
                    } else {
                        base
                    }
                }

                if (session != null && (!initialLoadTriggered || branchChanged)) {
                    initialLoadTriggered = true
                    loadPage(page = 1, append = false)
                }
            }
        }
    }

    fun selectTab(tab: WarrantiesTab) {
        if (_uiState.value.activeTab == tab) return
        _uiState.update {
            it.copy(
                activeTab = tab,
                items = emptyList(),
                totalCount = 0,
                page = 1,
                listError = null,
            )
        }
        loadPage(page = 1, append = false)
    }

    fun setBranchScoped(scoped: Boolean) {
        if (!_uiState.value.canViewAllBranches && !scoped) return
        if (_uiState.value.branchScoped == scoped) return
        _uiState.update {
            it.copy(
                branchScoped = scoped,
                items = emptyList(),
                totalCount = 0,
                missingSerialsTotalCount = null,
                page = 1,
                listError = null,
            )
        }
        loadPage(page = 1, append = false)
    }

    fun updateSearchQuery(query: String) {
        _uiState.update { it.copy(searchQuery = query) }
    }

    fun applySearch() {
        _uiState.update { it.copy(appliedSearchQuery = it.searchQuery) }
        loadPage(page = 1, append = false)
    }

    fun selectSerialStatus(status: String?) {
        val next = if (_uiState.value.selectedSerialStatus == status) null else status
        _uiState.update { it.copy(selectedSerialStatus = next) }
        loadPage(page = 1, append = false)
    }

    fun selectWarrantyStatus(status: String?) {
        val next = if (_uiState.value.selectedWarrantyStatus == status) null else status
        _uiState.update { it.copy(selectedWarrantyStatus = next) }
        loadPage(page = 1, append = false)
    }

    fun refresh() {
        loadPage(page = 1, append = false)
    }

    fun loadMore() {
        val state = _uiState.value
        if (state.isLoading || state.isLoadingMore || !state.hasMore) return
        loadPage(page = state.page + 1, append = true)
    }

    private fun loadPage(page: Int, append: Boolean) {
        val state = _uiState.value
        val reqSeq = ++listRequestSeq
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        val effectiveBranchId = if (state.branchScoped) state.activeBranchId else null

        _uiState.update {
            it.copy(
                isLoading = !append,
                isLoadingMore = append,
                listError = if (!append) null else it.listError,
            )
        }

        viewModelScope.launch {
            val res = when (state.activeTab) {
                WarrantiesTab.MISSING_SERIALS -> warrantiesRepository.listMissingSerials(
                    branchId = effectiveBranchId,
                    search = state.appliedSearchQuery,
                    page = page,
                    pageSize = state.pageSize,
                    expectedGeneration = capturedGen,
                )
                WarrantiesTab.ALL -> warrantiesRepository.listWarranties(
                    serialStatus = state.selectedSerialStatus,
                    warrantyStatus = state.selectedWarrantyStatus,
                    branchId = effectiveBranchId,
                    search = state.appliedSearchQuery,
                    page = page,
                    pageSize = state.pageSize,
                    expectedGeneration = capturedGen,
                )
            }

            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen || reqSeq != listRequestSeq) {
                return@launch
            }

            when (res) {
                is AppResult.Failure -> {
                    _uiState.update {
                        it.copy(
                            isLoading = false,
                            isLoadingMore = false,
                            listError = res.error,
                        )
                    }
                }
                is AppResult.Success -> {
                    val pageItems = res.value.items.orEmpty()
                    val total = res.value.totalCount ?: pageItems.size
                    _uiState.update { current ->
                        val merged = if (append) {
                            (current.items + pageItems).distinctBy { it.id ?: it.hashCode().toString() }
                        } else {
                            pageItems
                        }
                        val nextMissingCount = if (
                            current.activeTab == WarrantiesTab.MISSING_SERIALS &&
                            current.appliedSearchQuery.isBlank()
                        ) {
                            total
                        } else {
                            current.missingSerialsTotalCount
                        }
                        current.copy(
                            items = merged,
                            totalCount = total,
                            missingSerialsTotalCount = nextMissingCount,
                            page = res.value.page ?: page,
                            isLoading = false,
                            isLoadingMore = false,
                            listError = null,
                        )
                    }
                }
            }
        }
    }

    fun openDetail(registration: WarrantyRegistrationDto) {
        val id = registration.id ?: return
        val reqSeq = ++detailRequestSeq
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        _uiState.update {
            it.copy(
                selectedWarranty = registration,
                isDetailLoading = true,
                detailError = null,
                actionError = null,
            )
        }
        viewModelScope.launch {
            val res = warrantiesRepository.getWarrantyById(
                id = id,
                branchId = registration.branchId ?: _uiState.value.activeBranchId,
                expectedGeneration = capturedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen || reqSeq != detailRequestSeq) {
                return@launch
            }
            when (res) {
                is AppResult.Failure -> {
                    _uiState.update {
                        it.copy(isDetailLoading = false, detailError = res.error)
                    }
                }
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            selectedWarranty = res.value,
                            isDetailLoading = false,
                            detailError = null,
                            items = it.items.map { item -> if (item.id == res.value.id) res.value else item },
                        )
                    }
                }
            }
        }
    }

    fun closeDetail() {
        detailRequestSeq++
        _uiState.update {
            it.copy(
                selectedWarranty = null,
                isDetailLoading = false,
                detailError = null,
                actionError = null,
            )
        }
    }

    fun openAttachSerialDialog(registration: WarrantyRegistrationDto) {
        val id = registration.id ?: return
        if (!_uiState.value.canManageInventory) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "forbidden",
                        message = "You do not have permission (inventory:manage) to attach serial numbers.",
                    ),
                )
            }
            return
        }
        val pending = _uiState.value.pendingAttachDrafts[id]
        val draft = pending ?: AttachSerialDraft(
            registrationId = id,
            branchId = registration.branchId ?: _uiState.value.activeBranchId,
            serialNumber = registration.serialNumber.orEmpty(),
            activateWarranty = registration.warrantyStatus != WarrantyStatuses.ACTIVE &&
                registration.warrantyStatus != WarrantyStatuses.NOT_APPLICABLE &&
                registration.warrantyStatus != WarrantyStatuses.VOIDED,
        )
        _uiState.update {
            it.copy(
                attachSerialDraft = draft,
                actionError = null,
            )
        }
    }

    fun updateAttachSerialDraft(serialNumber: String? = null, activateWarranty: Boolean? = null) {
        _uiState.update { state ->
            val current = state.attachSerialDraft ?: return@update state
            if (current.isLockedForRetry) return@update state
            state.copy(
                attachSerialDraft = current.copy(
                    serialNumber = serialNumber ?: current.serialNumber,
                    activateWarranty = activateWarranty ?: current.activateWarranty,
                    lastError = null,
                ),
                actionError = null,
            )
        }
    }

    fun dismissAttachSerialDialog() {
        if (_uiState.value.isSubmitting) return
        _uiState.update { it.copy(attachSerialDraft = null, actionError = null) }
    }

    fun discardAttachRetryAttempt() {
        if (_uiState.value.isSubmitting) return
        _uiState.update { state ->
            val current = state.attachSerialDraft ?: return@update state
            state.copy(
                attachSerialDraft = current.copy(
                    idempotencyKey = null,
                    isLockedForRetry = false,
                    lastError = null,
                ),
                pendingAttachDrafts = state.pendingAttachDrafts - current.registrationId,
                actionError = null,
            )
        }
    }

    fun submitAttachSerial() {
        val state = _uiState.value
        if (state.isSubmitting) return
        val draft = state.attachSerialDraft ?: return
        if (!state.canManageInventory) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "forbidden",
                        message = "You do not have permission (inventory:manage) to attach serial numbers.",
                    ),
                )
            }
            return
        }
        val trimmedSerial = draft.serialNumber.trim()
        if (trimmedSerial.isEmpty()) {
            _uiState.update {
                it.copy(actionError = ApiError(code = "validation_error", message = "Serial number is required."))
            }
            return
        }
        if (trimmedSerial.contains('\u0000')) {
            _uiState.update {
                it.copy(actionError = ApiError(code = "validation_error", message = "Serial number cannot contain NUL characters."))
            }
            return
        }
        if (trimmedSerial.length > 512) {
            _uiState.update {
                it.copy(actionError = ApiError(code = "validation_error", message = "Serial number must be 512 characters or fewer."))
            }
            return
        }

        val idemKey = draft.idempotencyKey ?: UUID.randomUUID().toString()
        val frozen = draft.copy(
            serialNumber = trimmedSerial,
            idempotencyKey = idemKey,
            isLockedForRetry = true,
            lastError = null,
        )
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        _uiState.update {
            it.copy(
                isSubmitting = true,
                actionError = null,
                attachSerialDraft = frozen,
                pendingAttachDrafts = it.pendingAttachDrafts + (frozen.registrationId to frozen),
            )
        }

        viewModelScope.launch {
            val res = warrantiesRepository.attachSerial(
                id = frozen.registrationId,
                serialNumber = frozen.serialNumber,
                activateWarranty = frozen.activateWarranty,
                branchId = frozen.branchId,
                idempotencyKey = idemKey,
                expectedGeneration = capturedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen) {
                _uiState.update { it.copy(isSubmitting = false) }
                return@launch
            }
            when (res) {
                is AppResult.Success -> {
                    val updated = res.value
                    detailRequestSeq++
                    _uiState.update { current ->
                        current.copy(
                            isSubmitting = false,
                            isDetailLoading = false,
                            attachSerialDraft = null,
                            pendingAttachDrafts = current.pendingAttachDrafts - frozen.registrationId,
                            actionError = null,
                            selectedWarranty = if (current.selectedWarranty?.id == updated.id) updated else current.selectedWarranty,
                            items = current.items.map { if (it.id == updated.id) updated else it },
                        )
                    }
                    _events.tryEmit(
                        if (updated.warrantyStatus == WarrantyStatuses.ACTIVE && frozen.activateWarranty) {
                            WarrantyEvent.SERIAL_ATTACHED_AND_ACTIVATED
                        } else {
                            WarrantyEvent.SERIAL_ATTACHED
                        },
                    )
                    loadPage(page = 1, append = false)
                }
                is AppResult.Failure -> {
                    val ambiguous = res.error.isAmbiguousOutcome()
                    val nextDraft = if (ambiguous) {
                        frozen.copy(lastError = res.error)
                    } else {
                        frozen.copy(idempotencyKey = null, isLockedForRetry = false, lastError = res.error)
                    }
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            attachSerialDraft = nextDraft,
                            pendingAttachDrafts = if (ambiguous) {
                                it.pendingAttachDrafts + (frozen.registrationId to nextDraft)
                            } else {
                                it.pendingAttachDrafts - frozen.registrationId
                            },
                            actionError = res.error,
                        )
                    }
                }
            }
        }
    }

    fun openActivateWarrantyDialog(registration: WarrantyRegistrationDto) {
        val id = registration.id ?: return
        if (!_uiState.value.canManageInventory) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "forbidden",
                        message = "You do not have permission (inventory:manage) to activate warranties.",
                    ),
                )
            }
            return
        }
        val pending = _uiState.value.pendingActivateDrafts[id]
        val draft = pending ?: ActivateWarrantyDraft(
            registrationId = id,
            branchId = registration.branchId ?: _uiState.value.activeBranchId,
            warrantyMonthsOverrideText = registration.warrantyMonths?.toString().orEmpty(),
        )
        _uiState.update {
            it.copy(
                activateWarrantyDraft = draft,
                actionError = null,
            )
        }
    }

    fun updateActivateWarrantyDraft(monthsOverrideText: String) {
        _uiState.update { state ->
            val current = state.activateWarrantyDraft ?: return@update state
            if (current.isLockedForRetry) return@update state
            state.copy(
                activateWarrantyDraft = current.copy(
                    warrantyMonthsOverrideText = monthsOverrideText,
                    lastError = null,
                ),
                actionError = null,
            )
        }
    }

    fun dismissActivateWarrantyDialog() {
        if (_uiState.value.isSubmitting) return
        _uiState.update { it.copy(activateWarrantyDraft = null, actionError = null) }
    }

    fun discardActivateRetryAttempt() {
        if (_uiState.value.isSubmitting) return
        _uiState.update { state ->
            val current = state.activateWarrantyDraft ?: return@update state
            state.copy(
                activateWarrantyDraft = current.copy(
                    idempotencyKey = null,
                    isLockedForRetry = false,
                    lastError = null,
                ),
                pendingActivateDrafts = state.pendingActivateDrafts - current.registrationId,
                actionError = null,
            )
        }
    }

    fun submitActivateWarranty() {
        val state = _uiState.value
        if (state.isSubmitting) return
        val draft = state.activateWarrantyDraft ?: return
        if (!state.canManageInventory) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "forbidden",
                        message = "You do not have permission (inventory:manage) to activate warranties.",
                    ),
                )
            }
            return
        }
        val selected = state.selectedWarranty?.takeIf { it.id == draft.registrationId }
            ?: state.items.firstOrNull { it.id == draft.registrationId }
        if (selected != null && selected.requiresSerialForWarranty == true && selected.serialNumber.isNullOrBlank()) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "serial_required_for_warranty",
                        message = "Attach the required serial number before activating this warranty.",
                    ),
                )
            }
            return
        }
        if (selected != null && selected.warrantyStatus == WarrantyStatuses.VOIDED) {
            _uiState.update {
                it.copy(actionError = ApiError(code = "warranty_voided", message = "Voided warranties cannot be activated."))
            }
            return
        }
        if (selected != null && selected.warrantyStatus == WarrantyStatuses.ACTIVE) {
            _uiState.update {
                it.copy(actionError = ApiError(code = "warranty_already_active", message = "Warranty is already active."))
            }
            return
        }

        val trimmedMonths = draft.warrantyMonthsOverrideText.trim()
        val parsedMonths = if (trimmedMonths.isEmpty()) {
            null
        } else {
            val value = trimmedMonths.toIntOrNull()
            if (value == null || value < 1 || value > WarrantyStatuses.MAX_WARRANTY_MONTHS) {
                _uiState.update {
                    it.copy(
                        actionError = ApiError(
                            code = "validation_error",
                            message = "Warranty months must be between 1 and ${WarrantyStatuses.MAX_WARRANTY_MONTHS}.",
                        ),
                    )
                }
                return
            }
            value
        }

        val idemKey = draft.idempotencyKey ?: UUID.randomUUID().toString()
        val frozen = draft.copy(
            warrantyMonthsOverrideText = trimmedMonths,
            idempotencyKey = idemKey,
            isLockedForRetry = true,
            lastError = null,
        )
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        _uiState.update {
            it.copy(
                isSubmitting = true,
                actionError = null,
                activateWarrantyDraft = frozen,
                pendingActivateDrafts = it.pendingActivateDrafts + (frozen.registrationId to frozen),
            )
        }

        viewModelScope.launch {
            val res = warrantiesRepository.activateWarranty(
                id = frozen.registrationId,
                warrantyMonthsOverride = parsedMonths,
                branchId = frozen.branchId,
                idempotencyKey = idemKey,
                expectedGeneration = capturedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen) {
                _uiState.update { it.copy(isSubmitting = false) }
                return@launch
            }
            when (res) {
                is AppResult.Success -> {
                    val updated = res.value
                    detailRequestSeq++
                    _uiState.update { current ->
                        current.copy(
                            isSubmitting = false,
                            isDetailLoading = false,
                            activateWarrantyDraft = null,
                            pendingActivateDrafts = current.pendingActivateDrafts - frozen.registrationId,
                            actionError = null,
                            selectedWarranty = if (current.selectedWarranty?.id == updated.id) updated else current.selectedWarranty,
                            items = current.items.map { if (it.id == updated.id) updated else it },
                        )
                    }
                    _events.tryEmit(WarrantyEvent.WARRANTY_ACTIVATED)
                    loadPage(page = 1, append = false)
                }
                is AppResult.Failure -> {
                    val ambiguous = res.error.isAmbiguousOutcome()
                    val nextDraft = if (ambiguous) {
                        frozen.copy(lastError = res.error)
                    } else {
                        frozen.copy(idempotencyKey = null, isLockedForRetry = false, lastError = res.error)
                    }
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            activateWarrantyDraft = nextDraft,
                            pendingActivateDrafts = if (ambiguous) {
                                it.pendingActivateDrafts + (frozen.registrationId to nextDraft)
                            } else {
                                it.pendingActivateDrafts - frozen.registrationId
                            },
                            actionError = res.error,
                        )
                    }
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
}
