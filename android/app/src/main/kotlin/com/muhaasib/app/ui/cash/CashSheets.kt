package com.muhaasib.app.ui.cash

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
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
import com.muhaasib.app.api.generated.models.CashMovementSummaryDto
import com.muhaasib.app.api.generated.models.DailyCashSessionDetailDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.FinancialAccountLedgerResponseDto
import com.muhaasib.app.api.generated.models.InternalTransferDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.CashAccountTypes
import com.muhaasib.app.data.repository.CashSessionStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLinearLoadingIndicator
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.parseBoundedNonNegativeMoney
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.util.Locale

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun CreateFinancialAccountSheet(
    branches: List<BranchEntity>,
    defaultBranchId: String?,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (
        code: String,
        name: String,
        accountType: String,
        branchId: String?,
        ownerUserId: String?,
        bankName: String?,
        accountNumberLast4: String?,
        upiVpa: String?,
    ) -> Unit,
) {
    var code by remember { mutableStateOf("") }
    var name by remember { mutableStateOf("") }
    var accountType by remember { mutableStateOf(CashAccountTypes.BANK) }
    var typeMenuOpen by remember { mutableStateOf(false) }
    var selectedBranchId by remember { mutableStateOf(defaultBranchId.orEmpty()) }
    var branchMenuOpen by remember { mutableStateOf(false) }
    var ownerUserId by remember { mutableStateOf("") }
    var bankName by remember { mutableStateOf("") }
    var last4 by remember { mutableStateOf("") }
    var upiVpa by remember { mutableStateOf("") }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(R.string.cash_new_account),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            actionError?.let {
                ApiErrorBanner(
                    error = it,
                    onDismiss = onDismissError,
                    screenContext = "Cash / Create Account",
                )
            }
            OutlinedTextField(
                value = code,
                onValueChange = { code = it },
                label = { Text(stringResource(R.string.cash_field_code)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = name,
                onValueChange = { name = it },
                label = { Text(stringResource(R.string.cash_field_name)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Box {
                OutlinedButton(
                    onClick = { typeMenuOpen = true },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp),
                ) {
                    Text(localizedAccountType(accountType))
                }
                DropdownMenu(expanded = typeMenuOpen, onDismissRequest = { typeMenuOpen = false }) {
                    CashAccountTypes.creatableByOwner.forEach { candidate ->
                        DropdownMenuItem(
                            text = { Text(localizedAccountType(candidate)) },
                            onClick = {
                                accountType = candidate
                                typeMenuOpen = false
                            },
                        )
                    }
                }
            }
            if (branches.isNotEmpty() && accountType == CashAccountTypes.SHOP_CASH) {
                val selectedBranch = branches.firstOrNull { it.id == selectedBranchId }
                Box {
                    OutlinedButton(
                        onClick = { branchMenuOpen = true },
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp),
                    ) {
                        Text(selectedBranch?.let { "${it.name} (${it.code})" } ?: stringResource(R.string.select_shop_prompt))
                    }
                    DropdownMenu(expanded = branchMenuOpen, onDismissRequest = { branchMenuOpen = false }) {
                        branches.forEach { branch ->
                            DropdownMenuItem(
                                text = { Text("${branch.name} (${branch.code})") },
                                onClick = {
                                    selectedBranchId = branch.id
                                    branchMenuOpen = false
                                },
                            )
                        }
                    }
                }
            }
            if (accountType == CashAccountTypes.WORKER_CASH) {
                OutlinedTextField(
                    value = ownerUserId,
                    onValueChange = { ownerUserId = it },
                    label = { Text(stringResource(R.string.cash_field_worker_user_id)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            if (accountType == CashAccountTypes.BANK) {
                OutlinedTextField(
                    value = bankName,
                    onValueChange = { bankName = it },
                    label = { Text(stringResource(R.string.cash_field_bank_name)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = last4,
                    onValueChange = { last4 = it.take(4) },
                    label = { Text(stringResource(R.string.cash_field_last4)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            if (accountType == CashAccountTypes.UPI) {
                OutlinedTextField(
                    value = upiVpa,
                    onValueChange = { upiVpa = it },
                    label = { Text(stringResource(R.string.cash_field_upi_vpa)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    onClick = {
                        onSubmit(
                            code,
                            name,
                            accountType,
                            if (accountType == CashAccountTypes.SHOP_CASH) selectedBranchId else null,
                            if (accountType == CashAccountTypes.WORKER_CASH) ownerUserId else null,
                            bankName.ifBlank { null },
                            last4.ifBlank { null },
                            upiVpa.ifBlank { null },
                        )
                    },
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_save))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun EditFinancialAccountSheet(
    account: FinancialAccountDto,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (name: String, bankName: String?, last4: String?, upiVpa: String?) -> Unit,
) {
    var name by remember(account.id) { mutableStateOf(account.name.orEmpty()) }
    var bankName by remember(account.id) { mutableStateOf(account.bankName.orEmpty()) }
    var last4 by remember(account.id) { mutableStateOf(account.accountNumberLast4.orEmpty()) }
    var upiVpa by remember(account.id) { mutableStateOf(account.upiVpa.orEmpty()) }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(R.string.cash_edit_account_title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            actionError?.let {
                ApiErrorBanner(
                    error = it,
                    onDismiss = onDismissError,
                    screenContext = "Cash / Edit Account",
                )
            }
            OutlinedTextField(
                value = name,
                onValueChange = { name = it },
                label = { Text(stringResource(R.string.cash_field_name)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = bankName,
                onValueChange = { bankName = it },
                label = { Text(stringResource(R.string.cash_field_bank_name)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = last4,
                onValueChange = { last4 = it.take(4) },
                label = { Text(stringResource(R.string.cash_field_last4)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = upiVpa,
                onValueChange = { upiVpa = it },
                label = { Text(stringResource(R.string.cash_field_upi_vpa)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    onClick = {
                        onSubmit(name, bankName.ifBlank { null }, last4.ifBlank { null }, upiVpa.ifBlank { null })
                    },
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_save))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun AccountLedgerSheet(
    ledger: FinancialAccountLedgerResponseDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    isLoading: Boolean,
    actionError: ApiError?,
    onDismissError: () -> Unit,
    onRefresh: (fromDate: String?, toDate: String?) -> Unit,
    onDismiss: () -> Unit,
) {
    var fromDate by remember(ledger.account?.id) { mutableStateOf("") }
    var toDate by remember(ledger.account?.id) { mutableStateOf("") }
    val entries = ledger.propertyEntries.orEmpty()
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
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = ledger.account?.name ?: stringResource(R.string.cash_view_ledger),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (isLoading) MuhaasibLinearLoadingIndicator()
            actionError?.let {
                ApiErrorBanner(
                    error = it,
                    onDismiss = onDismissError,
                    screenContext = "Cash / Account Ledger",
                )
            }
            Surface(
                shape = MaterialTheme.shapes.large,
                color = MaterialTheme.colorScheme.surfaceContainer,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(14.dp),
                    horizontalArrangement = Arrangement.SpaceBetween,
                ) {
                    Column {
                        Text(
                            stringResource(R.string.cash_label_opening),
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        CurrencyText(amount = ledger.openingBalance, style = MaterialTheme.typography.titleSmall)
                    }
                    Column(horizontalAlignment = Alignment.End) {
                        Text(
                            stringResource(R.string.cash_label_closing),
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        CurrencyText(amount = ledger.closingBalance, style = MaterialTheme.typography.titleSmall)
                    }
                }
            }
            Row(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                OutlinedTextField(
                    value = fromDate,
                    onValueChange = { fromDate = it },
                    label = { Text(stringResource(R.string.cash_field_from_date)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
                OutlinedTextField(
                    value = toDate,
                    onValueChange = { toDate = it },
                    label = { Text(stringResource(R.string.cash_field_to_date)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.weight(1f),
                )
            }
            OutlinedButton(
                onClick = { onRefresh(fromDate.ifBlank { null }, toDate.ifBlank { null }) },
                enabled = !isLoading,
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier.heightIn(min = 48.dp),
            ) {
                Text(stringResource(R.string.action_refresh))
            }
            HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f))
            if (entries.isEmpty()) {
                Text(
                    stringResource(R.string.cash_ledger_empty),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            } else {
                entries.forEach { entry ->
                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(vertical = 4.dp),
                        verticalArrangement = Arrangement.spacedBy(2.dp),
                    ) {
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            Text(
                                entry.entryType.orEmpty(),
                                style = MaterialTheme.typography.labelMedium,
                                fontWeight = FontWeight.SemiBold,
                            )
                            Text(
                                MuhaasibDateFormatters.friendlyDate(
                                    isoDate = entry.entryDate,
                                    locale = locale,
                                    todayLabel = todayLabel,
                                    yesterdayLabel = yesterdayLabel,
                                ),
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            Text(
                                text = "Dr ${Formatters.currency(entry.debit)} • Cr ${Formatters.currency(entry.credit)}",
                                style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                            )
                            CurrencyText(
                                amount = entry.runningBalance,
                                style = MaterialTheme.typography.bodySmall,
                                fontWeight = FontWeight.SemiBold,
                            )
                        }
                        entry.notes?.takeIf { it.isNotBlank() }?.let {
                            Text(
                                it,
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                    HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.4f))
                }
            }
            TextButton(onClick = onDismiss, modifier = Modifier.align(Alignment.End)) {
                Text(stringResource(R.string.action_close))
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun CreateTransferSheet(
    transferableAccounts: List<FinancialAccountDto>,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onContinueToConfirm: (
        fromAccountId: String,
        toAccountId: String,
        amountText: String,
        transferDate: String?,
        reference: String?,
        notes: String?,
    ) -> Unit,
) {
    var fromAccountId by remember { mutableStateOf(transferableAccounts.firstOrNull()?.id.orEmpty()) }
    var toAccountId by remember { mutableStateOf(transferableAccounts.getOrNull(1)?.id.orEmpty()) }
    var fromMenuOpen by remember { mutableStateOf(false) }
    var toMenuOpen by remember { mutableStateOf(false) }
    var amountText by remember { mutableStateOf("") }
    var transferDate by remember { mutableStateOf("") }
    var reference by remember { mutableStateOf("") }
    var notes by remember { mutableStateOf("") }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(R.string.cash_new_transfer),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            actionError?.let {
                ApiErrorBanner(
                    error = it,
                    onDismiss = onDismissError,
                    screenContext = "Cash / New Transfer",
                )
            }
            Text(stringResource(R.string.cash_field_from_account), style = MaterialTheme.typography.labelMedium)
            Box {
                OutlinedButton(
                    onClick = { fromMenuOpen = true },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp),
                ) {
                    val acc = transferableAccounts.firstOrNull { it.id == fromAccountId }
                    Text(acc?.let { "${it.name} (${Formatters.currency(it.balance)})" } ?: "—")
                }
                DropdownMenu(expanded = fromMenuOpen, onDismissRequest = { fromMenuOpen = false }) {
                    transferableAccounts.forEach { acc ->
                        DropdownMenuItem(
                            text = { Text("${acc.name} (${acc.code})") },
                            onClick = {
                                fromAccountId = acc.id.orEmpty()
                                fromMenuOpen = false
                            },
                        )
                    }
                }
            }
            Text(stringResource(R.string.cash_field_to_account), style = MaterialTheme.typography.labelMedium)
            Box {
                OutlinedButton(
                    onClick = { toMenuOpen = true },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp),
                ) {
                    val acc = transferableAccounts.firstOrNull { it.id == toAccountId }
                    Text(acc?.let { "${it.name} (${Formatters.currency(it.balance)})" } ?: "—")
                }
                DropdownMenu(expanded = toMenuOpen, onDismissRequest = { toMenuOpen = false }) {
                    transferableAccounts.forEach { acc ->
                        DropdownMenuItem(
                            text = { Text("${acc.name} (${acc.code})") },
                            onClick = {
                                toAccountId = acc.id.orEmpty()
                                toMenuOpen = false
                            },
                        )
                    }
                }
            }
            OutlinedTextField(
                value = amountText,
                onValueChange = { amountText = it },
                label = { Text(stringResource(R.string.cash_field_amount)) },
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = transferDate,
                onValueChange = { transferDate = it },
                label = { Text(stringResource(R.string.cash_field_date_optional)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = reference,
                onValueChange = { reference = it },
                label = { Text(stringResource(R.string.cash_field_reference)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = notes,
                onValueChange = { notes = it },
                label = { Text(stringResource(R.string.cash_field_notes)) },
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    onClick = {
                        onContinueToConfirm(
                            fromAccountId,
                            toAccountId,
                            amountText,
                            transferDate.ifBlank { null },
                            reference.ifBlank { null },
                            notes.ifBlank { null },
                        )
                    },
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.cash_review_transfer))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun ConfirmTransferSheet(
    draft: TransferConfirmationDraft,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onConfirm: () -> Unit,
) {
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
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
            Text(
                text = stringResource(R.string.cash_confirm_transfer_title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                actionError?.let {
                    ApiErrorBanner(
                        error = it,
                        onDismiss = onDismissError,
                        screenContext = "Cash / Confirm Transfer",
                    )
                }
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(14.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Text("${stringResource(R.string.cash_field_from_account)}: ${draft.fromAccount.name}")
                        Text("${stringResource(R.string.cash_field_to_account)}: ${draft.toAccount.name}")
                        CurrencyText(
                            amount = draft.amount,
                            style = MaterialTheme.typography.headlineSmall,
                        )
                        draft.transferDate?.let {
                            Text(
                                MuhaasibDateFormatters.friendlyDate(it, locale = locale, todayLabel = todayLabel, yesterdayLabel = yesterdayLabel),
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                        draft.reference?.let {
                            Text(stringResource(R.string.sync_ref_label, it), style = MaterialTheme.typography.bodySmall)
                        }
                        draft.notes?.let {
                            Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
                Text(
                    text = stringResource(R.string.cash_transfers_note),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_back)) }
                Button(
                    onClick = onConfirm,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.cash_confirm_post_transfer))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun TransferDetailSheet(
    transfer: InternalTransferDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    isOwner: Boolean,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onReverse: (reason: String, reversalDate: String?) -> Unit,
) {
    var reversalReason by remember(transfer.id) { mutableStateOf("") }
    var reversalDate by remember(transfer.id) { mutableStateOf("") }
    val canReverse = isOwner && transfer.isReversal != true && transfer.reversedByTransferId.isNullOrBlank()
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text(
                text = transfer.transferNumber.orEmpty(),
                style = MaterialTheme.typography.titleLarge.withTabularNumerals(),
                fontWeight = FontWeight.Bold,
            )
            actionError?.let {
                ApiErrorBanner(
                    error = it,
                    onDismiss = onDismissError,
                    screenContext = "Cash / Transfer Detail",
                )
            }
            Text("${transfer.fromAccountName.orEmpty()} → ${transfer.toAccountName.orEmpty()}", fontWeight = FontWeight.SemiBold)
            CurrencyText(amount = transfer.amount, style = MaterialTheme.typography.headlineSmall)
            Text(
                MuhaasibDateFormatters.friendlyDate(
                    isoDate = transfer.transferDate,
                    locale = locale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
                ),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            transfer.reference?.takeIf { it.isNotBlank() }?.let {
                Text(stringResource(R.string.sync_ref_label, it), style = MaterialTheme.typography.bodySmall)
            }
            transfer.notes?.takeIf { it.isNotBlank() }?.let {
                Text(it, style = MaterialTheme.typography.bodySmall)
            }
            transfer.reversalReason?.takeIf { it.isNotBlank() }?.let {
                Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error)
            }

            if (canReverse) {
                HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                Text(stringResource(R.string.cash_reverse_transfer), style = MaterialTheme.typography.titleSmall)
                OutlinedTextField(
                    value = reversalReason,
                    onValueChange = { reversalReason = it },
                    label = { Text(stringResource(R.string.cash_field_reason)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = reversalDate,
                    onValueChange = { reversalDate = it },
                    label = { Text(stringResource(R.string.cash_field_date_optional)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                Button(
                    onClick = { onReverse(reversalReason, reversalDate.ifBlank { null }) },
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.cash_reverse_transfer))
                }
            }
            TextButton(onClick = onDismiss, modifier = Modifier.align(Alignment.End)) {
                Text(stringResource(R.string.action_close))
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun OpenDailyCashSessionSheet(
    branchLabel: String,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (openingCashText: String, businessDate: String?, notes: String?) -> Unit,
) {
    var openingCash by remember { mutableStateOf("") }
    var businessDate by remember { mutableStateOf("") }
    var notes by remember { mutableStateOf("") }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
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
            Text(
                text = stringResource(R.string.cash_open_day),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                actionError?.let {
                    ApiErrorBanner(
                        error = it,
                        onDismiss = onDismissError,
                        screenContext = "Cash / Open Day",
                    )
                }
                if (branchLabel.isNotBlank()) {
                    Text(branchLabel, style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                OutlinedTextField(
                    value = openingCash,
                    onValueChange = { openingCash = it },
                    label = { Text(stringResource(R.string.cash_label_opening)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = businessDate,
                    onValueChange = { businessDate = it },
                    label = { Text(stringResource(R.string.cash_field_date_optional)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = notes,
                    onValueChange = { notes = it },
                    label = { Text(stringResource(R.string.cash_field_notes)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    onClick = { onSubmit(openingCash, businessDate.ifBlank { null }, notes.ifBlank { null }) },
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.cash_open_day))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun DailyCashSessionDetailSheet(
    detail: DailyCashSessionDetailDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    isOwner: Boolean,
    isLoading: Boolean,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmitClosing: (countedCashText: String, discrepancyReason: String?) -> Unit,
    onApprove: (notes: String?) -> Unit,
    onReject: (reason: String) -> Unit,
    onReopen: (reason: String) -> Unit,
) {
    val session = detail.session ?: return
    val live = detail.liveCashCalculation
    var countedCash by remember(session.id, session.rowVersion) {
        mutableStateOf(session.countedClosingCash?.toPlainString().orEmpty())
    }
    var discrepancyReason by remember(session.id, session.rowVersion) {
        mutableStateOf(session.discrepancyReason.orEmpty())
    }
    var approvalNotes by remember(session.id, session.rowVersion) { mutableStateOf("") }
    var actionReason by remember(session.id, session.rowVersion) { mutableStateOf("") }

    val expectedClosing = live?.expectedClosingCash ?: session.expectedClosingCash
    val parsedCounted = parseBoundedNonNegativeMoney(countedCash)
    val previewDiscrepancy = if (parsedCounted != null && expectedClosing != null) {
        parsedCounted.subtract(expectedClosing)
    } else {
        null
    }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = MuhaasibDateFormatters.friendlyDate(
                            isoDate = session.businessDate,
                            locale = locale,
                            todayLabel = todayLabel,
                            yesterdayLabel = yesterdayLabel,
                        ),
                        style = MaterialTheme.typography.titleLarge,
                        fontWeight = FontWeight.Bold,
                    )
                    Text(
                        text = session.branchName.orEmpty(),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                StatusPill(
                    text = localizedSessionStatus(session.status.orEmpty()),
                    tone = sessionStatusTone(session.status.orEmpty()),
                )
            }
            if (isLoading) MuhaasibLinearLoadingIndicator()
            actionError?.let {
                ApiErrorBanner(
                    error = it,
                    onDismiss = onDismissError,
                    screenContext = "Cash / Daily Session",
                )
            }
            Text(
                "${stringResource(R.string.cash_label_opening)}: ${Formatters.currency(session.openingCash)}",
                style = MaterialTheme.typography.labelLarge.withTabularNumerals(),
            )

            live?.let { CashMovementBreakdown(it) }

            when (session.status) {
                CashSessionStatuses.OPEN -> {
                    HorizontalDivider()
                    Text(stringResource(R.string.cash_submit_closing), style = MaterialTheme.typography.titleSmall)
                    OutlinedTextField(
                        value = countedCash,
                        onValueChange = { countedCash = it },
                        label = { Text(stringResource(R.string.cash_label_counted)) },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    previewDiscrepancy?.let { diff ->
                        Text(
                            text = "${stringResource(R.string.cash_label_discrepancy)}: ${Formatters.currency(diff)}",
                            style = MaterialTheme.typography.labelLarge.withTabularNumerals(),
                            color = if (diff.compareTo(BigDecimal.ZERO) == 0) {
                                MaterialTheme.colorScheme.primary
                            } else {
                                MaterialTheme.colorScheme.error
                            },
                        )
                    }
                    OutlinedTextField(
                        value = discrepancyReason,
                        onValueChange = { discrepancyReason = it },
                        label = { Text(stringResource(R.string.cash_field_discrepancy_reason)) },
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Button(
                        onClick = { onSubmitClosing(countedCash, discrepancyReason.ifBlank { null }) },
                        enabled = !isSubmitting,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.cash_submit_closing))
                    }
                }

                CashSessionStatuses.PENDING_APPROVAL -> {
                    HorizontalDivider()
                    Text(
                        "${stringResource(R.string.cash_label_expected)}: ${Formatters.currency(session.expectedClosingCash)}",
                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                    )
                    Text(
                        "${stringResource(R.string.cash_label_counted)}: ${Formatters.currency(session.countedClosingCash)}",
                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                    )
                    Text(
                        "${stringResource(R.string.cash_label_discrepancy)}: ${Formatters.currency(session.discrepancyAmount)}",
                        style = MaterialTheme.typography.labelLarge.withTabularNumerals(),
                        color = MaterialTheme.colorScheme.error,
                    )
                    session.discrepancyReason?.takeIf { it.isNotBlank() }?.let {
                        Text("${stringResource(R.string.cash_field_reason)}: $it", style = MaterialTheme.typography.bodySmall)
                    }
                    if (isOwner) {
                        OutlinedTextField(
                            value = approvalNotes,
                            onValueChange = { approvalNotes = it },
                            label = { Text(stringResource(R.string.cash_field_notes)) },
                            shape = MaterialTheme.shapes.medium,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Button(
                            onClick = { onApprove(approvalNotes.ifBlank { null }) },
                            enabled = !isSubmitting,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.cash_approve_closing))
                        }
                        OutlinedTextField(
                            value = actionReason,
                            onValueChange = { actionReason = it },
                            label = { Text(stringResource(R.string.cash_field_reject_reason)) },
                            shape = MaterialTheme.shapes.medium,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        OutlinedButton(
                            onClick = { onReject(actionReason) },
                            enabled = !isSubmitting,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.cash_reject_closing))
                        }
                    } else {
                        Text(
                            text = stringResource(R.string.cash_pending_owner_approval_hint),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }

                CashSessionStatuses.CLOSED -> {
                    HorizontalDivider()
                    Text(
                        "${stringResource(R.string.cash_label_expected)}: ${Formatters.currency(session.expectedClosingCash)}",
                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                    )
                    Text(
                        "${stringResource(R.string.cash_label_counted)}: ${Formatters.currency(session.countedClosingCash)}",
                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                    )
                    if (isOwner) {
                        OutlinedTextField(
                            value = actionReason,
                            onValueChange = { actionReason = it },
                            label = { Text(stringResource(R.string.cash_field_reopen_reason)) },
                            shape = MaterialTheme.shapes.medium,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        OutlinedButton(
                            onClick = { onReopen(actionReason) },
                            enabled = !isSubmitting,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.cash_reopen_day))
                        }
                    }
                }
            }

            val events = detail.events.orEmpty()
            if (events.isNotEmpty()) {
                HorizontalDivider()
                Text(stringResource(R.string.cash_events_title), style = MaterialTheme.typography.titleSmall)
                events.forEach { evt ->
                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(vertical = 2.dp),
                    ) {
                        Text(
                            evt.eventType.orEmpty(),
                            style = MaterialTheme.typography.labelMedium,
                            fontWeight = FontWeight.SemiBold,
                        )
                        evt.reason?.takeIf { it.isNotBlank() }?.let {
                            Text(it, style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
            }
            Spacer(Modifier.height(2.dp))
            TextButton(onClick = onDismiss, modifier = Modifier.align(Alignment.End)) {
                Text(stringResource(R.string.action_close))
            }
        }
    }
}

@Composable
private fun CashMovementBreakdown(summary: CashMovementSummaryDto) {
    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainer,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(
            modifier = Modifier.padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            Text(stringResource(R.string.cash_live_summary_title), style = MaterialTheme.typography.titleSmall)
            SummaryRow("Opening Cash", summary.openingCash)
            SummaryRow("Cash Sales", summary.cashSalesCollected)
            SummaryRow("Customer Cash Payments", summary.customerCashPaymentsTotal)
            SummaryRow("Verified Wasooli Deposits", summary.verifiedWasooliDepositsIn)
            SummaryRow("Savings Cash Deposits", summary.savingsCashDepositsIn)
            SummaryRow("Savings Cash Withdrawals (-)", summary.savingsCashWithdrawalsOut)
            SummaryRow("Cash Expenses (-)", summary.cashExpensesOut)
            SummaryRow("Supplier Cash Payments (-)", summary.cashSupplierPaymentsOut)
            SummaryRow("Unregistered Cash Purchases (-)", summary.unregisteredCashPurchasesOut)
            SummaryRow("Employee Advances Out (-)", summary.cashEmployeeAdvancesDisbursedOut)
            SummaryRow("Employee Advance Repayments", summary.cashEmployeeAdvanceRepaymentsIn)
            SummaryRow("Liability Cash Repayments (-)", summary.cashLiabilityRepaymentsOut)
            SummaryRow("Transfers In", summary.internalTransfersIn)
            SummaryRow("Transfers Out (-)", summary.internalTransfersOut)
            HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(
                    stringResource(R.string.cash_label_expected),
                    fontWeight = FontWeight.Bold,
                    style = MaterialTheme.typography.bodyMedium,
                )
                CurrencyText(
                    amount = summary.expectedClosingCash,
                    style = MaterialTheme.typography.bodyMedium,
                )
            }
        }
    }
}

@Composable
private fun SummaryRow(label: String, amount: BigDecimal?) {
    if (amount == null || amount.compareTo(BigDecimal.ZERO) == 0) return
    Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        Text(label, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(
            Formatters.currency(amount),
            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
        )
    }
}
