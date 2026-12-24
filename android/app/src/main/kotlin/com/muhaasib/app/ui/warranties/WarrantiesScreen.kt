package com.muhaasib.app.ui.warranties

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.VerifiedUser
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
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
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.WarrantyRegistrationDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.SerialRegistrationStatuses
import com.muhaasib.app.data.repository.WarrantyStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.BarcodeScannerDialog
import com.muhaasib.app.ui.components.StatusChip
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter

private val warrantyTimestampFormatter: DateTimeFormatter = DateTimeFormatter.ofPattern("dd MMM yyyy, hh:mm a")

private fun formatWarrantyDateTime(value: OffsetDateTime?): String? =
    value?.let {
        runCatching {
            warrantyTimestampFormatter.format(it.atZoneSameInstant(ZoneId.systemDefault()))
        }.getOrElse { value.toString() }
    }

@Composable
private fun serialStatusLabel(status: String?): String = when (status) {
    SerialRegistrationStatuses.AWAITING_REGISTRATION -> stringResource(R.string.warranties_serial_awaiting)
    SerialRegistrationStatuses.REGISTERED -> stringResource(R.string.warranties_serial_registered)
    SerialRegistrationStatuses.NOT_REQUIRED -> stringResource(R.string.warranties_serial_not_required)
    SerialRegistrationStatuses.VOIDED -> stringResource(R.string.warranties_status_voided)
    else -> status.orEmpty()
}

@Composable
private fun warrantyStatusLabel(status: String?): String = when (status) {
    WarrantyStatuses.PENDING_SERIAL -> stringResource(R.string.warranties_status_pending_serial)
    WarrantyStatuses.PENDING_ACTIVATION -> stringResource(R.string.warranties_status_pending_activation)
    WarrantyStatuses.ACTIVE -> stringResource(R.string.warranties_status_active)
    WarrantyStatuses.NOT_APPLICABLE -> stringResource(R.string.warranties_status_not_applicable)
    WarrantyStatuses.VOIDED -> stringResource(R.string.warranties_status_voided)
    else -> status.orEmpty()
}

