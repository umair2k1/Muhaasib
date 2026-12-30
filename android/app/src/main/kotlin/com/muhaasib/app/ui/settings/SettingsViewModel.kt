package com.muhaasib.app.ui.settings

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.BranchDto
import com.muhaasib.app.api.generated.models.DeviceDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.BarcodeSettingsPayload
import com.muhaasib.app.core.network.ShopProfilePayload
import com.muhaasib.app.core.printing.PrinterConfig
import com.muhaasib.app.core.printing.PrinterPreferences
import com.muhaasib.app.core.security.DatabaseKeyManager
import com.muhaasib.app.core.security.LocalEncryptionStatus
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BusinessSettingsRepository
import com.muhaasib.app.data.repository.DeviceRepository
import com.muhaasib.app.ocr.OcrFeatureFlags
import com.muhaasib.app.ocr.OcrPreferences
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
    val managedBranches: List<BranchDto> = emptyList(),
    val shopProfile: ShopProfilePayload? = null,
    val barcodeSettings: BarcodeSettingsPayload = BarcodeSettingsPayload(),
    val isSavingBarcodeSettings: Boolean = false,
    val ocrFlags: OcrFeatureFlags = OcrFeatureFlags(),
    val isLoadingShopProfile: Boolean = false,
    val isSavingSettings: Boolean = false,
    val settingsActionSuccessSeq: Long = 0L,
    val settingsActionError: ApiError? = null,
    val encryptionStatus: LocalEncryptionStatus? = null,
    val printerConfig: PrinterConfig = PrinterConfig(),
    val devices: List<DeviceDto> = emptyList(),
    val isLoadingDevices: Boolean = false,
    val error: ApiError? = null,
)

