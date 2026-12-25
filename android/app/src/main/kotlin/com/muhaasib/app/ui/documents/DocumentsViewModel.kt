package com.muhaasib.app.ui.documents

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.DocumentArchiveVerificationResult
import com.muhaasib.app.api.generated.models.DocumentAttachmentDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.DocumentLimits
import com.muhaasib.app.data.repository.DocumentsRepository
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
import java.util.UUID
import javax.inject.Inject

sealed interface DocumentsEvent {
    data class ShareDocument(val payload: ExportFilePayload) : DocumentsEvent
    data object DocumentRemoved : DocumentsEvent
    data class DocumentReplaced(val newAttachmentId: String) : DocumentsEvent
}

data class PickedReplacementFile(
    val fileName: String,
    val contentType: String?,
    val bytes: ByteArray,
)

data class DocumentsUiState(
    val isOwner: Boolean = false,
    val lookupIdInput: String = "",
    val isLoadingDocument: Boolean = false,
    val isDownloading: Boolean = false,
    val isMutating: Boolean = false,
    val isVerifying: Boolean = false,
    val includeRemovedInVerification: Boolean = false,
    val activeDocument: DocumentAttachmentDto? = null,
    val recentLookups: List<DocumentAttachmentDto> = emptyList(),
    val verificationResult: DocumentArchiveVerificationResult? = null,
    val verificationScopeIncludeRemoved: Boolean? = null,
    val verificationStale: Boolean = false,
    val lookupError: ApiError? = null,
    val verificationError: ApiError? = null,
    val actionError: ApiError? = null,
)

