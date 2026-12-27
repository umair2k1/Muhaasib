package com.muhaasib.app.ui.employeeadvances

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.EmployeeAdvanceDetailDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceLedgerEntryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.WasooliWorkerOptionDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.EmployeeAdvanceLedgerEntryTypes
import com.muhaasib.app.data.repository.EmployeeAdvanceStatuses
import com.muhaasib.app.data.repository.EmployeeAdvanceTypes
import com.muhaasib.app.data.repository.ExpenseDto
import com.muhaasib.app.data.repository.ExpensePaymentModes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.FilterSheet
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun AdvancesFilterSheet(
    employeeFilterId: String?,
    employeeFilterOptions: List<Pair<String, String>>,
    branchScoped: Boolean,
    typeFilter: String?,
    statusFilter: String?,
    onSetEmployeeFilter: (String?) -> Unit,
    onSetBranchScoped: (Boolean) -> Unit,
    onSetTypeFilter: (String?) -> Unit,
    onSetStatusFilter: (String?) -> Unit,
    onClearFilters: () -> Unit,
    onDismiss: () -> Unit,
) {
    FilterSheet(
        title = stringResource(R.string.action_filter),
        onDismiss = onDismiss,
        resetLabel = stringResource(R.string.advances_clear_filters),
        onReset = onClearFilters,
        applyLabel = stringResource(R.string.action_close),
        onApply = onDismiss,
        scrollable = true,
    ) {
        EmployeePickerDropdown(
            label = stringResource(R.string.advances_filter_employee_label),
            selectedId = employeeFilterId,
            options = employeeFilterOptions,
            includeAllOptionLabel = stringResource(R.string.advances_filter_all_employees),
            enabled = true,
            onSelect = onSetEmployeeFilter,
        )
        FlowRow(
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            FilterChip(
                selected = branchScoped,
                onClick = { onSetBranchScoped(true) },
                shape = MuhaasibShapeTokens.Pill,
                label = { Text(stringResource(R.string.advances_filter_active_shop)) },
            )
            FilterChip(
                selected = !branchScoped,
                onClick = { onSetBranchScoped(false) },
                shape = MuhaasibShapeTokens.Pill,
                label = { Text(stringResource(R.string.advances_filter_all_shops)) },
            )
        }
        FlowRow(
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            FilterChip(
                selected = typeFilter == null,
                onClick = { onSetTypeFilter(null) },
                shape = MuhaasibShapeTokens.Pill,
                label = { Text(stringResource(R.string.advances_filter_all_types)) },
            )
            EmployeeAdvanceTypes.all.forEach { type ->
                FilterChip(
                    selected = typeFilter == type,
                    onClick = { onSetTypeFilter(if (typeFilter == type) null else type) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(advanceTypeLabel(type)) },
                )
            }
        }
        FlowRow(
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            FilterChip(
                selected = statusFilter == null,
                onClick = { onSetStatusFilter(null) },
                shape = MuhaasibShapeTokens.Pill,
                label = { Text(stringResource(R.string.advances_filter_all_statuses)) },
            )
            EmployeeAdvanceStatuses.all.forEach { status ->
                FilterChip(
                    selected = statusFilter == status,
                    onClick = { onSetStatusFilter(if (statusFilter == status) null else status) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(advanceStatusLabel(status)) },
                )
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
internal fun AdvanceDetailSheet(
    advanceId: String,
    detail: EmployeeAdvanceDetailDto?,
    isLoading: Boolean,
    error: ApiError?,
    onDismiss: () -> Unit,
    onReload: () -> Unit,
    onDismissError: () -> Unit,
    onDisburse: (EmployeeAdvanceDto) -> Unit,
    onRecordRepayment: (EmployeeAdvanceDto) -> Unit,
    onCancel: (EmployeeAdvanceDto) -> Unit,
    onReverseEntry: (EmployeeAdvanceDto, EmployeeAdvanceLedgerEntryDto) -> Unit,
) {
    val advance = detail?.advance
    val entries = detail?.propertyEntries.orEmpty()
    val hasNetRepayments = (advance?.totalRepaid ?: BigDecimal.ZERO) > BigDecimal.ZERO ||
        (advance?.totalSalaryDeducted ?: BigDecimal.ZERO) > BigDecimal.ZERO
    val sheetState = rememberGuardedModalSheetState(isBusy = false)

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
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = advance?.employeeName?.takeIf { it.isNotBlank() }
                        ?: stringResource(R.string.advances_detail_title),
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.weight(1f),
                )
                IconButton(onClick = onReload, enabled = !isLoading, modifier = Modifier.size(48.dp)) {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(
                        error = error,
                        onDismiss = onDismissError,
                        actionLabel = stringResource(R.string.action_retry),
                        onAction = onReload,
                        screenContext = "Employee Advances / Detail",
                    )
                }

                if (isLoading && advance == null) {
                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(24.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        MuhaasibLoadingIndicator()
                    }
                } else if (advance != null) {
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        AdvanceStatusChip(status = advance.status.orEmpty())
                        StatusPill(text = advanceTypeLabel(advance.advanceType.orEmpty()), tone = StatusTone.INFO)
                    }

                    DetailMetricRow(stringResource(R.string.advances_label_principal), Formatters.currency(advance.principalAmount))
                    DetailMetricRow(stringResource(R.string.advances_total_disbursed), Formatters.currency(advance.totalDisbursed))
                    DetailMetricRow(stringResource(R.string.advances_label_cash_repaid), Formatters.currency(advance.totalRepaid))
                    DetailMetricRow(stringResource(R.string.advances_label_salary_deducted), Formatters.currency(advance.totalSalaryDeducted))
                    DetailMetricRow(
                        stringResource(R.string.advances_total_outstanding),
                        Formatters.currency(advance.outstandingBalance),
                        emphasize = true,
                    )

                    HorizontalDivider()

                    DetailMetaRow(stringResource(R.string.advances_label_advance_date), advance.advanceDate ?: "—")
                    DetailMetaRow(stringResource(R.string.advances_label_branch), advance.branchName ?: "—")
                    DetailMetaRow(
                        stringResource(R.string.advances_label_approved_by),
                        "${advance.approvedByName ?: "—"} • ${formatAdvanceTimestamp(advance.approvedAt)}",
                    )
                    if (advance.disbursedAt != null) {
                        val modeDisplay = advance.disbursementPaymentMode?.takeIf { it.isNotBlank() }?.let { paymentModeLabel(it) } ?: "—"
                        DetailMetaRow(
                            stringResource(R.string.advances_label_disbursed_by),
                            "${advance.disbursedByName ?: "—"} • ${advance.disbursementDate ?: "—"} • $modeDisplay",
                        )
                        if (!advance.disbursementReference.isNullOrBlank()) {
                            DetailMetaRow(stringResource(R.string.advances_label_reference), advance.disbursementReference)
                        }
                    }
                    if (advance.settledAt != null) {
                        DetailMetaRow(stringResource(R.string.advances_label_settled_at), formatAdvanceTimestamp(advance.settledAt))
                    }
                    if (advance.cancelledAt != null) {
                        DetailMetaRow(
                            stringResource(R.string.advances_label_cancelled_by),
                            "${advance.cancelledByName ?: "—"} • ${formatAdvanceTimestamp(advance.cancelledAt)}",
                        )
                        if (!advance.cancelReason.isNullOrBlank()) {
                            DetailMetaRow(stringResource(R.string.advances_label_reason), advance.cancelReason)
                        }
                    }
                    if (!advance.notes.isNullOrBlank()) {
                        DetailMetaRow(stringResource(R.string.advances_label_notes), advance.notes)
                    }

                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        if (advance.status == EmployeeAdvanceStatuses.APPROVED) {
                            Button(
                                onClick = { onDisburse(advance) },
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Text(stringResource(R.string.advances_action_disburse))
                            }
                            OutlinedButton(
                                onClick = { onCancel(advance) },
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Text(stringResource(R.string.advances_action_cancel))
                            }
                        } else if (advance.status == EmployeeAdvanceStatuses.DISBURSED) {
                            Button(
                                onClick = { onRecordRepayment(advance) },
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Text(stringResource(R.string.advances_action_record_repayment))
                            }
                        }
                    }

                    HorizontalDivider()

                    Text(
                        text = stringResource(R.string.advances_ledger_title, entries.size),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )

                    if (entries.isEmpty()) {
                        Text(
                            text = stringResource(R.string.advances_ledger_empty),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    } else {
                        entries.forEach { entry ->
                            LedgerEntryCard(
                                entry = entry,
                                hasNetRepayments = hasNetRepayments,
                                onReverse = { onReverseEntry(advance, entry) },
                            )
                        }
                    }
                } else if (error == null) {
                    Text(
                        text = stringResource(R.string.advances_detail_missing, advanceId),
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.End,
            ) {
                TextButton(onClick = onDismiss) {
                    Text(stringResource(R.string.action_close))
                }
            }
        }
    }
}

@Composable
private fun LedgerEntryCard(
    entry: EmployeeAdvanceLedgerEntryDto,
    hasNetRepayments: Boolean,
    onReverse: () -> Unit,
) {
    val entryType = entry.entryType.orEmpty()
    val isReversal = entryType in EmployeeAdvanceLedgerEntryTypes.reversalTypes
    val isDebit = entryType in EmployeeAdvanceLedgerEntryTypes.debitTypes
    val amount = if (isDebit) entry.debit else entry.credit
    val canReverse = !isReversal && entry.isReversed != true
    val blockedByRepayments = entryType == EmployeeAdvanceLedgerEntryTypes.DISBURSEMENT && hasNetRepayments

    Surface(
        shape = MaterialTheme.shapes.medium,
        color = MaterialTheme.colorScheme.surfaceContainer,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(
            modifier = Modifier.padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = ledgerEntryTypeLabel(entryType),
                    style = MaterialTheme.typography.labelLarge,
                    fontWeight = FontWeight.SemiBold,
                )
                Text(
                    text = "${if (isDebit) "+" else "−"}${Formatters.currency(amount)}",
                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                    fontWeight = FontWeight.Bold,
                    color = if (isDebit) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.primary,
                )
            }
            Text(
                text = listOfNotNull(
                    entry.entryDate?.takeIf { it.isNotBlank() },
                    entry.paymentMode?.takeIf { it.isNotBlank() }?.let { paymentModeLabel(it) },
                    entry.branchName?.takeIf { it.isNotBlank() },
                ).joinToString(" • "),
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            if (!entry.reference.isNullOrBlank()) {
                Text(
                    text = "${stringResource(R.string.advances_label_reference)}: ${entry.reference}",
                    style = MaterialTheme.typography.labelSmall,
                )
            }
            if (!entry.linkedExpenseId.isNullOrBlank()) {
                Text(
                    text = stringResource(R.string.advances_linked_expense_badge, entry.linkedExpenseId.take(8)),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.primary,
                )
            }
            if (!entry.notes.isNullOrBlank()) {
                Text(text = entry.notes, style = MaterialTheme.typography.bodySmall)
            }
            Text(
                text = "${entry.recordedByName ?: "—"} • ${formatAdvanceTimestamp(entry.createdAt)}",
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            if (entry.isReversed == true) {
                Text(
                    text = stringResource(R.string.advances_entry_reversed_badge),
                    style = MaterialTheme.typography.labelSmall,
                    fontWeight = FontWeight.SemiBold,
                    color = MaterialTheme.colorScheme.error,
                )
            } else if (canReverse) {
                if (blockedByRepayments) {
                    Text(
                        text = stringResource(R.string.advances_reverse_repayments_first_hint),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
                    TextButton(
                        onClick = onReverse,
                        enabled = !blockedByRepayments,
                    ) {
                        Text(stringResource(R.string.advances_action_reverse_entry))
                    }
                }
            }
        }
    }
}

@Composable
private fun DetailMetricRow(label: String, value: String, emphasize: Boolean = false) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Text(
            text = label,
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Text(
            text = value,
            style = (if (emphasize) MaterialTheme.typography.titleMedium else MaterialTheme.typography.bodyMedium).withTabularNumerals(),
            fontWeight = if (emphasize) FontWeight.Bold else FontWeight.SemiBold,
            color = if (emphasize) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurface,
        )
    }
}

@Composable
private fun DetailMetaRow(label: String, value: String) {
    Column(modifier = Modifier.fillMaxWidth()) {
        Text(
            text = label,
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Text(text = value, style = MaterialTheme.typography.bodySmall)
    }
}

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
internal fun CreateAdvanceSheet(
    draft: CreateAdvanceDraft,
    activeBranchId: String?,
    workers: List<WasooliWorkerOptionDto>,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    onUpdateDraft: ((CreateAdvanceDraft) -> CreateAdvanceDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val inactiveFmt = stringResource(R.string.advances_employee_inactive_format)
    val activeWorkerOptions = remember(workers, draft.employeeUserId, inactiveFmt) {
        workers
            .filter { it.isActive != false || it.id == draft.employeeUserId }
            .mapNotNull { w ->
                val id = w.id?.takeIf { it.isNotBlank() } ?: return@mapNotNull null
                val name = w.displayName?.takeIf { it.isNotBlank() } ?: id
                id to (if (w.isActive == false) String.format(inactiveFmt, name) else name)
            }
    }
    val branchOptions = remember(branches, draft.branchId) {
        branches.filter { it.isActive || it.id == draft.branchId }
    }
    val effectiveBranchId = draft.branchId?.takeIf { it.isNotBlank() } ?: activeBranchId
    val allowNoneBranch = activeBranchId == null && branchOptions.isEmpty()
    val blockDismiss = isSubmitting || draft.isLockedForRetry
    val sheetState = rememberGuardedModalSheetState(isBusy = blockDismiss)

    ModalBottomSheet(
        onDismissRequest = { if (!blockDismiss) onDismiss() },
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
                text = stringResource(R.string.advances_create_dialog_title),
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
                Text(
                    text = stringResource(R.string.advances_owner_auto_approve_note),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                if (draft.isLockedForRetry) RetryLockedBanner(restoredFromDisk = draft.restoredFromDisk)
                draft.lastError?.let { err ->
                    ApiErrorBanner(error = err, screenContext = "Employee Advances / Create")
                }
                EmployeePickerDropdown(
                    label = stringResource(R.string.advances_label_employee),
                    selectedId = draft.employeeUserId.takeIf { it.isNotBlank() },
                    options = activeWorkerOptions,
                    includeAllOptionLabel = null,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    onSelect = { id -> onUpdateDraft { it.copy(employeeUserId = id.orEmpty()) } },
                )
                Text(stringResource(R.string.advances_label_type), style = MaterialTheme.typography.labelMedium)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    EmployeeAdvanceTypes.all.forEach { type ->
                        FilterChip(
                            selected = draft.advanceType == type,
                            onClick = { if (!draft.isLockedForRetry && !isSubmitting) onUpdateDraft { it.copy(advanceType = type) } },
                            enabled = !draft.isLockedForRetry && !isSubmitting,
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text(advanceTypeLabel(type)) },
                        )
                    }
                }
                OutlinedTextField(
                    value = draft.principalAmountText,
                    onValueChange = { txt -> onUpdateDraft { it.copy(principalAmountText = txt) } },
                    label = { Text(stringResource(R.string.advances_label_principal)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.advanceDateText,
                    onValueChange = { txt -> onUpdateDraft { it.copy(advanceDateText = txt) } },
                    label = { Text(stringResource(R.string.advances_label_advance_date)) },
                    placeholder = { Text("YYYY-MM-DD") },
                    singleLine = true,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                BranchPickerDropdown(
                    label = stringResource(if (allowNoneBranch) R.string.advances_label_branch_optional else R.string.advances_label_branch),
                    selectedBranchId = effectiveBranchId,
                    branches = branchOptions,
                    noneLabel = if (allowNoneBranch) stringResource(R.string.advances_option_none) else null,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    onSelect = { id -> onUpdateDraft { it.copy(branchId = id) } },
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdateDraft { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.advances_label_notes_optional)) },
                    maxLines = 3,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                        Text(stringResource(R.string.advances_discard_retry))
                    }
                } else {
                    TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                        Text(stringResource(R.string.action_cancel))
                    }
                }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(if (draft.isLockedForRetry) R.string.action_retry else R.string.advances_create_button))
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
internal fun DisburseAdvanceSheet(
    draft: DisburseAdvanceDraft,
    branches: List<BranchEntity>,
    paymentAccounts: List<FinancialAccountDto>,
    accountsError: ApiError?,
    onRetryAccounts: () -> Unit,
    onDismissAccountsError: () -> Unit,
    isSubmitting: Boolean,
    onUpdateDraft: ((DisburseAdvanceDraft) -> DisburseAdvanceDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val branchOptions = remember(branches, draft.paymentMode, draft.branchId) {
        branches.filter {
            it.id == draft.branchId || (it.isActive && (draft.paymentMode != ExpensePaymentModes.CASH || it.maintainsCashBalance))
        }
    }
    val selectedBranch = remember(branches, draft.branchId) {
        branches.firstOrNull { it.id == draft.branchId }
    }
    val compatibleAccounts = remember(paymentAccounts, draft.paymentMode, draft.branchId) {
        paymentAccounts.filter { ExpensePaymentModes.isAccountCompatible(it, draft.paymentMode, draft.branchId) }
    }
    val blockDismiss = isSubmitting || draft.isLockedForRetry
    val sheetState = rememberGuardedModalSheetState(isBusy = blockDismiss)

    ModalBottomSheet(
        onDismissRequest = { if (!blockDismiss) onDismiss() },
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
                text = stringResource(R.string.advances_disburse_dialog_title),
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
                Text(
                    text = "${draft.employeeName} • ${advanceTypeLabel(draft.advanceType)} • ${Formatters.currency(draft.principalAmount)}",
                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                    fontWeight = FontWeight.SemiBold,
                )
                if (draft.isLockedForRetry) RetryLockedBanner(restoredFromDisk = draft.restoredFromDisk)
                draft.lastError?.let { err -> ApiErrorBanner(error = err, screenContext = "Employee Advances / Disburse") }
                accountsError?.let { err ->
                    ApiErrorBanner(
                        error = err,
                        onDismiss = onDismissAccountsError,
                        actionLabel = stringResource(R.string.action_retry),
                        onAction = onRetryAccounts,
                        screenContext = "Employee Advances / Payment Accounts",
                    )
                }
                Text(stringResource(R.string.advances_label_payment_mode), style = MaterialTheme.typography.labelMedium)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    ExpensePaymentModes.all.forEach { mode ->
                        FilterChip(
                            selected = draft.paymentMode == mode,
                            onClick = { if (!draft.isLockedForRetry && !isSubmitting) onUpdateDraft { it.copy(paymentMode = mode) } },
                            enabled = !draft.isLockedForRetry && !isSubmitting,
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text(paymentModeLabel(mode)) },
                        )
                    }
                }
                BranchPickerDropdown(
                    label = stringResource(R.string.advances_label_branch_optional),
                    selectedBranchId = draft.branchId,
                    branches = branchOptions,
                    noneLabel = stringResource(R.string.advances_option_none),
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    onSelect = { id -> onUpdateDraft { it.copy(branchId = id) } },
                )
                if (draft.paymentMode == ExpensePaymentModes.CASH && selectedBranch != null && !selectedBranch.maintainsCashBalance) {
                    Text(
                        text = stringResource(R.string.advances_cash_branch_warning),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                PaymentAccountPickerDropdown(
                    label = stringResource(R.string.advances_label_payment_account_optional),
                    selectedAccountId = draft.paymentAccountId,
                    accounts = compatibleAccounts,
                    noneLabel = stringResource(R.string.advances_option_none),
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    onSelect = { id -> onUpdateDraft { it.copy(paymentAccountId = id) } },
                )
                OutlinedTextField(
                    value = draft.disbursementDateText,
                    onValueChange = { txt -> onUpdateDraft { it.copy(disbursementDateText = txt) } },
                    label = { Text(stringResource(R.string.advances_label_disbursement_date)) },
                    placeholder = { Text("YYYY-MM-DD") },
                    singleLine = true,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.reference,
                    onValueChange = { txt -> onUpdateDraft { it.copy(reference = txt) } },
                    label = { Text(stringResource(R.string.advances_label_reference_optional)) },
                    singleLine = true,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdateDraft { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.advances_label_notes_optional)) },
                    maxLines = 3,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                        Text(stringResource(R.string.advances_discard_retry))
                    }
                } else {
                    TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                        Text(stringResource(R.string.action_cancel))
                    }
                }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(if (draft.isLockedForRetry) R.string.action_retry else R.string.advances_action_disburse))
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
internal fun RecordRepaymentSheet(
    draft: RecordRepaymentDraft,
    branches: List<BranchEntity>,
    paymentAccounts: List<FinancialAccountDto>,
    accountsError: ApiError?,
    onRetryAccounts: () -> Unit,
    onDismissAccountsError: () -> Unit,
    recentExpenses: List<ExpenseDto>,
    expensesError: ApiError?,
    onRetryExpenses: () -> Unit,
    onDismissExpensesError: () -> Unit,
    isSubmitting: Boolean,
    onUpdateDraft: ((RecordRepaymentDraft) -> RecordRepaymentDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val isSalaryDeduction = draft.entryType == EmployeeAdvanceLedgerEntryTypes.SALARY_DEDUCTION
    val branchOptions = remember(branches, draft.paymentMode, draft.branchId, isSalaryDeduction) {
        branches.filter {
            it.id == draft.branchId || (it.isActive && (isSalaryDeduction || draft.paymentMode != ExpensePaymentModes.CASH || it.maintainsCashBalance))
        }
    }
    val compatibleAccounts = remember(paymentAccounts, draft.paymentMode, draft.branchId, isSalaryDeduction) {
        if (isSalaryDeduction) emptyList()
        else paymentAccounts.filter { ExpensePaymentModes.isAccountCompatible(it, draft.paymentMode, draft.branchId) }
    }
    val blockDismiss = isSubmitting || draft.isLockedForRetry
    val sheetState = rememberGuardedModalSheetState(isBusy = blockDismiss)

    ModalBottomSheet(
        onDismissRequest = { if (!blockDismiss) onDismiss() },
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
                text = stringResource(R.string.advances_repayment_dialog_title),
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
                Text(
                    text = "${draft.employeeName} • ${stringResource(R.string.advances_total_outstanding)}: ${Formatters.currency(draft.outstandingBalance)}",
                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                    fontWeight = FontWeight.SemiBold,
                )
                if (draft.isLockedForRetry) RetryLockedBanner(restoredFromDisk = draft.restoredFromDisk)
                draft.lastError?.let { err -> ApiErrorBanner(error = err, screenContext = "Employee Advances / Repayment") }
                if (!isSalaryDeduction && accountsError != null) {
                    ApiErrorBanner(
                        error = accountsError,
                        onDismiss = onDismissAccountsError,
                        actionLabel = stringResource(R.string.action_retry),
                        onAction = onRetryAccounts,
                        screenContext = "Employee Advances / Payment Accounts",
                    )
                } else if (isSalaryDeduction && expensesError != null) {
                    ApiErrorBanner(
                        error = expensesError,
                        onDismiss = onDismissExpensesError,
                        actionLabel = stringResource(R.string.action_retry),
                        onAction = onRetryExpenses,
                        screenContext = "Employee Advances / Recent Expenses",
                    )
                }
                Text(stringResource(R.string.advances_label_entry_type), style = MaterialTheme.typography.labelMedium)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    EmployeeAdvanceLedgerEntryTypes.repayableTypes.forEach { type ->
                        FilterChip(
                            selected = draft.entryType == type,
                            onClick = { if (!draft.isLockedForRetry && !isSubmitting) onUpdateDraft { it.copy(entryType = type) } },
                            enabled = !draft.isLockedForRetry && !isSubmitting,
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text(ledgerEntryTypeLabel(type)) },
                        )
                    }
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    OutlinedTextField(
                        value = draft.amountText,
                        onValueChange = { txt -> onUpdateDraft { it.copy(amountText = txt) } },
                        label = { Text(stringResource(R.string.advances_label_amount)) },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        enabled = !draft.isLockedForRetry && !isSubmitting,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.weight(1f),
                    )
                    TextButton(
                        onClick = {
                            onUpdateDraft {
                                it.copy(amountText = draft.outstandingBalance.stripTrailingZeros().toPlainString())
                            }
                        },
                        enabled = !draft.isLockedForRetry && !isSubmitting && draft.outstandingBalance > BigDecimal.ZERO,
                    ) {
                        Text(stringResource(R.string.advances_fill_full_balance))
                    }
                }
                OutlinedTextField(
                    value = draft.entryDateText,
                    onValueChange = { txt -> onUpdateDraft { it.copy(entryDateText = txt) } },
                    label = { Text(stringResource(R.string.advances_label_entry_date)) },
                    placeholder = { Text("YYYY-MM-DD") },
                    singleLine = true,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (!isSalaryDeduction) {
                    Text(stringResource(R.string.advances_label_payment_mode), style = MaterialTheme.typography.labelMedium)
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        ExpensePaymentModes.all.forEach { mode ->
                            FilterChip(
                                selected = draft.paymentMode == mode,
                                onClick = { if (!draft.isLockedForRetry && !isSubmitting) onUpdateDraft { it.copy(paymentMode = mode) } },
                                enabled = !draft.isLockedForRetry && !isSubmitting,
                                shape = MuhaasibShapeTokens.Pill,
                                label = { Text(paymentModeLabel(mode)) },
                            )
                        }
                    }
                    PaymentAccountPickerDropdown(
                        label = stringResource(R.string.advances_label_payment_account_optional),
                        selectedAccountId = draft.paymentAccountId,
                        accounts = compatibleAccounts,
                        noneLabel = stringResource(R.string.advances_option_none),
                        enabled = !draft.isLockedForRetry && !isSubmitting,
                        onSelect = { id -> onUpdateDraft { it.copy(paymentAccountId = id) } },
                    )
                } else {
                    ExpensePickerDropdown(
                        label = stringResource(R.string.advances_label_linked_expense_optional),
                        selectedExpenseId = draft.linkedExpenseId,
                        expenses = recentExpenses,
                        noneLabel = stringResource(R.string.advances_option_none),
                        enabled = !draft.isLockedForRetry && !isSubmitting,
                        onSelect = { id -> onUpdateDraft { it.copy(linkedExpenseId = id) } },
                    )
                }
                BranchPickerDropdown(
                    label = stringResource(R.string.advances_label_branch_optional),
                    selectedBranchId = draft.branchId,
                    branches = branchOptions,
                    noneLabel = stringResource(R.string.advances_option_none),
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    onSelect = { id -> onUpdateDraft { it.copy(branchId = id) } },
                )
                OutlinedTextField(
                    value = draft.reference,
                    onValueChange = { txt -> onUpdateDraft { it.copy(reference = txt) } },
                    label = { Text(stringResource(R.string.advances_label_reference_optional)) },
                    singleLine = true,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdateDraft { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.advances_label_notes_optional)) },
                    maxLines = 3,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                        Text(stringResource(R.string.advances_discard_retry))
                    }
                } else {
                    TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                        Text(stringResource(R.string.action_cancel))
                    }
                }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(if (draft.isLockedForRetry) R.string.action_retry else R.string.advances_save_entry))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun ReverseEntrySheet(
    draft: ReverseEntryDraft,
    isSubmitting: Boolean,
    onUpdateDraft: ((ReverseEntryDraft) -> ReverseEntryDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val blockDismiss = isSubmitting || draft.isLockedForRetry
    val sheetState = rememberGuardedModalSheetState(isBusy = blockDismiss)

    ModalBottomSheet(
        onDismissRequest = { if (!blockDismiss) onDismiss() },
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
                text = stringResource(R.string.advances_reverse_dialog_title),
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
                Text(
                    text = "${ledgerEntryTypeLabel(draft.entryType)} • ${Formatters.currency(draft.entryAmount)} (${draft.entryDate ?: "—"})",
                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                    fontWeight = FontWeight.SemiBold,
                )
                Text(
                    text = stringResource(R.string.advances_reverse_append_only_note),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                if (draft.isLockedForRetry) RetryLockedBanner(restoredFromDisk = draft.restoredFromDisk)
                draft.lastError?.let { err -> ApiErrorBanner(error = err, screenContext = "Employee Advances / Reverse Entry") }
                OutlinedTextField(
                    value = draft.reversalDateText,
                    onValueChange = { txt -> onUpdateDraft { it.copy(reversalDateText = txt) } },
                    label = { Text(stringResource(R.string.advances_label_reversal_date)) },
                    placeholder = { Text("YYYY-MM-DD") },
                    singleLine = true,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = { txt -> onUpdateDraft { it.copy(reason = txt) } },
                    label = { Text(stringResource(R.string.advances_label_reason_required)) },
                    maxLines = 3,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                        Text(stringResource(R.string.advances_discard_retry))
                    }
                } else {
                    TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                        Text(stringResource(R.string.action_cancel))
                    }
                }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(if (draft.isLockedForRetry) R.string.action_retry else R.string.advances_action_reverse_entry))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun CancelAdvanceSheet(
    draft: CancelAdvanceDraft,
    isSubmitting: Boolean,
    onUpdateDraft: ((CancelAdvanceDraft) -> CancelAdvanceDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val blockDismiss = isSubmitting || draft.isLockedForRetry
    val sheetState = rememberGuardedModalSheetState(isBusy = blockDismiss)

    ModalBottomSheet(
        onDismissRequest = { if (!blockDismiss) onDismiss() },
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
                text = stringResource(R.string.advances_cancel_dialog_title),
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
                Text(
                    text = "${draft.employeeName} • ${Formatters.currency(draft.principalAmount)}",
                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                    fontWeight = FontWeight.SemiBold,
                )
                if (draft.isLockedForRetry) RetryLockedBanner(restoredFromDisk = draft.restoredFromDisk)
                draft.lastError?.let { err -> ApiErrorBanner(error = err, screenContext = "Employee Advances / Cancel") }
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = { txt -> onUpdateDraft { it.copy(reason = txt) } },
                    label = { Text(stringResource(R.string.advances_label_reason_required)) },
                    maxLines = 3,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                        Text(stringResource(R.string.advances_discard_retry))
                    }
                } else {
                    TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                        Text(stringResource(R.string.action_cancel))
                    }
                }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(if (draft.isLockedForRetry) R.string.action_retry else R.string.advances_action_cancel))
                }
            }
        }
    }
}

@Composable
private fun RetryLockedBanner(restoredFromDisk: Boolean = false) {
    Surface(
        shape = MaterialTheme.shapes.medium,
        color = MaterialTheme.colorScheme.tertiaryContainer,
        contentColor = MaterialTheme.colorScheme.onTertiaryContainer,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Text(
            text = stringResource(
                if (restoredFromDisk) R.string.advances_pending_attempt_restored
                else R.string.advances_retry_locked_note,
            ),
            style = MaterialTheme.typography.bodySmall,
            modifier = Modifier.padding(12.dp),
        )
    }
}
