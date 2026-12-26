package com.muhaasib.app.ui.wasooli

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.PrimaryScrollableTabRow
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.WasooliAssignmentDto
import com.muhaasib.app.api.generated.models.WasooliDepositDto
import com.muhaasib.app.data.repository.WasooliAssignmentStatuses
import com.muhaasib.app.data.repository.WasooliCollectionSources
import com.muhaasib.app.data.repository.WasooliDepositStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens

@Composable
internal fun assignmentStatusLabel(status: String?): String = when (status) {
    WasooliAssignmentStatuses.ACTIVE -> stringResource(R.string.wasooli_status_active)
    WasooliAssignmentStatuses.COMPLETED -> stringResource(R.string.wasooli_status_completed)
    WasooliAssignmentStatuses.CANCELLED -> stringResource(R.string.wasooli_status_cancelled)
    else -> status.orEmpty()
}

internal fun assignmentStatusTone(status: String?): StatusTone = when (status) {
    WasooliAssignmentStatuses.ACTIVE -> StatusTone.INFO
    WasooliAssignmentStatuses.COMPLETED -> StatusTone.SUCCESS
    WasooliAssignmentStatuses.CANCELLED -> StatusTone.NEUTRAL
    else -> StatusTone.NEUTRAL
}

@Composable
internal fun depositStatusLabel(status: String?): String = when (status) {
    WasooliDepositStatuses.PENDING_VERIFICATION -> stringResource(R.string.wasooli_status_pending_verification)
    WasooliDepositStatuses.VERIFIED -> stringResource(R.string.wasooli_status_verified)
    WasooliDepositStatuses.REJECTED -> stringResource(R.string.wasooli_status_rejected)
    else -> status.orEmpty()
}

internal fun depositStatusTone(status: String?): StatusTone = when (status) {
    WasooliDepositStatuses.VERIFIED -> StatusTone.SUCCESS
    WasooliDepositStatuses.PENDING_VERIFICATION -> StatusTone.WARNING
    WasooliDepositStatuses.REJECTED -> StatusTone.ERROR
    else -> StatusTone.NEUTRAL
}

@Composable
internal fun collectionSourceLabel(source: String?): String = when (source) {
    WasooliCollectionSources.WORKER_DECLARED -> stringResource(R.string.wasooli_source_worker_declared)
    WasooliCollectionSources.OWNER_DIRECT_ENTRY -> stringResource(R.string.wasooli_source_owner_direct)
    else -> source.orEmpty()
}

@Composable
internal fun paymentModeLabel(mode: String?): String = when (mode?.lowercase()) {
    "cash" -> stringResource(R.string.wasooli_payment_mode_cash)
    "upi" -> stringResource(R.string.wasooli_payment_mode_upi)
    "debitcard" -> stringResource(R.string.wasooli_payment_mode_debit_card)
    "creditcard" -> stringResource(R.string.wasooli_payment_mode_credit_card)
    "card" -> stringResource(R.string.wasooli_payment_mode_card)
    "savingsredemption" -> stringResource(R.string.wasooli_payment_mode_savings)
    else -> mode.orEmpty()
}

