package com.muhaasib.app.ui.suppliers

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.widget.Toast
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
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
import androidx.compose.material.icons.filled.AttachFile
import androidx.compose.material.icons.filled.CameraAlt
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.DocumentScanner
import androidx.compose.material.icons.filled.LocalShipping
import androidx.compose.material.icons.filled.OpenInBrowser
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.ui.platform.LocalContext
import com.muhaasib.app.api.generated.models.HsnReferenceItem
import com.muhaasib.app.ui.components.BarcodeScannerDialog
import com.muhaasib.app.ui.components.HardwareScannerBroadcastEffect
import androidx.compose.material3.Button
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
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.ui.draw.clip
import androidx.compose.foundation.layout.heightIn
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
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.DocumentAttachmentDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.AllocatedInvoiceLinePreview
import com.muhaasib.app.data.repository.PurchaseDocumentClassifications
import com.muhaasib.app.data.repository.PurchaseInvoiceDetailDto
import com.muhaasib.app.data.repository.PurchaseInvoiceSummaryItemDto
import com.muhaasib.app.data.repository.SupplierDto
import com.muhaasib.app.data.repository.SupplierPaymentModes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal

@Composable
internal fun PurchaseInvoicesTabContent(
    state: SuppliersUiState,
    activeBranchName: String?,
    onSetBranchScoped: (Boolean) -> Unit,
    onSetFilter: (PurchaseClassificationFilter) -> Unit,
    onRefresh: () -> Unit,
    onLoadMore: () -> Unit,
    onOpenInvoice: (PurchaseInvoiceSummaryItemDto) -> Unit,
    onDismissError: () -> Unit,
    ocrAvailable: Boolean = false,
    pendingOcrDraftCount: Int = 0,
    onOpenInvoiceOcr: () -> Unit = {},
) {
    Column(modifier = Modifier.fillMaxSize().padding(horizontal = 12.dp)) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState())
                .padding(vertical = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            FilterChip(
                selected = state.purchaseBranchScoped,
                onClick = { onSetBranchScoped(!state.purchaseBranchScoped) },
                label = {
                    Text(
                        if (state.purchaseBranchScoped) {
                            activeBranchName ?: stringResource(R.string.suppliers_filter_this_shop)
                        } else {
                            stringResource(R.string.suppliers_filter_all_shops)
                        },
                    )
                },
            )
            PurchaseClassificationFilter.entries.forEach { filter ->
                FilterChip(
                    selected = state.purchaseClassificationFilter == filter,
                    onClick = { onSetFilter(filter) },
                    label = {
                        Text(
                            when (filter) {
                                PurchaseClassificationFilter.ALL -> stringResource(R.string.suppliers_filter_all)
                                PurchaseClassificationFilter.UNBILLED -> stringResource(R.string.suppliers_class_unbilled)
                                PurchaseClassificationFilter.INVOICED -> stringResource(R.string.suppliers_class_invoiced)
                            },
                        )
                    },
                )
            }
            if (ocrAvailable) {
                FilterChip(
                    selected = pendingOcrDraftCount > 0,
                    onClick = onOpenInvoiceOcr,
                    label = {
                        Text(
                            if (pendingOcrDraftCount > 0) {
                                stringResource(R.string.ocr_scan_chip_with_count, pendingOcrDraftCount)
                            } else {
                                stringResource(R.string.ocr_scan_chip)
                            },
                        )
                    },
                )
            }
            IconButton(onClick = onRefresh) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }

        val displayedError = state.purchaseInvoicesError ?: state.purchasesError
        if (displayedError != null) {
            ApiErrorBanner(
                error = displayedError,
                actionLabel = stringResource(R.string.action_retry),
                onAction = onRefresh,
                onDismiss = onDismissError,
                screenContext = "Purchase Invoices",
                modifier = Modifier.padding(bottom = 8.dp),
            )
        }

        if (state.isLoadingPurchaseInvoices && state.purchaseInvoices.isEmpty()) {
            SkeletonListPlaceholder(rowCount = 5)
        } else if (state.purchaseInvoices.isEmpty()) {
            EmptyState(
                illustrationRes = R.drawable.ic_empty_inbox,
                title = stringResource(R.string.suppliers_empty_purchases),
                message = stringResource(R.string.suppliers_empty_purchases_subtitle),
                modifier = Modifier.padding(top = 24.dp, bottom = 80.dp),
            )
        } else {
            val activeLocale = rememberActiveLocale()
            val todayLabel = stringResource(R.string.date_today)
            val yesterdayLabel = stringResource(R.string.date_yesterday)
            LazyColumn(
                modifier = Modifier.fillMaxSize(),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                items(state.purchaseInvoices, key = { it.id }) { invoice ->
                    val party = invoice.supplierName?.takeIf { it.isNotBlank() }
                        ?: stringResource(R.string.suppliers_walk_in_supplier)
                    val titleText = invoice.supplierInvoiceNo?.takeIf { it.isNotBlank() }
                        ?: stringResource(R.string.suppliers_invoice_unbilled_title)
                    val isInvoiced = invoice.documentClassification.equals(PurchaseDocumentClassifications.INVOICED, ignoreCase = true)
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.surfaceContainerLow,
                        modifier = Modifier
                            .fillMaxWidth()
                            .clip(MaterialTheme.shapes.large)
                            .clickable { onOpenInvoice(invoice) },
                    ) {
                        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    text = titleText,
                                    style = MaterialTheme.typography.titleMedium,
                                    fontWeight = FontWeight.SemiBold,
                                    modifier = Modifier.weight(1f),
                                )
                                Spacer(Modifier.width(8.dp))
                                StatusPill(
                                    text = invoice.documentClassification,
                                    tone = if (isInvoiced) StatusTone.SUCCESS else StatusTone.WARNING,
                                )
                            }
                            Text(
                                text = "$party • ${
                                    MuhaasibDateFormatters.friendlyDate(
                                        isoDate = invoice.purchaseDate,
                                        locale = activeLocale,
                                        todayLabel = todayLabel,
                                        yesterdayLabel = yesterdayLabel,
                                    )
                                } • ${stringResource(R.string.suppliers_line_count_label, invoice.lineCount)}",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                            if (!invoice.duplicateOverrideReason.isNullOrBlank()) {
                                StatusPill(
                                    text = stringResource(R.string.suppliers_duplicate_overridden_badge),
                                    tone = StatusTone.WARNING,
                                    showDot = true,
                                )
                            }
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Text(
                                    text = stringResource(R.string.suppliers_total_label, Formatters.currency(invoice.totalAmount)),
                                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                                    fontWeight = FontWeight.SemiBold,
                                )
                                Text(
                                    text = stringResource(R.string.suppliers_paid_label, Formatters.currency(invoice.amountPaid)),
                                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                )
                                if (invoice.outstandingAmount > BigDecimal.ZERO) {
                                    Text(
                                        text = stringResource(R.string.suppliers_due_label, Formatters.currency(invoice.outstandingAmount)),
                                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                        color = MaterialTheme.colorScheme.error,
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                }
                            }
                        }
                    }
                }
                if (state.purchaseInvoicesHasMore) {
                    item("load_more_invoices") {
                        OutlinedButton(
                            onClick = onLoadMore,
                            enabled = !state.isLoadingPurchaseInvoices,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp)
                                .padding(vertical = 8.dp),
                        ) {
                            Text(stringResource(R.string.action_load_more))
                        }
                    }
                }
                item("invoices_spacer") { Spacer(Modifier.height(96.dp)) }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun PurchaseInvoiceFormDialog(
    draft: PurchaseInvoiceFormDraft,
    isOnline: Boolean,
    isOwner: Boolean,
    suppliers: List<SupplierDto>,
    paymentAccounts: List<FinancialAccountDto>,
    approvedApprovals: List<ApprovalRequestDto>,
    branchId: String?,
    pickerQuery: String,
    pickerResults: List<PickerProductItem>,
    isSearchingProducts: Boolean,
    isSyncingProducts: Boolean,
    onSyncProducts: () -> Unit,
    onPickerQueryChanged: (String) -> Unit,
    onUpdate: ((PurchaseInvoiceFormDraft) -> PurchaseInvoiceFormDraft) -> Unit,
    onAddLine: () -> Unit,
    onRemoveLine: (String) -> Unit,
    onUpdateLine: (String, (PurchaseInvoiceLineDraft) -> PurchaseInvoiceLineDraft) -> Unit,
    onSelectProductForLine: (String, PickerProductItem) -> Unit,
    onStartNewProductForLine: (String, String) -> Unit = { _, _ -> },
    onPurchaseBarcodeScanned: (String) -> Unit = {},
    isLookingUpBarcode: Boolean = false,
    hsnQuery: String = "",
    hsnResults: List<HsnReferenceItem> = emptyList(),
    isSearchingHsn: Boolean = false,
    onSearchHsn: (String) -> Unit = {},
    onScanBoxLabel: (String) -> Unit = {},
    onPickAttachment: () -> Unit,
    onCaptureAttachment: () -> Unit,
    onRequestApproval: () -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    var supplierExpanded by remember { mutableStateOf(false) }
    var activePickerLineId by remember { mutableStateOf<String?>(null) }
    var activeHsnLineId by remember { mutableStateOf<String?>(null) }
    var showBarcodeScanner by remember { mutableStateOf(false) }
    var keepScanning by remember { mutableStateOf(false) }

    HardwareScannerBroadcastEffect(enabled = !draft.isSubmitting && !draft.isRequestingApproval && !draft.hasUnresolvedAttempt) { scanned ->
        onPurchaseBarcodeScanned(scanned)
    }

    val preview = draft.preview
    val amountPaidVal = draft.amountPaidText.trim().toBigDecimalOrNull() ?: BigDecimal.ZERO
    val hasUpfrontPayment = amountPaidVal > BigDecimal.ZERO
    val busy = draft.isSubmitting || draft.isRequestingApproval
    val inputsEnabled = !busy && !draft.hasUnresolvedAttempt
    val compatibleAccounts = remember(paymentAccounts, draft.paymentMode, branchId) {
        paymentAccounts.filter { SupplierPaymentModes.isAccountCompatible(it, draft.paymentMode, branchId) }
    }

    val sheetState = rememberGuardedModalSheetState(isBusy = busy)
    ModalBottomSheet(
        onDismissRequest = { if (!busy) onDismiss() },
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
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(R.string.suppliers_new_purchase),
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
                if (!isOnline) {
                    Surface(
                        shape = MaterialTheme.shapes.medium,
                        color = MaterialTheme.colorScheme.errorContainer,
                        contentColor = MaterialTheme.colorScheme.onErrorContainer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(
                            text = stringResource(R.string.suppliers_online_only_purchase),
                            style = MaterialTheme.typography.bodySmall,
                            modifier = Modifier.padding(10.dp),
                        )
                    }
                }
                if (draft.error != null) {
                    ApiErrorBanner(error = draft.error, screenContext = "Purchase Invoice")
                }

                // Header: Supplier
                ExposedDropdownMenuBox(
                    expanded = supplierExpanded && inputsEnabled,
                    onExpandedChange = { if (inputsEnabled) supplierExpanded = !supplierExpanded },
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    val supplierLabel = suppliers.find { it.id == draft.supplierId }?.name
                        ?: stringResource(R.string.suppliers_walk_in_supplier)
                    OutlinedTextField(
                        value = supplierLabel,
                        onValueChange = {},
                        readOnly = true,
                        enabled = inputsEnabled,
                        label = { Text(stringResource(R.string.suppliers_supplier_label)) },
                        trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = supplierExpanded) },
                        modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
                    )
                    ExposedDropdownMenu(
                        expanded = supplierExpanded && inputsEnabled,
                        onDismissRequest = { supplierExpanded = false },
                    ) {
                        DropdownMenuItem(
                            text = { Text(stringResource(R.string.suppliers_walk_in_supplier)) },
                            onClick = {
                                onUpdate { it.copy(supplierId = null) }
                                supplierExpanded = false
                            },
                        )
                        suppliers.forEach { supplier ->
                            DropdownMenuItem(
                                text = { Text(supplier.name) },
                                onClick = {
                                    onUpdate {
                                        it.copy(
                                            supplierId = supplier.id,
                                            supplierName = supplier.name,
                                            supplierPhone = supplier.phone.orEmpty(),
                                            supplierAddress = supplier.address.orEmpty(),
                                        )
                                    }
                                    supplierExpanded = false
                                },
                            )
                        }
                    }
                }

                if (draft.supplierId == null) {
                    OutlinedTextField(
                        value = draft.supplierName,
                        onValueChange = { v -> onUpdate { it.copy(supplierName = v) } },
                        label = { Text(stringResource(R.string.suppliers_seller_name_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }

                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    PurchaseDocumentClassifications.all.forEach { cls ->
                        FilterChip(
                            selected = draft.documentClassification == cls,
                            enabled = inputsEnabled,
                            onClick = { onUpdate { it.copy(documentClassification = cls) } },
                            label = { Text(cls) },
                        )
                    }
                }

                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(
                        value = draft.supplierInvoiceNo,
                        onValueChange = { v ->
                            onUpdate {
                                it.copy(
                                    supplierInvoiceNo = v,
                                    duplicateDetected = false,
                                )
                            }
                        },
                        label = { Text(stringResource(R.string.suppliers_invoice_no_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = draft.purchaseDate,
                        onValueChange = { v -> onUpdate { it.copy(purchaseDate = v) } },
                        label = { Text(stringResource(R.string.suppliers_date_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        modifier = Modifier.weight(1f),
                    )
                }

                if (draft.duplicateDetected) {
                    Surface(
                        shape = MaterialTheme.shapes.medium,
                        color = MaterialTheme.colorScheme.tertiaryContainer,
                        contentColor = MaterialTheme.colorScheme.onTertiaryContainer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            Text(
                                text = if (isOwner) {
                                    stringResource(R.string.suppliers_duplicate_override_hint)
                                } else {
                                    stringResource(R.string.suppliers_duplicate_blocked_worker)
                                },
                                style = MaterialTheme.typography.bodySmall,
                            )
                            if (isOwner) {
                                OutlinedTextField(
                                    value = draft.duplicateOverrideReason,
                                    onValueChange = { v -> onUpdate { it.copy(duplicateOverrideReason = v) } },
                                    label = { Text(stringResource(R.string.suppliers_duplicate_override_label)) },
                                    enabled = inputsEnabled,
                                    modifier = Modifier.fillMaxWidth(),
                                )
                            }
                        }
                    }
                }

                HorizontalDivider()
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        stringResource(R.string.suppliers_invoice_lines_heading),
                        style = MaterialTheme.typography.labelLarge,
                    )
                    IconButton(onClick = onSyncProducts, enabled = !isSyncingProducts && inputsEnabled) {
                        Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }

                draft.lines.forEachIndexed { idx, line ->
                    val linePreview = preview?.lines?.getOrNull(idx)
                    PurchaseInvoiceLineCard(
                        index = idx,
                        line = line,
                        preview = linePreview,
                        enabled = inputsEnabled,
                        canRemove = draft.lines.size > 1,
                        onOpenPicker = {
                            onPickerQueryChanged("")
                            activePickerLineId = line.localId
                        },
                        onToggleNewProduct = { isNew ->
                            if (isNew) {
                                onStartNewProductForLine(line.localId, "")
                            } else {
                                onUpdateLine(line.localId) {
                                    it.copy(
                                        isNewProduct = false,
                                        lookupSource = null,
                                        lookupVerified = null,
                                        lookupManufacturer = null,
                                        hsnSuggested = false,
                                        lookupNote = null,
                                    )
                                }
                            }
                        },
                        onOpenHsnPicker = {
                            onSearchHsn(line.hsnCode.ifBlank { line.newProductName })
                            activeHsnLineId = line.localId
                        },
                        onScanBoxLabel = { onScanBoxLabel(line.localId) },
                        onRemove = { onRemoveLine(line.localId) },
                        onUpdate = { transform -> onUpdateLine(line.localId, transform) },
                    )
                }

                if (isLookingUpBarcode) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        MuhaasibLoadingIndicator(size = 18.dp)
                        Text(
                            text = stringResource(R.string.suppliers_scan_barcode),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    OutlinedButton(
                        onClick = onAddLine,
                        enabled = inputsEnabled,
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_add_line), maxLines = 1)
                    }
                    OutlinedButton(
                        onClick = { showBarcodeScanner = true },
                        enabled = inputsEnabled && !isLookingUpBarcode,
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Default.QrCodeScanner, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_scan_barcode), maxLines = 1)
                    }
                }
                FilterChip(
                    selected = keepScanning,
                    enabled = inputsEnabled,
                    onClick = { keepScanning = !keepScanning },
                    label = { Text(stringResource(R.string.suppliers_scan_continuous)) },
                )

                HorizontalDivider()
                Text(stringResource(R.string.suppliers_landed_cost_heading), style = MaterialTheme.typography.labelLarge)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(
                        value = draft.freightText,
                        onValueChange = { v -> onUpdate { it.copy(freightText = v) } },
                        label = { Text(stringResource(R.string.suppliers_freight_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = draft.purchaseDiscountText,
                        onValueChange = { v -> onUpdate { it.copy(purchaseDiscountText = v) } },
                        label = { Text(stringResource(R.string.suppliers_discount_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(
                        value = draft.nonCreditableTaxText,
                        onValueChange = { v -> onUpdate { it.copy(nonCreditableTaxText = v) } },
                        label = { Text(stringResource(R.string.suppliers_tax_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = draft.otherAdjustmentsText,
                        onValueChange = { v -> onUpdate { it.copy(otherAdjustmentsText = v) } },
                        label = { Text(stringResource(R.string.suppliers_adjustments_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        modifier = Modifier.weight(1f),
                    )
                }

                OutlinedTextField(
                    value = draft.printedBillTotalText,
                    onValueChange = { v -> onUpdate { it.copy(printedBillTotalText = v) } },
                    label = { Text(stringResource(R.string.suppliers_printed_bill_total_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.fillMaxWidth(),
                )

                HorizontalDivider()
                Text(stringResource(R.string.suppliers_payment_section_heading), style = MaterialTheme.typography.labelLarge)
                OutlinedTextField(
                    value = draft.amountPaidText,
                    onValueChange = { v -> onUpdate { it.copy(amountPaidText = v) } },
                    label = { Text(stringResource(R.string.suppliers_amount_paid_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.fillMaxWidth(),
                )

                if (hasUpfrontPayment) {
                    Row(
                        modifier = Modifier.horizontalScroll(rememberScrollState()),
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        SupplierPaymentModes.paidModes.forEach { mode ->
                            FilterChip(
                                selected = draft.paymentMode == mode,
                                enabled = inputsEnabled,
                                onClick = { onUpdate { it.copy(paymentMode = mode, paymentAccountId = null) } },
                                label = { Text(mode) },
                            )
                        }
                    }
                    if (compatibleAccounts.isNotEmpty()) {
                        PurchasePaymentAccountDropdown(
                            accounts = compatibleAccounts,
                            selectedId = draft.paymentAccountId,
                            enabled = inputsEnabled,
                            onSelect = { id -> onUpdate { it.copy(paymentAccountId = id) } },
                        )
                    }
                    if (approvedApprovals.isNotEmpty()) {
                        PurchaseApprovalDropdown(
                            approvals = approvedApprovals,
                            selectedId = draft.approvalRequestId,
                            enabled = inputsEnabled,
                            onSelect = { id -> onUpdate { it.copy(approvalRequestId = id) } },
                        )
                    }
                    if (draft.needsOwnerApproval) {
                        OutlinedTextField(
                            value = draft.approvalReason,
                            onValueChange = { v -> onUpdate { it.copy(approvalReason = v) } },
                            label = { Text(stringResource(R.string.suppliers_approval_reason_label)) },
                            enabled = inputsEnabled,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        OutlinedButton(
                            onClick = onRequestApproval,
                            enabled = !busy && !draft.hasUnresolvedAttempt && isOnline,
                            modifier = Modifier.fillMaxWidth(),
                        ) { Text(stringResource(R.string.suppliers_request_approval)) }
                    }
                }

                if (preview != null) {
                    Surface(
                        shape = MaterialTheme.shapes.medium,
                        color = MaterialTheme.colorScheme.secondaryContainer,
                        contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            Text(
                                text = stringResource(R.string.suppliers_preview_heading),
                                style = MaterialTheme.typography.labelMedium,
                                fontWeight = FontWeight.SemiBold,
                            )
                            Text(
                                text = stringResource(R.string.suppliers_subtotal_label, Formatters.currency(preview.subtotal)),
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Text(
                                text = stringResource(R.string.suppliers_itc_tax_label, Formatters.currency(preview.creditableTaxTotal)),
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Text(
                                text = stringResource(R.string.suppliers_non_creditable_tax_total_label, Formatters.currency(preview.nonCreditableTaxTotal)),
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Text(
                                text = stringResource(R.string.suppliers_landed_cost_total_label, Formatters.currency(preview.totalLandedCost)),
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Text(
                                text = stringResource(R.string.suppliers_grand_total_label, Formatters.currency(preview.totalAmount)),
                                fontWeight = FontWeight.SemiBold,
                            )
                            preview.roundOffVariance?.let { diff ->
                                Text(
                                    text = stringResource(R.string.suppliers_round_off_label, Formatters.currency(diff)),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = if (diff.compareTo(BigDecimal.ZERO) == 0) {
                                        MaterialTheme.colorScheme.onSecondaryContainer
                                    } else {
                                        MaterialTheme.colorScheme.error
                                    },
                                )
                            }
                            Text(
                                text = stringResource(R.string.suppliers_paid_label, Formatters.currency(preview.amountPaid)),
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Text(
                                text = stringResource(R.string.suppliers_due_label, Formatters.currency(preview.outstandingAmount)),
                                style = MaterialTheme.typography.bodySmall,
                                fontWeight = FontWeight.SemiBold,
                            )
                        }
                    }
                }

                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = onPickAttachment, enabled = inputsEnabled, modifier = Modifier.weight(1f)) {
                        Icon(Icons.Default.AttachFile, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_attach_invoice))
                    }
                    OutlinedButton(onClick = onCaptureAttachment, enabled = inputsEnabled, modifier = Modifier.weight(1f)) {
                        Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_capture_invoice))
                    }
                }
                draft.attachment?.let { att ->
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(att.fileName, style = MaterialTheme.typography.bodySmall, modifier = Modifier.weight(1f))
                        IconButton(onClick = { onUpdate { it.copy(attachment = null) } }, enabled = inputsEnabled) {
                            Icon(Icons.Default.Close, contentDescription = stringResource(R.string.action_close))
                        }
                    }
                }
                if (draft.hasUnresolvedAttempt) {
                    TextButton(onClick = onDiscardRetry, enabled = !busy) {
                        Text(stringResource(R.string.suppliers_discard_retry))
                    }
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss, enabled = !busy) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    onClick = onSubmit,
                    enabled = !busy && isOnline,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_save))
                }
            }
        }
    }

    activePickerLineId?.let { lineId ->
        ProductVariantPickerDialog(
            query = pickerQuery,
            results = pickerResults,
            isSearching = isSearchingProducts,
            onQueryChanged = onPickerQueryChanged,
            onSelect = { item ->
                onSelectProductForLine(lineId, item)
                activePickerLineId = null
            },
            onCreateNewProduct = { name ->
                onStartNewProductForLine(lineId, name)
                activePickerLineId = null
            },
            onDismiss = { activePickerLineId = null },
        )
    }

    activeHsnLineId?.let { lineId ->
        HsnPickerDialog(
            query = hsnQuery,
            results = hsnResults,
            isSearching = isSearchingHsn,
            onQueryChanged = onSearchHsn,
            onSelect = { item ->
                onUpdateLine(lineId) { line ->
                    line.copy(
                        hsnCode = item.hsnCode.orEmpty(),
                        gstRateText = item.defaultGstRate?.stripTrailingZeros()?.toPlainString() ?: line.gstRateText,
                        hsnSuggested = false,
                    )
                }
                activeHsnLineId = null
            },
            onDismiss = { activeHsnLineId = null },
        )
    }

    if (showBarcodeScanner) {
        BarcodeScannerDialog(
            onBarcodeDetected = { code ->
                if (!keepScanning) showBarcodeScanner = false
                onPurchaseBarcodeScanned(code)
            },
            onDismiss = { showBarcodeScanner = false },
        )
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun PurchaseInvoiceLineCard(
    index: Int,
    line: PurchaseInvoiceLineDraft,
    preview: AllocatedInvoiceLinePreview?,
    enabled: Boolean,
    canRemove: Boolean,
    onOpenPicker: () -> Unit,
    onToggleNewProduct: (Boolean) -> Unit,
    onOpenHsnPicker: () -> Unit,
    onScanBoxLabel: () -> Unit,
    onRemove: () -> Unit,
    onUpdate: ((PurchaseInvoiceLineDraft) -> PurchaseInvoiceLineDraft) -> Unit,
) {
    val context = LocalContext.current
    Surface(
        shape = MaterialTheme.shapes.medium,
        color = MaterialTheme.colorScheme.surfaceContainer,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = stringResource(R.string.suppliers_line_number, index + 1),
                    style = MaterialTheme.typography.labelLarge,
                    fontWeight = FontWeight.SemiBold,
                )
                Row(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    FilterChip(
                        selected = line.isNewProduct,
                        enabled = enabled,
                        onClick = { onToggleNewProduct(!line.isNewProduct) },
                        label = { Text(stringResource(R.string.suppliers_new_product_toggle)) },
                    )
                    if (canRemove) {
                        IconButton(onClick = onRemove, enabled = enabled) {
                            Icon(Icons.Default.Delete, contentDescription = stringResource(R.string.action_delete))
                        }
                    }
                }
            }

            if (line.isNewProduct) {
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    StatusPill(
                        text = stringResource(R.string.suppliers_auto_created_badge),
                        tone = StatusTone.INFO,
                    )
                    line.lookupSource?.let { src ->
                        val verifiedSuffix = when (line.lookupVerified) {
                            true -> " ✓"
                            false -> " (unverified)"
                            null -> ""
                        }
                        StatusPill(
                            text = stringResource(R.string.suppliers_lookup_source_badge, src) + verifiedSuffix,
                            tone = if (line.lookupVerified == true) StatusTone.SUCCESS else StatusTone.WARNING,
                        )
                    }
                }
                if (line.lookupNote != null) {
                    Text(
                        text = if (line.lookupNote == "not_found") {
                            stringResource(R.string.suppliers_barcode_not_found_note)
                        } else {
                            line.lookupNote
                        },
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                OutlinedTextField(
                    value = line.newProductName,
                    onValueChange = { v -> onUpdate { it.copy(newProductName = v) } },
                    label = { Text(stringResource(R.string.suppliers_new_product_name_label)) },
                    singleLine = true,
                    enabled = enabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    OutlinedTextField(
                        value = line.newProductCategory,
                        onValueChange = { v -> onUpdate { it.copy(newProductCategory = v) } },
                        label = { Text(stringResource(R.string.suppliers_new_product_category_label)) },
                        singleLine = true,
                        enabled = enabled,
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = line.barcode,
                        onValueChange = { v -> onUpdate { it.copy(barcode = v) } },
                        label = { Text(stringResource(R.string.suppliers_new_product_barcode_label)) },
                        singleLine = true,
                        enabled = enabled,
                        modifier = Modifier.weight(1f),
                    )
                }
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    OutlinedTextField(
                        value = line.sellPriceText,
                        onValueChange = { v -> onUpdate { it.copy(sellPriceText = v) } },
                        label = { Text(stringResource(R.string.suppliers_new_product_sell_price_label)) },
                        singleLine = true,
                        enabled = enabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = line.mrpText,
                        onValueChange = { v -> onUpdate { it.copy(mrpText = v) } },
                        label = { Text(stringResource(R.string.suppliers_new_product_mrp_label)) },
                        singleLine = true,
                        enabled = enabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = line.exchangePriceText,
                        onValueChange = { v -> onUpdate { it.copy(exchangePriceText = v) } },
                        label = { Text(stringResource(R.string.suppliers_new_product_exchange_price_label)) },
                        singleLine = true,
                        enabled = enabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                }
                val copiedToastTemplate = stringResource(
                    R.string.suppliers_smart_consumer_copied,
                    line.barcode.trim(),
                )
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    OutlinedButton(
                        onClick = {
                            val code = line.barcode.trim()
                            if (code.isNotEmpty()) {
                                val cm = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
                                cm?.setPrimaryClip(ClipData.newPlainText("barcode", code))
                                Toast.makeText(context, copiedToastTemplate, Toast.LENGTH_SHORT).show()
                            }
                            runCatching {
                                val intent = Intent(Intent.ACTION_VIEW, Uri.parse("https://smartconsumer.org.in"))
                                context.startActivity(intent)
                            }
                        },
                        enabled = enabled,
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Default.OpenInBrowser, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_open_smart_consumer), maxLines = 1)
                    }
                    OutlinedButton(
                        onClick = onScanBoxLabel,
                        enabled = enabled,
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Default.DocumentScanner, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_scan_box_label), maxLines = 1)
                    }
                }
            } else {
                OutlinedButton(
                    onClick = onOpenPicker,
                    enabled = enabled,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Icon(Icons.Default.Search, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(
                        text = if (line.productName.isNotBlank()) {
                            if (!line.variantName.isNullOrBlank()) "${line.productName} (${line.variantName})" else line.productName
                        } else {
                            stringResource(R.string.suppliers_pick_product)
                        },
                        modifier = Modifier.weight(1f),
                    )
                }
            }

            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                OutlinedTextField(
                    value = line.qtyText,
                    onValueChange = { v -> onUpdate { it.copy(qtyText = v) } },
                    label = { Text(stringResource(R.string.suppliers_qty_label)) },
                    singleLine = true,
                    enabled = enabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.weight(1f),
                )
                OutlinedTextField(
                    value = line.unit,
                    onValueChange = { v -> onUpdate { it.copy(unit = v) } },
                    label = { Text(stringResource(R.string.suppliers_unit_label)) },
                    singleLine = true,
                    enabled = enabled,
                    modifier = Modifier.weight(0.7f),
                )
                OutlinedTextField(
                    value = line.purchaseRateText,
                    onValueChange = { v -> onUpdate { it.copy(purchaseRateText = v) } },
                    label = { Text(stringResource(R.string.suppliers_rate_label)) },
                    singleLine = true,
                    enabled = enabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.weight(1f),
                )
            }

            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                OutlinedTextField(
                    value = line.lineDiscountText,
                    onValueChange = { v -> onUpdate { it.copy(lineDiscountText = v) } },
                    label = { Text(stringResource(R.string.suppliers_line_discount_label)) },
                    singleLine = true,
                    enabled = enabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.weight(1f),
                )
                OutlinedTextField(
                    value = line.hsnCode,
                    onValueChange = { v -> onUpdate { it.copy(hsnCode = v, hsnSuggested = false) } },
                    label = { Text(stringResource(R.string.suppliers_hsn_label)) },
                    supportingText = if (line.hsnSuggested) {
                        { Text(stringResource(R.string.suppliers_hsn_suggested_hint)) }
                    } else {
                        null
                    },
                    trailingIcon = {
                        TextButton(onClick = onOpenHsnPicker, enabled = enabled) {
                            Text(stringResource(R.string.suppliers_hsn_search_action))
                        }
                    },
                    singleLine = true,
                    enabled = enabled,
                    modifier = Modifier.weight(1.2f),
                )
                OutlinedTextField(
                    value = line.gstRateText,
                    onValueChange = { v -> onUpdate { it.copy(gstRateText = v) } },
                    label = { Text(stringResource(R.string.suppliers_gst_rate_label)) },
                    singleLine = true,
                    enabled = enabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.weight(0.8f),
                )
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = if (line.isTaxCreditable) {
                        stringResource(R.string.suppliers_tax_creditable)
                    } else {
                        stringResource(R.string.suppliers_tax_non_creditable)
                    },
                    style = MaterialTheme.typography.bodySmall,
                    modifier = Modifier.weight(1f),
                )
                Switch(
                    checked = line.isTaxCreditable,
                    enabled = enabled,
                    onCheckedChange = { checked -> onUpdate { it.copy(isTaxCreditable = checked) } },
                )
            }

            OutlinedTextField(
                value = line.imeisText,
                onValueChange = { v -> onUpdate { it.copy(imeisText = v) } },
                label = { Text(stringResource(R.string.suppliers_imeis_label)) },
                enabled = enabled,
                modifier = Modifier.fillMaxWidth(),
            )

            if (preview != null) {
                Text(
                    text = "${stringResource(R.string.suppliers_line_subtotal_label, Formatters.currency(preview.lineSubtotal))} • ${
                        stringResource(R.string.suppliers_line_allocated_cost_label, Formatters.currency(preview.totalLandedCost))
                    } • ${stringResource(R.string.suppliers_unit_cost_label, Formatters.currency(preview.recognizedUnitCost))}",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ProductVariantPickerDialog(
    query: String,
    results: List<PickerProductItem>,
    isSearching: Boolean,
    onQueryChanged: (String) -> Unit,
    onSelect: (PickerProductItem) -> Unit,
    onCreateNewProduct: (String) -> Unit,
    onDismiss: () -> Unit,
) {
    val sheetState = rememberGuardedModalSheetState(isBusy = false)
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
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(R.string.suppliers_pick_product),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            OutlinedTextField(
                value = query,
                onValueChange = onQueryChanged,
                label = { Text(stringResource(R.string.suppliers_search_product_hint)) },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                singleLine = true,
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier.fillMaxWidth(),
            )
            if (isSearching) {
                MuhaasibLoadingIndicator(size = 24.dp)
            }
            if (query.trim().isNotEmpty()) {
                OutlinedButton(
                    onClick = { onCreateNewProduct(query.trim()) },
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(stringResource(R.string.suppliers_create_new_product_named, query.trim()))
                }
            }
            if (!isSearching && results.isEmpty()) {
                Text(
                    stringResource(R.string.suppliers_no_matching_products),
                    style = MaterialTheme.typography.bodySmall,
                )
            } else {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .weight(1f, fill = false)
                        .verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    results.forEach { item ->
                        Surface(
                            shape = MaterialTheme.shapes.medium,
                            color = MaterialTheme.colorScheme.surfaceContainer,
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(MaterialTheme.shapes.medium)
                                .clickable { onSelect(item) },
                        ) {
                            Column(modifier = Modifier.padding(12.dp)) {
                                Text(
                                    text = if (!item.variantName.isNullOrBlank()) {
                                        "${item.productName} (${item.variantName})"
                                    } else {
                                        item.productName
                                    },
                                    style = MaterialTheme.typography.bodyMedium,
                                    fontWeight = FontWeight.Medium,
                                )
                                val meta = buildList {
                                    if (!item.sku.isNullOrBlank()) add("SKU: ${item.sku}")
                                    if (!item.hsnCode.isNullOrBlank()) add("HSN: ${item.hsnCode}")
                                    add("GST: ${item.gstRate.stripTrailingZeros().toPlainString()}%")
                                    add(Formatters.currency(item.purchasePrice))
                                }.joinToString(" • ")
                                Text(meta, style = MaterialTheme.typography.bodySmall.withTabularNumerals())
                            }
                        }
                    }
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.End,
            ) {
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun HsnPickerDialog(
    query: String,
    results: List<HsnReferenceItem>,
    isSearching: Boolean,
    onQueryChanged: (String) -> Unit,
    onSelect: (HsnReferenceItem) -> Unit,
    onDismiss: () -> Unit,
) {
    val sheetState = rememberGuardedModalSheetState(isBusy = false)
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
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(R.string.suppliers_hsn_picker_title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            OutlinedTextField(
                value = query,
                onValueChange = onQueryChanged,
                label = { Text(stringResource(R.string.suppliers_hsn_search_hint)) },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                singleLine = true,
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier.fillMaxWidth(),
            )
            if (isSearching) {
                MuhaasibLoadingIndicator(size = 24.dp)
            }
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                results.forEach { item ->
                    Surface(
                        shape = MaterialTheme.shapes.medium,
                        color = MaterialTheme.colorScheme.surfaceContainer,
                        modifier = Modifier
                            .fillMaxWidth()
                            .clip(MaterialTheme.shapes.medium)
                            .clickable { onSelect(item) },
                    ) {
                        Column(modifier = Modifier.padding(12.dp)) {
                            val gst = item.defaultGstRate?.stripTrailingZeros()?.toPlainString()
                            Text(
                                text = listOfNotNull(item.hsnCode, gst?.let { "GST $it%" }, item.source).joinToString(" · "),
                                style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                                fontWeight = FontWeight.SemiBold,
                            )
                            item.description?.takeIf { it.isNotBlank() }?.let {
                                Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                    }
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.End,
            ) {
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun PurchaseInvoiceDetailDialog(
    invoice: PurchaseInvoiceDetailDto,
    attachments: List<DocumentAttachmentDto>,
    isLoadingAttachments: Boolean,
    isUploading: Boolean,
    hasFailedUpload: Boolean,
    error: ApiError?,
    onPickAttachment: () -> Unit,
    onCaptureAttachment: () -> Unit,
    onRetryUpload: () -> Unit,
    onOpenReclassify: () -> Unit,
    onDismissError: () -> Unit,
    onClose: () -> Unit,
) {
    val title = invoice.supplierInvoiceNo?.takeIf { it.isNotBlank() }
        ?.let { stringResource(R.string.suppliers_invoice_detail_title, it) }
        ?: stringResource(R.string.suppliers_invoice_unbilled_title)

    val sheetState = rememberGuardedModalSheetState(isBusy = isUploading)
    ModalBottomSheet(
        onDismissRequest = { if (!isUploading) onClose() },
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
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = title,
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(
                        error = error,
                        actionLabel = if (hasFailedUpload) stringResource(R.string.action_retry) else null,
                        onAction = if (hasFailedUpload) onRetryUpload else null,
                        onDismiss = onDismissError,
                        screenContext = "Purchase Invoice Detail",
                    )
                }
                Text(
                    text = "${invoice.purchaseDate} • ${invoice.documentClassification} • FY ${invoice.financialYear}",
                    fontWeight = FontWeight.SemiBold,
                )
                invoice.supplierName?.takeIf { it.isNotBlank() }?.let { Text(it, style = MaterialTheme.typography.bodySmall) }
                if (!invoice.duplicateOverrideReason.isNullOrBlank()) {
                    Text(
                        text = "${stringResource(R.string.suppliers_duplicate_overridden_badge)}: ${invoice.duplicateOverrideReason}",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.tertiary,
                    )
                }
                HorizontalDivider()
                Text(stringResource(R.string.suppliers_invoice_lines_heading), style = MaterialTheme.typography.labelLarge)
                invoice.lines.forEach { line ->
                    Surface(
                        shape = MaterialTheme.shapes.medium,
                        color = MaterialTheme.colorScheme.surfaceContainer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            val name = line.productName ?: line.productId.take(8)
                            val label = if (!line.variantName.isNullOrBlank()) "$name (${line.variantName})" else name
                            Text("#${line.lineNumber} $label", fontWeight = FontWeight.Medium)
                            Text(
                                text = "Qty ${line.qty.stripTrailingZeros().toPlainString()} × ${Formatters.currency(line.purchaseRate)}" +
                                    if (line.lineDiscount > BigDecimal.ZERO) " − ${Formatters.currency(line.lineDiscount)}" else "",
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Text(
                                text = "${stringResource(R.string.suppliers_line_allocated_cost_label, Formatters.currency(line.totalLandedCost))} • ${
                                    stringResource(R.string.suppliers_unit_cost_label, Formatters.currency(line.recognizedUnitCost))
                                }",
                                style = MaterialTheme.typography.bodySmall,
                            )
                            if (line.gstRate > BigDecimal.ZERO) {
                                Text(
                                    text = "GST ${line.gstRate.stripTrailingZeros().toPlainString()}% (${
                                        if (line.isTaxCreditable) "ITC" else "Non-creditable"
                                    }) • ${stringResource(R.string.suppliers_gst_split_label, Formatters.currency(line.cgst), Formatters.currency(line.sgst), Formatters.currency(line.igst))}",
                                    style = MaterialTheme.typography.bodySmall,
                                )
                            }
                        }
                    }
                }
                HorizontalDivider()
                Text(stringResource(R.string.suppliers_subtotal_label, Formatters.currency(invoice.subtotal)), style = MaterialTheme.typography.bodySmall)
                Text(stringResource(R.string.suppliers_itc_tax_label, Formatters.currency(invoice.creditableTaxTotal)), style = MaterialTheme.typography.bodySmall)
                Text(stringResource(R.string.suppliers_non_creditable_tax_total_label, Formatters.currency(invoice.nonCreditableTaxTotal)), style = MaterialTheme.typography.bodySmall)
                Text(
                    text = "Freight: ${Formatters.currency(invoice.freight)} • Disc: ${Formatters.currency(invoice.purchaseDiscount)} • Adj: ${Formatters.currency(invoice.otherAdjustments)}",
                    style = MaterialTheme.typography.bodySmall,
                )
                Text(stringResource(R.string.suppliers_landed_cost_total_label, Formatters.currency(invoice.totalLandedCost)), style = MaterialTheme.typography.bodySmall)
                Text(stringResource(R.string.suppliers_grand_total_label, Formatters.currency(invoice.totalAmount)), fontWeight = FontWeight.SemiBold)
                invoice.printedBillTotal?.let { pb ->
                    Text(
                        text = "${stringResource(R.string.suppliers_printed_bill_total_label)}: ${Formatters.currency(pb)} (${
                            stringResource(R.string.suppliers_round_off_label, Formatters.currency(invoice.roundOffVariance ?: BigDecimal.ZERO))
                        })",
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
                Text("Paid: ${Formatters.currency(invoice.amountPaid)} (${invoice.paymentMode})", style = MaterialTheme.typography.bodySmall)
                Text(stringResource(R.string.suppliers_due_label, Formatters.currency(invoice.outstandingAmount)), style = MaterialTheme.typography.bodySmall)
                if (!invoice.supplierPaymentApprovalRequestId.isNullOrBlank()) {
                    Text(
                        text = stringResource(R.string.suppliers_approval_linked, invoice.supplierPaymentApprovalRequestId.take(8)),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }
                if (invoice.documentClassification == PurchaseDocumentClassifications.UNBILLED) {
                    Button(onClick = onOpenReclassify, modifier = Modifier.fillMaxWidth()) {
                        Text(stringResource(R.string.suppliers_reclassify_to_invoiced))
                    }
                }
                HorizontalDivider()
                Text(stringResource(R.string.suppliers_attachments_heading), style = MaterialTheme.typography.labelLarge)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = onPickAttachment, enabled = !isUploading, modifier = Modifier.weight(1f)) {
                        Icon(Icons.Default.AttachFile, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_attach_invoice))
                    }
                    OutlinedButton(onClick = onCaptureAttachment, enabled = !isUploading, modifier = Modifier.weight(1f)) {
                        Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_capture_invoice))
                    }
                }
                if (isLoadingAttachments || isUploading) {
                    MuhaasibLoadingIndicator(size = 22.dp)
                }
                attachments.forEach { att ->
                    Text(
                        text = "• ${att.originalFileName ?: att.id.orEmpty()}",
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.End,
            ) {
                TextButton(onClick = onClose, enabled = !isUploading) { Text(stringResource(R.string.action_close)) }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun ReclassifyPurchaseInvoiceDialog(
    draft: ReclassifyPurchaseInvoiceDraft,
    isOwner: Boolean,
    onUpdate: ((ReclassifyPurchaseInvoiceDraft) -> ReclassifyPurchaseInvoiceDraft) -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val inputsEnabled = !draft.isSubmitting && !draft.hasUnresolvedAttempt
    val sheetState = rememberGuardedModalSheetState(isBusy = draft.isSubmitting)
    ModalBottomSheet(
        onDismissRequest = { if (!draft.isSubmitting) onDismiss() },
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
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(R.string.suppliers_reclassify_to_invoiced),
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
                if (draft.error != null) {
                    ApiErrorBanner(error = draft.error, screenContext = "Reclassify Invoice")
                }
                OutlinedTextField(
                    value = draft.supplierInvoiceNo,
                    onValueChange = { v -> onUpdate { it.copy(supplierInvoiceNo = v, duplicateDetected = false) } },
                    label = { Text(stringResource(R.string.suppliers_invoice_no_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = { v -> onUpdate { it.copy(reason = v) } },
                    label = { Text(stringResource(R.string.suppliers_reason_label)) },
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (draft.duplicateDetected) {
                    Text(
                        text = if (isOwner) {
                            stringResource(R.string.suppliers_duplicate_override_hint)
                        } else {
                            stringResource(R.string.suppliers_duplicate_blocked_worker)
                        },
                        style = MaterialTheme.typography.bodySmall,
                    )
                    if (isOwner) {
                        OutlinedTextField(
                            value = draft.duplicateOverrideReason,
                            onValueChange = { v -> onUpdate { it.copy(duplicateOverrideReason = v) } },
                            label = { Text(stringResource(R.string.suppliers_duplicate_override_label)) },
                            enabled = inputsEnabled,
                            modifier = Modifier.fillMaxWidth(),
                        )
                    }
                }
                if (draft.hasUnresolvedAttempt) {
                    TextButton(onClick = onDiscardRetry, enabled = !draft.isSubmitting) {
                        Text(stringResource(R.string.suppliers_discard_retry))
                    }
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss, enabled = !draft.isSubmitting) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    onClick = onSubmit,
                    enabled = !draft.isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_save))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun PurchasePaymentAccountDropdown(
    accounts: List<FinancialAccountDto>,
    selectedId: String?,
    enabled: Boolean = true,
    onSelect: (String?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedName = accounts.find { it.id == selectedId }?.name
        ?: stringResource(R.string.suppliers_payment_account_auto)
    ExposedDropdownMenuBox(
        expanded = expanded && enabled,
        onExpandedChange = { if (enabled) expanded = !expanded },
    ) {
        OutlinedTextField(
            value = selectedName,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.suppliers_payment_account_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded) },
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(
            expanded = expanded && enabled,
            onDismissRequest = { expanded = false },
        ) {
            DropdownMenuItem(
                text = { Text(stringResource(R.string.suppliers_payment_account_auto)) },
                onClick = {
                    onSelect(null)
                    expanded = false
                },
            )
            accounts.forEach { account ->
                DropdownMenuItem(
                    text = { Text(account.name ?: account.code.orEmpty()) },
                    onClick = {
                        onSelect(account.id)
                        expanded = false
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun PurchaseApprovalDropdown(
    approvals: List<ApprovalRequestDto>,
    selectedId: String?,
    enabled: Boolean = true,
    onSelect: (String?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedLabel = approvals.find { it.id == selectedId }?.let { req ->
        "${Formatters.currency(req.requestedValue)} (${req.id?.take(8).orEmpty()})"
    } ?: stringResource(R.string.suppliers_approval_none)
    ExposedDropdownMenuBox(
        expanded = expanded && enabled,
        onExpandedChange = { if (enabled) expanded = !expanded },
    ) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.suppliers_approval_select_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded) },
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(
            expanded = expanded && enabled,
            onDismissRequest = { expanded = false },
        ) {
            DropdownMenuItem(
                text = { Text(stringResource(R.string.suppliers_approval_none)) },
                onClick = {
                    onSelect(null)
                    expanded = false
                },
            )
            approvals.forEach { req ->
                DropdownMenuItem(
                    text = { Text("${Formatters.currency(req.requestedValue)} • ${req.requestReason.orEmpty()}") },
                    onClick = {
                        onSelect(req.id)
                        expanded = false
                    },
                )
            }
        }
    }
}
