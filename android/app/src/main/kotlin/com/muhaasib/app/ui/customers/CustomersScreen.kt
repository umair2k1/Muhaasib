package com.muhaasib.app.ui.customers

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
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
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import com.muhaasib.app.R
import com.muhaasib.app.core.network.ApiError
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
    onReconcilePendingRetry: (customerId: String, saleId: String) -> Unit = { _, _ -> },
    onDiscardPendingRetry: (saleId: String) -> Unit = {},
    onCloseCustomerAccount: () -> Unit,
    onDismissPaymentError: () -> Unit = {},
    onDismissListRefreshError: () -> Unit = {},
    onDismissError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    var showCreateDialog by remember { mutableStateOf(false) }
    var paymentTargetSaleId by remember { mutableStateOf<String?>(null) }

    LaunchedEffect(state.selectedAccount?.detail?.id) {
        paymentTargetSaleId = null
    }

    LaunchedEffect(state.lastPaymentSuccessSeq) {
        if (state.lastPaymentSuccessSeq > 0L && paymentTargetSaleId == state.lastPaymentSuccessSaleId) {
            paymentTargetSaleId = null
        }
    }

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
            if (state.listRefreshError != null) {
                ApiErrorBanner(
                    error = state.listRefreshError.copy(
                        message = stringResource(R.string.customers_list_refresh_warning, state.listRefreshError.message),
                    ),
                    onDismiss = onDismissListRefreshError,
                    actionLabel = stringResource(R.string.action_retry_sync),
                    onAction = onSyncCustomers,
                )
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
        val saleId = paymentTargetSaleId
        if (saleId == null) {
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
                            TextButton(
                                onClick = { onOpenCustomer(customerId) },
                                enabled = !state.isSubmittingPayment && !state.isLoadingAccount,
                            ) {
                                Text(stringResource(R.string.action_retry))
                            }
                        }
                        account.detail.creditLimit?.let {
                            Text(
                                text = stringResource(R.string.customer_credit_limit, Formatters.currency(it)),
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                        val dialogError = account.accountRefreshError ?: state.error
                        if (dialogError != null) {
                            Text(
                                text = dialogError.message,
                                color = MaterialTheme.colorScheme.error,
                                style = MaterialTheme.typography.bodySmall,
                            )
                            if (account.accountRefreshError != null) {
                                TextButton(
                                    onClick = { onOpenCustomer(customerId) },
                                    enabled = !state.isSubmittingPayment && !state.isLoadingAccount,
                                ) {
                                    Text(stringResource(R.string.action_retry))
                                }
                            }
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
                            TextButton(
                                onClick = { onOpenCustomer(customerId) },
                                enabled = !state.isSubmittingPayment && !state.isLoadingAccount,
                            ) {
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
                                val saleId = sale.id
                                val pendingDraft = if (!saleId.isNullOrBlank()) state.pendingPayments[saleId] else null
                                val hasPendingRetry = pendingDraft != null
                                val isPendingInFlight = pendingDraft?.isInFlight == true
                                val canOfferNewPayment = sale.status.equals("Active", ignoreCase = true)
                                    && due > BigDecimal.ZERO
                                    && !saleId.isNullOrBlank()
                                if (hasPendingRetry || canOfferNewPayment) {
                                    OutlinedButton(
                                        onClick = {
                                            onDismissPaymentError()
                                            paymentTargetSaleId = saleId
                                        },
                                        enabled = !state.isSubmittingPayment
                                            && !isPendingInFlight
                                            && !state.isLoadingAccount
                                            && (!account.requiresBalanceRefresh || hasPendingRetry),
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
                            TextButton(
                                onClick = { onOpenCustomer(customerId) },
                                enabled = !state.isSubmittingPayment && !state.isLoadingAccount,
                            ) {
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
        } else {
            val targetSale = account.sales.firstOrNull { it.id == saleId }
            val defaults = state.pendingPayments.dialogDefaultsFor(saleId)
            val canDiscardToNew = defaults.isPendingRetry
                && defaults.isReconciledAbsent
                && !defaults.isInFlight
                && !account.requiresBalanceRefresh
                && targetSale?.status.equals("Active", ignoreCase = true)
                && (targetSale?.balance ?: BigDecimal.ZERO) > BigDecimal.ZERO
            RecordBillPaymentDialog(
                saleId = saleId,
                initialAmountText = defaults.amountText,
                initialMode = defaults.paymentMode,
                isPendingRetry = defaults.isPendingRetry,
                isPendingInFlight = defaults.isInFlight,
                isPendingExpired = defaults.isExpired,
                isReconciledAbsent = defaults.isReconciledAbsent,
                canDiscardRetry = canDiscardToNew,
                isSubmitting = state.isSubmittingPayment,
                error = state.paymentDialogError,
                onReconcileRetry = { onReconcilePendingRetry(customerId, saleId) },
                onDiscardRetry = { onDiscardPendingRetry(saleId) },
                onDismiss = {
                    onDismissPaymentError()
                    paymentTargetSaleId = null
                },
                onSubmit = { amountText, mode ->
                    onRecordPayment(customerId, saleId, amountText, mode)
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
    isPendingInFlight: Boolean = false,
    isPendingExpired: Boolean = false,
    isReconciledAbsent: Boolean = false,
    canDiscardRetry: Boolean = false,
    isSubmitting: Boolean = false,
    error: ApiError? = null,
    onReconcileRetry: () -> Unit = {},
    onDiscardRetry: () -> Unit = {},
    onDismiss: () -> Unit,
    onSubmit: (amountText: String, paymentMode: String) -> Unit,
) {
    var amountText by remember(saleId, initialAmountText, initialMode, isPendingRetry) { mutableStateOf(initialAmountText) }
    var mode by remember(saleId, initialAmountText, initialMode, isPendingRetry) { mutableStateOf(initialMode) }
    val busy = isSubmitting || isPendingInFlight
    val modes = listOf(
        "Cash" to stringResource(R.string.pos_payment_cash),
        "UPI" to stringResource(R.string.pos_payment_upi),
        "Card" to stringResource(R.string.pos_payment_card),
    )

    AlertDialog(
        onDismissRequest = { if (!busy) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .padding(horizontal = 24.dp)
            .widthIn(max = 420.dp)
            .fillMaxWidth(),
        title = { Text(stringResource(if (isPendingRetry) R.string.retry_payment_button else R.string.record_payment_button)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (isPendingRetry) {
                    Text(
                        text = stringResource(R.string.payment_retry_preserved_hint, initialAmountText, initialMode),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.primary,
                    )
                    Text(
                        text = stringResource(
                            when {
                                isPendingInFlight -> R.string.payment_in_flight_hint
                                isPendingExpired -> R.string.payment_expired_hint
                                isReconciledAbsent -> R.string.payment_reconciled_absent_hint
                                else -> R.string.payment_retry_locked_note
                            },
                        ),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                if (error != null) {
                    Text(
                        text = error.message,
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                OutlinedTextField(
                    value = if (isPendingRetry) initialAmountText else amountText,
                    onValueChange = { if (!isPendingRetry) amountText = it },
                    enabled = !busy && !isPendingRetry,
                    readOnly = isPendingRetry,
                    label = { Text(stringResource(R.string.payment_amount_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    val activeMode = if (isPendingRetry) initialMode else mode
                    modes.forEach { (value, label) ->
                        FilterChip(
                            selected = activeMode == value,
                            enabled = !busy && !isPendingRetry,
                            onClick = { if (!isPendingRetry) mode = value },
                            label = { Text(label) },
                        )
                    }
                }
                if (isPendingRetry) {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        TextButton(
                            onClick = onReconcileRetry,
                            enabled = !busy,
                        ) {
                            Text(
                                stringResource(
                                    if (busy) R.string.action_verifying else R.string.payment_reconcile_button,
                                ),
                            )
                        }
                        if (canDiscardRetry) {
                            TextButton(
                                onClick = onDiscardRetry,
                                enabled = !busy,
                            ) {
                                Text(stringResource(R.string.payment_discard_retry_button))
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {
            if (!isPendingRetry || !isPendingExpired) {
                Button(
                    onClick = {
                        if (isPendingRetry) {
                            onSubmit(initialAmountText, initialMode)
                        } else {
                            onSubmit(amountText, mode)
                        }
                    },
                    enabled = !busy && (isPendingRetry || amountText.isNotBlank()),
                ) {
                    Text(
                        stringResource(
                            when {
                                busy -> R.string.action_saving
                                isPendingRetry -> R.string.retry_payment_button
                                else -> R.string.action_save
                            },
                        ),
                    )
                }
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !busy) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}
