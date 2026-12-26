package com.muhaasib.app.ui.transfers

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenu
import androidx.compose.material3.ExposedDropdownMenuAnchorType
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FloatingActionButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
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
import com.muhaasib.app.api.generated.models.InventoryTransferDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.TransferDirections
import com.muhaasib.app.data.repository.TransferStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.BarcodeScannerDialog
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.HardwareScannerBroadcastEffect
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter

private enum class TransferScannerMode {
    NONE,
    CREATE_PRODUCT,
    CREATE_IMEI,
    RECEIVE_IMEI,
}

private val DATE_TIME_FMT: DateTimeFormatter = DateTimeFormatter.ofPattern("dd MMM, HH:mm")

private fun formatOffsetDate(value: OffsetDateTime?): String =
    value?.atZoneSameInstant(ZoneId.systemDefault())?.format(DATE_TIME_FMT) ?: "—"

@Composable
private fun localizedTransferStatus(status: String?): String = when (status) {
    TransferStatuses.DRAFT -> stringResource(R.string.transfers_status_draft)
    TransferStatuses.PENDING -> stringResource(R.string.transfers_status_pending)
    TransferStatuses.PARTIALLY_RECEIVED -> stringResource(R.string.transfers_status_partial)
    TransferStatuses.RECEIVED -> stringResource(R.string.transfers_status_received)
    TransferStatuses.CLOSED_WITH_DISCREPANCY -> stringResource(R.string.transfers_status_discrepancy)
    else -> status.orEmpty().ifBlank { "—" }
}

@Composable
private fun localizedBarcodeHint(raw: String?): String? {
    if (raw.isNullOrBlank()) return null
    return when {
        raw.startsWith("not_found:") ->
            stringResource(R.string.transfers_barcode_not_found, raw.removePrefix("not_found:"))
        raw.startsWith("imei_not_on_transfer:") ->
            stringResource(R.string.transfers_imei_not_on_transfer, raw.removePrefix("imei_not_on_transfer:"))
        raw.startsWith("added:") ->
            stringResource(R.string.transfers_imei_added, raw.removePrefix("added:"))
        else -> raw
    }
}

