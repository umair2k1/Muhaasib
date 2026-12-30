package com.muhaasib.app.ui.settings

import android.Manifest
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Devices
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Language
import androidx.compose.material.icons.automirrored.filled.Logout
import androidx.compose.material.icons.filled.Palette
import androidx.compose.material.icons.filled.Print
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.Security
import androidx.compose.material.icons.filled.Store
import androidx.compose.material.icons.filled.SystemUpdate
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.BranchDto
import com.muhaasib.app.api.generated.models.DeviceDto
import com.muhaasib.app.ocr.InvoiceOcrEngineProvider
import com.muhaasib.app.ocr.OcrAiEligibilityInfo
import com.muhaasib.app.core.i18n.AppLocale
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ShopProfilePayload
import com.muhaasib.app.core.printing.BluetoothEscPosPrinter
import com.muhaasib.app.core.printing.EscPosReceiptFormatter
import com.muhaasib.app.core.printing.OfflineReceiptPdfGenerator
import com.muhaasib.app.core.printing.PairedPrinterDevice
import com.muhaasib.app.core.printing.PrinterConfig
import com.muhaasib.app.core.printing.PrinterMode
import com.muhaasib.app.core.update.AppUpdatePhase
import com.muhaasib.app.core.update.AppUpdateUiState
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.localizedLocationTypeLabel
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.ThemeMode
import com.muhaasib.app.ui.update.localizedUpdateErrorMessage
import kotlinx.coroutines.launch

private const val DEVICE_FRIENDLY_NAME_MAX_LENGTH = 120

/**
 * Expands backend fallback names like `Other (erify-device)` (created from `{platform} ({shortId})`
 * in Device.cs when `deviceId.Length > 16`) back to the full device id while leaving custom
 * friendly names untouched.
 */
