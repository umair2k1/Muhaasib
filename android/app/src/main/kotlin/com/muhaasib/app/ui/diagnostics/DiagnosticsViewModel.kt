package com.muhaasib.app.ui.diagnostics

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.DiagnosticLogEntryDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.DiagnosticFiltersConfig
import com.muhaasib.app.data.repository.DiagnosticSearchFilter
import com.muhaasib.app.data.repository.DiagnosticsRepository
import com.muhaasib.app.data.repository.ExportFilePayload
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.time.Instant
import java.time.OffsetDateTime
import java.time.ZoneOffset
import java.util.UUID
import javax.inject.Inject

sealed interface DiagnosticsEvent {
    data class ShareBundle(val payload: ExportFilePayload) : DiagnosticsEvent
    data class ReportUploaded(val acceptedCount: Int, val correlationId: String) : DiagnosticsEvent
}

data class DiagnosticsUiState(
    val isOwner: Boolean = false,
    val isLoading: Boolean = false,
    val isExporting: Boolean = false,
    val isUploadingReport: Boolean = false,
    val source: String = "all",
    val severity: String = "",
    val moduleFilter: String = "",
    val correlationIdFilter: String = "",
    val operationIdFilter: String = "",
    val deviceIdFilter: String = "",
    val searchQuery: String = "",
    val fromDate: String = "",
    val toDate: String = "",
    val page: Int = 1,
    val pageSize: Int = DiagnosticFiltersConfig.DEFAULT_PAGE_SIZE,
    val totalCount: Int = 0,
    val hasMore: Boolean = false,
    val entries: List<DiagnosticLogEntryDto> = emptyList(),
    val selectedEntry: DiagnosticLogEntryDto? = null,
    val listError: ApiError? = null,
    val actionError: ApiError? = null,
)

