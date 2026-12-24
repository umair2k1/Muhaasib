package com.muhaasib.app.ui.wasooli

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.Payments
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.PrimaryScrollableTabRow
import androidx.compose.material3.Switch
import androidx.compose.material3.Tab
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
import androidx.compose.ui.window.DialogProperties
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.WasooliAssignmentDto
import com.muhaasib.app.api.generated.models.WasooliCollectionDto
import com.muhaasib.app.api.generated.models.WasooliDepositDto
import com.muhaasib.app.api.generated.models.WasooliWorkerReportRowDto
import com.muhaasib.app.api.generated.models.WorkerCashLedgerEntryDto
import com.muhaasib.app.data.repository.WasooliAssignmentStatuses
import com.muhaasib.app.data.repository.WasooliCollectionSources
import com.muhaasib.app.data.repository.WasooliDepositStatuses
import com.muhaasib.app.data.repository.WasooliPaymentModes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import java.math.BigDecimal
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter

private val wasooliDateTimeFormatter: DateTimeFormatter =
    DateTimeFormatter.ofPattern("dd MMM yyyy, hh:mm a")

private fun formatWasooliTimestamp(value: OffsetDateTime?): String? =
    value?.let {
        runCatching {
            wasooliDateTimeFormatter.format(it.atZoneSameInstant(ZoneId.systemDefault()))
        }.getOrElse { value.toString() }
    }

@Composable
private fun assignmentStatusLabel(status: String?): String = when (status) {
    WasooliAssignmentStatuses.ACTIVE -> stringResource(R.string.wasooli_status_active)
    WasooliAssignmentStatuses.COMPLETED -> stringResource(R.string.wasooli_status_completed)
    WasooliAssignmentStatuses.CANCELLED -> stringResource(R.string.wasooli_status_cancelled)
    else -> status.orEmpty()
}

@Composable
private fun depositStatusLabel(status: String?): String = when (status) {
    WasooliDepositStatuses.PENDING_VERIFICATION -> stringResource(R.string.wasooli_status_pending_verification)
    WasooliDepositStatuses.VERIFIED -> stringResource(R.string.wasooli_status_verified)
    WasooliDepositStatuses.REJECTED -> stringResource(R.string.wasooli_status_rejected)
    else -> status.orEmpty()
}

@Composable
private fun collectionSourceLabel(source: String?): String = when (source) {
    WasooliCollectionSources.WORKER_DECLARED -> stringResource(R.string.wasooli_source_worker_declared)
    WasooliCollectionSources.OWNER_DIRECT_ENTRY -> stringResource(R.string.wasooli_source_owner_direct)
    else -> source.orEmpty()
}

@Composable
private fun paymentModeLabel(mode: String?): String = when (mode?.lowercase()) {
    "cash" -> stringResource(R.string.wasooli_payment_mode_cash)
    "upi" -> stringResource(R.string.wasooli_payment_mode_upi)
    "debitcard" -> stringResource(R.string.wasooli_payment_mode_debit_card)
    "creditcard" -> stringResource(R.string.wasooli_payment_mode_credit_card)
    "card" -> stringResource(R.string.wasooli_payment_mode_card)
    "savingsredemption" -> stringResource(R.string.wasooli_payment_mode_savings)
    else -> mode.orEmpty()
}

@Composable
private fun WasooliBadge(text: String) {
    Card(
        colors = CardDefaults.cardColors(
            containerColor = MaterialTheme.colorScheme.secondaryContainer,
        ),
    ) {
        Text(
            text = text,
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSecondaryContainer,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp),
        )
    }
}