@Composable
fun TransfersScreen(
    state: TransfersUiState,
    onSelectStatusFilter: (String?) -> Unit,
    onSelectDirectionFilter: (String) -> Unit,
    onSetBranchScoped: (Boolean) -> Unit,
    onRefresh: () -> Unit,
    onLoadMore: () -> Unit,
    onOpenDetail: (String) -> Unit,
    onCloseDetail: () -> Unit,
    onOpenCreateDialog: () -> Unit,
    onUpdateCreateDraft: ((CreateTransferDraft) -> CreateTransferDraft) -> Unit,
    onDismissCreateDialog: () -> Unit,
    onDiscardCreateRetry: () -> Unit,
    onSubmitCreate: () -> Unit,
    onScanBarcodeForCreateProduct: (String) -> Unit,
    onAppendImeiToCreateDraft: (String) -> Unit,
    onSyncProducts: () -> Unit,
    onDispatchSelected: () -> Unit,
    onOpenReceiveDialog: (Boolean) -> Unit,
    onUpdateReceiveDraft: ((ReceiveTransferDraft) -> ReceiveTransferDraft) -> Unit,
    onSetReceiveImeiOutcome: (String, ImeiOutcome) -> Unit,
    onScanImeiForReceive: (String) -> Unit,
    onPrefillReceiveFull: () -> Unit,
    onDismissReceiveDialog: () -> Unit,
    onDiscardReceiveRetry: () -> Unit,
    onSubmitReceive: () -> Unit,
    onOpenCloseDiscrepancyDialog: () -> Unit,
    onUpdateCloseDiscrepancyReason: (String) -> Unit,
    onDismissCloseDiscrepancyDialog: () -> Unit,
    onDiscardCloseDiscrepancyRetry: () -> Unit,
    onSubmitCloseDiscrepancy: () -> Unit,
    onDismissListError: () -> Unit,
    onDismissDetailError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    var scannerMode by remember { mutableStateOf(TransferScannerMode.NONE) }

    HardwareScannerBroadcastEffect(
        enabled = state.createDraft != null || state.receiveDraft != null,
        onBarcodeScanned = { code ->
            when {
                state.receiveDraft != null -> onScanImeiForReceive(code)
                state.createDraft != null && state.createDraft.productId == null ->
                    onScanBarcodeForCreateProduct(code)
                state.createDraft != null -> onAppendImeiToCreateDraft(code)
            }
        },
    )

    if (scannerMode != TransferScannerMode.NONE) {
        BarcodeScannerDialog(
            onBarcodeDetected = { code ->
                val mode = scannerMode
                scannerMode = TransferScannerMode.NONE
                when (mode) {
                    TransferScannerMode.CREATE_PRODUCT -> onScanBarcodeForCreateProduct(code)
                    TransferScannerMode.CREATE_IMEI -> onAppendImeiToCreateDraft(code)
                    TransferScannerMode.RECEIVE_IMEI -> onScanImeiForReceive(code)
                    TransferScannerMode.NONE -> Unit
                }
            },
            onDismiss = { scannerMode = TransferScannerMode.NONE },
        )
    }

    val transfersFabSpec = if (state.canManageInventory && state.activeBranch != null) {
        RootFabSpec(
            icon = Icons.Default.Add,
            contentDescription = stringResource(R.string.transfers_new),
            onClick = {
                onSyncProducts()
                onOpenCreateDialog()
            },
        )
    } else {
        null
    }
    ScreenFabContainer(
        modifier = modifier.fillMaxSize(),
        fabSpec = transfersFabSpec,
    ) {
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(horizontal = 12.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            if (!state.canManageInventory) {
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
                ) {
                    Text(
                        text = stringResource(R.string.transfers_permission_denied),
                        style = MaterialTheme.typography.bodyMedium,
                        modifier = Modifier.padding(16.dp),
                    )
                }
                return@Column
            }

            if (state.activeBranch == null && state.branchScoped) {
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
                ) {
                    Text(
                        text = stringResource(R.string.transfers_no_active_branch),
                        style = MaterialTheme.typography.bodyMedium,
                        modifier = Modifier.padding(16.dp),
                    )
                }
            }

            // Direction tabs & branch scope toggle
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                FilterChip(
                    selected = state.directionFilter == TransferDirections.ALL,
                    onClick = { onSelectDirectionFilter(TransferDirections.ALL) },
                    label = { Text(stringResource(R.string.transfers_tab_all)) },
                )
                FilterChip(
                    selected = state.directionFilter == TransferDirections.INCOMING,
                    onClick = { onSelectDirectionFilter(TransferDirections.INCOMING) },
                    label = { Text(stringResource(R.string.transfers_tab_incoming)) },
                )
                FilterChip(
                    selected = state.directionFilter == TransferDirections.OUTGOING,
                    onClick = { onSelectDirectionFilter(TransferDirections.OUTGOING) },
                    label = { Text(stringResource(R.string.transfers_tab_outgoing)) },
                )
                if (state.allBranchesAccess && state.directionFilter == TransferDirections.ALL) {
                    FilterChip(
                        selected = !state.branchScoped,
                        onClick = { onSetBranchScoped(!state.branchScoped) },
                        label = {
                            Text(
                                stringResource(
                                    if (state.branchScoped) R.string.transfers_scope_active_shop
                                    else R.string.transfers_scope_all_shops,
                                ),
                            )
                        },
                    )
                }
                IconButton(onClick = onRefresh, enabled = !state.isLoading) {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }

            // Status filter chips
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                val statuses = listOf(null) + TransferStatuses.all
                statuses.forEach { status ->
                    FilterChip(
                        selected = state.statusFilter == status,
                        onClick = { onSelectStatusFilter(status) },
                        label = {
                            Text(
                                if (status == null) stringResource(R.string.transfers_status_all)
                                else localizedTransferStatus(status),
                            )
                        },
                    )
                }
            }

            Text(
                text = stringResource(R.string.transfers_cost_note),
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )

            if (state.hasPendingCreateRetry) {
                Text(
                    text = stringResource(R.string.transfers_pending_retry_hint),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }

            if (state.listError != null) {
                ApiErrorBanner(
                    error = state.listError,
                    onDismiss = onDismissListError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Stock Transfers",
                )
            }

            if (state.isLoading && state.transfers.isEmpty()) {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(32.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    CircularProgressIndicator()
                }
            } else if (state.transfers.isEmpty()) {
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
                ) {
                    Text(
                        text = stringResource(R.string.transfers_empty),
                        style = MaterialTheme.typography.bodyMedium,
                        modifier = Modifier.padding(16.dp),
                    )
                }
            } else {
                LazyColumn(
                    modifier = Modifier.weight(1f),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(state.transfers, key = { it.id ?: it.hashCode().toString() }) { transfer ->
                        TransferListCard(
                            transfer = transfer,
                            fromName = state.branchName(transfer.fromBranchId),
                            toName = state.branchName(transfer.toBranchId),
                            onClick = { transfer.id?.let(onOpenDetail) },
                        )
                    }
                    if (state.hasMore) {
                        item(key = "load-more") {
                            OutlinedButton(
                                onClick = onLoadMore,
                                enabled = !state.isLoadingMore,
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(vertical = 4.dp),
                            ) {
                                if (state.isLoadingMore) {
                                    CircularProgressIndicator(modifier = Modifier.size(16.dp), strokeWidth = 2.dp)
                                    Spacer(Modifier.width(8.dp))
                                }
                                Text(stringResource(R.string.transfers_load_more))
                            }
                        }
                    }
                }
            }
        }
    }

    if (state.selectedTransfer != null || state.isLoadingDetail || state.detailError != null) {
        if (state.receiveDraft == null && state.closeDiscrepancyDraft == null) {
            TransferDetailDialog(
                detail = state.selectedTransfer,
                isLoading = state.isLoadingDetail,
                isSubmitting = state.isSubmitting,
                detailError = state.detailError,
                actionError = state.actionError,
                activeBranchId = state.activeBranch?.id,
                hasPendingReceiveRetry = state.hasPendingReceiveRetry(state.selectedTransfer?.id),
                hasPendingCloseRetry = state.hasPendingCloseRetry(state.selectedTransfer?.id),
                branchName = state::branchName,
                onDismiss = onCloseDetail,
                onDismissDetailError = onDismissDetailError,
                onDismissActionError = onDismissActionError,
                onDispatch = onDispatchSelected,
                onReceiveFull = { onOpenReceiveDialog(true) },
                onReceivePartial = { onOpenReceiveDialog(false) },
                onCloseDiscrepancy = onOpenCloseDiscrepancyDialog,
            )
        }
    }

    val createDraft = state.createDraft
    if (createDraft != null) {
        CreateTransferDialog(
            state = state,
            draft = createDraft,
            onUpdateDraft = onUpdateCreateDraft,
            onScanProduct = { scannerMode = TransferScannerMode.CREATE_PRODUCT },
            onScanImei = { scannerMode = TransferScannerMode.CREATE_IMEI },
            onSubmit = onSubmitCreate,
            onDiscardRetry = onDiscardCreateRetry,
            onDismiss = onDismissCreateDialog,
            onDismissActionError = onDismissActionError,
        )
    }

    val receiveDraft = state.receiveDraft
    if (receiveDraft != null) {
        ReceiveTransferDialog(
            draft = receiveDraft,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            barcodeMessage = localizedBarcodeHint(state.barcodeMessage),
            onUpdateDraft = onUpdateReceiveDraft,
            onSetImeiOutcome = onSetReceiveImeiOutcome,
            onScanImei = { scannerMode = TransferScannerMode.RECEIVE_IMEI },
            onPrefillFull = onPrefillReceiveFull,
            onSubmit = onSubmitReceive,
            onDiscardRetry = onDiscardReceiveRetry,
            onDismiss = onDismissReceiveDialog,
            onDismissActionError = onDismissActionError,
        )
    }

    val closeDraft = state.closeDiscrepancyDraft
    if (closeDraft != null) {
        CloseDiscrepancyDialog(
            draft = closeDraft,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onReasonChanged = onUpdateCloseDiscrepancyReason,
            onSubmit = onSubmitCloseDiscrepancy,
            onDiscardRetry = onDiscardCloseDiscrepancyRetry,
            onDismiss = onDismissCloseDiscrepancyDialog,
            onDismissActionError = onDismissActionError,
        )
    }
}