internal fun formatDeviceDisplayName(device: DeviceDto): String {
    val fullId = device.deviceId.orEmpty().trim()
    val rawName = device.friendlyName?.trim().orEmpty()
    if (rawName.isEmpty()) return fullId
    val platform = device.platform?.trim().orEmpty()
    if (fullId.length > 16 && platform.isNotEmpty()) {
        val shortId = fullId.takeLast(12)
        val expectedFallback = "$platform ($shortId)".take(DEVICE_FRIENDLY_NAME_MAX_LENGTH)
        if (rawName == expectedFallback) {
            return "$platform ($fullId)"
        }
    }
    return rawName
}

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
fun SettingsAndDevicesScreen(
    state: SettingsUiState,
    onSwitchBranch: (String) -> Unit,
    onSaveShopProfile: (
        shopName: String,
        gstin: String?,
        address: String?,
        phone: String?,
        email: String?,
        invoiceHeader: String?,
        invoiceFooter: String?,
    ) -> Unit = { _, _, _, _, _, _, _ -> },
    onCreateBranch: (
        code: String,
        name: String,
        address: String?,
        phone: String?,
        email: String?,
        gstin: String?,
        locationType: String,
    ) -> Unit = { _, _, _, _, _, _, _ -> },
    onUpdateBranch: (
        id: String,
        name: String,
        address: String?,
        phone: String?,
        email: String?,
        gstin: String?,
        isActive: Boolean,
        locationType: String,
    ) -> Unit = { _, _, _, _, _, _, _, _ -> },
    onDismissSettingsActionError: () -> Unit = {},
    onLoadDevices: () -> Unit,
    onApproveDevice: (DeviceDto) -> Unit,
    onRejectDevice: (DeviceDto) -> Unit,
    onRevokeDevice: (DeviceDto) -> Unit,
    onDeleteDevice: (DeviceDto) -> Unit = {},
    onSignOut: () -> Unit,
    onDismissError: () -> Unit,
    onSavePrinterConfig: (PrinterConfig) -> Unit = {},
    activeLocale: AppLocale = AppLocale.ENGLISH,
    localeSaveError: AppLocale? = null,
    onSelectLocale: (AppLocale) -> Unit = {},
    onRetrySaveLocale: () -> Unit = {},
    themeMode: ThemeMode = ThemeMode.SYSTEM,
    dynamicColor: Boolean = false,
    onSelectThemeMode: (ThemeMode) -> Unit = {},
    onToggleDynamicColor: (Boolean) -> Unit = {},
    onToggleSmartConsumerLookup: (Boolean) -> Unit = {},
    onToggleInvoiceOcr: (Boolean) -> Unit = {},
    onToggleOnDeviceAiFallback: (Boolean) -> Unit = {},
    appVersionLabel: String = "",
    updateUiState: AppUpdateUiState = AppUpdateUiState(),
    onCheckForUpdates: () -> Unit = {},
    onOpenUpdateSheet: () -> Unit = {},
    modifier: Modifier = Modifier,
) {
    val session = state.session
    val isOwner = session?.isOwner == true
    val context = LocalContext.current
    val scope = rememberCoroutineScope()

    var showProfileSheet by remember { mutableStateOf(false) }
    var showBranchSheet by remember { mutableStateOf(false) }
    var editingBranch by remember { mutableStateOf<BranchDto?>(null) }
    var showBluetoothPicker by remember { mutableStateOf(false) }
    var showSignOutSheet by remember { mutableStateOf(false) }
    var pendingDeleteDevice by remember { mutableStateOf<DeviceDto?>(null) }
    var pairedPrinters by remember { mutableStateOf<List<PairedPrinterDevice>>(emptyList()) }
    var printerStatusMsg by remember { mutableStateOf<String?>(null) }
    var draftPrinter by remember(state.printerConfig) { mutableStateOf(state.printerConfig) }
    var wifiPortText by remember(state.printerConfig) { mutableStateOf(state.printerConfig.wifiPort.toString()) }
    var aiEligibility by remember { mutableStateOf<OcrAiEligibilityInfo?>(null) }

    LaunchedEffect(Unit) {
        aiEligibility = InvoiceOcrEngineProvider.create(context).checkAiEligibility()
    }

    val btNoneMessage = stringResource(R.string.settings_printer_bt_none)
    val btPermissionDeniedMessage = stringResource(R.string.bt_permission_denied)
    val btPermissionLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.RequestPermission(),
    ) { granted ->
        if (granted) {
            BluetoothEscPosPrinter.listPairedDevices(context)
                .onSuccess { list ->
                    pairedPrinters = list
                    showBluetoothPicker = true
                    if (list.isEmpty()) {
                        printerStatusMsg = btNoneMessage
                    }
                }
                .onFailure { printerStatusMsg = it.message }
        } else {
            printerStatusMsg = btPermissionDeniedMessage
        }
    }

    LaunchedEffect(state.settingsActionSuccessSeq) {
        if (state.settingsActionSuccessSeq > 0L) {
            showProfileSheet = false
            showBranchSheet = false
            editingBranch = null
        }
    }

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        if (state.error != null) {
            item(key = "settings-error") {
                ApiErrorBanner(error = state.error, onDismiss = onDismissError)
            }
        }

        item(key = "settings-account") {
            Surface(
                shape = MuhaasibShapeTokens.HeroCard,
                color = MaterialTheme.colorScheme.primaryContainer,
                contentColor = MaterialTheme.colorScheme.onPrimaryContainer,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Row(
                    modifier = Modifier.padding(18.dp),
                    horizontalArrangement = Arrangement.spacedBy(14.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    InitialsAvatar(name = session?.displayName.orEmpty().ifBlank { "?" }, size = 52.dp)
                    Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(
                            text = stringResource(R.string.settings_account_section),
                            style = MaterialTheme.typography.labelMedium,
                            color = MaterialTheme.colorScheme.onPrimaryContainer.copy(alpha = 0.8f),
                        )
                        if (session != null) {
                            val roleLabel = if (isOwner) stringResource(R.string.role_owner) else stringResource(R.string.role_worker)
                            val displayName = session.displayName.trim()
                            val accountHeading = if (
                                displayName.isEmpty() ||
                                displayName.equals(roleLabel, ignoreCase = true) ||
                                (isOwner && displayName.equals("Owner", ignoreCase = true))
                            ) {
                                roleLabel
                            } else {
                                "$displayName ($roleLabel)"
                            }
                            Text(
                                text = accountHeading,
                                style = MaterialTheme.typography.titleMedium,
                                fontWeight = FontWeight.Bold,
                            )
                            Text(
                                text = stringResource(R.string.device_id_label, session.deviceId),
                                style = MaterialTheme.typography.labelSmall.copy(fontFamily = FontFamily.Monospace),
                                color = MaterialTheme.colorScheme.onPrimaryContainer.copy(alpha = 0.85f),
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                    }
                }
            }
        }

        item(key = "settings-branches-switch") {
            SettingsCardContainer(
                icon = Icons.Default.Store,
                title = stringResource(R.string.settings_switch_location),
            ) {
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    state.branches.forEach { branch ->
                        FilterChip(
                            selected = branch.id == session?.activeBranchId,
                            onClick = { onSwitchBranch(branch.id) },
                            shape = MuhaasibShapeTokens.Pill,
                            label = {
                                Text("${branch.name} (${branch.code} • ${localizedLocationTypeLabel(branch.locationType)})")
                            },
                        )
                    }
                }
            }
        }

        item(key = "settings-language") {
            SettingsCardContainer(
                icon = Icons.Default.Language,
                title = stringResource(R.string.language_section_title),
            ) {
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    AppLocale.entries.forEach { locale ->
                        FilterChip(
                            selected = activeLocale == locale,
                            onClick = { onSelectLocale(locale) },
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text(locale.nativeName) },
                        )
                    }
                }
                Text(
                    text = stringResource(R.string.language_rtl_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                if (localeSaveError != null) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = stringResource(R.string.language_save_failed_message, localeSaveError.nativeName),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.error,
                            modifier = Modifier.weight(1f),
                        )
                        TextButton(onClick = onRetrySaveLocale) {
                            Text(stringResource(R.string.action_retry))
                        }
                    }
                }
            }
        }

        item(key = "settings-appearance") {
            SettingsCardContainer(
                icon = Icons.Default.Palette,
                title = stringResource(R.string.settings_appearance_section),
            ) {
                Text(
                    text = stringResource(R.string.settings_theme_mode_label),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                val modes = listOf(
                    ThemeMode.SYSTEM to R.string.settings_theme_system,
                    ThemeMode.LIGHT to R.string.settings_theme_light,
                    ThemeMode.DARK to R.string.settings_theme_dark,
                )
                SingleChoiceSegmentedButtonRow(modifier = Modifier.fillMaxWidth()) {
                    modes.forEachIndexed { index, (mode, labelRes) ->
                        SegmentedButton(
                            selected = themeMode == mode,
                            onClick = { onSelectThemeMode(mode) },
                            shape = SegmentedButtonDefaults.itemShape(index = index, count = modes.size),
                            label = {
                                Text(
                                    text = stringResource(labelRes),
                                    maxLines = 1,
                                    softWrap = false,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            },
                        )
                    }
                }
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp)
                            .toggleable(
                                value = dynamicColor,
                                onValueChange = onToggleDynamicColor,
                                role = Role.Switch,
                            ),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = stringResource(R.string.settings_dynamic_color_label),
                                style = MaterialTheme.typography.bodyMedium,
                                fontWeight = FontWeight.Medium,
                            )
                            Text(
                                text = stringResource(R.string.settings_dynamic_color_subtitle),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        Spacer(Modifier.width(12.dp))
                        Switch(
                            checked = dynamicColor,
                            onCheckedChange = null,
                        )
                    }
                }
            }
        }

        if (isOwner) {
            item(key = "settings-profile") {
                SettingsCardContainer(
                    icon = Icons.Default.Store,
                    title = stringResource(R.string.settings_business_profile_section),
                    trailing = {
                        OutlinedButton(
                            onClick = {
                                onDismissSettingsActionError()
                                showProfileSheet = true
                            },
                            enabled = !state.isLoadingShopProfile,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Icon(Icons.Default.Edit, contentDescription = null, modifier = Modifier.size(16.dp))
                            Spacer(Modifier.width(4.dp))
                            Text(stringResource(R.string.settings_edit_profile))
                        }
                    },
                ) {
                    val profile = state.shopProfile
                    if (profile == null || profile.shopName.isBlank()) {
                        Text(
                            text = stringResource(R.string.settings_business_profile_empty),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    } else {
                        Text(profile.shopName, fontWeight = FontWeight.SemiBold)
                        profile.gstin?.takeIf { it.isNotBlank() }?.let {
                            Text(stringResource(R.string.settings_gstin_value, it), style = MaterialTheme.typography.bodySmall)
                        }
                        profile.phone?.takeIf { it.isNotBlank() }?.let {
                            Text(stringResource(R.string.settings_phone_value, it), style = MaterialTheme.typography.bodySmall)
                        }
                        profile.address?.takeIf { it.isNotBlank() }?.let {
                            Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
            }

            item(key = "settings-locations") {
                SettingsCardContainer(
                    icon = Icons.Default.Store,
                    title = stringResource(R.string.settings_branches_manage_section),
                    trailing = {
                        Button(
                            onClick = {
                                editingBranch = null
                                onDismissSettingsActionError()
                                showBranchSheet = true
                            },
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                            Spacer(Modifier.width(4.dp))
                            Text(stringResource(R.string.settings_add_branch))
                        }
                    },
                ) {
                    if (state.managedBranches.isEmpty()) {
                        Text(
                            text = stringResource(R.string.settings_branches_empty),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    } else {
                        state.managedBranches.forEachIndexed { idx, branch ->
                            if (idx > 0) HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                    Text(
                                        text = "${branch.name.orEmpty()} (${branch.code.orEmpty()})",
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                    val activeStatusLabel = stringResource(
                                        if (branch.isActive == true) {
                                            R.string.settings_branch_status_active
                                        } else {
                                            R.string.settings_branch_status_inactive
                                        },
                                    )
                                    Text(
                                        text = stringResource(
                                            R.string.settings_branch_meta,
                                            localizedLocationTypeLabel(branch.locationType ?: "Shop"),
                                            activeStatusLabel,
                                        ),
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                    branch.address?.takeIf { it.isNotBlank() }?.let {
                                        Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                    }
                                }
                                Row(verticalAlignment = Alignment.CenterVertically) {
                                    val branchId = branch.id
                                    if (branch.isActive == true && branchId != null && branchId != session?.activeBranchId) {
                                        TextButton(onClick = { onSwitchBranch(branchId) }) {
                                            Text(stringResource(R.string.settings_switch_short))
                                        }
                                    }
                                    IconButton(
                                        onClick = {
                                            editingBranch = branch
                                            onDismissSettingsActionError()
                                            showBranchSheet = true
                                        },
                                        modifier = Modifier.size(48.dp),
                                    ) {
                                        Icon(Icons.Default.Edit, contentDescription = stringResource(R.string.settings_edit_branch))
                                    }
                                }
                            }
                        }
                    }
                }
            }

            item(key = "settings-barcode-lookup") {
                SettingsCardContainer(
                    icon = Icons.Default.QrCodeScanner,
                    title = stringResource(R.string.settings_barcode_section),
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp)
                            .toggleable(
                                value = state.barcodeSettings.enableSmartConsumerLookup,
                                enabled = !state.isSavingBarcodeSettings && !state.isLoadingShopProfile,
                                onValueChange = onToggleSmartConsumerLookup,
                                role = Role.Switch,
                            ),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            Text(
                                text = stringResource(R.string.settings_smart_consumer_title),
                                style = MaterialTheme.typography.bodyMedium,
                                fontWeight = FontWeight.Medium,
                            )
                            Text(
                                text = stringResource(R.string.settings_smart_consumer_subtitle),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        Spacer(Modifier.width(12.dp))
                        Switch(
                            checked = state.barcodeSettings.enableSmartConsumerLookup,
                            enabled = !state.isSavingBarcodeSettings && !state.isLoadingShopProfile,
                            onCheckedChange = null,
                        )
                    }
                }
            }
        }

        item(key = "settings-invoice-ocr") {
            val aiInfo = aiEligibility
            val moduleCompiledIn = aiInfo?.moduleCompiledIn != false
            val aiRamEligible = aiInfo?.ramEligible == true
            val aiSubtitle = when {
                aiInfo == null -> stringResource(R.string.ocr_ai_status_checking)
                !aiInfo.moduleCompiledIn -> stringResource(R.string.settings_ocr_ai_unavailable_module)
                else -> aiInfo.message
            }
            SettingsCardContainer(
                icon = Icons.Default.QrCodeScanner,
                title = stringResource(R.string.settings_ocr_section),
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp)
                        .toggleable(
                            value = state.ocrFlags.enableInvoiceOcr && moduleCompiledIn,
                            enabled = moduleCompiledIn,
                            onValueChange = onToggleInvoiceOcr,
                            role = Role.Switch,
                        ),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                        Text(
                            text = stringResource(R.string.settings_ocr_enabled_title),
                            style = MaterialTheme.typography.bodyMedium,
                            fontWeight = FontWeight.Medium,
                        )
                        Text(
                            text = stringResource(R.string.settings_ocr_enabled_subtitle),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    Spacer(Modifier.width(12.dp))
                    Switch(
                        checked = state.ocrFlags.enableInvoiceOcr && moduleCompiledIn,
                        enabled = moduleCompiledIn,
                        onCheckedChange = null,
                    )
                }
                HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp)
                        .toggleable(
                            value = state.ocrFlags.enableOnDeviceAiFallback && moduleCompiledIn && aiRamEligible,
                            enabled = moduleCompiledIn && aiRamEligible && state.ocrFlags.enableInvoiceOcr,
                            onValueChange = onToggleOnDeviceAiFallback,
                            role = Role.Switch,
                        ),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                        Text(
                            text = stringResource(R.string.settings_ocr_ai_title),
                            style = MaterialTheme.typography.bodyMedium,
                            fontWeight = FontWeight.Medium,
                        )
                        Text(
                            text = aiSubtitle,
                            style = MaterialTheme.typography.bodySmall,
                            color = if (aiInfo != null && !aiInfo.ramEligible && aiInfo.moduleCompiledIn) {
                                MaterialTheme.colorScheme.error
                            } else {
                                MaterialTheme.colorScheme.onSurfaceVariant
                            },
                        )
                    }
                    Spacer(Modifier.width(12.dp))
                    Switch(
                        checked = state.ocrFlags.enableOnDeviceAiFallback && moduleCompiledIn && aiRamEligible,
                        enabled = moduleCompiledIn && aiRamEligible && state.ocrFlags.enableInvoiceOcr,
                        onCheckedChange = null,
                    )
                }
            }
        }

        val enc = state.encryptionStatus
        if (enc != null) {
            item(key = "settings-security") {
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainerHigh,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Icon(Icons.Default.Security, contentDescription = null, tint = MaterialTheme.colorScheme.primary)
                            Text(
                                text = stringResource(R.string.settings_security_section),
                                style = MaterialTheme.typography.titleMedium,
                                fontWeight = FontWeight.SemiBold,
                            )
                        }
                        Text(
                            text = stringResource(R.string.settings_key_protection, enc.protectionLevel.name),
                            style = MaterialTheme.typography.bodySmall,
                        )
                        val yes = stringResource(R.string.yes_label)
                        val no = stringResource(R.string.no_label)
                        Text(
                            text = stringResource(
                                R.string.settings_dek_status,
                                if (enc.databaseDekWrapped) yes else no,
                                if (enc.localBackupDekWrapped) yes else no,
                            ),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }
        }

        item(key = "settings-devices-header") {
            SettingsCardContainer(
                icon = Icons.Default.Devices,
                title = stringResource(R.string.settings_devices_section),
                trailing = {
                    OutlinedButton(
                        onClick = onLoadDevices,
                        enabled = !state.isLoadingDevices,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.settings_devices_load))
                    }
                },
            ) {
                Text(
                    text = stringResource(R.string.settings_devices_retention_caveat),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                if (!isOwner) {
                    Text(
                        text = stringResource(R.string.devices_owner_only_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
        }

        if (state.devices.isEmpty() && isOwner) {
            item(key = "settings-devices-empty") {
                Text(
                    stringResource(R.string.devices_none_found),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(horizontal = 4.dp),
                )
            }
        } else {
            items(state.devices, key = { it.id ?: it.deviceId.orEmpty() }) { device ->
                val isCurrentDevice = !device.deviceId.isNullOrBlank() && device.deviceId == session?.deviceId
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.Top,
                        ) {
                            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                                Text(
                                    text = formatDeviceDisplayName(device),
                                    fontWeight = FontWeight.SemiBold,
                                )
                                Text(
                                    text = "${device.platform.orEmpty()} • ${device.deviceId.orEmpty()}",
                                    style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                if (isCurrentDevice) {
                                    StatusPill(
                                        text = stringResource(R.string.settings_this_device_badge),
                                        tone = StatusTone.PRIMARY,
                                    )
                                }
                            }
                            Spacer(Modifier.width(8.dp))
                            StatusPill(
                                text = device.status.orEmpty(),
                                tone = deviceStatusTone(device.status),
                                showDot = true,
                            )
                        }
                        if (isOwner) {
                            FlowRow(
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                verticalArrangement = Arrangement.spacedBy(4.dp),
                            ) {
                                if (device.status == "Pending") {
                                    Button(
                                        onClick = { onApproveDevice(device) },
                                        enabled = !state.isLoadingDevices,
                                        shape = MuhaasibShapeTokens.Pill,
                                        modifier = Modifier.heightIn(min = 48.dp),
                                    ) {
                                        Text(stringResource(R.string.device_approve))
                                    }
                                    OutlinedButton(
                                        onClick = { onRejectDevice(device) },
                                        enabled = !state.isLoadingDevices,
                                        shape = MuhaasibShapeTokens.Pill,
                                        modifier = Modifier.heightIn(min = 48.dp),
                                    ) {
                                        Text(stringResource(R.string.device_reject))
                                    }
                                }
                                if (device.status == "Approved" && !isCurrentDevice) {
                                    OutlinedButton(
                                        onClick = { onRevokeDevice(device) },
                                        enabled = !state.isLoadingDevices,
                                        colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
                                        shape = MuhaasibShapeTokens.Pill,
                                        modifier = Modifier.heightIn(min = 48.dp),
                                    ) {
                                        Text(stringResource(R.string.device_revoke))
                                    }
                                }
                                if (!isCurrentDevice && device.status in setOf("Pending", "Rejected", "Revoked")) {
                                    OutlinedButton(
                                        onClick = { pendingDeleteDevice = device },
                                        enabled = !state.isLoadingDevices,
                                        colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
                                        shape = MuhaasibShapeTokens.Pill,
                                        modifier = Modifier.heightIn(min = 48.dp),
                                    ) {
                                        Text(stringResource(R.string.device_delete))
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        item(key = "settings-printer") {
            SettingsCardContainer(
                icon = Icons.Default.Print,
                title = stringResource(R.string.settings_printer_section),
            ) {
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    val modes = listOf(
                        PrinterMode.SYSTEM_PDF to stringResource(R.string.settings_printer_mode_pdf),
                        PrinterMode.WIFI_LAN to stringResource(R.string.settings_printer_mode_wifi),
                        PrinterMode.BLUETOOTH to stringResource(R.string.settings_printer_mode_bt),
                    )
                    modes.forEach { (mode, label) ->
                        FilterChip(
                            selected = draftPrinter.mode == mode,
                            onClick = { draftPrinter = draftPrinter.copy(mode = mode) },
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text(label) },
                        )
                    }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    FilterChip(
                        selected = draftPrinter.paperWidthMm == PrinterConfig.PAPER_58MM,
                        onClick = { draftPrinter = draftPrinter.copy(paperWidthMm = PrinterConfig.PAPER_58MM) },
                        shape = MuhaasibShapeTokens.Pill,
                        label = { Text(stringResource(R.string.settings_printer_paper_58)) },
                    )
                    FilterChip(
                        selected = draftPrinter.paperWidthMm == PrinterConfig.PAPER_80MM,
                        onClick = { draftPrinter = draftPrinter.copy(paperWidthMm = PrinterConfig.PAPER_80MM) },
                        shape = MuhaasibShapeTokens.Pill,
                        label = { Text(stringResource(R.string.settings_printer_paper_80)) },
                    )
                }
                if (draftPrinter.mode == PrinterMode.WIFI_LAN) {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                        OutlinedTextField(
                            value = draftPrinter.wifiHost,
                            onValueChange = { draftPrinter = draftPrinter.copy(wifiHost = it) },
                            label = { Text(stringResource(R.string.settings_printer_host_label)) },
                            singleLine = true,
                            shape = MaterialTheme.shapes.medium,
                            modifier = Modifier.weight(2f),
                        )
                        OutlinedTextField(
                            value = wifiPortText,
                            onValueChange = { wifiPortText = it },
                            label = { Text(stringResource(R.string.settings_printer_port_label)) },
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                            singleLine = true,
                            shape = MaterialTheme.shapes.medium,
                            modifier = Modifier.weight(1f),
                        )
                    }
                } else if (draftPrinter.mode == PrinterMode.BLUETOOTH) {
                    if (draftPrinter.bluetoothAddress.isNotBlank()) {
                        Text(
                            text = stringResource(
                                R.string.settings_printer_bt_selected,
                                draftPrinter.bluetoothName.ifBlank { draftPrinter.bluetoothAddress },
                            ),
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                    OutlinedButton(
                        onClick = {
                            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S &&
                                !BluetoothEscPosPrinter.hasConnectPermission(context)
                            ) {
                                btPermissionLauncher.launch(Manifest.permission.BLUETOOTH_CONNECT)
                            } else {
                                BluetoothEscPosPrinter.listPairedDevices(context)
                                    .onSuccess { list ->
                                        pairedPrinters = list
                                        showBluetoothPicker = true
                                        if (list.isEmpty()) {
                                            printerStatusMsg = btNoneMessage
                                        }
                                    }
                                    .onFailure { printerStatusMsg = it.message }
                            }
                        },
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.settings_printer_pick_bt))
                    }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Button(
                        onClick = {
                            val parsedPort = wifiPortText.trim().toIntOrNull()
                                ?.takeIf { it in 1..65535 } ?: PrinterConfig.DEFAULT_ESC_POS_PORT
                            val updated = draftPrinter.copy(wifiPort = parsedPort)
                            draftPrinter = updated
                            onSavePrinterConfig(updated)
                        },
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.settings_printer_save))
                    }
                    OutlinedButton(
                        onClick = {
                            val parsedPort = wifiPortText.trim().toIntOrNull()
                                ?.takeIf { it in 1..65535 } ?: PrinterConfig.DEFAULT_ESC_POS_PORT
                            val cfg = draftPrinter.copy(wifiPort = parsedPort)
                            val activeBranchName = state.branches.firstOrNull { it.id == session?.activeBranchId }?.name ?: "Main"
                            val testReceipt = EscPosReceiptFormatter.buildTestReceipt(
                                shopName = state.shopProfile?.shopName ?: activeBranchName,
                                branchName = activeBranchName,
                                dateTimeText = java.time.LocalDateTime.now(java.time.ZoneId.of("Asia/Kolkata"))
                                    .format(java.time.format.DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm", java.util.Locale.ROOT)),
                            )
                            scope.launch {
                                OfflineReceiptPdfGenerator.printReceipt(context, cfg, testReceipt)
                                    .onSuccess { printerStatusMsg = it }
                                    .onFailure { printerStatusMsg = it.message ?: "Print failed." }
                            }
                        },
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.settings_printer_test))
                    }
                }
                if (!printerStatusMsg.isNullOrBlank()) {
                    Text(printerStatusMsg.orEmpty(), style = MaterialTheme.typography.bodySmall)
                }
            }
        }

        item(key = "settings-about-update") {
            val displayVersion = appVersionLabel.ifBlank {
                if (updateUiState.currentVersionName.isNotBlank()) {
                    "${updateUiState.currentVersionName} (${updateUiState.currentVersionCode})"
                } else {
                    "—"
                }
            }
            SettingsCardContainer(
                icon = Icons.Default.SystemUpdate,
                title = stringResource(R.string.settings_about_section),
            ) {
                Text(
                    text = stringResource(R.string.settings_about_version_value, displayVersion),
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.Medium,
                )
                val statusText = when (updateUiState.phase) {
                    AppUpdatePhase.CHECKING -> stringResource(R.string.update_status_checking)
                    AppUpdatePhase.UP_TO_DATE -> stringResource(R.string.update_status_up_to_date)
                    AppUpdatePhase.AVAILABLE -> updateUiState.availableManifest?.let {
                        stringResource(R.string.update_status_available, it.versionName)
                    }
                    AppUpdatePhase.DOWNLOADING -> stringResource(
                        R.string.update_status_downloading,
                        (updateUiState.downloadFraction * 100f).toInt(),
                    )
                    AppUpdatePhase.READY_TO_INSTALL -> stringResource(R.string.update_ready_short)
                    AppUpdatePhase.ERROR -> localizedUpdateErrorMessage(updateUiState.errorKind)
                    AppUpdatePhase.IDLE -> null
                }
                if (!statusText.isNullOrBlank()) {
                    Text(
                        text = statusText,
                        style = MaterialTheme.typography.bodySmall,
                        color = if (updateUiState.phase == AppUpdatePhase.ERROR) {
                            MaterialTheme.colorScheme.error
                        } else {
                            MaterialTheme.colorScheme.onSurfaceVariant
                        },
                    )
                }
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    OutlinedButton(
                        onClick = onCheckForUpdates,
                        enabled = updateUiState.phase != AppUpdatePhase.CHECKING &&
                            updateUiState.phase != AppUpdatePhase.DOWNLOADING,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.update_check_action))
                    }
                    if (updateUiState.availableManifest != null) {
                        Button(
                            onClick = onOpenUpdateSheet,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Text(
                                text = when (updateUiState.phase) {
                                    AppUpdatePhase.READY_TO_INSTALL -> stringResource(R.string.update_action_install)
                                    AppUpdatePhase.DOWNLOADING -> stringResource(R.string.update_action_view)
                                    else -> stringResource(R.string.update_action_view)
                                },
                            )
                        }
                    }
                }
            }
        }

        item(key = "settings-sign-out") {
            OutlinedButton(
                onClick = { showSignOutSheet = true },
                colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(min = 48.dp),
            ) {
                Icon(Icons.AutoMirrored.Filled.Logout, contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(8.dp))
                Text(stringResource(R.string.sign_out_button))
            }
        }
    }

    pendingDeleteDevice?.let { target ->
        val displayName = formatDeviceDisplayName(target)
        val statusLabel = target.status.orEmpty()
        val messageText = buildString {
            append(stringResource(R.string.device_delete_confirm_message, displayName, statusLabel))
            if (target.status == "Revoked") {
                append("\n\n")
                append(stringResource(R.string.device_delete_revoked_warning))
            }
        }
        AlertDialog(
            onDismissRequest = { pendingDeleteDevice = null },
            title = { Text(stringResource(R.string.device_delete_confirm_title)) },
            text = { Text(messageText) },
            confirmButton = {
                TextButton(
                    onClick = {
                        pendingDeleteDevice = null
                        onDeleteDevice(target)
                    },
                    colors = ButtonDefaults.textButtonColors(contentColor = MaterialTheme.colorScheme.error),
                ) {
                    Text(stringResource(R.string.device_delete))
                }
            },
            dismissButton = {
                TextButton(onClick = { pendingDeleteDevice = null }) {
                    Text(stringResource(R.string.common_cancel))
                }
            },
        )
    }

    if (showSignOutSheet) {
        val sheetState = rememberGuardedModalSheetState(isBusy = false)
        ModalBottomSheet(
            onDismissRequest = { showSignOutSheet = false },
            sheetState = sheetState,
            shape = MuhaasibShapeTokens.BottomSheet,
            containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 20.dp)
                    .padding(bottom = 24.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Text(
                    text = stringResource(R.string.settings_sign_out_confirm_title),
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.Bold,
                )
                Text(
                    text = stringResource(R.string.settings_sign_out_confirm_body),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                ) {
                    TextButton(onClick = { showSignOutSheet = false }) {
                        Text(stringResource(R.string.action_cancel))
                    }
                    Button(
                        onClick = {
                            showSignOutSheet = false
                            onSignOut()
                        },
                        colors = ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.error),
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.sign_out_button))
                    }
                }
            }
        }
    }

    if (showBluetoothPicker) {
        val sheetState = rememberGuardedModalSheetState(isBusy = false)
        ModalBottomSheet(
            onDismissRequest = { showBluetoothPicker = false },
            sheetState = sheetState,
            shape = MuhaasibShapeTokens.BottomSheet,
            containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 20.dp)
                    .padding(bottom = 24.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Text(
                    text = stringResource(R.string.settings_printer_pick_bt),
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.Bold,
                )
                if (pairedPrinters.isEmpty()) {
                    Text(stringResource(R.string.settings_printer_bt_none))
                } else {
                    LazyColumn(
                        modifier = Modifier
                            .fillMaxWidth()
                            .weight(1f, fill = false),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        items(pairedPrinters) { dev ->
                            OutlinedButton(
                                onClick = {
                                    draftPrinter = draftPrinter.copy(
                                        bluetoothAddress = dev.address,
                                        bluetoothName = dev.name,
                                    )
                                    showBluetoothPicker = false
                                },
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .heightIn(min = 48.dp),
                            ) {
                                Text("${dev.name} (${dev.address})")
                            }
                        }
                    }
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.End,
                ) {
                    TextButton(onClick = { showBluetoothPicker = false }) {
                        Text(stringResource(R.string.action_close))
                    }
                }
            }
        }
    }

    if (showProfileSheet && isOwner) {
        ShopProfileEditorSheet(
            initial = state.shopProfile ?: ShopProfilePayload(),
            isSaving = state.isSavingSettings,
            error = state.settingsActionError,
            onDismissError = onDismissSettingsActionError,
            onDismiss = { showProfileSheet = false },
            onSave = onSaveShopProfile,
        )
    }

    if (showBranchSheet && isOwner) {
        BranchEditorSheet(
            editingBranch = editingBranch,
            isSaving = state.isSavingSettings,
            error = state.settingsActionError,
            onDismissError = onDismissSettingsActionError,
            onDismiss = {
                showBranchSheet = false
                editingBranch = null
            },
            onCreate = onCreateBranch,
            onUpdate = onUpdateBranch,
        )
    }
}

