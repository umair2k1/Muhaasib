package com.muhaasib.app.ui.keymanagement

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.RecoveryVerificationResult
import com.muhaasib.app.api.generated.models.TenantEncryptionKeyDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.DocumentLimits
import com.muhaasib.app.data.repository.KeyManagementRepository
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

sealed interface KeyManagementEvent {
    data class KeyRotated(val newVersion: Int) : KeyManagementEvent
    data class RecoveryConfigured(val keyVersion: Int) : KeyManagementEvent
    data class KeyRevoked(val revokedVersion: Int, val replacementVersion: Int?) : KeyManagementEvent
}

data class KeyManagementUiState(
    val isOwner: Boolean = false,
    val isLoading: Boolean = false,
    val isSubmitting: Boolean = false,
    val keys: List<TenantEncryptionKeyDto> = emptyList(),
    val lastVerification: RecoveryVerificationResult? = null,
    val listError: ApiError? = null,
    val actionError: ApiError? = null,
)

/**
 * Manages encryption key lifecycle metadata. Recovery passphrases are never persisted in
 * [KeyManagementUiState], Room, SavedStateHandle, or logs — callers pass them directly into
 * one-shot action methods and clear dialog inputs immediately.
 */
@HiltViewModel
class KeyManagementViewModel @Inject constructor(
    private val keyRepo: KeyManagementRepository,
    private val authRepo: AuthRepository,
) : ViewModel() {

    private val _uiState = MutableStateFlow(KeyManagementUiState())
    val uiState: StateFlow<KeyManagementUiState> = _uiState.asStateFlow()

    private val _events = Channel<KeyManagementEvent>(Channel.BUFFERED)
    val events: Flow<KeyManagementEvent> = _events.receiveAsFlow()

    private var keysReqSeq: Long = 0L
    private var pendingRotateKey: String? = null
    private var pendingRotateDigest: String? = null
    private var pendingRotateBranchId: String? = null
    private var pendingConfigureKey: String? = null
    private var pendingConfigureDigest: String? = null
    private var pendingConfigureBranchId: String? = null
    private var pendingRevokeKey: String? = null
    private var pendingRevokeDigest: String? = null
    private var pendingRevokeBranchId: String? = null

    init {
        val isOwner = authRepo.sessionSnapshotWithGeneration().second?.isOwner == true
        _uiState.update { it.copy(isOwner = isOwner) }
        if (isOwner) {
            refreshKeys()
        }
    }

    fun refreshKeys() {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true) {
            _uiState.update { it.copy(isOwner = false) }
            return
        }
        val reqId = ++keysReqSeq
        _uiState.update { it.copy(isLoading = true, listError = null) }
        viewModelScope.launch {
            when (val res = keyRepo.listKeys(expectedGeneration = gen)) {
                is AppResult.Success -> if (isCurrentSession(gen) && reqId == keysReqSeq) {
                    _uiState.update { it.copy(isLoading = false, keys = res.value, listError = null) }
                }
                is AppResult.Failure -> if (isCurrentSession(gen) && reqId == keysReqSeq) {
                    _uiState.update { it.copy(isLoading = false, listError = res.error) }
                }
            }
        }
    }

    fun rotateKey(recoveryPassphrase: String?, reason: String?, onSuccess: () -> Unit = {}) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isSubmitting) return
        val digest = hashFingerprint("rotate", recoveryPassphrase, reason)
        val key = if (pendingRotateDigest == digest && pendingRotateKey != null) {
            pendingRotateKey!!
        } else {
            UUID.randomUUID().toString().also {
                pendingRotateDigest = digest
                pendingRotateKey = it
                pendingRotateBranchId = session.activeBranchId
            }
        }
        val pinnedBranch = pendingRotateBranchId
        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = keyRepo.rotateKey(
                    recoveryPassphrase = recoveryPassphrase,
                    reason = reason,
                    idempotencyKey = key,
                    branchId = pinnedBranch,
                    pinBranchHeader = true,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    pendingRotateKey = null
                    pendingRotateDigest = null
                    pendingRotateBranchId = null
                    _uiState.update { it.copy(isSubmitting = false, actionError = null, lastVerification = null) }
                    _events.trySend(KeyManagementEvent.KeyRotated(res.value.keyVersion ?: 0))
                    onSuccess()
                    refreshKeys()
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    if (res.error.isDefinitivePreCommitRejection()) {
                        pendingRotateKey = null
                        pendingRotateDigest = null
                        pendingRotateBranchId = null
                    }
                    _uiState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun configureRecovery(recoveryPassphrase: String, onSuccess: () -> Unit = {}) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isSubmitting) return
        val digest = hashFingerprint("configure", recoveryPassphrase, null)
        val key = if (pendingConfigureDigest == digest && pendingConfigureKey != null) {
            pendingConfigureKey!!
        } else {
            UUID.randomUUID().toString().also {
                pendingConfigureDigest = digest
                pendingConfigureKey = it
                pendingConfigureBranchId = session.activeBranchId
            }
        }
        val pinnedBranch = pendingConfigureBranchId
        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = keyRepo.configureRecoveryKey(
                    recoveryPassphrase = recoveryPassphrase,
                    idempotencyKey = key,
                    branchId = pinnedBranch,
                    pinBranchHeader = true,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    pendingConfigureKey = null
                    pendingConfigureDigest = null
                    pendingConfigureBranchId = null
                    _uiState.update { it.copy(isSubmitting = false, actionError = null, lastVerification = null) }
                    _events.trySend(KeyManagementEvent.RecoveryConfigured(res.value.keyVersion ?: 0))
                    onSuccess()
                    refreshKeys()
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    if (res.error.isDefinitivePreCommitRejection()) {
                        pendingConfigureKey = null
                        pendingConfigureDigest = null
                        pendingConfigureBranchId = null
                    }
                    _uiState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun verifyRecovery(recoveryPassphrase: String, keyVersion: Int?, onSuccess: () -> Unit = {}) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isSubmitting) return
        _uiState.update { it.copy(isSubmitting = true, actionError = null, lastVerification = null) }
        viewModelScope.launch {
            when (
                val res = keyRepo.verifyRecoveryPassphrase(
                    recoveryPassphrase = recoveryPassphrase,
                    keyVersion = keyVersion,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    _uiState.update {
                        it.copy(isSubmitting = false, lastVerification = res.value, actionError = null)
                    }
                    onSuccess()
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun revokeKey(
        version: Int,
        reason: String?,
        replacementRecoveryPassphrase: String?,
        onSuccess: () -> Unit = {},
    ) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isSubmitting) return
        val digest = hashFingerprint("revoke:$version", replacementRecoveryPassphrase, reason)
        val key = if (pendingRevokeDigest == digest && pendingRevokeKey != null) {
            pendingRevokeKey!!
        } else {
            UUID.randomUUID().toString().also {
                pendingRevokeDigest = digest
                pendingRevokeKey = it
                pendingRevokeBranchId = session.activeBranchId
            }
        }
        val pinnedBranch = pendingRevokeBranchId
        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            when (
                val res = keyRepo.revokeKey(
                    version = version,
                    reason = reason,
                    replacementRecoveryPassphrase = replacementRecoveryPassphrase,
                    idempotencyKey = key,
                    branchId = pinnedBranch,
                    pinBranchHeader = true,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    pendingRevokeKey = null
                    pendingRevokeDigest = null
                    pendingRevokeBranchId = null
                    _uiState.update { it.copy(isSubmitting = false, actionError = null, lastVerification = null) }
                    _events.trySend(
                        KeyManagementEvent.KeyRevoked(
                            revokedVersion = res.value.revokedKey?.keyVersion ?: version,
                            replacementVersion = res.value.replacementActiveKey?.keyVersion,
                        ),
                    )
                    onSuccess()
                    refreshKeys()
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    if (res.error.isDefinitivePreCommitRejection()) {
                        pendingRevokeKey = null
                        pendingRevokeDigest = null
                        pendingRevokeBranchId = null
                    }
                    _uiState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    fun dismissVerification() = _uiState.update { it.copy(lastVerification = null) }
    fun dismissListError() = _uiState.update { it.copy(listError = null) }
    fun dismissActionError() = _uiState.update { it.copy(actionError = null) }

    // Hash passphrases into a one-way SHA-256 digest so idempotency retries match inputs without keeping plaintext.
    private fun hashFingerprint(op: String, secret: String?, reason: String?): String =
        DocumentLimits.computeSha256Hex(
            "$op\u0000${secret.orEmpty()}\u0000${reason?.trim().orEmpty()}".toByteArray(Charsets.UTF_8),
        )

    private fun isCurrentSession(expectedGen: Long): Boolean {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        return gen == expectedGen && session?.isOwner == true
    }
}
