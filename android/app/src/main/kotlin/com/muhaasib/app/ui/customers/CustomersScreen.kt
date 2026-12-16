package com.muhaasib.app.ui.customers

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FloatingActionButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.SyncFreshnessBar
import com.muhaasib.app.ui.components.dialogDefaultsFor
import com.muhaasib.app.ui.pos.NewCustomerDialog
import java.math.BigDecimal

@Composable
fun CustomersScreen(
    state: CustomersUiState,
    onSearchQueryChanged: (String) -> Unit,
    onSyncCustomers: () -> Unit,
    onCreateCustomer: (String, String?, String?) -> Unit,
    onOpenCustomer: (String) -> Unit,
    onRecordPayment: (customerId: String, saleId: String, amountText: String, mode: String) -> Unit,
    onCloseCustomerAccount: () -> Unit,
    onDismissError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    var showCreateDialog by remember { mutableStateOf(false) }
    var paymentTargetSaleId by remember { mutableStateOf<String?>(null) }

    Scaffold(
        modifier = modifier.fillMaxSize(),
        floatingActionButton = {
            FloatingActionButton(
                onClick = { showCreateDialog = true },
            ) {
                Icon(Icons.Default.Add, contentDescription = stringResource(R.string.customers_add_button))
            }
        },
    ) { padding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(padding)
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            SyncFreshnessBar(
                isOnline = state.isOnline,
                isSyncing = state.isSyncing,
                lastSyncedEpochMs = state.lastSyncedMs,
                onRefresh = onSyncCustomers,
            )

            if (state.error != null) {
                ApiErrorBanner(error = state.error, onDismiss = onDismissError)
            }

            OutlinedTextField(
                value = state.searchQuery,
                onValueChange = onSearchQueryChanged,
                placeholder = { Text(stringResource(R.string.customers_search_hint)) },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                singleLine = true,
                modifier = Modifier.fillMaxWidth(),
            )

            LazyColumn(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                if (state.customers.isEmpty()) {
                    item {
                        Text(
                            text = stringResource(R.string.customers_none_found),
                            style = MaterialTheme.typography.bodyMedium,
                        )
                    }
                } else {
                    items(state.customers, key = { it.id }) { customer ->
                        Card(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable { onOpenCustomer(customer.id) },
                        ) {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(12.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(customer.name, fontWeight = FontWeight.SemiBold)
                                    if (!customer.phone.isNullOrBlank()) {
                                        Text(customer.phone, style = MaterialTheme.typography.bodySmall)
                                    }
                                    Text(
                                        text = stringResource(
                                            R.string.customer_purchases_label,
                                            Formatters.currency(customer.totalPurchases),
                                        ),
                                        style = MaterialTheme.typography.bodySmall,
                                    )
                                }
                                Text(
                                    text = stringResource(
                                        R.string.customer_due_label,
                                        Formatters.currency(customer.currentCreditBalance),
                                    ),
                                    fontWeight = FontWeight.Bold,
                                    color = if (customer.currentCreditBalance > BigDecimal.ZERO) {
                                        MaterialTheme.colorScheme.error
                                    } else {
                                        MaterialTheme.colorScheme.primary
                                    },
                                )
                            }
                        }
                    }
                }
            }
        }
    }

    if (showCreateDialog) {
        NewCustomerDialog(
            includeGstin = true,
            onDismiss = { showCreateDialog = false },
            onSave = { name, phone, gstin ->
                onCreateCustomer(name, phone, gstin)
                showCreateDialog = false
            },
        )
    }

    val account = state.selectedAccount
    if (account != null) {
        val customerId = account.detail.id.orEmpty()
        AlertDialog(
            onDismissRequest = onCloseCustomerAccount,
            title = { Text(account.detail.name ?: stringResource(R.string.customer_detail_title)) },
            text = {
                LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    item {
                        account.detail.phone?.let { Text(it, style = MaterialTheme.typography.bodySmall) }
                        Text(
                            text = stringResource(
                                R.string.customer_consolidated_due,
                                Formatters.currency(account.creditBalance?.consolidatedBalance ?: account.detail.currentCreditBalance),
                            ),
                            fontWeight = FontWeight.Bold,
                        )
                        if (account.balanceError != null) {
                            Text(
                                text = stringResource(R.string.customer_section_load_error, account.balanceError.message),
                                color = MaterialTheme.colorScheme.error,
                                style = MaterialTheme.typography.bodySmall,
                            )
                            TextButton(onClick = { onOpenCustomer(customerId) }) {
                                Text(stringResource(R.string.action_retry))
                            }
                        }
                        account.detail.creditLimit?.let {
                            Text(
                                text = stringResource(R.string.customer_credit_limit, Formatters.currency(it)),
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                        if (state.error != null) {
                            Text(
                                text = state.error.message,
                                color = MaterialTheme.colorScheme.error,
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                        HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                        Text(stringResource(R.string.customer_recent_sales), fontWeight = FontWeight.SemiBold)
                    }
                    if (account.salesError != null) {
                        item {
                            Text(
                                text = stringResource(R.string.customer_section_load_error, account.salesError.message),
                                color = MaterialTheme.colorScheme.error,
                                style = MaterialTheme.typography.bodySmall,
                            )
                            TextButton(onClick = { onOpenCustomer(customerId) }) {
                                Text(stringResource(R.string.action_retry))
                            }
                        }
                    } else if (account.sales.isEmpty()) {
                        item {
                            Text(
                                text = stringResource(R.string.customer_no_recent_sales),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    } else {
                        items(account.sales.take(10), key = { it.id ?: it.invoiceNumber.orEmpty() }) { sale ->
                            val due = sale.balance ?: BigDecimal.ZERO
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(sale.invoiceNumber.orEmpty(), fontWeight = FontWeight.Medium)
                                    Text(
                                        text = stringResource(
                                            R.string.sales_status_balance,
                                            sale.status.orEmpty(),
                                            Formatters.currency(due),
                                        ),
                                        style = MaterialTheme.typography.bodySmall,
                                    )
                                }
                                if (due > BigDecimal.ZERO && !sale.id.isNullOrBlank()) {
                                    val hasPendingRetry = state.pendingPayment?.saleId == sale.id
                                    OutlinedButton(
                                        onClick = { paymentTargetSaleId = sale.id },
                                        enabled = !state.isSubmittingPayment && !state.isLoadingAccount,
                                    ) {
                                        Text(
                                            stringResource(
                                                if (hasPendingRetry) R.string.retry_payment_button else R.string.record_payment_button,
                                            ),
                                        )
                                    }
                                }
                            }
                        }
                    }
                    item {
                        HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                        Text(stringResource(R.string.customer_recent_ledger), fontWeight = FontWeight.SemiBold)
                    }
                    if (account.ledgerError != null) {
                        item {
                            Text(
                                text = stringResource(R.string.customer_section_load_error, account.ledgerError.message),
                                color = MaterialTheme.colorScheme.error,
                                style = MaterialTheme.typography.bodySmall,
                            )
                            TextButton(onClick = { onOpenCustomer(customerId) }) {
                                Text(stringResource(R.string.action_retry))
                            }
                        }
                    } else if (account.ledger.isEmpty()) {
                        item {
                            Text(
                                text = stringResource(R.string.customer_no_ledger_entries),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    } else {
                        items(account.ledger.take(10), key = { it.id ?: "${it.entryType}_${it.entryDate}" }) { entry ->
                            val debit = entry.debit ?: BigDecimal.ZERO
                            val credit = entry.credit ?: BigDecimal.ZERO
                            val isDebit = debit > BigDecimal.ZERO
                            val amountText = if (isDebit) {
                                "${Formatters.currency(debit)} ${stringResource(R.string.ledger_debit_suffix)}"
                            } else {
                                "${Formatters.currency(credit)} ${stringResource(R.string.ledger_credit_suffix)}"
                            }
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Text(
                                    text = "${entry.entryType.orEmpty()} (${entry.branchName ?: entry.entryDate.orEmpty()})",
                                    modifier = Modifier.weight(1f),
                                    style = MaterialTheme.typography.bodySmall,
                                )
                                Text(amountText, style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.Medium)
                            }
                        }
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = onCloseCustomerAccount) {
                    Text(stringResource(R.string.action_close))
                }
            },
        )

        val saleId = paymentTargetSaleId
        if (saleId != null) {
            val defaults = state.pendingPayment.dialogDefaultsFor(saleId)
            RecordBillPaymentDialog(
                saleId = saleId,
                initialAmountText = defaults.amountText,
                initialMode = defaults.paymentMode,
                isPendingRetry = defaults.isPendingRetry,
                onDismiss = { paymentTargetSaleId = null },
                onSubmit = { amountText, mode ->
                    onRecordPayment(customerId, saleId, amountText, mode)
                    paymentTargetSaleId = null
                },
            )
        }
    }
}

@Composable
fun RecordBillPaymentDialog(
    saleId: String,
    initialAmountText: String = "",
    initialMode: String = "Cash",
    isPendingRetry: Boolean = false,
    onDismiss: () -> Unit,
    onSubmit: (amountText: String, paymentMode: String) -> Unit,
) {
    var amountText by remember(saleId, initialAmountText, initialMode) { mutableStateOf(initialAmountText) }
    var mode by remember(saleId, initialAmountText, initialMode) { mutableStateOf(initialMode) }
    val modes = listOf(
        "Cash" to stringResource(R.string.pos_payment_cash),
        "UPI" to stringResource(R.string.pos_payment_upi),
        "Card" to stringResource(R.string.pos_payment_card),
    )

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(if (isPendingRetry) R.string.retry_payment_button else R.string.record_payment_button)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (isPendingRetry) {
                    Text(
                        text = stringResource(R.string.payment_retry_preserved_hint, initialAmountText, initialMode),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }
                OutlinedTextField(
                    value = amountText,
                    onValueChange = { amountText = it },
                    label = { Text(stringResource(R.string.payment_amount_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                )
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    modes.forEach { (value, label) ->
                        FilterChip(
                            selected = mode == value,
                            onClick = { mode = value },
                            label = { Text(label) },
                        )
                    }
                }
            }
        },
        confirmButton = {
            Button(
                onClick = { onSubmit(amountText, mode) },
                enabled = amountText.isNotBlank(),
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