@Composable
fun WarrantiesScreen(
    state: WarrantiesUiState,
    onSelectTab: (WarrantiesTab) -> Unit,
    onSetBranchScoped: (Boolean) -> Unit,
    onSearchQueryChanged: (String) -> Unit,
    onApplySearch: () -> Unit,
    onSelectSerialStatus: (String?) -> Unit,
    onSelectWarrantyStatus: (String?) -> Unit,
    onRefresh: () -> Unit,
    onLoadMore: () -> Unit,
    onOpenDetail: (WarrantyRegistrationDto) -> Unit,
    onCloseDetail: () -> Unit,
    onOpenAttachSerial: (WarrantyRegistrationDto) -> Unit,
    onUpdateAttachSerial: (String?, Boolean?) -> Unit,
    onDismissAttachSerial: () -> Unit,
    onDiscardAttachRetry: () -> Unit,
    onSubmitAttachSerial: () -> Unit,
    onOpenActivateWarranty: (WarrantyRegistrationDto) -> Unit,
    onUpdateActivateWarranty: (String) -> Unit,
    onDismissActivateWarranty: () -> Unit,
    onDiscardActivateRetry: () -> Unit,
    onSubmitActivateWarranty: () -> Unit,
    onDismissListError: () -> Unit,
    onDismissDetailError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(
        modifier = modifier
            .fillMaxSize()
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        // Tabs
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            val missingLabel = if (state.missingSerialsTotalCount != null) {
                stringResource(R.string.warranties_tab_missing_count, state.missingSerialsTotalCount)
            } else {
                stringResource(R.string.warranties_tab_missing)
            }
            FilterChip(
                selected = state.activeTab == WarrantiesTab.MISSING_SERIALS,
                onClick = { onSelectTab(WarrantiesTab.MISSING_SERIALS) },
                label = { Text(missingLabel) },
            )
            FilterChip(
                selected = state.activeTab == WarrantiesTab.ALL,
                onClick = { onSelectTab(WarrantiesTab.ALL) },
                label = { Text(stringResource(R.string.warranties_tab_all)) },
            )
            Spacer(Modifier.weight(1f))
            IconButton(onClick = onRefresh, enabled = !state.isLoading) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_retry))
            }
        }

        // Branch scope toggle (only for multi-branch/owner users)
        if (state.canViewAllBranches) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(
                    selected = state.branchScoped,
                    onClick = { onSetBranchScoped(true) },
                    label = {
                        Text(
                            state.activeBranchName?.let {
                                stringResource(R.string.warranties_scope_branch, it)
                            } ?: stringResource(R.string.warranties_scope_all_branches),
                        )
                    },
                )
                FilterChip(
                    selected = !state.branchScoped,
                    onClick = { onSetBranchScoped(false) },
                    label = { Text(stringResource(R.string.warranties_scope_all_branches)) },
                )
            }
        }

        // Search input
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            OutlinedTextField(
                value = state.searchQuery,
                onValueChange = onSearchQueryChanged,
                placeholder = { Text(stringResource(R.string.warranties_search_hint)) },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                singleLine = true,
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                keyboardActions = KeyboardActions(onSearch = { onApplySearch() }),
                modifier = Modifier.weight(1f),
            )
            OutlinedButton(onClick = onApplySearch, enabled = !state.isLoading) {
                Text(stringResource(R.string.warranties_search_button))
            }
        }

        // Status filters on ALL tab
        if (state.activeTab == WarrantiesTab.ALL) {
            LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                item {
                    FilterChip(
                        selected = state.selectedWarrantyStatus == null,
                        onClick = { onSelectWarrantyStatus(null) },
                        label = { Text(stringResource(R.string.warranties_filter_all_warranty)) },
                    )
                }
                items(WarrantyStatuses.filterable) { status ->
                    FilterChip(
                        selected = state.selectedWarrantyStatus == status,
                        onClick = { onSelectWarrantyStatus(status) },
                        label = { Text(warrantyStatusLabel(status)) },
                    )
                }
            }
            LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                item {
                    FilterChip(
                        selected = state.selectedSerialStatus == null,
                        onClick = { onSelectSerialStatus(null) },
                        label = { Text(stringResource(R.string.warranties_filter_all_serial)) },
                    )
                }
                items(SerialRegistrationStatuses.filterable) { status ->
                    FilterChip(
                        selected = state.selectedSerialStatus == status,
                        onClick = { onSelectSerialStatus(status) },
                        label = { Text(serialStatusLabel(status)) },
                    )
                }
            }
        }

        if (state.listError != null) {
            ApiErrorBanner(
                error = state.listError,
                onDismiss = onDismissListError,
                actionLabel = stringResource(R.string.action_retry),
                onAction = onRefresh,
                screenContext = "Warranties & Serials",
            )
        }

        if (state.actionError != null && state.attachSerialDraft == null && state.activateWarrantyDraft == null) {
            ApiErrorBanner(
                error = state.actionError,
                onDismiss = onDismissActionError,
                screenContext = "Warranties & Serials",
            )
        }

        if (state.isLoading && state.items.isEmpty()) {
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f),
                contentAlignment = Alignment.Center,
            ) {
                CircularProgressIndicator()
            }
        } else {
            LazyColumn(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (state.items.isEmpty()) {
                    item {
                        Card(
                            modifier = Modifier.fillMaxWidth(),
                            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
                        ) {
                            Row(
                                modifier = Modifier.padding(16.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                            ) {
                                Icon(Icons.Default.VerifiedUser, contentDescription = null)
                                Text(
                                    text = stringResource(
                                        if (state.activeTab == WarrantiesTab.MISSING_SERIALS) {
                                            R.string.warranties_empty_missing
                                        } else {
                                            R.string.warranties_empty_all
                                        },
                                    ),
                                    style = MaterialTheme.typography.bodyMedium,
                                )
                            }
                        }
                    }
                } else {
                    items(state.items, key = { it.id ?: "${it.saleItemId}_${it.unitIndex}" }) { item ->
                        WarrantyCard(
                            item = item,
                            canManageInventory = state.canManageInventory,
                            onClick = { onOpenDetail(item) },
                            onAttachSerial = { onOpenAttachSerial(item) },
                        )
                    }
                    if (state.hasMore) {
                        item {
                            Box(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(vertical = 8.dp),
                                contentAlignment = Alignment.Center,
                            ) {
                                if (state.isLoadingMore) {
                                    CircularProgressIndicator(modifier = Modifier.size(24.dp))
                                } else {
                                    OutlinedButton(onClick = onLoadMore) {
                                        Text(stringResource(R.string.warranties_load_more))
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    val selected = state.selectedWarranty
    if (selected != null) {
        WarrantyDetailDialog(
            item = selected,
            isLoading = state.isDetailLoading,
            detailError = state.detailError,
            canManageInventory = state.canManageInventory,
            onDismissError = onDismissDetailError,
            onDismiss = onCloseDetail,
            onAttachSerial = { onOpenAttachSerial(selected) },
            onActivateWarranty = { onOpenActivateWarranty(selected) },
        )
    }

    val attachDraft = state.attachSerialDraft
    if (attachDraft != null) {
        AttachSerialDialog(
            draft = attachDraft,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onUpdateSerial = { onUpdateAttachSerial(it, null) },
            onUpdateActivate = { onUpdateAttachSerial(null, it) },
            onDismissError = onDismissActionError,
            onDiscardRetry = onDiscardAttachRetry,
            onSubmit = onSubmitAttachSerial,
            onDismiss = onDismissAttachSerial,
        )
    }

    val activateDraft = state.activateWarrantyDraft
    if (activateDraft != null) {
        ActivateWarrantyDialog(
            draft = activateDraft,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onUpdateMonths = onUpdateActivateWarranty,
            onDismissError = onDismissActionError,
            onDiscardRetry = onDiscardActivateRetry,
            onSubmit = onSubmitActivateWarranty,
            onDismiss = onDismissActivateWarranty,
        )
    }
}

@Composable
private fun WarrantyCard(
    item: WarrantyRegistrationDto,
    canManageInventory: Boolean,
    onClick: () -> Unit,
    onAttachSerial: () -> Unit,
) {
    val needsSerial = item.serialStatus == SerialRegistrationStatuses.AWAITING_REGISTRATION ||
        (item.serialStatus != SerialRegistrationStatuses.VOIDED &&
            item.warrantyStatus == WarrantyStatuses.PENDING_SERIAL &&
            item.serialNumber.isNullOrBlank())
    Card(
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = item.productName.orEmpty(),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.weight(1f),
                )
                StatusChip(text = warrantyStatusLabel(item.warrantyStatus))
            }
            Text(
                text = stringResource(
                    R.string.warranties_invoice_unit,
                    item.invoiceNumber.orEmpty(),
                    item.unitIndex ?: 1,
                    item.branchName.orEmpty(),
                ),
                style = MaterialTheme.typography.bodySmall,
            )
            if (!item.customerName.isNullOrBlank()) {
                Text(
                    text = stringResource(R.string.warranties_customer_label, item.customerName),
                    style = MaterialTheme.typography.bodySmall,
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = if (!item.serialNumber.isNullOrBlank()) {
                        stringResource(R.string.warranties_serial_value, item.serialNumber)
                    } else {
                        serialStatusLabel(item.serialStatus)
                    },
                    style = MaterialTheme.typography.bodySmall,
                    fontWeight = if (needsSerial) FontWeight.Medium else FontWeight.Normal,
                    color = if (needsSerial) {
                        MaterialTheme.colorScheme.error
                    } else {
                        MaterialTheme.colorScheme.onSurfaceVariant
                    },
                )
                if (canManageInventory && needsSerial) {
                    TextButton(onClick = onAttachSerial) {
                        Text(stringResource(R.string.warranties_action_attach_serial))
                    }
                }
            }
            if (!item.warrantyStartDate.isNullOrBlank() && !item.warrantyEndDate.isNullOrBlank()) {
                Text(
                    text = stringResource(
                        R.string.warranties_period_value,
                        item.warrantyStartDate,
                        item.warrantyEndDate,
                    ),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}

@Composable
private fun WarrantyDetailDialog(
    item: WarrantyRegistrationDto,
    isLoading: Boolean,
    detailError: ApiError?,
    canManageInventory: Boolean,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onAttachSerial: () -> Unit,
    onActivateWarranty: () -> Unit,
) {
    val isVoided = item.warrantyStatus == WarrantyStatuses.VOIDED || item.serialStatus == SerialRegistrationStatuses.VOIDED
    val isActive = item.warrantyStatus == WarrantyStatuses.ACTIVE
    val missingRequiredSerial = item.requiresSerialForWarranty == true && item.serialNumber.isNullOrBlank()
    val canAttach = canManageInventory && !isVoided &&
        item.serialStatus != SerialRegistrationStatuses.REGISTERED
    val canActivate = canManageInventory && !isVoided && !isActive &&
        item.warrantyStatus != WarrantyStatuses.NOT_APPLICABLE && !missingRequiredSerial

    AlertDialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp),
        title = { Text(stringResource(R.string.warranties_detail_title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                if (isLoading) {
                    CircularProgressIndicator(modifier = Modifier.size(20.dp))
                }
                if (detailError != null) {
                    ApiErrorBanner(
                        error = detailError,
                        onDismiss = onDismissError,
                        screenContext = "Warranty Detail",
                    )
                }
                Text(item.productName.orEmpty(), style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                DetailRow(stringResource(R.string.warranties_label_invoice), item.invoiceNumber.orEmpty())
                DetailRow(stringResource(R.string.warranties_label_branch), item.branchName.orEmpty())
                DetailRow(stringResource(R.string.warranties_label_customer), item.customerName ?: "—")
                formatWarrantyDateTime(item.saleDate)?.let {
                    DetailRow(stringResource(R.string.warranties_label_sale_date), it)
                }
                HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                DetailRow(stringResource(R.string.warranties_label_serial), item.serialNumber ?: "—")
                DetailRow(stringResource(R.string.warranties_label_serial_status), serialStatusLabel(item.serialStatus))
                DetailRow(stringResource(R.string.warranties_label_warranty_status), warrantyStatusLabel(item.warrantyStatus))
                DetailRow(
                    stringResource(R.string.warranties_label_warranty_months),
                    item.warrantyMonths?.toString() ?: "—",
                )
                if (!item.warrantyStartDate.isNullOrBlank() || !item.warrantyEndDate.isNullOrBlank()) {
                    DetailRow(
                        stringResource(R.string.warranties_label_period),
                        "${item.warrantyStartDate ?: "—"} → ${item.warrantyEndDate ?: "—"}",
                    )
                }
                formatWarrantyDateTime(item.serialRegisteredAt)?.let {
                    DetailRow(stringResource(R.string.warranties_label_serial_registered_at), it)
                }
                formatWarrantyDateTime(item.warrantyActivatedAt)?.let {
                    DetailRow(stringResource(R.string.warranties_label_activated_at), it)
                }
                if (missingRequiredSerial && !isVoided) {
                    Spacer(Modifier.height(4.dp))
                    Text(
                        text = stringResource(R.string.warranties_serial_required_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                if (canManageInventory && !isVoided) {
                    Spacer(Modifier.height(6.dp))
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        if (canAttach) {
                            Button(onClick = onAttachSerial, modifier = Modifier.weight(1f)) {
                                Text(stringResource(R.string.warranties_action_attach_serial))
                            }
                        }
                        if (!isActive && item.warrantyStatus != WarrantyStatuses.NOT_APPLICABLE) {
                            OutlinedButton(
                                onClick = onActivateWarranty,
                                enabled = canActivate,
                                modifier = Modifier.weight(1f),
                            ) {
                                Text(stringResource(R.string.warranties_action_activate))
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) {
                Text(stringResource(R.string.action_close))
            }
        },
    )
}

@Composable
private fun DetailRow(label: String, value: String) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Text(label, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Spacer(Modifier.width(12.dp))
        Text(value, style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.Medium)
    }
}

@Composable
private fun AttachSerialDialog(
    draft: AttachSerialDraft,
    isSubmitting: Boolean,
    error: ApiError?,
    onUpdateSerial: (String) -> Unit,
    onUpdateActivate: (Boolean) -> Unit,
    onDismissError: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
    onDismiss: () -> Unit,
) {
    var showScanner by remember { mutableStateOf(false) }

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 480.dp),
        title = { Text(stringResource(R.string.warranties_attach_dialog_title)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (error != null) {
                    ApiErrorBanner(
                        error = error,
                        onDismiss = onDismissError,
                        screenContext = "Attach Serial",
                    )
                }
                if (draft.isLockedForRetry) {
                    Text(
                        text = stringResource(R.string.warranties_retry_locked_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.tertiary,
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    OutlinedTextField(
                        value = draft.serialNumber,
                        onValueChange = onUpdateSerial,
                        label = { Text(stringResource(R.string.warranties_field_serial)) },
                        enabled = !isSubmitting && !draft.isLockedForRetry,
                        singleLine = true,
                        modifier = Modifier.weight(1f),
                    )
                    IconButton(
                        onClick = { showScanner = true },
                        enabled = !isSubmitting && !draft.isLockedForRetry,
                    ) {
                        Icon(
                            Icons.Default.QrCodeScanner,
                            contentDescription = stringResource(R.string.warranties_scan_serial),
                        )
                    }
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        stringResource(R.string.warranties_field_activate_immediately),
                        modifier = Modifier.weight(1f),
                    )
                    Switch(
                        checked = draft.activateWarranty,
                        onCheckedChange = onUpdateActivate,
                        enabled = !isSubmitting && !draft.isLockedForRetry,
                    )
                }
            }
        },
        dismissButton = {
            Row {
                if (draft.isLockedForRetry && !isSubmitting) {
                    TextButton(onClick = onDiscardRetry) {
                        Text(stringResource(R.string.warranties_discard_retry))
                    }
                }
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.common_cancel))
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(
                    stringResource(
                        if (draft.isLockedForRetry) R.string.action_retry else R.string.warranties_action_save_serial,
                    ),
                )
            }
        },
    )

    if (showScanner) {
        BarcodeScannerDialog(
            onBarcodeDetected = { code ->
                showScanner = false
                onUpdateSerial(code.trim())
            },
            onDismiss = { showScanner = false },
        )
    }
}

@Composable
private fun ActivateWarrantyDialog(
    draft: ActivateWarrantyDraft,
    isSubmitting: Boolean,
    error: ApiError?,
    onUpdateMonths: (String) -> Unit,
    onDismissError: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
    onDismiss: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 460.dp),
        title = { Text(stringResource(R.string.warranties_activate_dialog_title)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (error != null) {
                    ApiErrorBanner(
                        error = error,
                        onDismiss = onDismissError,
                        screenContext = "Activate Warranty",
                    )
                }
                if (draft.isLockedForRetry) {
                    Text(
                        text = stringResource(R.string.warranties_retry_locked_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.tertiary,
                    )
                }
                OutlinedTextField(
                    value = draft.warrantyMonthsOverrideText,
                    onValueChange = onUpdateMonths,
                    label = { Text(stringResource(R.string.warranties_field_months_override)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        dismissButton = {
            Row {
                if (draft.isLockedForRetry && !isSubmitting) {
                    TextButton(onClick = onDiscardRetry) {
                        Text(stringResource(R.string.warranties_discard_retry))
                    }
                }
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.common_cancel))
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(
                    stringResource(
                        if (draft.isLockedForRetry) R.string.action_retry else R.string.warranties_action_activate,
                    ),
                )
            }
        },
    )
}
