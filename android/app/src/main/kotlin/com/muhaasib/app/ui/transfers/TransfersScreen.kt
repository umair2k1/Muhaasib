package com.muhaasib.app.ui.transfers

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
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
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowForward
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.FilterList
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Badge
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.InventoryTransferDto
import com.muhaasib.app.data.repository.TransferDirections
import com.muhaasib.app.data.repository.TransferStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.BarcodeScannerDialog
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.HardwareScannerBroadcastEffect
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.util.Locale

private enum class TransferScannerMode {
    NONE,
    CREATE_PRODUCT,
    CREATE_IMEI,
    RECEIVE_IMEI,
}

@Composable
internal fun localizedTransferStatus(status: String?): String = when (status) {
    TransferStatuses.DRAFT -> stringResource(R.string.transfers_status_draft)
    TransferStatuses.PENDING -> stringResource(R.string.transfers_status_pending)
    TransferStatuses.PARTIALLY_RECEIVED -> stringResource(R.string.transfers_status_partial)
    TransferStatuses.RECEIVED -> stringResource(R.string.transfers_status_received)
    TransferStatuses.CLOSED_WITH_DISCREPANCY -> stringResource(R.string.transfers_status_discrepancy)
    else -> status.orEmpty().ifBlank { "—" }
}

internal fun transferStatusTone(status: String?): StatusTone = when (status) {
    TransferStatuses.RECEIVED -> StatusTone.SUCCESS
    TransferStatuses.PENDING -> StatusTone.INFO
    TransferStatuses.PARTIALLY_RECEIVED -> StatusTone.WARNING
    TransferStatuses.CLOSED_WITH_DISCREPANCY -> StatusTone.ERROR
    else -> StatusTone.NEUTRAL
}

