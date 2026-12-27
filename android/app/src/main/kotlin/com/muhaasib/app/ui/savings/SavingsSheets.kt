package com.muhaasib.app.ui.savings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Discount
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenu
import androidx.compose.material3.ExposedDropdownMenuAnchorType
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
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
import com.muhaasib.app.api.generated.models.CustomerSavingsLedgerEntryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.ProductDto
import com.muhaasib.app.api.generated.models.ProductVariantDto
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.repository.SavingsAccountStatuses
import com.muhaasib.app.data.repository.SavingsGiftTypes
import com.muhaasib.app.data.repository.SavingsLedgerEntryTypes
import com.muhaasib.app.data.repository.SavingsLimits
import com.muhaasib.app.data.repository.SavingsPaymentModes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.util.Locale

@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
internal fun CustomerSavingsDetailSheet(
    state: SavingsUiState,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onDismiss: () -> Unit,
    onRefresh: () -> Unit,
    onEnrollCustomer: () -> Unit,
    onReopenAccount: () -> Unit,
    onUpdateDateFilter: (String, String) -> Unit,
    onApplyDateFilter: () -> Unit,
    onOpenDeposit: (com.muhaasib.app.api.generated.models.CustomerSavingsSummaryDto) -> Unit,
    onOpenBonus: (com.muhaasib.app.api.generated.models.CustomerSavingsSummaryDto) -> Unit,
    onOpenWithdrawal: (com.muhaasib.app.api.generated.models.CustomerSavingsSummaryDto) -> Unit,
    onOpenTransfer: (com.muhaasib.app.api.generated.models.CustomerSavingsSummaryDto) -> Unit,
    onOpenSettleUdhaar: (com.muhaasib.app.api.generated.models.CustomerSavingsSummaryDto) -> Unit,
    onOpenGift: (String, String) -> Unit,
    onOpenClose: (com.muhaasib.app.api.generated.models.CustomerSavingsSummaryDto) -> Unit,
    onDismissError: () -> Unit,
) {
    val summary = state.selectedSummary
    val titleName = summary?.customerName ?: state.selectedCustomerNameHint ?: stringResource(R.string.savings_account_detail_title)
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)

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
            Text(titleName, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            LazyColumn(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (state.detailError != null) {
                    item { ApiErrorBanner(error = state.detailError, onDismiss = onDismissError) }
                }
                if (state.isLoadingDetail && summary == null) {
                    item {
                        Box(modifier = Modifier.fillMaxWidth().padding(24.dp), contentAlignment = Alignment.Center) {
                            MuhaasibLoadingIndicator()
                        }
                    }
                } else if (state.selectedCustomerNotEnrolled) {
                    item {
                        Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            Text(
                                text = stringResource(R.string.savings_not_enrolled_message),
                                style = MaterialTheme.typography.bodyMedium,
                            )
                            Button(
                                onClick = onEnrollCustomer,
                                enabled = !state.isSubmittingAction,
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Text(stringResource(R.string.savings_enroll_button))
                            }
                        }
                    }
                } else if (summary != null) {
                    val isActive = !summary.status.equals(SavingsAccountStatuses.CLOSED, ignoreCase = true)
                    val breakdown = summary.reconciliation
                    val policy = summary.policy ?: state.policy
                    val pct = policy.benefitDiscountPercent ?: SavingsLimits.DEFAULT_BENEFIT_DISCOUNT_PERCENT
                    item {
                        val stackingLabel = if (policy.allowDiscountStacking == true) {
                            stringResource(R.string.savings_benefit_stackable)
                        } else {
                            stringResource(R.string.savings_benefit_non_stackable)
                        }
                        Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            FlowRow(
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                verticalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                StatusPill(
                                    text = if (isActive) stringResource(R.string.savings_status_active) else stringResource(R.string.savings_status_closed),
                                    tone = if (isActive) StatusTone.SUCCESS else StatusTone.NEUTRAL,
                                )
                                StatusPill(
                                    text = stringResource(R.string.savings_benefit_chip, pct.stripTrailingZeros().toPlainString(), stackingLabel),
                                    tone = StatusTone.INFO,
                                    icon = Icons.Default.Discount,
                                )
                            }
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                            ) {
                                Surface(
                                    modifier = Modifier.weight(1f),
                                    shape = MaterialTheme.shapes.large,
                                    color = MaterialTheme.colorScheme.primaryContainer,
                                ) {
                                    Column(modifier = Modifier.padding(12.dp)) {
                                        Text(stringResource(R.string.savings_balance_label), style = MaterialTheme.typography.labelSmall)
                                        CurrencyText(
                                            amount = breakdown?.balance ?: BigDecimal.ZERO,
                                            style = MaterialTheme.typography.titleMedium,
                                        )
                                    }
                                }
                                Surface(
                                    modifier = Modifier.weight(1f),
                                    shape = MaterialTheme.shapes.large,
                                    color = MaterialTheme.colorScheme.errorContainer,
                                ) {
                                    Column(modifier = Modifier.padding(12.dp)) {
                                        Text(stringResource(R.string.savings_udhaar_separate_label), style = MaterialTheme.typography.labelSmall)
                                        CurrencyText(
                                            amount = summary.udhaarBalance ?: BigDecimal.ZERO,
                                            style = MaterialTheme.typography.titleMedium,
                                        )
                                    }
                                }
                            }
                            if (breakdown != null) {
                                Surface(
                                    shape = MaterialTheme.shapes.large,
                                    color = MaterialTheme.colorScheme.surfaceContainer,
                                    modifier = Modifier.fillMaxWidth(),
                                ) {
                                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                            Icon(
                                                if (breakdown.isReconciled == true) Icons.Default.CheckCircle else Icons.Default.Warning,
                                                contentDescription = null,
                                                tint = if (breakdown.isReconciled == true) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.error,
                                            )
                                            Text(
                                                if (breakdown.isReconciled == true) stringResource(R.string.savings_reconciled_ok)
                                                else stringResource(R.string.savings_reconciled_mismatch),
                                                style = MaterialTheme.typography.labelMedium,
                                                fontWeight = FontWeight.SemiBold,
                                            )
                                        }
                                        Text(
                                            stringResource(
                                                R.string.savings_breakdown_credits,
                                                Formatters.currency(breakdown.deposits ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.bonuses ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.transfersIn ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.redemptionReversals ?: BigDecimal.ZERO),
                                            ),
                                            style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                        )
                                        Text(
                                            stringResource(
                                                R.string.savings_breakdown_debits,
                                                Formatters.currency(breakdown.redemptions ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.withdrawals ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.transfersOut ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.udhaarSettlements ?: BigDecimal.ZERO),
                                            ),
                                            style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                        )
                                        Text(
                                            stringResource(
                                                R.string.savings_gift_stats_summary,
                                                summary.giftCount ?: 0,
                                                Formatters.currency(summary.totalGiftValue ?: BigDecimal.ZERO),
                                            ),
                                            style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                        )
                                    }
                                }
                            }
                            FlowRow(
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                verticalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                if (isActive) {
                                    Button(onClick = { onOpenDeposit(summary) }, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                                        Text(stringResource(R.string.savings_action_deposit))
                                    }
                                    OutlinedButton(onClick = { onOpenWithdrawal(summary) }, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                                        Text(
                                            if (state.isOwner) stringResource(R.string.savings_action_withdraw)
                                            else stringResource(R.string.savings_action_request_withdrawal),
                                        )
                                    }
                                    OutlinedButton(onClick = { onOpenTransfer(summary) }, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                                        Text(
                                            if (state.isOwner) stringResource(R.string.savings_action_transfer)
                                            else stringResource(R.string.savings_action_request_transfer),
                                        )
                                    }
                                    OutlinedButton(onClick = { onOpenSettleUdhaar(summary) }, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                                        Text(
                                            if (state.isOwner) stringResource(R.string.savings_action_settle_udhaar)
                                            else stringResource(R.string.savings_action_request_settlement),
                                        )
                                    }
                                    OutlinedButton(onClick = {
                                        onOpenGift(summary.customerId.orEmpty(), summary.customerName.orEmpty())
                                    }, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                                        Text(stringResource(R.string.savings_action_gift))
                                    }
                                    if (state.isOwner) {
                                        OutlinedButton(onClick = { onOpenBonus(summary) }, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                                            Text(stringResource(R.string.savings_action_bonus))
                                        }
                                        TextButton(onClick = { onOpenClose(summary) }) {
                                            Text(stringResource(R.string.savings_action_close_account))
                                        }
                                    }
                                } else if (state.isOwner) {
                                    Button(onClick = onReopenAccount, enabled = !state.isSubmittingAction, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                                        Text(stringResource(R.string.savings_action_reopen_account))
                                    }
                                }
                            }
                            HorizontalDivider()
                            Text(stringResource(R.string.savings_ledger_title), fontWeight = FontWeight.SemiBold)
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                OutlinedTextField(
                                    value = state.ledgerFromDate,
                                    onValueChange = { onUpdateDateFilter(it, state.ledgerToDate) },
                                    label = { Text(stringResource(R.string.savings_from_date_label)) },
                                    singleLine = true,
                                    shape = MaterialTheme.shapes.medium,
                                    modifier = Modifier.weight(1f),
                                )
                                OutlinedTextField(
                                    value = state.ledgerToDate,
                                    onValueChange = { onUpdateDateFilter(state.ledgerFromDate, it) },
                                    label = { Text(stringResource(R.string.savings_to_date_label)) },
                                    singleLine = true,
                                    shape = MaterialTheme.shapes.medium,
                                    modifier = Modifier.weight(1f),
                                )
                                TextButton(onClick = onApplyDateFilter) {
                                    Text(stringResource(R.string.action_refresh))
                                }
                            }
                        }
                    }
                    if (state.selectedLedger.isEmpty()) {
                        item {
                            Text(
                                text = stringResource(R.string.savings_ledger_empty),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    } else {
                        items(state.selectedLedger, key = { it.id ?: "${it.entryType}_${it.createdAt}" }) { entry ->
                            SavingsLedgerEntryRow(entry, locale, todayLabel, yesterdayLabel)
                        }
                    }
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onRefresh) { Text(stringResource(R.string.action_refresh)) }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
            }
        }
    }
}

