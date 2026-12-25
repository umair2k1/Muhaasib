package com.muhaasib.app.ui.pos

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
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
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.Remove
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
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
import com.muhaasib.app.api.generated.models.PosBarcodeLookupDto
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.PaymentVerificationStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.BarcodeScannerDialog
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.HardwareScannerBroadcastEffect
import com.muhaasib.app.ui.components.SyncFreshnessBar
import com.muhaasib.app.ui.components.localizedLocationTypeLabel

@Composable
fun PosScreen(
    state: PosUiState,
    onSearchQueryChanged: (String) -> Unit,
    onSyncCatalogue: () -> Unit,
    onLiveSearch: () -> Unit,
    onAddCachedItem: (com.muhaasib.app.data.local.InventoryCacheEntity) -> Unit,
    onAddLiveItem: (com.muhaasib.app.api.generated.models.PosSearchResultDto) -> Unit,
    onUpdateQty: (String, Int) -> Unit,
    onSetLineQtyAndUnit: (String, String, String) -> String? = { _, _, _ -> null },
    onSelectCustomer: (CustomerCacheEntity?) -> Unit,
    onCreateQuickCustomer: (String, String?) -> Unit,
    onDiscountChanged: (String) -> Unit,
    onPaymentModeSelected: (String) -> Unit,
    onAmountPaidChanged: (String) -> Unit,
    onPaymentReferenceChanged: (String) -> Unit = {},
    onMaskedPayerDetailsChanged: (String) -> Unit = {},
    onDueDateChanged: (String) -> Unit = {},
    onPrintOfflineReceipt: (com.muhaasib.app.core.printing.PrintableReceipt) -> Unit = {},
    onSubmitCheckout: () -> Unit,
    onDismissReceipt: () -> Unit,
    onDismissError: () -> Unit,
    onConfirmSaveWithOwnerReview: () -> Unit = {},
    onDismissQueueLimitPrompt: () -> Unit = {},
    onDismissOfflineReceipt: () -> Unit = {},
    onBarcodeScanned: (String) -> Unit = {},
    onSelectBarcodeMatch: (PosBarcodeLookupDto) -> Unit = {},
    onDismissBarcodeMatches: () -> Unit = {},
    modifier: Modifier = Modifier,
) {
    var showCustomerPicker by remember { mutableStateOf(false) }
    var showNewCustomerDialog by remember { mutableStateOf(false) }
    var showScannerDialog by remember { mutableStateOf(false) }
    var editingQtyLine by remember { mutableStateOf<PosCartLine?>(null) }

    HardwareScannerBroadcastEffect(
        enabled = !state.isSubmittingCheckout,
        onBarcodeScanned = onBarcodeScanned,
    )

    val paymentModes = listOf(
        "Cash" to stringResource(R.string.pos_payment_cash),
        "UPI" to stringResource(R.string.pos_payment_upi),
        "Card" to stringResource(R.string.pos_payment_card),
        "Credit" to stringResource(R.string.pos_payment_credit),
    )

    BoxWithConstraints(modifier = modifier.fillMaxSize()) {
        val catalogueMaxHeight = if (maxHeight < 560.dp) {
            180.dp
        } else {
            (maxHeight * 0.42f).coerceIn(180.dp, 360.dp)
        }
        val catalogueMinHeight = if (state.cachedCatalogue.isNotEmpty() || state.liveSearchResults.isNotEmpty()) {
            120.dp
        } else {
            0.dp
        }

        Column(
            modifier = Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            SyncFreshnessBar(
                isOnline = state.isOnline,
                isSyncing = state.isSyncing,
                lastSyncedEpochMs = state.catalogueLastSyncedMs,
                onRefresh = onSyncCatalogue,
            )

            val activeBranch = state.activeBranch
            if (activeBranch != null && !activeBranch.maintainsCashBalance) {
                Card(
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer),
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(
                        text = stringResource(
                            R.string.pos_non_shop_warning,
                            activeBranch.name,
                            localizedLocationTypeLabel(activeBranch.locationType),
                        ),
                        modifier = Modifier.padding(10.dp),
                        color = MaterialTheme.colorScheme.onErrorContainer,
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            } else {
                Text(
                    text = stringResource(R.string.pos_cached_catalogue_badge),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }

            if (state.error != null) {
                ApiErrorBanner(error = state.error, onDismiss = onDismissError)
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                OutlinedTextField(
                    value = state.searchQuery,
                    onValueChange = onSearchQueryChanged,
                    placeholder = { Text(stringResource(R.string.pos_search_hint)) },
                    leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                    keyboardActions = KeyboardActions(
                        onSearch = {
                            if (state.searchQuery.isNotBlank()) {
                                onBarcodeScanned(state.searchQuery)
                            }
                        },
                    ),
                    modifier = Modifier.weight(1f),
                )
                IconButton(
                    onClick = { showScannerDialog = true },
                    enabled = !state.isSubmittingCheckout,
                ) {
                    Icon(
                        imageVector = Icons.Default.QrCodeScanner,
                        contentDescription = stringResource(R.string.pos_scan_barcode),
                    )
                }
                OutlinedButton(
                    onClick = onLiveSearch,
                    enabled = state.isOnline && state.searchQuery.isNotBlank(),
                ) {
                    Text(stringResource(R.string.pos_live_search))
                }
            }

            LazyColumn(
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(min = catalogueMinHeight, max = catalogueMaxHeight),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
            if (state.liveSearchResults.isNotEmpty()) {
                item {
                    Text(
                        text = stringResource(R.string.pos_live_results_title),
                        style = MaterialTheme.typography.labelLarge,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
                items(state.liveSearchResults, key = { "live_${it.productId}" }) { item ->
                    Card(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable(enabled = !state.isSubmittingCheckout) { onAddLiveItem(item) },
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(10.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(item.name.orEmpty(), fontWeight = FontWeight.SemiBold)
                                Text(
                                    text = "${item.category.orEmpty()} • ${stringResource(R.string.pos_stock_badge, item.stockQty ?: 0)}",
                                    style = MaterialTheme.typography.bodySmall,
                                )
                            }
                            Text(Formatters.currency(item.sellPrice), fontWeight = FontWeight.Bold)
                        }
                    }
                }
            }

            if (state.cachedCatalogue.isEmpty()) {
                item {
                    Text(
                        text = stringResource(R.string.pos_no_items_found),
                        style = MaterialTheme.typography.bodyMedium,
                        modifier = Modifier.padding(vertical = 8.dp),
                    )
                }
            } else {
                items(state.cachedCatalogue, key = { "${it.branchId}_${it.productId}" }) { item ->
                    Card(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable(enabled = !state.isSubmittingCheckout) { onAddCachedItem(item) },
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(10.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(item.productName, fontWeight = FontWeight.SemiBold)
                                Text(
                                    text = "${item.category} • ${stringResource(R.string.pos_stock_badge, item.stockQty)}",
                                    style = MaterialTheme.typography.bodySmall,
                                )
                            }
                            Text(Formatters.currency(item.effectiveSellPrice), fontWeight = FontWeight.Bold)
                        }
                    }
                }
            }
        }

        Card(
            modifier = Modifier.fillMaxWidth(),
            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface),
            elevation = CardDefaults.cardElevation(defaultElevation = 2.dp),
        ) {
            Column(
                modifier = Modifier.padding(12.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = stringResource(
                            R.string.pos_cart_title,
                            com.muhaasib.app.core.uom.QuantityUtils.format(
                                state.cart.fold(java.math.BigDecimal.ZERO) { acc, line -> acc.add(line.qty) },
                            ),
                        ),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.Bold,
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        OutlinedButton(
                            onClick = { showCustomerPicker = true },
                            enabled = !state.isSubmittingCheckout && !state.isCreatingCustomer,
                        ) {
                            Text(state.selectedCustomer?.name ?: stringResource(R.string.pos_customer_walkin))
                        }
                        OutlinedButton(
                            onClick = { showNewCustomerDialog = true },
                            enabled = !state.isSubmittingCheckout && !state.isCreatingCustomer,
                        ) {
                            Text(stringResource(R.string.pos_new_customer))
                        }
                    }
                }

                if (state.cart.isEmpty()) {
                    Text(
                        text = stringResource(R.string.pos_cart_empty),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                } else {
                    LazyColumn(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(max = 160.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        items(state.cart, key = { it.lineKey }) { line ->
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(line.displayName, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium)
                                    val unitPriceLabel = "${Formatters.currency(line.unitPrice)}/${line.uom.baseUnit}"
                                    val qtySummary = if (line.selectedUnit != line.uom.baseUnit) {
                                        "${line.formattedEnteredQty} (${line.formattedBaseQty})"
                                    } else {
                                        line.formattedEnteredQty
                                    }
                                    Text(
                                        text = "$unitPriceLabel × $qtySummary = ${Formatters.currency(line.lineTotal)}",
                                        style = MaterialTheme.typography.bodySmall,
                                    )
                                }
                                Row(verticalAlignment = Alignment.CenterVertically) {
                                    IconButton(
                                        onClick = { onUpdateQty(line.lineKey, -1) },
                                        enabled = !state.isSubmittingCheckout,
                                    ) {
                                        Icon(Icons.Default.Remove, contentDescription = null)
                                    }
                                    Text(
                                        text = line.formattedEnteredQty,
                                        fontWeight = FontWeight.SemiBold,
                                        modifier = Modifier
                                            .clickable(enabled = !state.isSubmittingCheckout) {
                                                editingQtyLine = line
                                            }
                                            .padding(horizontal = 4.dp, vertical = 4.dp),
                                    )
                                    IconButton(
                                        onClick = { onUpdateQty(line.lineKey, 1) },
                                        enabled = !state.isSubmittingCheckout,
                                    ) {
                                        Icon(Icons.Default.Add, contentDescription = null)
                                    }
                                }
                            }
                        }
                    }

                    HorizontalDivider()

                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                        OutlinedTextField(
                            value = state.invoiceDiscountText,
                            onValueChange = onDiscountChanged,
                            enabled = !state.isSubmittingCheckout,
                            label = { Text(stringResource(R.string.pos_discount_label)) },
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                            singleLine = true,
                            modifier = Modifier.weight(1f),
                        )
                        if (state.paymentMode != "Credit") {
                            OutlinedTextField(
                                value = state.amountPaidText,
                                onValueChange = onAmountPaidChanged,
                                enabled = !state.isSubmittingCheckout,
                                label = { Text(stringResource(R.string.pos_amount_paid_label)) },
                                placeholder = { Text("0.00") },
                                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                                singleLine = true,
                                modifier = Modifier.weight(1f),
                            )
                        }
                    }

                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(paymentModes) { (mode, label) ->
                            FilterChip(
                                selected = state.paymentMode == mode,
                                enabled = !state.isSubmittingCheckout,
                                onClick = { onPaymentModeSelected(mode) },
                                label = { Text(label) },
                            )
                        }
                    }

                    if (!state.isOnline && com.muhaasib.app.data.offline.OutboxRepository.isElectronicPaymentMode(state.paymentMode)) {
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                            OutlinedTextField(
                                value = state.paymentReferenceText,
                                onValueChange = onPaymentReferenceChanged,
                                enabled = !state.isSubmittingCheckout,
                                label = { Text(stringResource(R.string.pos_payment_ref_label)) },
                                singleLine = true,
                                modifier = Modifier.weight(1f),
                            )
                            OutlinedTextField(
                                value = state.maskedPayerDetailsText,
                                onValueChange = onMaskedPayerDetailsChanged,
                                enabled = !state.isSubmittingCheckout,
                                label = { Text(stringResource(R.string.pos_masked_payer_label)) },
                                singleLine = true,
                                modifier = Modifier.weight(1f),
                            )
                        }
                    }

                    val paidPreview = if (state.paymentMode == "Credit") {
                        java.math.BigDecimal.ZERO
                    } else {
                        state.amountPaidText.trim().toBigDecimalOrNull() ?: java.math.BigDecimal.ZERO
                    }
                    if (state.selectedCustomer != null && state.estimatedNetTotal > paidPreview) {
                        val today = java.time.LocalDate.now(java.time.ZoneId.of("Asia/Kolkata"))
                        val quickOffsets = listOf(
                            "" to stringResource(R.string.pos_due_date_none),
                            today.plusDays(7).toString() to stringResource(R.string.pos_due_date_7d),
                            today.plusDays(15).toString() to stringResource(R.string.pos_due_date_15d),
                            today.plusDays(30).toString() to stringResource(R.string.pos_due_date_30d),
                        )
                        LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            items(quickOffsets) { (iso, label) ->
                                FilterChip(
                                    selected = state.dueDateText.trim() == iso,
                                    enabled = !state.isSubmittingCheckout,
                                    onClick = { onDueDateChanged(iso) },
                                    label = { Text(label) },
                                )
                            }
                        }
                        OutlinedTextField(
                            value = state.dueDateText,
                            onValueChange = onDueDateChanged,
                            enabled = !state.isSubmittingCheckout,
                            label = { Text(stringResource(R.string.pos_due_date_label)) },
                            singleLine = true,
                            modifier = Modifier.fillMaxWidth(),
                        )
                    }

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(
                            text = stringResource(R.string.pos_cart_subtotal, Formatters.currency(state.subtotal)),
                            style = MaterialTheme.typography.bodySmall,
                        )
                        Text(
                            text = stringResource(R.string.pos_cart_net_total, Formatters.currency(state.estimatedNetTotal)),
                            style = MaterialTheme.typography.titleSmall,
                            fontWeight = FontWeight.Bold,
                        )
                    }

                    val canBillOnBranch = activeBranch?.maintainsCashBalance == true
                    if (!state.isOnline) {
                        Text(
                            text = stringResource(R.string.pos_offline_mode_notice),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.secondary,
                        )
                    }
                    if (!state.queueWarningMessage.isNullOrBlank()) {
                        Text(
                            text = state.queueWarningMessage,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.tertiary,
                        )
                    }

                    Button(
                        onClick = onSubmitCheckout,
                        enabled = canBillOnBranch && !state.isSubmittingCheckout && !state.isCreatingCustomer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(
                            if (state.isOnline) {
                                stringResource(R.string.pos_complete_sale, Formatters.currency(state.estimatedNetTotal))
                            } else {
                                stringResource(R.string.pos_save_offline_sale, Formatters.currency(state.estimatedNetTotal))
                            },
                        )
                    }
                }
            }
        }
    }
    }

    editingQtyLine?.let { target ->
        PosQuantityUnitDialog(
            line = target,
            onDismiss = { editingQtyLine = null },
            onConfirm = { rawQty, selectedUnit ->
                val error = onSetLineQtyAndUnit(target.lineKey, rawQty, selectedUnit)
                if (error == null) {
                    editingQtyLine = null
                }
                error
            },
        )
    }

    if (showScannerDialog) {
        BarcodeScannerDialog(
            onBarcodeDetected = { code ->
                showScannerDialog = false
                onBarcodeScanned(code)
            },
            onDismiss = { showScannerDialog = false },
        )
    }

    if (state.pendingBarcodeMatches.isNotEmpty()) {
        AlertDialog(
            onDismissRequest = onDismissBarcodeMatches,
            title = { Text(stringResource(R.string.barcode_select_variant_title)) },
            text = {
                LazyColumn(
                    modifier = Modifier.heightIn(max = 280.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(
                        state.pendingBarcodeMatches,
                        key = { "${it.productId}_${it.productVariantId}" },
                    ) { match ->
                        Card(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable { onSelectBarcodeMatch(match) },
                        ) {
                            Column(modifier = Modifier.padding(10.dp)) {
                                Text(
                                    text = "${match.productName.orEmpty()} (${match.variantName.orEmpty()})",
                                    style = MaterialTheme.typography.bodyMedium,
                                    fontWeight = FontWeight.SemiBold,
                                )
                                val stockLabel = stringResource(R.string.pos_stock_badge, match.stockQty ?: 0)
                                Text(
                                    text = "${Formatters.currency(match.sellPrice ?: java.math.BigDecimal.ZERO)} • $stockLabel",
                                    style = MaterialTheme.typography.bodySmall,
                                )
                            }
                        }
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = onDismissBarcodeMatches) {
                    Text(stringResource(R.string.common_cancel))
                }
            },
        )
    }

    if (showCustomerPicker) {
        AlertDialog(
            onDismissRequest = { showCustomerPicker = false },
            title = { Text(stringResource(R.string.pos_customer_picker_title)) },
            text = {
                LazyColumn(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    item {
                        TextButton(
                            onClick = {
                                onSelectCustomer(null)
                                showCustomerPicker = false
                            },
                        ) {
                            Text(stringResource(R.string.pos_customer_walkin))
                        }
                    }
                    items(state.customers, key = { it.id }) { cust ->
                        Card(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable {
                                    onSelectCustomer(cust)
                                    showCustomerPicker = false
                                },
                        ) {
                            Column(modifier = Modifier.padding(10.dp)) {
                                Text(cust.name, fontWeight = FontWeight.SemiBold)
                                Text(
                                    text = "${cust.phone.orEmpty()} • ${stringResource(R.string.customer_due_label, Formatters.currency(cust.currentCreditBalance))}",
                                    style = MaterialTheme.typography.bodySmall,
                                )
                            }
                        }
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = { showCustomerPicker = false }) {
                    Text(stringResource(R.string.action_close))
                }
            },
        )
    }

    if (showNewCustomerDialog) {
        NewCustomerDialog(
            includeGstin = false,
            onDismiss = { showNewCustomerDialog = false },
            onSave = { name, phone, _ ->
                onCreateQuickCustomer(name, phone)
                showNewCustomerDialog = false
            },
        )
    }

    val receipt = state.receipt
    if (receipt != null) {
        AlertDialog(
            onDismissRequest = onDismissReceipt,
            title = { Text(stringResource(R.string.pos_receipt_title)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text(stringResource(R.string.pos_receipt_invoice, receipt.invoiceNumber.orEmpty()), fontWeight = FontWeight.Bold)
                    Text(stringResource(R.string.pos_receipt_total, Formatters.currency(receipt.grandTotal)))
                    Text(stringResource(R.string.pos_receipt_paid, Formatters.currency(receipt.amountPaid)))
                    Text(stringResource(R.string.pos_receipt_balance, Formatters.currency(receipt.balance)))
                }
            },
            confirmButton = {
                Button(onClick = onDismissReceipt) {
                    Text(stringResource(R.string.action_close))
                }
            },
        )
    }

    val offlineReceipt = state.offlineReceiptInfo
    if (offlineReceipt != null) {
        AlertDialog(
            onDismissRequest = onDismissOfflineReceipt,
            title = { Text(stringResource(R.string.pos_offline_receipt_title)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text(stringResource(R.string.pos_offline_receipt_invoice, offlineReceipt.localInvoiceNumber), fontWeight = FontWeight.Bold)
                    Text(stringResource(R.string.pos_receipt_total, Formatters.currency(offlineReceipt.grandTotal)))
                    Text(stringResource(R.string.pos_receipt_paid, Formatters.currency(offlineReceipt.amountPaid)))
                    Text(stringResource(R.string.pos_receipt_balance, Formatters.currency(offlineReceipt.balance)))
                    if (offlineReceipt.paymentVerificationStatus == PaymentVerificationStatuses.PENDING_VERIFICATION) {
                        Text(
                            text = stringResource(R.string.pos_offline_payment_pending_note),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.tertiary,
                        )
                    }
                    if (!offlineReceipt.warningMessage.isNullOrBlank()) {
                        Text(
                            text = offlineReceipt.warningMessage,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.tertiary,
                        )
                    }
                    Text(
                        text = stringResource(R.string.pos_whatsapp_offline_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            },
            confirmButton = {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    val printable = offlineReceipt.printableReceipt
                    if (printable != null) {
                        OutlinedButton(onClick = { onPrintOfflineReceipt(printable) }) {
                            Text(stringResource(R.string.pos_print_receipt_button))
                        }
                    }
                    Button(onClick = onDismissOfflineReceipt) {
                        Text(stringResource(R.string.action_close))
                    }
                }
            },
        )
    }

    val limitPrompt = state.queueLimitPrompt
    if (limitPrompt != null) {
        AlertDialog(
            onDismissRequest = onDismissQueueLimitPrompt,
            title = { Text(stringResource(R.string.pos_queue_limit_title)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(limitPrompt.reason)
                    Text(
                        text = stringResource(
                            R.string.pos_queue_limit_stats,
                            limitPrompt.pendingCount,
                            Formatters.currency(limitPrompt.pendingValue),
                        ),
                        style = MaterialTheme.typography.bodySmall,
                    )
                    Text(
                        text = stringResource(R.string.pos_queue_limit_hint),
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            },
            confirmButton = {
                Button(onClick = onConfirmSaveWithOwnerReview) {
                    Text(stringResource(R.string.pos_save_with_owner_review))
                }
            },
            dismissButton = {
                TextButton(onClick = onDismissQueueLimitPrompt) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }
}

@Composable
fun NewCustomerDialog(
    includeGstin: Boolean,
    onDismiss: () -> Unit,
    onSave: (name: String, phone: String?, gstin: String?) -> Unit,
) {
    var name by remember { mutableStateOf("") }
    var phone by remember { mutableStateOf("") }
    var gstin by remember { mutableStateOf("") }

    AlertDialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .padding(horizontal = 24.dp)
            .widthIn(max = 420.dp)
            .fillMaxWidth(),
        title = { Text(stringResource(R.string.customers_add_button)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(stringResource(R.string.customer_name_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = phone,
                    onValueChange = { phone = it },
                    label = { Text(stringResource(R.string.customer_phone_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Phone),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (includeGstin) {
                    OutlinedTextField(
                        value = gstin,
                        onValueChange = { gstin = it },
                        label = { Text(stringResource(R.string.customer_gstin_label)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            }
        },
        confirmButton = {
            Button(
                onClick = { onSave(name, phone, gstin) },
                enabled = name.isNotBlank(),
            ) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@Composable
private fun PosQuantityUnitDialog(
    line: PosCartLine,
    onDismiss: () -> Unit,
    onConfirm: (rawQty: String, selectedUnit: String) -> String?,
) {
    var qtyText by remember(line.lineKey) {
        mutableStateOf(com.muhaasib.app.core.uom.QuantityUtils.format(line.enteredQty))
    }
    var selectedUnit by remember(line.lineKey) { mutableStateOf(line.selectedUnit) }
    var errorMessage by remember(line.lineKey) { mutableStateOf<String?>(null) }

    val allowedUnits = remember(line.uom) { line.uom.allowedUnits }
    val allowDecimalKeyboard = line.uom.allowDecimalQty || selectedUnit != line.uom.baseUnit
    val livePreview = remember(qtyText, selectedUnit, line.uom, line.unitPrice) {
        com.muhaasib.app.core.uom.QuantityUtils.parseAndConvertToBase(
            rawQty = qtyText,
            selectedUnit = selectedUnit,
            uom = line.uom,
        )
    }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(line.displayName) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(
                    text = "Base price: ${Formatters.currency(line.unitPrice)} / ${line.uom.baseUnit}",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                OutlinedTextField(
                    value = qtyText,
                    onValueChange = {
                        qtyText = it
                        errorMessage = null
                    },
                    label = { Text("Quantity ($selectedUnit)") },
                    keyboardOptions = KeyboardOptions(
                        keyboardType = if (allowDecimalKeyboard) KeyboardType.Decimal else KeyboardType.Number,
                    ),
                    singleLine = true,
                    isError = errorMessage != null,
                    supportingText = errorMessage?.let { msg -> { Text(msg) } },
                    modifier = Modifier.fillMaxWidth(),
                )
                if (allowedUnits.size > 1) {
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(allowedUnits) { unit ->
                            FilterChip(
                                selected = selectedUnit == unit,
                                onClick = {
                                    selectedUnit = unit
                                    errorMessage = null
                                },
                                label = { Text(unit) },
                            )
                        }
                    }
                }
                when (val preview = livePreview) {
                    is com.muhaasib.app.core.uom.ParsedQuantityResult.Valid -> {
                        val total = com.muhaasib.app.core.uom.QuantityUtils.calculateLineTotal(
                            preview.baseQty,
                            line.unitPrice,
                        )
                        val baseLabel = com.muhaasib.app.core.uom.QuantityUtils.format(preview.baseQty, preview.baseUnit)
                        Text(
                            text = if (preview.enteredUnit != preview.baseUnit) {
                                "Converts to $baseLabel · Line total ${Formatters.currency(total)}"
                            } else {
                                "Line total ${Formatters.currency(total)}"
                            },
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.primary,
                        )
                    }
                    is com.muhaasib.app.core.uom.ParsedQuantityResult.Invalid -> {
                        Text(
                            text = preview.message,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.error,
                        )
                    }
                }
            }
        },
        confirmButton = {
            Button(
                onClick = {
                    val err = onConfirm(qtyText, selectedUnit)
                    if (err != null) {
                        errorMessage = err
                    }
                },
            ) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}
