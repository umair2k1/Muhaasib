package com.muhaasib.app.ui.warranties

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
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
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.WarrantyRegistrationDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.SerialRegistrationStatuses
import com.muhaasib.app.data.repository.WarrantyStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.BarcodeScannerDialog
import com.muhaasib.app.ui.components.FilterSheet
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.util.Locale

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun WarrantiesFilterSheet(
    activeTab: WarrantiesTab,
    canViewAllBranches: Boolean,
    activeBranchName: String?,
    branchScoped: Boolean,
    selectedWarrantyStatus: String?,
    selectedSerialStatus: String?,
    onSetBranchScoped: (Boolean) -> Unit,
    onSelectWarrantyStatus: (String?) -> Unit,
    onSelectSerialStatus: (String?) -> Unit,
    onDismiss: () -> Unit,
) {
    FilterSheet(
        title = stringResource(R.string.action_filter),
        onDismiss = onDismiss,
        resetLabel = stringResource(R.string.action_clear),
        onReset = {
            if (canViewAllBranches) onSetBranchScoped(true)
            onSelectWarrantyStatus(null)
            onSelectSerialStatus(null)
        },
        applyLabel = stringResource(R.string.action_close),
        onApply = onDismiss,
        scrollable = true,
    ) {
        if (canViewAllBranches) {
            Text(
                text = stringResource(R.string.warranties_label_branch),
                style = MaterialTheme.typography.labelLarge,
                color = MaterialTheme.colorScheme.primary,
            )
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(
                    selected = branchScoped,
                    onClick = { onSetBranchScoped(true) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = {
                        Text(
                            activeBranchName?.let {
                                stringResource(R.string.warranties_scope_branch, it)
                            } ?: stringResource(R.string.warranties_scope_all_branches),
                        )
                    },
                )
                FilterChip(
                    selected = !branchScoped,
                    onClick = { onSetBranchScoped(false) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.warranties_scope_all_branches)) },
                )
            }
        }
        if (activeTab == WarrantiesTab.ALL) {
            Text(
                text = stringResource(R.string.warranties_label_warranty_status),
                style = MaterialTheme.typography.labelLarge,
                color = MaterialTheme.colorScheme.primary,
            )
            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                FilterChip(
                    selected = selectedWarrantyStatus == null,
                    onClick = { onSelectWarrantyStatus(null) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.warranties_filter_all_warranty)) },
                )
                WarrantyStatuses.filterable.forEach { status ->
                    FilterChip(
                        selected = selectedWarrantyStatus == status,
                        onClick = { onSelectWarrantyStatus(status) },
                        shape = MuhaasibShapeTokens.Pill,
                        label = { Text(warrantyStatusLabel(status)) },
                    )
                }
            }

            Text(
                text = stringResource(R.string.warranties_label_serial_status),
                style = MaterialTheme.typography.labelLarge,
                color = MaterialTheme.colorScheme.primary,
            )
            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                FilterChip(
                    selected = selectedSerialStatus == null,
                    onClick = { onSelectSerialStatus(null) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.warranties_filter_all_serial)) },
                )
                SerialRegistrationStatuses.filterable.forEach { status ->
                    FilterChip(
                        selected = selectedSerialStatus == status,
                        onClick = { onSelectSerialStatus(status) },
                        shape = MuhaasibShapeTokens.Pill,
                        label = { Text(serialStatusLabel(status)) },
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun WarrantyDetailSheet(
    item: WarrantyRegistrationDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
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
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)

    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = stringResource(R.string.warranties_detail_title),
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.Bold,
                )
                StatusPill(
                    text = warrantyStatusLabel(item.warrantyStatus),
                    tone = warrantyStatusTone(item.warrantyStatus),
                )
            }
            if (isLoading) {
                MuhaasibLoadingIndicator(size = 20.dp)
            }
            if (detailError != null) {
                ApiErrorBanner(
                    error = detailError,
                    onDismiss = onDismissError,
                    screenContext = "Warranty Detail",
                )
            }
            Text(
                item.productName.orEmpty(),
                style = MaterialTheme.typography.titleMedium,
                fontWeight = FontWeight.SemiBold,
            )
            Surface(
                shape = MaterialTheme.shapes.large,
                color = MaterialTheme.colorScheme.surfaceContainer,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    WarrantyDetailRow(stringResource(R.string.warranties_label_invoice), item.invoiceNumber.orEmpty(), tabular = true)
                    WarrantyDetailRow(stringResource(R.string.warranties_label_branch), item.branchName.orEmpty())
                    WarrantyDetailRow(stringResource(R.string.warranties_label_customer), item.customerName ?: "—")
                    item.saleDate?.let {
                        WarrantyDetailRow(
                            stringResource(R.string.warranties_label_sale_date),
                            MuhaasibDateFormatters.friendlyDateTime(
                                isoTimestamp = it.toString(),
                                locale = locale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                            ),
                        )
                    }
                    HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f))
                    WarrantyDetailRow(stringResource(R.string.warranties_label_serial), item.serialNumber ?: "—", tabular = true)
                    WarrantyDetailRow(stringResource(R.string.warranties_label_serial_status), serialStatusLabel(item.serialStatus))
                    WarrantyDetailRow(stringResource(R.string.warranties_label_warranty_status), warrantyStatusLabel(item.warrantyStatus))
                    WarrantyDetailRow(
                        stringResource(R.string.warranties_label_warranty_months),
                        item.warrantyMonths?.toString() ?: "—",
                        tabular = true,
                    )
                    if (!item.warrantyStartDate.isNullOrBlank() || !item.warrantyEndDate.isNullOrBlank()) {
                        val s = item.warrantyStartDate?.let {
                            MuhaasibDateFormatters.friendlyDate(it, locale = locale, todayLabel = todayLabel, yesterdayLabel = yesterdayLabel)
                        } ?: "—"
                        val e = item.warrantyEndDate?.let {
                            MuhaasibDateFormatters.friendlyDate(it, locale = locale, todayLabel = todayLabel, yesterdayLabel = yesterdayLabel)
                        } ?: "—"
                        WarrantyDetailRow(stringResource(R.string.warranties_label_period), "$s → $e")
                    }
                    item.serialRegisteredAt?.let {
                        WarrantyDetailRow(
                            stringResource(R.string.warranties_label_serial_registered_at),
                            MuhaasibDateFormatters.friendlyDateTime(
                                isoTimestamp = it.toString(),
                                locale = locale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                            ),
                        )
                    }
                    item.warrantyActivatedAt?.let {
                        WarrantyDetailRow(
                            stringResource(R.string.warranties_label_activated_at),
                            MuhaasibDateFormatters.friendlyDateTime(
                                isoTimestamp = it.toString(),
                                locale = locale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                            ),
                        )
                    }
                }
            }
            if (missingRequiredSerial && !isVoided) {
                Text(
                    text = stringResource(R.string.warranties_serial_required_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }
            if (canManageInventory && !isVoided) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    if (canAttach) {
                        Button(
                            onClick = onAttachSerial,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .weight(1f)
                                .heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.warranties_action_attach_serial), maxLines = 1, softWrap = false)
                        }
                    }
                    if (!isActive && item.warrantyStatus != WarrantyStatuses.NOT_APPLICABLE) {
                        OutlinedButton(
                            onClick = onActivateWarranty,
                            enabled = canActivate,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .weight(1f)
                                .heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.warranties_action_activate), maxLines = 1, softWrap = false)
                        }
                    }
                }
            }
            TextButton(
                onClick = onDismiss,
                modifier = Modifier.align(Alignment.End),
            ) {
                Text(stringResource(R.string.action_close))
            }
        }
    }
}

