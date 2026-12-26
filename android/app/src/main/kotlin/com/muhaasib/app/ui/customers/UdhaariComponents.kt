package com.muhaasib.app.ui.customers

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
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
import com.muhaasib.app.api.generated.models.CustomerUdhaariDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.PaymentAllocationLineInput
import com.muhaasib.app.api.generated.models.SaleSummaryDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.repository.CashAccountTypes
import com.muhaasib.app.data.repository.CustomerUdhaariTypes
import com.muhaasib.app.data.repository.DuplicatePhoneMatch
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.parsePositivePaymentAmount
import java.math.BigDecimal
import java.time.LocalDate
import java.time.ZoneId
import java.util.UUID

data class UdhaariFormState(
    val isNewCustomer: Boolean = false,
    val selectedCustomerId: String? = null,
    val selectedCustomerName: String? = null,
    val customerSearch: String = "",
    val newName: String = "",
    val newPhone: String = "",
    val newAddress: String = "",
    val newLabelsText: String = "",
    val newGstin: String = "",
    val udhaariType: String = CustomerUdhaariTypes.UNITEMIZED_CREDIT,
    val amountText: String = "",
    val entryDate: String = LocalDate.now(ZoneId.of("Asia/Kolkata")).toString(),
    val dueDate: String = "",
    val notes: String = "",
    val reference: String = "",
    val paymentMode: String = "Cash",
    val paymentAccountId: String? = null,
    val isSubmitting: Boolean = false,
    val duplicateMatches: List<DuplicatePhoneMatch> = emptyList(),
    val confirmDuplicatePhone: Boolean = false,
    val pendingApprovalMessage: String? = null,
    val creditLimitWarningMessage: String? = null,
    val idempotencyKey: UUID = UUID.randomUUID(),
    val isLockedForRetry: Boolean = false,
    val error: ApiError? = null,
)

data class ReverseUdhaariDialogState(
    val udhaari: CustomerUdhaariDto,
    val reason: String = "",
    val isSubmitting: Boolean = false,
    val idempotencyKey: UUID = UUID.randomUUID(),
    val isLockedForRetry: Boolean = false,
    val lockedReason: String? = null,
    val error: ApiError? = null,
)

data class AllocatePaymentDialogState(
    val paymentId: String,
    val remainingUnallocated: BigDecimal,
    val isSubmitting: Boolean = false,
    val idempotencyKey: UUID = UUID.randomUUID(),
    val isLockedForRetry: Boolean = false,
    val lockedAllocations: List<PaymentAllocationLineInput>? = null,
    val error: ApiError? = null,
)

