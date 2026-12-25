package com.muhaasib.app.ui.liabilities

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Payments
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.data.repository.ExpensePaymentModes
import com.muhaasib.app.data.repository.LiabilityAdminDto
import com.muhaasib.app.data.repository.LiabilityStatuses
import com.muhaasib.app.data.repository.LiabilityTypes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.OwnerOnlyAccessCard
import com.muhaasib.app.ui.components.parsePositivePaymentAmount
import java.math.BigDecimal
import java.time.LocalDate
import java.time.ZoneId

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun LiabilitiesScreen(
    state: LiabilitiesUiState,
    onRefresh: () -> Unit,
    onLoadPage: (Int) -> Unit,
    onOpenDetail: (String) -> Unit,
    onCloseDetail: () -> Unit,
    onCreateLiability: (String, String, String?, BigDecimal, String?, String?, () -> Unit) -> Unit,
    onUpdateLiability: (String, String, String?, String?, String?, String?, () -> Unit) -> Unit,
    onRecordRepayment: (String, String, BigDecimal, String, String, String?, String?, String?, () -> Unit) -> Unit,
    onRetryPendingRepayment: () -> Unit = {},
    onDismissPendingRepayment: () -> Unit = {},
    onDismissListError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    if (!state.isOwner) {
        OwnerOnlyAccessCard(
            title = stringResource(R.string.wave_d_owner_only_title),
            message = stringResource(R.string.wave_d_owner_only_message),
            modifier = modifier,
        )
        return
    }

    var showCreateDialog by remember { mutableStateOf(false) }
    var editTarget by remember { mutableStateOf<LiabilityAdminDto?>(null) }
    var repayTarget by remember { mutableStateOf<LiabilityAdminDto?>(null) }

    Column(modifier = modifier.fillMaxSize()) {
        if (state.isLoadingList || state.isLoadingDetail || state.isSubmitting) {
            LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
        }

        LazyColumn(
            modifier = Modifier
                .fillMaxSize()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            if (state.actionError != null) {
                item(key = "liab-action-err") {
                    ApiErrorBanner(
                        error = state.actionError,
                        onDismiss = onDismissActionError,
                        screenContext = "Liabilities",
                    )
                }
            }
            state.pendingRepayment?.let { pending ->
                item(key = "liab-pending-repayment") {
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
                    ) {
                        Column(
                            modifier = Modifier.padding(12.dp),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            Text(
                                text = stringResource(
                                    R.string.liab_pending_repayment_banner,
                                    Formatters.currency(pending.amount),
                                    pending.liabilityTitle,
                                    pending.paymentDate,
                                ),
                                style = MaterialTheme.typography.bodySmall,
                                fontWeight = FontWeight.SemiBold,
                            )
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                Button(enabled = !state.isSubmitting, onClick = onRetryPendingRepayment) {
                                    Text(stringResource(R.string.liab_retry_pending))
                                }
                                TextButton(enabled = !state.isSubmitting, onClick = onDismissPendingRepayment) {
                                    Text(stringResource(R.string.liab_dismiss_pending))
                                }
                            }
                        }
                    }
                }
            }
            if (state.listError != null) {
                item(key = "liab-list-err") {
                    ApiErrorBanner(
                        error = state.listError,
                        onDismiss = onDismissListError,
                        actionLabel = stringResource(R.string.action_retry),
                        onAction = onRefresh,
                        screenContext = "Liabilities / List",
                    )
                }
            }

            item(key = "liab-header") {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Button(onClick = { showCreateDialog = true }) {
                        Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(stringResource(R.string.liab_add))
                    }
                    IconButton(onClick = onRefresh) {
                        Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }
            }

            if (state.items.isEmpty() && !state.isLoadingList && state.listError == null) {
                item(key = "liab-empty") {
                    Text(
                        text = stringResource(R.string.liab_empty),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }

            items(state.items, key = { it.id }) { item ->
                Card(
                    onClick = { onOpenDetail(item.id) },
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(12.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(item.title, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.Bold)
                                item.lenderName?.takeIf { it.isNotBlank() }?.let {
                                    Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                }
                            }
                            FlowRow(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                                AssistChip(onClick = {}, label = { Text(item.type) })
                                AssistChip(onClick = {}, label = { Text(item.status ?: LiabilityStatuses.ACTIVE) })
                            }
                        }
                        Text(
                            text = stringResource(
                                R.string.liab_balance_format,
                                Formatters.currency(item.currentBalance),
                                Formatters.currency(item.totalPrincipal),
                            ),
                            style = MaterialTheme.typography.bodyMedium,
                            fontWeight = FontWeight.SemiBold,
                        )
                        item.dueDate?.takeIf { it.isNotBlank() }?.let {
                            Text(
                                text = stringResource(R.string.liab_due_date_format, it),
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            if (item.currentBalance > BigDecimal.ZERO) {
                                Button(onClick = { repayTarget = item }) {
                                    Icon(Icons.Default.Payments, contentDescription = null, modifier = Modifier.size(18.dp))
                                    Spacer(Modifier.width(4.dp))
                                    Text(stringResource(R.string.liab_record_repayment))
                                }
                            }
                            OutlinedButton(onClick = { editTarget = item }) {
                                Text(stringResource(R.string.action_edit))
                            }
                        }
                    }
                }
            }

            if (state.totalCount > state.pageSize) {
                item(key = "liab-pager") {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = stringResource(R.string.liab_page_format, state.page, state.totalCount),
                            style = MaterialTheme.typography.labelMedium,
                        )
                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            TextButton(enabled = state.page > 1 && !state.isLoadingList, onClick = { onLoadPage(state.page - 1) }) {
                                Text(stringResource(R.string.action_previous))
                            }
                            TextButton(enabled = state.hasMore && !state.isLoadingList, onClick = { onLoadPage(state.page + 1) }) {
                                Text(stringResource(R.string.action_next))
                            }
                        }
                    }
                }
            }
        }
    }

    state.selectedLiability?.let { detail ->
        AlertDialog(
            onDismissRequest = onCloseDetail,
            title = { Text(detail.title) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text("${detail.type} • ${detail.status ?: LiabilityStatuses.ACTIVE}")
                    detail.lenderName?.takeIf { it.isNotBlank() }?.let { Text(stringResource(R.string.liab_lender_format, it)) }
                    Text(
                        stringResource(
                            R.string.liab_balance_format,
                            Formatters.currency(detail.currentBalance),
                            Formatters.currency(detail.totalPrincipal),
                        ),
                        fontWeight = FontWeight.Bold,
                    )
                    detail.dueDate?.takeIf { it.isNotBlank() }?.let { Text(stringResource(R.string.liab_due_date_format, it)) }
                    detail.notes?.takeIf { it.isNotBlank() }?.let { Text(it, style = MaterialTheme.typography.bodySmall) }
                }
            },
            confirmButton = {
                if (detail.currentBalance > BigDecimal.ZERO) {
                    Button(onClick = {
                        onCloseDetail()
                        repayTarget = detail
                    }) { Text(stringResource(R.string.liab_record_repayment)) }
                }
            },
            dismissButton = {
                TextButton(onClick = onCloseDetail) { Text(stringResource(R.string.action_close)) }
            },
        )
    }

    if (showCreateDialog) {
        LiabilityEditorDialog(
            existing = null,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showCreateDialog = false },
            onCreate = { title, type, lender, principal, dueDate, notes ->
                onCreateLiability(title, type, lender, principal, dueDate, notes) { showCreateDialog = false }
            },
            onUpdate = { _, _, _, _, _ -> },
        )
    }
    editTarget?.let { target ->
        LiabilityEditorDialog(
            existing = target,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { editTarget = null },
            onCreate = { _, _, _, _, _, _ -> },
            onUpdate = { title, lender, dueDate, status, notes ->
                onUpdateLiability(target.id, title, lender, dueDate, status, notes) { editTarget = null }
            },
        )
    }
    repayTarget?.let { target ->
        RecordRepaymentDialog(
            liability = target,
            accounts = state.paymentAccounts,
            branchId = state.activeBranchId,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { repayTarget = null },
            onSubmit = { amount, mode, date, notes, accountId, confirmedBranchId ->
                onRecordRepayment(target.id, target.title, amount, mode, date, notes, accountId, confirmedBranchId) {
                    repayTarget = null
                }
            },
        )
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun LiabilityEditorDialog(
    existing: LiabilityAdminDto?,
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onCreate: (String, String, String?, BigDecimal, String?, String?) -> Unit,
    onUpdate: (String, String?, String?, String?, String?) -> Unit,
) {
    var title by remember(existing) { mutableStateOf(existing?.title.orEmpty()) }
    var type by remember(existing) { mutableStateOf(existing?.type ?: LiabilityTypes.LOAN) }
    var lender by remember(existing) { mutableStateOf(existing?.lenderName.orEmpty()) }
    var principalText by remember(existing) { mutableStateOf(existing?.totalPrincipal?.toPlainString().orEmpty()) }
    var dueDate by remember(existing) { mutableStateOf(existing?.dueDate.orEmpty()) }
    var status by remember(existing) { mutableStateOf(existing?.status ?: LiabilityStatuses.ACTIVE) }
    var notes by remember(existing) { mutableStateOf(existing?.notes.orEmpty()) }

    val parsedPrincipal = parsePositivePaymentAmount(principalText)

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(if (existing == null) R.string.liab_add else R.string.liab_edit)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Liabilities / Editor")
                }
                OutlinedTextField(
                    value = title,
                    onValueChange = { title = it },
                    label = { Text(stringResource(R.string.liab_title_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (existing == null) {
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        LiabilityTypes.all.forEach { t ->
                            FilterChip(selected = type == t, onClick = { type = t }, label = { Text(t) })
                        }
                    }
                    OutlinedTextField(
                        value = principalText,
                        onValueChange = { principalText = it },
                        label = { Text(stringResource(R.string.liab_principal_label)) },
                        singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.fillMaxWidth(),
                    )
                } else {
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        LiabilityStatuses.suggestions.forEach { s ->
                            FilterChip(selected = status == s, onClick = { status = s }, label = { Text(s) })
                        }
                    }
                }
                OutlinedTextField(
                    value = lender,
                    onValueChange = { lender = it },
                    label = { Text(stringResource(R.string.liab_lender_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = dueDate,
                    onValueChange = { dueDate = it },
                    label = { Text(stringResource(R.string.liab_due_date_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = notes,
                    onValueChange = { notes = it },
                    label = { Text(stringResource(R.string.liab_notes_label)) },
                    minLines = 2,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting && title.isNotBlank() && (existing != null || parsedPrincipal != null),
                onClick = {
                    if (existing == null) {
                        val principal = parsedPrincipal ?: return@Button
                        onCreate(title, type, lender, principal, dueDate, notes)
                    } else {
                        onUpdate(title, lender, dueDate, status, notes)
                    }
                },
            ) { Text(stringResource(R.string.action_save)) }
        },
        dismissButton = {
            TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun RecordRepaymentDialog(
    liability: LiabilityAdminDto,
    accounts: List<FinancialAccountDto>,
    branchId: String?,
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (BigDecimal, String, String, String?, String?, String?) -> Unit,
) {
    val defaultDate = remember { LocalDate.now(ZoneId.of("Asia/Kolkata")).toString() }
    var amountText by remember(liability.id) { mutableStateOf("") }
    var paymentMode by remember(liability.id) { mutableStateOf(ExpensePaymentModes.CASH) }
    var paymentDate by remember(liability.id) { mutableStateOf(defaultDate) }
    var selectedAccountId by remember(liability.id, branchId, paymentMode) { mutableStateOf<String?>(null) }
    var notes by remember(liability.id) { mutableStateOf("") }

    val compatibleAccounts = remember(accounts, paymentMode, branchId) {
        accounts.filter { ExpensePaymentModes.isAccountCompatible(it, paymentMode, branchId) }
    }
    val selectedAccountStillValid = selectedAccountId == null ||
        compatibleAccounts.any { it.id == selectedAccountId }
    val effectiveAccountId = selectedAccountId?.takeIf { selectedAccountStillValid }
    val parsedAmount = parsePositivePaymentAmount(amountText)

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.liab_record_repayment_title, liability.title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Liabilities / Repayment")
                }
                if (!selectedAccountStillValid) {
                    Text(
                        text = stringResource(R.string.liab_account_stale_warning),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                Text(
                    text = stringResource(R.string.liab_remaining_format, Formatters.currency(liability.currentBalance)),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                OutlinedTextField(
                    value = amountText,
                    onValueChange = { amountText = it },
                    label = { Text(stringResource(R.string.liab_repayment_amount_label)) },
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = paymentDate,
                    onValueChange = { paymentDate = it },
                    label = { Text(stringResource(R.string.liab_repayment_date_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    ExpensePaymentModes.all.forEach { mode ->
                        FilterChip(
                            selected = paymentMode == mode,
                            onClick = {
                                paymentMode = mode
                                selectedAccountId = null
                            },
                            label = { Text(mode) },
                        )
                    }
                }
                if (compatibleAccounts.isNotEmpty()) {
                    Text(stringResource(R.string.liab_payment_account_label), style = MaterialTheme.typography.labelMedium)
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        FilterChip(
                            selected = selectedAccountId == null,
                            onClick = { selectedAccountId = null },
                            label = { Text(stringResource(R.string.liab_account_none)) },
                        )
                        compatibleAccounts.forEach { acct ->
                            val acctId = acct.id ?: return@forEach
                            FilterChip(
                                selected = selectedAccountId == acctId,
                                onClick = { selectedAccountId = acctId },
                                label = { Text(acct.name ?: acct.code.orEmpty()) },
                            )
                        }
                    }
                }
                OutlinedTextField(
                    value = notes,
                    onValueChange = { notes = it },
                    label = { Text(stringResource(R.string.liab_notes_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting &&
                    parsedAmount != null &&
                    parsedAmount <= liability.currentBalance &&
                    paymentDate.isNotBlank() &&
                    selectedAccountStillValid,
                onClick = {
                    val amt = parsedAmount ?: return@Button
                    onSubmit(amt, paymentMode, paymentDate, notes.trim().takeIf { it.isNotEmpty() }, effectiveAccountId, branchId)
                },
            ) { Text(stringResource(R.string.action_confirm)) }
        },
        dismissButton = {
            TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}