@Composable
private fun SavingsLedgerEntryRow(
    entry: CustomerSavingsLedgerEntryDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
) {
    val isCredit = entry.entryType in SavingsLedgerEntryTypes.creditTypes || (entry.credit ?: BigDecimal.ZERO) > BigDecimal.ZERO
    val amount = if (isCredit) entry.credit ?: BigDecimal.ZERO else entry.debit ?: BigDecimal.ZERO
    val sign = if (isCredit) "+" else "-"
    Surface(
        shape = MaterialTheme.shapes.medium,
        color = MaterialTheme.colorScheme.surfaceContainer,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(entry.entryType.orEmpty(), fontWeight = FontWeight.Medium, style = MaterialTheme.typography.bodySmall)
                Text(
                    text = "$sign${Formatters.currency(amount)}",
                    fontWeight = FontWeight.Bold,
                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                    color = if (isCredit) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.error,
                )
            }
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(
                    text = listOfNotNull(
                        entry.entryDate?.let {
                            MuhaasibDateFormatters.friendlyDate(it, locale = locale, todayLabel = todayLabel, yesterdayLabel = yesterdayLabel)
                        },
                        entry.branchName,
                        entry.paymentMode,
                    ).joinToString(" • "),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Text(
                    text = stringResource(R.string.savings_running_balance_label, Formatters.currency(entry.runningBalance ?: BigDecimal.ZERO)),
                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                )
            }
            val extra = listOfNotNull(
                entry.counterpartyCustomerName?.takeIf { it.isNotBlank() },
                entry.reference?.takeIf { it.isNotBlank() },
                entry.approvedByUserName?.let { stringResource(R.string.savings_approved_by_label, it) },
                entry.notes?.takeIf { it.isNotBlank() },
            ).joinToString(" • ")
            if (extra.isNotBlank()) {
                Text(extra, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun EnrollCustomerSheet(
    draft: SavingsEnrollDraft,
    customers: List<CustomerCacheEntity>,
    isSubmitting: Boolean,
    onCustomerChanged: (String) -> Unit,
    onSyncCustomers: () -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val editable = !isSubmitting && !draft.isLockedForRetry
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(onDismissRequest = { if (!isSubmitting) onDismiss() }, sheetState = sheetState, shape = MuhaasibShapeTokens.BottomSheet, containerColor = MaterialTheme.colorScheme.surfaceContainerLow, contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() }) {
        Column(modifier = Modifier.fillMaxWidth().padding(horizontal = 20.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(stringResource(R.string.savings_enroll_dialog_title), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
            if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
            CustomerDropdownPicker(
                label = stringResource(R.string.savings_customer_label),
                customers = customers,
                selectedCustomerId = draft.customerId,
                enabled = editable,
                onSelect = { c -> onCustomerChanged(c.id) },
            )
            TextButton(onClick = onSyncCustomers, enabled = !isSubmitting) {
                Text(stringResource(R.string.savings_sync_customers_button))
            }
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(onClick = onSubmit, enabled = !isSubmitting && draft.customerId.isNotBlank(), shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.savings_enroll_button))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun CloseSavingsAccountSheet(
    draft: SavingsCloseDraft,
    isSubmitting: Boolean,
    onReasonChanged: (String) -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val editable = !isSubmitting && !draft.isLockedForRetry
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(onDismissRequest = { if (!isSubmitting) onDismiss() }, sheetState = sheetState, shape = MuhaasibShapeTokens.BottomSheet, containerColor = MaterialTheme.colorScheme.surfaceContainerLow, contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() }) {
        Column(modifier = Modifier.fillMaxWidth().padding(horizontal = 20.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(stringResource(R.string.savings_close_dialog_title, draft.customerName), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
            if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(stringResource(R.string.savings_close_balance_warning, Formatters.currency(draft.currentBalance)), style = MaterialTheme.typography.bodySmall)
                OutlinedTextField(value = draft.reason, onValueChange = onReasonChanged, enabled = editable, label = { Text(stringResource(R.string.savings_reason_label)) }, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            }
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(onClick = onSubmit, enabled = !isSubmitting, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.savings_action_close_account))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun SavingsDepositSheet(
    draft: SavingsDepositDraft,
    branches: List<BranchEntity>,
    paymentAccounts: List<FinancialAccountDto>,
    isSubmitting: Boolean,
    onUpdate: ((SavingsDepositDraft) -> SavingsDepositDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(onDismissRequest = { if (!isSubmitting) onDismiss() }, sheetState = sheetState, shape = MuhaasibShapeTokens.BottomSheet, containerColor = MaterialTheme.colorScheme.surfaceContainerLow, contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() }) {
        Column(modifier = Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(stringResource(R.string.savings_deposit_dialog_title, draft.customerName), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            Text(stringResource(R.string.savings_deposit_liability_note), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.secondary)
            if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
            if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
            OutlinedTextField(value = draft.amountText, onValueChange = { txt -> onUpdate { it.copy(amountText = txt) } }, label = { Text(stringResource(R.string.savings_amount_label)) }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal), enabled = !isSubmitting && !draft.isLockedForRetry, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            SimpleDropdownPicker(label = stringResource(R.string.savings_payment_mode_label), options = SavingsPaymentModes.supported, selected = draft.paymentMode, enabled = !isSubmitting && !draft.isLockedForRetry, onSelect = { mode -> onUpdate { it.copy(paymentMode = mode) } })
            PaymentAccountDropdownPicker(accounts = paymentAccounts, paymentMode = draft.paymentMode, branchId = draft.branchId, selectedId = draft.paymentAccountId, enabled = !isSubmitting && !draft.isLockedForRetry, onSelect = { id -> onUpdate { it.copy(paymentAccountId = id) } })
            BranchDropdownPicker(branches = branches, selectedBranchId = draft.branchId, enabled = !isSubmitting && !draft.isLockedForRetry, onSelect = { id -> onUpdate { it.copy(branchId = id) } })
            OutlinedTextField(value = draft.entryDateText, onValueChange = { txt -> onUpdate { it.copy(entryDateText = txt) } }, label = { Text(stringResource(R.string.savings_entry_date_optional_label)) }, enabled = !isSubmitting && !draft.isLockedForRetry, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(value = draft.reference, onValueChange = { txt -> onUpdate { it.copy(reference = txt) } }, label = { Text(stringResource(R.string.savings_reference_label)) }, enabled = !isSubmitting && !draft.isLockedForRetry, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(value = draft.notes, onValueChange = { txt -> onUpdate { it.copy(notes = txt) } }, label = { Text(stringResource(R.string.savings_notes_label)) }, enabled = !isSubmitting && !draft.isLockedForRetry, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(onClick = onSubmit, enabled = !isSubmitting, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.savings_action_deposit))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun SavingsBonusSheet(
    draft: SavingsBonusDraft,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    onUpdate: ((SavingsBonusDraft) -> SavingsBonusDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(onDismissRequest = { if (!isSubmitting) onDismiss() }, sheetState = sheetState, shape = MuhaasibShapeTokens.BottomSheet, containerColor = MaterialTheme.colorScheme.surfaceContainerLow, contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() }) {
        Column(modifier = Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(stringResource(R.string.savings_bonus_dialog_title, draft.customerName), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
            if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
            OutlinedTextField(value = draft.amountText, onValueChange = { txt -> onUpdate { it.copy(amountText = txt) } }, label = { Text(stringResource(R.string.savings_amount_label)) }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal), enabled = !isSubmitting && !draft.isLockedForRetry, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            BranchDropdownPicker(branches = branches, selectedBranchId = draft.branchId, enabled = !isSubmitting && !draft.isLockedForRetry, onSelect = { id -> onUpdate { it.copy(branchId = id) } })
            OutlinedTextField(value = draft.reference, onValueChange = { txt -> onUpdate { it.copy(reference = txt) } }, label = { Text(stringResource(R.string.savings_reference_label)) }, enabled = !isSubmitting && !draft.isLockedForRetry, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(value = draft.notes, onValueChange = { txt -> onUpdate { it.copy(notes = txt) } }, label = { Text(stringResource(R.string.savings_notes_label)) }, enabled = !isSubmitting && !draft.isLockedForRetry, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(onClick = onSubmit, enabled = !isSubmitting, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.savings_action_bonus))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun SavingsWithdrawalSheet(
    draft: SavingsWithdrawalDraft,
    isOwner: Boolean,
    branches: List<BranchEntity>,
    paymentAccounts: List<FinancialAccountDto>,
    isSubmitting: Boolean,
    onUpdate: ((SavingsWithdrawalDraft) -> SavingsWithdrawalDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: (Boolean) -> Unit,
) {
    val canExecuteDirectly = isOwner || draft.approvalLocked
    val isLocked = isSubmitting || draft.isLockedForRetry || draft.lockedForApprovalRetry
    val showRetryBanner = draft.isLockedForRetry || draft.lockedForApprovalRetry
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(onDismissRequest = { if (!isSubmitting) onDismiss() }, sheetState = sheetState, shape = MuhaasibShapeTokens.BottomSheet, containerColor = MaterialTheme.colorScheme.surfaceContainerLow, contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() }) {
        Column(modifier = Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(stringResource(R.string.savings_withdrawal_dialog_title, draft.customerName), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            Text(stringResource(R.string.savings_available_balance_note, Formatters.currency(draft.availableBalance)), style = MaterialTheme.typography.bodySmall.withTabularNumerals(), fontWeight = FontWeight.Medium)
            if (draft.approvalLocked) {
                Text(stringResource(R.string.savings_using_approved_request, draft.approvalRequestId.orEmpty()), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.primary)
            } else if (!isOwner) {
                Text(stringResource(R.string.savings_approval_required_note), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.secondary)
            }
            if (showRetryBanner) RetryLockedBanner(onDiscardRetry)
            if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
            OutlinedTextField(value = draft.amountText, onValueChange = { txt -> onUpdate { it.copy(amountText = txt) } }, label = { Text(stringResource(R.string.savings_amount_label)) }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal), enabled = !isLocked && !draft.approvalLocked, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            SimpleDropdownPicker(label = stringResource(R.string.savings_payment_mode_label), options = SavingsPaymentModes.supported, selected = draft.paymentMode, enabled = !isLocked && !draft.approvalLocked, onSelect = { mode -> onUpdate { it.copy(paymentMode = mode) } })
            if (canExecuteDirectly) {
                PaymentAccountDropdownPicker(accounts = paymentAccounts, paymentMode = draft.paymentMode, branchId = draft.branchId, selectedId = draft.paymentAccountId, enabled = !isLocked, onSelect = { id -> onUpdate { it.copy(paymentAccountId = id) } })
            }
            BranchDropdownPicker(branches = branches, selectedBranchId = draft.branchId, enabled = !isLocked && !draft.approvalLocked, onSelect = { id -> onUpdate { it.copy(branchId = id) } })
            OutlinedTextField(value = draft.reference, onValueChange = { txt -> onUpdate { it.copy(reference = txt) } }, label = { Text(stringResource(R.string.savings_reference_label)) }, enabled = !isLocked, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(value = draft.notes, onValueChange = { txt -> onUpdate { it.copy(notes = txt) } }, label = { Text(stringResource(R.string.savings_notes_label)) }, enabled = !isLocked, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(onClick = { onSubmit(!canExecuteDirectly || draft.lockedForApprovalRetry) }, enabled = !isSubmitting, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(when {
                        showRetryBanner -> stringResource(R.string.action_retry)
                        canExecuteDirectly -> stringResource(R.string.savings_action_withdraw)
                        else -> stringResource(R.string.savings_submit_approval_request)
                    })
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun SavingsTransferSheet(
    draft: SavingsTransferDraft,
    isOwner: Boolean,
    customers: List<CustomerCacheEntity>,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    onUpdate: ((SavingsTransferDraft) -> SavingsTransferDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: (Boolean) -> Unit,
) {
    val canExecuteDirectly = isOwner || draft.approvalLocked
    val isLocked = isSubmitting || draft.isLockedForRetry || draft.lockedForApprovalRetry
    val showRetryBanner = draft.isLockedForRetry || draft.lockedForApprovalRetry
    val eligibleDestinations = remember(customers, draft.fromCustomerId) { customers.filter { it.id != draft.fromCustomerId } }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(onDismissRequest = { if (!isSubmitting) onDismiss() }, sheetState = sheetState, shape = MuhaasibShapeTokens.BottomSheet, containerColor = MaterialTheme.colorScheme.surfaceContainerLow, contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() }) {
        Column(modifier = Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(stringResource(R.string.savings_transfer_dialog_title, draft.fromCustomerName), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            Text(stringResource(R.string.savings_available_balance_note, Formatters.currency(draft.availableBalance)), style = MaterialTheme.typography.bodySmall.withTabularNumerals(), fontWeight = FontWeight.Medium)
            if (draft.approvalLocked) {
                Text(stringResource(R.string.savings_using_approved_request, draft.approvalRequestId.orEmpty()), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.primary)
            } else if (!isOwner) {
                Text(stringResource(R.string.savings_approval_required_note), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.secondary)
            }
            if (showRetryBanner) RetryLockedBanner(onDiscardRetry)
            if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
            CustomerDropdownPicker(label = stringResource(R.string.savings_destination_customer_label), customers = eligibleDestinations, selectedCustomerId = draft.toCustomerId, fallbackLabel = draft.toCustomerName, enabled = !isLocked && !draft.approvalLocked, onSelect = { c -> onUpdate { it.copy(toCustomerId = c.id, toCustomerName = c.name) } })
            OutlinedTextField(value = draft.amountText, onValueChange = { txt -> onUpdate { it.copy(amountText = txt) } }, label = { Text(stringResource(R.string.savings_amount_label)) }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal), enabled = !isLocked && !draft.approvalLocked, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            BranchDropdownPicker(branches = branches, selectedBranchId = draft.branchId, enabled = !isLocked, onSelect = { id -> onUpdate { it.copy(branchId = id) } })
            OutlinedTextField(value = draft.reference, onValueChange = { txt -> onUpdate { it.copy(reference = txt) } }, label = { Text(stringResource(R.string.savings_reference_label)) }, enabled = !isLocked, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(value = draft.notes, onValueChange = { txt -> onUpdate { it.copy(notes = txt) } }, label = { Text(stringResource(R.string.savings_notes_label)) }, enabled = !isLocked, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(onClick = { onSubmit(!canExecuteDirectly || draft.lockedForApprovalRetry) }, enabled = !isSubmitting, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(when {
                        showRetryBanner -> stringResource(R.string.action_retry)
                        canExecuteDirectly -> stringResource(R.string.savings_action_transfer)
                        else -> stringResource(R.string.savings_submit_approval_request)
                    })
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun SavingsUdhaarSettlementSheet(
    draft: SavingsUdhaarSettlementDraft,
    isOwner: Boolean,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    onUpdate: ((SavingsUdhaarSettlementDraft) -> SavingsUdhaarSettlementDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: (Boolean) -> Unit,
) {
    val canExecuteDirectly = isOwner || draft.approvalLocked
    val isLocked = isSubmitting || draft.isLockedForRetry || draft.lockedForApprovalRetry
    val showRetryBanner = draft.isLockedForRetry || draft.lockedForApprovalRetry
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(onDismissRequest = { if (!isSubmitting) onDismiss() }, sheetState = sheetState, shape = MuhaasibShapeTokens.BottomSheet, containerColor = MaterialTheme.colorScheme.surfaceContainerLow, contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() }) {
        Column(modifier = Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(stringResource(R.string.savings_settle_udhaar_dialog_title, draft.customerName), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            Text(stringResource(R.string.savings_settle_balances_summary, Formatters.currency(draft.availableSavings), Formatters.currency(draft.outstandingUdhaar)), style = MaterialTheme.typography.bodySmall.withTabularNumerals(), fontWeight = FontWeight.Medium)
            Text(stringResource(R.string.savings_settle_no_cash_note), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.secondary)
            if (draft.approvalLocked) {
                Text(stringResource(R.string.savings_using_approved_request, draft.approvalRequestId.orEmpty()), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.primary)
            }
            if (showRetryBanner) RetryLockedBanner(onDiscardRetry)
            if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
            OutlinedTextField(value = draft.amountText, onValueChange = { txt -> onUpdate { it.copy(amountText = txt) } }, label = { Text(stringResource(R.string.savings_amount_label)) }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal), enabled = !isLocked && !draft.approvalLocked, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            BranchDropdownPicker(branches = branches, selectedBranchId = draft.branchId, enabled = !isLocked && !draft.approvalLocked, onSelect = { id -> onUpdate { it.copy(branchId = id) } })
            OutlinedTextField(value = draft.reference, onValueChange = { txt -> onUpdate { it.copy(reference = txt) } }, label = { Text(stringResource(R.string.savings_reference_label)) }, enabled = !isLocked, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(value = draft.notes, onValueChange = { txt -> onUpdate { it.copy(notes = txt) } }, label = { Text(stringResource(R.string.savings_notes_label)) }, enabled = !isLocked, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(onClick = { onSubmit(!canExecuteDirectly || draft.lockedForApprovalRetry) }, enabled = !isSubmitting, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(when {
                        showRetryBanner -> stringResource(R.string.action_retry)
                        canExecuteDirectly -> stringResource(R.string.savings_action_settle_udhaar)
                        else -> stringResource(R.string.savings_submit_approval_request)
                    })
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun SavingsGiftSheet(
    draft: SavingsGiftDraft,
    customers: List<CustomerCacheEntity>,
    branches: List<BranchEntity>,
    products: List<ProductDto>,
    productsSearchQuery: String,
    productsHasMore: Boolean,
    isLoadingProducts: Boolean,
    variantsByProductId: Map<String, List<ProductVariantDto>>,
    isSubmitting: Boolean,
    onSearchProducts: (String?) -> Unit,
    onLoadMoreProducts: () -> Unit,
    onLoadVariants: (String) -> Unit,
    onUpdate: ((SavingsGiftDraft) -> SavingsGiftDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val variants = draft.productId?.let { variantsByProductId[it].orEmpty() }.orEmpty()
    val editable = !isSubmitting && !draft.isLockedForRetry
    var productSearch by remember(productsSearchQuery) { mutableStateOf(productsSearchQuery) }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(onDismissRequest = { if (!isSubmitting) onDismiss() }, sheetState = sheetState, shape = MuhaasibShapeTokens.BottomSheet, containerColor = MaterialTheme.colorScheme.surfaceContainerLow, contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() }) {
        Column(modifier = Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(stringResource(R.string.savings_record_gift_button), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
            if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
            CustomerDropdownPicker(label = stringResource(R.string.savings_customer_label), customers = customers, selectedCustomerId = draft.customerId, fallbackLabel = draft.customerName, enabled = editable, onSelect = { c -> onUpdate { it.copy(customerId = c.id, customerName = c.name) } })
            SimpleDropdownPicker(label = stringResource(R.string.savings_gift_type_label), options = SavingsGiftTypes.all, selected = draft.giftType, enabled = editable, onSelect = { type -> onUpdate { it.copy(giftType = type) } })
            if (draft.giftType == SavingsGiftTypes.WITH_PURCHASE) {
                OutlinedTextField(value = draft.saleId, onValueChange = { txt -> onUpdate { it.copy(saleId = txt) } }, label = { Text(stringResource(R.string.savings_gift_sale_id_label)) }, enabled = editable, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            } else {
                OutlinedTextField(value = draft.occasionName, onValueChange = { txt -> onUpdate { it.copy(occasionName = txt) } }, label = { Text(stringResource(R.string.savings_gift_occasion_label)) }, enabled = editable, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            }
            OutlinedTextField(value = draft.itemDescription, onValueChange = { txt -> onUpdate { it.copy(itemDescription = txt) } }, label = { Text(stringResource(R.string.savings_gift_description_label)) }, enabled = editable, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(value = draft.quantityText, onValueChange = { txt -> onUpdate { it.copy(quantityText = txt) } }, label = { Text(stringResource(R.string.savings_gift_qty_label)) }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), enabled = editable, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.weight(1f))
                OutlinedTextField(value = draft.estimatedValueText, onValueChange = { txt -> onUpdate { it.copy(estimatedValueText = txt) } }, label = { Text(stringResource(R.string.savings_gift_value_label)) }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal), enabled = editable, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.weight(1f))
            }
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(value = productSearch, onValueChange = { productSearch = it }, placeholder = { Text(stringResource(R.string.savings_product_search_hint)) }, enabled = editable, singleLine = true, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.weight(1f))
                TextButton(onClick = { onSearchProducts(productSearch) }, enabled = editable && !isLoadingProducts) { Text(stringResource(R.string.action_search)) }
            }
            ProductDropdownPicker(products = products, selectedProductId = draft.productId, enabled = editable, onSelect = { product ->
                onUpdate { it.copy(productId = product?.id, productVariantId = null, deductStock = if (product == null) false else it.deductStock, itemDescription = it.itemDescription.ifBlank { product?.name.orEmpty() }) }
                if (product?.id != null) onLoadVariants(product.id)
            })
            if (productsHasMore && editable) {
                TextButton(onClick = onLoadMoreProducts, enabled = !isLoadingProducts) { Text(stringResource(R.string.savings_load_more_simple)) }
            }
            if (variants.isNotEmpty()) {
                VariantDropdownPicker(variants = variants, selectedVariantId = draft.productVariantId, enabled = editable, onSelect = { v -> onUpdate { it.copy(productVariantId = v?.id) } })
            }
            Row(verticalAlignment = Alignment.CenterVertically) {
                Checkbox(checked = draft.deductStock, onCheckedChange = { checked -> onUpdate { it.copy(deductStock = checked) } }, enabled = editable && !draft.productId.isNullOrBlank())
                Text(stringResource(R.string.savings_gift_deduct_stock_label))
            }
            BranchDropdownPicker(branches = branches, selectedBranchId = draft.branchId, enabled = editable, onSelect = { id -> onUpdate { it.copy(branchId = id) } })
            OutlinedTextField(value = draft.notes, onValueChange = { txt -> onUpdate { it.copy(notes = txt) } }, label = { Text(stringResource(R.string.savings_notes_label)) }, enabled = editable, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(onClick = onSubmit, enabled = !isSubmitting, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.savings_record_gift_button))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun SavingsPolicyEditSheet(
    draft: SavingsPolicyDraft,
    isSubmitting: Boolean,
    onUpdate: ((SavingsPolicyDraft) -> SavingsPolicyDraft) -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val editable = !isSubmitting && !draft.isLockedForRetry
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(onDismissRequest = { if (!isSubmitting) onDismiss() }, sheetState = sheetState, shape = MuhaasibShapeTokens.BottomSheet, containerColor = MaterialTheme.colorScheme.surfaceContainerLow, contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() }) {
        Column(modifier = Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text(stringResource(R.string.savings_edit_policy_button), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
            if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
            OutlinedTextField(value = draft.benefitDiscountPercentText, onValueChange = { txt -> onUpdate { it.copy(benefitDiscountPercentText = txt) } }, label = { Text(stringResource(R.string.savings_policy_percent_label)) }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal), enabled = editable, singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                Text(stringResource(R.string.savings_policy_allow_stacking_label), modifier = Modifier.weight(1f))
                Switch(checked = draft.allowDiscountStacking, enabled = editable, onCheckedChange = { checked -> onUpdate { it.copy(allowDiscountStacking = checked) } })
            }
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(onClick = onSubmit, enabled = !isSubmitting, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.action_save))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun SavingsSpecialPriceSheet(
    draft: SavingsSpecialPriceDraft,
    isSubmitting: Boolean,
    onPriceChanged: (String) -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSave: () -> Unit,
    onClear: () -> Unit,
) {
    val editable = !isSubmitting && !draft.isLockedForRetry
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(onDismissRequest = { if (!isSubmitting) onDismiss() }, sheetState = sheetState, shape = MuhaasibShapeTokens.BottomSheet, containerColor = MaterialTheme.colorScheme.surfaceContainerLow, contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() }) {
        Column(modifier = Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(draft.productName, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
            if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
            if (draft.regularSellPrice != null) {
                Text(stringResource(R.string.savings_regular_price_label, Formatters.currency(draft.regularSellPrice)), style = MaterialTheme.typography.bodySmall.withTabularNumerals())
            }
            OutlinedTextField(value = draft.specialPriceText, onValueChange = onPriceChanged, enabled = editable, label = { Text(stringResource(R.string.savings_special_price_input_label)) }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal), singleLine = true, shape = MaterialTheme.shapes.medium, modifier = Modifier.fillMaxWidth())
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                TextButton(onClick = onClear, enabled = editable) { Text(stringResource(R.string.savings_clear_price_button)) }
                Button(onClick = onSave, enabled = !isSubmitting, shape = MuhaasibShapeTokens.Pill, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.action_save))
                }
            }
        }
    }
}

@Composable
private fun RetryLockedBanner(onDiscard: () -> Unit) {
    Surface(
        shape = MaterialTheme.shapes.medium,
        color = MaterialTheme.colorScheme.tertiaryContainer,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Row(
            modifier = Modifier.padding(10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Text(stringResource(R.string.savings_retry_locked_note), style = MaterialTheme.typography.labelSmall, modifier = Modifier.weight(1f))
            TextButton(onClick = onDiscard) { Text(stringResource(R.string.savings_discard_retry_button)) }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SimpleDropdownPicker(
    label: String,
    options: List<String>,
    selected: String,
    enabled: Boolean,
    onSelect: (String) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selected,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(label) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            shape = MaterialTheme.shapes.medium,
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            options.forEach { option ->
                DropdownMenuItem(text = { Text(option) }, onClick = { onSelect(option); expanded = false })
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun CustomerDropdownPicker(
    label: String,
    customers: List<CustomerCacheEntity>,
    selectedCustomerId: String,
    fallbackLabel: String = "",
    enabled: Boolean,
    onSelect: (CustomerCacheEntity) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedText = customers.firstOrNull { it.id == selectedCustomerId }?.name ?: fallbackLabel.ifBlank { "" }
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selectedText,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(label) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            shape = MaterialTheme.shapes.medium,
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            customers.forEach { customer ->
                DropdownMenuItem(
                    text = { Text(if (!customer.phone.isNullOrBlank()) "${customer.name} (${customer.phone})" else customer.name) },
                    onClick = { onSelect(customer); expanded = false },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun BranchDropdownPicker(
    branches: List<BranchEntity>,
    selectedBranchId: String?,
    enabled: Boolean,
    onSelect: (String) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedLabel = branches.firstOrNull { it.id == selectedBranchId }?.let { "${it.name} (${it.code})" }.orEmpty()
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.savings_branch_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            shape = MaterialTheme.shapes.medium,
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            branches.forEach { b ->
                DropdownMenuItem(text = { Text("${b.name} (${b.code})") }, onClick = { onSelect(b.id); expanded = false })
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun PaymentAccountDropdownPicker(
    accounts: List<FinancialAccountDto>,
    paymentMode: String,
    branchId: String?,
    selectedId: String?,
    enabled: Boolean,
    onSelect: (String?) -> Unit,
) {
    val compatibleAccounts = remember(accounts, paymentMode, branchId) {
        accounts.filter { SavingsViewModel.isPaymentAccountCompatible(it, paymentMode, branchId) }
    }
    if (compatibleAccounts.isEmpty()) return
    var expanded by remember { mutableStateOf(false) }
    val noneLabel = stringResource(R.string.savings_payment_account_none)
    val selectedLabel = compatibleAccounts.firstOrNull { it.id == selectedId }?.name ?: noneLabel
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.savings_payment_account_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            shape = MaterialTheme.shapes.medium,
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            DropdownMenuItem(text = { Text(noneLabel) }, onClick = { onSelect(null); expanded = false })
            compatibleAccounts.forEach { acc ->
                DropdownMenuItem(text = { Text("${acc.name.orEmpty()} (${acc.accountType.orEmpty()})") }, onClick = { onSelect(acc.id); expanded = false })
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ProductDropdownPicker(
    products: List<ProductDto>,
    selectedProductId: String?,
    enabled: Boolean,
    onSelect: (ProductDto?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val noneLabel = stringResource(R.string.savings_product_none)
    val selectedLabel = products.firstOrNull { it.id == selectedProductId }?.name ?: noneLabel
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.savings_product_optional_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            shape = MaterialTheme.shapes.medium,
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            DropdownMenuItem(text = { Text(noneLabel) }, onClick = { onSelect(null); expanded = false })
            products.forEach { product ->
                DropdownMenuItem(text = { Text(product.name.orEmpty()) }, onClick = { onSelect(product); expanded = false })
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun VariantDropdownPicker(
    variants: List<ProductVariantDto>,
    selectedVariantId: String?,
    enabled: Boolean,
    onSelect: (ProductVariantDto?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val noneLabel = stringResource(R.string.savings_variant_default)
    val selectedLabel = variants.firstOrNull { it.id == selectedVariantId }?.name ?: noneLabel
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.savings_variant_optional_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            shape = MaterialTheme.shapes.medium,
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            DropdownMenuItem(text = { Text(noneLabel) }, onClick = { onSelect(null); expanded = false })
            variants.forEach { variant ->
                DropdownMenuItem(text = { Text(variant.name.orEmpty()) }, onClick = { onSelect(variant); expanded = false })
            }
        }
    }
}
