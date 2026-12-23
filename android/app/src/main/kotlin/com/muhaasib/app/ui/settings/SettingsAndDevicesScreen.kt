package com.muhaasib.app.ui.settings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.BranchDto
import com.muhaasib.app.api.generated.models.DeviceDto
import com.muhaasib.app.core.i18n.AppLocale
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ShopProfilePayload
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.StatusChip
import com.muhaasib.app.ui.components.localizedLocationTypeLabel

@OptIn(ExperimentalLayoutApi::class)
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
    onSignOut: () -> Unit,
    onDismissError: () -> Unit,
    activeLocale: AppLocale = AppLocale.ENGLISH,
    localeSaveError: AppLocale? = null,
    onSelectLocale: (AppLocale) -> Unit = {},
    onRetrySaveLocale: () -> Unit = {},
    modifier: Modifier = Modifier,
) {
    val session = state.session
    val isOwner = session?.isOwner == true

    var showProfileDialog by remember { mutableStateOf(false) }
    var showBranchDialog by remember { mutableStateOf(false) }
    var editingBranch by remember { mutableStateOf<BranchDto?>(null) }

    LaunchedEffect(state.settingsActionSuccessSeq) {
        if (state.settingsActionSuccessSeq > 0L) {
            showProfileDialog = false
            showBranchDialog = false
            editingBranch = null
        }
    }

    LazyColumn(
        modifier = modifier
            .fillMaxSize()
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.error != null) {
            item {
                ApiErrorBanner(error = state.error, onDismiss = onDismissError)
            }
        }

        item {
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text(stringResource(R.string.settings_account_section), fontWeight = FontWeight.Bold)
                    if (session != null) {
                        val roleLabel = if (isOwner) stringResource(R.string.role_owner) else stringResource(R.string.role_worker)
                        Text("${session.displayName} ($roleLabel)")
                        Text(stringResource(R.string.device_id_label, session.deviceId), style = MaterialTheme.typography.bodySmall)
                    }
                }
            }
        }

        item {
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(stringResource(R.string.settings_switch_location), fontWeight = FontWeight.Bold)
                    state.branches.forEach { branch ->
                        FilterChip(
                            selected = branch.id == session?.activeBranchId,
                            onClick = { onSwitchBranch(branch.id) },
                            label = {
                                Text("${branch.name} (${branch.code} • ${localizedLocationTypeLabel(branch.locationType)})")
                            },
                        )
                    }
                }
            }
        }

        if (isOwner) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(stringResource(R.string.settings_business_profile_section), fontWeight = FontWeight.Bold)
                            OutlinedButton(
                                onClick = {
                                    onDismissSettingsActionError()
                                    showProfileDialog = true
                                },
                                enabled = !state.isLoadingShopProfile,
                            ) {
                                Icon(Icons.Default.Edit, contentDescription = null)
                                Spacer(Modifier.width(4.dp))
                                Text(stringResource(R.string.settings_edit_profile))
                            }
                        }
                        val profile = state.shopProfile
                        if (profile == null || profile.shopName.isBlank()) {
                            Text(
                                text = stringResource(R.string.settings_business_profile_empty),
                                style = MaterialTheme.typography.bodySmall,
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
                                Text(it, style = MaterialTheme.typography.bodySmall)
                            }
                        }
                    }
                }
            }

            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(stringResource(R.string.settings_branches_manage_section), fontWeight = FontWeight.Bold)
                            Button(
                                onClick = {
                                    editingBranch = null
                                    onDismissSettingsActionError()
                                    showBranchDialog = true
                                },
                            ) {
                                Icon(Icons.Default.Add, contentDescription = null)
                                Spacer(Modifier.width(4.dp))
                                Text(stringResource(R.string.settings_add_branch))
                            }
                        }

                        if (state.managedBranches.isEmpty()) {
                            Text(
                                text = stringResource(R.string.settings_branches_empty),
                                style = MaterialTheme.typography.bodySmall,
                            )
                        } else {
                            state.managedBranches.forEachIndexed { idx, branch ->
                                if (idx > 0) HorizontalDivider()
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(modifier = Modifier.weight(1f)) {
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
                                        )
                                        branch.address?.takeIf { it.isNotBlank() }?.let {
                                            Text(it, style = MaterialTheme.typography.bodySmall)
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
                                                showBranchDialog = true
                                            },
                                        ) {
                                            Icon(Icons.Default.Edit, contentDescription = stringResource(R.string.settings_edit_branch))
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        val enc = state.encryptionStatus
        if (enc != null) {
            item {
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
                ) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(stringResource(R.string.settings_security_section), fontWeight = FontWeight.Bold)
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
                        )
                    }
                }
            }
        }

        item {
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(stringResource(R.string.settings_devices_section), fontWeight = FontWeight.Bold)
                        OutlinedButton(onClick = onLoadDevices, enabled = !state.isLoadingDevices) {
                            Text(stringResource(R.string.settings_devices_load))
                        }
                    }
                    Text(
                        text = stringResource(R.string.settings_devices_retention_caveat),
                        style = MaterialTheme.typography.bodySmall,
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
        }

        if (state.devices.isEmpty() && isOwner) {
            item {
                Text(stringResource(R.string.devices_none_found), style = MaterialTheme.typography.bodySmall)
            }
        } else {
            items(state.devices, key = { it.id ?: it.deviceId.orEmpty() }) { device ->
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(device.friendlyName ?: device.deviceId.orEmpty(), fontWeight = FontWeight.SemiBold)
                                Text("${device.platform.orEmpty()} • ${device.deviceId.orEmpty()}", style = MaterialTheme.typography.bodySmall)
                            }
                            StatusChip(text = device.status.orEmpty())
                        }
                        if (isOwner) {
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                if (device.status == "Pending") {
                                    Button(
                                        onClick = { onApproveDevice(device) },
                                        enabled = !state.isLoadingDevices,
                                    ) {
                                        Text(stringResource(R.string.device_approve))
                                    }
                                    OutlinedButton(
                                        onClick = { onRejectDevice(device) },
                                        enabled = !state.isLoadingDevices,
                                    ) {
                                        Text(stringResource(R.string.device_reject))
                                    }
                                }
                                if (device.status == "Approved" && device.deviceId != session?.deviceId) {
                                    OutlinedButton(
                                        onClick = { onRevokeDevice(device) },
                                        enabled = !state.isLoadingDevices,
                                        colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
                                    ) {
                                        Text(stringResource(R.string.device_revoke))
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        item {
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(stringResource(R.string.language_section_title), fontWeight = FontWeight.Bold)
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        AppLocale.entries.forEach { locale ->
                            FilterChip(
                                selected = activeLocale == locale,
                                onClick = { onSelectLocale(locale) },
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
        }

        item {
            Button(
                onClick = onSignOut,
                colors = ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.error),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text(stringResource(R.string.sign_out_button))
            }
        }
    }

    if (showProfileDialog && isOwner) {
        ShopProfileEditorDialog(
            initial = state.shopProfile ?: ShopProfilePayload(),
            isSaving = state.isSavingSettings,
            error = state.settingsActionError,
            onDismissError = onDismissSettingsActionError,
            onDismiss = { showProfileDialog = false },
            onSave = onSaveShopProfile,
        )
    }

    if (showBranchDialog && isOwner) {
        BranchEditorDialog(
            editingBranch = editingBranch,
            isSaving = state.isSavingSettings,
            error = state.settingsActionError,
            onDismissError = onDismissSettingsActionError,
            onDismiss = {
                showBranchDialog = false
                editingBranch = null
            },
            onCreate = onCreateBranch,
            onUpdate = onUpdateBranch,
        )
    }
}

@Composable
private fun ShopProfileEditorDialog(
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

    AlertDialog(
        onDismissRequest = { if (!isSaving) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp),
        title = { Text(stringResource(R.string.settings_edit_profile)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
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
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = gstin,
                    onValueChange = { gstin = it },
                    label = { Text(stringResource(R.string.settings_field_gstin)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = phone,
                    onValueChange = { phone = it },
                    label = { Text(stringResource(R.string.settings_field_phone)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Phone),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = email,
                    onValueChange = { email = it },
                    label = { Text(stringResource(R.string.settings_field_email)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = address,
                    onValueChange = { address = it },
                    label = { Text(stringResource(R.string.settings_field_address)) },
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = invoiceHeader,
                    onValueChange = { invoiceHeader = it },
                    label = { Text(stringResource(R.string.settings_field_invoice_header)) },
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = invoiceFooter,
                    onValueChange = { invoiceFooter = it },
                    label = { Text(stringResource(R.string.settings_field_invoice_footer)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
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
            ) {
                Text(stringResource(if (isSaving) R.string.action_saving else R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSaving) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@Composable
private fun BranchEditorDialog(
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

    AlertDialog(
        onDismissRequest = { if (!isSaving) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp),
        title = {
            Text(
                stringResource(
                    if (editingBranch == null) R.string.settings_add_branch else R.string.settings_edit_branch,
                ),
            )
        },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError)
                }
                if (editingBranch == null) {
                    OutlinedTextField(
                        value = code,
                        onValueChange = { code = it.uppercase() },
                        label = { Text(stringResource(R.string.settings_field_branch_code)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(stringResource(R.string.settings_field_branch_name)) },
                    singleLine = true,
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
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = email,
                    onValueChange = { email = it },
                    label = { Text(stringResource(R.string.settings_field_email)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = gstin,
                    onValueChange = { gstin = it },
                    label = { Text(stringResource(R.string.settings_field_gstin)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = address,
                    onValueChange = { address = it },
                    label = { Text(stringResource(R.string.settings_field_address)) },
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
        },
        confirmButton = {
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
            ) {
                Text(stringResource(if (isSaving) R.string.action_saving else R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSaving) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}