internal fun filterAccountsForUdhaariMode(
    accounts: List<FinancialAccountDto>,
    paymentMode: String,
    activeBranchId: String?,
): List<FinancialAccountDto> {
    return accounts.filter { acct ->
        if (acct.isActive == false) return@filter false
        val type = acct.accountType.orEmpty()
        val branchOk = acct.branchId.isNullOrBlank() || activeBranchId.isNullOrBlank() || acct.branchId == activeBranchId
        val modeOk = when (paymentMode) {
            "Cash" -> type == CashAccountTypes.SHOP_CASH
            "UPI" -> type == CashAccountTypes.UPI || type == CashAccountTypes.BANK
            "BankTransfer", "Cheque" -> type == CashAccountTypes.BANK
            "DebitCard", "CreditCard", "Card" -> type == CashAccountTypes.CARD_CLEARING || type == CashAccountTypes.BANK
            else -> false
        }
        branchOk && modeOk
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun AddUdhaariDialog(
    state: UdhaariFormState,
    isOnline: Boolean,
    customers: List<CustomerCacheEntity>,
    accounts: List<FinancialAccountDto>,
    activeBranchId: String?,
    onUpdate: (UdhaariFormState) -> Unit,
    onUseExistingCustomer: (DuplicatePhoneMatch) -> Unit,
    onSubmit: (confirmDuplicate: Boolean) -> Unit,
    onDismiss: () -> Unit,
) {
    val inputsEnabled = !state.isSubmitting && !state.isLockedForRetry
    val today = remember { LocalDate.now(ZoneId.of("Asia/Kolkata")) }
    val matchingAccounts = remember(accounts, state.paymentMode, activeBranchId) {
        filterAccountsForUdhaariMode(accounts, state.paymentMode, activeBranchId)
    }
    val filteredCustomers = remember(customers, state.customerSearch) {
        val term = state.customerSearch.trim().lowercase()
        if (term.isEmpty()) customers.take(6)
        else customers.filter {
            it.name.lowercase().contains(term) || it.phone.orEmpty().lowercase().contains(term)
        }.take(6)
    }

    AlertDialog(
        onDismissRequest = { if (!state.isSubmitting) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .padding(horizontal = 16.dp)
            .widthIn(max = 520.dp)
            .fillMaxWidth(),
        title = { Text(stringResource(R.string.udhaari_dialog_title)) },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (!isOnline) {
                    Text(
                        text = stringResource(R.string.udhaari_online_only_banner),
                        color = MaterialTheme.colorScheme.error,
                        style = MaterialTheme.typography.bodySmall,
                        fontWeight = FontWeight.Medium,
                    )
                }

                if (state.pendingApprovalMessage != null) {
                    Card(
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.tertiaryContainer),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(
                            text = state.pendingApprovalMessage,
                            modifier = Modifier.padding(10.dp),
                            style = MaterialTheme.typography.bodySmall,
                            fontWeight = FontWeight.Medium,
                        )
                    }
                }

                if (state.creditLimitWarningMessage != null) {
                    Card(
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(
                            text = stringResource(R.string.udhaari_credit_warning_banner, state.creditLimitWarningMessage),
                            modifier = Modifier.padding(10.dp),
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                }

                if (state.isLockedForRetry) {
                    Card(
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(
                            text = stringResource(R.string.udhaari_retry_locked_hint),
                            modifier = Modifier.padding(10.dp),
                            style = MaterialTheme.typography.bodySmall,
                            fontWeight = FontWeight.Medium,
                        )
                    }
                }

                if (state.error != null) {
                    Text(
                        text = state.error.message,
                        color = MaterialTheme.colorScheme.error,
                        style = MaterialTheme.typography.bodySmall,
                    )
                }

                if (state.duplicateMatches.isNotEmpty()) {
                    Card(
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(10.dp),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            Text(
                                text = stringResource(R.string.udhaari_duplicate_phone_title),
                                style = MaterialTheme.typography.labelLarge,
                                fontWeight = FontWeight.SemiBold,
                            )
                            state.duplicateMatches.forEach { match ->
                                Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                    Text(
                                        text = listOfNotNull(match.name, match.phone, match.address)
                                            .filter { it.isNotBlank() }
                                            .joinToString(" • "),
                                        style = MaterialTheme.typography.bodySmall,
                                        fontWeight = FontWeight.Medium,
                                    )
                                    Text(
                                        text = stringResource(R.string.customer_due_label, Formatters.currency(match.outstandingBalance)),
                                        style = MaterialTheme.typography.labelSmall,
                                    )
                                    Button(
                                        onClick = { onUseExistingCustomer(match) },
                                        enabled = !state.isSubmitting,
                                    ) {
                                        Text(stringResource(R.string.udhaari_duplicate_use_existing))
                                    }
                                }
                            }
                            TextButton(
                                onClick = { onSubmit(true) },
                                enabled = !state.isSubmitting && isOnline,
                            ) {
                                Text(stringResource(R.string.udhaari_duplicate_create_anyway))
                            }
                        }
                    }
                }

                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    FilterChip(
                        selected = !state.isNewCustomer,
                        enabled = inputsEnabled,
                        onClick = {
                            onUpdate(state.copy(isNewCustomer = false, duplicateMatches = emptyList(), confirmDuplicatePhone = false, error = null))
                        },
                        label = { Text(stringResource(R.string.udhaari_mode_existing)) },
                    )
                    FilterChip(
                        selected = state.isNewCustomer,
                        enabled = inputsEnabled,
                        onClick = {
                            onUpdate(state.copy(isNewCustomer = true, duplicateMatches = emptyList(), confirmDuplicatePhone = false, error = null))
                        },
                        label = { Text(stringResource(R.string.udhaari_mode_new)) },
                    )
                }

                if (!state.isNewCustomer) {
                    if (!state.selectedCustomerId.isNullOrBlank()) {
                        Text(
                            text = "${stringResource(R.string.udhaari_customer_label)}: ${state.selectedCustomerName.orEmpty()}",
                            style = MaterialTheme.typography.bodyMedium,
                            fontWeight = FontWeight.SemiBold,
                        )
                    }
                    OutlinedTextField(
                        value = state.customerSearch,
                        onValueChange = { onUpdate(state.copy(customerSearch = it)) },
                        enabled = inputsEnabled,
                        label = { Text(stringResource(R.string.udhaari_customer_search_hint)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    filteredCustomers.forEach { cust ->
                        val selected = cust.id == state.selectedCustomerId
                        Card(
                            colors = CardDefaults.cardColors(
                                containerColor = if (selected) MaterialTheme.colorScheme.primaryContainer
                                else MaterialTheme.colorScheme.surfaceVariant,
                            ),
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable(enabled = inputsEnabled) {
                                    onUpdate(
                                        state.copy(
                                            selectedCustomerId = cust.id,
                                            selectedCustomerName = cust.name,
                                            error = null,
                                        ),
                                    )
                                },
                        ) {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(horizontal = 10.dp, vertical = 6.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Text(cust.name, style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.Medium)
                                Text(cust.phone.orEmpty(), style = MaterialTheme.typography.labelSmall)
                            }
                        }
                    }
                } else {
                    OutlinedTextField(
                        value = state.newName,
                        onValueChange = { onUpdate(state.copy(newName = it, error = null)) },
                        enabled = inputsEnabled,
                        label = { Text(stringResource(R.string.udhaari_customer_label)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = state.newPhone,
                        onValueChange = {
                            onUpdate(state.copy(newPhone = it, duplicateMatches = emptyList(), confirmDuplicatePhone = false, error = null))
                        },
                        enabled = inputsEnabled,
                        label = { Text(stringResource(R.string.udhaari_phone_label)) },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Phone),
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = state.newAddress,
                        onValueChange = { onUpdate(state.copy(newAddress = it)) },
                        enabled = inputsEnabled,
                        label = { Text(stringResource(R.string.udhaari_address_label)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = state.newLabelsText,
                        onValueChange = { onUpdate(state.copy(newLabelsText = it)) },
                        enabled = inputsEnabled,
                        label = { Text(stringResource(R.string.udhaari_labels_label)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = state.newGstin,
                        onValueChange = { onUpdate(state.copy(newGstin = it)) },
                        enabled = inputsEnabled,
                        label = { Text(stringResource(R.string.udhaari_gstin_label)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }

                HorizontalDivider()
                Text(stringResource(R.string.udhaari_type_label), style = MaterialTheme.typography.labelLarge)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    FilterChip(
                        selected = state.udhaariType == CustomerUdhaariTypes.UNITEMIZED_CREDIT,
                        enabled = inputsEnabled,
                        onClick = {
                            onUpdate(
                                state.copy(
                                    udhaariType = CustomerUdhaariTypes.UNITEMIZED_CREDIT,
                                    paymentAccountId = null,
                                    error = null,
                                ),
                            )
                        },
                        label = { Text(stringResource(R.string.udhaari_type_unitemized)) },
                    )
                    FilterChip(
                        selected = state.udhaariType == CustomerUdhaariTypes.CASH_GIVEN,
                        enabled = inputsEnabled,
                        onClick = {
                            val defaultAcct = filterAccountsForUdhaariMode(accounts, state.paymentMode, activeBranchId).firstOrNull()?.id
                            onUpdate(
                                state.copy(
                                    udhaariType = CustomerUdhaariTypes.CASH_GIVEN,
                                    paymentAccountId = state.paymentAccountId ?: defaultAcct,
                                    error = null,
                                ),
                            )
                        },
                        label = { Text(stringResource(R.string.udhaari_type_cash_given)) },
                    )
                }
                Text(
                    text = stringResource(
                        if (state.udhaariType == CustomerUdhaariTypes.CASH_GIVEN) {
                            R.string.udhaari_type_cash_given_hint
                        } else {
                            R.string.udhaari_type_unitemized_hint
                        },
                    ),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )

                OutlinedTextField(
                    value = state.amountText,
                    onValueChange = { onUpdate(state.copy(amountText = it, error = null)) },
                    enabled = inputsEnabled,
                    label = { Text(stringResource(R.string.udhaari_amount_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )

                if (state.udhaariType == CustomerUdhaariTypes.CASH_GIVEN) {
                    Text(stringResource(R.string.udhaari_payment_mode_label), style = MaterialTheme.typography.labelMedium)
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        listOf(
                            "Cash" to stringResource(R.string.pos_payment_cash),
                            "UPI" to stringResource(R.string.pos_payment_upi),
                            "BankTransfer" to stringResource(R.string.udhaari_payment_mode_bank),
                            "Cheque" to stringResource(R.string.udhaari_payment_mode_cheque),
                        ).forEach { (modeValue, label) ->
                            FilterChip(
                                selected = state.paymentMode == modeValue,
                                enabled = inputsEnabled,
                                onClick = {
                                    val firstAcct = filterAccountsForUdhaariMode(accounts, modeValue, activeBranchId).firstOrNull()?.id
                                    onUpdate(state.copy(paymentMode = modeValue, paymentAccountId = firstAcct, error = null))
                                },
                                label = { Text(label) },
                            )
                        }
                    }
                    Text(stringResource(R.string.udhaari_account_label), style = MaterialTheme.typography.labelMedium)
                    if (matchingAccounts.isEmpty()) {
                        Text(
                            text = stringResource(R.string.udhaari_no_accounts_hint),
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.error,
                        )
                    } else {
                        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            matchingAccounts.forEach { acct ->
                                FilterChip(
                                    selected = state.paymentAccountId == acct.id,
                                    enabled = inputsEnabled,
                                    onClick = { onUpdate(state.copy(paymentAccountId = acct.id, error = null)) },
                                    label = { Text(acct.name.orEmpty()) },
                                )
                            }
                        }
                    }
                }

                OutlinedTextField(
                    value = state.entryDate,
                    onValueChange = { onUpdate(state.copy(entryDate = it, error = null)) },
                    enabled = inputsEnabled,
                    label = { Text(stringResource(R.string.udhaari_entry_date_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    listOf(7L to R.string.pos_due_date_7d, 15L to R.string.pos_due_date_15d, 30L to R.string.pos_due_date_30d)
                        .forEach { (days, labelRes) ->
                            val target = today.plusDays(days).toString()
                            FilterChip(
                                selected = state.dueDate.trim() == target,
                                enabled = inputsEnabled,
                                onClick = { onUpdate(state.copy(dueDate = target)) },
                                label = { Text(stringResource(labelRes)) },
                            )
                        }
                }
                OutlinedTextField(
                    value = state.dueDate,
                    onValueChange = { onUpdate(state.copy(dueDate = it, error = null)) },
                    enabled = inputsEnabled,
                    label = { Text(stringResource(R.string.udhaari_due_date_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = state.notes,
                    onValueChange = { onUpdate(state.copy(notes = it, error = null)) },
                    enabled = inputsEnabled,
                    label = { Text(stringResource(R.string.udhaari_notes_label)) },
                    minLines = 2,
                    maxLines = 4,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = state.reference,
                    onValueChange = { onUpdate(state.copy(reference = it)) },
                    enabled = inputsEnabled,
                    label = { Text(stringResource(R.string.udhaari_reference_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            if (state.pendingApprovalMessage == null) {
                Button(
                    onClick = { onSubmit(false) },
                    enabled = isOnline && !state.isSubmitting,
                ) {
                    Text(
                        stringResource(
                            if (state.isSubmitting) R.string.action_saving
                        else if (state.isLockedForRetry) R.string.action_retry
                        else R.string.udhaari_submit_button,
                        ),
                    )
                }
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !state.isSubmitting) {
                Text(stringResource(if (state.pendingApprovalMessage != null) R.string.action_close else R.string.action_cancel))
            }
        },
    )
}

@Composable
fun ReverseUdhaariDialog(
    state: ReverseUdhaariDialogState,
    isOnline: Boolean,
    onReasonChanged: (String) -> Unit,
    onConfirm: () -> Unit,
    onDismiss: () -> Unit,
) {
    val isCashGiven = state.udhaari.udhaariType == CustomerUdhaariTypes.CASH_GIVEN
    AlertDialog(
        onDismissRequest = { if (!state.isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.udhaari_reverse_dialog_title)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(
                    text = "${state.udhaari.udhaariNumber.orEmpty()} • ${Formatters.currency(state.udhaari.amount ?: BigDecimal.ZERO)}",
                    fontWeight = FontWeight.SemiBold,
                )
                if (isCashGiven && !state.udhaari.paymentAccountName.isNullOrBlank()) {
                    Text(
                        text = stringResource(R.string.udhaari_reverse_cash_note, state.udhaari.paymentAccountName),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.secondary,
                    )
                }
                if (!isOnline) {
                    Text(
                        text = stringResource(R.string.udhaari_online_only_banner),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                if (state.isLockedForRetry) {
                    Text(
                        text = stringResource(R.string.udhaari_retry_locked_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.secondary,
                    )
                }
                if (state.error != null) {
                    Text(
                        text = state.error.message,
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                OutlinedTextField(
                    value = state.reason,
                    onValueChange = onReasonChanged,
                    enabled = !state.isSubmitting && !state.isLockedForRetry,
                    label = { Text(stringResource(R.string.udhaari_reverse_reason_label)) },
                    minLines = 2,
                    maxLines = 4,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                onClick = onConfirm,
                enabled = isOnline && !state.isSubmitting && (state.isLockedForRetry || state.reason.isNotBlank()),
            ) {
                Text(
                    stringResource(
                        if (state.isSubmitting) R.string.action_saving
                        else if (state.isLockedForRetry) R.string.action_retry
                        else R.string.udhaari_reverse_confirm,
                    ),
                )
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !state.isSubmitting) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

internal fun parseManualAllocationLines(entries: Map<String, String>): Pair<List<PaymentAllocationLineInput>?, Boolean> {
    val result = mutableListOf<PaymentAllocationLineInput>()
    for ((key, raw) in entries) {
        val trimmed = raw.trim()
        if (trimmed.isEmpty()) continue
        val amt = parsePositivePaymentAmount(trimmed) ?: return null to true
        result += if (key.startsWith("S:")) {
            PaymentAllocationLineInput(saleId = key.removePrefix("S:"), amount = amt)
        } else {
            PaymentAllocationLineInput(customerUdhaariId = key.removePrefix("U:"), amount = amt)
        }
    }
    return result to false
}

@Composable
fun AllocatePaymentDialog(
    state: AllocatePaymentDialogState,
    openSales: List<SaleSummaryDto>,
    openUdhaari: List<CustomerUdhaariDto>,
    remainingSalesCount: Int = 0,
    isLoadingMoreSales: Boolean = false,
    onLoadMoreSales: () -> Unit = {},
    onSubmit: (List<PaymentAllocationLineInput>) -> Unit,
    onDismiss: () -> Unit,
) {
    val amounts = remember(state.paymentId) { mutableStateMapOf<String, String>() }
    var invalidAmountError by remember(state.paymentId) { mutableStateOf(false) }
    val inputsEnabled = !state.isSubmitting && !state.isLockedForRetry
    AlertDialog(
        onDismissRequest = { if (!state.isSubmitting) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .padding(horizontal = 16.dp)
            .widthIn(max = 480.dp)
            .fillMaxWidth(),
        title = {
            Text(stringResource(R.string.udhaari_allocate_dialog_title, Formatters.currency(state.remainingUnallocated)))
        },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (state.isLockedForRetry) {
                    Text(
                        text = stringResource(R.string.udhaari_retry_locked_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.secondary,
                    )
                }
                if (invalidAmountError) {
                    Text(
                        text = stringResource(R.string.udhaari_allocate_invalid_amount),
                        color = MaterialTheme.colorScheme.error,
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
                if (openSales.isEmpty() && openUdhaari.isEmpty() && remainingSalesCount == 0) {
                    Text(
                        text = stringResource(R.string.udhaari_allocate_none),
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
                openSales.forEach { sale ->
                    val key = "S:${sale.id}"
                    val due = sale.balance ?: BigDecimal.ZERO
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(sale.invoiceNumber.orEmpty(), style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.Medium)
                            Text(Formatters.currency(due), style = MaterialTheme.typography.labelSmall)
                        }
                        OutlinedTextField(
                            value = amounts[key].orEmpty(),
                            onValueChange = {
                                amounts[key] = it
                                invalidAmountError = false
                            },
                            enabled = inputsEnabled,
                            placeholder = { Text(due.toPlainString()) },
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                            singleLine = true,
                            modifier = Modifier.widthIn(max = 120.dp),
                        )
                    }
                }
                if (remainingSalesCount > 0) {
                    TextButton(
                        onClick = onLoadMoreSales,
                        enabled = !state.isSubmitting && !isLoadingMoreSales,
                    ) {
                        Text(stringResource(R.string.udhaari_load_more, remainingSalesCount))
                    }
                }
                openUdhaari.forEach { ud ->
                    val key = "U:${ud.id}"
                    val due = ud.outstandingAmount ?: BigDecimal.ZERO
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = "${ud.udhaariNumber.orEmpty()} (${stringResource(
                                    if (ud.udhaariType == CustomerUdhaariTypes.CASH_GIVEN) R.string.udhaari_type_cash_given
                                    else R.string.udhaari_type_unitemized,
                                )})",
                                style = MaterialTheme.typography.bodySmall,
                                fontWeight = FontWeight.Medium,
                            )
                            Text(Formatters.currency(due), style = MaterialTheme.typography.labelSmall)
                        }
                        OutlinedTextField(
                            value = amounts[key].orEmpty(),
                            onValueChange = {
                                amounts[key] = it
                                invalidAmountError = false
                            },
                            enabled = inputsEnabled,
                            placeholder = { Text(due.toPlainString()) },
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                            singleLine = true,
                            modifier = Modifier.widthIn(max = 120.dp),
                        )
                    }
                }
            }
        },
        confirmButton = {
            Button(
                onClick = {
                    if (state.isLockedForRetry) {
                        onSubmit(state.lockedAllocations.orEmpty())
                        return@Button
                    }
                    val (lines, hasInvalid) = parseManualAllocationLines(amounts)
                    if (hasInvalid || lines == null) {
                        invalidAmountError = true
                        return@Button
                    }
                    invalidAmountError = false
                    onSubmit(lines)
                },
                enabled = !state.isSubmitting,
            ) {
                Text(
                    stringResource(
                        if (state.isSubmitting) R.string.action_saving
                        else if (state.isLockedForRetry) R.string.action_retry
                        else R.string.action_save,
                    ),
                )
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !state.isSubmitting) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}