@Composable
private fun TransferListCard(
    transfer: InventoryTransferDto,
    fromName: String,
    toName: String,
    onClick: () -> Unit,
) {
    Card(
        onClick = onClick,
        modifier = Modifier.fillMaxWidth(),
        elevation = CardDefaults.cardElevation(defaultElevation = 1.dp),
    ) {
        Column(
            modifier = Modifier.padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = transfer.productName?.takeIf { it.isNotBlank() } ?: transfer.productId.orEmpty().take(8),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.weight(1f),
                )
                Spacer(Modifier.width(8.dp))
                AssistChip(
                    onClick = onClick,
                    label = {
                        Text(
                            text = localizedTransferStatus(transfer.status),
                            style = MaterialTheme.typography.labelSmall,
                        )
                    },
                )
            }
            Text(
                text = stringResource(R.string.transfers_route_label, fromName, toName),
                style = MaterialTheme.typography.bodyMedium,
            )
            Text(
                text = stringResource(
                    R.string.transfers_qty_summary,
                    transfer.qty ?: 0,
                    transfer.remainingInTransitQty ?: 0,
                ),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(
                    text = stringResource(R.string.transfers_unit_cost_label, Formatters.currency(transfer.unitCost)),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Text(
                    text = formatOffsetDate(transfer.dispatchedAt ?: transfer.createdAt),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}

@Composable
private fun TransferDetailDialog(
    detail: InventoryTransferDetailDto?,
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
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = {
            Text(detail?.productName ?: stringResource(R.string.transfers_screen_title))
        },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(max = 460.dp)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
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
                    CircularProgressIndicator()
                }
                if (detail != null) {
                    val fromName = branchName(detail.fromBranchId)
                    val toName = branchName(detail.toBranchId)
                    Text(
                        text = stringResource(R.string.transfers_route_label, fromName, toName),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                    Text(
                        text = localizedTransferStatus(detail.status),
                        style = MaterialTheme.typography.labelLarge,
                        color = MaterialTheme.colorScheme.primary,
                    )
                    Text(
                        text = stringResource(
                            R.string.transfers_qty_breakdown,
                            detail.qty ?: 0,
                            detail.receivedQty ?: 0,
                            detail.damagedQty ?: 0,
                            detail.shortQty ?: 0,
                            detail.remainingInTransitQty ?: 0,
                        ),
                        style = MaterialTheme.typography.bodySmall,
                    )
                    Text(
                        text = stringResource(R.string.transfers_unit_cost_label, Formatters.currency(detail.unitCost)),
                        style = MaterialTheme.typography.bodySmall,
                    )
                    if (!detail.closeReason.isNullOrBlank()) {
                        Text(
                            text = "${stringResource(R.string.transfers_discrepancy_reason_label)}: ${detail.closeReason}",
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.error,
                        )
                    }

                    // Branch context hints
                    val isDraft = detail.status == TransferStatuses.DRAFT
                    val isInTransit = TransferStatuses.isInTransit(detail.status)
                    val remaining = detail.remainingInTransitQty ?: java.math.BigDecimal.ZERO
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
                        HorizontalDivider()
                        Text(
                            text = stringResource(R.string.transfers_imeis_heading),
                            style = MaterialTheme.typography.labelLarge,
                            fontWeight = FontWeight.SemiBold,
                        )
                        imeis.forEach { imei ->
                            Text(
                                text = "${imei.imei.orEmpty()} (${imei.status.orEmpty()})",
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                    }

                    HorizontalDivider()
                    Text(
                        text = stringResource(R.string.transfers_receipts_heading),
                        style = MaterialTheme.typography.labelLarge,
                        fontWeight = FontWeight.SemiBold,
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
                                color = MaterialTheme.colorScheme.surfaceVariant,
                                shape = MaterialTheme.shapes.small,
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Column(modifier = Modifier.padding(8.dp)) {
                                    Text(
                                        text = stringResource(
                                            R.string.transfers_receipt_line,
                                            r.receivedQty ?: 0,
                                            r.damagedQty ?: 0,
                                            r.shortQty ?: 0,
                                        ),
                                        style = MaterialTheme.typography.bodySmall,
                                        fontWeight = FontWeight.Medium,
                                    )
                                    if (!r.notes.isNullOrBlank()) {
                                        Text(r.notes, style = MaterialTheme.typography.labelSmall)
                                    }
                                    Text(
                                        text = formatOffsetDate(r.receivedAt),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                            }
                        }
                    }

                    val discrepancies = detail.discrepancies.orEmpty()
                    if (discrepancies.isNotEmpty()) {
                        HorizontalDivider()
                        Text(
                            text = stringResource(R.string.transfers_discrepancies_heading),
                            style = MaterialTheme.typography.labelLarge,
                            fontWeight = FontWeight.SemiBold,
                        )
                        discrepancies.forEach { d ->
                            Text(
                                text = "${d.discrepancyType.orEmpty()} (${d.qty ?: 0}): ${d.reason.orEmpty()}",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.error,
                            )
                        }
                    }

                    // Context actions inside dialog body so mobile layout never clips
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
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Text(stringResource(R.string.transfers_dispatch))
                        }
                    } else if (isInTransit && (remaining.compareTo(java.math.BigDecimal.ZERO) > 0)) {
                        Spacer(Modifier.height(4.dp))
                        if (activeBranchId == detail.toBranchId) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                Button(
                                    onClick = onReceiveFull,
                                    enabled = !isSubmitting,
                                    modifier = Modifier.weight(1f),
                                ) {
                                    Text(stringResource(R.string.transfers_receive_full))
                                }
                                OutlinedButton(
                                    onClick = onReceivePartial,
                                    enabled = !isSubmitting,
                                    modifier = Modifier.weight(1f),
                                ) {
                                    Text(stringResource(R.string.transfers_receive))
                                }
                            }
                        }
                        if (activeBranchId == detail.toBranchId || activeBranchId == detail.fromBranchId) {
                            OutlinedButton(
                                onClick = onCloseDiscrepancy,
                                enabled = !isSubmitting,
                                modifier = Modifier.fillMaxWidth(),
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
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) {
                Text(stringResource(R.string.action_close))
            }
        },
    )
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun CreateTransferDialog(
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
    val parsedQty = draft.parsedQty ?: 0
    val hasImeiMismatch = imeisCount > 0 && imeisCount != parsedQty

    AlertDialog(
        onDismissRequest = { if (!state.isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.transfers_new)) },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(max = 460.dp)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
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
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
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
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedButton(
                        onClick = onScanProduct,
                        enabled = !draft.isLockedForRetry,
                    ) {
                        Icon(Icons.Default.QrCodeScanner, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.transfers_scan_barcode))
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
                    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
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
                                modifier = Modifier.fillMaxWidth(),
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
                    modifier = Modifier.fillMaxWidth(),
                )

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    OutlinedTextField(
                        value = draft.imeiText,
                        onValueChange = { txt -> onUpdateDraft { it.copy(imeiText = txt) } },
                        label = { Text(stringResource(R.string.transfers_imeis_label)) },
                        enabled = !draft.isLockedForRetry,
                        minLines = 2,
                        maxLines = 4,
                        modifier = Modifier.weight(1f),
                    )
                    IconButton(
                        onClick = onScanImei,
                        enabled = !draft.isLockedForRetry,
                    ) {
                        Icon(
                            imageVector = Icons.Default.QrCodeScanner,
                            contentDescription = stringResource(R.string.transfers_scan_imei),
                        )
                    }
                }
                if (hasImeiMismatch) {
                    Text(
                        text = stringResource(R.string.transfers_imeis_count_mismatch, parsedQty),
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
            }
        },
        dismissButton = {
            Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !state.isSubmitting) {
                        Text(stringResource(R.string.transfers_discard_retry))
                    }
                }
                TextButton(onClick = onDismiss, enabled = !state.isSubmitting) {
                    Text(stringResource(R.string.common_cancel))
                }
            }
        },
        confirmButton = {
            Button(
                onClick = onSubmit,
                enabled = !state.isSubmitting && destinations.isNotEmpty(),
            ) {
                Text(
                    when {
                        draft.isLockedForRetry -> stringResource(R.string.transfers_retry_submit)
                        draft.dispatchImmediately -> stringResource(R.string.transfers_create_and_dispatch)
                        else -> stringResource(R.string.transfers_create_submit)
                    },
                )
            }
        },
    )
}