@Composable
internal fun <T> PickerDropdownField(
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
            shape = MaterialTheme.shapes.medium,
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
            EmptyState(
                illustrationRes = R.drawable.ic_empty_inbox,
                title = stringResource(R.string.wasooli_no_permission),
                message = stringResource(R.string.wasooli_report_disclaimer_fallback),
            )
        }
        return
    }

    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

    // Single root FAB per tab instead of cramped inline + Assign buttons
    val fabSpec = when (state.activeTab) {
        WasooliTab.ASSIGNMENTS -> if (state.canManage) {
            RootFabSpec(
                icon = Icons.Default.Add,
                contentDescription = stringResource(R.string.wasooli_action_assign),
                onClick = onOpenCreateAssignment,
            )
        } else null
        WasooliTab.COLLECTIONS -> RootFabSpec(
            icon = Icons.Default.Add,
            contentDescription = stringResource(R.string.wasooli_action_record_collection),
            onClick = { onOpenRecordCollection(null) },
        )
        WasooliTab.DEPOSITS -> RootFabSpec(
            icon = Icons.Default.Add,
            contentDescription = stringResource(R.string.wasooli_action_submit_deposit),
            onClick = onOpenSubmitDeposit,
        )
        WasooliTab.CASH_AND_REPORT -> null
    }

    ScreenFabContainer(
        modifier = modifier.fillMaxSize(),
        fabSpec = fabSpec,
    ) {
        Column(modifier = Modifier.fillMaxSize()) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 6.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    modifier = Modifier.weight(1f),
                ) {
                    val roleLabel = when {
                        state.isOwner -> stringResource(R.string.wasooli_role_owner)
                        state.canManage -> stringResource(R.string.wasooli_role_manager)
                        else -> stringResource(R.string.wasooli_role_worker)
                    }
                    StatusPill(text = roleLabel, tone = StatusTone.PRIMARY)
                    if (state.canViewAllBranches && state.activeBranchName != null) {
                        FilterChip(
                            selected = state.branchScoped,
                            onClick = { onSetBranchScoped(!state.branchScoped) },
                            shape = MuhaasibShapeTokens.Pill,
                            label = {
                                Text(
                                    text = if (state.branchScoped) {
                                        state.activeBranchName
                                    } else {
                                        stringResource(R.string.wasooli_all_branches)
                                    },
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            },
                        )
                    }
                }
                IconButton(onClick = onRefreshAll, modifier = Modifier.size(48.dp)) {
                    if (state.isLoadingAssignments || state.isLoadingCollections || state.isLoadingDeposits) {
                        MuhaasibLoadingIndicator(size = 20.dp)
                    } else {
                        Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }
            }

            if (state.canManage && state.workers.isNotEmpty()) {
                LazyRow(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 16.dp, vertical = 2.dp),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    item {
                        FilterChip(
                            selected = state.selectedWorkerFilterId == null,
                            shape = MuhaasibShapeTokens.Pill,
                            onClick = { onSetWorkerFilter(null) },
                            label = { Text(stringResource(R.string.wasooli_all_workers), maxLines = 1, softWrap = false) },
                        )
                    }
                    items(state.workers, key = { it.id.orEmpty() }) { worker ->
                        val wId = worker.id ?: return@items
                        FilterChip(
                            selected = state.selectedWorkerFilterId == wId,
                            shape = MuhaasibShapeTokens.Pill,
                            onClick = { onSetWorkerFilter(wId) },
                            label = {
                                Text(
                                    worker.displayName.orEmpty().ifBlank { wId.take(8) },
                                    maxLines = 1,
                                    softWrap = false,
                                )
                            },
                        )
                    }
                }
            }

            if (state.actionError != null) {
                ApiErrorBanner(
                    error = state.actionError,
                    onDismiss = onDismissActionError,
                    screenContext = "Wasooli",
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
                )
            }

            if (state.canManage && state.workersError != null) {
                ApiErrorBanner(
                    error = state.workersError,
                    onDismiss = onDismissWorkersError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRetryWorkers,
                    screenContext = "Wasooli / Workers",
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
                )
            }

            PrimaryScrollableTabRow(
                selectedTabIndex = state.activeTab.ordinal,
                edgePadding = 12.dp,
            ) {
                Tab(
                    selected = state.activeTab == WasooliTab.ASSIGNMENTS,
                    onClick = { onSelectTab(WasooliTab.ASSIGNMENTS) },
                    text = { Text(stringResource(R.string.wasooli_tab_assignments), maxLines = 1, softWrap = false) },
                )
                Tab(
                    selected = state.activeTab == WasooliTab.COLLECTIONS,
                    onClick = { onSelectTab(WasooliTab.COLLECTIONS) },
                    text = { Text(stringResource(R.string.wasooli_tab_collections), maxLines = 1, softWrap = false) },
                )
                Tab(
                    selected = state.activeTab == WasooliTab.DEPOSITS,
                    onClick = { onSelectTab(WasooliTab.DEPOSITS) },
                    text = { Text(stringResource(R.string.wasooli_tab_deposits), maxLines = 1, softWrap = false) },
                )
                Tab(
                    selected = state.activeTab == WasooliTab.CASH_AND_REPORT,
                    onClick = { onSelectTab(WasooliTab.CASH_AND_REPORT) },
                    text = { Text(stringResource(R.string.wasooli_tab_cash_report), maxLines = 1, softWrap = false) },
                )
            }

            when (state.activeTab) {
                WasooliTab.ASSIGNMENTS -> AssignmentsTabContent(
                    state = state,
                    locale = activeLocale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
                    onSetStatusFilter = onSetAssignmentStatusFilter,
                    onLoadMore = onLoadMoreAssignments,
                    onOpenDetail = onOpenAssignmentDetail,
                    onOpenEdit = onOpenEditAssignment,
                    onMarkCompleted = onMarkAssignmentCompleted,
                    onOpenCancel = onOpenCancelAssignment,
                    onOpenRecordCollection = onOpenRecordCollection,
                    onDismissError = onDismissAssignmentsError,
                )

                WasooliTab.COLLECTIONS -> CollectionsTabContent(
                    state = state,
                    locale = activeLocale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
                    onSetSourceFilter = onSetCollectionSourceFilter,
                    onLoadMore = onLoadMoreCollections,
                    onOpenDirectOwnerCollection = onOpenDirectOwnerCollection,
                    onDismissError = onDismissCollectionsError,
                )

                WasooliTab.DEPOSITS -> DepositsTabContent(
                    state = state,
                    locale = activeLocale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
                    onSetStatusFilter = onSetDepositStatusFilter,
                    onLoadMore = onLoadMoreDeposits,
                    onOpenVerifyDeposit = onOpenVerifyDeposit,
                    onOpenRejectDeposit = onOpenRejectDeposit,
                    onDismissError = onDismissDepositsError,
                )

                WasooliTab.CASH_AND_REPORT -> CashAndReportTabContent(
                    state = state,
                    locale = activeLocale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
                    onSetLedgerWorker = onSetLedgerWorker,
                    onOpenSubmitDeposit = onOpenSubmitDeposit,
                    onDismissLedgerError = onDismissLedgerError,
                    onDismissReportError = onDismissReportError,
                )
            }
        }
    }

    state.selectedAssignment?.let { assignment ->
        AssignmentDetailSheet(
            assignment = assignment,
            locale = activeLocale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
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

    state.createAssignmentDraft?.let { draft ->
        CreateAssignmentSheet(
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

    state.editAssignmentDraft?.let { draft ->
        EditAssignmentSheet(
            draft = draft,
            isSubmitting = state.isSubmitting,
            onUpdate = onUpdateEditAssignmentDraft,
            onDismiss = onDismissEditAssignment,
            onSave = { onSubmitEditAssignment(false) },
            onSaveAndComplete = { onSubmitEditAssignment(true) },
        )
    }

    state.cancelAssignmentDraft?.let { draft ->
        CancelAssignmentSheet(
            draft = draft,
            isSubmitting = state.isSubmitting,
            onUpdateReason = onUpdateCancelAssignmentReason,
            onDismiss = onDismissCancelAssignment,
            onSubmit = onSubmitCancelAssignment,
        )
    }

    state.recordCollectionDraft?.let { draft ->
        RecordCollectionSheet(
            draft = draft,
            state = state,
            onUpdate = onUpdateRecordCollectionDraft,
            onSyncCustomers = onSyncCustomers,
            onDismiss = onDismissRecordCollection,
            onDiscardRetry = onDiscardRecordCollectionRetry,
            onSubmit = onSubmitRecordCollection,
        )
    }

    state.directOwnerCollectionDraft?.let { draft ->
        DirectOwnerCollectionSheet(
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

    state.submitDepositDraft?.let { draft ->
        SubmitDepositSheet(
            draft = draft,
            state = state,
            onUpdate = onUpdateSubmitDepositDraft,
            onDismiss = onDismissSubmitDeposit,
            onDiscardRetry = onDiscardSubmitDepositRetry,
            onSubmit = onSubmitDeposit,
        )
    }

    state.verifyDepositDraft?.let { draft ->
        VerifyDepositSheet(
            draft = draft,
            isSubmitting = state.isSubmitting,
            onUpdate = onUpdateVerifyDepositDraft,
            onDismiss = onDismissVerifyDeposit,
            onDiscardRetry = onDiscardVerifyDepositRetry,
            onSubmit = onSubmitVerifyDeposit,
        )
    }

    state.rejectDepositDraft?.let { draft ->
        RejectDepositSheet(
            draft = draft,
            isSubmitting = state.isSubmitting,
            onUpdateReason = onUpdateRejectDepositReason,
            onDismiss = onDismissRejectDeposit,
            onDiscardRetry = onDiscardRejectDepositRetry,
            onSubmit = onSubmitRejectDeposit,
        )
    }
}