@Composable
private fun SettingsCardContainer(
    icon: androidx.compose.ui.graphics.vector.ImageVector,
    title: String,
    trailing: (@Composable () -> Unit)? = null,
    content: @Composable androidx.compose.foundation.layout.ColumnScope.() -> Unit,
) {
    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    modifier = Modifier.weight(1f),
                ) {
                    Icon(icon, contentDescription = null, tint = MaterialTheme.colorScheme.primary, modifier = Modifier.size(20.dp))
                    Text(
                        text = title,
                        style = MaterialTheme.typography.titleMedium,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
                if (trailing != null) {
                    Spacer(Modifier.width(8.dp))
                    trailing()
                }
            }
            content()
        }
    }
}

private fun deviceStatusTone(status: String?): StatusTone = when (status?.lowercase(java.util.Locale.ROOT)) {
    "approved", "active" -> StatusTone.SUCCESS
    "pending" -> StatusTone.WARNING
    "rejected", "revoked" -> StatusTone.ERROR
    else -> StatusTone.NEUTRAL
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ShopProfileEditorSheet(
    initial: ShopProfilePayload,
    isSaving: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSave: (
        shopName: String,
        gstin: String?,
        address: String?,
        phone: String?,
        email: String?,
        invoiceHeader: String?,
        invoiceFooter: String?,
    ) -> Unit,
) {
    var shopName by remember(initial) { mutableStateOf(initial.shopName) }
    var gstin by remember(initial) { mutableStateOf(initial.gstin.orEmpty()) }
    var address by remember(initial) { mutableStateOf(initial.address.orEmpty()) }
    var phone by remember(initial) { mutableStateOf(initial.phone.orEmpty()) }
    var email by remember(initial) { mutableStateOf(initial.email.orEmpty()) }
    var invoiceHeader by remember(initial) { mutableStateOf(initial.invoiceHeader.orEmpty()) }
    var invoiceFooter by remember(initial) { mutableStateOf(initial.invoiceFooter.orEmpty()) }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSaving)

    ModalBottomSheet(
        onDismissRequest = { if (!isSaving) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.settings_edit_profile),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError)
                }
                OutlinedTextField(
                    value = shopName,
                    onValueChange = { shopName = it },
                    label = { Text(stringResource(R.string.settings_field_shop_name)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = gstin,
                    onValueChange = { gstin = it },
                    label = { Text(stringResource(R.string.settings_field_gstin)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = phone,
                    onValueChange = { phone = it },
                    label = { Text(stringResource(R.string.settings_field_phone)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Phone),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = email,
                    onValueChange = { email = it },
                    label = { Text(stringResource(R.string.settings_field_email)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = address,
                    onValueChange = { address = it },
                    label = { Text(stringResource(R.string.settings_field_address)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = invoiceHeader,
                    onValueChange = { invoiceHeader = it },
                    label = { Text(stringResource(R.string.settings_field_invoice_header)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = invoiceFooter,
                    onValueChange = { invoiceFooter = it },
                    label = { Text(stringResource(R.string.settings_field_invoice_footer)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss, enabled = !isSaving) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    onClick = {
                        onSave(
                            shopName,
                            gstin.ifBlank { null },
                            address.ifBlank { null },
                            phone.ifBlank { null },
                            email.ifBlank { null },
                            invoiceHeader.ifBlank { null },
                            invoiceFooter.ifBlank { null },
                        )
                    },
                    enabled = !isSaving,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(if (isSaving) R.string.action_saving else R.string.action_save))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun BranchEditorSheet(
    editingBranch: BranchDto?,
    isSaving: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onCreate: (
        code: String,
        name: String,
        address: String?,
        phone: String?,
        email: String?,
        gstin: String?,
        locationType: String,
    ) -> Unit,
    onUpdate: (
        id: String,
        name: String,
        address: String?,
        phone: String?,
        email: String?,
        gstin: String?,
        isActive: Boolean,
        locationType: String,
    ) -> Unit,
) {
    val locationTypes = listOf("Shop", "Godown", "ServiceCounter")
    var code by remember(editingBranch) { mutableStateOf(editingBranch?.code.orEmpty()) }
    var name by remember(editingBranch) { mutableStateOf(editingBranch?.name.orEmpty()) }
    var locationType by remember(editingBranch) { mutableStateOf(editingBranch?.locationType ?: "Shop") }
    var address by remember(editingBranch) { mutableStateOf(editingBranch?.address.orEmpty()) }
    var phone by remember(editingBranch) { mutableStateOf(editingBranch?.phone.orEmpty()) }
    var email by remember(editingBranch) { mutableStateOf(editingBranch?.email.orEmpty()) }
    var gstin by remember(editingBranch) { mutableStateOf(editingBranch?.gstin.orEmpty()) }
    var isActive by remember(editingBranch) { mutableStateOf(editingBranch?.isActive ?: true) }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSaving)

    ModalBottomSheet(
        onDismissRequest = { if (!isSaving) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(
                    if (editingBranch == null) R.string.settings_add_branch else R.string.settings_edit_branch,
                ),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError)
                }
                if (editingBranch == null) {
                    OutlinedTextField(
                        value = code,
                        onValueChange = { code = it.uppercase(java.util.Locale.ROOT) },
                        label = { Text(stringResource(R.string.settings_field_branch_code)) },
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(stringResource(R.string.settings_field_branch_name)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                Text(
                    text = stringResource(R.string.settings_field_location_type),
                    style = MaterialTheme.typography.labelMedium,
                )
                LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    items(locationTypes) { lt ->
                        FilterChip(
                            selected = locationType == lt,
                            onClick = { locationType = lt },
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text(localizedLocationTypeLabel(lt)) },
                        )
                    }
                }
                OutlinedTextField(
                    value = phone,
                    onValueChange = { phone = it },
                    label = { Text(stringResource(R.string.settings_field_phone)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Phone),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = email,
                    onValueChange = { email = it },
                    label = { Text(stringResource(R.string.settings_field_email)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = gstin,
                    onValueChange = { gstin = it },
                    label = { Text(stringResource(R.string.settings_field_gstin)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = address,
                    onValueChange = { address = it },
                    label = { Text(stringResource(R.string.settings_field_address)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (editingBranch != null) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(stringResource(R.string.settings_field_branch_active))
                        Switch(checked = isActive, onCheckedChange = { isActive = it })
                    }
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss, enabled = !isSaving) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    onClick = {
                        val branchId = editingBranch?.id
                        if (branchId == null) {
                            onCreate(
                                code,
                                name,
                                address.ifBlank { null },
                                phone.ifBlank { null },
                                email.ifBlank { null },
                                gstin.ifBlank { null },
                                locationType,
                            )
                        } else {
                            onUpdate(
                                branchId,
                                name,
                                address.ifBlank { null },
                                phone.ifBlank { null },
                                email.ifBlank { null },
                                gstin.ifBlank { null },
                                isActive,
                                locationType,
                            )
                        }
                    },
                    enabled = !isSaving,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(if (isSaving) R.string.action_saving else R.string.action_save))
                }
            }
        }
    }
}