@Composable
private fun ReceiveTransferDialog(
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
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.transfers_receive)) },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(max = 460.dp)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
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
                        text = stringResource(R.string.transfers_remaining_label, draft.remainingInTransitQty),
                        style = MaterialTheme.typography.labelLarge,
                    )
                    OutlinedButton(
                        onClick = onPrefillFull,
                        enabled = !draft.isLockedForRetry && !isSubmitting,
                    ) {
                        Text(stringResource(R.string.transfers_receive_full))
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
                        ) {
                            Icon(Icons.Default.QrCodeScanner, contentDescription = null, modifier = Modifier.size(16.dp))
                            Spacer(Modifier.width(4.dp))
                            Text(stringResource(R.string.transfers_scan_imei))
                        }
                    }

                    draft.inTransitImeis.forEach { imei ->
                        val outcome = draft.imeiOutcomes[imei] ?: ImeiOutcome.UNASSIGNED
                        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text(text = imei, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium)
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .horizontalScroll(rememberScrollState()),
                                horizontalArrangement = Arrangement.spacedBy(4.dp),
                            ) {
                                FilterChip(
                                    selected = outcome == ImeiOutcome.UNASSIGNED,
                                    enabled = !draft.isLockedForRetry,
                                    onClick = { onSetImeiOutcome(imei, ImeiOutcome.UNASSIGNED) },
                                    label = { Text(stringResource(R.string.transfers_imei_outcome_unassigned)) },
                                )
                                FilterChip(
                                    selected = outcome == ImeiOutcome.RECEIVED,
                                    enabled = !draft.isLockedForRetry,
                                    onClick = { onSetImeiOutcome(imei, ImeiOutcome.RECEIVED) },
                                    label = { Text(stringResource(R.string.transfers_imei_outcome_received)) },
                                )
                                FilterChip(
                                    selected = outcome == ImeiOutcome.DAMAGED,
                                    enabled = !draft.isLockedForRetry,
                                    onClick = { onSetImeiOutcome(imei, ImeiOutcome.DAMAGED) },
                                    label = { Text(stringResource(R.string.transfers_imei_outcome_damaged)) },
                                )
                                FilterChip(
                                    selected = outcome == ImeiOutcome.SHORT,
                                    enabled = !draft.isLockedForRetry,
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
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = draft.damagedQtyText,
                        onValueChange = { txt -> onUpdateDraft { it.copy(damagedQtyText = txt.filter(Char::isDigit)) } },
                        label = { Text(stringResource(R.string.transfers_damaged_qty_label)) },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        singleLine = true,
                        enabled = !draft.isLockedForRetry,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = draft.shortQtyText,
                        onValueChange = { txt -> onUpdateDraft { it.copy(shortQtyText = txt.filter(Char::isDigit)) } },
                        label = { Text(stringResource(R.string.transfers_short_qty_label)) },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        singleLine = true,
                        enabled = !draft.isLockedForRetry,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }

                val unassignedRemainder = draft.remainingInTransitQty
                    .subtract(draft.parsedReceivedQty.max(java.math.BigDecimal.ZERO))
                    .subtract(draft.parsedDamagedQty.max(java.math.BigDecimal.ZERO))
                    .subtract(draft.parsedShortQty.max(java.math.BigDecimal.ZERO))
                    .max(java.math.BigDecimal.ZERO)

                if (unassignedRemainder > java.math.BigDecimal.ZERO) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Checkbox(
                            checked = draft.closeRemainderAsShortage,
                            enabled = !draft.isLockedForRetry,
                            onCheckedChange = { checked ->
                                onUpdateDraft { it.copy(closeRemainderAsShortage = checked) }
                            },
                        )
                        Text(
                            text = stringResource(R.string.transfers_close_remainder_shortage, unassignedRemainder),
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                }

                Text(
                    text = stringResource(
                        R.string.transfers_processed_total_label,
                        draft.totalProcessed,
                        draft.remainingInTransitQty,
                    ),
                    style = MaterialTheme.typography.labelMedium,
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
                        modifier = Modifier.fillMaxWidth(),
                    )
                }

                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdateDraft { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.transfers_notes_label)) },
                    enabled = !draft.isLockedForRetry,
                    minLines = 2,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        dismissButton = {
            Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                        Text(stringResource(R.string.transfers_discard_retry))
                    }
                }
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.common_cancel))
                }
            }
        },
        confirmButton = {
            Button(
                onClick = onSubmit,
                enabled = !isSubmitting,
            ) {
                Text(
                    stringResource(
                        if (draft.isLockedForRetry) R.string.transfers_retry_submit else R.string.transfers_receive,
                    ),
                )
            }
        },
    )
}

@Composable
private fun CloseDiscrepancyDialog(
    draft: CloseDiscrepancyDraft,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onReasonChanged: (String) -> Unit,
    onSubmit: () -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onDismissActionError: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.transfers_close_discrepancy)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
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
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        dismissButton = {
            Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                        Text(stringResource(R.string.transfers_discard_retry))
                    }
                }
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.common_cancel))
                }
            }
        },
        confirmButton = {
            Button(
                onClick = onSubmit,
                enabled = !isSubmitting,
            ) {
                Text(
                    stringResource(
                        if (draft.isLockedForRetry) R.string.transfers_retry_submit else R.string.transfers_close_discrepancy,
                    ),
                )
            }
        },
    )
}
