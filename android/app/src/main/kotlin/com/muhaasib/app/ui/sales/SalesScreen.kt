package com.muhaasib.app.ui.sales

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
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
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
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CompactSyncRow
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.KpiCard
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.dialogDefaultsFor
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.components.saleStatusPresentation
import com.muhaasib.app.ui.customers.RecordBillPaymentDialog
import com.muhaasib.app.ui.customers.SetDueDateDialog
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal

@OptIn(ExperimentalMaterial3Api::class)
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
    val locale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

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

    val totalDue = remember(state.sales) {
        state.sales.fold(BigDecimal.ZERO) { acc, s ->
            if (s.status.equals("Voided", ignoreCase = true) ||
                s.status.equals("Cancelled", ignoreCase = true) ||
                s.status.equals("Refunded", ignoreCase = true)
            ) {
                acc
            } else {
                acc.add(s.balance.max(BigDecimal.ZERO))
            }
        }
    }

    Column(modifier = modifier.fillMaxSize()) {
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
                onRefresh = onSyncSales,
            )

            if (state.error != null) {
                ApiErrorBanner(error = state.error, onDismiss = onDismissError, screenContext = "Sales")
            }
            if (state.listRefreshError != null) {
                ApiErrorBanner(error = state.listRefreshError, onDismiss = onDismissListRefreshError, screenContext = "Sales")
            }

            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .height(IntrinsicSize.Max),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                val salesDueScopeNote = when {
                    state.listRefreshError != null -> stringResource(R.string.kpi_stale)
                    state.searchQuery.isNotBlank() || state.dueOnly -> stringResource(R.string.kpi_scope_filtered)
                    else -> stringResource(R.string.kpi_scope_branch_loaded)
                }
                val salesDueTone = when {
                    state.listRefreshError != null -> StatusTone.WARNING
                    totalDue > BigDecimal.ZERO -> StatusTone.ERROR
                    else -> StatusTone.SUCCESS
                }
                KpiCard(
                    label = stringResource(R.string.sales_kpi_bills),
                    value = state.sales.size.toString(),
                    tone = StatusTone.PRIMARY,
                    modifier = Modifier
                        .weight(1f)
                        .fillMaxHeight(),
                )
                KpiCard(
                    label = stringResource(R.string.sales_kpi_due),
                    value = Formatters.currency(totalDue),
                    supportingText = salesDueScopeNote,
                    tone = salesDueTone,
                    modifier = Modifier
                        .weight(1f)
                        .fillMaxHeight(),
                )
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                OutlinedTextField(
                    value = state.searchQuery,
                    onValueChange = onSearchQueryChanged,
                    placeholder = {
                        Text(
                            text = stringResource(R.string.sales_search_hint),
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
                    modifier = Modifier.weight(1f),
                )
                FilterChip(
                    selected = state.dueOnly,
                    shape = MuhaasibShapeTokens.Pill,
                    onClick = { onDueOnlyChanged(!state.dueOnly) },
                    label = { Text(stringResource(R.string.sales_due_only), maxLines = 1, softWrap = false) },
                )
            }
        }

        PullToRefreshBox(
            isRefreshing = state.isSyncing,
            onRefresh = onSyncSales,
            modifier = Modifier
                .fillMaxWidth()
                .weight(1f),
        ) {
            LazyColumn(
                modifier = Modifier.fillMaxSize(),
                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (state.sales.isEmpty()) {
                    item(key = "sales-empty") {
                        EmptyState(
                            illustrationRes = R.drawable.ic_empty_inbox,
                            title = stringResource(R.string.sales_empty_title),
                            message = stringResource(R.string.sales_empty_message),
                        )
                    }
                } else {
                    items(state.sales, key = { it.id }) { sale ->
                        val statusInfo = saleStatusPresentation(sale.status, sale.balance, sale.amountPaid)
                        val friendlyDate = MuhaasibDateFormatters.friendlyDate(
                            isoDate = sale.saleDateIso,
                            locale = locale,
                            todayLabel = todayLabel,
                            yesterdayLabel = yesterdayLabel,
                        )
                        Surface(
                            shape = MaterialTheme.shapes.large,
                            color = MaterialTheme.colorScheme.surfaceContainerLow,
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(MaterialTheme.shapes.large)
                                .clickable(role = Role.Button) { onOpenSale(sale.id) },
                        ) {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(horizontal = 14.dp, vertical = 12.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(
                                    modifier = Modifier.weight(1f),
                                    verticalArrangement = Arrangement.spacedBy(4.dp),
                                ) {
                                    Text(
                                        text = sale.invoiceNumber,
                                        style = MaterialTheme.typography.titleSmall.withTabularNumerals(),
                                        fontWeight = FontWeight.SemiBold,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                    Text(
                                        text = listOf(
                                            sale.customerName.ifBlank { stringResource(R.string.pos_customer_walkin) },
                                            friendlyDate,
                                        ).filter { it.isNotBlank() }.joinToString(" · "),
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                    Row(
                                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        StatusPill(
                                            text = stringResource(statusInfo.labelRes),
                                            tone = statusInfo.tone,
                                            showDot = true,
                                        )
                                        if (sale.balance > BigDecimal.ZERO &&
                                            !sale.status.equals("Voided", ignoreCase = true) &&
                                            !sale.status.equals("Cancelled", ignoreCase = true) &&
                                            !sale.status.equals("Refunded", ignoreCase = true)
                                        ) {
                                            Text(
                                                text = stringResource(
                                                    R.string.sales_balance_due_inline,
                                                    Formatters.currency(sale.balance),
                                                ),
                                                style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                                color = MaterialTheme.colorScheme.error,
                                                fontWeight = FontWeight.Medium,
                                            )
                                        }
                                    }
                                }
                                Spacer(Modifier.width(10.dp))
                                CurrencyText(
                                    amount = sale.grandTotal,
                                    style = MaterialTheme.typography.titleMedium,
                                )
                            }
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
            val statusInfo = saleStatusPresentation(detail.status, due, detail.amountPaid)
            AlertDialog(
                onDismissRequest = onCloseSaleDetail,
                title = {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = stringResource(R.string.sales_detail_title, detail.invoiceNumber.orEmpty()),
                            style = MaterialTheme.typography.titleLarge.withTabularNumerals(),
                            modifier = Modifier.weight(1f),
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                        Spacer(Modifier.width(8.dp))
                        StatusPill(
                            text = stringResource(statusInfo.labelRes),
                            tone = statusInfo.tone,
                            showDot = true,
                        )
                    }
                },
                text = {
                    LazyColumn(
                        modifier = Modifier.heightIn(max = 420.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        item(key = "detail-summary") {
                            Surface(
                                shape = MaterialTheme.shapes.medium,
                                color = MaterialTheme.colorScheme.surfaceContainer,
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Column(
                                    modifier = Modifier.padding(12.dp),
                                    verticalArrangement = Arrangement.spacedBy(4.dp),
                                ) {
                                    Text(
                                        text = detail.customerName.orEmpty().ifBlank { stringResource(R.string.pos_customer_walkin) },
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                    Text(
                                        text = stringResource(R.string.pos_receipt_total, Formatters.currency(detail.grandTotal)),
                                        style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                                    )
                                    Text(
                                        text = stringResource(R.string.pos_receipt_paid, Formatters.currency(detail.amountPaid)),
                                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                    )
                                    Text(
                                        text = stringResource(R.string.pos_receipt_balance, Formatters.currency(due)),
                                        style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                                        fontWeight = FontWeight.Bold,
                                        color = if (due > BigDecimal.ZERO) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.onSurface,
                                    )
                                }
                            }
                            if (!detail.dueDate.isNullOrBlank()) {
                                val friendlyDue = MuhaasibDateFormatters.friendlyDate(
                                    isoDate = detail.dueDate,
                                    locale = locale,
                                    todayLabel = todayLabel,
                                    yesterdayLabel = yesterdayLabel,
                                )
                                Text(
                                    text = stringResource(R.string.sales_due_date_label, friendlyDue),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.secondary,
                                    modifier = Modifier.padding(top = 6.dp),
                                )
                            }
                            if (!detail.customerId.isNullOrBlank() &&
                                detail.invoiceType.equals("TaxInvoice", ignoreCase = true) &&
                                detail.status.equals("Active", ignoreCase = true) &&
                                due > BigDecimal.ZERO &&
                                !saleId.isNullOrBlank()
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
                            HorizontalDivider(modifier = Modifier.padding(vertical = 6.dp))
                            Text(
                                text = stringResource(R.string.sales_items_header),
                                style = MaterialTheme.typography.labelLarge,
                                color = MaterialTheme.colorScheme.primary,
                            )
                        }
                        items(detail.items.orEmpty(), key = { it.id ?: it.itemName.orEmpty() }) { item ->
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Text(
                                    text = "${item.itemName.orEmpty()} × ${item.qty ?: 0}",
                                    modifier = Modifier.weight(1f),
                                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                )
                                CurrencyText(
                                    amount = item.pricePerUnit,
                                    style = MaterialTheme.typography.bodySmall,
                                    fontWeight = FontWeight.Medium,
                                )
                            }
                        }
                        item(key = "payments-header") {
                            HorizontalDivider(modifier = Modifier.padding(vertical = 6.dp))
                            Text(
                                text = stringResource(R.string.sales_payments_header),
                                style = MaterialTheme.typography.labelLarge,
                                color = MaterialTheme.colorScheme.primary,
                            )
                        }
                        items(detail.payments.orEmpty(), key = { it.id ?: it.paymentMode.orEmpty() }) { p ->
                            val friendlyPayDate = MuhaasibDateFormatters.friendlyDate(
                                isoDate = p.paymentDate,
                                locale = locale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                            )
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Text(
                                    text = "${p.paymentMode.orEmpty()} · $friendlyPayDate",
                                    style = MaterialTheme.typography.bodySmall,
                                    modifier = Modifier.weight(1f),
                                )
                                CurrencyText(
                                    amount = p.amount,
                                    style = MaterialTheme.typography.bodySmall,
                                    fontWeight = FontWeight.Medium,
                                )
                            }
                        }
                    }
                },
                confirmButton = {
                    val pendingDraft = if (!saleId.isNullOrBlank()) state.pendingPayments[saleId] else null
                    val hasPendingRetry = pendingDraft != null
                    val isPendingInFlight = pendingDraft?.isInFlight == true
                    val canOfferNewPayment = detail.status.equals("Active", ignoreCase = true) &&
                        due > BigDecimal.ZERO &&
                        !saleId.isNullOrBlank()
                    if (hasPendingRetry || canOfferNewPayment) {
                        Button(
                            shape = MuhaasibShapeTokens.Pill,
                            onClick = {
                                onDismissPaymentError()
                                showPaymentDialog = true
                            },
                            enabled = !state.isSubmittingPayment &&
                                !isPendingInFlight &&
                                !state.isLoadingDetail &&
                                (!state.isDetailBalanceStale || hasPendingRetry),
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
