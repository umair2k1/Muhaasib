package com.muhaasib.app.ui.customers

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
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
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.CustomerUdhaariDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.repository.CustomerUdhaariTypes
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLinearLoadingIndicator
import com.muhaasib.app.ui.components.PendingPaymentDraft
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.components.saleStatusPresentation
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.time.LocalDate
import java.time.ZoneId

@Composable
internal fun CustomerAccountLoadingDialog(
    customer: CustomerCacheEntity?,
    onClose: () -> Unit,
) {
    val displayName = customer?.name?.takeIf { it.isNotBlank() }
        ?: stringResource(R.string.customer_detail_title)
    val cachedBalance = customer?.currentCreditBalance

    AlertDialog(
        onDismissRequest = onClose,
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 560.dp),
        title = {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                InitialsAvatar(name = displayName, size = 44.dp)
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = displayName,
                        style = MaterialTheme.typography.titleLarge,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    customer?.phone?.takeIf { it.isNotBlank() }?.let { phone ->
                        Text(
                            text = phone,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }
        },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                MuhaasibLinearLoadingIndicator()
                Text(
                    text = stringResource(R.string.customer_account_loading),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                if (cachedBalance != null) {
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.surfaceContainerHigh,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(14.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            Text(
                                text = stringResource(
                                    R.string.customer_consolidated_due,
                                    Formatters.currency(cachedBalance),
                                ),
                                style = MaterialTheme.typography.titleMedium.withTabularNumerals(),
                                fontWeight = FontWeight.Bold,
                            )
                            Text(
                                text = stringResource(R.string.customer_account_cached_due_hint),
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                }
                SkeletonListPlaceholder(rowCount = 3)
            }
        },
        confirmButton = {
            TextButton(onClick = onClose) {
                Text(stringResource(R.string.action_close))
            }
        },
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun CustomerAccountDialog(
    account: CustomerAccountView,
    pendingPayments: Map<String, PendingPaymentDraft>,
    isSubmittingPayment: Boolean,
    isLoadingAccount: Boolean,
    globalError: ApiError?,
    onRetryLoadAccount: () -> Unit,
    onOpenAddUdhaari: (customerId: String, customerName: String?) -> Unit,
    onOpenCustomerSavings: (customerId: String, customerName: String?) -> Unit,
    onOpenReminderComposer: (
        customerId: String,
        customerName: String,
        customerPhone: String?,
        saleId: String?,
        invoiceNumber: String?,
        prefilledMessage: String?,
        customerUdhaariId: String?,
    ) -> Unit,
    onOpenPaymentForSale: (saleId: String) -> Unit,
    onEditSaleDueDate: (customerId: String, saleId: String, currentDueDate: String?) -> Unit,
    onOpenReverseUdhaari: (CustomerUdhaariDto) -> Unit,
    onLoadMoreUdhaari: (customerId: String) -> Unit,
    onAllocateAllPaymentsFifo: (customerId: String) -> Unit,
    onAllocatePaymentFifo: (customerId: String, paymentId: String) -> Unit,
    onOpenAllocatePayment: (paymentId: String, remaining: BigDecimal) -> Unit,
    onLoadMoreAccountPayments: (customerId: String) -> Unit,
    onClose: () -> Unit,
) {
    val customerId = account.detail.id.orEmpty()
    val locale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)
    val consolidatedDue = account.creditBalance?.consolidatedBalance
        ?: account.detail.currentCreditBalance
        ?: BigDecimal.ZERO

    AlertDialog(
        onDismissRequest = onClose,
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 560.dp),
        title = {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                InitialsAvatar(
                    name = account.detail.name ?: stringResource(R.string.customer_detail_title),
                    size = 44.dp,
                )
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = account.detail.name ?: stringResource(R.string.customer_detail_title),
                        style = MaterialTheme.typography.titleLarge,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    account.detail.phone?.takeIf { it.isNotBlank() }?.let { phone ->
                        Text(
                            text = phone,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }
        },
        text = {
            LazyColumn(
                modifier = Modifier.heightIn(max = 460.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                item(key = "summary-hero") {
                    if (isLoadingAccount) {
                        MuhaasibLinearLoadingIndicator(modifier = Modifier.padding(bottom = 8.dp))
                    }
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = if (consolidatedDue > BigDecimal.ZERO) {
                            MaterialTheme.colorScheme.errorContainer
                        } else {
                            MaterialTheme.colorScheme.primaryContainer
                        },
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(14.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            Text(
                                text = stringResource(
                                    R.string.customer_consolidated_due,
                                    Formatters.currency(consolidatedDue),
                                ),
                                style = MaterialTheme.typography.titleMedium.withTabularNumerals(),
                                fontWeight = FontWeight.Bold,
                            )
                            account.detail.creditLimit?.let {
                                Text(
                                    text = stringResource(R.string.customer_credit_limit, Formatters.currency(it)),
                                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                )
                            }
                        }
                    }

                    if (account.balanceError != null) {
                        Text(
                            text = stringResource(R.string.customer_section_load_error, account.balanceError.message),
                            color = MaterialTheme.colorScheme.error,
                            style = MaterialTheme.typography.bodySmall,
                            modifier = Modifier.padding(top = 6.dp),
                        )
                        TextButton(
                            onClick = onRetryLoadAccount,
                            enabled = !isSubmittingPayment && !isLoadingAccount,
                        ) {
                            Text(stringResource(R.string.action_retry))
                        }
                    }

                    if (customerId.isNotBlank()) {
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                            modifier = Modifier.padding(top = 10.dp),
                        ) {
                            OutlinedButton(
                                onClick = { onOpenAddUdhaari(customerId, account.detail.name) },
                                shape = MuhaasibShapeTokens.Pill,
                            ) {
                                Text(stringResource(R.string.udhaari_add_button))
                            }
                            OutlinedButton(
                                onClick = {
                                    onClose()
                                    onOpenCustomerSavings(customerId, account.detail.name)
                                },
                                shape = MuhaasibShapeTokens.Pill,
                            ) {
                                Text(stringResource(R.string.customer_open_savings_button))
                            }
                            if (consolidatedDue > BigDecimal.ZERO) {
                                OutlinedButton(
                                    shape = MuhaasibShapeTokens.Pill,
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
                                ) {
                                    Text(stringResource(R.string.reminder_consolidated_button))
                                }
                            }
                        }
                    }

                    val dialogError = account.accountRefreshError ?: globalError
                    if (dialogError != null) {
                        Text(
                            text = dialogError.message,
                            color = MaterialTheme.colorScheme.error,
                            style = MaterialTheme.typography.bodySmall,
                            modifier = Modifier.padding(top = 6.dp),
                        )
                        if (account.accountRefreshError != null) {
                            TextButton(
                                onClick = onRetryLoadAccount,
                                enabled = !isSubmittingPayment && !isLoadingAccount,
                            ) {
                                Text(stringResource(R.string.action_retry))
                            }
                        }
                    }
                    HorizontalDivider(modifier = Modifier.padding(top = 10.dp, bottom = 2.dp))
                    Text(
                        text = stringResource(R.string.customer_recent_sales),
                        style = MaterialTheme.typography.labelLarge,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }

                if (account.salesError != null) {
                    item(key = "sales-error") {
                        Text(
                            text = stringResource(R.string.customer_section_load_error, account.salesError.message),
                            color = MaterialTheme.colorScheme.error,
                            style = MaterialTheme.typography.bodySmall,
                        )
                        TextButton(
                            onClick = onRetryLoadAccount,
                            enabled = !isSubmittingPayment && !isLoadingAccount,
                        ) {
                            Text(stringResource(R.string.action_retry))
                        }
                    }
                } else if (account.sales.isEmpty()) {
                    item(key = "sales-empty") {
                        Text(
                            text = stringResource(R.string.customer_no_recent_sales),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                } else {
                    items(account.sales.take(10), key = { it.id ?: it.invoiceNumber.orEmpty() }) { sale ->
                        val due = sale.balance ?: BigDecimal.ZERO
                        val statusInfo = saleStatusPresentation(sale.status, due, sale.amountPaid)
                        val saleId = sale.id
                        val pendingDraft = if (!saleId.isNullOrBlank()) pendingPayments[saleId] else null
                        val hasPendingRetry = pendingDraft != null
                        val isPendingInFlight = pendingDraft?.isInFlight == true
                        val canOfferNewPayment = sale.status.equals("Active", ignoreCase = true) &&
                            due > BigDecimal.ZERO &&
                            !saleId.isNullOrBlank()

                        Surface(
                            shape = MaterialTheme.shapes.medium,
                            color = MaterialTheme.colorScheme.surfaceContainer,
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Column(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(10.dp),
                                verticalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Text(
                                        text = sale.invoiceNumber.orEmpty(),
                                        style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                                        fontWeight = FontWeight.SemiBold,
                                        modifier = Modifier.weight(1f),
                                    )
                                    StatusPill(
                                        text = stringResource(statusInfo.labelRes),
                                        tone = statusInfo.tone,
                                        showDot = true,
                                    )
                                }
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(
                                            text = stringResource(
                                                R.string.sales_balance_due_inline,
                                                Formatters.currency(due),
                                            ),
                                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                            color = if (due > BigDecimal.ZERO) {
                                                MaterialTheme.colorScheme.error
                                            } else {
                                                MaterialTheme.colorScheme.onSurfaceVariant
                                            },
                                        )
                                        if (!sale.dueDate.isNullOrBlank()) {
                                            val friendlyDue = MuhaasibDateFormatters.friendlyDate(
                                                isoDate = sale.dueDate,
                                                locale = locale,
                                                todayLabel = todayLabel,
                                                yesterdayLabel = yesterdayLabel,
                                            )
                                            Text(
                                                text = stringResource(R.string.sales_due_date_label, friendlyDue),
                                                style = MaterialTheme.typography.labelSmall,
                                                color = MaterialTheme.colorScheme.secondary,
                                            )
                                        }
                                    }
                                    if ((hasPendingRetry || canOfferNewPayment) && !saleId.isNullOrBlank()) {
                                        OutlinedButton(
                                            shape = MuhaasibShapeTokens.Pill,
                                            onClick = { onOpenPaymentForSale(saleId) },
                                            enabled = !isSubmittingPayment &&
                                                !isPendingInFlight &&
                                                !isLoadingAccount &&
                                                (!account.requiresBalanceRefresh || hasPendingRetry),
                                        ) {
                                            Text(
                                                stringResource(
                                                    if (hasPendingRetry) R.string.retry_payment_button else R.string.record_payment_button,
                                                ),
                                            )
                                        }
                                    }
                                }
                                if (canOfferNewPayment && sale.invoiceType.equals("TaxInvoice", ignoreCase = true)) {
                                    Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                                        TextButton(
                                            onClick = { onEditSaleDueDate(customerId, saleId, sale.dueDate) },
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

                item(key = "udhaari-header") {
                    HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                    Text(
                        text = stringResource(R.string.udhaari_section_title),
                        style = MaterialTheme.typography.labelLarge,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }
                if (account.udhaariError != null) {
                    item(key = "udhaari-error") {
                        Text(
                            text = stringResource(R.string.customer_section_load_error, account.udhaariError.message),
                            color = MaterialTheme.colorScheme.error,
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                } else if (account.udhaari.isEmpty()) {
                    item(key = "udhaari-empty") {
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
                        val dueAmt = ud.outstandingAmount ?: BigDecimal.ZERO
                        val allocAmt = ud.allocatedAmount ?: BigDecimal.ZERO
                        val branchSuffix = ud.branchName?.takeIf { it.isNotBlank() }?.let { " · $it" }.orEmpty()

                        Surface(
                            shape = MaterialTheme.shapes.medium,
                            color = MaterialTheme.colorScheme.surfaceContainer,
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Column(
                                modifier = Modifier.padding(10.dp),
                                verticalArrangement = Arrangement.spacedBy(3.dp),
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Text(
                                        text = "${ud.udhaariNumber.orEmpty()} · $typeBadge$branchSuffix",
                                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                        fontWeight = FontWeight.Medium,
                                        modifier = Modifier.weight(1f),
                                    )
                                    if (isReversed) {
                                        StatusPill(
                                            text = stringResource(R.string.udhaari_badge_reversed),
                                            tone = StatusTone.NEUTRAL,
                                        )
                                    }
                                }
                                Text(
                                    text = stringResource(
                                        R.string.udhaari_outstanding_row,
                                        Formatters.currency(dueAmt),
                                        Formatters.currency(allocAmt),
                                    ),
                                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                    color = if (isReversed) MaterialTheme.colorScheme.onSurfaceVariant else MaterialTheme.colorScheme.error,
                                )
                                if (!ud.dueDate.isNullOrBlank()) {
                                    val friendlyDue = MuhaasibDateFormatters.friendlyDate(
                                        isoDate = ud.dueDate,
                                        locale = locale,
                                        todayLabel = todayLabel,
                                        yesterdayLabel = yesterdayLabel,
                                    )
                                    Text(
                                        text = stringResource(R.string.sales_due_date_label, friendlyDue),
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
                    }
                    val remainingUdhaari = account.udhaariTotalCount - account.udhaari.size
                    if (remainingUdhaari > 0) {
                        item(key = "udhaari-more") {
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
                    item(key = "acct-pay-error") {
                        HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                        Text(
                            text = stringResource(R.string.customer_section_load_error, account.accountPaymentsError.message),
                            color = MaterialTheme.colorScheme.error,
                            style = MaterialTheme.typography.bodySmall,
                        )
                        TextButton(
                            onClick = onRetryLoadAccount,
                            enabled = !isSubmittingPayment && !isLoadingAccount,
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
                        item(key = "acct-pay-header") {
                            HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    text = stringResource(
                                        R.string.udhaari_allocations_section_title,
                                        Formatters.currency(unallocatedTotal),
                                    ),
                                    style = MaterialTheme.typography.labelLarge.withTabularNumerals(),
                                    color = MaterialTheme.colorScheme.primary,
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
                            val payBranch = pay.branchName?.takeIf { it.isNotBlank() }?.let { " · $it" }.orEmpty()
                            val friendlyPayDate = MuhaasibDateFormatters.friendlyDate(
                                isoDate = pay.paymentDate,
                                locale = locale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                            )
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    text = "$friendlyPayDate · ${pay.paymentMode.orEmpty()}$payBranch (${Formatters.currency(unalloc)})",
                                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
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
                            item(key = "acct-pay-more") {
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

                item(key = "ledger-header") {
                    HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                    Text(
                        text = stringResource(R.string.customer_recent_ledger),
                        style = MaterialTheme.typography.labelLarge,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }
                if (account.ledgerError != null) {
                    item(key = "ledger-error") {
                        Text(
                            text = stringResource(R.string.customer_section_load_error, account.ledgerError.message),
                            color = MaterialTheme.colorScheme.error,
                            style = MaterialTheme.typography.bodySmall,
                        )
                        TextButton(
                            onClick = onRetryLoadAccount,
                            enabled = !isSubmittingPayment && !isLoadingAccount,
                        ) {
                            Text(stringResource(R.string.action_retry))
                        }
                    }
                } else if (account.ledger.isEmpty()) {
                    item(key = "ledger-empty") {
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
                                val rev = if (entry.isUdhaariReversed == true) " · ${stringResource(R.string.udhaari_badge_reversed)}" else ""
                                "${stringResource(R.string.udhaari_ledger_manual)} ($t$rev) ${entry.udhaariNumber.orEmpty()}".trim()
                            }
                            "ManualUdhaariReversal" ->
                                "${stringResource(R.string.udhaari_ledger_reversal)} ${entry.udhaariNumber.orEmpty()}".trim()
                            else -> entry.entryType.orEmpty()
                        }
                        val dateLabel = MuhaasibDateFormatters.friendlyDate(
                            isoDate = entry.entryDate,
                            locale = locale,
                            todayLabel = todayLabel,
                            yesterdayLabel = yesterdayLabel,
                        )
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Text(
                                text = "$entryLabel (${entry.branchName ?: dateLabel})",
                                modifier = Modifier.weight(1f),
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Spacer(Modifier.width(8.dp))
                            Text(
                                text = amountText,
                                style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                fontWeight = FontWeight.Medium,
                            )
                        }
                    }
                }

                item(key = "reminders-header") {
                    HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                    Text(
                        text = stringResource(R.string.reminder_history_header),
                        style = MaterialTheme.typography.labelLarge,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }
                if (account.remindersError != null) {
                    item(key = "reminders-error") {
                        Text(
                            text = stringResource(R.string.customer_section_load_error, account.remindersError.message),
                            color = MaterialTheme.colorScheme.error,
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                }
                if (account.reminders.isEmpty() && account.remindersError == null) {
                    item(key = "reminders-empty") {
                        Text(
                            text = stringResource(R.string.reminder_history_empty),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                } else if (account.reminders.isNotEmpty()) {
                    items(account.reminders.take(10), key = { it.id ?: "${it.channel}_${it.sentAt}" }) { rem ->
                        val friendlySentDate = MuhaasibDateFormatters.friendlyDate(
                            isoDate = rem.sentDate,
                            locale = locale,
                            todayLabel = todayLabel,
                            yesterdayLabel = yesterdayLabel,
                        )
                        Column(modifier = Modifier.fillMaxWidth()) {
                            Text(
                                text = stringResource(
                                    R.string.reminder_history_row,
                                    rem.channel.orEmpty(),
                                    friendlySentDate,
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
                                text = detailParts.joinToString(" · "),
                                style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onClose) {
                Text(stringResource(R.string.action_close))
            }
        },
    )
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
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Text(
                    text = listOfNotNull(state.customerName, state.invoiceNumber, state.customerPhone)
                        .filter { it.isNotBlank() }
                        .joinToString(" · "),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    fontWeight = FontWeight.Medium,
                )
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    FilterChip(
                        selected = state.channel == PaymentReminderChannels.WHATSAPP,
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = { onChannelChanged(PaymentReminderChannels.WHATSAPP) },
                        label = { Text(stringResource(R.string.reminder_channel_whatsapp)) },
                    )
                    FilterChip(
                        selected = state.channel == PaymentReminderChannels.SMS,
                        shape = MuhaasibShapeTokens.Pill,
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
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = state.notes,
                    onValueChange = onNotesChanged,
                    enabled = !state.isLogging,
                    label = { Text(stringResource(R.string.reminder_notes_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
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
                    shape = MuhaasibShapeTokens.Pill,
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
    val today = LocalDate.now(ZoneId.of("Asia/Kolkata"))
    AlertDialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .padding(horizontal = 24.dp)
            .widthIn(max = 420.dp)
            .fillMaxWidth()
            .imePadding(),
        title = { Text(stringResource(R.string.due_date_dialog_title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    listOf(
                        7L to R.string.pos_due_date_7d,
                        15L to R.string.pos_due_date_15d,
                        30L to R.string.pos_due_date_30d,
                    ).forEach { (days, labelRes) ->
                        FilterChip(
                            selected = dateText.trim() == today.plusDays(days).toString(),
                            shape = MuhaasibShapeTokens.Pill,
                            onClick = { dateText = today.plusDays(days).toString() },
                            label = { Text(stringResource(labelRes), maxLines = 1) },
                        )
                    }
                }
                OutlinedTextField(
                    value = dateText,
                    onValueChange = { dateText = it },
                    label = { Text(stringResource(R.string.due_date_field_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                TextButton(onClick = { onSave(null) }) {
                    Text(stringResource(R.string.due_date_clear_button))
                }
                Button(
                    shape = MuhaasibShapeTokens.Pill,
                    onClick = { onSave(dateText.trim().ifEmpty { null }) },
                ) {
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
            .fillMaxWidth()
            .imePadding(),
        title = { Text(stringResource(if (isPendingRetry) R.string.retry_payment_button else R.string.record_payment_button)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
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
                    textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    val activeMode = if (isPendingRetry) initialMode else mode
                    modes.forEach { (value, label) ->
                        FilterChip(
                            selected = activeMode == value,
                            enabled = !busy && !isPendingRetry,
                            shape = MuhaasibShapeTokens.Pill,
                            onClick = { if (!isPendingRetry) mode = value },
                            label = { Text(label, maxLines = 1) },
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
                    shape = MuhaasibShapeTokens.Pill,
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
