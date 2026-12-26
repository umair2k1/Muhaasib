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
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.CustomerUdhaariDto
import com.muhaasib.app.api.generated.models.PaymentAllocationLineInput
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.CustomerUdhaariTypes
import com.muhaasib.app.data.repository.DuplicatePhoneMatch
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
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
    onCloseCustomerAccount: () -> Unit,
    onSelectOverdueTab: (Boolean) -> Unit = {},
    onSetOverdueFilters: (includeUpcoming: Boolean, includeWithoutDueDate: Boolean) -> Unit = { _, _ -> },
    onRefreshOverdue: () -> Unit = {},
    onLoadMoreOverdue: () -> Unit = {},
    onOpenReminderComposer: (
        customerId: String,
        customerName: String,
        customerPhone: String?,
        saleId: String?,
        invoiceNumber: String?,
        prefilledMessage: String?,
        customerUdhaariId: String?,
    ) -> Unit = { _, _, _, _, _, _, _ -> },
    onOpenCustomerSavings: (customerId: String, customerName: String?) -> Unit = { _, _ -> },
    onUpdateReminderComposer: (channel: String?, message: String?, notes: String?) -> Unit = { _, _, _ -> },
    onSendReminder: (ReminderComposerState, String) -> Unit = { _, _ -> },
    onCloseReminderComposer: () -> Unit = {},
    onUpdateSaleDueDate: (customerId: String, saleId: String, dueDate: String?) -> Unit = { _, _, _ -> },
    onOpenAddUdhaari: (customerId: String?, customerName: String?) -> Unit = { _, _ -> },
    onUpdateUdhaariForm: (UdhaariFormState) -> Unit = {},
    onUseExistingCustomerForUdhaari: (DuplicatePhoneMatch) -> Unit = {},
    onSubmitUdhaari: (confirmDuplicate: Boolean) -> Unit = {},
    onCloseAddUdhaari: () -> Unit = {},
    onOpenReverseUdhaari: (CustomerUdhaariDto) -> Unit = {},
    onUpdateReverseUdhaariReason: (String) -> Unit = {},
    onConfirmReverseUdhaari: () -> Unit = {},
    onCloseReverseUdhaari: () -> Unit = {},
    onOpenAllocatePayment: (paymentId: String, remaining: BigDecimal) -> Unit = { _, _ -> },
    onSubmitManualAllocation: (customerId: String, lines: List<PaymentAllocationLineInput>) -> Unit = { _, _ -> },
    onAllocatePaymentFifo: (customerId: String, paymentId: String) -> Unit = { _, _ -> },
    onAllocateAllPaymentsFifo: (customerId: String) -> Unit = {},
    onCloseAllocatePayment: () -> Unit = {},
    onLoadMoreUdhaari: (customerId: String) -> Unit = {},
    onLoadMoreAccountPayments: (customerId: String) -> Unit = {},
    onLoadMoreSales: (customerId: String) -> Unit = {},
    onDismissPaymentError: () -> Unit = {},
    onDismissListRefreshError: () -> Unit = {},
    onDismissCreateError: () -> Unit = {},
    onDismissError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    var showCreateDialog by remember { mutableStateOf(false) }
    var paymentTargetSaleId by remember { mutableStateOf<String?>(null) }
    var dueDateTarget by remember { mutableStateOf<Triple<String, String, String?>?>(null) }

    LaunchedEffect(state.selectedAccount?.detail?.id) {
        paymentTargetSaleId = null
    }

    LaunchedEffect(state.lastPaymentSuccessSeq) {
        if (state.lastPaymentSuccessSeq > 0L && paymentTargetSaleId == state.lastPaymentSuccessSaleId) {
            paymentTargetSaleId = null
        }
    }

    val fabAddCustomerLabel = stringResource(R.string.customers_add_button)
    ScreenFabContainer(
        modifier = modifier.fillMaxSize(),
        fabSpec = RootFabSpec(
            icon = Icons.Default.Add,
            contentDescription = fabAddCustomerLabel,
            onClick = { showCreateDialog = true },
        ),
    ) {
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            SyncFreshnessBar(
                isOnline = state.isOnline,
                isSyncing = state.isSyncing,
                lastSyncedEpochMs = state.lastSyncedMs,
                onRefresh = onSyncCustomers,
            )

            if (state.createError != null) {
                ApiErrorBanner(error = state.createError, onDismiss = onDismissCreateError)
            }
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

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                FilterChip(
                    selected = !state.showOverdueTab,
                    onClick = { onSelectOverdueTab(false) },
                    label = { Text(stringResource(R.string.customers_tab_all)) },
                )
                FilterChip(
                    selected = state.showOverdueTab,
                    onClick = { onSelectOverdueTab(true) },
                    label = { Text(stringResource(R.string.customers_tab_overdue)) },
                )
                androidx.compose.foundation.layout.Spacer(modifier = Modifier.weight(1f))
                OutlinedButton(onClick = { onOpenAddUdhaari(null, null) }) {
                    Text(stringResource(R.string.udhaari_add_button))
                }
            }

            OutlinedTextField(
                value = state.searchQuery,
                onValueChange = onSearchQueryChanged,
                placeholder = { Text(stringResource(R.string.customers_search_hint)) },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                singleLine = true,
                modifier = Modifier.fillMaxWidth(),
            )

            if (state.showOverdueTab) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    FilterChip(
                        selected = state.includeUpcoming,
                        onClick = { onSetOverdueFilters(!state.includeUpcoming, state.includeWithoutDueDate) },
                        label = { Text(stringResource(R.string.overdue_include_upcoming)) },
                    )
                    FilterChip(
                        selected = state.includeWithoutDueDate,
                        onClick = { onSetOverdueFilters(state.includeUpcoming, !state.includeWithoutDueDate) },
                        label = { Text(stringResource(R.string.overdue_include_undated)) },
                    )
                    TextButton(onClick = onRefreshOverdue, enabled = !state.isLoadingOverdue) {
                        Text(stringResource(R.string.action_refresh))
                    }
                }
                if (state.overdueError != null) {
                    ApiErrorBanner(error = state.overdueError, onDismiss = onRefreshOverdue)
                }
                state.overdueReport?.let { report ->
                    Text(
                        text = stringResource(
                            R.string.overdue_summary,
                            Formatters.currency(report.totalOverdueAmount ?: BigDecimal.ZERO),
                            report.overdueCustomerCount ?: 0,
                        ),
                        style = MaterialTheme.typography.bodySmall,
                        fontWeight = FontWeight.SemiBold,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                LazyColumn(
                    modifier = Modifier.weight(1f),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    val itemsList = state.overdueReport?.items.orEmpty()
                    if (itemsList.isEmpty()) {
                        item {
                            Text(
                                text = stringResource(R.string.overdue_none_found),
                                style = MaterialTheme.typography.bodyMedium,
                            )
                        }
                    } else {
                        items(itemsList, key = { it.saleId ?: it.customerUdhaariId ?: it.invoiceNumber.orEmpty() }) { bill ->
                            val isUdhaariItem = !bill.customerUdhaariId.isNullOrBlank() || bill.itemType.equals("Udhaari", ignoreCase = true)
                            Card(modifier = Modifier.fillMaxWidth()) {
                                Column(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(12.dp),
                                    verticalArrangement = Arrangement.spacedBy(4.dp),
                                ) {
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                    ) {
                                        Column(modifier = Modifier.weight(1f)) {
                                            Text(bill.customerName.orEmpty(), fontWeight = FontWeight.SemiBold)
                                            val typeBadge = if (isUdhaariItem) {
                                                " • ${stringResource(
                                                    if (bill.udhaariType == CustomerUdhaariTypes.CASH_GIVEN) R.string.udhaari_type_cash_given
                                                    else R.string.udhaari_type_unitemized,
                                                )}"
                                            } else {
                                                ""
                                            }
                                            Text(
                                                text = "${bill.invoiceNumber.orEmpty()} • ${bill.branchName.orEmpty()}$typeBadge",
                                                style = MaterialTheme.typography.bodySmall,
                                            )
                                            val dueText = if (!bill.dueDate.isNullOrBlank()) {
                                                stringResource(R.string.overdue_due_on, bill.dueDate)
                                            } else {
                                                stringResource(R.string.overdue_no_due_date)
                                            }
                                            Text(dueText, style = MaterialTheme.typography.bodySmall)
                                            if ((bill.daysOverdue ?: 0) > 0) {
                                                Text(
                                                    text = stringResource(R.string.overdue_days_badge, bill.daysOverdue ?: 0),
                                                    style = MaterialTheme.typography.bodySmall,
                                                    color = MaterialTheme.colorScheme.error,
                                                    fontWeight = FontWeight.Medium,
                                                )
                                            }
                                            if ((bill.reminderCount ?: 0) > 0 && !bill.lastReminderChannel.isNullOrBlank()) {
                                                Text(
                                                    text = stringResource(
                                                        R.string.overdue_last_reminded,
                                                        bill.lastReminderChannel,
                                                        bill.reminderCount ?: 0,
                                                    ),
                                                    style = MaterialTheme.typography.labelSmall,
                                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                )
                                            }
                                        }
                                        Column(horizontalAlignment = androidx.compose.ui.Alignment.End) {
                                            Text(
                                                text = Formatters.currency(bill.amountDue ?: BigDecimal.ZERO),
                                                fontWeight = FontWeight.Bold,
                                                color = MaterialTheme.colorScheme.error,
                                            )
                                            OutlinedButton(
                                                onClick = {
                                                    val cId = bill.customerId ?: return@OutlinedButton
                                                    onOpenReminderComposer(
                                                        cId,
                                                        bill.customerName.orEmpty(),
                                                        bill.customerPhone,
                                                        bill.saleId,
                                                        bill.invoiceNumber,
                                                        bill.suggestedMessage,
                                                        bill.customerUdhaariId,
                                                    )
                                                },
                                            ) {
                                                Text(stringResource(R.string.reminder_button))
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        val totalOverdueCount = state.overdueReport?.totalCount ?: itemsList.size
                        if (itemsList.size < totalOverdueCount) {
                            item(key = "overdue_load_more") {
                                OutlinedButton(
                                    onClick = onLoadMoreOverdue,
                                    enabled = !state.isLoadingOverdue,
                                    modifier = Modifier.fillMaxWidth(),
                                ) {
                                    Text(stringResource(R.string.overdue_load_more, itemsList.size, totalOverdueCount))
                                }
                            }
                        }
                    }
                }
            } else {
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
                        if (customerId.isNotBlank()) {
                            Row(
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                modifier = Modifier.padding(top = 4.dp),
                            ) {
                                OutlinedButton(
                                    onClick = { onOpenAddUdhaari(customerId, account.detail.name) },
                                ) {
                                    Text(stringResource(R.string.udhaari_add_button))
                                }
                                OutlinedButton(
                                    onClick = {
                                        onCloseCustomerAccount()
                                        onOpenCustomerSavings(customerId, account.detail.name)
                                    },
                                ) {
                                    Text(stringResource(R.string.customer_open_savings_button))
                                }
                            }
                        }
                        if ((account.creditBalance?.consolidatedBalance ?: account.detail.currentCreditBalance ?: BigDecimal.ZERO) > BigDecimal.ZERO && customerId.isNotBlank()) {
                            OutlinedButton(
                                onClick = {
                                    onOpenReminderComposer(
                                        customerId,
                                        account.detail.name.orEmpty(),
                                        account.detail.phone,
                                        null,
                                        null,
                                        null,
                                        null,
                                    )
                                },
                                modifier = Modifier.padding(top = 4.dp),
                            ) {
                                Text(stringResource(R.string.reminder_consolidated_button))
                            }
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
                                    if (!sale.dueDate.isNullOrBlank()) {
                                        Text(
                                            text = stringResource(R.string.sales_due_date_label, sale.dueDate),
                                            style = MaterialTheme.typography.labelSmall,
                                            color = MaterialTheme.colorScheme.secondary,
                                        )
                                    }
                                }
                                val saleId = sale.id
                                val pendingDraft = if (!saleId.isNullOrBlank()) state.pendingPayments[saleId] else null
                                val hasPendingRetry = pendingDraft != null
                                val isPendingInFlight = pendingDraft?.isInFlight == true
                                val canOfferNewPayment = sale.status.equals("Active", ignoreCase = true)
                                    && due > BigDecimal.ZERO
                                    && !saleId.isNullOrBlank()
                                Column(horizontalAlignment = androidx.compose.ui.Alignment.End) {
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
                                val canManageDueDateAndReminder = canOfferNewPayment
                                    && sale.invoiceType.equals("TaxInvoice", ignoreCase = true)
                                if (canManageDueDateAndReminder) {
                                    Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                                        TextButton(
                                            onClick = { dueDateTarget = Triple(customerId, saleId, sale.dueDate) },
                                        ) {
                                            Text(stringResource(R.string.due_date_set_button))
                                        }
                                        TextButton(
                                            onClick = {
                                                onOpenReminderComposer(
                                                    customerId,
                                                    account.detail.name.orEmpty(),
                                                    account.detail.phone,
                                                    saleId,
                                                    sale.invoiceNumber,
                                                    null,
                                                    null,
                                                )
                                            },
                                        ) {
                                            Text(stringResource(R.string.reminder_button))
                                        }
                                    }
                                }
                                }
                            }
                        }
                    }
                    item {
                        HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                        Text(stringResource(R.string.udhaari_section_title), fontWeight = FontWeight.SemiBold)
                    }
                    if (account.udhaariError != null) {
                        item {
                            Text(
                                text = stringResource(R.string.customer_section_load_error, account.udhaariError.message),
                                color = MaterialTheme.colorScheme.error,
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                    } else if (account.udhaari.isEmpty()) {
                        item {
                            Text(
                                text = stringResource(R.string.udhaari_section_empty),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    } else {
                        items(account.udhaari, key = { "u_${it.id ?: it.udhaariNumber.orEmpty()}" }) { ud ->
                            val isReversed = ud.isReversed == true
                            val typeBadge = stringResource(
                                if (ud.udhaariType == CustomerUdhaariTypes.CASH_GIVEN) R.string.udhaari_type_cash_given
                                else R.string.udhaari_type_unitemized,
                            )
                            val badgeSuffix = if (isReversed) " • ${stringResource(R.string.udhaari_badge_reversed)}" else ""
                            val dueAmt = ud.outstandingAmount ?: BigDecimal.ZERO
                            val allocAmt = ud.allocatedAmount ?: BigDecimal.ZERO
                            val branchSuffix = ud.branchName?.takeIf { it.isNotBlank() }?.let { " • $it" }.orEmpty()
                            Column(
                                modifier = Modifier.fillMaxWidth(),
                                verticalArrangement = Arrangement.spacedBy(2.dp),
                            ) {
                                Text(
                                    text = "${ud.udhaariNumber.orEmpty()} • $typeBadge$branchSuffix$badgeSuffix",
                                    style = MaterialTheme.typography.bodySmall,
                                    fontWeight = FontWeight.Medium,
                                )
                                Text(
                                    text = stringResource(
                                        R.string.udhaari_outstanding_row,
                                        Formatters.currency(dueAmt),
                                        Formatters.currency(allocAmt),
                                    ),
                                    style = MaterialTheme.typography.labelSmall,
                                    color = if (isReversed) MaterialTheme.colorScheme.onSurfaceVariant else MaterialTheme.colorScheme.error,
                                )
                                if (!ud.dueDate.isNullOrBlank()) {
                                    Text(
                                        text = stringResource(R.string.sales_due_date_label, ud.dueDate),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.secondary,
                                    )
                                }
                                if (!ud.notes.isNullOrBlank()) {
                                    Text(
                                        text = ud.notes,
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                                if (!isReversed && !ud.id.isNullOrBlank()) {
                                    Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                                        if (dueAmt > BigDecimal.ZERO) {
                                            TextButton(
                                                onClick = {
                                                    onOpenReminderComposer(
                                                        customerId,
                                                        account.detail.name.orEmpty(),
                                                        account.detail.phone,
                                                        null,
                                                        ud.udhaariNumber,
                                                        null,
                                                        ud.id,
                                                    )
                                                },
                                            ) {
                                                Text(stringResource(R.string.reminder_button))
                                            }
                                        }
                                        TextButton(onClick = { onOpenReverseUdhaari(ud) }) {
                                            Text(stringResource(R.string.udhaari_reverse_button))
                                        }
                                    }
                                }
                            }
                        }
                        val remainingUdhaari = account.udhaariTotalCount - account.udhaari.size
                        if (remainingUdhaari > 0) {
                            item {
                                TextButton(
                                    onClick = { onLoadMoreUdhaari(customerId) },
                                    enabled = !account.isLoadingMoreUdhaari,
                                ) {
                                    Text(stringResource(R.string.udhaari_load_more, remainingUdhaari))
                                }
                            }
                        }
                    }
                    val paymentsOverview = account.accountPaymentsOverview
                    if (paymentsOverview == null && account.accountPaymentsError != null) {
                        item {
                            HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                            Text(
                                text = stringResource(R.string.customer_section_load_error, account.accountPaymentsError.message),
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
                    } else if (paymentsOverview != null) {
                        val unallocatedTotal = paymentsOverview.totalUnallocated ?: BigDecimal.ZERO
                        val allPaymentItems = paymentsOverview.payments?.items.orEmpty()
                        val totalPaymentCount = paymentsOverview.payments?.totalCount ?: allPaymentItems.size
                        val paymentItems = allPaymentItems
                            .filter { (it.unallocatedAmount ?: BigDecimal.ZERO) > BigDecimal.ZERO }
                        val remainingPayments = totalPaymentCount - allPaymentItems.size
                        if (unallocatedTotal > BigDecimal.ZERO && (paymentItems.isNotEmpty() || remainingPayments > 0)) {
                            item {
                                HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                ) {
                                    Text(
                                        text = stringResource(
                                            R.string.udhaari_allocations_section_title,
                                            Formatters.currency(unallocatedTotal),
                                        ),
                                        fontWeight = FontWeight.SemiBold,
                                        modifier = Modifier.weight(1f),
                                    )
                                    TextButton(onClick = { onAllocateAllPaymentsFifo(customerId) }) {
                                        Text(stringResource(R.string.udhaari_allocate_all_fifo))
                                    }
                                }
                            }
                            items(paymentItems, key = { "ap_${it.id}" }) { pay ->
                                val pid = pay.id ?: return@items
                                val unalloc = pay.unallocatedAmount ?: BigDecimal.ZERO
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                ) {
                                    val payBranch = pay.branchName?.takeIf { it.isNotBlank() }?.let { " • $it" }.orEmpty()
                                    Text(
                                        text = "${pay.paymentDate.orEmpty()} • ${pay.paymentMode.orEmpty()}$payBranch (${Formatters.currency(unalloc)})",
                                        style = MaterialTheme.typography.bodySmall,
                                        modifier = Modifier.weight(1f),
                                    )
                                    Row(horizontalArrangement = Arrangement.spacedBy(2.dp)) {
                                        TextButton(onClick = { onAllocatePaymentFifo(customerId, pid) }) {
                                            Text(stringResource(R.string.udhaari_allocate_fifo))
                                        }
                                        TextButton(onClick = { onOpenAllocatePayment(pid, unalloc) }) {
                                            Text(stringResource(R.string.udhaari_allocate_manual))
                                        }
                                    }
                                }
                            }
                            if (remainingPayments > 0) {
                                item {
                                    TextButton(
                                        onClick = { onLoadMoreAccountPayments(customerId) },
                                        enabled = !account.isLoadingMorePayments,
                                    ) {
                                        Text(stringResource(R.string.udhaari_load_more, remainingPayments))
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
                            val entryLabel = when (entry.entryType) {
                                "ManualUdhaari" -> {
                                    val t = if (entry.udhaariType == CustomerUdhaariTypes.CASH_GIVEN) {
                                        stringResource(R.string.udhaari_type_cash_given)
                                    } else {
                                        stringResource(R.string.udhaari_type_unitemized)
                                    }
                                    val rev = if (entry.isUdhaariReversed == true) " • ${stringResource(R.string.udhaari_badge_reversed)}" else ""
                                    "${stringResource(R.string.udhaari_ledger_manual)} ($t$rev) ${entry.udhaariNumber.orEmpty()}".trim()
                                }
                                "ManualUdhaariReversal" ->
                                    "${stringResource(R.string.udhaari_ledger_reversal)} ${entry.udhaariNumber.orEmpty()}".trim()
                                else -> entry.entryType.orEmpty()
                            }
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Text(
                                    text = "$entryLabel (${entry.branchName ?: entry.entryDate.orEmpty()})",
                                    modifier = Modifier.weight(1f),
                                    style = MaterialTheme.typography.bodySmall,
                                )
                                Text(amountText, style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.Medium)
                            }
                        }
                    }
                    item {
                        HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                        Text(stringResource(R.string.reminder_history_header), fontWeight = FontWeight.SemiBold)
                    }
                    if (account.remindersError != null) {
                        item {
                            Text(
                                text = stringResource(R.string.customer_section_load_error, account.remindersError.message),
                                color = MaterialTheme.colorScheme.error,
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                    }
                    if (account.reminders.isEmpty() && account.remindersError == null) {
                        item {
                            Text(
                                text = stringResource(R.string.reminder_history_empty),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    } else if (account.reminders.isNotEmpty()) {
                        items(account.reminders.take(10), key = { it.id ?: "${it.channel}_${it.sentAt}" }) { rem ->
                            Column(modifier = Modifier.fillMaxWidth()) {
                                Text(
                                    text = stringResource(
                                        R.string.reminder_history_row,
                                        rem.channel.orEmpty(),
                                        rem.sentDate.orEmpty(),
                                        rem.sentByUserName.orEmpty(),
                                    ),
                                    style = MaterialTheme.typography.bodySmall,
                                    fontWeight = FontWeight.Medium,
                                )
                                val detailParts = buildList {
                                    if (!rem.invoiceNumber.isNullOrBlank()) add(rem.invoiceNumber)
                                    add(Formatters.currency(rem.amountDueSnapshot ?: BigDecimal.ZERO))
                                    if (!rem.notes.isNullOrBlank()) add(rem.notes)
                                }
                                Text(
                                    text = detailParts.joinToString(" • "),
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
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
                onReconcileRetry = { onReconcilePendingRetry(customerId, saleId) },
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

    val composer = state.reminderComposer
    if (composer != null) {
        val reminderAppUnavailableCopied = stringResource(R.string.reminder_app_unavailable_copied)
        PaymentReminderDialog(
            state = composer,
            onChannelChanged = { onUpdateReminderComposer(it, null, null) },
            onMessageChanged = { onUpdateReminderComposer(null, it, null) },
            onNotesChanged = { onUpdateReminderComposer(null, null, it) },
            onCopy = {
                PaymentReminderHelper.copyToClipboard(context, "Payment Reminder", composer.message)
            },
            onSend = { channel ->
                if (composer.handoffAttempted) {
                    // Retry logging with the preserved idempotency key without re-launching external app.
                    onSendReminder(composer, channel)
                } else {
                    val opened = PaymentReminderHelper.launchReminder(
                        context = context,
                        channel = channel,
                        rawPhone = composer.customerPhone,
                        message = composer.message,
                    )
                    if (!opened) {
                        android.widget.Toast.makeText(
                            context,
                            reminderAppUnavailableCopied,
                            android.widget.Toast.LENGTH_SHORT,
                        ).show()
                        return@PaymentReminderDialog
                    }
                    onSendReminder(composer, channel)
                }
            },
            onDismiss = onCloseReminderComposer,
        )
    }

    val dueTarget = dueDateTarget
    if (dueTarget != null) {
        SetDueDateDialog(
            initialDueDate = dueTarget.third.orEmpty(),
            onDismiss = { dueDateTarget = null },
            onSave = { newDue ->
                onUpdateSaleDueDate(dueTarget.first, dueTarget.second, newDue)
                dueDateTarget = null
            },
        )
    }

    val udhaariForm = state.udhaariForm
    if (udhaariForm != null) {
        AddUdhaariDialog(
            state = udhaariForm,
            isOnline = state.isOnline,
            customers = state.customers,
            accounts = state.paymentAccounts,
            activeBranchId = state.activeBranchId,
            onUpdate = onUpdateUdhaariForm,
            onUseExistingCustomer = onUseExistingCustomerForUdhaari,
            onSubmit = onSubmitUdhaari,
            onDismiss = onCloseAddUdhaari,
        )
    }

    val reverseDialog = state.reverseUdhaariDialog
    if (reverseDialog != null) {
        ReverseUdhaariDialog(
            state = reverseDialog,
            isOnline = state.isOnline,
            onReasonChanged = onUpdateReverseUdhaariReason,
            onConfirm = onConfirmReverseUdhaari,
            onDismiss = onCloseReverseUdhaari,
        )
    }

    val allocateDialog = state.allocatePaymentDialog
    val currentAccount = state.selectedAccount
    if (allocateDialog != null && currentAccount != null) {
        val cId = currentAccount.detail.id.orEmpty()
        AllocatePaymentDialog(
            state = allocateDialog,
            openSales = currentAccount.sales.filter {
                it.status.equals("Active", ignoreCase = true) && (it.balance ?: BigDecimal.ZERO) > BigDecimal.ZERO
            },
            openUdhaari = currentAccount.udhaari.filter {
                it.isReversed != true && (it.outstandingAmount ?: BigDecimal.ZERO) > BigDecimal.ZERO
            },
            remainingSalesCount = (currentAccount.salesTotalCount - currentAccount.sales.size).coerceAtLeast(0),
            isLoadingMoreSales = currentAccount.isLoadingMoreSales,
            onLoadMoreSales = { onLoadMoreSales(cId) },
            onSubmit = { lines -> onSubmitManualAllocation(cId, lines) },
            onDismiss = onCloseAllocatePayment,
        )
    }
}

@Composable
fun PaymentReminderDialog(
    state: ReminderComposerState,
    onChannelChanged: (String) -> Unit,
    onMessageChanged: (String) -> Unit,
    onNotesChanged: (String) -> Unit,
    onCopy: () -> Unit,
    onSend: (String) -> Unit,
    onDismiss: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = { if (!state.isLogging) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .padding(horizontal = 20.dp)
            .widthIn(max = 460.dp)
            .fillMaxWidth(),
        title = { Text(stringResource(R.string.reminder_dialog_title)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(
                    text = listOfNotNull(state.customerName, state.invoiceNumber, state.customerPhone)
                        .filter { it.isNotBlank() }
                        .joinToString(" • "),
                    style = MaterialTheme.typography.bodySmall,
                    fontWeight = FontWeight.Medium,
                )
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    FilterChip(
                        selected = state.channel == PaymentReminderChannels.WHATSAPP,
                        onClick = { onChannelChanged(PaymentReminderChannels.WHATSAPP) },
                        label = { Text(stringResource(R.string.reminder_channel_whatsapp)) },
                    )
                    FilterChip(
                        selected = state.channel == PaymentReminderChannels.SMS,
                        onClick = { onChannelChanged(PaymentReminderChannels.SMS) },
                        label = { Text(stringResource(R.string.reminder_channel_sms)) },
                    )
                }
                if (state.error != null) {
                    Text(
                        text = state.error.message,
                        color = MaterialTheme.colorScheme.error,
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
                OutlinedTextField(
                    value = state.message,
                    onValueChange = onMessageChanged,
                    enabled = !state.isLoading && !state.isLogging,
                    label = { Text(stringResource(R.string.reminder_message_label)) },
                    minLines = 4,
                    maxLines = 8,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = state.notes,
                    onValueChange = onNotesChanged,
                    enabled = !state.isLogging,
                    label = { Text(stringResource(R.string.reminder_notes_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                TextButton(onClick = onCopy, enabled = state.message.isNotBlank()) {
                    Text(stringResource(R.string.reminder_copy_message))
                }
                Button(
                    onClick = { onSend(state.channel) },
                    enabled = !state.isLoading && !state.isLogging && state.message.isNotBlank(),
                ) {
                    Text(
                        stringResource(
                            when {
                                state.handoffAttempted -> R.string.reminder_retry_log
                                state.channel == PaymentReminderChannels.SMS -> R.string.reminder_send_sms
                                else -> R.string.reminder_send_whatsapp
                            },
                        ),
                    )
                }
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !state.isLogging) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@Composable
fun SetDueDateDialog(
    initialDueDate: String,
    onDismiss: () -> Unit,
    onSave: (String?) -> Unit,
) {
    var dateText by remember(initialDueDate) { mutableStateOf(initialDueDate) }
    val today = java.time.LocalDate.now(java.time.ZoneId.of("Asia/Kolkata"))
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.due_date_dialog_title)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    listOf(7L to R.string.pos_due_date_7d, 15L to R.string.pos_due_date_15d, 30L to R.string.pos_due_date_30d)
                        .forEach { (days, labelRes) ->
                            FilterChip(
                                selected = dateText.trim() == today.plusDays(days).toString(),
                                onClick = { dateText = today.plusDays(days).toString() },
                                label = { Text(stringResource(labelRes)) },
                            )
                        }
                }
                OutlinedTextField(
                    value = dateText,
                    onValueChange = { dateText = it },
                    label = { Text(stringResource(R.string.due_date_field_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                TextButton(onClick = { onSave(null) }) {
                    Text(stringResource(R.string.due_date_clear_button))
                }
                Button(onClick = { onSave(dateText.trim().ifEmpty { null }) }) {
                    Text(stringResource(R.string.action_save))
                }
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
fun RecordBillPaymentDialog(
    saleId: String,
    initialAmountText: String = "",
    initialMode: String = "Cash",
    isPendingRetry: Boolean = false,
    isPendingInFlight: Boolean = false,
    isPendingExpired: Boolean = false,
    isSubmitting: Boolean = false,
    error: ApiError? = null,
    onReconcileRetry: () -> Unit = {},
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