@Composable
internal fun localizedBarcodeHint(raw: String?): String? {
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

@OptIn(ExperimentalMaterial3Api::class)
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
    var showFilterSheet by remember { mutableStateOf(false) }
    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

    val activeFilterCount = (if (state.statusFilter != null) 1 else 0) +
        (if (state.allBranchesAccess && state.directionFilter == TransferDirections.ALL && !state.branchScoped) 1 else 0)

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
                .padding(horizontal = 16.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            if (!state.canManageInventory) {
                Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                    EmptyState(
                        illustrationRes = R.drawable.ic_empty_inbox,
                        title = stringResource(R.string.transfers_screen_title),
                        message = stringResource(R.string.transfers_permission_denied),
                    )
                }
                return@Column
            }

            if (state.activeBranch == null && state.branchScoped) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.secondaryContainer,
                    contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(
                        text = stringResource(R.string.transfers_no_active_branch),
                        style = MaterialTheme.typography.bodySmall,
                        modifier = Modifier.padding(14.dp),
                    )
                }
            }

            // Clean segmented direction tabs + filter sheet + refresh
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                val directions = listOf(
                    TransferDirections.ALL to stringResource(R.string.transfers_tab_all),
                    TransferDirections.INCOMING to stringResource(R.string.transfers_tab_incoming),
                    TransferDirections.OUTGOING to stringResource(R.string.transfers_tab_outgoing),
                )
                SingleChoiceSegmentedButtonRow(modifier = Modifier.weight(1f)) {
                    directions.forEachIndexed { idx, (key, label) ->
                        SegmentedButton(
                            selected = state.directionFilter == key,
                            onClick = { onSelectDirectionFilter(key) },
                            shape = SegmentedButtonDefaults.itemShape(index = idx, count = directions.size),
                        ) {
                            Text(label, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        }
                    }
                }
                IconButton(
                    onClick = { showFilterSheet = true },
                    modifier = Modifier.size(48.dp),
                ) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(
                            imageVector = Icons.Default.FilterList,
                            contentDescription = stringResource(R.string.action_filter),
                            tint = if (activeFilterCount > 0) {
                                MaterialTheme.colorScheme.primary
                            } else {
                                MaterialTheme.colorScheme.onSurfaceVariant
                            },
                        )
                        if (activeFilterCount > 0) {
                            Badge(modifier = Modifier.align(Alignment.TopEnd)) {
                                Text(activeFilterCount.toString())
                            }
                        }
                    }
                }
                IconButton(
                    onClick = onRefresh,
                    enabled = !state.isLoading,
                    modifier = Modifier.size(48.dp),
                ) {
                    if (state.isLoading) {
                        MuhaasibLoadingIndicator(size = 20.dp)
                    } else {
                        Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }
            }

            if (activeFilterCount > 0) {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    state.statusFilter?.let { status ->
                        StatusPill(text = localizedTransferStatus(status), tone = transferStatusTone(status))
                    }
                    if (state.allBranchesAccess && state.directionFilter == TransferDirections.ALL && !state.branchScoped) {
                        StatusPill(
                            text = stringResource(R.string.transfers_scope_all_shops),
                            tone = StatusTone.INFO,
                        )
                    }
                }
            }

            if (state.hasPendingCreateRetry) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.errorContainer,
                    contentColor = MaterialTheme.colorScheme.onErrorContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(
                        text = stringResource(R.string.transfers_pending_retry_hint),
                        style = MaterialTheme.typography.labelMedium,
                        modifier = Modifier.padding(12.dp),
                    )
                }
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

            PullToRefreshBox(
                isRefreshing = state.isLoading && state.transfers.isNotEmpty(),
                onRefresh = onRefresh,
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f),
            ) {
                when {
                    state.isLoading && state.transfers.isEmpty() -> SkeletonListPlaceholder(rowCount = 5)
                    state.transfers.isEmpty() -> Box(
                        modifier = Modifier
                            .fillMaxSize()
                            .padding(bottom = 80.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        EmptyState(
                            illustrationRes = R.drawable.ic_empty_inbox,
                            title = stringResource(R.string.transfers_empty),
                            message = stringResource(R.string.transfers_cost_note),
                            actionLabel = if (state.activeBranch != null) stringResource(R.string.transfers_new) else null,
                            onAction = if (state.activeBranch != null) {
                                {
                                    onSyncProducts()
                                    onOpenCreateDialog()
                                }
                            } else {
                                null
                            },
                        )
                    }
                    else -> LazyColumn(
                        modifier = Modifier.fillMaxSize(),
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                        contentPadding = PaddingValues(bottom = 96.dp),
                    ) {
                        items(state.transfers, key = { it.id ?: it.hashCode().toString() }) { transfer ->
                            TransferListCard(
                                transfer = transfer,
                                fromName = state.branchName(transfer.fromBranchId),
                                toName = state.branchName(transfer.toBranchId),
                                locale = activeLocale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                                onClick = { transfer.id?.let(onOpenDetail) },
                            )
                        }
                        if (state.hasMore) {
                            item(key = "load-more") {
                                OutlinedButton(
                                    onClick = onLoadMore,
                                    enabled = !state.isLoadingMore,
                                    shape = MuhaasibShapeTokens.Pill,
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .heightIn(min = 48.dp)
                                        .padding(vertical = 4.dp),
                                ) {
                                    if (state.isLoadingMore) {
                                        MuhaasibLoadingIndicator(size = 16.dp)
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
    }

    if (showFilterSheet) {
        TransfersFilterSheet(
            allBranchesAccess = state.allBranchesAccess && state.directionFilter == TransferDirections.ALL,
            branchScoped = state.branchScoped,
            statusFilter = state.statusFilter,
            onSetBranchScoped = onSetBranchScoped,
            onSelectStatusFilter = onSelectStatusFilter,
            onDismiss = { showFilterSheet = false },
        )
    }

    if (state.selectedTransfer != null || state.isLoadingDetail || state.detailError != null) {
        if (state.receiveDraft == null && state.closeDiscrepancyDraft == null) {
            TransferDetailSheet(
                detail = state.selectedTransfer,
                locale = activeLocale,
                todayLabel = todayLabel,
                yesterdayLabel = yesterdayLabel,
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
        CreateTransferSheet(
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
        ReceiveTransferSheet(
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
        CloseDiscrepancySheet(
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
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onClick: () -> Unit,
) {
    val dateStr = (transfer.dispatchedAt ?: transfer.createdAt)?.let {
        MuhaasibDateFormatters.friendlyDateTime(
            isoTimestamp = it.toString(),
            locale = locale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
        )
    } ?: "—"

    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier
            .fillMaxWidth()
            .clip(MaterialTheme.shapes.large)
            .clickable(onClick = onClick),
    ) {
        Column(
            modifier = Modifier.padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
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
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                Spacer(Modifier.width(8.dp))
                StatusPill(
                    text = localizedTransferStatus(transfer.status),
                    tone = transferStatusTone(transfer.status),
                )
            }

            // Visual From -> To route pill
            Surface(
                shape = MuhaasibShapeTokens.Pill,
                color = MaterialTheme.colorScheme.surfaceContainerHigh,
            ) {
                Row(
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    Text(
                        text = fromName,
                        style = MaterialTheme.typography.labelMedium,
                        fontWeight = FontWeight.Medium,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.weight(1f, fill = false),
                    )
                    Icon(
                        imageVector = Icons.AutoMirrored.Filled.ArrowForward,
                        contentDescription = null,
                        tint = MaterialTheme.colorScheme.primary,
                        modifier = Modifier.size(16.dp),
                    )
                    Text(
                        text = toName,
                        style = MaterialTheme.typography.labelMedium,
                        fontWeight = FontWeight.Medium,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.weight(1f, fill = false),
                    )
                }
            }

            Text(
                text = stringResource(
                    R.string.transfers_qty_summary,
                    transfer.qty ?: 0,
                    transfer.remainingInTransitQty ?: 0,
                ),
                style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(
                    text = stringResource(R.string.transfers_unit_cost_label, Formatters.currency(transfer.unitCost)),
                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Text(
                    text = dateStr,
                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}