@HiltViewModel
class DiagnosticsViewModel @Inject constructor(
    private val diagnosticsRepo: DiagnosticsRepository,
    private val authRepo: AuthRepository,
) : ViewModel() {

    private val _uiState = MutableStateFlow(DiagnosticsUiState())
    val uiState: StateFlow<DiagnosticsUiState> = _uiState.asStateFlow()

    private val _events = Channel<DiagnosticsEvent>(Channel.BUFFERED)
    val events: Flow<DiagnosticsEvent> = _events.receiveAsFlow()

    private var searchReqSeq: Long = 0L
    private var pendingReportIdempotencyKey: String? = null
    private var pendingReportFingerprint: String? = null
    private var pendingReportOccurredAt: OffsetDateTime? = null
    private var pendingReportBranchId: String? = null

    init {
        val isOwner = authRepo.sessionSnapshotWithGeneration().second?.isOwner == true
        _uiState.update { it.copy(isOwner = isOwner) }
        if (isOwner) {
            searchLogs(page = 1)
        }
    }

    fun setSource(source: String) = _uiState.update { it.copy(source = source) }
    fun setSeverity(severity: String) = _uiState.update { it.copy(severity = severity) }
    fun setModuleFilter(value: String) = _uiState.update { it.copy(moduleFilter = value) }
    fun setCorrelationIdFilter(value: String) = _uiState.update { it.copy(correlationIdFilter = value) }
    fun setOperationIdFilter(value: String) = _uiState.update { it.copy(operationIdFilter = value) }
    fun setDeviceIdFilter(value: String) = _uiState.update { it.copy(deviceIdFilter = value) }
    fun setSearchQuery(value: String) = _uiState.update { it.copy(searchQuery = value) }
    fun setFromDate(value: String) = _uiState.update { it.copy(fromDate = value) }
    fun setToDate(value: String) = _uiState.update { it.copy(toDate = value) }
    fun selectEntry(entry: DiagnosticLogEntryDto?) = _uiState.update { it.copy(selectedEntry = entry) }

    fun clearFilters() {
        _uiState.update {
            it.copy(
                source = "all",
                severity = "",
                moduleFilter = "",
                correlationIdFilter = "",
                operationIdFilter = "",
                deviceIdFilter = "",
                searchQuery = "",
                fromDate = "",
                toDate = "",
            )
        }
        searchLogs(page = 1)
    }

    fun searchLogs(page: Int = 1) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true) {
            _uiState.update { it.copy(isOwner = false) }
            return
        }
        val filter = buildFilter(page) ?: return
        val reqId = ++searchReqSeq
        _uiState.update { it.copy(isLoading = true, listError = null, page = page.coerceAtLeast(1)) }
        viewModelScope.launch {
            when (val res = diagnosticsRepo.searchLogs(filter, expectedGeneration = gen)) {
                is AppResult.Success -> if (isCurrentSession(gen) && reqId == searchReqSeq) {
                    _uiState.update {
                        it.copy(
                            isLoading = false,
                            entries = res.value.items.orEmpty(),
                            totalCount = res.value.totalCount ?: 0,
                            page = res.value.page ?: page,
                            pageSize = res.value.pageSize ?: it.pageSize,
                            hasMore = res.value.hasMore == true,
                            listError = null,
                        )
                    }
                }
                is AppResult.Failure -> if (isCurrentSession(gen) && reqId == searchReqSeq) {
                    _uiState.update { it.copy(isLoading = false, listError = res.error) }
                }
            }
        }
    }

    fun exportBundle(limit: Int = DiagnosticFiltersConfig.DEFAULT_EXPORT_LIMIT) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isExporting) return
        val filter = buildFilter(page = 1) ?: return
        _uiState.update { it.copy(isExporting = true, actionError = null) }
        viewModelScope.launch {
            when (val res = diagnosticsRepo.exportBundle(filter, limit = limit, expectedGeneration = gen)) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isExporting = false, actionError = null) }
                    _events.trySend(DiagnosticsEvent.ShareBundle(res.value))
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isExporting = false, actionError = res.error) }
                }
            }
        }
    }

    fun uploadClientErrorReport(
        severity: String,
        category: String,
        module: String,
        message: String,
        action: String?,
        errorCode: String?,
        correlationId: String?,
        operationId: String?,
        onSuccess: () -> Unit = {},
    ) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isUploadingReport) return
        val fingerprint = listOf(severity, category, module, message, action, errorCode, correlationId, operationId)
            .joinToString("|") { it?.trim().orEmpty() }
        val isRetryMatch = pendingReportFingerprint == fingerprint && pendingReportIdempotencyKey != null
        val key = if (isRetryMatch) {
            pendingReportIdempotencyKey!!
        } else {
            UUID.randomUUID().toString().also {
                pendingReportFingerprint = fingerprint
                pendingReportIdempotencyKey = it
                pendingReportOccurredAt = Instant.now().atOffset(ZoneOffset.UTC)
                pendingReportBranchId = session.activeBranchId
            }
        }
        val occurredAt = pendingReportOccurredAt ?: Instant.now().atOffset(ZoneOffset.UTC).also {
            pendingReportOccurredAt = it
        }
        val capturedBranchId = pendingReportBranchId
        _uiState.update { it.copy(isUploadingReport = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = diagnosticsRepo.uploadClientErrorReport(
                    severity = severity,
                    category = category,
                    module = module,
                    message = message,
                    action = action,
                    errorCode = errorCode,
                    correlationId = correlationId,
                    operationId = operationId,
                    branchId = capturedBranchId,
                    pinBranchHeader = true,
                    occurredAt = occurredAt,
                    idempotencyKey = key,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    clearPendingReport()
                    _uiState.update { it.copy(isUploadingReport = false, actionError = null) }
                    _events.trySend(
                        DiagnosticsEvent.ReportUploaded(
                            acceptedCount = res.value.acceptedCount ?: 1,
                            correlationId = res.value.correlationId.orEmpty(),
                        ),
                    )
                    onSuccess()
                    searchLogs(page = 1)
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    if (res.error.isDefinitivePreCommitRejection()) {
                        clearPendingReport()
                    }
                    _uiState.update { it.copy(isUploadingReport = false, actionError = res.error) }
                }
            }
        }
    }

    fun reportActionError(error: ApiError) = _uiState.update { it.copy(actionError = error) }
    fun dismissListError() = _uiState.update { it.copy(listError = null) }
    fun dismissActionError() = _uiState.update { it.copy(actionError = null) }

    private fun clearPendingReport() {
        pendingReportIdempotencyKey = null
        pendingReportFingerprint = null
        pendingReportOccurredAt = null
        pendingReportBranchId = null
    }

    private fun buildFilter(page: Int): DiagnosticSearchFilter? {
        val state = _uiState.value
        val fromRaw = state.fromDate.trim()
        val toRaw = state.toDate.trim()
        val from = DiagnosticsRepository.parseIsoDateBound(fromRaw, endOfDay = false)
        if (fromRaw.isNotEmpty() && from == null) {
            _uiState.update {
                it.copy(listError = ApiError("invalid_from_date", "Enter 'From' date as YYYY-MM-DD or ISO-8601 timestamp."))
            }
            return null
        }
        val to = DiagnosticsRepository.parseIsoDateBound(toRaw, endOfDay = true)
        if (toRaw.isNotEmpty() && to == null) {
            _uiState.update {
                it.copy(listError = ApiError("invalid_to_date", "Enter 'To' date as YYYY-MM-DD or ISO-8601 timestamp."))
            }
            return null
        }
        return DiagnosticSearchFilter(
            source = state.source,
            severity = state.severity.takeIf { it.isNotBlank() },
            module = state.moduleFilter.takeIf { it.isNotBlank() },
            correlationId = state.correlationIdFilter.takeIf { it.isNotBlank() },
            operationId = state.operationIdFilter.takeIf { it.isNotBlank() },
            deviceId = state.deviceIdFilter.takeIf { it.isNotBlank() },
            search = state.searchQuery.takeIf { it.isNotBlank() },
            from = from,
            to = to,
            page = page.coerceAtLeast(1),
            pageSize = state.pageSize,
        )
    }

    private fun isCurrentSession(expectedGen: Long): Boolean {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        return gen == expectedGen && session?.isOwner == true
    }
}
