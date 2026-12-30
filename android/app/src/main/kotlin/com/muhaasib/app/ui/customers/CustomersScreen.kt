package com.muhaasib.app.ui.customers

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.NotificationsActive
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.CustomerUdhaariDto
import com.muhaasib.app.api.generated.models.PaymentAllocationLineInput
import com.muhaasib.app.data.repository.CustomerUdhaariTypes
import com.muhaasib.app.data.repository.DuplicatePhoneMatch
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CompactSyncRow
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.KpiCard
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.dialogDefaultsFor
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.pos.NewCustomerDialog
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal

@OptIn(ExperimentalMaterial3Api::class)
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
    isActive: Boolean = true,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val locale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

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

    val totalDue = remember(state.customers) {
        state.customers.fold(BigDecimal.ZERO) { acc, c ->
            acc.add(c.currentCreditBalance.max(BigDecimal.ZERO))
        }
    }

    val fabAddCustomerLabel = stringResource(R.string.customers_add_button)
    ScreenFabContainer(
        modifier = modifier.fillMaxSize(),
        fabSpec = if (isActive) {
            RootFabSpec(
                icon = Icons.Default.Add,
                contentDescription = fabAddCustomerLabel,
                onClick = { showCreateDialog = true },
            )
        } else {
            null
        },
    ) {
        Column(modifier = Modifier.fillMaxSize()) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 12.dp, vertical = 6.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                CompactSyncRow(
                    isOnline = state.isOnline,
                    isSyncing = state.isSyncing,
                    lastSyncedEpochMs = state.lastSyncedMs,
                    onRefresh = onSyncCustomers,
                )

                if (state.createError != null) {
                    ApiErrorBanner(error = state.createError, onDismiss = onDismissCreateError, screenContext = "Customers")
                }
                if (state.error != null) {
                    ApiErrorBanner(error = state.error, onDismiss = onDismissError, screenContext = "Customers")
                }
                if (state.listRefreshError != null) {
                    ApiErrorBanner(
                        error = state.listRefreshError.copy(
                            message = stringResource(R.string.customers_list_refresh_warning, state.listRefreshError.message),
                        ),
                        onDismiss = onDismissListRefreshError,
                        actionLabel = stringResource(R.string.action_retry_sync),
                        onAction = onSyncCustomers,
                        screenContext = "Customers",
                    )
                }

                // Hero KPI strip with explicit scope and unavailable/stale differentiation
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(IntrinsicSize.Max),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    val overdueReport = state.overdueReport
                    val countText = if (state.showOverdueTab) {
                        overdueReport?.overdueCustomerCount?.toString() ?: "—"
                    } else {
                        state.customers.size.toString()
                    }
                    val countTone = if (state.showOverdueTab && overdueReport == null) {
                        StatusTone.NEUTRAL
                    } else {
                        StatusTone.PRIMARY
                    }
                    val dueValueText = if (state.showOverdueTab) {
                        overdueReport?.let { Formatters.currency(it.totalOverdueAmount ?: BigDecimal.ZERO) } ?: "—"
                    } else {
                        Formatters.currency(totalDue)
                    }
                    val dueTone = when {
                        state.showOverdueTab && overdueReport == null -> StatusTone.NEUTRAL
                        state.showOverdueTab && state.overdueError != null -> StatusTone.WARNING
                        !state.showOverdueTab && state.listRefreshError != null -> StatusTone.WARNING
                        state.showOverdueTab && (overdueReport?.totalOverdueAmount ?: BigDecimal.ZERO) > BigDecimal.ZERO -> StatusTone.ERROR
                        !state.showOverdueTab && totalDue > BigDecimal.ZERO -> StatusTone.ERROR
                        else -> StatusTone.SUCCESS
                    }
                    val dueScopeNote = when {
                        state.showOverdueTab && overdueReport == null && state.overdueError != null ->
                            stringResource(R.string.kpi_unavailable)
                        state.showOverdueTab && overdueReport == null -> null
                        state.showOverdueTab && state.overdueError != null ->
                            stringResource(R.string.kpi_stale)
                        state.showOverdueTab ->
                            stringResource(R.string.kpi_scope_overdue_report)
                        state.listRefreshError != null ->
                            stringResource(R.string.kpi_stale)
                        state.searchQuery.isNotBlank() ->
                            stringResource(R.string.kpi_scope_filtered)
                        else ->
                            stringResource(R.string.kpi_scope_loaded)
                    }
                    KpiCard(
                        label = stringResource(R.string.customers_kpi_total),
                        value = countText,
                        tone = countTone,
                        modifier = Modifier
                            .weight(1f)
                            .fillMaxHeight(),
                    )
                    KpiCard(
                        label = stringResource(R.string.customers_kpi_due),
                        value = dueValueText,
                        supportingText = dueScopeNote,
                        tone = dueTone,
                        modifier = Modifier
                            .weight(1f)
                            .fillMaxHeight(),
                    )
                }

                // Segmented All / Overdue switcher + quick Add Udhaari
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    SingleChoiceSegmentedButtonRow(modifier = Modifier.weight(1f)) {
                        SegmentedButton(
                            selected = !state.showOverdueTab,
                            onClick = { onSelectOverdueTab(false) },
                            shape = SegmentedButtonDefaults.itemShape(index = 0, count = 2),
                            label = {
                                Text(
                                    text = stringResource(R.string.customers_tab_all),
                                    maxLines = 1,
                                    softWrap = false,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            },
                        )
                        SegmentedButton(
                            selected = state.showOverdueTab,
                            onClick = { onSelectOverdueTab(true) },
                            shape = SegmentedButtonDefaults.itemShape(index = 1, count = 2),
                            label = {
                                Text(
                                    text = stringResource(R.string.customers_tab_overdue),
                                    maxLines = 1,
                                    softWrap = false,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            },
                        )
                    }
                    FilledTonalButton(
                        onClick = { onOpenAddUdhaari(null, null) },
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 44.dp),
                    ) {
                        Text(
                            text = stringResource(R.string.udhaari_add_button),
                            maxLines = 1,
                            softWrap = false,
                        )
                    }
                }

                OutlinedTextField(
                    value = state.searchQuery,
                    onValueChange = onSearchQueryChanged,
                    placeholder = {
                        Text(
                            text = stringResource(R.string.customers_search_hint),
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    },
                    leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                    trailingIcon = {
                        if (state.searchQuery.isNotEmpty()) {
                            IconButton(onClick = { onSearchQueryChanged("") }) {
                                Icon(
                                    imageVector = Icons.Default.Close,
                                    contentDescription = stringResource(R.string.pos_clear_search_desc),
                                )
                            }
                        }
                    },
                    singleLine = true,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.fillMaxWidth(),
                )

                if (state.showOverdueTab) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        FilterChip(
                            selected = state.includeUpcoming,
                            shape = MuhaasibShapeTokens.Pill,
                            onClick = { onSetOverdueFilters(!state.includeUpcoming, state.includeWithoutDueDate) },
                            label = { Text(stringResource(R.string.overdue_include_upcoming), maxLines = 1) },
                        )
                        FilterChip(
                            selected = state.includeWithoutDueDate,
                            shape = MuhaasibShapeTokens.Pill,
                            onClick = { onSetOverdueFilters(state.includeUpcoming, !state.includeWithoutDueDate) },
                            label = { Text(stringResource(R.string.overdue_include_undated), maxLines = 1) },
                        )
                        Spacer(Modifier.weight(1f))
                        IconButton(
                            onClick = onRefreshOverdue,
                            enabled = !state.isLoadingOverdue,
                            modifier = Modifier.size(48.dp),
                        ) {
                            Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                        }
                    }
                    if (state.overdueError != null) {
                        ApiErrorBanner(error = state.overdueError, onDismiss = onRefreshOverdue, screenContext = "Overdue Bills")
                    }
                }
            }

            PullToRefreshBox(
                isRefreshing = if (state.showOverdueTab) state.isLoadingOverdue else state.isSyncing,
                onRefresh = { if (state.showOverdueTab) onRefreshOverdue() else onSyncCustomers() },
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f),
            ) {
                if (state.showOverdueTab) {
                    val itemsList = state.overdueReport?.items.orEmpty()
                    LazyColumn(
                        modifier = Modifier.fillMaxSize(),
                        contentPadding = PaddingValues(start = 12.dp, end = 12.dp, top = 4.dp, bottom = 88.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        if (itemsList.isEmpty()) {
                            item(key = "overdue-empty") {
                                EmptyState(
                                    illustrationRes = R.drawable.ic_empty_inbox,
                                    title = stringResource(R.string.customers_empty_overdue_title),
                                    message = stringResource(R.string.customers_empty_overdue_message),
                                )
                            }
                        } else {
                            items(itemsList, key = { it.saleId ?: it.customerUdhaariId ?: it.invoiceNumber.orEmpty() }) { bill ->
                                val isUdhaariItem = !bill.customerUdhaariId.isNullOrBlank() ||
                                    bill.itemType.equals("Udhaari", ignoreCase = true)
                                val typeBadge = if (isUdhaariItem) {
                                    " · ${stringResource(
                                        if (bill.udhaariType == CustomerUdhaariTypes.CASH_GIVEN) R.string.udhaari_type_cash_given
                                        else R.string.udhaari_type_unitemized,
                                    )}"
                                } else {
                                    ""
                                }
                                val dueText = if (!bill.dueDate.isNullOrBlank()) {
                                    val friendly = MuhaasibDateFormatters.friendlyDate(
                                        isoDate = bill.dueDate,
                                        locale = locale,
                                        todayLabel = todayLabel,
                                        yesterdayLabel = yesterdayLabel,
                                    )
                                    stringResource(R.string.overdue_due_on, friendly)
                                } else {
                                    stringResource(R.string.overdue_no_due_date)
                                }

                                Surface(
                                    shape = MaterialTheme.shapes.large,
                                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                                    modifier = Modifier.fillMaxWidth(),
                                ) {
                                    Row(
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .padding(14.dp),
                                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                                        verticalAlignment = Alignment.Top,
                                    ) {
                                        InitialsAvatar(name = bill.customerName.orEmpty(), size = 40.dp)
                                        Column(
                                            modifier = Modifier.weight(1f),
                                            verticalArrangement = Arrangement.spacedBy(4.dp),
                                        ) {
                                            Text(
                                                text = bill.customerName.orEmpty(),
                                                style = MaterialTheme.typography.titleSmall,
                                                fontWeight = FontWeight.SemiBold,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                            Text(
                                                text = "${bill.invoiceNumber.orEmpty()} · ${bill.branchName.orEmpty()}$typeBadge",
                                                style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                            Text(
                                                text = dueText,
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                            if ((bill.daysOverdue ?: 0) > 0) {
                                                StatusPill(
                                                    text = stringResource(R.string.overdue_days_badge, bill.daysOverdue ?: 0),
                                                    tone = StatusTone.ERROR,
                                                    showDot = true,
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
                                        Column(
                                            horizontalAlignment = Alignment.End,
                                            verticalArrangement = Arrangement.spacedBy(8.dp),
                                        ) {
                                            CurrencyText(
                                                amount = bill.amountDue ?: BigDecimal.ZERO,
                                                style = MaterialTheme.typography.titleSmall,
                                                color = MaterialTheme.colorScheme.error,
                                            )
                                            OutlinedButton(
                                                shape = MuhaasibShapeTokens.Pill,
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
                                                Icon(
                                                    Icons.Default.NotificationsActive,
                                                    contentDescription = null,
                                                    modifier = Modifier.size(16.dp),
                                                )
                                                Spacer(Modifier.width(4.dp))
                                                Text(stringResource(R.string.reminder_button), maxLines = 1)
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
                                        shape = MuhaasibShapeTokens.Pill,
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
                        modifier = Modifier.fillMaxSize(),
                        contentPadding = PaddingValues(start = 12.dp, end = 12.dp, top = 4.dp, bottom = 88.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        if (state.customers.isEmpty()) {
                            item(key = "customers-empty") {
                                EmptyState(
                                    illustrationRes = R.drawable.ic_empty_accounts,
                                    title = stringResource(R.string.customers_empty_title),
                                    message = stringResource(R.string.customers_empty_message),
                                    actionLabel = fabAddCustomerLabel,
                                    onAction = { showCreateDialog = true },
                                )
                            }
                        } else {
                            items(state.customers, key = { it.id }) { customer ->
                                val hasDue = customer.currentCreditBalance > BigDecimal.ZERO
                                Surface(
                                    shape = MaterialTheme.shapes.large,
                                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .clip(MaterialTheme.shapes.large)
                                        .clickable(role = Role.Button) { onOpenCustomer(customer.id) },
                                ) {
                                    Row(
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .padding(horizontal = 14.dp, vertical = 12.dp),
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                                    ) {
                                        InitialsAvatar(name = customer.name, size = 42.dp)
                                        Column(
                                            modifier = Modifier.weight(1f),
                                            verticalArrangement = Arrangement.spacedBy(2.dp),
                                        ) {
                                            Text(
                                                text = customer.name,
                                                style = MaterialTheme.typography.titleSmall,
                                                fontWeight = FontWeight.SemiBold,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                            if (!customer.phone.isNullOrBlank()) {
                                                Text(
                                                    text = customer.phone,
                                                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                )
                                            }
                                            Text(
                                                text = stringResource(
                                                    R.string.customer_purchases_label,
                                                    Formatters.currency(customer.totalPurchases),
                                                ),
                                                style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                            )
                                        }
                                        if (state.isLoadingAccount && state.openingCustomerId == customer.id) {
                                            MuhaasibLoadingIndicator(size = 20.dp)
                                        }
                                        if (hasDue) {
                                            StatusPill(
                                                text = stringResource(
                                                    R.string.customer_due_label,
                                                    Formatters.currency(customer.currentCreditBalance),
                                                ),
                                                tone = StatusTone.ERROR,
                                                showDot = true,
                                            )
                                        } else {
                                            StatusPill(
                                                text = stringResource(R.string.customers_settled_badge),
                                                tone = StatusTone.SUCCESS,
                                            )
                                        }
                                    }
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
    if (account == null && state.isLoadingAccount && state.openingCustomerId != null) {
        val cachedOpening = state.openingCustomer
            ?: state.customers.firstOrNull { it.id == state.openingCustomerId }
        CustomerAccountLoadingDialog(
            customer = cachedOpening,
            onClose = onCloseCustomerAccount,
        )
    } else if (account != null) {
        val customerId = account.detail.id.orEmpty()
        val saleId = paymentTargetSaleId
        if (saleId == null) {
            CustomerAccountDialog(
                account = account,
                pendingPayments = state.pendingPayments,
                isSubmittingPayment = state.isSubmittingPayment,
                isLoadingAccount = state.isLoadingAccount,
                globalError = state.error,
                onRetryLoadAccount = { onOpenCustomer(customerId) },
                onOpenAddUdhaari = onOpenAddUdhaari,
                onOpenCustomerSavings = onOpenCustomerSavings,
                onOpenReminderComposer = onOpenReminderComposer,
                onOpenPaymentForSale = { targetSaleId ->
                    onDismissPaymentError()
                    paymentTargetSaleId = targetSaleId
                },
                onEditSaleDueDate = { cId, sId, due -> dueDateTarget = Triple(cId, sId, due) },
                onOpenReverseUdhaari = onOpenReverseUdhaari,
                onLoadMoreUdhaari = onLoadMoreUdhaari,
                onAllocateAllPaymentsFifo = onAllocateAllPaymentsFifo,
                onAllocatePaymentFifo = onAllocatePaymentFifo,
                onOpenAllocatePayment = onOpenAllocatePayment,
                onLoadMoreAccountPayments = onLoadMoreAccountPayments,
                onClose = onCloseCustomerAccount,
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

    state.reminderComposer?.let { composer ->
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

    dueDateTarget?.let { dueTarget ->
        SetDueDateDialog(
            initialDueDate = dueTarget.third.orEmpty(),
            onDismiss = { dueDateTarget = null },
            onSave = { newDue ->
                onUpdateSaleDueDate(dueTarget.first, dueTarget.second, newDue)
                dueDateTarget = null
            },
        )
    }

    state.udhaariForm?.let { udhaariForm ->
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

    state.reverseUdhaariDialog?.let { reverseDialog ->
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