@Composable
private fun <T> PickerDropdownField(
    label: String,
    selectedLabel: String,
    items: List<T>,
    itemLabel: (T) -> String,
    onSelect: (T) -> Unit,
    enabled: Boolean = true,
    includeEmptyLabel: String? = null,
    onSelectEmpty: (() -> Unit)? = null,
) {
    var expanded by remember { mutableStateOf(false) }
    Box(modifier = Modifier.fillMaxWidth()) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(label) },
            trailingIcon = { Icon(Icons.Default.ArrowDropDown, contentDescription = null) },
            modifier = Modifier
                .fillMaxWidth()
                .clickable(enabled = enabled) { expanded = true },
        )
        Box(
            modifier = Modifier
                .matchParentSize()
                .clickable(enabled = enabled) { expanded = true },
        )
        DropdownMenu(
            expanded = expanded,
            onDismissRequest = { expanded = false },
        ) {
            if (includeEmptyLabel != null && onSelectEmpty != null) {
                DropdownMenuItem(
                    text = { Text(includeEmptyLabel) },
                    onClick = {
                        expanded = false
                        onSelectEmpty()
                    },
                )
            }
            items.forEach { item ->
                DropdownMenuItem(
                    text = { Text(itemLabel(item)) },
                    onClick = {
                        expanded = false
                        onSelect(item)
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun WasooliScreen(
    state: WasooliUiState,
    onSelectTab: (WasooliTab) -> Unit,
    onSetBranchScoped: (Boolean) -> Unit,
    onSetWorkerFilter: (String?) -> Unit,
    onSetLedgerWorker: (String) -> Unit,
    onSetAssignmentStatusFilter: (String?) -> Unit,
    onSetCollectionSourceFilter: (String?) -> Unit,
    onSetDepositStatusFilter: (String?) -> Unit,
    onRefreshAll: () -> Unit,
    onSyncCustomers: () -> Unit,
    onLoadMoreAssignments: () -> Unit,
    onLoadMoreCollections: () -> Unit,
    onLoadMoreDeposits: () -> Unit,
    onOpenAssignmentDetail: (WasooliAssignmentDto) -> Unit,
    onCloseAssignmentDetail: () -> Unit,
    onOpenCreateAssignment: () -> Unit,
    onUpdateCreateAssignmentDraft: ((CreateAssignmentDraft) -> CreateAssignmentDraft) -> Unit,
    onDismissCreateAssignment: () -> Unit,
    onDiscardCreateAssignmentRetry: () -> Unit,
    onSubmitCreateAssignment: () -> Unit,
    onOpenEditAssignment: (WasooliAssignmentDto) -> Unit,
    onUpdateEditAssignmentDraft: ((EditAssignmentDraft) -> EditAssignmentDraft) -> Unit,
    onDismissEditAssignment: () -> Unit,
    onSubmitEditAssignment: (Boolean) -> Unit,
    onMarkAssignmentCompleted: (WasooliAssignmentDto) -> Unit,
    onOpenCancelAssignment: (WasooliAssignmentDto) -> Unit,
    onUpdateCancelAssignmentReason: (String) -> Unit,
    onDismissCancelAssignment: () -> Unit,
    onSubmitCancelAssignment: () -> Unit,
    onOpenRecordCollection: (WasooliAssignmentDto?) -> Unit,
    onUpdateRecordCollectionDraft: ((RecordCollectionDraft) -> RecordCollectionDraft) -> Unit,
    onDismissRecordCollection: () -> Unit,
    onDiscardRecordCollectionRetry: () -> Unit,
    onSubmitRecordCollection: () -> Unit,
    onOpenDirectOwnerCollection: () -> Unit,
    onUpdateDirectOwnerCollectionDraft: ((DirectOwnerCollectionDraft) -> DirectOwnerCollectionDraft) -> Unit,
    onDismissDirectOwnerCollection: () -> Unit,
    onDiscardDirectOwnerCollectionRetry: () -> Unit,
    onSubmitDirectOwnerCollection: () -> Unit,
    onOpenSubmitDeposit: () -> Unit,
    onUpdateSubmitDepositDraft: ((SubmitDepositDraft) -> SubmitDepositDraft) -> Unit,
    onDismissSubmitDeposit: () -> Unit,
    onDiscardSubmitDepositRetry: () -> Unit,
    onSubmitDeposit: () -> Unit,
    onOpenVerifyDeposit: (WasooliDepositDto) -> Unit,
    onUpdateVerifyDepositDraft: ((VerifyDepositDraft) -> VerifyDepositDraft) -> Unit,
    onDismissVerifyDeposit: () -> Unit,
    onDiscardVerifyDepositRetry: () -> Unit,
    onSubmitVerifyDeposit: () -> Unit,
    onOpenRejectDeposit: (WasooliDepositDto) -> Unit,
    onUpdateRejectDepositReason: (String) -> Unit,
    onDismissRejectDeposit: () -> Unit,
    onDiscardRejectDepositRetry: () -> Unit,
    onSubmitRejectDeposit: () -> Unit,
    onDismissAssignmentsError: () -> Unit,
    onDismissAssignmentDetailError: () -> Unit,
    onDismissCollectionsError: () -> Unit,
    onDismissDepositsError: () -> Unit,
    onDismissLedgerError: () -> Unit,
    onDismissReportError: () -> Unit,
    onDismissActionError: () -> Unit,
    onRetryWorkers: () -> Unit = {},
    onDismissWorkersError: () -> Unit = {},
    modifier: Modifier = Modifier,
) {
    if (!state.canCollect) {
        Box(modifier = modifier.fillMaxSize().padding(24.dp), contentAlignment = Alignment.Center) {
            Text(
                text = stringResource(R.string.wasooli_no_permission),
                style = MaterialTheme.typography.bodyLarge,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
        return
    }

    Column(modifier = modifier.fillMaxSize()) {
        // Header strip: refresh + role badge + branch scope toggle
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                val roleLabel = when {
                    state.isOwner -> stringResource(R.string.wasooli_role_owner)
                    state.canManage -> stringResource(R.string.wasooli_role_manager)
                    else -> stringResource(R.string.wasooli_role_worker)
                }
                WasooliBadge(roleLabel)
                if (state.canViewAllBranches && state.activeBranchName != null) {
                    FilterChip(
                        selected = state.branchScoped,
                        onClick = { onSetBranchScoped(!state.branchScoped) },
                        label = {
                            Text(
                                if (state.branchScoped) {
                                    state.activeBranchName
                                } else {
                                    stringResource(R.string.wasooli_all_branches)
                                },
                            )
                        },
                    )
                }
            }
            IconButton(onClick = onRefreshAll) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }

        if (state.canManage && state.workers.isNotEmpty()) {
            LazyRow(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 12.dp, vertical = 2.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                item {
                    FilterChip(
                        selected = state.selectedWorkerFilterId == null,
                        onClick = { onSetWorkerFilter(null) },
                        label = { Text(stringResource(R.string.wasooli_all_workers)) },
                    )
                }
                items(state.workers, key = { it.id.orEmpty() }) { worker ->
                    val wId = worker.id ?: return@items
                    FilterChip(
                        selected = state.selectedWorkerFilterId == wId,
                        onClick = { onSetWorkerFilter(wId) },
                        label = { Text(worker.displayName.orEmpty().ifBlank { wId.take(8) }) },
                    )
                }
            }
        }

        if (state.actionError != null) {
            ApiErrorBanner(
                error = state.actionError,
                onDismiss = onDismissActionError,
                screenContext = "Wasooli",
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
            )
        }

        if (state.canManage && state.workersError != null) {
            ApiErrorBanner(
                error = state.workersError,
                onDismiss = onDismissWorkersError,
                actionLabel = stringResource(R.string.action_retry),
                onAction = onRetryWorkers,
                screenContext = "Wasooli / Workers",
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
            )
        }

        PrimaryScrollableTabRow(selectedTabIndex = state.activeTab.ordinal) {
            Tab(
                selected = state.activeTab == WasooliTab.ASSIGNMENTS,
                onClick = { onSelectTab(WasooliTab.ASSIGNMENTS) },
                text = { Text(stringResource(R.string.wasooli_tab_assignments)) },
            )
            Tab(
                selected = state.activeTab == WasooliTab.COLLECTIONS,
                onClick = { onSelectTab(WasooliTab.COLLECTIONS) },
                text = { Text(stringResource(R.string.wasooli_tab_collections)) },
            )
            Tab(
                selected = state.activeTab == WasooliTab.DEPOSITS,
                onClick = { onSelectTab(WasooliTab.DEPOSITS) },
                text = { Text(stringResource(R.string.wasooli_tab_deposits)) },
            )
            Tab(
                selected = state.activeTab == WasooliTab.CASH_AND_REPORT,
                onClick = { onSelectTab(WasooliTab.CASH_AND_REPORT) },
                text = { Text(stringResource(R.string.wasooli_tab_cash_report)) },
            )
        }

        when (state.activeTab) {
            WasooliTab.ASSIGNMENTS -> AssignmentsTabContent(
                state = state,
                onSetStatusFilter = onSetAssignmentStatusFilter,
                onLoadMore = onLoadMoreAssignments,
                onOpenDetail = onOpenAssignmentDetail,
                onOpenCreate = onOpenCreateAssignment,
                onOpenEdit = onOpenEditAssignment,
                onMarkCompleted = onMarkAssignmentCompleted,
                onOpenCancel = onOpenCancelAssignment,
                onOpenRecordCollection = onOpenRecordCollection,
                onDismissError = onDismissAssignmentsError,
            )

            WasooliTab.COLLECTIONS -> CollectionsTabContent(
                state = state,
                onSetSourceFilter = onSetCollectionSourceFilter,
                onLoadMore = onLoadMoreCollections,
                onOpenRecordCollection = { onOpenRecordCollection(null) },
                onOpenDirectOwnerCollection = onOpenDirectOwnerCollection,
                onDismissError = onDismissCollectionsError,
            )

            WasooliTab.DEPOSITS -> DepositsTabContent(
                state = state,
                onSetStatusFilter = onSetDepositStatusFilter,
                onLoadMore = onLoadMoreDeposits,
                onOpenSubmitDeposit = onOpenSubmitDeposit,
                onOpenVerifyDeposit = onOpenVerifyDeposit,
                onOpenRejectDeposit = onOpenRejectDeposit,
                onDismissError = onDismissDepositsError,
            )

            WasooliTab.CASH_AND_REPORT -> CashAndReportTabContent(
                state = state,
                onSetLedgerWorker = onSetLedgerWorker,
                onOpenSubmitDeposit = onOpenSubmitDeposit,
                onDismissLedgerError = onDismissLedgerError,
                onDismissReportError = onDismissReportError,
            )
        }
    }

    // Detail Dialog
    state.selectedAssignment?.let { assignment ->
        AssignmentDetailDialog(
            assignment = assignment,
            currentUserId = state.currentUserId,
            isLoading = state.isAssignmentDetailLoading,
            error = state.assignmentDetailError,
            canManage = state.canManage,
            onDismiss = onCloseAssignmentDetail,
            onDismissError = onDismissAssignmentDetailError,
            onRecordCollection = {
                onCloseAssignmentDetail()
                onOpenRecordCollection(assignment)
            },
            onEdit = {
                onCloseAssignmentDetail()
                onOpenEditAssignment(assignment)
            },
            onMarkCompleted = {
                onCloseAssignmentDetail()
                onMarkAssignmentCompleted(assignment)
            },
            onCancel = {
                onCloseAssignmentDetail()
                onOpenCancelAssignment(assignment)
            },
        )
    }

    // Create Assignment Dialog
    state.createAssignmentDraft?.let { draft ->
        CreateAssignmentDialog(
            draft = draft,
            state = state,
            onUpdate = onUpdateCreateAssignmentDraft,
            onSyncCustomers = onSyncCustomers,
            onRetryWorkers = onRetryWorkers,
            onDismiss = onDismissCreateAssignment,
            onDiscardRetry = onDiscardCreateAssignmentRetry,
            onSubmit = onSubmitCreateAssignment,
        )
    }

    // Edit Assignment Dialog
    state.editAssignmentDraft?.let { draft ->
        EditAssignmentDialog(
            draft = draft,
            isSubmitting = state.isSubmitting,
            onUpdate = onUpdateEditAssignmentDraft,
            onDismiss = onDismissEditAssignment,
            onSave = { onSubmitEditAssignment(false) },
            onSaveAndComplete = { onSubmitEditAssignment(true) },
        )
    }

    // Cancel Assignment Dialog
    state.cancelAssignmentDraft?.let { draft ->
        CancelAssignmentDialog(
            draft = draft,
            isSubmitting = state.isSubmitting,
            onUpdateReason = onUpdateCancelAssignmentReason,
            onDismiss = onDismissCancelAssignment,
            onSubmit = onSubmitCancelAssignment,
        )
    }

    // Record Collection Dialog
    state.recordCollectionDraft?.let { draft ->
        RecordCollectionDialog(
            draft = draft,
            state = state,
            onUpdate = onUpdateRecordCollectionDraft,
            onSyncCustomers = onSyncCustomers,
            onDismiss = onDismissRecordCollection,
            onDiscardRetry = onDiscardRecordCollectionRetry,
            onSubmit = onSubmitRecordCollection,
        )
    }

    // Direct Owner Entry Dialog
    state.directOwnerCollectionDraft?.let { draft ->
        DirectOwnerCollectionDialog(
            draft = draft,
            state = state,
            onUpdate = onUpdateDirectOwnerCollectionDraft,
            onSyncCustomers = onSyncCustomers,
            onRetryWorkers = onRetryWorkers,
            onDismiss = onDismissDirectOwnerCollection,
            onDiscardRetry = onDiscardDirectOwnerCollectionRetry,
            onSubmit = onSubmitDirectOwnerCollection,
        )
    }

    // Submit Deposit Dialog
    state.submitDepositDraft?.let { draft ->
        SubmitDepositDialog(
            draft = draft,
            state = state,
            onUpdate = onUpdateSubmitDepositDraft,
            onDismiss = onDismissSubmitDeposit,
            onDiscardRetry = onDiscardSubmitDepositRetry,
            onSubmit = onSubmitDeposit,
        )
    }

    // Verify Deposit Dialog
    state.verifyDepositDraft?.let { draft ->
        VerifyDepositDialog(
            draft = draft,
            isSubmitting = state.isSubmitting,
            onUpdate = onUpdateVerifyDepositDraft,
            onDismiss = onDismissVerifyDeposit,
            onDiscardRetry = onDiscardVerifyDepositRetry,
            onSubmit = onSubmitVerifyDeposit,
        )
    }

    // Reject Deposit Dialog
    state.rejectDepositDraft?.let { draft ->
        RejectDepositDialog(
            draft = draft,
            isSubmitting = state.isSubmitting,
            onUpdateReason = onUpdateRejectDepositReason,
            onDismiss = onDismissRejectDeposit,
            onDiscardRetry = onDiscardRejectDepositRetry,
            onSubmit = onSubmitRejectDeposit,
        )
    }
}

@Composable
private fun AssignmentsTabContent(
    state: WasooliUiState,
    onSetStatusFilter: (String?) -> Unit,
    onLoadMore: () -> Unit,
    onOpenDetail: (WasooliAssignmentDto) -> Unit,
    onOpenCreate: () -> Unit,
    onOpenEdit: (WasooliAssignmentDto) -> Unit,
    onMarkCompleted: (WasooliAssignmentDto) -> Unit,
    onOpenCancel: (WasooliAssignmentDto) -> Unit,
    onOpenRecordCollection: (WasooliAssignmentDto) -> Unit,
    onDismissError: () -> Unit,
) {
    Column(modifier = Modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 8.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            LazyRow(modifier = Modifier.weight(1f), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                item {
                    FilterChip(
                        selected = state.assignmentStatusFilter == null,
                        onClick = { onSetStatusFilter(null) },
                        label = { Text(stringResource(R.string.wasooli_filter_all)) },
                    )
                }
                items(WasooliAssignmentStatuses.filterable) { status ->
                    FilterChip(
                        selected = state.assignmentStatusFilter == status,
                        onClick = { onSetStatusFilter(status) },
                        label = { Text(assignmentStatusLabel(status)) },
                    )
                }
            }
            if (state.canManage) {
                Spacer(Modifier.width(8.dp))
                Button(onClick = onOpenCreate) {
                    Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.wasooli_action_assign))
                }
            }
        }

        if (state.assignmentsError != null) {
            ApiErrorBanner(
                error = state.assignmentsError,
                onDismiss = onDismissError,
                screenContext = "Wasooli / Assignments",
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
            )
        }

        if (state.isLoadingAssignments && state.assignments.isEmpty()) {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                CircularProgressIndicator()
            }
            return@Column
        }

        if (state.assignments.isEmpty()) {
            Box(Modifier.fillMaxSize().padding(24.dp), contentAlignment = Alignment.Center) {
                Text(
                    text = stringResource(R.string.wasooli_empty_assignments),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            return@Column
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = androidx.compose.foundation.layout.PaddingValues(12.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            items(state.assignments, key = { it.id.orEmpty() }) { a ->
                Card(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clickable { onOpenDetail(a) },
                ) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(
                                text = a.customerName.orEmpty(),
                                style = MaterialTheme.typography.titleMedium,
                                fontWeight = FontWeight.SemiBold,
                                modifier = Modifier.weight(1f),
                            )
                            WasooliBadge(assignmentStatusLabel(a.status))
                        }

                        if (!a.customerPhone.isNullOrBlank() || !a.customerAddress.isNullOrBlank()) {
                            Text(
                                text = listOfNotNull(a.customerPhone, a.customerAddress).joinToString(" • "),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }

                        Text(
                            text = buildString {
                                if (state.canManage && !a.workerDisplayName.isNullOrBlank()) {
                                    append(stringResource(R.string.wasooli_worker_label, a.workerDisplayName))
                                    append(" • ")
                                }
                                append(a.branchName ?: stringResource(R.string.wasooli_all_branches))
                                if (!a.dueDate.isNullOrBlank()) {
                                    append(" • ")
                                    append(stringResource(R.string.wasooli_due_label, a.dueDate))
                                }
                            },
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )

                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Column {
                                Text(
                                    stringResource(R.string.wasooli_outstanding_label),
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                Text(
                                    Formatters.currency(a.consolidatedOutstandingBalance),
                                    style = MaterialTheme.typography.bodyMedium,
                                    fontWeight = FontWeight.SemiBold,
                                )
                            }
                            if (a.targetAmount != null) {
                                Column(horizontalAlignment = Alignment.End) {
                                    Text(
                                        stringResource(R.string.wasooli_target_progress_label),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                    Text(
                                        "${Formatters.currency(a.collectedAgainstAssignment)} / ${Formatters.currency(a.targetAmount)}",
                                        style = MaterialTheme.typography.bodyMedium,
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                }
                            }
                        }

                        if (a.status == WasooliAssignmentStatuses.ACTIVE) {
                            val isOwnAssignment = a.workerUserId == state.currentUserId
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                if (isOwnAssignment) {
                                    Button(
                                        onClick = { onOpenRecordCollection(a) },
                                        modifier = Modifier.weight(1f),
                                    ) {
                                        Icon(Icons.Default.Payments, contentDescription = null, modifier = Modifier.size(16.dp))
                                        Spacer(Modifier.width(4.dp))
                                        Text(stringResource(R.string.wasooli_action_collect))
                                    }
                                }
                                if (state.canManage) {
                                    OutlinedButton(onClick = { onOpenEdit(a) }) {
                                        Text(stringResource(R.string.action_edit))
                                    }
                                    TextButton(onClick = { onOpenCancel(a) }) {
                                        Text(stringResource(R.string.action_cancel))
                                    }
                                }
                            }
                            if (state.canManage && (a.remainingTargetAmount ?: BigDecimal.ZERO) <= BigDecimal.ZERO && a.targetAmount != null) {
                                TextButton(onClick = { onMarkCompleted(a) }) {
                                    Text(stringResource(R.string.wasooli_action_mark_completed))
                                }
                            }
                        }
                    }
                }
            }

            if (state.hasMoreAssignments) {
                item {
                    OutlinedButton(
                        onClick = onLoadMore,
                        enabled = !state.isLoadingMoreAssignments,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(
                            if (state.isLoadingMoreAssignments) {
                                stringResource(R.string.wasooli_loading)
                            } else {
                                stringResource(R.string.action_load_more)
                            },
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun CollectionsTabContent(
    state: WasooliUiState,
    onSetSourceFilter: (String?) -> Unit,
    onLoadMore: () -> Unit,
    onOpenRecordCollection: () -> Unit,
    onOpenDirectOwnerCollection: () -> Unit,
    onDismissError: () -> Unit,
) {
    Column(modifier = Modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Button(onClick = onOpenRecordCollection, modifier = Modifier.weight(1f)) {
                Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(4.dp))
                Text(stringResource(R.string.wasooli_action_record_collection))
            }
            if (state.isOwner) {
                OutlinedButton(onClick = onOpenDirectOwnerCollection, modifier = Modifier.weight(1f)) {
                    Text(stringResource(R.string.wasooli_action_direct_entry))
                }
            }
        }

        LazyRow(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            item {
                FilterChip(
                    selected = state.collectionSourceFilter == null,
                    onClick = { onSetSourceFilter(null) },
                    label = { Text(stringResource(R.string.wasooli_filter_all)) },
                )
            }
            items(WasooliCollectionSources.filterable) { src ->
                FilterChip(
                    selected = state.collectionSourceFilter == src,
                    onClick = { onSetSourceFilter(src) },
                    label = { Text(collectionSourceLabel(src)) },
                )
            }
        }

        if (state.collectionsError != null) {
            ApiErrorBanner(
                error = state.collectionsError,
                onDismiss = onDismissError,
                screenContext = "Wasooli / Collections",
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
            )
        }

        if (state.isLoadingCollections && state.collections.isEmpty()) {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                CircularProgressIndicator()
            }
            return@Column
        }

        if (state.collections.isEmpty()) {
            Box(Modifier.fillMaxSize().padding(24.dp), contentAlignment = Alignment.Center) {
                Text(
                    text = stringResource(R.string.wasooli_empty_collections),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            return@Column
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = androidx.compose.foundation.layout.PaddingValues(12.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            items(state.collections, key = { it.collectionId.orEmpty() }) { c: WasooliCollectionDto ->
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(
                                text = c.customerName.orEmpty(),
                                style = MaterialTheme.typography.titleMedium,
                                fontWeight = FontWeight.SemiBold,
                                modifier = Modifier.weight(1f),
                            )
                            Text(
                                text = Formatters.currency(c.amount),
                                style = MaterialTheme.typography.titleMedium,
                                fontWeight = FontWeight.Bold,
                                color = MaterialTheme.colorScheme.primary,
                            )
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            WasooliBadge(paymentModeLabel(c.paymentMode))
                            WasooliBadge(collectionSourceLabel(c.source))
                            if (c.affectsWorkerCashInHand == true) {
                                WasooliBadge(stringResource(R.string.wasooli_badge_worker_cash))
                            }
                        }
                        Text(
                            text = buildString {
                                append(stringResource(R.string.wasooli_worker_label, c.workerDisplayName.orEmpty()))
                                append(" • ")
                                append(c.branchName.orEmpty())
                                append(" • ")
                                append(c.collectionDate.orEmpty())
                            },
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        if (!c.reference.isNullOrBlank()) {
                            Text(
                                text = stringResource(R.string.wasooli_ref_label, c.reference),
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                        if (!c.notes.isNullOrBlank()) {
                            Text(text = c.notes, style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
            }

            if (state.hasMoreCollections) {
                item {
                    OutlinedButton(
                        onClick = onLoadMore,
                        enabled = !state.isLoadingMoreCollections,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(
                            if (state.isLoadingMoreCollections) {
                                stringResource(R.string.wasooli_loading)
                            } else {
                                stringResource(R.string.action_load_more)
                            },
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun DepositsTabContent(
    state: WasooliUiState,
    onSetStatusFilter: (String?) -> Unit,
    onLoadMore: () -> Unit,
    onOpenSubmitDeposit: () -> Unit,
    onOpenVerifyDeposit: (WasooliDepositDto) -> Unit,
    onOpenRejectDeposit: (WasooliDepositDto) -> Unit,
    onDismissError: () -> Unit,
) {
    Column(modifier = Modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 8.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            LazyRow(modifier = Modifier.weight(1f), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                item {
                    FilterChip(
                        selected = state.depositStatusFilter == null,
                        onClick = { onSetStatusFilter(null) },
                        label = { Text(stringResource(R.string.wasooli_filter_all)) },
                    )
                }
                items(WasooliDepositStatuses.filterable) { status ->
                    FilterChip(
                        selected = state.depositStatusFilter == status,
                        onClick = { onSetStatusFilter(status) },
                        label = { Text(depositStatusLabel(status)) },
                    )
                }
            }
            Spacer(Modifier.width(8.dp))
            Button(onClick = onOpenSubmitDeposit) {
                Text(stringResource(R.string.wasooli_action_submit_deposit))
            }
        }

        if (state.depositsError != null) {
            ApiErrorBanner(
                error = state.depositsError,
                onDismiss = onDismissError,
                screenContext = "Wasooli / Deposits",
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
            )
        }

        if (state.isLoadingDeposits && state.deposits.isEmpty()) {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                CircularProgressIndicator()
            }
            return@Column
        }

        if (state.deposits.isEmpty()) {
            Box(Modifier.fillMaxSize().padding(24.dp), contentAlignment = Alignment.Center) {
                Text(
                    text = stringResource(R.string.wasooli_empty_deposits),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            return@Column
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = androidx.compose.foundation.layout.PaddingValues(12.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            items(state.deposits, key = { it.id.orEmpty() }) { d ->
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = d.workerDisplayName.orEmpty(),
                                    style = MaterialTheme.typography.titleMedium,
                                    fontWeight = FontWeight.SemiBold,
                                )
                                Text(
                                    text = "${d.branchName.orEmpty()} • ${d.depositDate.orEmpty()}",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            WasooliBadge(depositStatusLabel(d.status))
                        }

                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Column {
                                Text(
                                    stringResource(R.string.wasooli_declared_label),
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                Text(
                                    Formatters.currency(d.declaredDepositAmount),
                                    style = MaterialTheme.typography.bodyLarge,
                                    fontWeight = FontWeight.SemiBold,
                                )
                            }
                            if (d.verifiedAmount != null) {
                                Column(horizontalAlignment = Alignment.End) {
                                    Text(
                                        stringResource(R.string.wasooli_verified_label),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                    Text(
                                        Formatters.currency(d.verifiedAmount),
                                        style = MaterialTheme.typography.bodyLarge,
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                }
                            }
                        }

                        val disc = d.discrepancyAmount
                        if (disc != null && disc.compareTo(BigDecimal.ZERO) != 0) {
                            Text(
                                text = stringResource(R.string.wasooli_discrepancy_label, Formatters.currency(disc)),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.error,
                                fontWeight = FontWeight.Medium,
                            )
                        }
                        if (!d.notes.isNullOrBlank()) {
                            Text(text = d.notes, style = MaterialTheme.typography.bodySmall)
                        }
                        if (!d.verificationNotes.isNullOrBlank()) {
                            Text(
                                text = stringResource(R.string.wasooli_verification_notes_label, d.verificationNotes),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }

                        if (d.status == WasooliDepositStatuses.PENDING_VERIFICATION && state.canManageDepositBranch(d.branchId)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                Button(
                                    onClick = { onOpenVerifyDeposit(d) },
                                    modifier = Modifier.weight(1f),
                                ) {
                                    Text(stringResource(R.string.wasooli_action_verify))
                                }
                                OutlinedButton(
                                    onClick = { onOpenRejectDeposit(d) },
                                    modifier = Modifier.weight(1f),
                                ) {
                                    Text(stringResource(R.string.wasooli_action_reject))
                                }
                            }
                        }
                    }
                }
            }

            if (state.hasMoreDeposits) {
                item {
                    OutlinedButton(
                        onClick = onLoadMore,
                        enabled = !state.isLoadingMoreDeposits,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(
                            if (state.isLoadingMoreDeposits) {
                                stringResource(R.string.wasooli_loading)
                            } else {
                                stringResource(R.string.action_load_more)
                            },
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun CashAndReportTabContent(
    state: WasooliUiState,
    onSetLedgerWorker: (String) -> Unit,
    onOpenSubmitDeposit: () -> Unit,
    onDismissLedgerError: () -> Unit,
    onDismissReportError: () -> Unit,
) {
    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = androidx.compose.foundation.layout.PaddingValues(12.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        // Worker Cash-in-Hand Summary Card
        item {
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(
                        text = stringResource(R.string.wasooli_cash_in_hand_title),
                        style = MaterialTheme.typography.titleMedium,
                        fontWeight = FontWeight.SemiBold,
                    )
                    if (state.canManage && state.workers.isNotEmpty()) {
                        val selectedWorker = state.workers.firstOrNull { it.id == state.ledgerWorkerId }
                        PickerDropdownField(
                            label = stringResource(R.string.wasooli_field_worker),
                            selectedLabel = selectedWorker?.displayName ?: state.currentUserDisplayName,
                            items = state.workers,
                            itemLabel = { it.displayName.orEmpty() },
                            onSelect = { w -> w.id?.let(onSetLedgerWorker) },
                        )
                    }
                    if (state.ledgerError != null) {
                        ApiErrorBanner(
                            error = state.ledgerError,
                            onDismiss = onDismissLedgerError,
                            screenContext = "Wasooli / Cash Ledger",
                        )
                    }
                    val targetLedgerWorkerId = if (state.canManage) state.ledgerWorkerId ?: state.currentUserId else state.currentUserId
                    val ledger = state.cashLedger?.takeIf {
                        targetLedgerWorkerId == null || it.workerUserId == targetLedgerWorkerId
                    }
                    if (state.isLoadingLedger && ledger == null) {
                        CircularProgressIndicator(modifier = Modifier.size(24.dp))
                    } else if (ledger != null) {
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            SummaryMetric(stringResource(R.string.wasooli_metric_cash_in_hand), Formatters.currency(ledger.currentCashInHand))
                            SummaryMetric(stringResource(R.string.wasooli_metric_pending_deposits), Formatters.currency(ledger.pendingDepositAmount))
                            SummaryMetric(stringResource(R.string.wasooli_metric_available), Formatters.currency(ledger.availableToDeposit))
                        }
                        Button(onClick = onOpenSubmitDeposit, modifier = Modifier.fillMaxWidth()) {
                            Text(stringResource(R.string.wasooli_action_submit_deposit))
                        }
                    }
                }
            }
        }

        // Report Section with mandatory §10.3 Disclaimer
        item {
            Card(
                modifier = Modifier.fillMaxWidth(),
                colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
            ) {
                Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    val report = state.workerReport
                    Text(
                        text = report?.collectionBasisLabel ?: stringResource(R.string.wasooli_report_title),
                        style = MaterialTheme.typography.titleMedium,
                        fontWeight = FontWeight.SemiBold,
                    )
                    Row(verticalAlignment = Alignment.Top, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        Icon(
                            Icons.Default.Info,
                            contentDescription = null,
                            modifier = Modifier.size(16.dp).padding(top = 2.dp),
                            tint = MaterialTheme.colorScheme.primary,
                        )
                        Text(
                            text = report?.disclaimer ?: stringResource(R.string.wasooli_report_disclaimer_fallback),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    if (state.reportError != null) {
                        ApiErrorBanner(
                            error = state.reportError,
                            onDismiss = onDismissReportError,
                            screenContext = "Wasooli / Report",
                        )
                    }
                    if (state.isLoadingReport && report == null) {
                        CircularProgressIndicator(modifier = Modifier.size(24.dp))
                    } else if (report != null) {
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            SummaryMetric(stringResource(R.string.wasooli_metric_total_recorded), Formatters.currency(report.totalRecordedCollected))
                            SummaryMetric(stringResource(R.string.wasooli_metric_verified_deposited), Formatters.currency(report.totalVerifiedCashDeposited))
                            SummaryMetric(stringResource(R.string.wasooli_metric_shortfall), Formatters.currency(report.totalDepositShortfallDiscrepancy))
                        }
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            SummaryMetric(stringResource(R.string.wasooli_metric_declared_cash), Formatters.currency(report.totalDeclaredCashCollected))
                            SummaryMetric(stringResource(R.string.wasooli_metric_owner_direct), Formatters.currency(report.totalOwnerDirectCashCollected))
                            SummaryMetric(stringResource(R.string.wasooli_metric_non_cash), Formatters.currency(report.totalNonCashCollected))
                        }
                    }
                }
            }
        }

        // Per-Worker Report Breakdown
        val reportRows = state.workerReport?.workers.orEmpty()
        if (reportRows.isNotEmpty()) {
            item {
                Text(
                    text = stringResource(R.string.wasooli_worker_breakdown_title),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                )
            }
            items(reportRows, key = { it.workerUserId.orEmpty() }) { row: WasooliWorkerReportRowDto ->
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            Text(row.workerDisplayName.orEmpty(), fontWeight = FontWeight.SemiBold)
                            Text(
                                Formatters.currency(row.cashInHandAsOfNow),
                                fontWeight = FontWeight.Bold,
                                color = MaterialTheme.colorScheme.primary,
                            )
                        }
                        Text(
                            text = "${stringResource(R.string.wasooli_metric_total_recorded)}: ${Formatters.currency(row.totalRecordedCollected)} • " +
                                "${stringResource(R.string.wasooli_metric_verified_deposited)}: ${Formatters.currency(row.verifiedCashDeposited)}",
                            style = MaterialTheme.typography.bodySmall,
                        )
                        Text(
                            text = "${stringResource(R.string.wasooli_metric_pending_deposits)}: ${Formatters.currency(row.pendingDepositAmount)} • " +
                                "${stringResource(R.string.wasooli_metric_shortfall)}: ${Formatters.currency(row.depositShortfallDiscrepancy)}",
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }
        }

        // Ledger Entries
        val targetLedgerWorkerIdForEntries = if (state.canManage) state.ledgerWorkerId ?: state.currentUserId else state.currentUserId
        val entries = state.cashLedger?.takeIf {
            targetLedgerWorkerIdForEntries == null || it.workerUserId == targetLedgerWorkerIdForEntries
        }?.propertyEntries.orEmpty()
        if (entries.isNotEmpty()) {
            item {
                Text(
                    text = stringResource(R.string.wasooli_ledger_entries_title),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                )
            }
            items(entries, key = { it.id ?: 0L }) { e: WorkerCashLedgerEntryDto ->
                Card(modifier = Modifier.fillMaxWidth()) {
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(12.dp),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(e.entryType.orEmpty(), style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium)
                            Text(
                                "${e.branchName.orEmpty()} • ${e.entryDate.orEmpty()}",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        Column(horizontalAlignment = Alignment.End) {
                            val debit = e.debit ?: BigDecimal.ZERO
                            val credit = e.credit ?: BigDecimal.ZERO
                            val deltaText = if (debit > BigDecimal.ZERO) {
                                "+${Formatters.currency(debit)}"
                            } else {
                                "-${Formatters.currency(credit)}"
                            }
                            Text(deltaText, fontWeight = FontWeight.SemiBold)
                            Text(
                                Formatters.currency(e.runningBalance),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun SummaryMetric(label: String, value: String) {
    Column {
        Text(label, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(value, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.SemiBold)
    }
}

@Composable
private fun AssignmentDetailDialog(
    assignment: WasooliAssignmentDto,
    currentUserId: String?,
    isLoading: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    canManage: Boolean,
    onDismiss: () -> Unit,
    onDismissError: () -> Unit,
    onRecordCollection: () -> Unit,
    onEdit: () -> Unit,
    onMarkCompleted: () -> Unit,
    onCancel: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier.fillMaxWidth(0.95f),
        title = { Text(assignment.customerName.orEmpty()) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Wasooli / Assignment Detail")
                }
                Text("${stringResource(R.string.wasooli_status_label)}: ${assignmentStatusLabel(assignment.status)}")
                if (!assignment.customerPhone.isNullOrBlank()) {
                    Text("${stringResource(R.string.wasooli_phone_label)}: ${assignment.customerPhone}")
                }
                if (!assignment.customerAddress.isNullOrBlank()) {
                    Text("${stringResource(R.string.wasooli_address_label)}: ${assignment.customerAddress}")
                }
                Text("${stringResource(R.string.wasooli_outstanding_label)}: ${Formatters.currency(assignment.consolidatedOutstandingBalance)}")
                if (assignment.branchOutstandingBalance != null) {
                    Text("${stringResource(R.string.wasooli_branch_outstanding_label)}: ${Formatters.currency(assignment.branchOutstandingBalance)}")
                }
                if (assignment.targetAmount != null) {
                    Text("${stringResource(R.string.wasooli_target_progress_label)}: ${Formatters.currency(assignment.collectedAgainstAssignment)} / ${Formatters.currency(assignment.targetAmount)}")
                }
                if (!assignment.dueDate.isNullOrBlank()) {
                    Text(stringResource(R.string.wasooli_due_label, assignment.dueDate))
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
                    CircularProgressIndicator(modifier = Modifier.size(20.dp))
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
                                    Text("${p.paymentDate.orEmpty()} • ${paymentModeLabel(p.paymentMode)}", style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.Medium)
                                    Text(
                                        listOfNotNull(p.branchName, formatWasooliTimestamp(p.createdAt)).joinToString(" • "),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                                Text(Formatters.currency(p.amount), style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.SemiBold)
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {
            if (assignment.status == WasooliAssignmentStatuses.ACTIVE && assignment.workerUserId == currentUserId) {
                Button(onClick = onRecordCollection) {
                    Text(stringResource(R.string.wasooli_action_collect))
                }
            } else {
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
            }
        },
        dismissButton = {
            Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                if (canManage && assignment.status == WasooliAssignmentStatuses.ACTIVE) {
                    TextButton(onClick = onEdit) { Text(stringResource(R.string.action_edit)) }
                    TextButton(onClick = onMarkCompleted) { Text(stringResource(R.string.wasooli_action_complete)) }
                    TextButton(onClick = onCancel) { Text(stringResource(R.string.action_cancel)) }
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
            }
        },
    )
}

@Composable
private fun CreateAssignmentDialog(
    draft: CreateAssignmentDraft,
    state: WasooliUiState,
    onUpdate: ((CreateAssignmentDraft) -> CreateAssignmentDraft) -> Unit,
    onSyncCustomers: () -> Unit,
    onRetryWorkers: () -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.wasooli_dialog_assign_title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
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
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.dueDateText,
                    onValueChange = { v -> onUpdate { it.copy(dueDateText = v) } },
                    enabled = !draft.isLockedForRetry,
                    label = { Text(stringResource(R.string.wasooli_field_due_date)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                    enabled = !draft.isLockedForRetry,
                    label = { Text(stringResource(R.string.wasooli_field_notes)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !state.isSubmitting) {
                Text(
                    if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                    else stringResource(R.string.wasooli_action_assign),
                )
            }
        },
        dismissButton = {
            Row {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
            }
        },
    )
}

@Composable
private fun EditAssignmentDialog(
    draft: EditAssignmentDraft,
    isSubmitting: Boolean,
    onUpdate: ((EditAssignmentDraft) -> EditAssignmentDraft) -> Unit,
    onDismiss: () -> Unit,
    onSave: () -> Unit,
    onSaveAndComplete: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("${stringResource(R.string.action_edit)} • ${draft.customerName}") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                if (draft.lastError != null) {
                    ApiErrorBanner(error = draft.lastError, screenContext = "Wasooli / Edit Assignment")
                }
                OutlinedTextField(
                    value = draft.targetAmountText,
                    onValueChange = { v -> onUpdate { it.copy(targetAmountText = v) } },
                    label = { Text(stringResource(R.string.wasooli_field_target_amount)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.dueDateText,
                    onValueChange = { v -> onUpdate { it.copy(dueDateText = v) } },
                    label = { Text(stringResource(R.string.wasooli_field_due_date)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                    label = { Text(stringResource(R.string.wasooli_field_notes)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSave, enabled = !isSubmitting) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            Row {
                TextButton(onClick = onSaveAndComplete, enabled = !isSubmitting) {
                    Text(stringResource(R.string.wasooli_action_complete))
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
            }
        },
    )
}

@Composable
private fun CancelAssignmentDialog(
    draft: CancelAssignmentDraft,
    isSubmitting: Boolean,
    onUpdateReason: (String) -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("${stringResource(R.string.wasooli_dialog_cancel_title)} • ${draft.customerName}") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                if (draft.lastError != null) {
                    ApiErrorBanner(error = draft.lastError, screenContext = "Wasooli / Cancel Assignment")
                }
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = onUpdateReason,
                    label = { Text(stringResource(R.string.wasooli_field_reason_optional)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(stringResource(R.string.wasooli_action_cancel_assignment))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
        },
    )
}

@Composable
private fun RecordCollectionDialog(
    draft: RecordCollectionDraft,
    state: WasooliUiState,
    onUpdate: ((RecordCollectionDraft) -> RecordCollectionDraft) -> Unit,
    onSyncCustomers: () -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.wasooli_dialog_collect_title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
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
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                    enabled = !draft.isLockedForRetry,
                    label = { Text(stringResource(R.string.wasooli_field_notes)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !state.isSubmitting) {
                Text(
                    if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                    else stringResource(R.string.wasooli_action_collect),
                )
            }
        },
        dismissButton = {
            Row {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
            }
        },
    )
}

@Composable
private fun DirectOwnerCollectionDialog(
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
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.wasooli_dialog_direct_entry_title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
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
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                    enabled = !draft.isLockedForRetry,
                    label = { Text(stringResource(R.string.wasooli_field_notes)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !state.isSubmitting) {
                Text(
                    if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                    else stringResource(R.string.action_save),
                )
            }
        },
        dismissButton = {
            Row {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
            }
        },
    )
}

@Composable
private fun SubmitDepositDialog(
    draft: SubmitDepositDraft,
    state: WasooliUiState,
    onUpdate: ((SubmitDepositDraft) -> SubmitDepositDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.wasooli_dialog_submit_deposit_title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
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
                    CircularProgressIndicator(modifier = Modifier.size(20.dp))
                } else if (state.submitDepositLedgerError != null && matchingDepositLedger == null) {
                    ApiErrorBanner(error = state.submitDepositLedgerError, screenContext = "Wasooli / Deposit Ledger")
                } else if (matchingDepositLedger != null) {
                    Text(
                        "${stringResource(R.string.wasooli_metric_available)}: ${Formatters.currency(matchingDepositLedger.availableToDeposit)}",
                        style = MaterialTheme.typography.bodyMedium,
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
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                    enabled = !draft.isLockedForRetry,
                    label = { Text(stringResource(R.string.wasooli_field_notes)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !state.isSubmitting) {
                Text(
                    if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                    else stringResource(R.string.wasooli_action_submit_deposit),
                )
            }
        },
        dismissButton = {
            Row {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
            }
        },
    )
}

@Composable
private fun VerifyDepositDialog(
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
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("${stringResource(R.string.wasooli_action_verify)} • ${draft.workerDisplayName}") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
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
                Text("${stringResource(R.string.wasooli_declared_label)}: ${Formatters.currency(draft.declaredAmount)}")
                OutlinedTextField(
                    value = draft.verifiedAmountText,
                    onValueChange = { v -> onUpdate { it.copy(verifiedAmountText = v) } },
                    enabled = !draft.isLockedForRetry,
                    label = { Text(stringResource(R.string.wasooli_field_verified_amount)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (shortfall != null && shortfall > BigDecimal.ZERO) {
                    Text(
                        text = stringResource(R.string.wasooli_shortfall_preview, Formatters.currency(shortfall)),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                    enabled = !draft.isLockedForRetry,
                    label = { Text(stringResource(R.string.wasooli_field_notes)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(
                    if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                    else stringResource(R.string.wasooli_action_verify),
                )
            }
        },
        dismissButton = {
            Row {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
            }
        },
    )
}

@Composable
private fun RejectDepositDialog(
    draft: RejectDepositDraft,
    isSubmitting: Boolean,
    onUpdateReason: (String) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("${stringResource(R.string.wasooli_action_reject)} • ${draft.workerDisplayName}") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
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
                Text("${stringResource(R.string.wasooli_declared_label)}: ${Formatters.currency(draft.declaredAmount)}")
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = onUpdateReason,
                    enabled = !draft.isLockedForRetry,
                    label = { Text(stringResource(R.string.wasooli_field_reason_required)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(
                    if (draft.isLockedForRetry) stringResource(R.string.action_retry)
                    else stringResource(R.string.wasooli_action_reject),
                )
            }
        },
        dismissButton = {
            Row {
                if (draft.isLockedForRetry) {
                    TextButton(onClick = onDiscardRetry) { Text(stringResource(R.string.wasooli_action_discard)) }
                }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
            }
        },
    )
}
