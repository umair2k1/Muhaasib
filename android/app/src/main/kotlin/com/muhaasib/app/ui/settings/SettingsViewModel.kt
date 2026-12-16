package com.muhaasib.app.ui.settings

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.DeviceDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.security.DatabaseKeyManager
import com.muhaasib.app.core.security.LocalEncryptionStatus
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.DeviceRepository
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import javax.inject.Inject

data class SettingsUiState(
    val session: StoredSession? = null,
    val branches: List<BranchEntity> = emptyList(),
    val encryptionStatus: LocalEncryptionStatus? = null,
    val devices: List<DeviceDto> = emptyList(),
    val isLoadingDevices: Boolean = false,
    val error: ApiError? = null,
)

@HiltViewModel
class SettingsViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val deviceRepository: DeviceRepository,
    private val databaseKeyManager: DatabaseKeyManager,
) : ViewModel() {

    private val localState = MutableStateFlow(
        LocalSettingsState(encryptionStatus = databaseKeyManager.status()),
    )
    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()
    private var devicesRequestGeneration: Long = 0L

    private data class LocalSettingsState(
        val encryptionStatus: LocalEncryptionStatus,
        val devices: List<DeviceDto> = emptyList(),
        val isLoadingDevices: Boolean = false,
        val error: ApiError? = null,
    )

    val uiState: StateFlow<SettingsUiState> = combine(
        authRepository.session,
        authRepository.observeBranches(),
        localState,
    ) { session, branches, local ->
        SettingsUiState(
            session = session,
            branches = branches,
            encryptionStatus = local.encryptionStatus,
            devices = local.devices,
            isLoadingDevices = local.isLoadingDevices,
            error = local.error,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), SettingsUiState())

    init {
        loadDevicesIfOwner()
    }

    fun switchBranch(branchId: String) {
        authRepository.selectBranch(branchId)
    }

    fun loadDevicesIfOwner() {
        val isOwner = authRepository.session.value?.isOwner == true
        if (!isOwner) return
        loadDevices()
    }

    fun loadDevices() {
        val requestGen = ++devicesRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingDevices = true, error = null) }
            when (val res = deviceRepository.listDevices()) {
                is AppResult.Success -> {
                    if (requestGen == devicesRequestGeneration) {
                        localState.update { it.copy(isLoadingDevices = false, devices = res.value) }
                    }
                }
                is AppResult.Failure -> {
                    if (requestGen == devicesRequestGeneration) {
                        localState.update { it.copy(isLoadingDevices = false, error = res.error) }
                    }
                }
            }
        }
    }

    fun approveDevice(device: DeviceDto) {
        val id = device.id ?: return
        val mutationGen = ++devicesRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingDevices = true, error = null) }
            when (val res = deviceRepository.approveDevice(id, device.friendlyName, device.rowVersion)) {
                is AppResult.Success -> {
                    _messages.trySend("Device '${res.value.friendlyName ?: res.value.deviceId}' approved.")
                    loadDevices()
                }
                is AppResult.Failure -> {
                    if (mutationGen == devicesRequestGeneration) {
                        localState.update { it.copy(isLoadingDevices = false, error = res.error) }
                    }
                }
            }
        }
    }

    fun rejectDevice(device: DeviceDto) {
        val id = device.id ?: return
        val mutationGen = ++devicesRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingDevices = true, error = null) }
            when (val res = deviceRepository.rejectDevice(id, "Rejected by owner from Android", device.rowVersion)) {
                is AppResult.Success -> {
                    _messages.trySend("Device rejected.")
                    loadDevices()
                }
                is AppResult.Failure -> {
                    if (mutationGen == devicesRequestGeneration) {
                        localState.update { it.copy(isLoadingDevices = false, error = res.error) }
                    }
                }
            }
        }
    }

    fun revokeDevice(device: DeviceDto) {
        val id = device.id ?: return
        val mutationGen = ++devicesRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingDevices = true, error = null) }
            when (val res = deviceRepository.revokeDevice(id, "Revoked by owner from Android", device.rowVersion)) {
                is AppResult.Success -> {
                    _messages.trySend("Device revoked immediately.")
                    loadDevices()
                }
                is AppResult.Failure -> {
                    if (mutationGen == devicesRequestGeneration) {
                        localState.update { it.copy(isLoadingDevices = false, error = res.error) }
                    }
                }
            }
        }
    }

    fun signOut() {
        viewModelScope.launch {
            when (val res = authRepository.logout()) {
                is AppResult.Success -> Unit
                is AppResult.Failure -> localState.update { it.copy(error = res.error) }
            }
        }
    }

    fun dismissError() {
        localState.update { it.copy(error = null) }
    }
}