@Composable
private fun WarrantyDetailRow(label: String, value: String, tabular: Boolean = false) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Text(
            label,
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Spacer(Modifier.width(12.dp))
        Text(
            value,
            style = if (tabular) MaterialTheme.typography.bodySmall.withTabularNumerals() else MaterialTheme.typography.bodySmall,
            fontWeight = FontWeight.Medium,
        )
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun AttachSerialSheet(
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
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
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
                text = stringResource(R.string.warranties_attach_dialog_title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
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
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                OutlinedTextField(
                    value = draft.serialNumber,
                    onValueChange = onUpdateSerial,
                    label = { Text(stringResource(R.string.warranties_field_serial)) },
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
                IconButton(
                    onClick = { showScanner = true },
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    modifier = Modifier.size(48.dp),
                ) {
                    Icon(
                        Icons.Default.QrCodeScanner,
                        contentDescription = stringResource(R.string.warranties_scan_serial),
                    )
                }
            }
            Surface(
                shape = MaterialTheme.shapes.medium,
                color = MaterialTheme.colorScheme.surfaceContainer,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 10.dp),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        stringResource(R.string.warranties_field_activate_immediately),
                        style = MaterialTheme.typography.bodyMedium,
                        modifier = Modifier.weight(1f),
                    )
                    Switch(
                        checked = draft.activateWarranty,
                        onCheckedChange = onUpdateActivate,
                        enabled = !isSubmitting && !draft.isLockedForRetry,
                    )
                }
            }
            Spacer(Modifier.height(4.dp))
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (draft.isLockedForRetry && !isSubmitting) {
                    TextButton(onClick = onDiscardRetry) {
                        Text(stringResource(R.string.warranties_discard_retry))
                    }
                }
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.common_cancel))
                }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    if (isSubmitting) {
                        MuhaasibLoadingIndicator(size = 16.dp)
                        Spacer(Modifier.width(8.dp))
                    }
                    Text(
                        stringResource(
                            if (draft.isLockedForRetry) R.string.action_retry else R.string.warranties_action_save_serial,
                        ),
                        maxLines = 1,
                        softWrap = false,
                    )
                }
            }
        }
    }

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

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun ActivateWarrantySheet(
    draft: ActivateWarrantyDraft,
    isSubmitting: Boolean,
    error: ApiError?,
    onUpdateMonths: (String) -> Unit,
    onDismissError: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
    onDismiss: () -> Unit,
) {
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.warranties_activate_dialog_title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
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
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (draft.isLockedForRetry && !isSubmitting) {
                    TextButton(onClick = onDiscardRetry) {
                        Text(stringResource(R.string.warranties_discard_retry))
                    }
                }
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.common_cancel))
                }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(
                        stringResource(
                            if (draft.isLockedForRetry) R.string.action_retry else R.string.warranties_action_activate,
                        ),
                        maxLines = 1,
                        softWrap = false,
                    )
                }
            }
        }
    }
}