@HiltViewModel
class DocumentsViewModel @Inject constructor(
    private val documentsRepo: DocumentsRepository,
    private val authRepo: AuthRepository,
) : ViewModel() {

    private val _uiState = MutableStateFlow(DocumentsUiState())
    val uiState: StateFlow<DocumentsUiState> = _uiState.asStateFlow()

    private val _events = Channel<DocumentsEvent>(Channel.BUFFERED)
    val events: Flow<DocumentsEvent> = _events.receiveAsFlow()

    private var lookupReqSeq: Long = 0L
    private var verifyReqSeq: Long = 0L
    private var pendingRemoveKey: String? = null
    private var pendingRemoveFingerprint: String? = null
    private var pendingRemoveBranchId: String? = null
    private var pendingReplaceKey: String? = null
    private var pendingReplaceFingerprint: String? = null
    private var pendingReplaceBranchId: String? = null

    init {
        val isOwner = authRepo.sessionSnapshotWithGeneration().second?.isOwner == true
        _uiState.update { it.copy(isOwner = isOwner) }
    }

    fun setLookupIdInput(value: String) = _uiState.update { it.copy(lookupIdInput = value) }
    fun setIncludeRemovedInVerification(include: Boolean) =
        _uiState.update {
            it.copy(
                includeRemovedInVerification = include,
                verificationStale = it.verificationResult != null && it.verificationScopeIncludeRemoved != include,
            )
        }

    fun lookupDocument(idOverride: String? = null) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true) {
            _uiState.update { it.copy(isOwner = false) }
            return
        }
        val targetId = (idOverride ?: _uiState.value.lookupIdInput).trim()
        val reqId = ++lookupReqSeq
        _uiState.update { it.copy(lookupIdInput = targetId, isLoadingDocument = true, lookupError = null) }
        viewModelScope.launch {
            when (val res = documentsRepo.getById(targetId, expectedGeneration = gen)) {
                is AppResult.Success -> if (isCurrentSession(gen) && reqId == lookupReqSeq) {
                    _uiState.update { state ->
                        val updatedRecent = (listOf(res.value) + state.recentLookups.filter { it.id != res.value.id }).take(10)
                        state.copy(
                            isLoadingDocument = false,
                            activeDocument = res.value,
                            recentLookups = updatedRecent,
                            lookupError = null,
                        )
                    }
                }
                is AppResult.Failure -> if (isCurrentSession(gen) && reqId == lookupReqSeq) {
                    _uiState.update { it.copy(isLoadingDocument = false, lookupError = res.error) }
                }
            }
        }
    }

    fun downloadActiveDocument() {
        val doc = _uiState.value.activeDocument ?: return
        val docId = doc.id ?: return
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isDownloading) return
        _uiState.update { it.copy(isDownloading = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = documentsRepo.downloadContent(
                    id = docId,
                    expectedFileName = doc.originalFileName,
                    expectedContentType = doc.contentType,
                    expectedSha256 = doc.plaintextSha256,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isDownloading = false, actionError = null) }
                    _events.trySend(DocumentsEvent.ShareDocument(res.value))
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isDownloading = false, actionError = res.error) }
                }
            }
        }
    }

    fun removeDocument(targetDocId: String, reason: String, onSuccess: () -> Unit = {}) {
        val docId = targetDocId.trim()
        if (docId.isEmpty()) return
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isMutating) return
        val fingerprint = "$docId|${reason.trim()}"
        val key = if (pendingRemoveFingerprint == fingerprint && pendingRemoveKey != null) {
            pendingRemoveKey!!
        } else {
            UUID.randomUUID().toString().also {
                pendingRemoveFingerprint = fingerprint
                pendingRemoveKey = it
                pendingRemoveBranchId = session.activeBranchId
            }
        }
        val pinnedBranch = pendingRemoveBranchId
        _uiState.update { it.copy(isMutating = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = documentsRepo.remove(
                    id = docId,
                    reason = reason,
                    idempotencyKey = key,
                    branchId = pinnedBranch,
                    pinBranchHeader = true,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    pendingRemoveKey = null
                    pendingRemoveFingerprint = null
                    pendingRemoveBranchId = null
                    _uiState.update { state ->
                        val updatedRecent = (listOf(res.value) + state.recentLookups.filter { it.id != res.value.id }).take(10)
                        val updatedActive = if (state.activeDocument?.id == docId) res.value else state.activeDocument
                        state.copy(
                            isMutating = false,
                            activeDocument = updatedActive,
                            recentLookups = updatedRecent,
                            actionError = null,
                        )
                    }
                    _events.trySend(DocumentsEvent.DocumentRemoved)
                    onSuccess()
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    if (res.error.isDefinitivePreCommitRejection()) {
                        pendingRemoveKey = null
                        pendingRemoveFingerprint = null
                        pendingRemoveBranchId = null
                    }
                    _uiState.update { it.copy(isMutating = false, actionError = res.error) }
                }
            }
        }
    }

    fun replaceDocument(targetDocId: String, file: PickedReplacementFile, reason: String, onSuccess: () -> Unit = {}) {
        val docId = targetDocId.trim()
        if (docId.isEmpty()) return
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isMutating) return
        val fileHash = DocumentLimits.computeSha256Hex(file.bytes)
        val fingerprint = "$docId|${file.fileName}|$fileHash|${reason.trim()}"
        val key = if (pendingReplaceFingerprint == fingerprint && pendingReplaceKey != null) {
            pendingReplaceKey!!
        } else {
            UUID.randomUUID().toString().also {
                pendingReplaceFingerprint = fingerprint
                pendingReplaceKey = it
                pendingReplaceBranchId = session.activeBranchId
            }
        }
        val pinnedBranch = pendingReplaceBranchId
        _uiState.update { it.copy(isMutating = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = documentsRepo.replace(
                    id = docId,
                    fileName = file.fileName,
                    declaredContentType = file.contentType,
                    bytes = file.bytes,
                    reason = reason,
                    idempotencyKey = key,
                    branchId = pinnedBranch,
                    pinBranchHeader = true,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    pendingReplaceKey = null
                    pendingReplaceFingerprint = null
                    pendingReplaceBranchId = null
                    _uiState.update { state ->
                        val updatedRecent = (listOf(res.value) + state.recentLookups.filter { it.id != res.value.id }).take(10)
                        state.copy(
                            isMutating = false,
                            activeDocument = res.value,
                            lookupIdInput = res.value.id.orEmpty(),
                            recentLookups = updatedRecent,
                            actionError = null,
                        )
                    }
                    _events.trySend(DocumentsEvent.DocumentReplaced(res.value.id.orEmpty()))
                    onSuccess()
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    if (res.error.isDefinitivePreCommitRejection()) {
                        pendingReplaceKey = null
                        pendingReplaceFingerprint = null
                        pendingReplaceBranchId = null
                    }
                    _uiState.update { it.copy(isMutating = false, actionError = res.error) }
                }
            }
        }
    }

    fun verifyArchiveIntegrity() {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isVerifying) return
        val includeRemoved = _uiState.value.includeRemovedInVerification
        val reqId = ++verifyReqSeq
        _uiState.update { it.copy(isVerifying = true, verificationError = null) }
        viewModelScope.launch {
            when (val res = documentsRepo.verifyIntegrity(includeRemoved = includeRemoved, expectedGeneration = gen)) {
                is AppResult.Success -> if (isCurrentSession(gen) && reqId == verifyReqSeq) {
                    _uiState.update {
                        it.copy(
                            isVerifying = false,
                            verificationResult = res.value,
                            verificationScopeIncludeRemoved = includeRemoved,
                            verificationStale = it.includeRemovedInVerification != includeRemoved,
                            verificationError = null,
                        )
                    }
                }
                is AppResult.Failure -> if (isCurrentSession(gen) && reqId == verifyReqSeq) {
                    _uiState.update {
                        it.copy(
                            isVerifying = false,
                            verificationStale = it.verificationResult != null,
                            verificationError = res.error,
                        )
                    }
                }
            }
        }
    }

    fun reportActionError(error: ApiError) = _uiState.update { it.copy(actionError = error) }
    fun dismissLookupError() = _uiState.update { it.copy(lookupError = null) }
    fun dismissVerificationError() = _uiState.update { it.copy(verificationError = null) }
    fun dismissActionError() = _uiState.update { it.copy(actionError = null) }

    private fun isCurrentSession(expectedGen: Long): Boolean {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        return gen == expectedGen && session?.isOwner == true
    }
}
