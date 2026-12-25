package com.muhaasib.app.ui.openingbalances

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.ImportResult
import com.muhaasib.app.api.generated.models.OpeningBalanceBatchDetailDto
import com.muhaasib.app.api.generated.models.OpeningBalanceBatchSummaryDto
import com.muhaasib.app.api.generated.models.OpeningBalanceCategoryControlTotalInput
import com.muhaasib.app.api.generated.models.OpeningBalanceJournalEntryDto
import com.muhaasib.app.api.generated.models.OpeningBalanceReconciliationReportDto
import com.muhaasib.app.api.generated.models.OpeningBalanceSessionDto
import com.muhaasib.app.api.generated.models.OpeningBalanceStatusDto
import com.muhaasib.app.api.generated.models.SupplierInvoiceImportLine
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.ExportFilePayload
import com.muhaasib.app.data.repository.OpeningBalanceBatchStatuses
import com.muhaasib.app.data.repository.OpeningBalanceCategories
import com.muhaasib.app.data.repository.OpeningBalanceFileValidator
import com.muhaasib.app.data.repository.OpeningBalanceLimits
import com.muhaasib.app.data.repository.OpeningBalanceMoneyParser
import com.muhaasib.app.data.repository.OpeningBalancesRepository
import com.muhaasib.app.data.repository.SupplierDto
import com.muhaasib.app.data.repository.SupplierInvoiceCsvParser
import com.muhaasib.app.data.repository.SuppliersAndPurchasesRepository
import com.muhaasib.app.data.repository.toSessionDto
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import java.math.BigDecimal
import java.math.RoundingMode
import java.nio.charset.StandardCharsets
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.util.UUID
import java.util.concurrent.atomic.AtomicLong
import javax.inject.Inject

enum class OpeningBalancesTab {
    WIZARD,
    BATCHES,
    RECONCILIATION,
    JOURNAL,
    SUPPLIER_IMPORT,
}

enum class OpeningBalanceWizardStep {
    READINESS_AND_SESSION,
    CATEGORY_ENTRY,
    RECONCILE_AND_SIGNOFF,
}

enum class OpeningBalanceEntryMode {
    UPLOAD_FILE,
    MANUAL_ROWS,
}

data class ManualDraftRow(
    val id: String = UUID.randomUUID().toString(),
    val fields: Map<String, String> = emptyMap(),
)

data class SelectedImportFile(
    val fileName: String,
    val contentType: String?,
    val bytes: ByteArray,
) {
    override fun equals(other: Any?): Boolean {
        if (this === other) return true
        if (other !is SelectedImportFile) return false
        return fileName == other.fileName && contentType == other.contentType && bytes.contentEquals(other.bytes)
    }

    override fun hashCode(): Int {
        var result = fileName.hashCode()
        result = 31 * result + (contentType?.hashCode() ?: 0)
        result = 31 * result + bytes.contentHashCode()
        return result
    }
}

data class SupplierInvoiceLineDraft(
    val id: String = UUID.randomUUID().toString(),
    val productNameRaw: String = "",
    val hsnCode: String = "",
    val qty: String = "1",
    val rate: String = "0.00",
    val imei: String = "",
)

sealed interface OpeningBalanceConfirmation {
    data class CommitBatch(
        val batchId: String,
        val batchNumber: String,
        val category: String,
        val totalRows: Int,
        val totalAmount: BigDecimal,
    ) : OpeningBalanceConfirmation

    data class DiscardBatch(
        val batchId: String,
        val batchNumber: String,
    ) : OpeningBalanceConfirmation

    data class SignOff(
        val notes: String?,
    ) : OpeningBalanceConfirmation

    data class ImportSupplierInvoice(
        val branchId: String,
        val branchName: String,
        val supplierId: String,
        val supplierName: String,
        val invoiceNo: String,
        val invoiceDate: String,
        val sourceRef: String,
        val lines: List<SupplierInvoiceImportLine>,
        val recheckCatalog: Boolean = false,
    ) : OpeningBalanceConfirmation
}

sealed interface OpeningBalancesEvent {
    data class ShareTemplate(val payload: ExportFilePayload) : OpeningBalancesEvent
    data class SessionSaved(val asOfDate: String) : OpeningBalancesEvent
    data class BatchStaged(val batchNumber: String) : OpeningBalancesEvent
    data class BatchCommitted(val batchNumber: String) : OpeningBalancesEvent
    data class BatchDiscarded(val batchNumber: String) : OpeningBalancesEvent
    data object SignedOff : OpeningBalancesEvent
    data class SupplierInvoiceCsvLoaded(val count: Int, val fileName: String) : OpeningBalancesEvent
    data class SupplierInvoiceImported(val status: String, val purchasesCreated: Int) : OpeningBalancesEvent
}

data class OpeningBalancesUiState(
    val isOwner: Boolean = false,
    val activeBranchId: String? = null,
    val activeBranchName: String? = null,
    val selectedTab: OpeningBalancesTab = OpeningBalancesTab.WIZARD,
    val wizardStep: OpeningBalanceWizardStep = OpeningBalanceWizardStep.READINESS_AND_SESSION,

    // Status & session configuration
    val isLoadingStatus: Boolean = false,
    val status: OpeningBalanceStatusDto? = null,
    val session: OpeningBalanceSessionDto? = null,
    val statusError: ApiError? = null,
    val asOfDateInput: String = "",
    val controlTotalInputs: Map<String, String> = OpeningBalanceCategories.codes.associateWith { "0.00" },
    val isSavingSession: Boolean = false,

    // Category entry & staging
    val selectedCategory: String = OpeningBalanceCategories.CUSTOMERS,
    val entryMode: OpeningBalanceEntryMode = OpeningBalanceEntryMode.UPLOAD_FILE,
    val selectedFile: SelectedImportFile? = null,
    val manualRowsByCategory: Map<String, List<ManualDraftRow>> = mapOf(
        OpeningBalanceCategories.CUSTOMERS to listOf(ManualDraftRow()),
    ),
    val isStagingBatch: Boolean = false,
    val isDownloadingTemplate: Boolean = false,
    val lastDownloadedTemplateName: String? = null,

    // Batches list & detail preview
    val batchCategoryFilter: String? = null,
    val batchStatusFilter: String? = null,
    val isLoadingBatches: Boolean = false,
    val batches: List<OpeningBalanceBatchSummaryDto> = emptyList(),
    val batchesError: ApiError? = null,
    val isLoadingBatchDetail: Boolean = false,
    val selectedBatchDetail: OpeningBalanceBatchDetailDto? = null,
    val batchDetailError: ApiError? = null,
    val isCommittingBatch: Boolean = false,
    val isDiscardingBatch: Boolean = false,

    // Reconciliation & sign-off
    val isLoadingReconciliation: Boolean = false,
    val reconciliation: OpeningBalanceReconciliationReportDto? = null,
    val reconciliationError: ApiError? = null,
    val signOffNotesInput: String = "",
    val isSigningOff: Boolean = false,

    // Journal
    val journalCategoryFilter: String? = null,
    val journalBatchIdFilter: String? = null,
    val isLoadingJournal: Boolean = false,
    val journalEntries: List<OpeningBalanceJournalEntryDto> = emptyList(),
    val journalError: ApiError? = null,

    // Supplier invoice import (ImportsController)
    val isLoadingSuppliers: Boolean = false,
    val suppliers: List<SupplierDto> = emptyList(),
    val suppliersError: ApiError? = null,
    val selectedSupplierId: String = "",
    val supplierInvoiceNo: String = "",
    val supplierInvoiceDate: String = "",
    val supplierSourceRef: String = "",
    val supplierInvoiceLines: List<SupplierInvoiceLineDraft> = listOf(SupplierInvoiceLineDraft()),
    val isImportingSupplierInvoice: Boolean = false,
    val lastSupplierImportResult: ImportResult? = null,
    val supplierImportError: ApiError? = null,

    // Global action error & irreversible confirmation dialog
    val actionError: ApiError? = null,
    val pendingConfirmation: OpeningBalanceConfirmation? = null,
) {
    val onboardingCompleted: Boolean
        get() = status?.onboardingCompleted == true ||
            session?.status.equals("Completed", ignoreCase = true) ||
            reconciliation?.status.equals("Completed", ignoreCase = true)

    val currentManualRows: List<ManualDraftRow>
        get() = manualRowsByCategory[selectedCategory].orEmpty().ifEmpty { listOf(ManualDraftRow()) }

    val isBusyMutating: Boolean
        get() = isSavingSession || isStagingBatch || isCommittingBatch || isDiscardingBatch ||
            isSigningOff || isImportingSupplierInvoice
}