@HiltViewModel
class SettingsViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val deviceRepository: DeviceRepository,
    private val businessSettingsRepository: BusinessSettingsRepository,
    private val databaseKeyManager: DatabaseKeyManager,
    private val printerPreferences: PrinterPreferences,
    private val ocrPreferences: OcrPreferences,
) : ViewModel() {

    private val localState = MutableStateFlow(
        LocalSettingsState(
            encryptionStatus = databaseKeyManager.status(),
            printerConfig = printerPreferences.load(),
            ocrFlags = ocrPreferences.load(),
        ),
    )
    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()
    private var devicesRequestGeneration: Long = 0L

    private data class LocalSettingsState(
        val encryptionStatus: LocalEncryptionStatus,
        val printerConfig: PrinterConfig = PrinterConfig(),
        val devices: List<DeviceDto> = emptyList(),
        val isLoadingDevices: Boolean = false,
        val managedBranches: List<BranchDto> = emptyList(),
        val shopProfile: ShopProfilePayload? = null,
        val barcodeSettings: BarcodeSettingsPayload = BarcodeSettingsPayload(),
        val isSavingBarcodeSettings: Boolean = false,
        val ocrFlags: OcrFeatureFlags = OcrFeatureFlags(),
        val isLoadingShopProfile: Boolean = false,
        val isSavingSettings: Boolean = false,
        val settingsActionSuccessSeq: Long = 0L,
        val settingsActionError: ApiError? = null,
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
            managedBranches = local.managedBranches,
            shopProfile = local.shopProfile,
            barcodeSettings = local.barcodeSettings,
            isSavingBarcodeSettings = local.isSavingBarcodeSettings,
            ocrFlags = local.ocrFlags,
            isLoadingShopProfile = local.isLoadingShopProfile,
            isSavingSettings = local.isSavingSettings,
            settingsActionSuccessSeq = local.settingsActionSuccessSeq,
            settingsActionError = local.settingsActionError,
            encryptionStatus = local.encryptionStatus,
            printerConfig = local.printerConfig,
            devices = local.devices,
            isLoadingDevices = local.isLoadingDevices,
            error = local.error,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), SettingsUiState())

    init {
        loadDevicesIfOwner()
        loadOwnerSettingsIfOwner()
    }

    fun switchBranch(branchId: String) {
        authRepository.selectBranch(branchId)
    }

    fun loadDevicesIfOwner() {
        val isOwner = authRepository.session.value?.isOwner == true
        if (!isOwner) return
        loadDevices()
    }

    fun loadOwnerSettingsIfOwner() {
        val isOwner = authRepository.session.value?.isOwner == true
        if (!isOwner) return
        loadOwnerSettings()
    }

    fun loadOwnerSettings() {
        if (authRepository.session.value?.isOwner != true) {
            localState.update {
                it.copy(
                    error = ApiError(
                        code = "forbidden",
                        message = "Only the business owner can access shop profile and branch settings.",
                    ),
                )
            }
            return
        }
        viewModelScope.launch {
            localState.update { it.copy(isLoadingShopProfile = true) }
            val profileRes = businessSettingsRepository.getShopProfile()
            val branchesRes = businessSettingsRepository.listAllBranches()
            val barcodeRes = businessSettingsRepository.getBarcodeSettings()
            localState.update { current ->
                current.copy(
                    isLoadingShopProfile = false,
                    shopProfile = (profileRes as? AppResult.Success)?.value ?: current.shopProfile,
                    managedBranches = (branchesRes as? AppResult.Success)?.value ?: current.managedBranches,
                    barcodeSettings = (barcodeRes as? AppResult.Success)?.value ?: current.barcodeSettings,
                    error = (profileRes as? AppResult.Failure)?.error
                        ?: (branchesRes as? AppResult.Failure)?.error
                        ?: (barcodeRes as? AppResult.Failure)?.error
                        ?: current.error,
                )
            }
        }
    }

    fun setSmartConsumerLookupEnabled(enabled: Boolean) {
        if (authRepository.session.value?.isOwner != true) {
            localState.update {
                it.copy(
                    error = ApiError(
                        code = "forbidden",
                        message = "Only the business owner can update barcode lookup settings.",
                    ),
                )
            }
            return
        }
        viewModelScope.launch {
            localState.update { it.copy(isSavingBarcodeSettings = true, error = null) }
            // Fetch latest server config first so unrelated barcode settings fields are preserved.
            val current = when (val fetched = businessSettingsRepository.getBarcodeSettings()) {
                is AppResult.Success -> fetched.value
                is AppResult.Failure -> {
                    localState.update { it.copy(isSavingBarcodeSettings = false, error = fetched.error) }
                    return@launch
                }
            }
            val updated = current.copy(enableSmartConsumerLookup = enabled)
            when (val res = businessSettingsRepository.updateBarcodeSettings(updated)) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(isSavingBarcodeSettings = false, barcodeSettings = updated)
                    }
                    _messages.trySend("Barcode lookup settings saved.")
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSavingBarcodeSettings = false, error = res.error) }
                }
            }
        }
    }

    fun saveShopProfile(
        shopName: String,
        gstin: String?,
        address: String?,
        phone: String?,
        email: String?,
        invoiceHeader: String?,
        invoiceFooter: String?,
    ) {
        if (authRepository.session.value?.isOwner != true) {
            localState.update {
                it.copy(
                    settingsActionError = ApiError(
                        code = "forbidden",
                        message = "Only the business owner can update shop profile settings.",
                    ),
                )
            }
            return
        }
        val trimmedName = shopName.trim()
        if (trimmedName.isEmpty()) {
            localState.update {
                it.copy(
                    settingsActionError = ApiError(
                        code = "validation_error",
                        message = "Business / shop name is required.",
                    ),
                )
            }
            return
        }
        val payload = ShopProfilePayload(
            shopName = trimmedName,
            gstin = gstin?.trim()?.ifEmpty { null },
            address = address?.trim()?.ifEmpty { null },
            phone = phone?.trim()?.ifEmpty { null },
            email = email?.trim()?.ifEmpty { null },
            invoiceHeader = invoiceHeader?.trim()?.ifEmpty { null },
            invoiceFooter = invoiceFooter?.trim()?.ifEmpty { null },
        )
        viewModelScope.launch {
            localState.update { it.copy(isSavingSettings = true, settingsActionError = null) }
            when (val res = businessSettingsRepository.updateShopProfile(payload)) {
                is AppResult.Success -> {
                    localState.update {
                        it.copy(
                            isSavingSettings = false,
                            shopProfile = payload,
                            settingsActionSuccessSeq = it.settingsActionSuccessSeq + 1L,
                        )
                    }
                    _messages.trySend("Business profile updated.")
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSavingSettings = false, settingsActionError = res.error) }
                }
            }
        }
    }

    fun createBranch(
        code: String,
        name: String,
        address: String?,
        phone: String?,
        email: String?,
        gstin: String?,
        locationType: String,
        switchImmediately: Boolean = true,
    ) {
        if (authRepository.session.value?.isOwner != true) {
            localState.update {
                it.copy(
                    settingsActionError = ApiError(
                        code = "forbidden",
                        message = "Only the business owner can create branches or godowns.",
                    ),
                )
            }
            return
        }
        val normalizedCode = code.trim().uppercase()
        if (!BRANCH_CODE_REGEX.matches(normalizedCode)) {
            localState.update {
                it.copy(
                    settingsActionError = ApiError(
                        code = "validation_error",
                        message = "Branch code must be 1–3 uppercase alphanumeric characters, not starting with 0 (e.g. S02, G01).",
                    ),
                )
            }
            return
        }
        val trimmedName = name.trim()
        if (trimmedName.isEmpty()) {
            localState.update {
                it.copy(
                    settingsActionError = ApiError(
                        code = "validation_error",
                        message = "Branch / godown name is required.",
                    ),
                )
            }
            return
        }

        viewModelScope.launch {
            localState.update { it.copy(isSavingSettings = true, settingsActionError = null) }
            when (
                val res = businessSettingsRepository.createBranch(
                    code = normalizedCode,
                    name = trimmedName,
                    address = address,
                    phone = phone,
                    email = email,
                    gstin = gstin,
                    locationType = locationType,
                )
            ) {
                is AppResult.Success -> {
                    val createdId = res.value
                    val refreshed = businessSettingsRepository.listAllBranches()
                    if (switchImmediately && createdId.isNotBlank()) {
                        authRepository.selectBranch(createdId)
                    }
                    localState.update {
                        it.copy(
                            isSavingSettings = false,
                            managedBranches = (refreshed as? AppResult.Success)?.value ?: it.managedBranches,
                            settingsActionSuccessSeq = it.settingsActionSuccessSeq + 1L,
                        )
                    }
                    _messages.trySend("Location '$trimmedName' created.")
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSavingSettings = false, settingsActionError = res.error) }
                }
            }
        }
    }

    fun updateBranch(
        id: String,
        name: String,
        address: String?,
        phone: String?,
        email: String?,
        gstin: String?,
        isActive: Boolean,
        locationType: String,
    ) {
        if (authRepository.session.value?.isOwner != true) {
            localState.update {
                it.copy(
                    settingsActionError = ApiError(
                        code = "forbidden",
                        message = "Only the business owner can edit branches or godowns.",
                    ),
                )
            }
            return
        }
        val trimmedName = name.trim()
        if (trimmedName.isEmpty()) {
            localState.update {
                it.copy(
                    settingsActionError = ApiError(
                        code = "validation_error",
                        message = "Branch / godown name is required.",
                    ),
                )
            }
            return
        }

        viewModelScope.launch {
            localState.update { it.copy(isSavingSettings = true, settingsActionError = null) }
            when (
                val res = businessSettingsRepository.updateBranch(
                    id = id,
                    name = trimmedName,
                    address = address,
                    phone = phone,
                    email = email,
                    gstin = gstin,
                    isActive = isActive,
                    locationType = locationType,
                )
            ) {
                is AppResult.Success -> {
                    val refreshed = businessSettingsRepository.listAllBranches()
                    localState.update {
                        it.copy(
                            isSavingSettings = false,
                            managedBranches = (refreshed as? AppResult.Success)?.value ?: it.managedBranches,
                            settingsActionSuccessSeq = it.settingsActionSuccessSeq + 1L,
                        )
                    }
                    _messages.trySend("Location '$trimmedName' updated.")
                }
                is AppResult.Failure -> {
                    localState.update { it.copy(isSavingSettings = false, settingsActionError = res.error) }
                }
            }
        }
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

    fun deleteDevice(device: DeviceDto) {
        val id = device.id ?: return
        val mutationGen = ++devicesRequestGeneration
        viewModelScope.launch {
            localState.update { it.copy(isLoadingDevices = true, error = null) }
            when (val res = deviceRepository.deleteDevice(id, "Deleted by owner from Android", device.rowVersion)) {
                is AppResult.Success -> {
                    _messages.trySend("Device deleted.")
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

    fun setInvoiceOcrEnabled(enabled: Boolean) {
        ocrPreferences.setInvoiceOcrEnabled(enabled)
        localState.update { it.copy(ocrFlags = ocrPreferences.load()) }
    }

    fun setOnDeviceAiFallbackEnabled(enabled: Boolean) {
        ocrPreferences.setOnDeviceAiFallbackEnabled(enabled)
        localState.update { it.copy(ocrFlags = ocrPreferences.load()) }
    }

    fun savePrinterConfig(config: PrinterConfig) {
        printerPreferences.save(config)
        val saved = printerPreferences.load()
        localState.update { it.copy(printerConfig = saved) }
        _messages.trySend("Printer settings saved (${saved.mode.name}).")
    }

    fun dismissSettingsActionError() {
        localState.update { it.copy(settingsActionError = null) }
    }

    fun dismissError() {
        localState.update { it.copy(error = null) }
    }

    companion object {
        private val BRANCH_CODE_REGEX = Regex("^[A-Z1-9][A-Z0-9]{0,2}$")
    }
}
