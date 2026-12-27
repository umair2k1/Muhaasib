package com.muhaasib.app.ui.transfers

import androidx.compose.foundation.horizontalScroll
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
import androidx.compose.material.icons.automirrored.filled.ArrowForward
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenu
import androidx.compose.material3.ExposedDropdownMenuAnchorType
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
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
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.InventoryTransferDetailDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.uom.QuantityUtils
import com.muhaasib.app.data.repository.TransferStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.FilterSheet
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.util.Locale

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun TransfersFilterSheet(
    allBranchesAccess: Boolean,
    branchScoped: Boolean,
    statusFilter: String?,
    onSetBranchScoped: (Boolean) -> Unit,
    onSelectStatusFilter: (String?) -> Unit,
    onDismiss: () -> Unit,
) {
    FilterSheet(
        title = stringResource(R.string.action_filter),
        onDismiss = onDismiss,
        resetLabel = stringResource(R.string.action_clear),
        onReset = {
            onSetBranchScoped(true)
            onSelectStatusFilter(null)
        },
        applyLabel = stringResource(R.string.action_close),
        onApply = onDismiss,
        scrollable = true,
    ) {
        if (allBranchesAccess) {
            Text(
                text = stringResource(R.string.transfers_scope_active_shop),
                style = MaterialTheme.typography.labelLarge,
                color = MaterialTheme.colorScheme.primary,
            )
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(
                    selected = branchScoped,
                    onClick = { onSetBranchScoped(true) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.transfers_scope_active_shop)) },
                )
                FilterChip(
                    selected = !branchScoped,
                    onClick = { onSetBranchScoped(false) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.transfers_scope_all_shops)) },
                )
            }
        }
        Text(
            text = stringResource(R.string.transfers_status_all),
            style = MaterialTheme.typography.labelLarge,
            color = MaterialTheme.colorScheme.primary,
        )
        FlowRow(
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            (listOf(null) + TransferStatuses.all).forEach { status ->
                FilterChip(
                    selected = statusFilter == status,
                    onClick = { onSelectStatusFilter(status) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = {
                        Text(
                            if (status == null) stringResource(R.string.transfers_status_all)
                            else localizedTransferStatus(status),
                        )
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun TransferDetailSheet(
    detail: InventoryTransferDetailDto?,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    isLoading: Boolean,
    isSubmitting: Boolean,
    detailError: ApiError?,
    actionError: ApiError?,
    activeBranchId: String?,
    hasPendingReceiveRetry: Boolean = false,
    hasPendingCloseRetry: Boolean = false,
    branchName: (String?) -> String,
    onDismiss: () -> Unit,
    onDismissDetailError: () -> Unit,
    onDismissActionError: () -> Unit,
    onDispatch: () -> Unit,
    onReceiveFull: () -> Unit,
    onReceivePartial: () -> Unit,
    onCloseDiscrepancy: () -> Unit,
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
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = detail?.productName ?: stringResource(R.string.transfers_screen_title),
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.weight(1f),
                )
                if (detail != null) {
                    StatusPill(
                        text = localizedTransferStatus(detail.status),
                        tone = transferStatusTone(detail.status),
                    )
                }
            }
            if (detailError != null) {
                ApiErrorBanner(
                    error = detailError,
                    onDismiss = onDismissDetailError,
                    screenContext = "Transfer Detail",
                )
            }
            if (actionError != null) {
                ApiErrorBanner(
                    error = actionError,
                    onDismiss = onDismissActionError,
                    screenContext = "Transfer Detail",
                )
            }
            if (isLoading && detail == null) {
                MuhaasibLoadingIndicator(size = 24.dp)
            }
            if (detail != null) {
                val fromName = branchName(detail.fromBranchId)
                val toName = branchName(detail.toBranchId)
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(14.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Text(fromName, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                            Icon(
                                imageVector = Icons.AutoMirrored.Filled.ArrowForward,
                                contentDescription = null,
                                tint = MaterialTheme.colorScheme.primary,
                                modifier = Modifier.size(16.dp),
                            )
                            Text(toName, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                        }
                        Text(
                            text = stringResource(
                                R.string.transfers_qty_breakdown,
                                detail.qty ?: 0,
                                detail.receivedQty ?: 0,
                                detail.damagedQty ?: 0,
                                detail.shortQty ?: 0,
                                detail.remainingInTransitQty ?: 0,
                            ),
                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        )
                        Text(
                            text = stringResource(R.string.transfers_unit_cost_label, Formatters.currency(detail.unitCost)),
                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        )
                        if (!detail.closeReason.isNullOrBlank()) {
                            Text(
                                text = "${stringResource(R.string.transfers_discrepancy_reason_label)}: ${detail.closeReason}",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.error,
                            )
                        }
                    }
                }

                val isDraft = detail.status == TransferStatuses.DRAFT
                val isInTransit = TransferStatuses.isInTransit(detail.status)
                val remaining = detail.remainingInTransitQty ?: BigDecimal.ZERO
                if (isDraft && activeBranchId != detail.fromBranchId) {
                    Text(
                        text = stringResource(R.string.transfers_switch_to_dispatch, fromName),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                } else if (isInTransit && activeBranchId != detail.toBranchId) {
                    Text(
                        text = stringResource(R.string.transfers_switch_to_receive, toName),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }

                val imeis = detail.imeis.orEmpty()
                if (imeis.isNotEmpty()) {
                    HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f))
                    Text(
                        text = stringResource(R.string.transfers_imeis_heading),
                        style = MaterialTheme.typography.labelLarge,
                        fontWeight = FontWeight.SemiBold,
                        color = MaterialTheme.colorScheme.primary,
                    )
                    imeis.forEach { imei ->
                        Text(
                            text = "${imei.imei.orEmpty()} (${imei.status.orEmpty()})",
                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        )
                    }
                }

                HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f))
                Text(
                    text = stringResource(R.string.transfers_receipts_heading),
                    style = MaterialTheme.typography.labelLarge,
                    fontWeight = FontWeight.SemiBold,
                    color = MaterialTheme.colorScheme.primary,
                )
                val receipts = detail.receipts.orEmpty()
                if (receipts.isEmpty()) {
                    Text(
                        text = stringResource(R.string.transfers_no_receipts),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                } else {
                    receipts.forEach { r ->
                        Surface(
                            color = MaterialTheme.colorScheme.surfaceContainerHigh,
                            shape = MaterialTheme.shapes.medium,
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Column(
                                modifier = Modifier.padding(12.dp),
                                verticalArrangement = Arrangement.spacedBy(2.dp),
                            ) {
                                Text(
                                    text = stringResource(
                                        R.string.transfers_receipt_line,
                                        r.receivedQty ?: 0,
                                        r.damagedQty ?: 0,
                                        r.shortQty ?: 0,
                                    ),
                                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                    fontWeight = FontWeight.Medium,
                                )
                                if (!r.notes.isNullOrBlank()) {
                                    Text(r.notes, style = MaterialTheme.typography.labelSmall)
                                }
                                r.receivedAt?.let {
                                    Text(
                                        text = MuhaasibDateFormatters.friendlyDateTime(
                                            isoTimestamp = it.toString(),
                                            locale = locale,
                                            todayLabel = todayLabel,
                                            yesterdayLabel = yesterdayLabel,
                                        ),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                            }
                        }
                    }
                }

                val discrepancies = detail.discrepancies.orEmpty()
                if (discrepancies.isNotEmpty()) {
                    HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f))
                    Text(
                        text = stringResource(R.string.transfers_discrepancies_heading),
                        style = MaterialTheme.typography.labelLarge,
                        fontWeight = FontWeight.SemiBold,
                        color = MaterialTheme.colorScheme.error,
                    )
                    discrepancies.forEach { d ->
                        Text(
                            text = "${d.discrepancyType.orEmpty()} (${d.qty ?: 0}): ${d.reason.orEmpty()}",
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.error,
                        )
                    }
                }

                if (hasPendingReceiveRetry || hasPendingCloseRetry) {
                    Text(
                        text = stringResource(R.string.transfers_pending_retry_hint),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }

                if (isDraft && activeBranchId == detail.fromBranchId) {
                    Spacer(Modifier.height(4.dp))
                    Button(
                        onClick = onDispatch,
                        enabled = !isSubmitting,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.transfers_dispatch))
                    }
                } else if (isInTransit && remaining > BigDecimal.ZERO) {
                    Spacer(Modifier.height(4.dp))
                    if (activeBranchId == detail.toBranchId) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Button(
                                onClick = onReceiveFull,
                                enabled = !isSubmitting,
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier
                                    .weight(1f)
                                    .heightIn(min = 48.dp),
                            ) {
                                Text(stringResource(R.string.transfers_receive_full), maxLines = 1, softWrap = false)
                            }
                            OutlinedButton(
                                onClick = onReceivePartial,
                                enabled = !isSubmitting,
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier
                                    .weight(1f)
                                    .heightIn(min = 48.dp),
                            ) {
                                Text(stringResource(R.string.transfers_receive), maxLines = 1, softWrap = false)
                            }
                        }
                    }
                    if (activeBranchId == detail.toBranchId || activeBranchId == detail.fromBranchId) {
                        OutlinedButton(
                            onClick = onCloseDiscrepancy,
                            enabled = !isSubmitting,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.transfers_close_discrepancy))
                        }
                    } else {
                        Text(
                            text = stringResource(R.string.transfers_switch_to_close, fromName, toName),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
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

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun CreateTransferSheet(
    state: TransfersUiState,
    draft: CreateTransferDraft,
    onUpdateDraft: ((CreateTransferDraft) -> CreateTransferDraft) -> Unit,
    onScanProduct: () -> Unit,
    onScanImei: () -> Unit,
    onSubmit: () -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onDismissActionError: () -> Unit,
) {
    val destinations = state.availableDestinations
    var destExpanded by remember { mutableStateOf(false) }
    val filteredProducts = remember(state.products, draft.productSearch) {
        val q = draft.productSearch.trim()
        if (q.isEmpty()) {
            state.products.take(8)
        } else {
            state.products.filter {
                it.name.contains(q, ignoreCase = true) ||
                    it.category.contains(q, ignoreCase = true) ||
                    (it.hsnCode?.contains(q, ignoreCase = true) == true)
            }.take(8)
        }
    }
    val barcodeHint = localizedBarcodeHint(state.barcodeMessage)
    val imeisCount = draft.parsedImeis.size
    val parsedQty = draft.parsedQty ?: BigDecimal.ZERO
    val hasImeiMismatch = imeisCount > 0 && BigDecimal.valueOf(imeisCount.toLong()).compareTo(parsedQty) != 0
    val sheetState = rememberGuardedModalSheetState(isBusy = state.isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!state.isSubmitting) onDismiss() },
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
            Text(
                text = stringResource(R.string.transfers_new),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (state.actionError != null) {
                ApiErrorBanner(
                    error = state.actionError,
                    onDismiss = onDismissActionError,
                    screenContext = "Create Stock Transfer",
                )
            }
            if (barcodeHint != null) {
                Text(
                    text = barcodeHint,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.primary,
                )
            }
            if (destinations.isEmpty()) {
                Text(
                    text = stringResource(R.string.transfers_no_dest_branches),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
            } else {
                ExposedDropdownMenuBox(
                    expanded = destExpanded,
                    onExpandedChange = { if (!draft.isLockedForRetry) destExpanded = !destExpanded },
                ) {
                    OutlinedTextField(
                        value = state.branchName(draft.toBranchId),
                        onValueChange = {},
                        readOnly = true,
                        enabled = !draft.isLockedForRetry,
                        label = { Text(stringResource(R.string.transfers_dest_branch_label)) },
                        trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = destExpanded) },
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier
                            .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable)
                            .fillMaxWidth(),
                    )
                    ExposedDropdownMenu(
                        expanded = destExpanded,
                        onDismissRequest = { destExpanded = false },
                    ) {
                        destinations.forEach { branch ->
                            DropdownMenuItem(
                                text = { Text("${branch.name} (${branch.code})") },
                                onClick = {
                                    onUpdateDraft { it.copy(toBranchId = branch.id) }
                                    destExpanded = false
                                },
                            )
                        }
                    }
                }
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                OutlinedTextField(
                    value = draft.productSearch,
                    onValueChange = { q ->
                        onUpdateDraft {
                            if (it.productName != null && q != it.productName) {
                                it.copy(
                                    productSearch = q,
                                    productId = null,
                                    productVariantId = null,
                                    productName = null,
                                )
                            } else {
                                it.copy(productSearch = q)
                            }
                        }
                    },
                    label = { Text(stringResource(R.string.transfers_product_search_label)) },
                    singleLine = true,
                    enabled = !draft.isLockedForRetry,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
                IconButton(
                    onClick = onScanProduct,
                    enabled = !draft.isLockedForRetry,
                    modifier = Modifier.size(48.dp),
                ) {
                    Icon(
                        Icons.Default.QrCodeScanner,
                        contentDescription = stringResource(R.string.transfers_scan_barcode),
                    )
                }
            }

            if (draft.productId != null && !draft.productName.isNullOrBlank()) {
                val available = state.stockQtyForProduct(draft.productId)
                val selectedLabel = stringResource(R.string.transfers_product_selected, draft.productName)
                Text(
                    text = if (available != null) {
                        stringResource(R.string.transfers_product_stock_suffix, selectedLabel, available)
                    } else {
                        selectedLabel
                    },
                    style = MaterialTheme.typography.labelMedium,
                    color = MaterialTheme.colorScheme.primary,
                )
            }

            if (!draft.isLockedForRetry && filteredProducts.isNotEmpty() && draft.productName != draft.productSearch) {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    filteredProducts.forEach { product ->
                        val avail = state.stockQtyForProduct(product.id)
                        OutlinedButton(
                            onClick = {
                                onUpdateDraft {
                                    it.copy(
                                        productId = product.id,
                                        productVariantId = null,
                                        productName = product.name,
                                        productSearch = product.name,
                                    )
                                }
                            },
                            shape = MaterialTheme.shapes.medium,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp),
                        ) {
                            Text(
                                text = if (avail != null) {
                                    stringResource(R.string.transfers_product_stock_suffix, product.name, avail)
                                } else {
                                    product.name
                                },
                                modifier = Modifier.weight(1f),
                            )
                        }
                    }
                }
            }

            OutlinedTextField(
                value = draft.qtyText,
                onValueChange = { txt -> onUpdateDraft { it.copy(qtyText = txt.filter(Char::isDigit)) } },
                label = { Text(stringResource(R.string.transfers_qty_label)) },
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                singleLine = true,
                enabled = !draft.isLockedForRetry,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                OutlinedTextField(
                    value = draft.imeiText,
                    onValueChange = { txt -> onUpdateDraft { it.copy(imeiText = txt) } },
                    label = { Text(stringResource(R.string.transfers_imeis_label)) },
                    enabled = !draft.isLockedForRetry,
                    minLines = 2,
                    maxLines = 4,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
                IconButton(
                    onClick = onScanImei,
                    enabled = !draft.isLockedForRetry,
                    modifier = Modifier.size(48.dp),
                ) {
                    Icon(
                        imageVector = Icons.Default.QrCodeScanner,
                        contentDescription = stringResource(R.string.transfers_scan_imei),
                    )
                }
            }
            if (hasImeiMismatch) {
                Text(
                    text = stringResource(R.string.transfers_imeis_count_mismatch, QuantityUtils.format(parsedQty)),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }

            Row(verticalAlignment = Alignment.CenterVertically) {
                Checkbox(
                    checked = draft.dispatchImmediately,
                    enabled = !draft.isLockedForRetry,
                    onCheckedChange = { checked ->
                        onUpdateDraft { it.copy(dispatchImmediately = checked) }
                    },
                )
                Text(
                    text = stringResource(R.string.transfers_dispatch_immediately),
                    style = MaterialTheme.typography.bodySmall,
                )
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !state.isSubmitting) {
                        Text(stringResource(R.string.transfers_discard_retry))
                    }
                }
                TextButton(onClick = onDismiss, enabled = !state.isSubmitting) {
                    Text(stringResource(R.string.common_cancel))
                }
                Button(
                    onClick = onSubmit,
                    enabled = !state.isSubmitting && destinations.isNotEmpty(),
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(
                        when {
                            draft.isLockedForRetry -> stringResource(R.string.transfers_retry_submit)
                            draft.dispatchImmediately -> stringResource(R.string.transfers_create_and_dispatch)
                            else -> stringResource(R.string.transfers_create_submit)
                        },
                        maxLines = 1,
                        softWrap = false,
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun ReceiveTransferSheet(
    draft: ReceiveTransferDraft,
    isSubmitting: Boolean,
    actionError: ApiError?,
    barcodeMessage: String?,
    onUpdateDraft: ((ReceiveTransferDraft) -> ReceiveTransferDraft) -> Unit,
    onSetImeiOutcome: (String, ImeiOutcome) -> Unit,
    onScanImei: () -> Unit,
    onPrefillFull: () -> Unit,
    onSubmit: () -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onDismissActionError: () -> Unit,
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
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(R.string.transfers_receive),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (actionError != null) {
                ApiErrorBanner(
                    error = actionError,
                    onDismiss = onDismissActionError,
                    screenContext = "Receive Stock Transfer",
                )
            }
            if (barcodeMessage != null) {
                Text(
                    text = barcodeMessage,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.primary,
                )
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = stringResource(
                        R.string.transfers_remaining_label,
                        QuantityUtils.format(draft.remainingInTransitQty),
                    ),
                    style = MaterialTheme.typography.labelLarge.withTabularNumerals(),
                )
                OutlinedButton(
                    onClick = onPrefillFull,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.transfers_receive_full), maxLines = 1, softWrap = false)
                }
            }

            if (draft.isSerialized) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = stringResource(R.string.transfers_imeis_heading),
                        style = MaterialTheme.typography.labelLarge,
                        fontWeight = FontWeight.SemiBold,
                    )
                    OutlinedButton(
                        onClick = onScanImei,
                        enabled = !draft.isLockedForRetry,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Icon(Icons.Default.QrCodeScanner, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.transfers_scan_imei), maxLines = 1, softWrap = false)
                    }
                }

                draft.inTransitImeis.forEach { imei ->
                    val outcome = draft.imeiOutcomes[imei] ?: ImeiOutcome.UNASSIGNED
                    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(
                            text = imei,
                            style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                            fontWeight = FontWeight.Medium,
                        )
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .horizontalScroll(rememberScrollState()),
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            FilterChip(
                                selected = outcome == ImeiOutcome.UNASSIGNED,
                                enabled = !draft.isLockedForRetry,
                                shape = MuhaasibShapeTokens.Pill,
                                onClick = { onSetImeiOutcome(imei, ImeiOutcome.UNASSIGNED) },
                                label = { Text(stringResource(R.string.transfers_imei_outcome_unassigned)) },
                            )
                            FilterChip(
                                selected = outcome == ImeiOutcome.RECEIVED,
                                enabled = !draft.isLockedForRetry,
                                shape = MuhaasibShapeTokens.Pill,
                                onClick = { onSetImeiOutcome(imei, ImeiOutcome.RECEIVED) },
                                label = { Text(stringResource(R.string.transfers_imei_outcome_received)) },
                            )
                            FilterChip(
                                selected = outcome == ImeiOutcome.DAMAGED,
                                enabled = !draft.isLockedForRetry,
                                shape = MuhaasibShapeTokens.Pill,
                                onClick = { onSetImeiOutcome(imei, ImeiOutcome.DAMAGED) },
                                label = { Text(stringResource(R.string.transfers_imei_outcome_damaged)) },
                            )
                            FilterChip(
                                selected = outcome == ImeiOutcome.SHORT,
                                enabled = !draft.isLockedForRetry,
                                shape = MuhaasibShapeTokens.Pill,
                                onClick = { onSetImeiOutcome(imei, ImeiOutcome.SHORT) },
                                label = { Text(stringResource(R.string.transfers_imei_outcome_short)) },
                            )
                        }
                    }
                }
            } else {
                OutlinedTextField(
                    value = draft.receivedQtyText,
                    onValueChange = { txt -> onUpdateDraft { it.copy(receivedQtyText = txt.filter(Char::isDigit)) } },
                    label = { Text(stringResource(R.string.transfers_received_qty_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    singleLine = true,
                    enabled = !draft.isLockedForRetry,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.damagedQtyText,
                    onValueChange = { txt -> onUpdateDraft { it.copy(damagedQtyText = txt.filter(Char::isDigit)) } },
                    label = { Text(stringResource(R.string.transfers_damaged_qty_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    singleLine = true,
                    enabled = !draft.isLockedForRetry,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.shortQtyText,
                    onValueChange = { txt -> onUpdateDraft { it.copy(shortQtyText = txt.filter(Char::isDigit)) } },
                    label = { Text(stringResource(R.string.transfers_short_qty_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    singleLine = true,
                    enabled = !draft.isLockedForRetry,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }

            val unassignedRemainder = draft.remainingInTransitQty
                .subtract(draft.parsedReceivedQty.max(BigDecimal.ZERO))
                .subtract(draft.parsedDamagedQty.max(BigDecimal.ZERO))
                .subtract(draft.parsedShortQty.max(BigDecimal.ZERO))
                .max(BigDecimal.ZERO)

            if (unassignedRemainder > BigDecimal.ZERO) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(
                        checked = draft.closeRemainderAsShortage,
                        enabled = !draft.isLockedForRetry,
                        onCheckedChange = { checked ->
                            onUpdateDraft { it.copy(closeRemainderAsShortage = checked) }
                        },
                    )
                    Text(
                        text = stringResource(
                            R.string.transfers_close_remainder_shortage,
                            QuantityUtils.format(unassignedRemainder),
                        ),
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }

            Text(
                text = stringResource(
                    R.string.transfers_processed_total_label,
                    QuantityUtils.format(draft.totalProcessed),
                    QuantityUtils.format(draft.remainingInTransitQty),
                ),
                style = MaterialTheme.typography.labelMedium.withTabularNumerals(),
                color = if (draft.totalProcessed > draft.remainingInTransitQty) {
                    MaterialTheme.colorScheme.error
                } else {
                    MaterialTheme.colorScheme.onSurfaceVariant
                },
            )

            if (draft.requiresReason || draft.discrepancyReason.isNotBlank()) {
                OutlinedTextField(
                    value = draft.discrepancyReason,
                    onValueChange = { txt -> onUpdateDraft { it.copy(discrepancyReason = txt) } },
                    label = { Text(stringResource(R.string.transfers_discrepancy_reason_label)) },
                    enabled = !draft.isLockedForRetry,
                    minLines = 2,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }

            OutlinedTextField(
                value = draft.notes,
                onValueChange = { txt -> onUpdateDraft { it.copy(notes = txt) } },
                label = { Text(stringResource(R.string.transfers_notes_label)) },
                enabled = !draft.isLockedForRetry,
                minLines = 2,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                        Text(stringResource(R.string.transfers_discard_retry))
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
                            if (draft.isLockedForRetry) R.string.transfers_retry_submit else R.string.transfers_receive,
                        ),
                        maxLines = 1,
                        softWrap = false,
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun CloseDiscrepancySheet(
    draft: CloseDiscrepancyDraft,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onReasonChanged: (String) -> Unit,
    onSubmit: () -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onDismissActionError: () -> Unit,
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
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.transfers_close_discrepancy),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                if (actionError != null) {
                    ApiErrorBanner(
                        error = actionError,
                        onDismiss = onDismissActionError,
                        screenContext = "Close Transfer Discrepancy",
                    )
                }
                Text(
                    text = stringResource(R.string.transfers_close_discrepancy_warning, draft.remainingInTransitQty),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = onReasonChanged,
                    label = { Text(stringResource(R.string.transfers_discrepancy_reason_label)) },
                    enabled = !draft.isLockedForRetry,
                    minLines = 2,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                        Text(stringResource(R.string.transfers_discard_retry))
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
                            if (draft.isLockedForRetry) R.string.transfers_retry_submit else R.string.transfers_close_discrepancy,
                        ),
                        maxLines = 1,
                        softWrap = false,
                    )
                }
            }
        }
    }
}