private data class IdempotencySlot(
    val fingerprint: String,
    val key: UUID,
)

@HiltViewModel
class OpeningBalancesViewModel @Inject constructor(
    private val repository: OpeningBalancesRepository,
    private val suppliersRepository: SuppliersAndPurchasesRepository,
    private val authRepository: AuthRepository,
    private val clock: ClockProvider,
) : ViewModel() {

    private val todayString: String
        get() = Instant.ofEpochMilli(clock.nowEpochMs())
            .atZone(ZoneId.systemDefault())
            .toLocalDate()
            .toString()

    private val _uiState = MutableStateFlow(
        OpeningBalancesUiState(
            asOfDateInput = todayString,
            supplierInvoiceDate = todayString,
        ),
    )
    val uiState: StateFlow<OpeningBalancesUiState> = _uiState

    private val _events = Channel<OpeningBalancesEvent>(Channel.BUFFERED)
    val events: Flow<OpeningBalancesEvent> = _events.receiveAsFlow()

    private val statusSeq = AtomicLong(0)
    private val batchesSeq = AtomicLong(0)
    private val batchDetailSeq = AtomicLong(0)
    private val reconSeq = AtomicLong(0)
    private val journalSeq = AtomicLong(0)
    private val suppliersSeq = AtomicLong(0)

    private var activeBatchDetailRequestBatchId: String? = null
    private var observedGeneration: Long? = null
    private var controlTotalsDirty: Boolean = false
    private var sessionIdemSlot: IdempotencySlot? = null
    private var stageFileIdemSlot: IdempotencySlot? = null
    private var stageManualIdemSlot: IdempotencySlot? = null
    private var commitIdemSlot: IdempotencySlot? = null
    private var signOffIdemSlot: IdempotencySlot? = null
    private var supplierImportIdemSlot: IdempotencySlot? = null

    init {
        viewModelScope.launch {
            combine(
                authRepository.session,
                authRepository.observeBranches(),
            ) { session, branches ->
                Triple(authRepository.sessionSnapshotWithGeneration().first, session, branches)
            }.collect { (gen, session, branches) ->
                val isOwner = session?.isOwner == true
                val activeBranch = AuthRepository.resolveDisplayedActiveBranch(session, branches)
                if (observedGeneration != null && observedGeneration != gen) {
                    resetIdempotencySlots()
                    controlTotalsDirty = false
                    _uiState.value = OpeningBalancesUiState(
                        isOwner = isOwner,
                        activeBranchId = activeBranch?.id,
                        activeBranchName = activeBranch?.name,
                        asOfDateInput = todayString,
                        supplierInvoiceDate = todayString,
                    )
                } else {
                    _uiState.update { state ->
                        val nextBranchId = activeBranch?.id
                        if (!isOwner) {
                            OpeningBalancesUiState(
                                isOwner = false,
                                activeBranchId = nextBranchId,
                                activeBranchName = activeBranch?.name,
                                asOfDateInput = todayString,
                                supplierInvoiceDate = todayString,
                            )
                        } else {
                            // Drop any pending supplier-import confirmation if the active shop changed.
                            val pending = state.pendingConfirmation
                            val nextPending = if (
                                pending is OpeningBalanceConfirmation.ImportSupplierInvoice &&
                                pending.branchId != nextBranchId
                            ) {
                                null
                            } else {
                                pending
                            }
                            state.copy(
                                isOwner = true,
                                activeBranchId = nextBranchId,
                                activeBranchName = activeBranch?.name,
                                pendingConfirmation = nextPending,
                            )
                        }
                    }
                }
                observedGeneration = gen
            }
        }
    }

    private fun resetIdempotencySlots() {
        sessionIdemSlot = null
        stageFileIdemSlot = null
        stageManualIdemSlot = null
        commitIdemSlot = null
        signOffIdemSlot = null
        supplierImportIdemSlot = null
    }

    private fun resolveIdempotencyKey(
        current: IdempotencySlot?,
        fingerprint: String,
        assign: (IdempotencySlot) -> Unit,
    ): UUID {
        if (current != null && current.fingerprint == fingerprint) {
            return current.key
        }
        val created = IdempotencySlot(fingerprint, UUID.randomUUID())
        assign(created)
        return created.key
    }

    private fun clearIfDefinitiveRejection(error: ApiError, clear: () -> Unit) {
        if (error.isDefinitivePreCommitRejection()) {
            clear()
        }
    }

    private fun handleMutationFailure(error: ApiError, clearIdem: (() -> Unit)? = null) {
        if (clearIdem != null) {
            clearIfDefinitiveRejection(error, clearIdem)
        }
        if (error.code == "opening_balance_already_closed") {
            loadStatus()
            loadReconciliation()
        }
    }

    private fun requireOwnerSessionGeneration(): Long? {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null || !session.isOwner) return null
        return gen
    }

    // ─── Navigation & Tab Selection ───────────────────────────────────────────

    fun selectTab(tab: OpeningBalancesTab) {
        _uiState.update { it.copy(selectedTab = tab) }
        refreshActiveSection()
    }

    fun selectWizardStep(step: OpeningBalanceWizardStep) {
        _uiState.update { it.copy(wizardStep = step) }
        when (step) {
            OpeningBalanceWizardStep.READINESS_AND_SESSION -> loadStatus()
            OpeningBalanceWizardStep.CATEGORY_ENTRY -> {
                loadStatus()
                loadReconciliation()
            }
            OpeningBalanceWizardStep.RECONCILE_AND_SIGNOFF -> {
                loadStatus()
                loadReconciliation()
            }
        }
    }

    fun refreshActiveSection() {
        if (requireOwnerSessionGeneration() == null) return
        when (_uiState.value.selectedTab) {
            OpeningBalancesTab.WIZARD -> {
                loadStatus()
                loadReconciliation()
            }
            OpeningBalancesTab.BATCHES -> {
                loadStatus()
                loadBatches()
            }
            OpeningBalancesTab.RECONCILIATION -> {
                loadStatus()
                loadReconciliation()
            }
            OpeningBalancesTab.JOURNAL -> loadJournal()
            OpeningBalancesTab.SUPPLIER_IMPORT -> loadSuppliers()
        }
    }

    // ─── Status & Session Configuration ───────────────────────────────────────

    fun loadStatus() {
        val gen = requireOwnerSessionGeneration() ?: return
        val seq = statusSeq.incrementAndGet()
        _uiState.update { it.copy(isLoadingStatus = true, statusError = null) }
        viewModelScope.launch {
            when (val res = repository.getStatus(expectedGeneration = gen)) {
                is AppResult.Success -> {
                    if (seq != statusSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    val dto = res.value
                    val sessionDto = dto.session?.toSessionDto()
                    _uiState.update { state ->
                        val syncedTotals = if (!controlTotalsDirty && sessionDto != null) {
                            val map = OpeningBalanceCategories.codes.associateWith { "0.00" }.toMutableMap()
                            sessionDto.enteredControlTotals.orEmpty().forEach { item ->
                                val code = item.category?.let { OpeningBalanceCategories.metaFor(it)?.code } ?: return@forEach
                                val amt = (item.enteredTotal ?: BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
                                map[code] = amt.toPlainString()
                            }
                            map
                        } else {
                            state.controlTotalInputs
                        }
                        val nextDate = if (!controlTotalsDirty && !sessionDto?.asOfDate.isNullOrBlank()) {
                            sessionDto!!.asOfDate!!
                        } else {
                            state.asOfDateInput
                        }
                        state.copy(
                            isLoadingStatus = false,
                            status = dto,
                            session = sessionDto,
                            asOfDateInput = nextDate,
                            controlTotalInputs = syncedTotals,
                            statusError = null,
                        )
                    }
                }
                is AppResult.Failure -> {
                    if (seq != statusSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    _uiState.update { it.copy(isLoadingStatus = false, statusError = res.error) }
                }
            }
        }
    }

    fun setAsOfDateInput(value: String) {
        controlTotalsDirty = true
        _uiState.update { it.copy(asOfDateInput = value, actionError = null) }
    }

    fun setControlTotalInput(category: String, value: String) {
        controlTotalsDirty = true
        _uiState.update { state ->
            state.copy(
                controlTotalInputs = state.controlTotalInputs.toMutableMap().apply { put(category, value) },
                actionError = null,
            )
        }
    }

    fun saveSession() {
        val gen = requireOwnerSessionGeneration() ?: return
        val snapshot = _uiState.value
        if (snapshot.isSavingSession) return
        if (snapshot.onboardingCompleted) return

        val dateText = snapshot.asOfDateInput.trim()
        val parsedDate = runCatching { LocalDate.parse(dateText) }.getOrNull()
        if (parsedDate == null) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "invalid_date",
                        message = "Enter a valid as-of date in YYYY-MM-DD format.",
                    ),
                )
            }
            return
        }

        val inputs = mutableListOf<OpeningBalanceCategoryControlTotalInput>()
        for (code in OpeningBalanceCategories.codes) {
            val raw = snapshot.controlTotalInputs[code].orEmpty()
            val amt = OpeningBalanceMoneyParser.parseNonNegative(raw)
            if (amt == null) {
                _uiState.update {
                    it.copy(
                        actionError = ApiError(
                            code = "invalid_opening_balance_amount",
                            message = "$code: enter a valid non-negative amount with up to 2 decimal places.",
                        ),
                    )
                }
                return
            }
            inputs.add(OpeningBalanceCategoryControlTotalInput(category = code, enteredTotal = amt))
        }

        val fingerprint = buildJsonObject {
            put("asOfDate", JsonPrimitive(parsedDate.toString()))
            put(
                "controlTotals",
                buildJsonArray {
                    inputs.forEach { item ->
                        add(
                            buildJsonArray {
                                add(JsonPrimitive(item.category.orEmpty()))
                                add(JsonPrimitive(item.enteredTotal?.toPlainString().orEmpty()))
                            },
                        )
                    }
                },
            )
        }.toString()
        val idemKey = resolveIdempotencyKey(sessionIdemSlot, fingerprint) { sessionIdemSlot = it }

        _uiState.update { it.copy(isSavingSession = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = repository.configureSession(
                    asOfDate = parsedDate.toString(),
                    controlTotals = inputs,
                    idempotencyKey = idemKey,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    sessionIdemSlot = null
                    controlTotalsDirty = false
                    _uiState.update {
                        it.copy(
                            isSavingSession = false,
                            session = res.value,
                            asOfDateInput = res.value.asOfDate ?: parsedDate.toString(),
                            actionError = null,
                        )
                    }
                    _events.trySend(OpeningBalancesEvent.SessionSaved(res.value.asOfDate ?: parsedDate.toString()))
                    loadStatus()
                    loadReconciliation()
                }
                is AppResult.Failure -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    handleMutationFailure(res.error) { sessionIdemSlot = null }
                    _uiState.update { it.copy(isSavingSession = false, actionError = res.error) }
                }
            }
        }
    }

    // ─── Template Downloads ───────────────────────────────────────────────────

    fun downloadCombinedWorkbookTemplate() {
        val gen = requireOwnerSessionGeneration() ?: return
        if (_uiState.value.isDownloadingTemplate) return
        _uiState.update { it.copy(isDownloadingTemplate = true, actionError = null) }
        viewModelScope.launch {
            when (val res = repository.downloadCombinedWorkbookTemplate(expectedGeneration = gen)) {
                is AppResult.Success -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    _uiState.update {
                        it.copy(
                            isDownloadingTemplate = false,
                            lastDownloadedTemplateName = res.value.fileName,
                        )
                    }
                    _events.trySend(OpeningBalancesEvent.ShareTemplate(res.value))
                }
                is AppResult.Failure -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    _uiState.update { it.copy(isDownloadingTemplate = false, actionError = res.error) }
                }
            }
        }
    }

    fun downloadCategoryTemplate(category: String, format: String) {
        val gen = requireOwnerSessionGeneration() ?: return
        if (_uiState.value.isDownloadingTemplate) return
        _uiState.update { it.copy(isDownloadingTemplate = true, actionError = null) }
        viewModelScope.launch {
            when (val res = repository.downloadCategoryTemplate(category, format, expectedGeneration = gen)) {
                is AppResult.Success -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    _uiState.update {
                        it.copy(
                            isDownloadingTemplate = false,
                            lastDownloadedTemplateName = res.value.fileName,
                        )
                    }
                    _events.trySend(OpeningBalancesEvent.ShareTemplate(res.value))
                }
                is AppResult.Failure -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    _uiState.update { it.copy(isDownloadingTemplate = false, actionError = res.error) }
                }
            }
        }
    }

    fun reportFileError(error: ApiError) {
        _uiState.update { it.copy(actionError = error) }
    }

    // ─── Category Entry & Staging ─────────────────────────────────────────────

    fun selectCategory(category: String) {
        val canonical = OpeningBalanceCategories.metaFor(category)?.code ?: return
        _uiState.update { state ->
            val updatedManual = if (canonical in state.manualRowsByCategory) {
                state.manualRowsByCategory
            } else {
                state.manualRowsByCategory + (canonical to listOf(ManualDraftRow()))
            }
            state.copy(
                selectedCategory = canonical,
                manualRowsByCategory = updatedManual,
                actionError = null,
            )
        }
    }

    fun setEntryMode(mode: OpeningBalanceEntryMode) {
        _uiState.update { it.copy(entryMode = mode, actionError = null) }
    }

    fun setSelectedImportFile(file: SelectedImportFile?) {
        if (file != null) {
            val validationError = OpeningBalanceFileValidator.validate(file.fileName, file.bytes)
            if (validationError != null) {
                _uiState.update { it.copy(selectedFile = null, actionError = validationError) }
                return
            }
        }
        _uiState.update { it.copy(selectedFile = file, actionError = null) }
    }

    fun addManualRow() {
        _uiState.update { state ->
            val cat = state.selectedCategory
            val rows = state.manualRowsByCategory[cat].orEmpty()
            if (rows.size >= OpeningBalanceLimits.MAX_ROWS_PER_BATCH) return@update state
            state.copy(
                manualRowsByCategory = state.manualRowsByCategory + (cat to (rows + ManualDraftRow())),
                actionError = null,
            )
        }
    }

    fun removeManualRow(rowId: String) {
        _uiState.update { state ->
            val cat = state.selectedCategory
            val remaining = state.manualRowsByCategory[cat].orEmpty().filterNot { it.id == rowId }
            val next = remaining.ifEmpty { listOf(ManualDraftRow()) }
            state.copy(
                manualRowsByCategory = state.manualRowsByCategory + (cat to next),
                actionError = null,
            )
        }
    }

    fun updateManualRowField(rowId: String, field: String, value: String) {
        _uiState.update { state ->
            val cat = state.selectedCategory
            val rows = state.manualRowsByCategory[cat].orEmpty().ifEmpty { listOf(ManualDraftRow()) }
            val updated = rows.map { row ->
                if (row.id == rowId) {
                    row.copy(fields = row.fields.toMutableMap().apply { put(field, value) })
                } else {
                    row
                }
            }
            state.copy(
                manualRowsByCategory = state.manualRowsByCategory + (cat to updated),
                actionError = null,
            )
        }
    }

    fun stageSelectedFile() {
        val gen = requireOwnerSessionGeneration() ?: return
        val snapshot = _uiState.value
        if (snapshot.isStagingBatch || snapshot.onboardingCompleted) return
        val file = snapshot.selectedFile
        if (file == null) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "opening_balance_file_empty",
                        message = "Pick a .csv or .xlsx file before uploading.",
                    ),
                )
            }
            return
        }
        val validationError = OpeningBalanceFileValidator.validate(file.fileName, file.bytes)
        if (validationError != null) {
            _uiState.update { it.copy(actionError = validationError) }
            return
        }
        val dateText = snapshot.asOfDateInput.trim().takeIf { it.isNotEmpty() }
        if (dateText != null && runCatching { LocalDate.parse(dateText) }.isFailure) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "invalid_date",
                        message = "Enter a valid as-of date in YYYY-MM-DD format.",
                    ),
                )
            }
            return
        }

        val shaHash = java.security.MessageDigest.getInstance("SHA-256")
            .digest(file.bytes)
            .joinToString("") { "%02x".format(it) }
        val fingerprint = buildJsonArray {
            add(JsonPrimitive(snapshot.selectedCategory))
            add(JsonPrimitive(dateText.orEmpty()))
            add(JsonPrimitive(file.fileName))
            add(JsonPrimitive(shaHash))
        }.toString()
        val idemKey = resolveIdempotencyKey(stageFileIdemSlot, fingerprint) { stageFileIdemSlot = it }

        _uiState.update { it.copy(isStagingBatch = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = repository.stageFileImport(
                    category = snapshot.selectedCategory,
                    fileName = file.fileName,
                    bytes = file.bytes,
                    asOfDate = dateText,
                    idempotencyKey = idemKey,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    stageFileIdemSlot = null
                    _uiState.update {
                        it.copy(
                            isStagingBatch = false,
                            selectedBatchDetail = res.value,
                            selectedFile = null,
                            batchDetailError = null,
                            actionError = null,
                        )
                    }
                    _events.trySend(OpeningBalancesEvent.BatchStaged(res.value.summary?.batchNumber.orEmpty()))
                    loadStatus()
                    loadBatches()
                    loadReconciliation()
                }
                is AppResult.Failure -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    handleMutationFailure(res.error) { stageFileIdemSlot = null }
                    _uiState.update { it.copy(isStagingBatch = false, actionError = res.error) }
                }
            }
        }
    }

    fun stageManualRows() {
        val gen = requireOwnerSessionGeneration() ?: return
        val snapshot = _uiState.value
        if (snapshot.isStagingBatch || snapshot.onboardingCompleted) return
        val dateText = snapshot.asOfDateInput.trim().takeIf { it.isNotEmpty() }
        if (dateText != null && runCatching { LocalDate.parse(dateText) }.isFailure) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "invalid_date",
                        message = "Enter a valid as-of date in YYYY-MM-DD format.",
                    ),
                )
            }
            return
        }
        val rows = snapshot.currentManualRows
            .map { row ->
                row.fields
                    .mapValues { (_, v) -> v.trim() }
                    .filterValues { it.isNotEmpty() }
            }
            .filter { it.isNotEmpty() }

        if (rows.isEmpty()) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "opening_balance_file_empty",
                        message = "Enter at least one populated row before staging.",
                    ),
                )
            }
            return
        }

        val fingerprint = buildJsonObject {
            put("category", JsonPrimitive(snapshot.selectedCategory))
            put("asOfDate", JsonPrimitive(dateText.orEmpty()))
            put(
                "rows",
                buildJsonArray {
                    rows.forEach { row ->
                        add(
                            JsonObject(
                                row.entries
                                    .sortedBy { it.key }
                                    .associate { (k, v) -> k to JsonPrimitive(v) },
                            ),
                        )
                    }
                },
            )
        }.toString()
        val idemKey = resolveIdempotencyKey(stageManualIdemSlot, fingerprint) { stageManualIdemSlot = it }

        _uiState.update { it.copy(isStagingBatch = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = repository.stageManualBatch(
                    category = snapshot.selectedCategory,
                    asOfDate = dateText,
                    rows = rows,
                    idempotencyKey = idemKey,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    stageManualIdemSlot = null
                    _uiState.update { state ->
                        state.copy(
                            isStagingBatch = false,
                            selectedBatchDetail = res.value,
                            manualRowsByCategory = state.manualRowsByCategory + (snapshot.selectedCategory to listOf(ManualDraftRow())),
                            batchDetailError = null,
                            actionError = null,
                        )
                    }
                    _events.trySend(OpeningBalancesEvent.BatchStaged(res.value.summary?.batchNumber.orEmpty()))
                    loadStatus()
                    loadBatches()
                    loadReconciliation()
                }
                is AppResult.Failure -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    handleMutationFailure(res.error) { stageManualIdemSlot = null }
                    _uiState.update { it.copy(isStagingBatch = false, actionError = res.error) }
                }
            }
        }
    }

    // ─── Batches, Preview, Commit & Discard ───────────────────────────────────

    fun setBatchCategoryFilter(category: String?) {
        _uiState.update { it.copy(batchCategoryFilter = category) }
        loadBatches()
    }

    fun setBatchStatusFilter(status: String?) {
        _uiState.update { it.copy(batchStatusFilter = status) }
        loadBatches()
    }

    fun loadBatches() {
        val gen = requireOwnerSessionGeneration() ?: return
        val seq = batchesSeq.incrementAndGet()
        val snapshot = _uiState.value
        _uiState.update { it.copy(isLoadingBatches = true, batchesError = null) }
        viewModelScope.launch {
            when (
                val res = repository.getBatches(
                    category = snapshot.batchCategoryFilter,
                    status = snapshot.batchStatusFilter,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> {
                    if (seq != batchesSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    _uiState.update { it.copy(isLoadingBatches = false, batches = res.value, batchesError = null) }
                }
                is AppResult.Failure -> {
                    if (seq != batchesSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    _uiState.update { it.copy(isLoadingBatches = false, batchesError = res.error) }
                }
            }
        }
    }

    fun openBatchDetail(batchId: String) {
        val gen = requireOwnerSessionGeneration() ?: return
        val seq = batchDetailSeq.incrementAndGet()
        activeBatchDetailRequestBatchId = batchId
        _uiState.update { it.copy(isLoadingBatchDetail = true, batchDetailError = null) }
        viewModelScope.launch {
            when (val res = repository.getBatchById(batchId = batchId, expectedGeneration = gen)) {
                is AppResult.Success -> {
                    if (seq != batchDetailSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    activeBatchDetailRequestBatchId = null
                    _uiState.update {
                        it.copy(
                            isLoadingBatchDetail = false,
                            selectedBatchDetail = res.value,
                            batchDetailError = null,
                        )
                    }
                }
                is AppResult.Failure -> {
                    if (seq != batchDetailSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    activeBatchDetailRequestBatchId = null
                    _uiState.update { it.copy(isLoadingBatchDetail = false, batchDetailError = res.error) }
                }
            }
        }
    }

    fun closeBatchDetail() {
        batchDetailSeq.incrementAndGet()
        activeBatchDetailRequestBatchId = null
        _uiState.update { it.copy(selectedBatchDetail = null, batchDetailError = null, isLoadingBatchDetail = false) }
    }

    fun requestCommitConfirmation(summary: OpeningBalanceBatchSummaryDto) {
        val id = summary.id ?: return
        if (summary.canCommit != true || !summary.status.equals(OpeningBalanceBatchStatuses.STAGED, ignoreCase = true)) return
        if (_uiState.value.onboardingCompleted) return
        _uiState.update {
            it.copy(
                pendingConfirmation = OpeningBalanceConfirmation.CommitBatch(
                    batchId = id,
                    batchNumber = summary.batchNumber ?: id.take(8),
                    category = summary.category.orEmpty(),
                    totalRows = summary.totalRows ?: 0,
                    totalAmount = summary.totalAmount ?: BigDecimal.ZERO,
                ),
            )
        }
    }

    fun requestDiscardConfirmation(summary: OpeningBalanceBatchSummaryDto) {
        val id = summary.id ?: return
        if (!summary.status.equals(OpeningBalanceBatchStatuses.STAGED, ignoreCase = true)) return
        if (_uiState.value.onboardingCompleted) return
        _uiState.update {
            it.copy(
                pendingConfirmation = OpeningBalanceConfirmation.DiscardBatch(
                    batchId = id,
                    batchNumber = summary.batchNumber ?: id.take(8),
                ),
            )
        }
    }

    private fun commitBatch(batchId: String) {
        val gen = requireOwnerSessionGeneration() ?: return
        if (_uiState.value.isCommittingBatch) return
        val idemKey = resolveIdempotencyKey(commitIdemSlot, batchId) { commitIdemSlot = it }
        _uiState.update { it.copy(isCommittingBatch = true, actionError = null) }
        viewModelScope.launch {
            when (val res = repository.commitBatch(batchId = batchId, idempotencyKey = idemKey, expectedGeneration = gen)) {
                is AppResult.Success -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    commitIdemSlot = null
                    val invalidatePendingDetail = activeBatchDetailRequestBatchId == batchId
                    if (invalidatePendingDetail) {
                        batchDetailSeq.incrementAndGet()
                        activeBatchDetailRequestBatchId = null
                    }
                    _uiState.update { state ->
                        val updatedDetail = if (state.selectedBatchDetail?.summary?.id == batchId) {
                            res.value
                        } else {
                            state.selectedBatchDetail
                        }
                        state.copy(
                            isCommittingBatch = false,
                            isLoadingBatchDetail = if (invalidatePendingDetail) false else state.isLoadingBatchDetail,
                            selectedBatchDetail = updatedDetail,
                            actionError = null,
                        )
                    }
                    _events.trySend(OpeningBalancesEvent.BatchCommitted(res.value.summary?.batchNumber.orEmpty()))
                    loadStatus()
                    loadBatches()
                    loadReconciliation()
                    loadJournal()
                }
                is AppResult.Failure -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    handleMutationFailure(res.error) { commitIdemSlot = null }
                    _uiState.update { it.copy(isCommittingBatch = false, actionError = res.error) }
                }
            }
        }
    }

    private fun discardBatch(batchId: String) {
        val gen = requireOwnerSessionGeneration() ?: return
        if (_uiState.value.isDiscardingBatch) return
        _uiState.update { it.copy(isDiscardingBatch = true, actionError = null) }
        viewModelScope.launch {
            when (val res = repository.discardBatch(batchId = batchId, expectedGeneration = gen)) {
                is AppResult.Success -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    val invalidatePendingDetail = activeBatchDetailRequestBatchId == batchId
                    if (invalidatePendingDetail) {
                        batchDetailSeq.incrementAndGet()
                        activeBatchDetailRequestBatchId = null
                    }
                    _uiState.update { state ->
                        val updatedDetail = state.selectedBatchDetail?.let { detail ->
                            if (detail.summary?.id == batchId) detail.copy(summary = res.value) else detail
                        }
                        state.copy(
                            isDiscardingBatch = false,
                            isLoadingBatchDetail = if (invalidatePendingDetail) false else state.isLoadingBatchDetail,
                            selectedBatchDetail = updatedDetail,
                            actionError = null,
                        )
                    }
                    _events.trySend(OpeningBalancesEvent.BatchDiscarded(res.value.batchNumber.orEmpty()))
                    loadStatus()
                    loadBatches()
                    loadReconciliation()
                }
                is AppResult.Failure -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    handleMutationFailure(res.error)
                    _uiState.update { it.copy(isDiscardingBatch = false, actionError = res.error) }
                }
            }
        }
    }

    // ─── Reconciliation & Sign-Off ────────────────────────────────────────────

    fun loadReconciliation() {
        val gen = requireOwnerSessionGeneration() ?: return
        val seq = reconSeq.incrementAndGet()
        _uiState.update { it.copy(isLoadingReconciliation = true, reconciliationError = null) }
        viewModelScope.launch {
            when (val res = repository.getReconciliation(expectedGeneration = gen)) {
                is AppResult.Success -> {
                    if (seq != reconSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    _uiState.update {
                        it.copy(
                            isLoadingReconciliation = false,
                            reconciliation = res.value,
                            reconciliationError = null,
                        )
                    }
                }
                is AppResult.Failure -> {
                    if (seq != reconSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    _uiState.update { it.copy(isLoadingReconciliation = false, reconciliationError = res.error) }
                }
            }
        }
    }

    fun setSignOffNotes(value: String) {
        _uiState.update { it.copy(signOffNotesInput = value, actionError = null) }
    }

    fun requestSignOffConfirmation() {
        val snapshot = _uiState.value
        if (snapshot.onboardingCompleted || snapshot.reconciliation?.canSignOff != true) return
        val cleanNotes = snapshot.signOffNotesInput.trim().takeIf { it.isNotEmpty() }
        if (cleanNotes != null && cleanNotes.length > OpeningBalanceLimits.MAX_NOTES_LENGTH) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "notes_too_long",
                        message = "Notes cannot exceed ${OpeningBalanceLimits.MAX_NOTES_LENGTH} characters.",
                    ),
                )
            }
            return
        }
        _uiState.update {
            it.copy(pendingConfirmation = OpeningBalanceConfirmation.SignOff(notes = cleanNotes))
        }
    }

    private fun performSignOff(notes: String?) {
        val gen = requireOwnerSessionGeneration() ?: return
        if (_uiState.value.isSigningOff) return
        val fingerprint = notes.orEmpty()
        val idemKey = resolveIdempotencyKey(signOffIdemSlot, fingerprint) { signOffIdemSlot = it }
        _uiState.update { it.copy(isSigningOff = true, actionError = null) }
        viewModelScope.launch {
            when (val res = repository.signOff(notes = notes, idempotencyKey = idemKey, expectedGeneration = gen)) {
                is AppResult.Success -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    signOffIdemSlot = null
                    _uiState.update {
                        it.copy(
                            isSigningOff = false,
                            reconciliation = res.value,
                            signOffNotesInput = "",
                            actionError = null,
                        )
                    }
                    _events.trySend(OpeningBalancesEvent.SignedOff)
                    loadStatus()
                }
                is AppResult.Failure -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    handleMutationFailure(res.error) { signOffIdemSlot = null }
                    _uiState.update { it.copy(isSigningOff = false, actionError = res.error) }
                }
            }
        }
    }

    // ─── Journal ──────────────────────────────────────────────────────────────

    fun setJournalCategoryFilter(category: String?) {
        _uiState.update { it.copy(journalCategoryFilter = category) }
        loadJournal()
    }

    fun openJournalForBatch(batchId: String) {
        _uiState.update {
            it.copy(
                selectedTab = OpeningBalancesTab.JOURNAL,
                journalBatchIdFilter = batchId,
                journalCategoryFilter = null,
            )
        }
        loadJournal()
    }

    fun clearJournalBatchFilter() {
        _uiState.update { it.copy(journalBatchIdFilter = null) }
        loadJournal()
    }

    fun loadJournal() {
        val gen = requireOwnerSessionGeneration() ?: return
        val seq = journalSeq.incrementAndGet()
        val snapshot = _uiState.value
        _uiState.update { it.copy(isLoadingJournal = true, journalError = null) }
        viewModelScope.launch {
            when (
                val res = repository.getJournal(
                    category = snapshot.journalCategoryFilter,
                    batchId = snapshot.journalBatchIdFilter,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> {
                    if (seq != journalSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    _uiState.update { it.copy(isLoadingJournal = false, journalEntries = res.value, journalError = null) }
                }
                is AppResult.Failure -> {
                    if (seq != journalSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    _uiState.update { it.copy(isLoadingJournal = false, journalError = res.error) }
                }
            }
        }
    }

    // ─── Supplier Invoice Import (ImportsController) ──────────────────────────

    fun loadSuppliers() {
        val gen = requireOwnerSessionGeneration() ?: return
        val seq = suppliersSeq.incrementAndGet()
        _uiState.update { it.copy(isLoadingSuppliers = true, suppliersError = null) }
        viewModelScope.launch {
            val collected = linkedMapOf<String, SupplierDto>()
            var page = 1
            val pageSize = 100
            val maxPages = 50
            var totalReported = 0
            var truncatedError: ApiError? = null
            while (page <= maxPages) {
                when (val res = suppliersRepository.listSuppliers(page = page, pageSize = pageSize, expectedGeneration = gen)) {
                    is AppResult.Success -> {
                        if (seq != suppliersSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                        val items = res.value.items
                        val previousCount = collected.size
                        items.forEach { collected[it.id] = it }
                        totalReported = res.value.totalCount
                        if (items.isEmpty() || collected.size >= totalReported || items.size < pageSize) {
                            break
                        }
                        if (collected.size == previousCount && items.isNotEmpty() && items.size >= pageSize) {
                            truncatedError = ApiError(
                                code = "suppliers_pagination_incomplete",
                                message = "Loaded ${collected.size} of $totalReported suppliers because pagination stopped making progress.",
                            )
                            break
                        }
                        if (page == maxPages) {
                            truncatedError = ApiError(
                                code = "suppliers_pagination_limit_reached",
                                message = "Showing the first ${collected.size} of $totalReported suppliers (page safety limit reached).",
                            )
                            break
                        }
                        page += 1
                    }
                    is AppResult.Failure -> {
                        if (seq != suppliersSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                        _uiState.update { it.copy(isLoadingSuppliers = false, suppliersError = res.error) }
                        return@launch
                    }
                }
            }
            if (seq != suppliersSeq.get() || authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
            if (truncatedError == null && collected.size < totalReported) {
                truncatedError = ApiError(
                    code = "suppliers_pagination_incomplete",
                    message = "Loaded ${collected.size} of $totalReported suppliers before reaching the end of the server response.",
                )
            }
            val allSuppliers = collected.values.toList()
            _uiState.update { state ->
                val selectionStillExists = state.selectedSupplierId.isNotBlank() &&
                    allSuppliers.any { it.id == state.selectedSupplierId }
                val nextSupplierId = if (selectionStillExists) {
                    state.selectedSupplierId
                } else {
                    allSuppliers.firstOrNull()?.id.orEmpty()
                }
                val pending = state.pendingConfirmation
                val nextPending = if (
                    pending is OpeningBalanceConfirmation.ImportSupplierInvoice &&
                    allSuppliers.none { it.id == pending.supplierId }
                ) {
                    null
                } else {
                    pending
                }
                state.copy(
                    isLoadingSuppliers = false,
                    suppliers = allSuppliers,
                    selectedSupplierId = nextSupplierId,
                    suppliersError = truncatedError,
                    pendingConfirmation = nextPending,
                )
            }
        }
    }

    private fun clearPendingSupplierConfirmation(state: OpeningBalancesUiState): OpeningBalanceConfirmation? =
        if (state.pendingConfirmation is OpeningBalanceConfirmation.ImportSupplierInvoice) null else state.pendingConfirmation

    fun selectSupplier(supplierId: String) {
        _uiState.update {
            it.copy(
                selectedSupplierId = supplierId,
                supplierImportError = null,
                pendingConfirmation = clearPendingSupplierConfirmation(it),
            )
        }
    }

    fun setSupplierInvoiceNo(value: String) {
        _uiState.update {
            it.copy(
                supplierInvoiceNo = value,
                supplierImportError = null,
                pendingConfirmation = clearPendingSupplierConfirmation(it),
            )
        }
    }

    fun setSupplierInvoiceDate(value: String) {
        _uiState.update {
            it.copy(
                supplierInvoiceDate = value,
                supplierImportError = null,
                pendingConfirmation = clearPendingSupplierConfirmation(it),
            )
        }
    }

    fun setSupplierSourceRef(value: String) {
        _uiState.update {
            it.copy(
                supplierSourceRef = value,
                supplierImportError = null,
                pendingConfirmation = clearPendingSupplierConfirmation(it),
            )
        }
    }

    fun addSupplierInvoiceLine() {
        _uiState.update { state ->
            if (state.supplierInvoiceLines.size >= OpeningBalanceLimits.MAX_ROWS_PER_BATCH) return@update state
            state.copy(
                supplierInvoiceLines = state.supplierInvoiceLines + SupplierInvoiceLineDraft(),
                supplierImportError = null,
                pendingConfirmation = clearPendingSupplierConfirmation(state),
            )
        }
    }

    fun removeSupplierInvoiceLine(lineId: String) {
        _uiState.update { state ->
            val remaining = state.supplierInvoiceLines.filterNot { it.id == lineId }
            state.copy(
                supplierInvoiceLines = remaining.ifEmpty { listOf(SupplierInvoiceLineDraft()) },
                supplierImportError = null,
                pendingConfirmation = clearPendingSupplierConfirmation(state),
            )
        }
    }

    fun updateSupplierInvoiceLine(lineId: String, transform: (SupplierInvoiceLineDraft) -> SupplierInvoiceLineDraft) {
        _uiState.update { state ->
            state.copy(
                supplierInvoiceLines = state.supplierInvoiceLines.map { if (it.id == lineId) transform(it) else it },
                supplierImportError = null,
                pendingConfirmation = clearPendingSupplierConfirmation(state),
            )
        }
    }

    fun loadSupplierInvoiceLinesFromCsv(fileName: String, bytes: ByteArray) {
        if (bytes.isEmpty()) {
            _uiState.update {
                it.copy(supplierImportError = ApiError(code = "csv_empty", message = "The selected CSV file is empty."))
            }
            return
        }
        if (bytes.size > OpeningBalanceLimits.MAX_FILE_SIZE_BYTES) {
            _uiState.update {
                it.copy(supplierImportError = ApiError(code = "csv_too_large", message = "File exceeds the 5 MB limit."))
            }
            return
        }
        if (OpeningBalanceFileValidator.extensionOf(fileName) != "csv") {
            _uiState.update {
                it.copy(supplierImportError = ApiError(code = "csv_invalid_format", message = "Select a .csv file for supplier invoice lines."))
            }
            return
        }
        val parsed = SupplierInvoiceCsvParser.parse(String(bytes, StandardCharsets.UTF_8))
        if (parsed.errors.isNotEmpty()) {
            _uiState.update {
                it.copy(
                    supplierImportError = ApiError(
                        code = "csv_validation_failed",
                        message = parsed.errors.take(5).joinToString(" "),
                    ),
                )
            }
            return
        }
        val drafts = parsed.lines.map { line ->
            SupplierInvoiceLineDraft(
                productNameRaw = line.productNameRaw.orEmpty(),
                hsnCode = line.hsnCode.orEmpty(),
                qty = (line.qty ?: 1).toString(),
                rate = (line.rate ?: BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP).toPlainString(),
                imei = line.imei.orEmpty(),
            )
        }
        _uiState.update {
            it.copy(
                supplierInvoiceLines = drafts,
                supplierImportError = null,
                pendingConfirmation = clearPendingSupplierConfirmation(it),
            )
        }
        _events.trySend(OpeningBalancesEvent.SupplierInvoiceCsvLoaded(drafts.size, fileName))
    }

    fun recheckPendingSupplierInvoice() {
        // Explicit continuation action after fixing catalog entries for an acknowledged Pending batch:
        // only clears the replay key upon confirmation so cancelling preserves the replay key.
        requestSupplierImportConfirmation(recheckCatalog = true)
    }

    fun requestSupplierImportConfirmation(recheckCatalog: Boolean = false) {
        val snapshot = _uiState.value
        val validated = validateSupplierInvoiceDraft(snapshot)
        if (validated.error != null) {
            _uiState.update { it.copy(supplierImportError = validated.error) }
            return
        }
        val branchId = snapshot.activeBranchId.orEmpty().trim()
        val branchName = snapshot.activeBranchName?.takeIf { it.isNotBlank() } ?: branchId
        val supplierId = snapshot.selectedSupplierId.trim()
        val supplierName = snapshot.suppliers.firstOrNull { it.id == supplierId }?.name ?: supplierId
        _uiState.update {
            it.copy(
                pendingConfirmation = OpeningBalanceConfirmation.ImportSupplierInvoice(
                    branchId = branchId,
                    branchName = branchName,
                    supplierId = supplierId,
                    supplierName = supplierName,
                    invoiceNo = snapshot.supplierInvoiceNo.trim(),
                    invoiceDate = snapshot.supplierInvoiceDate.trim(),
                    sourceRef = snapshot.supplierSourceRef.trim(),
                    lines = validated.lines.toList(),
                    recheckCatalog = recheckCatalog,
                ),
                supplierImportError = null,
            )
        }
    }

    private data class SupplierInvoiceValidationResult(
        val lines: List<SupplierInvoiceImportLine> = emptyList(),
        val error: ApiError? = null,
    )

    private fun validateSupplierInvoiceDraft(snapshot: OpeningBalancesUiState): SupplierInvoiceValidationResult {
        if (snapshot.activeBranchId.isNullOrBlank()) {
            return SupplierInvoiceValidationResult(
                error = ApiError(
                    code = "branch_required",
                    message = "Select an active shop in the top bar before importing a supplier invoice.",
                ),
            )
        }
        if (snapshot.selectedSupplierId.isBlank()) {
            return SupplierInvoiceValidationResult(
                error = ApiError(code = "supplier_required", message = "Select a supplier."),
            )
        }
        if (snapshot.supplierInvoiceNo.isBlank()) {
            return SupplierInvoiceValidationResult(
                error = ApiError(code = "invoice_no_required", message = "Supplier invoice number is required."),
            )
        }
        if (runCatching { LocalDate.parse(snapshot.supplierInvoiceDate.trim()) }.isFailure) {
            return SupplierInvoiceValidationResult(
                error = ApiError(code = "invalid_date", message = "Enter a valid invoice date in YYYY-MM-DD format."),
            )
        }
        if (snapshot.supplierSourceRef.isBlank()) {
            return SupplierInvoiceValidationResult(
                error = ApiError(code = "source_ref_required", message = "Source reference is required."),
            )
        }
        if (snapshot.supplierInvoiceLines.isEmpty()) {
            return SupplierInvoiceValidationResult(
                error = ApiError(code = "lines_required", message = "Add at least one invoice line."),
            )
        }
        val lines = mutableListOf<SupplierInvoiceImportLine>()
        snapshot.supplierInvoiceLines.forEachIndexed { idx, draft ->
            val lineNo = idx + 1
            val name = draft.productNameRaw.trim()
            if (name.isEmpty()) {
                return SupplierInvoiceValidationResult(
                    error = ApiError(code = "line_invalid", message = "Line $lineNo: product name is required."),
                )
            }
            val qty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(draft.qty)
            if (qty == null) {
                return SupplierInvoiceValidationResult(
                    error = ApiError(code = "line_invalid", message = "Line $lineNo: quantity must be a positive number (up to 3 decimals)."),
                )
            }
            val rate = SupplierInvoiceCsvParser.parseNonNegativeRate(draft.rate)
            if (rate == null) {
                return SupplierInvoiceValidationResult(
                    error = ApiError(code = "line_invalid", message = "Line $lineNo: rate must be a non-negative amount with up to 2 decimal places."),
                )
            }
            lines.add(
                SupplierInvoiceImportLine(
                    productNameRaw = name,
                    hsnCode = draft.hsnCode.trim().takeIf { it.isNotEmpty() },
                    qty = qty,
                    rate = rate,
                    imei = draft.imei.trim().takeIf { it.isNotEmpty() },
                ),
            )
        }
        return SupplierInvoiceValidationResult(lines = lines)
    }

    private fun performSupplierInvoiceImport(captured: OpeningBalanceConfirmation.ImportSupplierInvoice) {
        val gen = requireOwnerSessionGeneration() ?: return
        if (_uiState.value.isImportingSupplierInvoice) return
        if (captured.recheckCatalog) {
            supplierImportIdemSlot = null
        }
        val fingerprint = buildJsonObject {
            put("branchId", JsonPrimitive(captured.branchId))
            put("supplierId", JsonPrimitive(captured.supplierId))
            put("invoiceNo", JsonPrimitive(captured.invoiceNo))
            put("invoiceDate", JsonPrimitive(captured.invoiceDate))
            put("sourceRef", JsonPrimitive(captured.sourceRef))
            put(
                "lines",
                buildJsonArray {
                    captured.lines.forEach { line ->
                        add(
                            buildJsonArray {
                                add(JsonPrimitive(line.productNameRaw.orEmpty()))
                                add(JsonPrimitive(line.hsnCode.orEmpty()))
                                add(JsonPrimitive((line.qty ?: 0).toString()))
                                add(JsonPrimitive(line.rate?.toPlainString().orEmpty()))
                                add(JsonPrimitive(line.imei.orEmpty()))
                            },
                        )
                    }
                },
            )
        }.toString()
        val idemKey = resolveIdempotencyKey(supplierImportIdemSlot, fingerprint) { supplierImportIdemSlot = it }

        _uiState.update { it.copy(isImportingSupplierInvoice = true, supplierImportError = null) }
        viewModelScope.launch {
            when (
                val res = repository.importSupplierInvoice(
                    branchId = captured.branchId,
                    supplierId = captured.supplierId,
                    supplierInvoiceNo = captured.invoiceNo,
                    invoiceDate = captured.invoiceDate,
                    sourceRef = captured.sourceRef,
                    lines = captured.lines,
                    idempotencyKey = idemKey.toString(),
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    // Keep the idempotency key while Pending so unchanged retries hit the replay cache cleanly.
                    if (!res.value.status.equals("Pending", ignoreCase = true)) {
                        supplierImportIdemSlot = null
                    }
                    _uiState.update {
                        it.copy(
                            isImportingSupplierInvoice = false,
                            lastSupplierImportResult = res.value,
                            supplierImportError = null,
                        )
                    }
                    _events.trySend(
                        OpeningBalancesEvent.SupplierInvoiceImported(
                            status = res.value.status.orEmpty(),
                            purchasesCreated = res.value.purchasesCreated ?: 0,
                        ),
                    )
                }
                is AppResult.Failure -> {
                    if (authRepository.sessionSnapshotWithGeneration().first != gen) return@launch
                    clearIfDefinitiveRejection(res.error) { supplierImportIdemSlot = null }
                    _uiState.update { it.copy(isImportingSupplierInvoice = false, supplierImportError = res.error) }
                }
            }
        }
    }

    // ─── Confirmation Dialog ──────────────────────────────────────────────────

    fun dismissConfirmation() {
        _uiState.update { it.copy(pendingConfirmation = null) }
    }

    fun confirmPendingAction() {
        val pending = _uiState.value.pendingConfirmation ?: return
        _uiState.update { it.copy(pendingConfirmation = null) }
        when (pending) {
            is OpeningBalanceConfirmation.CommitBatch -> commitBatch(pending.batchId)
            is OpeningBalanceConfirmation.DiscardBatch -> discardBatch(pending.batchId)
            is OpeningBalanceConfirmation.SignOff -> performSignOff(pending.notes)
            is OpeningBalanceConfirmation.ImportSupplierInvoice -> performSupplierInvoiceImport(pending)
        }
    }

    // ─── Error Dismissal ──────────────────────────────────────────────────────

    fun dismissStatusError() = _uiState.update { it.copy(statusError = null) }
    fun dismissBatchesError() = _uiState.update { it.copy(batchesError = null) }
    fun dismissBatchDetailError() = _uiState.update { it.copy(batchDetailError = null) }
    fun dismissReconciliationError() = _uiState.update { it.copy(reconciliationError = null) }
    fun dismissJournalError() = _uiState.update { it.copy(journalError = null) }
    fun dismissSuppliersError() = _uiState.update { it.copy(suppliersError = null) }
    fun dismissSupplierImportError() = _uiState.update { it.copy(supplierImportError = null) }
    fun dismissActionError() = _uiState.update { it.copy(actionError = null) }
}
