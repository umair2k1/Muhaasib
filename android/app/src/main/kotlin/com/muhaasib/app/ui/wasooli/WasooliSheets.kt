package com.muhaasib.app.ui.wasooli

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.WasooliAssignmentDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.WasooliAssignmentStatuses
import com.muhaasib.app.data.repository.WasooliPaymentModes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.util.Locale

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun AssignmentDetailSheet(
    assignment: WasooliAssignmentDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    currentUserId: String?,
    isLoading: Boolean,
    error: ApiError?,
    canManage: Boolean,
    onDismiss: () -> Unit,
    onDismissError: () -> Unit,
    onRecordCollection: () -> Unit,
    onEdit: () -> Unit,
    onMarkCompleted: () -> Unit,
    onCancel: () -> Unit,
) {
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
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    assignment.customerName.orEmpty(),
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.weight(1f),
                )
                StatusPill(
                    text = assignmentStatusLabel(assignment.status),
                    tone = assignmentStatusTone(assignment.status),
                )
            }
            if (error != null) {
                ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Wasooli / Assignment Detail")
            }
            if (!assignment.customerPhone.isNullOrBlank()) {
                Text("${stringResource(R.string.wasooli_phone_label)}: ${assignment.customerPhone}")
            }
            if (!assignment.customerAddress.isNullOrBlank()) {
                Text("${stringResource(R.string.wasooli_address_label)}: ${assignment.customerAddress}")
            }
            Text(
                "${stringResource(R.string.wasooli_outstanding_label)}: ${Formatters.currency(assignment.consolidatedOutstandingBalance)}",
                style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
            )
            if (assignment.branchOutstandingBalance != null) {
                Text(
                    "${stringResource(R.string.wasooli_branch_outstanding_label)}: ${Formatters.currency(assignment.branchOutstandingBalance)}",
                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                )
            }
            if (assignment.targetAmount != null) {
                Text(
                    "${stringResource(R.string.wasooli_target_progress_label)}: ${Formatters.currency(assignment.collectedAgainstAssignment)} / ${Formatters.currency(assignment.targetAmount)}",
                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                )
            }
            if (!assignment.dueDate.isNullOrBlank()) {
                Text(
                    stringResource(
                        R.string.wasooli_due_label,
                        MuhaasibDateFormatters.friendlyDate(
                            assignment.dueDate,
                            locale = locale,
                            todayLabel = todayLabel,
                            yesterdayLabel = yesterdayLabel,
                        ),
                    ),
                )
            }
            if (!assignment.notes.isNullOrBlank()) {
                Text(assignment.notes, style = MaterialTheme.typography.bodySmall)
            }
            HorizontalDivider()
            Text(
                stringResource(R.string.wasooli_recent_payments_title),
                style = MaterialTheme.typography.titleSmall,
                fontWeight = FontWeight.SemiBold,
            )
            if (isLoading) {
                MuhaasibLoadingIndicator(size = 20.dp)
            } else {
                val payments = assignment.recentPayments.orEmpty()
                if (payments.isEmpty()) {
                    Text(
                        stringResource(R.string.wasooli_no_recent_payments),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                } else {
                    payments.forEach { p ->
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    "${
                                        MuhaasibDateFormatters.friendlyDate(
                                            p.paymentDate,
                                            locale = locale,
                                            todayLabel = todayLabel,
                                            yesterdayLabel = yesterdayLabel,
                                        )
                                    } • ${paymentModeLabel(p.paymentMode)}",
                                    style = MaterialTheme.typography.bodySmall,
                                    fontWeight = FontWeight.Medium,
                                )
                                Text(
                                    listOfNotNull(
                                        p.branchName,
                                        p.createdAt?.let {
                                            MuhaasibDateFormatters.friendlyDateTime(
                                                it.toString(),
                                                locale = locale,
                                                todayLabel = todayLabel,
                                                yesterdayLabel = yesterdayLabel,
                                            )
                                        },
                                    ).joinToString(" • "),
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            Text(
                                Formatters.currency(p.amount),
                                style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                fontWeight = FontWeight.SemiBold,
                            )
                        }
                    }
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (canManage && assignment.status == WasooliAssignmentStatuses.ACTIVE) {
                    TextButton(onClick = onEdit) { Text(stringResource(R.string.action_edit)) }
                    TextButton(onClick = onMarkCompleted) { Text(stringResource(R.string.wasooli_action_complete)) }
                    TextButton(onClick = onCancel) { Text(stringResource(R.string.action_cancel)) }
                }
                if (assignment.status == WasooliAssignmentStatuses.ACTIVE && assignment.workerUserId == currentUserId) {
                    Button(
                        onClick = onRecordCollection,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.wasooli_action_collect))
                    }
                } else {
                    TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun CreateAssignmentSheet(
    draft: CreateAssignmentDraft,
    state: WasooliUiState,
    onUpdate: ((CreateAssignmentDraft) -> CreateAssignmentDraft) -> Unit,
    onSyncCustomers: () -> Unit,
    onRetryWorkers: () -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val sheetState = rememberGuardedModalSheetState(isBusy = state.isSubmitting)
    ModalBottomSheet(
        onDismissRequest = { if (!state.isSubmitting) onDismiss() },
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
                stringResource(R.string.wasooli_dialog_assign_title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (draft.lastError != null) {
                ApiErrorBanner(error = draft.lastError, screenContext = "Wasooli / Assign")
            }
            if (state.workersError != null) {
                ApiErrorBanner(
                    error = state.workersError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRetryWorkers,
                    screenContext = "Wasooli / Workers",
                )
            }
            if (draft.isLockedForRetry) {
                Text(
                    stringResource(R.string.wasooli_retry_locked_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }
            val selectedWorker = state.workers.firstOrNull { it.id == draft.workerUserId }
            PickerDropdownField(
                label = stringResource(R.string.wasooli_field_worker),
                selectedLabel = selectedWorker?.displayName.orEmpty(),
                items = state.workers,
                itemLabel = { it.displayName.orEmpty() },
                enabled = !draft.isLockedForRetry,
                onSelect = { w -> onUpdate { it.copy(workerUserId = w.id.orEmpty()) } },
            )
            val selectedCustomer = state.customers.firstOrNull { it.id == draft.customerId }
            PickerDropdownField(
                label = stringResource(R.string.wasooli_field_customer),
                selectedLabel = selectedCustomer?.name.orEmpty(),
                items = state.customers,
                itemLabel = { c -> listOfNotNull(c.name, c.phone).joinToString(" • ") },
                enabled = !draft.isLockedForRetry,
                onSelect = { c -> onUpdate { it.copy(customerId = c.id) } },
            )
            if (state.customers.isEmpty()) {
                TextButton(onClick = onSyncCustomers, enabled = !state.isSyncingCustomers) {
                    Text(stringResource(R.string.wasooli_sync_customers))
                }
            }
            val selectedBranch = state.branches.firstOrNull { it.id == draft.branchId }
            PickerDropdownField(
                label = stringResource(R.string.wasooli_field_branch_optional),
                selectedLabel = selectedBranch?.name ?: stringResource(R.string.wasooli_all_branches),
                items = state.branches.filter { it.isActive },
                itemLabel = { it.name },
                enabled = !draft.isLockedForRetry,
                includeEmptyLabel = stringResource(R.string.wasooli_all_branches),
                onSelectEmpty = { onUpdate { it.copy(branchId = null) } },
                onSelect = { b -> onUpdate { it.copy(branchId = b.id) } },
            )
            OutlinedTextField(
                value = draft.targetAmountText,
                onValueChange = { v -> onUpdate { it.copy(targetAmountText = v) } },
                enabled = !draft.isLockedForRetry,
                label = { Text(stringResource(R.string.wasooli_field_target_amount)) },
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.dueDateText,
                onValueChange = { v -> onUpdate { it.copy(dueDateText = v) } },
                enabled = !draft.isLockedForRetry,
                label = { Text(stringResource(R.string.wasooli_field_due_date)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.notes,
                onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                enabled = !draft.isLockedForRetry,
                label = { Text(stringResource(R.string.wasooli_field_notes)) },
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    onClick = onSubmit,
                    enabled = !state.isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(
                        if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                        else stringResource(R.string.wasooli_action_assign),
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun EditAssignmentSheet(
    draft: EditAssignmentDraft,
    isSubmitting: Boolean,
    onUpdate: ((EditAssignmentDraft) -> EditAssignmentDraft) -> Unit,
    onDismiss: () -> Unit,
    onSave: () -> Unit,
    onSaveAndComplete: () -> Unit,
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
                "${stringResource(R.string.action_edit)} • ${draft.customerName}",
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
                if (draft.lastError != null) {
                    ApiErrorBanner(error = draft.lastError, screenContext = "Wasooli / Edit Assignment")
                }
                OutlinedTextField(
                    value = draft.targetAmountText,
                    onValueChange = { v -> onUpdate { it.copy(targetAmountText = v) } },
                    label = { Text(stringResource(R.string.wasooli_field_target_amount)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.dueDateText,
                    onValueChange = { v -> onUpdate { it.copy(dueDateText = v) } },
                    label = { Text(stringResource(R.string.wasooli_field_due_date)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                    label = { Text(stringResource(R.string.wasooli_field_notes)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onSaveAndComplete, enabled = !isSubmitting) {
                    Text(stringResource(R.string.wasooli_action_complete))
                }
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    onClick = onSave,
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
internal fun CancelAssignmentSheet(
    draft: CancelAssignmentDraft,
    isSubmitting: Boolean,
    onUpdateReason: (String) -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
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
                "${stringResource(R.string.wasooli_dialog_cancel_title)} • ${draft.customerName}",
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
                if (draft.lastError != null) {
                    ApiErrorBanner(error = draft.lastError, screenContext = "Wasooli / Cancel Assignment")
                }
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = onUpdateReason,
                    label = { Text(stringResource(R.string.wasooli_field_reason_optional)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_close)) }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.wasooli_action_cancel_assignment))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun RecordCollectionSheet(
    draft: RecordCollectionDraft,
    state: WasooliUiState,
    onUpdate: ((RecordCollectionDraft) -> RecordCollectionDraft) -> Unit,
    onSyncCustomers: () -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val sheetState = rememberGuardedModalSheetState(isBusy = state.isSubmitting)
    ModalBottomSheet(
        onDismissRequest = { if (!state.isSubmitting) onDismiss() },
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
                stringResource(R.string.wasooli_dialog_collect_title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (draft.lastError != null) {
                ApiErrorBanner(error = draft.lastError, screenContext = "Wasooli / Collect")
            }
            if (draft.isLockedForRetry) {
                Text(
                    stringResource(R.string.wasooli_retry_locked_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }
            if (draft.assignmentId != null && draft.customerName.isNotBlank()) {
                Text(
                    "${stringResource(R.string.wasooli_field_customer)}: ${draft.customerName}",
                    fontWeight = FontWeight.SemiBold,
                )
            } else {
                val selectedCustomer = state.customers.firstOrNull { it.id == draft.customerId }
                PickerDropdownField(
                    label = stringResource(R.string.wasooli_field_customer),
                    selectedLabel = selectedCustomer?.name ?: draft.customerName,
                    items = state.customers,
                    itemLabel = { c -> listOfNotNull(c.name, c.phone).joinToString(" • ") },
                    enabled = !draft.isLockedForRetry,
                    onSelect = { c -> onUpdate { it.copy(customerId = c.id, customerName = c.name) } },
                )
                if (state.customers.isEmpty()) {
                    TextButton(onClick = onSyncCustomers, enabled = !state.isSyncingCustomers) {
                        Text(stringResource(R.string.wasooli_sync_customers))
                    }
                }
            }
            val selectedBranch = state.branches.firstOrNull { it.id == draft.branchId }
            PickerDropdownField(
                label = stringResource(R.string.wasooli_field_branch),
                selectedLabel = selectedBranch?.name.orEmpty(),
                items = state.branches.filter { it.isActive },
                itemLabel = { it.name },
                enabled = !draft.isLockedForRetry,
                onSelect = { b -> onUpdate { it.copy(branchId = b.id) } },
            )
            OutlinedTextField(
                value = draft.amountText,
                onValueChange = { v -> onUpdate { it.copy(amountText = v) } },
                enabled = !draft.isLockedForRetry,
                label = { Text(stringResource(R.string.wasooli_field_amount)) },
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            val paymentModeLabels = WasooliPaymentModes.supported.associateWith { paymentModeLabel(it) }
            PickerDropdownField(
                label = stringResource(R.string.wasooli_field_payment_mode),
                selectedLabel = paymentModeLabels[draft.paymentMode] ?: draft.paymentMode,
                items = WasooliPaymentModes.supported,
                itemLabel = { paymentModeLabels[it] ?: it },
                enabled = !draft.isLockedForRetry,
                onSelect = { mode -> onUpdate { it.copy(paymentMode = mode) } },
            )
            OutlinedTextField(
                value = draft.reference,
                onValueChange = { v -> onUpdate { it.copy(reference = v) } },
                enabled = !draft.isLockedForRetry,
                label = { Text(stringResource(R.string.wasooli_field_reference)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.notes,
                onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                enabled = !draft.isLockedForRetry,
                label = { Text(stringResource(R.string.wasooli_field_notes)) },
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    onClick = onSubmit,
                    enabled = !state.isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(
                        if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                        else stringResource(R.string.wasooli_action_collect),
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun DirectOwnerCollectionSheet(
    draft: DirectOwnerCollectionDraft,
    state: WasooliUiState,
    onUpdate: ((DirectOwnerCollectionDraft) -> DirectOwnerCollectionDraft) -> Unit,
    onSyncCustomers: () -> Unit,
    onRetryWorkers: () -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val isCash = draft.paymentMode.equals(WasooliPaymentModes.CASH, ignoreCase = true)
    val sheetState = rememberGuardedModalSheetState(isBusy = state.isSubmitting)
    ModalBottomSheet(
        onDismissRequest = { if (!state.isSubmitting) onDismiss() },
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
                stringResource(R.string.wasooli_dialog_direct_entry_title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (draft.lastError != null) {
                ApiErrorBanner(error = draft.lastError, screenContext = "Wasooli / Direct Owner Entry")
            }
            if (state.workersError != null) {
                ApiErrorBanner(
                    error = state.workersError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRetryWorkers,
                    screenContext = "Wasooli / Workers",
                )
            }
            if (draft.isLockedForRetry) {
                Text(
                    stringResource(R.string.wasooli_retry_locked_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }
            val selectedWorker = state.workers.firstOrNull { it.id == draft.workerUserId }
            PickerDropdownField(
                label = stringResource(R.string.wasooli_field_worker),
                selectedLabel = selectedWorker?.displayName.orEmpty(),
                items = state.workers,
                itemLabel = { it.displayName.orEmpty() },
                enabled = !draft.isLockedForRetry,
                onSelect = { w -> onUpdate { it.copy(workerUserId = w.id.orEmpty()) } },
            )
            val selectedCustomer = state.customers.firstOrNull { it.id == draft.customerId }
            PickerDropdownField(
                label = stringResource(R.string.wasooli_field_customer),
                selectedLabel = selectedCustomer?.name.orEmpty(),
                items = state.customers,
                itemLabel = { c -> listOfNotNull(c.name, c.phone).joinToString(" • ") },
                enabled = !draft.isLockedForRetry,
                onSelect = { c -> onUpdate { it.copy(customerId = c.id) } },
            )
            if (state.customers.isEmpty()) {
                TextButton(onClick = onSyncCustomers, enabled = !state.isSyncingCustomers) {
                    Text(stringResource(R.string.wasooli_sync_customers))
                }
            }
            val selectableBranches = if (isCash && draft.depositImmediately) {
                state.shopBranches
            } else {
                state.branches.filter { it.isActive }
            }
            val selectedBranch = state.branches.firstOrNull { it.id == draft.branchId }
            PickerDropdownField(
                label = stringResource(R.string.wasooli_field_branch),
                selectedLabel = selectedBranch?.name.orEmpty(),
                items = selectableBranches,
                itemLabel = { it.name },
                enabled = !draft.isLockedForRetry,
                onSelect = { b -> onUpdate { it.copy(branchId = b.id) } },
            )
            OutlinedTextField(
                value = draft.amountText,
                onValueChange = { v -> onUpdate { it.copy(amountText = v) } },
                enabled = !draft.isLockedForRetry,
                label = { Text(stringResource(R.string.wasooli_field_amount)) },
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            val paymentModeLabels = WasooliPaymentModes.supported.associateWith { paymentModeLabel(it) }
            PickerDropdownField(
                label = stringResource(R.string.wasooli_field_payment_mode),
                selectedLabel = paymentModeLabels[draft.paymentMode] ?: draft.paymentMode,
                items = WasooliPaymentModes.supported,
                itemLabel = { paymentModeLabels[it] ?: it },
                enabled = !draft.isLockedForRetry,
                onSelect = { mode -> onUpdate { it.copy(paymentMode = mode) } },
            )
            if (isCash) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        stringResource(R.string.wasooli_field_deposit_immediately),
                        style = MaterialTheme.typography.bodyMedium,
                        modifier = Modifier.weight(1f),
                    )
                    Switch(
                        checked = draft.depositImmediately,
                        enabled = !draft.isLockedForRetry,
                        onCheckedChange = { checked -> onUpdate { it.copy(depositImmediately = checked) } },
                    )
                }
            }
            OutlinedTextField(
                value = draft.reference,
                onValueChange = { v -> onUpdate { it.copy(reference = v) } },
                enabled = !draft.isLockedForRetry,
                label = { Text(stringResource(R.string.wasooli_field_reference)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.notes,
                onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                enabled = !draft.isLockedForRetry,
                label = { Text(stringResource(R.string.wasooli_field_notes)) },
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    onClick = onSubmit,
                    enabled = !state.isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(
                        if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                        else stringResource(R.string.action_save),
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun SubmitDepositSheet(
    draft: SubmitDepositDraft,
    state: WasooliUiState,
    onUpdate: ((SubmitDepositDraft) -> SubmitDepositDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val sheetState = rememberGuardedModalSheetState(isBusy = state.isSubmitting)
    ModalBottomSheet(
        onDismissRequest = { if (!state.isSubmitting) onDismiss() },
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
                stringResource(R.string.wasooli_dialog_submit_deposit_title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (draft.lastError != null) {
                ApiErrorBanner(error = draft.lastError, screenContext = "Wasooli / Submit Deposit")
            }
            if (draft.isLockedForRetry) {
                Text(
                    stringResource(R.string.wasooli_retry_locked_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }
            val matchingDepositLedger = state.submitDepositLedger?.takeIf {
                draft.workerUserId == null || it.workerUserId == draft.workerUserId
            }
            if (state.isLoadingSubmitDepositLedger && matchingDepositLedger == null) {
                MuhaasibLoadingIndicator(size = 20.dp)
            } else if (state.submitDepositLedgerError != null && matchingDepositLedger == null) {
                ApiErrorBanner(error = state.submitDepositLedgerError, screenContext = "Wasooli / Deposit Ledger")
            } else if (matchingDepositLedger != null) {
                Text(
                    "${stringResource(R.string.wasooli_metric_available)}: ${Formatters.currency(matchingDepositLedger.availableToDeposit)}",
                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                    fontWeight = FontWeight.SemiBold,
                )
            }
            if (state.canManage && state.workers.isNotEmpty()) {
                val selectedWorker = state.workers.firstOrNull { it.id == draft.workerUserId }
                PickerDropdownField(
                    label = stringResource(R.string.wasooli_field_worker),
                    selectedLabel = selectedWorker?.displayName ?: state.currentUserDisplayName,
                    items = state.workers,
                    itemLabel = { it.displayName.orEmpty() },
                    enabled = !draft.isLockedForRetry,
                    onSelect = { w -> onUpdate { it.copy(workerUserId = w.id) } },
                )
            }
            val selectedBranch = state.shopBranches.firstOrNull { it.id == draft.branchId }
            PickerDropdownField(
                label = stringResource(R.string.wasooli_field_shop_branch),
                selectedLabel = selectedBranch?.name.orEmpty(),
                items = state.shopBranches,
                itemLabel = { it.name },
                enabled = !draft.isLockedForRetry,
                onSelect = { b -> onUpdate { it.copy(branchId = b.id) } },
            )
            OutlinedTextField(
                value = draft.declaredAmountText,
                onValueChange = { v -> onUpdate { it.copy(declaredAmountText = v) } },
                enabled = !draft.isLockedForRetry,
                label = { Text(stringResource(R.string.wasooli_field_declared_amount)) },
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.notes,
                onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                enabled = !draft.isLockedForRetry,
                label = { Text(stringResource(R.string.wasooli_field_notes)) },
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    onClick = onSubmit,
                    enabled = !state.isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(
                        if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                        else stringResource(R.string.wasooli_action_submit_deposit),
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun VerifyDepositSheet(
    draft: VerifyDepositDraft,
    isSubmitting: Boolean,
    onUpdate: ((VerifyDepositDraft) -> VerifyDepositDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val parsedVerified = draft.verifiedAmountText.trim().toBigDecimalOrNull()
    val shortfall = if (parsedVerified != null && parsedVerified > BigDecimal.ZERO) {
        draft.declaredAmount - parsedVerified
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
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                "${stringResource(R.string.wasooli_action_verify)} • ${draft.workerDisplayName}",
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
                if (draft.lastError != null) {
                    ApiErrorBanner(error = draft.lastError, screenContext = "Wasooli / Verify Deposit")
                }
                if (draft.isLockedForRetry) {
                    Text(
                        stringResource(R.string.wasooli_retry_locked_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                Text(
                    "${stringResource(R.string.wasooli_declared_label)}: ${Formatters.currency(draft.declaredAmount)}",
                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                )
                OutlinedTextField(
                    value = draft.verifiedAmountText,
                    onValueChange = { v -> onUpdate { it.copy(verifiedAmountText = v) } },
                    enabled = !draft.isLockedForRetry,
                    label = { Text(stringResource(R.string.wasooli_field_verified_amount)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (shortfall != null && shortfall > BigDecimal.ZERO) {
                    Text(
                        text = stringResource(R.string.wasooli_shortfall_preview, Formatters.currency(shortfall)),
                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                    enabled = !draft.isLockedForRetry,
                    label = { Text(stringResource(R.string.wasooli_field_notes)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(
                        if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                        else stringResource(R.string.wasooli_action_verify),
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun RejectDepositSheet(
    draft: RejectDepositDraft,
    isSubmitting: Boolean,
    onUpdateReason: (String) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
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
                "${stringResource(R.string.wasooli_action_reject)} • ${draft.workerDisplayName}",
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
                if (draft.lastError != null) {
                    ApiErrorBanner(error = draft.lastError, screenContext = "Wasooli / Reject Deposit")
                }
                if (draft.isLockedForRetry) {
                    Text(
                        stringResource(R.string.wasooli_retry_locked_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                Text(
                    "${stringResource(R.string.wasooli_declared_label)}: ${Formatters.currency(draft.declaredAmount)}",
                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                )
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = onUpdateReason,
                    enabled = !draft.isLockedForRetry,
                    label = { Text(stringResource(R.string.wasooli_field_reason_required)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(
                        if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                        else stringResource(R.string.wasooli_action_reject),
                    )
                }
            }
        }
    }
}
