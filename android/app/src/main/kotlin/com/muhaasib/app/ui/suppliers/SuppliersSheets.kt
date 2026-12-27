package com.muhaasib.app.ui.suppliers

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.AttachFile
import androidx.compose.material.icons.filled.CameraAlt
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Payments
import androidx.compose.material.icons.filled.Refresh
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
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.DocumentAttachmentDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.repository.PurchaseDocumentClassifications
import com.muhaasib.app.data.repository.PurchaseItemDto
import com.muhaasib.app.data.repository.SupplierDto
import com.muhaasib.app.data.repository.SupplierLedgerEntryTypes
import com.muhaasib.app.data.repository.SupplierPaymentModes
import com.muhaasib.app.data.repository.SupplierReturnSettlementTypes
import com.muhaasib.app.data.repository.SupplierTransactionDto
import com.muhaasib.app.data.repository.SupplierTransactionTypes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.util.Locale

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun SupplierFormSheet(
    draft: SupplierFormDraft,
    onUpdate: ((SupplierFormDraft) -> SupplierFormDraft) -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val inputsEnabled = !draft.isSubmitting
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
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                stringResource(
                    if (draft.editingSupplierId == null) R.string.suppliers_add_supplier else R.string.suppliers_edit_supplier,
                ),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (draft.error != null) {
                ApiErrorBanner(error = draft.error, screenContext = "Supplier Form")
            }
            OutlinedTextField(
                value = draft.name,
                onValueChange = { v -> onUpdate { it.copy(name = v) } },
                label = { Text(stringResource(R.string.suppliers_name_label)) },
                singleLine = true,
                enabled = inputsEnabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.phone,
                onValueChange = { v -> onUpdate { it.copy(phone = v) } },
                label = { Text(stringResource(R.string.suppliers_phone_label)) },
                singleLine = true,
                enabled = inputsEnabled,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Phone),
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.brandOrCategory,
                onValueChange = { v -> onUpdate { it.copy(brandOrCategory = v) } },
                label = { Text(stringResource(R.string.suppliers_brand_label)) },
                singleLine = true,
                enabled = inputsEnabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.address,
                onValueChange = { v -> onUpdate { it.copy(address = v) } },
                label = { Text(stringResource(R.string.suppliers_address_label)) },
                enabled = inputsEnabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.notes,
                onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                label = { Text(stringResource(R.string.suppliers_notes_label)) },
                enabled = inputsEnabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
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
internal fun SupplierDetailSheet(
    supplier: SupplierDto,
    state: SuppliersUiState,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onClose: () -> Unit,
    onEdit: () -> Unit,
    onRecordTransaction: () -> Unit,
    onSelectTypeFilter: (String?) -> Unit,
    onLoadMore: () -> Unit,
    onDismissError: () -> Unit,
) {
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    ModalBottomSheet(
        onDismissRequest = onClose,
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
                    supplier.name,
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.weight(1f),
                )
                IconButton(onClick = onEdit, modifier = Modifier.size(48.dp)) {
                    Icon(Icons.Default.Edit, contentDescription = stringResource(R.string.action_edit))
                }
            }
            if (state.supplierDetailError != null) {
                ApiErrorBanner(
                    error = state.supplierDetailError,
                    onDismiss = onDismissError,
                    screenContext = "Supplier Ledger",
                )
            }
            Surface(
                shape = MuhaasibShapeTokens.HeroCard,
                color = MaterialTheme.colorScheme.secondaryContainer,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(modifier = Modifier.padding(16.dp)) {
                    Text(
                        text = stringResource(R.string.suppliers_payable_balance),
                        style = MaterialTheme.typography.labelMedium,
                    )
                    CurrencyText(
                        amount = state.selectedSupplierPayable ?: BigDecimal.ZERO,
                        style = MaterialTheme.typography.headlineSmall,
                    )
                }
            }
            Button(
                onClick = onRecordTransaction,
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(min = 48.dp),
            ) {
                Icon(Icons.Default.Payments, contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(6.dp))
                Text(stringResource(R.string.suppliers_record_transaction))
            }
            Row(
                modifier = Modifier.horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                FilterChip(
                    selected = state.ledgerTypeFilter == null,
                    shape = MuhaasibShapeTokens.Pill,
                    onClick = { onSelectTypeFilter(null) },
                    label = { Text(stringResource(R.string.suppliers_filter_all)) },
                )
                SupplierLedgerEntryTypes.all.forEach { entryType ->
                    FilterChip(
                        selected = state.ledgerTypeFilter == entryType,
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = { onSelectTypeFilter(entryType) },
                        label = { Text(entryType) },
                    )
                }
            }
            HorizontalDivider()
            if (state.isLoadingSupplierDetail && state.selectedSupplierTxns.isEmpty()) {
                MuhaasibLoadingIndicator(modifier = Modifier.align(Alignment.CenterHorizontally))
            } else if (state.selectedSupplierTxns.isEmpty()) {
                Text(
                    text = stringResource(R.string.suppliers_empty_ledger),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            } else {
                state.selectedSupplierTxns.forEach { txn ->
                    SupplierLedgerRow(txn, locale, todayLabel, yesterdayLabel)
                    HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.4f))
                }
                if (state.txnsHasMore) {
                    OutlinedButton(
                        onClick = onLoadMore,
                        enabled = !state.isLoadingSupplierDetail,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp),
                    ) { Text(stringResource(R.string.action_load_more)) }
                }
            }
            TextButton(onClick = onClose, modifier = Modifier.align(Alignment.End)) {
                Text(stringResource(R.string.action_close))
            }
        }
    }
}

