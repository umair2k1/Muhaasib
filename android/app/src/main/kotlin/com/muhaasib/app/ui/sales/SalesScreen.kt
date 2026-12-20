package com.muhaasib.app.ui.sales

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.SyncFreshnessBar
import com.muhaasib.app.ui.components.dialogDefaultsFor
import com.muhaasib.app.ui.customers.RecordBillPaymentDialog
import com.muhaasib.app.ui.customers.SetDueDateDialog
import java.math.BigDecimal

@Composable
fun SalesScreen(
    state: SalesUiState,
    onSearchQueryChanged: (String) -> Unit,
    onDueOnlyChanged: (Boolean) -> Unit,
    onSyncSales: () -> Unit,
    onOpenSale: (String) -> Unit,
    onRecordPayment: (saleId: String, amountText: String, paymentMode: String) -> Unit,
    onReconcilePendingRetry: (saleId: String) -> Unit = {},
    onUpdateSaleDueDate: (saleId: String, dueDate: String?) -> Unit = { _, _ -> },
    onCloseSaleDetail: () -> Unit,
    onDismissPaymentError: () -> Unit = {},
    onDismissListRefreshError: () -> Unit = {},
    onDismissError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    var showPaymentDialog by remember { mutableStateOf(false) }
    var showDueDateDialog by remember { mutableStateOf(false) }

    LaunchedEffect(state.selectedSale?.id) {
        showPaymentDialog = false
        showDueDateDialog = false
    }

    LaunchedEffect(state.lastPaymentSuccessSeq) {
        if (state.lastPaymentSuccessSeq > 0L && showPaymentDialog && state.selectedSale?.id == state.lastPaymentSuccessSaleId) {
            showPaymentDialog = false
        }
    }

    Column(
        modifier = modifier
            .fillMaxSize()
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        SyncFreshnessBar(
            isOnline = state.isOnline,
            isSyncing = state.isSyncing,
            lastSyncedEpochMs = state.lastSyncedMs,
            onRefresh = onSyncSales,
        )

        if (state.error != null) {
            ApiErrorBanner(error = state.error, onDismiss = onDismissError)
        }
        if (state.listRefreshError != null) {
            ApiErrorBanner(error = state.listRefreshError, onDismiss = onDismissListRefreshError)
        }

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            OutlinedTextField(
                value = state.searchQuery,
                onValueChange = onSearchQueryChanged,
                placeholder = { Text(stringResource(R.string.sales_search_hint)) },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                singleLine = true,
                modifier = Modifier.weight(1f),
            )
            FilterChip(
                selected = state.dueOnly,
                onClick = { onDueOnlyChanged(!state.dueOnly) },
                label = { Text(stringResource(R.string.sales_due_only)) },
            )
        }

        LazyColumn(
            modifier = Modifier.weight(1f),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            if (state.sales.isEmpty()) {
                item {
                    Text(stringResource(R.string.sales_none_found), style = MaterialTheme.typography.bodyMedium)
                }
            } else {
                items(state.sales, key = { it.id }) { sale ->
                    Card(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable { onOpenSale(sale.id) },
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(12.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(sale.invoiceNumber, fontWeight = FontWeight.SemiBold)
                                Text(sale.customerName.ifBlank { stringResource(R.string.pos_customer_walkin) }, style = MaterialTheme.typography.bodySmall)
                                Text(
                                    text = stringResource(
                                        R.string.sales_status_balance,
                                        sale.status,
                                        Formatters.currency(sale.balance),
                                    ),
                                    style = MaterialTheme.typography.bodySmall,
                                )
                            }
                            Text(Formatters.currency(sale.grandTotal), fontWeight = FontWeight.Bold)
                        }
                    }
                }
            }
        }
    }

    val detail = state.selectedSale
    if (detail != null) {
        val due = detail.balance ?: BigDecimal.ZERO
        val saleId = detail.id
        if (!showPaymentDialog || saleId.isNullOrBlank()) {
            AlertDialog(
                onDismissRequest = onCloseSaleDetail,
            title = { Text(stringResource(R.string.sales_detail_title, detail.invoiceNumber.orEmpty())) },
            text = {
                LazyColumn(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    item {
                        Text(detail.customerName.orEmpty(), fontWeight = FontWeight.SemiBold)
                        Text(stringResource(R.string.pos_receipt_total, Formatters.currency(detail.grandTotal)))
                        Text(stringResource(R.string.pos_receipt_paid, Formatters.currency(detail.amountPaid)))
                        Text(stringResource(R.string.pos_receipt_balance, Formatters.currency(due)), fontWeight = FontWeight.Bold)
                        if (!detail.dueDate.isNullOrBlank()) {
                            Text(
                                text = stringResource(R.string.sales_due_date_label, detail.dueDate),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.secondary,
                            )
                        }
                        if (!detail.customerId.isNullOrBlank()
                            && detail.invoiceType.equals("TaxInvoice", ignoreCase = true)
                            && detail.status.equals("Active", ignoreCase = true)
                            && due > BigDecimal.ZERO
                            && !saleId.isNullOrBlank()
                        ) {
                            TextButton(onClick = { showDueDateDialog = true }) {
                                Text(stringResource(R.string.due_date_set_button))
                            }
                        }
                        val detailErr = state.detailError ?: state.error
                        if (detailErr != null) {
                            Text(
                                text = detailErr.message,
                                color = MaterialTheme.colorScheme.error,
                                style = MaterialTheme.typography.bodySmall,
                            )
                            val detailId = detail.id
                            if (state.detailError != null && !detailId.isNullOrBlank()) {
                                TextButton(
                                    onClick = { onOpenSale(detailId) },
                                    enabled = !state.isSubmittingPayment && !state.isLoadingDetail,
                                ) {
                                    Text(stringResource(R.string.action_retry))
                                }
                            }
                        }
                        HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                        Text(stringResource(R.string.sales_items_header), fontWeight = FontWeight.SemiBold)
                    }
                    items(detail.items.orEmpty(), key = { it.id ?: it.itemName.orEmpty() }) { item ->
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            Text("${item.itemName.orEmpty()} × ${item.qty ?: 0}", modifier = Modifier.weight(1f), style = MaterialTheme.typography.bodySmall)
                            Text(Formatters.currency(item.pricePerUnit), style = MaterialTheme.typography.bodySmall)
                        }
                    }
                    item {
                        HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                        Text(stringResource(R.string.sales_payments_header), fontWeight = FontWeight.SemiBold)
                    }
                    items(detail.payments.orEmpty(), key = { it.id ?: it.paymentMode.orEmpty() }) { p ->
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            Text("${p.paymentMode.orEmpty()} (${p.paymentDate.orEmpty()})", style = MaterialTheme.typography.bodySmall)
                            Text(Formatters.currency(p.amount), style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
            },
            confirmButton = {
                val saleId = detail.id
                val pendingDraft = if (!saleId.isNullOrBlank()) state.pendingPayments[saleId] else null
                val hasPendingRetry = pendingDraft != null
                val isPendingInFlight = pendingDraft?.isInFlight == true
                val canOfferNewPayment = detail.status.equals("Active", ignoreCase = true)
                    && due > BigDecimal.ZERO
                    && !saleId.isNullOrBlank()
                if (hasPendingRetry || canOfferNewPayment) {
                    Button(
                        onClick = {
                            onDismissPaymentError()
                            showPaymentDialog = true
                        },
                        enabled = !state.isSubmittingPayment
                            && !isPendingInFlight
                            && !state.isLoadingDetail
                            && (!state.isDetailBalanceStale || hasPendingRetry),
                    ) {
                        Text(
                            stringResource(
                                if (hasPendingRetry) R.string.retry_payment_button else R.string.record_payment_button,
                            ),
                        )
                    }
                }
            },
            dismissButton = {
                TextButton(onClick = onCloseSaleDetail) {
                    Text(stringResource(R.string.action_close))
                }
            },
        )
        } else {
            val defaults = state.pendingPayments.dialogDefaultsFor(saleId)
            RecordBillPaymentDialog(
                saleId = saleId,
                initialAmountText = defaults.amountText,
                initialMode = defaults.paymentMode,
                isPendingRetry = defaults.isPendingRetry,
                isPendingInFlight = defaults.isInFlight,
                isPendingExpired = defaults.isExpired,
                isSubmitting = state.isSubmittingPayment,
                error = state.paymentDialogError,
                onReconcileRetry = { onReconcilePendingRetry(saleId) },
                onDismiss = {
                    onDismissPaymentError()
                    showPaymentDialog = false
                },
                onSubmit = { amountText, mode ->
                    onRecordPayment(saleId, amountText, mode)
                },
            )
        }
        if (showDueDateDialog && !saleId.isNullOrBlank()) {
            SetDueDateDialog(
                initialDueDate = detail.dueDate.orEmpty(),
                onDismiss = { showDueDateDialog = false },
                onSave = { newDue ->
                    onUpdateSaleDueDate(saleId, newDue)
                    showDueDateDialog = false
                },
            )
        }
    }
}