@Composable
private fun SupplierLedgerRow(
    txn: SupplierTransactionDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
) {
    val isCredit = txn.credit > BigDecimal.ZERO
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 4.dp),
        verticalArrangement = Arrangement.spacedBy(2.dp),
    ) {
        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Text(txn.type, style = MaterialTheme.typography.labelLarge, fontWeight = FontWeight.SemiBold)
            Text(
                text = (if (isCredit) "+" else "-") + Formatters.currency(txn.amount),
                style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                color = if (isCredit) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.primary,
                fontWeight = FontWeight.SemiBold,
            )
        }
        val dateStr = MuhaasibDateFormatters.friendlyDate(
            isoDate = txn.txnDate,
            locale = locale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
        )
        val meta = listOfNotNull(dateStr, txn.paymentMode, txn.referenceNo)
            .filter { it.isNotBlank() }
            .joinToString(" • ")
        if (meta.isNotEmpty()) {
            Text(meta, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        if (!txn.approvalRequestId.isNullOrBlank()) {
            Text(
                text = stringResource(R.string.suppliers_approval_linked, txn.approvalRequestId.take(8)),
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.primary,
            )
        }
        if (!txn.notes.isNullOrBlank()) {
            Text(txn.notes, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun RecordSupplierTransactionSheet(
    draft: SupplierTransactionDraft,
    paymentAccounts: List<FinancialAccountDto>,
    approvedApprovals: List<ApprovalRequestDto>,
    branchId: String?,
    onUpdate: ((SupplierTransactionDraft) -> SupplierTransactionDraft) -> Unit,
    onRequestApproval: () -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val isPayment = draft.type == SupplierTransactionTypes.PAYMENT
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
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                stringResource(R.string.suppliers_record_transaction),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (draft.error != null) {
                ApiErrorBanner(error = draft.error, screenContext = "Supplier Payment")
            }
            Text(draft.supplierName, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
            Row(
                modifier = Modifier.horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                SupplierTransactionTypes.all.forEach { t ->
                    FilterChip(
                        selected = draft.type == t,
                        enabled = inputsEnabled,
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = { onUpdate { it.copy(type = t) } },
                        label = { Text(t) },
                    )
                }
            }
            OutlinedTextField(
                value = draft.amountText,
                onValueChange = { v -> onUpdate { it.copy(amountText = v) } },
                label = { Text(stringResource(R.string.suppliers_amount_label)) },
                singleLine = true,
                enabled = inputsEnabled,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            if (isPayment) {
                Row(
                    modifier = Modifier.horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    SupplierPaymentModes.paidModes.forEach { mode ->
                        FilterChip(
                            selected = draft.paymentMode == mode,
                            enabled = inputsEnabled,
                            shape = MuhaasibShapeTokens.Pill,
                            onClick = { onUpdate { it.copy(paymentMode = mode, paymentAccountId = null) } },
                            label = { Text(mode) },
                        )
                    }
                }
                if (compatibleAccounts.isNotEmpty()) {
                    PaymentAccountDropdown(
                        accounts = compatibleAccounts,
                        selectedId = draft.paymentAccountId,
                        enabled = inputsEnabled,
                        onSelect = { id -> onUpdate { it.copy(paymentAccountId = id) } },
                    )
                }
                if (approvedApprovals.isNotEmpty()) {
                    ApprovalDropdown(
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
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedButton(
                        onClick = onRequestApproval,
                        enabled = !busy && !draft.hasUnresolvedAttempt,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.suppliers_request_approval))
                    }
                }
            }
            OutlinedTextField(
                value = draft.txnDate,
                onValueChange = { v -> onUpdate { it.copy(txnDate = v) } },
                label = { Text(stringResource(R.string.suppliers_date_label)) },
                singleLine = true,
                enabled = inputsEnabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.referenceNo,
                onValueChange = { v -> onUpdate { it.copy(referenceNo = v) } },
                label = { Text(stringResource(R.string.suppliers_reference_label)) },
                singleLine = true,
                enabled = inputsEnabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.notes,
                onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                label = { Text(stringResource(R.string.suppliers_notes_label)) },
                enabled = inputsEnabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (draft.hasUnresolvedAttempt) {
                    TextButton(onClick = onDiscardRetry, enabled = !busy) {
                        Text(stringResource(R.string.suppliers_discard_retry))
                    }
                }
                TextButton(onClick = onDismiss, enabled = !busy) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    onClick = onSubmit,
                    enabled = !busy,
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
internal fun NewPurchaseSheet(
    draft: PurchaseFormDraft,
    products: List<ProductCacheEntity>,
    suppliers: List<SupplierDto>,
    paymentAccounts: List<FinancialAccountDto>,
    approvedApprovals: List<ApprovalRequestDto>,
    branchId: String?,
    isSyncingProducts: Boolean,
    onSyncProducts: () -> Unit,
    onUpdate: ((PurchaseFormDraft) -> PurchaseFormDraft) -> Unit,
    onPickAttachment: () -> Unit,
    onCaptureAttachment: () -> Unit,
    onRequestApproval: () -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    var productExpanded by remember { mutableStateOf(false) }
    var supplierExpanded by remember { mutableStateOf(false) }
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
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                stringResource(R.string.suppliers_new_purchase),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (draft.error != null) {
                ApiErrorBanner(error = draft.error, screenContext = "New Purchase")
            }
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                ExposedDropdownMenuBox(
                    expanded = productExpanded && inputsEnabled,
                    onExpandedChange = { if (inputsEnabled) productExpanded = !productExpanded },
                    modifier = Modifier.weight(1f),
                ) {
                    OutlinedTextField(
                        value = draft.productName.ifBlank { stringResource(R.string.suppliers_select_product) },
                        onValueChange = {},
                        readOnly = true,
                        enabled = inputsEnabled,
                        label = { Text(stringResource(R.string.suppliers_product_label)) },
                        trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = productExpanded) },
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier
                            .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable)
                            .fillMaxWidth(),
                    )
                    ExposedDropdownMenu(
                        expanded = productExpanded && inputsEnabled,
                        onDismissRequest = { productExpanded = false },
                    ) {
                        products.forEach { product ->
                            DropdownMenuItem(
                                text = { Text(product.name) },
                                onClick = {
                                    onUpdate {
                                        it.copy(
                                            productId = product.id,
                                            productName = product.name,
                                            purchaseRateText = product.purchasePrice.stripTrailingZeros().toPlainString(),
                                        )
                                    }
                                    productExpanded = false
                                },
                            )
                        }
                    }
                }
                IconButton(
                    onClick = onSyncProducts,
                    enabled = !isSyncingProducts && inputsEnabled,
                    modifier = Modifier.size(48.dp),
                ) {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }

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
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier
                        .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable)
                        .fillMaxWidth(),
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
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }

            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(
                    value = draft.qtyText,
                    onValueChange = { v -> onUpdate { it.copy(qtyText = v) } },
                    label = { Text(stringResource(R.string.suppliers_qty_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
                OutlinedTextField(
                    value = draft.purchaseRateText,
                    onValueChange = { v -> onUpdate { it.copy(purchaseRateText = v) } },
                    label = { Text(stringResource(R.string.suppliers_rate_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
            }

            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                PurchaseDocumentClassifications.all.forEach { cls ->
                    FilterChip(
                        selected = draft.documentClassification == cls,
                        enabled = inputsEnabled,
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = { onUpdate { it.copy(documentClassification = cls) } },
                        label = { Text(cls) },
                    )
                }
            }

            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(
                    value = draft.supplierInvoiceNo,
                    onValueChange = { v -> onUpdate { it.copy(supplierInvoiceNo = v) } },
                    label = { Text(stringResource(R.string.suppliers_invoice_no_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
                OutlinedTextField(
                    value = draft.purchaseDate,
                    onValueChange = { v -> onUpdate { it.copy(purchaseDate = v) } },
                    label = { Text(stringResource(R.string.suppliers_date_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
            }

            Text(stringResource(R.string.suppliers_landed_cost_heading), style = MaterialTheme.typography.labelLarge)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(
                    value = draft.freightText,
                    onValueChange = { v -> onUpdate { it.copy(freightText = v) } },
                    label = { Text(stringResource(R.string.suppliers_freight_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
                OutlinedTextField(
                    value = draft.purchaseDiscountText,
                    onValueChange = { v -> onUpdate { it.copy(purchaseDiscountText = v) } },
                    label = { Text(stringResource(R.string.suppliers_discount_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    shape = MaterialTheme.shapes.medium,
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
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
                OutlinedTextField(
                    value = draft.otherAdjustmentsText,
                    onValueChange = { v -> onUpdate { it.copy(otherAdjustmentsText = v) } },
                    label = { Text(stringResource(R.string.suppliers_adjustments_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
            }

            OutlinedTextField(
                value = draft.amountPaidText,
                onValueChange = { v -> onUpdate { it.copy(amountPaidText = v) } },
                label = { Text(stringResource(R.string.suppliers_amount_paid_label)) },
                singleLine = true,
                enabled = inputsEnabled,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                shape = MaterialTheme.shapes.medium,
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
                            shape = MuhaasibShapeTokens.Pill,
                            onClick = { onUpdate { it.copy(paymentMode = mode, paymentAccountId = null) } },
                            label = { Text(mode) },
                        )
                    }
                }
                if (compatibleAccounts.isNotEmpty()) {
                    PaymentAccountDropdown(
                        accounts = compatibleAccounts,
                        selectedId = draft.paymentAccountId,
                        enabled = inputsEnabled,
                        onSelect = { id -> onUpdate { it.copy(paymentAccountId = id) } },
                    )
                }
                if (approvedApprovals.isNotEmpty()) {
                    ApprovalDropdown(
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
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedButton(
                        onClick = onRequestApproval,
                        enabled = !busy && !draft.hasUnresolvedAttempt,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp),
                    ) { Text(stringResource(R.string.suppliers_request_approval)) }
                }
            }

            if (preview != null) {
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.secondaryContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                        Text(
                            text = stringResource(R.string.suppliers_total_label, Formatters.currency(preview.totalLandedCost)),
                            style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                            fontWeight = FontWeight.SemiBold,
                        )
                        Text(
                            text = stringResource(R.string.suppliers_unit_cost_label, Formatters.currency(preview.recognizedUnitCost)),
                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        )
                        Text(
                            text = stringResource(R.string.suppliers_due_label, Formatters.currency(preview.outstandingAmount)),
                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        )
                    }
                }
            }

            OutlinedTextField(
                value = draft.imeisText,
                onValueChange = { v -> onUpdate { it.copy(imeisText = v) } },
                label = { Text(stringResource(R.string.suppliers_imeis_label)) },
                enabled = inputsEnabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )

            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(
                    onClick = onPickAttachment,
                    enabled = inputsEnabled,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .weight(1f)
                        .heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.AttachFile, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.suppliers_attach_invoice), maxLines = 1, softWrap = false)
                }
                OutlinedButton(
                    onClick = onCaptureAttachment,
                    enabled = inputsEnabled,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .weight(1f)
                        .heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.suppliers_capture_invoice), maxLines = 1, softWrap = false)
                }
            }
            draft.attachment?.let { att ->
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(att.fileName, style = MaterialTheme.typography.bodySmall, modifier = Modifier.weight(1f))
                    IconButton(
                        onClick = { onUpdate { it.copy(attachment = null) } },
                        enabled = inputsEnabled,
                        modifier = Modifier.size(48.dp),
                    ) {
                        Icon(Icons.Default.Close, contentDescription = stringResource(R.string.action_close))
                    }
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (draft.hasUnresolvedAttempt) {
                    TextButton(onClick = onDiscardRetry, enabled = !busy) {
                        Text(stringResource(R.string.suppliers_discard_retry))
                    }
                }
                TextButton(onClick = onDismiss, enabled = !busy) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    onClick = onSubmit,
                    enabled = !busy,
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
internal fun PurchaseDetailSheet(
    purchase: PurchaseItemDto,
    productName: String,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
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
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text(productName, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            if (error != null) {
                ApiErrorBanner(
                    error = error,
                    actionLabel = if (hasFailedUpload) stringResource(R.string.action_retry) else null,
                    onAction = if (hasFailedUpload) onRetryUpload else null,
                    onDismiss = onDismissError,
                    screenContext = "Purchase Detail",
                )
            }
            val dateText = MuhaasibDateFormatters.friendlyDate(
                isoDate = purchase.purchaseDate,
                locale = locale,
                todayLabel = todayLabel,
                yesterdayLabel = yesterdayLabel,
            )
            Text("$dateText • ${purchase.documentClassification}", fontWeight = FontWeight.SemiBold)
            if (!purchase.supplierInvoiceNo.isNullOrBlank()) {
                Text(stringResource(R.string.suppliers_invoice_display, purchase.supplierInvoiceNo))
            }
            Text("Qty: ${purchase.qty} × ${Formatters.currency(purchase.purchaseRate)}", style = MaterialTheme.typography.bodyMedium.withTabularNumerals())
            Text(stringResource(R.string.suppliers_total_label, Formatters.currency(purchase.totalAmount)), style = MaterialTheme.typography.bodyMedium.withTabularNumerals())
            Text(stringResource(R.string.suppliers_unit_cost_label, Formatters.currency(purchase.recognizedUnitCost)), style = MaterialTheme.typography.bodyMedium.withTabularNumerals())
            Text("Paid: ${Formatters.currency(purchase.amountPaid)} (${purchase.paymentMode})", style = MaterialTheme.typography.bodyMedium.withTabularNumerals())
            Text(stringResource(R.string.suppliers_due_label, Formatters.currency(purchase.outstandingAmount)), style = MaterialTheme.typography.bodyMedium.withTabularNumerals())
            if (!purchase.supplierPaymentApprovalRequestId.isNullOrBlank()) {
                Text(
                    text = stringResource(R.string.suppliers_approval_linked, purchase.supplierPaymentApprovalRequestId.take(8)),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.primary,
                )
            }
            if (purchase.documentClassification == PurchaseDocumentClassifications.UNBILLED) {
                Button(
                    onClick = onOpenReclassify,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.suppliers_reclassify_to_invoiced))
                }
            }
            HorizontalDivider()
            Text(stringResource(R.string.suppliers_attachments_heading), style = MaterialTheme.typography.labelLarge)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(
                    onClick = onPickAttachment,
                    enabled = !isUploading,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .weight(1f)
                        .heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.AttachFile, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.suppliers_attach_invoice), maxLines = 1, softWrap = false)
                }
                OutlinedButton(
                    onClick = onCaptureAttachment,
                    enabled = !isUploading,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .weight(1f)
                        .heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.suppliers_capture_invoice), maxLines = 1, softWrap = false)
                }
            }
            if (isLoadingAttachments || isUploading) {
                MuhaasibLoadingIndicator(size = 20.dp)
            }
            attachments.forEach { att ->
                Text(
                    text = "• ${att.originalFileName ?: att.id.orEmpty()}",
                    style = MaterialTheme.typography.bodySmall,
                )
            }
            TextButton(onClick = onClose, modifier = Modifier.align(Alignment.End)) {
                Text(stringResource(R.string.action_close))
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun ReclassifyPurchaseSheet(
    draft: ReclassifyPurchaseDraft,
    onUpdate: ((ReclassifyPurchaseDraft) -> ReclassifyPurchaseDraft) -> Unit,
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
                stringResource(R.string.suppliers_reclassify_to_invoiced),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                if (draft.error != null) {
                    ApiErrorBanner(error = draft.error, screenContext = "Reclassify Purchase")
                }
                OutlinedTextField(
                    value = draft.supplierInvoiceNo,
                    onValueChange = { v -> onUpdate { it.copy(supplierInvoiceNo = v) } },
                    label = { Text(stringResource(R.string.suppliers_invoice_no_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = { v -> onUpdate { it.copy(reason = v) } },
                    label = { Text(stringResource(R.string.suppliers_reason_label)) },
                    enabled = inputsEnabled,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.hasUnresolvedAttempt) {
                    TextButton(onClick = onDiscardRetry, enabled = !draft.isSubmitting) {
                        Text(stringResource(R.string.suppliers_discard_retry))
                    }
                }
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
internal fun CreateSupplierReturnSheet(
    draft: SupplierReturnDraft,
    suppliers: List<SupplierDto>,
    products: List<ProductCacheEntity>,
    onUpdate: ((SupplierReturnDraft) -> SupplierReturnDraft) -> Unit,
    onAddLine: () -> Unit,
    onRemoveLine: (String) -> Unit,
    onUpdateLine: (String, (ReturnLineDraft) -> ReturnLineDraft) -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    var supplierExpanded by remember { mutableStateOf(false) }
    val inputsEnabled = !draft.isSubmitting && !draft.hasUnresolvedAttempt
    val selectedSupplierName = suppliers.find { it.id == draft.supplierId }?.name
        ?: stringResource(R.string.suppliers_select_supplier)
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
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                stringResource(R.string.suppliers_new_return),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (draft.error != null) {
                ApiErrorBanner(error = draft.error, screenContext = "New Supplier Return")
            }
            ExposedDropdownMenuBox(
                expanded = supplierExpanded && inputsEnabled,
                onExpandedChange = { if (inputsEnabled) supplierExpanded = !supplierExpanded },
            ) {
                OutlinedTextField(
                    value = selectedSupplierName,
                    onValueChange = {},
                    readOnly = true,
                    enabled = inputsEnabled,
                    label = { Text(stringResource(R.string.suppliers_supplier_label)) },
                    trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = supplierExpanded) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier
                        .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable)
                        .fillMaxWidth(),
                )
                ExposedDropdownMenu(
                    expanded = supplierExpanded && inputsEnabled,
                    onDismissRequest = { supplierExpanded = false },
                ) {
                    suppliers.forEach { supplier ->
                        DropdownMenuItem(
                            text = { Text(supplier.name) },
                            onClick = {
                                onUpdate { it.copy(supplierId = supplier.id) }
                                supplierExpanded = false
                            },
                        )
                    }
                }
            }
            OutlinedTextField(
                value = draft.returnDate,
                onValueChange = { v -> onUpdate { it.copy(returnDate = v) } },
                label = { Text(stringResource(R.string.suppliers_date_label)) },
                singleLine = true,
                enabled = inputsEnabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier.horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                SupplierReturnSettlementTypes.all.forEach { type ->
                    FilterChip(
                        selected = draft.settlementType == type,
                        enabled = inputsEnabled,
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = { onUpdate { it.copy(settlementType = type) } },
                        label = { Text(type) },
                    )
                }
            }
            OutlinedTextField(
                value = draft.reason,
                onValueChange = { v -> onUpdate { it.copy(reason = v) } },
                label = { Text(stringResource(R.string.suppliers_reason_label)) },
                enabled = inputsEnabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.notes,
                onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                label = { Text(stringResource(R.string.suppliers_notes_label)) },
                enabled = inputsEnabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            HorizontalDivider()
            draft.lines.forEachIndexed { idx, line ->
                ReturnLineEditor(
                    index = idx,
                    line = line,
                    products = products,
                    enabled = inputsEnabled,
                    canRemove = draft.lines.size > 1,
                    onRemove = { onRemoveLine(line.localId) },
                    onUpdate = { transform -> onUpdateLine(line.localId, transform) },
                )
            }
            OutlinedButton(
                onClick = onAddLine,
                enabled = inputsEnabled,
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(min = 48.dp),
            ) {
                Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                Spacer(Modifier.width(4.dp))
                Text(stringResource(R.string.suppliers_add_return_line))
            }
            Text(
                text = stringResource(R.string.suppliers_total_label, Formatters.currency(draft.estimatedTotal)),
                style = MaterialTheme.typography.titleMedium.withTabularNumerals(),
                fontWeight = FontWeight.Bold,
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.hasUnresolvedAttempt) {
                    TextButton(onClick = onDiscardRetry, enabled = !draft.isSubmitting) {
                        Text(stringResource(R.string.suppliers_discard_retry))
                    }
                }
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
private fun ReturnLineEditor(
    index: Int,
    line: ReturnLineDraft,
    products: List<ProductCacheEntity>,
    enabled: Boolean,
    canRemove: Boolean,
    onRemove: () -> Unit,
    onUpdate: ((ReturnLineDraft) -> ReturnLineDraft) -> Unit,
) {
    var productExpanded by remember { mutableStateOf(false) }
    Surface(
        shape = MaterialTheme.shapes.medium,
        color = MaterialTheme.colorScheme.surfaceContainer,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text("#${index + 1}", fontWeight = FontWeight.SemiBold)
                if (canRemove) {
                    IconButton(onClick = onRemove, enabled = enabled, modifier = Modifier.size(48.dp)) {
                        Icon(Icons.Default.Delete, contentDescription = stringResource(R.string.action_delete))
                    }
                }
            }
            if (products.isNotEmpty()) {
                ExposedDropdownMenuBox(
                    expanded = productExpanded && enabled,
                    onExpandedChange = { if (enabled) productExpanded = !productExpanded },
                ) {
                    OutlinedTextField(
                        value = products.find { it.id == line.productId }?.name
                            ?: stringResource(R.string.suppliers_select_product_optional),
                        onValueChange = {},
                        readOnly = true,
                        enabled = enabled,
                        trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = productExpanded) },
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier
                            .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable)
                            .fillMaxWidth(),
                    )
                    ExposedDropdownMenu(
                        expanded = productExpanded && enabled,
                        onDismissRequest = { productExpanded = false },
                    ) {
                        DropdownMenuItem(
                            text = { Text(stringResource(R.string.suppliers_manual_item)) },
                            onClick = {
                                onUpdate { it.copy(productId = null) }
                                productExpanded = false
                            },
                        )
                        products.forEach { product ->
                            DropdownMenuItem(
                                text = { Text(product.name) },
                                onClick = {
                                    onUpdate {
                                        it.copy(
                                            productId = product.id,
                                            itemName = product.name,
                                            purchasePriceText = product.purchasePrice.stripTrailingZeros().toPlainString(),
                                            returnRateText = product.purchasePrice.stripTrailingZeros().toPlainString(),
                                        )
                                    }
                                    productExpanded = false
                                },
                            )
                        }
                    }
                }
            }
            OutlinedTextField(
                value = line.itemName,
                onValueChange = { v -> onUpdate { it.copy(itemName = v) } },
                label = { Text(stringResource(R.string.suppliers_item_name_label)) },
                singleLine = true,
                enabled = enabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(
                    value = line.qtyText,
                    onValueChange = { v -> onUpdate { it.copy(qtyText = v) } },
                    label = { Text(stringResource(R.string.suppliers_qty_label)) },
                    singleLine = true,
                    enabled = enabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
                OutlinedTextField(
                    value = line.returnRateText,
                    onValueChange = { v -> onUpdate { it.copy(returnRateText = v) } },
                    label = { Text(stringResource(R.string.suppliers_return_rate_label)) },
                    singleLine = true,
                    enabled = enabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
            }
            OutlinedTextField(
                value = line.imeisText,
                onValueChange = { v -> onUpdate { it.copy(imeisText = v) } },
                label = { Text(stringResource(R.string.suppliers_imeis_label)) },
                singleLine = true,
                enabled = enabled,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun PaymentAccountDropdown(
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
            shape = MaterialTheme.shapes.medium,
            modifier = Modifier
                .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable)
                .fillMaxWidth(),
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
internal fun ApprovalDropdown(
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
            shape = MaterialTheme.shapes.medium,
            modifier = Modifier
                .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable)
                .fillMaxWidth(),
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
