package com.muhaasib.app.ui.employeeadvances

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenu
import androidx.compose.material3.ExposedDropdownMenuAnchorType
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FloatingActionButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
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
import com.muhaasib.app.api.generated.models.EmployeeAdvanceDetailDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceLedgerEntryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.EmployeeAdvanceLedgerEntryTypes
import com.muhaasib.app.data.repository.EmployeeAdvanceStatuses
import com.muhaasib.app.data.repository.EmployeeAdvanceTypes
import com.muhaasib.app.data.repository.ExpenseDto
import com.muhaasib.app.data.repository.ExpensePaymentModes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import java.math.BigDecimal
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter

private val advanceDateTimeFormatter: DateTimeFormatter = DateTimeFormatter.ofPattern("dd MMM yyyy, HH:mm")

private fun formatAdvanceTimestamp(value: OffsetDateTime?): String =
    value?.atZoneSameInstant(ZoneId.systemDefault())?.format(advanceDateTimeFormatter) ?: "—"

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun EmployeeAdvancesScreen(
    state: EmployeeAdvancesUiState,
    onSelectTab: (EmployeeAdvancesTab) -> Unit,
    onRefreshAll: () -> Unit,
    onSetBranchScoped: (Boolean) -> Unit,
    onSetEmployeeFilter: (String?) -> Unit,
    onFilterByEmployeeAndShowAdvances: (String) -> Unit,
    onSetTypeFilter: (String?) -> Unit,
    onSetStatusFilter: (String?) -> Unit,
    onClearFilters: () -> Unit = {},
    onLoadMore: () -> Unit,
    onRetryWorkers: () -> Unit,
    onRetryAccounts: () -> Unit = {},
    onRetryExpenses: () -> Unit = {},
    onOpenAdvanceDetail: (String) -> Unit,
    onCloseAdvanceDetail: () -> Unit,
    onReloadDetail: (String) -> Unit,
    onOpenCreateDialog: () -> Unit,
    onUpdateCreateDraft: ((CreateAdvanceDraft) -> CreateAdvanceDraft) -> Unit,
    onDismissCreateDialog: () -> Unit,
    onDiscardCreateRetry: () -> Unit,
    onSubmitCreateAdvance: () -> Unit,
    onOpenDisburseDialog: (EmployeeAdvanceDto) -> Unit,
    onUpdateDisburseDraft: ((DisburseAdvanceDraft) -> DisburseAdvanceDraft) -> Unit,
    onDismissDisburseDialog: () -> Unit,
    onDiscardDisburseRetry: () -> Unit,
    onSubmitDisburseAdvance: () -> Unit,
    onOpenRepaymentDialog: (EmployeeAdvanceDto) -> Unit,
    onUpdateRepaymentDraft: ((RecordRepaymentDraft) -> RecordRepaymentDraft) -> Unit,
    onDismissRepaymentDialog: () -> Unit,
    onDiscardRepaymentRetry: () -> Unit,
    onSubmitRepayment: () -> Unit,
    onOpenReverseEntryDialog: (EmployeeAdvanceDto, EmployeeAdvanceLedgerEntryDto) -> Unit,
    onUpdateReverseDraft: ((ReverseEntryDraft) -> ReverseEntryDraft) -> Unit,
    onDismissReverseDialog: () -> Unit,
    onDiscardReverseRetry: () -> Unit,
    onSubmitReverseEntry: () -> Unit,
    onOpenCancelDialog: (EmployeeAdvanceDto) -> Unit,
    onUpdateCancelDraft: ((CancelAdvanceDraft) -> CancelAdvanceDraft) -> Unit,
    onDismissCancelDialog: () -> Unit,
    onDiscardCancelRetry: () -> Unit,
    onSubmitCancelAdvance: () -> Unit,
    onDismissListError: () -> Unit,
    onDismissWorkersError: () -> Unit,
    onDismissAccountsError: () -> Unit = {},
    onDismissExpensesError: () -> Unit = {},
    onDismissDetailError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    if (!state.isOwner) {
        OwnerOnlyAdvancesFallback(modifier = modifier)
        return
    }

    val fabCreateAdvanceLabel = stringResource(R.string.advances_create_button)
    ScreenFabContainer(
        modifier = modifier.fillMaxSize(),
        fabSpec = RootFabSpec(
            icon = Icons.Default.Add,
            contentDescription = fabCreateAdvanceLabel,
            onClick = onOpenCreateDialog,
        ),
    ) {
        Column(
            modifier = Modifier.fillMaxSize(),
        ) {
            ReceivableAccountingBanner(
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp),
            )

            TabRow(selectedTabIndex = state.selectedTab.ordinal) {
                Tab(
                    selected = state.selectedTab == EmployeeAdvancesTab.ADVANCES,
                    onClick = { onSelectTab(EmployeeAdvancesTab.ADVANCES) },
                    text = { Text(stringResource(R.string.advances_tab_list)) },
                )
                Tab(
                    selected = state.selectedTab == EmployeeAdvancesTab.BY_EMPLOYEE,
                    onClick = { onSelectTab(EmployeeAdvancesTab.BY_EMPLOYEE) },
                    text = { Text(stringResource(R.string.advances_tab_by_employee)) },
                )
            }

            state.actionError?.let { err ->
                ApiErrorBanner(
                    error = err,
                    onDismiss = onDismissActionError,
                    screenContext = "Employee Advances",
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
                )
            }

            state.workersError?.let { err ->
                ApiErrorBanner(
                    error = err,
                    onDismiss = onDismissWorkersError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRetryWorkers,
                    screenContext = "Employee Advances / Employees",
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
                )
            }

            state.listError?.let { err ->
                ApiErrorBanner(
                    error = err,
                    onDismiss = onDismissListError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefreshAll,
                    screenContext = "Employee Advances / List",
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
                )
            }

            when (state.selectedTab) {
                EmployeeAdvancesTab.ADVANCES -> AdvancesListPane(
                    state = state,
                    onRefresh = onRefreshAll,
                    onSetBranchScoped = onSetBranchScoped,
                    onSetEmployeeFilter = onSetEmployeeFilter,
                    onSetTypeFilter = onSetTypeFilter,
                    onSetStatusFilter = onSetStatusFilter,
                    onLoadMore = onLoadMore,
                    onOpenAdvanceDetail = onOpenAdvanceDetail,
                )
                EmployeeAdvancesTab.BY_EMPLOYEE -> EmployeeSummariesPane(
                    state = state,
                    onRefresh = onRefreshAll,
                    onClearFilters = onClearFilters,
                    onLoadMore = onLoadMore,
                    onSelectEmployee = onFilterByEmployeeAndShowAdvances,
                )
            }
        }
    }

    // Detail & Ledger History Dialog
    val detailAdvanceId = state.selectedAdvanceId
    if (detailAdvanceId != null) {
        AdvanceDetailDialog(
            advanceId = detailAdvanceId,
            detail = state.selectedDetail,
            isLoading = state.isLoadingDetail,
            error = state.detailError,
            onDismiss = onCloseAdvanceDetail,
            onReload = { onReloadDetail(detailAdvanceId) },
            onDismissError = onDismissDetailError,
            onDisburse = onOpenDisburseDialog,
            onRecordRepayment = onOpenRepaymentDialog,
            onCancel = onOpenCancelDialog,
            onReverseEntry = onOpenReverseEntryDialog,
        )
    }

    // Action Dialogs
    state.createDraft?.let { draft ->
        CreateAdvanceDialog(
            draft = draft,
            activeBranchId = state.activeBranchId,
            workers = state.workers,
            branches = state.branches,
            isSubmitting = state.isSubmittingAction,
            onUpdateDraft = onUpdateCreateDraft,
            onDismiss = onDismissCreateDialog,
            onDiscardRetry = onDiscardCreateRetry,
            onSubmit = onSubmitCreateAdvance,
        )
    }

    state.disburseDraft?.let { draft ->
        DisburseAdvanceDialog(
            draft = draft,
            branches = state.branches,
            paymentAccounts = state.paymentAccounts,
            accountsError = state.accountsError,
            onRetryAccounts = onRetryAccounts,
            onDismissAccountsError = onDismissAccountsError,
            isSubmitting = state.isSubmittingAction,
            onUpdateDraft = onUpdateDisburseDraft,
            onDismiss = onDismissDisburseDialog,
            onDiscardRetry = onDiscardDisburseRetry,
            onSubmit = onSubmitDisburseAdvance,
        )
    }

    state.repaymentDraft?.let { draft ->
        RecordRepaymentDialog(
            draft = draft,
            branches = state.branches,
            paymentAccounts = state.paymentAccounts,
            accountsError = state.accountsError,
            onRetryAccounts = onRetryAccounts,
            onDismissAccountsError = onDismissAccountsError,
            recentExpenses = state.recentExpenses,
            expensesError = state.expensesError,
            onRetryExpenses = onRetryExpenses,
            onDismissExpensesError = onDismissExpensesError,
            isSubmitting = state.isSubmittingAction,
            onUpdateDraft = onUpdateRepaymentDraft,
            onDismiss = onDismissRepaymentDialog,
            onDiscardRetry = onDiscardRepaymentRetry,
            onSubmit = onSubmitRepayment,
        )
    }

    state.reverseDraft?.let { draft ->
        ReverseEntryDialog(
            draft = draft,
            isSubmitting = state.isSubmittingAction,
            onUpdateDraft = onUpdateReverseDraft,
            onDismiss = onDismissReverseDialog,
            onDiscardRetry = onDiscardReverseRetry,
            onSubmit = onSubmitReverseEntry,
        )
    }

    state.cancelDraft?.let { draft ->
        CancelAdvanceDialog(
            draft = draft,
            isSubmitting = state.isSubmittingAction,
            onUpdateDraft = onUpdateCancelDraft,
            onDismiss = onDismissCancelDialog,
            onDiscardRetry = onDiscardCancelRetry,
            onSubmit = onSubmitCancelAdvance,
        )
    }
}

@Composable
private fun OwnerOnlyAdvancesFallback(modifier: Modifier = Modifier) {
    Box(
        modifier = modifier
            .fillMaxSize()
            .padding(24.dp),
        contentAlignment = Alignment.Center,
    ) {
        Card(
            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
        ) {
            Column(
                modifier = Modifier.padding(20.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Icon(
                    imageVector = Icons.Default.Lock,
                    contentDescription = null,
                    tint = MaterialTheme.colorScheme.primary,
                )
                Text(
                    text = stringResource(R.string.advances_owner_only_title),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.SemiBold,
                )
                Text(
                    text = stringResource(R.string.advances_owner_only_message),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}

@Composable
private fun ReceivableAccountingBanner(modifier: Modifier = Modifier) {
    Card(
        modifier = modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Icon(
                imageVector = Icons.Default.Info,
                contentDescription = null,
                tint = MaterialTheme.colorScheme.onSecondaryContainer,
            )
            Text(
                text = stringResource(R.string.advances_receivable_notice),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSecondaryContainer,
            )
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AdvancesListPane(
    state: EmployeeAdvancesUiState,
    onRefresh: () -> Unit,
    onSetBranchScoped: (Boolean) -> Unit,
    onSetEmployeeFilter: (String?) -> Unit,
    onSetTypeFilter: (String?) -> Unit,
    onSetStatusFilter: (String?) -> Unit,
    onLoadMore: () -> Unit,
    onOpenAdvanceDetail: (String) -> Unit,
) {
    val inactiveFmt = stringResource(R.string.advances_employee_inactive_format)
    val employeeFilterOptions = remember(state.workers, state.advances, inactiveFmt) {
        val map = linkedMapOf<String, String>()
        state.workers.forEach { w ->
            val id = w.id?.takeIf { it.isNotBlank() } ?: return@forEach
            val baseName = w.displayName?.takeIf { it.isNotBlank() } ?: id
            map[id] = if (w.isActive == false) String.format(inactiveFmt, baseName) else baseName
        }
        state.advances.forEach { adv ->
            val id = adv.employeeUserId?.takeIf { it.isNotBlank() } ?: return@forEach
            if (id !in map) {
                map[id] = adv.employeeName?.takeIf { it.isNotBlank() } ?: id
            }
        }
        map.entries.map { it.key to it.value }
    }

    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        item {
            Spacer(Modifier.height(4.dp))
            AdvancesSummaryCard(
                totals = state.totals,
                loadedCount = state.advances.size,
                totalCount = state.totalCount,
                hasMore = state.hasMoreAdvances,
                onRefresh = onRefresh,
                isRefreshing = state.isLoadingList,
            )
        }

        item {
            Card(
                modifier = Modifier.fillMaxWidth(),
                colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
            ) {
                Column(
                    modifier = Modifier.padding(10.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    EmployeePickerDropdown(
                        label = stringResource(R.string.advances_filter_employee_label),
                        selectedId = state.employeeFilterId,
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
                            selected = state.branchScoped,
                            onClick = { onSetBranchScoped(true) },
                            label = { Text(stringResource(R.string.advances_filter_active_shop)) },
                        )
                        FilterChip(
                            selected = !state.branchScoped,
                            onClick = { onSetBranchScoped(false) },
                            label = { Text(stringResource(R.string.advances_filter_all_shops)) },
                        )
                    }

                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        FilterChip(
                            selected = state.typeFilter == null,
                            onClick = { onSetTypeFilter(null) },
                            label = { Text(stringResource(R.string.advances_filter_all_types)) },
                        )
                        EmployeeAdvanceTypes.all.forEach { type ->
                            FilterChip(
                                selected = state.typeFilter == type,
                                onClick = { onSetTypeFilter(if (state.typeFilter == type) null else type) },
                                label = { Text(advanceTypeLabel(type)) },
                            )
                        }
                    }

                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        FilterChip(
                            selected = state.statusFilter == null,
                            onClick = { onSetStatusFilter(null) },
                            label = { Text(stringResource(R.string.advances_filter_all_statuses)) },
                        )
                        EmployeeAdvanceStatuses.all.forEach { status ->
                            FilterChip(
                                selected = state.statusFilter == status,
                                onClick = { onSetStatusFilter(if (state.statusFilter == status) null else status) },
                                label = { Text(advanceStatusLabel(status)) },
                            )
                        }
                    }
                }
            }
        }

        if (state.isLoadingList && state.advances.isEmpty()) {
            item {
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(32.dp),
                    contentAlignment = Alignment.Center,
                ) {
                    CircularProgressIndicator()
                }
            }
        } else if (state.advances.isEmpty()) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Text(
                        text = stringResource(R.string.advances_empty_message),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        modifier = Modifier.padding(16.dp),
                    )
                }
            }
        } else {
            items(state.advances, key = { it.id ?: it.hashCode().toString() }) { advance ->
                AdvanceListCard(
                    advance = advance,
                    onClick = { advance.id?.let(onOpenAdvanceDetail) },
                )
            }
        }

        if (state.hasMoreAdvances) {
            item {
                OutlinedButton(
                    onClick = onLoadMore,
                    enabled = !state.isLoadingMore && !state.isLoadingList,
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(vertical = 8.dp),
                ) {
                    Text(
                        text = if (state.isLoadingMore) {
                            stringResource(R.string.advances_loading)
                        } else {
                            stringResource(R.string.advances_load_more, state.advances.size, state.totalCount)
                        },
                    )
                }
            }
        }

        item { Spacer(Modifier.height(72.dp)) }
    }
}

@Composable
private fun AdvancesSummaryCard(
    totals: EmployeeAdvancesTotals,
    loadedCount: Int,
    totalCount: Int,
    hasMore: Boolean,
    onRefresh: () -> Unit,
    isRefreshing: Boolean,
) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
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
                Text(
                    text = stringResource(R.string.advances_summary_title),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                )
                IconButton(onClick = onRefresh, enabled = !isRefreshing) {
                    Icon(
                        imageVector = Icons.Default.Refresh,
                        contentDescription = stringResource(R.string.action_refresh),
                    )
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                SummaryFigure(
                    label = stringResource(R.string.advances_total_outstanding),
                    value = Formatters.currency(totals.totalOutstanding),
                    emphasize = true,
                )
                SummaryFigure(
                    label = stringResource(R.string.advances_total_awaiting),
                    value = Formatters.currency(totals.totalAwaitingDisbursement),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                SummaryFigure(
                    label = stringResource(R.string.advances_total_disbursed),
                    value = Formatters.currency(totals.totalDisbursed),
                )
                SummaryFigure(
                    label = stringResource(R.string.advances_total_recovered),
                    value = Formatters.currency(totals.totalRepaid + totals.totalSalaryDeducted),
                )
            }
            if (hasMore) {
                Text(
                    text = stringResource(R.string.advances_partial_totals_note, loadedCount, totalCount),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}

@Composable
private fun SummaryFigure(
    label: String,
    value: String,
    emphasize: Boolean = false,
) {
    Column {
        Text(
            text = label,
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Text(
            text = value,
            style = if (emphasize) MaterialTheme.typography.titleMedium else MaterialTheme.typography.bodyMedium,
            fontWeight = if (emphasize) FontWeight.Bold else FontWeight.SemiBold,
            color = if (emphasize) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurface,
        )
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AdvanceListCard(
    advance: EmployeeAdvanceDto,
    onClick: () -> Unit,
) {
    val status = advance.status.orEmpty()
    val recovered = (advance.totalRepaid ?: BigDecimal.ZERO) + (advance.totalSalaryDeducted ?: BigDecimal.ZERO)

    Card(
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick),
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
                Text(
                    text = advance.employeeName?.takeIf { it.isNotBlank() } ?: advance.employeeUserId.orEmpty(),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.weight(1f),
                )
                Text(
                    text = Formatters.currency(advance.outstandingBalance),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.Bold,
                    color = if ((advance.outstandingBalance ?: BigDecimal.ZERO) > BigDecimal.ZERO) {
                        MaterialTheme.colorScheme.primary
                    } else {
                        MaterialTheme.colorScheme.onSurfaceVariant
                    },
                )
            }

            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalArrangement = Arrangement.spacedBy(4.dp),
            ) {
                AdvanceStatusChip(status = status)
                NonInteractiveLabelBadge(text = advanceTypeLabel(advance.advanceType.orEmpty()))
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(
                    text = listOfNotNull(
                        advance.advanceDate?.takeIf { it.isNotBlank() },
                        advance.branchName?.takeIf { it.isNotBlank() },
                    ).joinToString(" • "),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(
                    text = stringResource(R.string.advances_card_principal, Formatters.currency(advance.principalAmount)),
                    style = MaterialTheme.typography.labelSmall,
                )
                Text(
                    text = stringResource(R.string.advances_card_disbursed, Formatters.currency(advance.totalDisbursed)),
                    style = MaterialTheme.typography.labelSmall,
                )
                Text(
                    text = stringResource(R.string.advances_card_recovered, Formatters.currency(recovered)),
                    style = MaterialTheme.typography.labelSmall,
                )
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun EmployeeSummariesPane(
    state: EmployeeAdvancesUiState,
    onRefresh: () -> Unit,
    onClearFilters: () -> Unit,
    onLoadMore: () -> Unit,
    onSelectEmployee: (String) -> Unit,
) {
    val summaries = state.employeeSummaries
    val activeFilterLabels = buildList {
        if (state.branchScoped) add(stringResource(R.string.advances_filter_active_shop))
        state.employeeFilterId?.let { id ->
            val name = state.workers.firstOrNull { it.id == id }?.displayName?.takeIf { it.isNotBlank() }
                ?: state.advances.firstOrNull { it.employeeUserId == id }?.employeeName?.takeIf { it.isNotBlank() }
                ?: id
            add(name)
        }
        state.typeFilter?.let { add(advanceTypeLabel(it)) }
        state.statusFilter?.let { add(advanceStatusLabel(it)) }
    }
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        item {
            Spacer(Modifier.height(4.dp))
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = stringResource(R.string.advances_by_employee_header, summaries.size),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                )
                IconButton(onClick = onRefresh, enabled = !state.isLoadingList) {
                    Icon(
                        imageVector = Icons.Default.Refresh,
                        contentDescription = stringResource(R.string.action_refresh),
                    )
                }
            }
            if (activeFilterLabels.isNotEmpty()) {
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
                ) {
                    Column(
                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 8.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(
                                text = stringResource(R.string.advances_active_filters_title),
                                style = MaterialTheme.typography.labelMedium,
                                fontWeight = FontWeight.SemiBold,
                                color = MaterialTheme.colorScheme.onSecondaryContainer,
                            )
                            TextButton(onClick = onClearFilters) {
                                Text(stringResource(R.string.advances_clear_filters))
                            }
                        }
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            activeFilterLabels.forEach { label ->
                                NonInteractiveLabelBadge(
                                    text = label,
                                    containerColor = MaterialTheme.colorScheme.surface,
                                    contentColor = MaterialTheme.colorScheme.onSurface,
                                )
                            }
                        }
                    }
                }
            }
            if (state.hasMoreAdvances) {
                Text(
                    text = stringResource(R.string.advances_partial_totals_note, state.advances.size, state.totalCount),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }

        if (state.isLoadingList && summaries.isEmpty()) {
            item {
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(32.dp),
                    contentAlignment = Alignment.Center,
                ) {
                    CircularProgressIndicator()
                }
            }
        } else if (summaries.isEmpty()) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Text(
                        text = stringResource(R.string.advances_empty_message),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        modifier = Modifier.padding(16.dp),
                    )
                }
            }
        } else {
            items(summaries, key = { it.employeeUserId }) { row ->
                Card(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clickable { onSelectEmployee(row.employeeUserId) },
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
                            Text(
                                text = row.employeeName,
                                style = MaterialTheme.typography.titleSmall,
                                fontWeight = FontWeight.SemiBold,
                                modifier = Modifier.weight(1f),
                            )
                            Text(
                                text = Formatters.currency(row.totalOutstanding),
                                style = MaterialTheme.typography.titleMedium,
                                fontWeight = FontWeight.Bold,
                                color = MaterialTheme.colorScheme.primary,
                            )
                        }
                        Text(
                            text = stringResource(
                                R.string.advances_employee_counts,
                                row.approvedCount,
                                row.activeCount,
                                row.settledCount,
                            ),
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Text(
                                text = stringResource(R.string.advances_card_disbursed, Formatters.currency(row.totalDisbursed)),
                                style = MaterialTheme.typography.labelSmall,
                            )
                            Text(
                                text = stringResource(R.string.advances_card_cash_repaid, Formatters.currency(row.totalCashRepaid)),
                                style = MaterialTheme.typography.labelSmall,
                            )
                            Text(
                                text = stringResource(R.string.advances_card_salary_deducted, Formatters.currency(row.totalSalaryDeducted)),
                                style = MaterialTheme.typography.labelSmall,
                            )
                        }
                    }
                }
            }
        }

        if (state.hasMoreAdvances) {
            item {
                OutlinedButton(
                    onClick = onLoadMore,
                    enabled = !state.isLoadingMore && !state.isLoadingList,
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(vertical = 8.dp),
                ) {
                    Text(
                        text = if (state.isLoadingMore) {
                            stringResource(R.string.advances_loading)
                        } else {
                            stringResource(R.string.advances_load_more, state.advances.size, state.totalCount)
                        },
                    )
                }
            }
        }

        item { Spacer(Modifier.height(72.dp)) }
    }
}

@Composable
private fun NonInteractiveLabelBadge(
    text: String,
    containerColor: androidx.compose.ui.graphics.Color = MaterialTheme.colorScheme.surfaceVariant,
    contentColor: androidx.compose.ui.graphics.Color = MaterialTheme.colorScheme.onSurfaceVariant,
) {
    Surface(
        shape = RoundedCornerShape(8.dp),
        color = containerColor,
        contentColor = contentColor,
    ) {
        Text(
            text = text,
            style = MaterialTheme.typography.labelSmall,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp),
        )
    }
}

@Composable
private fun AdvanceStatusChip(status: String) {
    val containerColor = when (status) {
        EmployeeAdvanceStatuses.APPROVED -> MaterialTheme.colorScheme.tertiaryContainer
        EmployeeAdvanceStatuses.DISBURSED -> MaterialTheme.colorScheme.primaryContainer
        EmployeeAdvanceStatuses.SETTLED -> MaterialTheme.colorScheme.secondaryContainer
        EmployeeAdvanceStatuses.CANCELLED -> MaterialTheme.colorScheme.errorContainer
        else -> MaterialTheme.colorScheme.surfaceVariant
    }
    val labelColor = when (status) {
        EmployeeAdvanceStatuses.APPROVED -> MaterialTheme.colorScheme.onTertiaryContainer
        EmployeeAdvanceStatuses.DISBURSED -> MaterialTheme.colorScheme.onPrimaryContainer
        EmployeeAdvanceStatuses.SETTLED -> MaterialTheme.colorScheme.onSecondaryContainer
        EmployeeAdvanceStatuses.CANCELLED -> MaterialTheme.colorScheme.onErrorContainer
        else -> MaterialTheme.colorScheme.onSurfaceVariant
    }
    NonInteractiveLabelBadge(
        text = advanceStatusLabel(status),
        containerColor = containerColor,
        contentColor = labelColor,
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AdvanceDetailDialog(
    advanceId: String,
    detail: EmployeeAdvanceDetailDto?,
    isLoading: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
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

    AlertDialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 560.dp),
        title = {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = advance?.employeeName?.takeIf { it.isNotBlank() }
                        ?: stringResource(R.string.advances_detail_title),
                    modifier = Modifier.weight(1f),
                )
                IconButton(onClick = onReload, enabled = !isLoading) {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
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
                        CircularProgressIndicator()
                    }
                } else if (advance != null) {
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        AdvanceStatusChip(status = advance.status.orEmpty())
                        NonInteractiveLabelBadge(text = advanceTypeLabel(advance.advanceType.orEmpty()))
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

                    // Contextual primary actions
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        if (advance.status == EmployeeAdvanceStatuses.APPROVED) {
                            Button(onClick = { onDisburse(advance) }) {
                                Text(stringResource(R.string.advances_action_disburse))
                            }
                            OutlinedButton(onClick = { onCancel(advance) }) {
                                Text(stringResource(R.string.advances_action_cancel))
                            }
                        } else if (advance.status == EmployeeAdvanceStatuses.DISBURSED) {
                            Button(onClick = { onRecordRepayment(advance) }) {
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
        },
        confirmButton = {
            TextButton(onClick = onDismiss) {
                Text(stringResource(R.string.action_close))
            }
        },
    )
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

    Card(
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
    ) {
        Column(
            modifier = Modifier.padding(10.dp),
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
                    style = MaterialTheme.typography.bodyMedium,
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
            style = if (emphasize) MaterialTheme.typography.titleMedium else MaterialTheme.typography.bodyMedium,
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

// ─── Action Dialogs ──────────────────────────────────────────────────────────

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun CreateAdvanceDialog(
    draft: CreateAdvanceDraft,
    activeBranchId: String?,
    workers: List<com.muhaasib.app.api.generated.models.WasooliWorkerOptionDto>,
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

    AlertDialog(
        onDismissRequest = { if (!isSubmitting && !draft.isLockedForRetry) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp),
        title = { Text(stringResource(R.string.advances_create_dialog_title)) },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = stringResource(R.string.advances_owner_auto_approve_note),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )

                if (draft.isLockedForRetry) {
                    RetryLockedBanner(restoredFromDisk = draft.restoredFromDisk)
                }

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

                Text(
                    text = stringResource(R.string.advances_label_type),
                    style = MaterialTheme.typography.labelMedium,
                )
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    EmployeeAdvanceTypes.all.forEach { type ->
                        FilterChip(
                            selected = draft.advanceType == type,
                            onClick = { if (!draft.isLockedForRetry && !isSubmitting) onUpdateDraft { it.copy(advanceType = type) } },
                            enabled = !draft.isLockedForRetry && !isSubmitting,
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
                    modifier = Modifier.fillMaxWidth(),
                )

                OutlinedTextField(
                    value = draft.advanceDateText,
                    onValueChange = { txt -> onUpdateDraft { it.copy(advanceDateText = txt) } },
                    label = { Text(stringResource(R.string.advances_label_advance_date)) },
                    placeholder = { Text("YYYY-MM-DD") },
                    singleLine = true,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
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
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        dismissButton = {
            if (draft.isLockedForRetry) {
                TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                    Text(stringResource(R.string.advances_discard_retry))
                }
            } else {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.action_cancel))
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(
                    stringResource(
                        if (draft.isLockedForRetry) R.string.action_retry else R.string.advances_create_button,
                    ),
                )
            }
        },
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun DisburseAdvanceDialog(
    draft: DisburseAdvanceDraft,
    branches: List<BranchEntity>,
    paymentAccounts: List<FinancialAccountDto>,
    accountsError: com.muhaasib.app.core.network.ApiError?,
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

    AlertDialog(
        onDismissRequest = { if (!isSubmitting && !draft.isLockedForRetry) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp),
        title = { Text(stringResource(R.string.advances_disburse_dialog_title)) },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = "${draft.employeeName} • ${advanceTypeLabel(draft.advanceType)} • ${Formatters.currency(draft.principalAmount)}",
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.SemiBold,
                )

                if (draft.isLockedForRetry) {
                    RetryLockedBanner(restoredFromDisk = draft.restoredFromDisk)
                }

                draft.lastError?.let { err ->
                    ApiErrorBanner(error = err, screenContext = "Employee Advances / Disburse")
                }

                accountsError?.let { err ->
                    ApiErrorBanner(
                        error = err,
                        onDismiss = onDismissAccountsError,
                        actionLabel = stringResource(R.string.action_retry),
                        onAction = onRetryAccounts,
                        screenContext = "Employee Advances / Payment Accounts",
                    )
                }

                Text(text = stringResource(R.string.advances_label_payment_mode), style = MaterialTheme.typography.labelMedium)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    ExpensePaymentModes.all.forEach { mode ->
                        FilterChip(
                            selected = draft.paymentMode == mode,
                            onClick = { if (!draft.isLockedForRetry && !isSubmitting) onUpdateDraft { it.copy(paymentMode = mode) } },
                            enabled = !draft.isLockedForRetry && !isSubmitting,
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
                    modifier = Modifier.fillMaxWidth(),
                )

                OutlinedTextField(
                    value = draft.reference,
                    onValueChange = { txt -> onUpdateDraft { it.copy(reference = txt) } },
                    label = { Text(stringResource(R.string.advances_label_reference_optional)) },
                    singleLine = true,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    modifier = Modifier.fillMaxWidth(),
                )

                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdateDraft { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.advances_label_notes_optional)) },
                    maxLines = 3,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        dismissButton = {
            if (draft.isLockedForRetry) {
                TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                    Text(stringResource(R.string.advances_discard_retry))
                }
            } else {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.action_cancel))
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(
                    stringResource(
                        if (draft.isLockedForRetry) R.string.action_retry else R.string.advances_action_disburse,
                    ),
                )
            }
        },
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun RecordRepaymentDialog(
    draft: RecordRepaymentDraft,
    branches: List<BranchEntity>,
    paymentAccounts: List<FinancialAccountDto>,
    accountsError: com.muhaasib.app.core.network.ApiError?,
    onRetryAccounts: () -> Unit,
    onDismissAccountsError: () -> Unit,
    recentExpenses: List<ExpenseDto>,
    expensesError: com.muhaasib.app.core.network.ApiError?,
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

    AlertDialog(
        onDismissRequest = { if (!isSubmitting && !draft.isLockedForRetry) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp),
        title = { Text(stringResource(R.string.advances_repayment_dialog_title)) },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = "${draft.employeeName} • ${stringResource(R.string.advances_total_outstanding)}: ${Formatters.currency(draft.outstandingBalance)}",
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.SemiBold,
                )

                if (draft.isLockedForRetry) {
                    RetryLockedBanner(restoredFromDisk = draft.restoredFromDisk)
                }

                draft.lastError?.let { err ->
                    ApiErrorBanner(error = err, screenContext = "Employee Advances / Repayment")
                }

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

                Text(text = stringResource(R.string.advances_label_entry_type), style = MaterialTheme.typography.labelMedium)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    EmployeeAdvanceLedgerEntryTypes.repayableTypes.forEach { type ->
                        FilterChip(
                            selected = draft.entryType == type,
                            onClick = { if (!draft.isLockedForRetry && !isSubmitting) onUpdateDraft { it.copy(entryType = type) } },
                            enabled = !draft.isLockedForRetry && !isSubmitting,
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
                    modifier = Modifier.fillMaxWidth(),
                )

                if (!isSalaryDeduction) {
                    Text(text = stringResource(R.string.advances_label_payment_mode), style = MaterialTheme.typography.labelMedium)
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        ExpensePaymentModes.all.forEach { mode ->
                            FilterChip(
                                selected = draft.paymentMode == mode,
                                onClick = { if (!draft.isLockedForRetry && !isSubmitting) onUpdateDraft { it.copy(paymentMode = mode) } },
                                enabled = !draft.isLockedForRetry && !isSubmitting,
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
                    modifier = Modifier.fillMaxWidth(),
                )

                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdateDraft { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.advances_label_notes_optional)) },
                    maxLines = 3,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        dismissButton = {
            if (draft.isLockedForRetry) {
                TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                    Text(stringResource(R.string.advances_discard_retry))
                }
            } else {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.action_cancel))
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(
                    stringResource(
                        if (draft.isLockedForRetry) R.string.action_retry else R.string.advances_save_entry,
                    ),
                )
            }
        },
    )
}

@Composable
private fun ReverseEntryDialog(
    draft: ReverseEntryDraft,
    isSubmitting: Boolean,
    onUpdateDraft: ((ReverseEntryDraft) -> ReverseEntryDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = { if (!isSubmitting && !draft.isLockedForRetry) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp),
        title = { Text(stringResource(R.string.advances_reverse_dialog_title)) },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = "${ledgerEntryTypeLabel(draft.entryType)} • ${Formatters.currency(draft.entryAmount)} (${draft.entryDate ?: "—"})",
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.SemiBold,
                )
                Text(
                    text = stringResource(R.string.advances_reverse_append_only_note),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )

                if (draft.isLockedForRetry) {
                    RetryLockedBanner(restoredFromDisk = draft.restoredFromDisk)
                }

                draft.lastError?.let { err ->
                    ApiErrorBanner(error = err, screenContext = "Employee Advances / Reverse Entry")
                }

                OutlinedTextField(
                    value = draft.reversalDateText,
                    onValueChange = { txt -> onUpdateDraft { it.copy(reversalDateText = txt) } },
                    label = { Text(stringResource(R.string.advances_label_reversal_date)) },
                    placeholder = { Text("YYYY-MM-DD") },
                    singleLine = true,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    modifier = Modifier.fillMaxWidth(),
                )

                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = { txt -> onUpdateDraft { it.copy(reason = txt) } },
                    label = { Text(stringResource(R.string.advances_label_reason_required)) },
                    maxLines = 3,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        dismissButton = {
            if (draft.isLockedForRetry) {
                TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                    Text(stringResource(R.string.advances_discard_retry))
                }
            } else {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.action_cancel))
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(
                    stringResource(
                        if (draft.isLockedForRetry) R.string.action_retry else R.string.advances_action_reverse_entry,
                    ),
                )
            }
        },
    )
}

@Composable
private fun CancelAdvanceDialog(
    draft: CancelAdvanceDraft,
    isSubmitting: Boolean,
    onUpdateDraft: ((CancelAdvanceDraft) -> CancelAdvanceDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = { if (!isSubmitting && !draft.isLockedForRetry) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp),
        title = { Text(stringResource(R.string.advances_cancel_dialog_title)) },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = "${draft.employeeName} • ${Formatters.currency(draft.principalAmount)}",
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.SemiBold,
                )

                if (draft.isLockedForRetry) {
                    RetryLockedBanner(restoredFromDisk = draft.restoredFromDisk)
                }

                draft.lastError?.let { err ->
                    ApiErrorBanner(error = err, screenContext = "Employee Advances / Cancel")
                }

                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = { txt -> onUpdateDraft { it.copy(reason = txt) } },
                    label = { Text(stringResource(R.string.advances_label_reason_required)) },
                    maxLines = 3,
                    enabled = !draft.isLockedForRetry && !isSubmitting,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        dismissButton = {
            if (draft.isLockedForRetry) {
                TextButton(onClick = onDiscardRetry, enabled = !isSubmitting) {
                    Text(stringResource(R.string.advances_discard_retry))
                }
            } else {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.action_cancel))
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(
                    stringResource(
                        if (draft.isLockedForRetry) R.string.action_retry else R.string.advances_action_cancel,
                    ),
                )
            }
        },
    )
}

@Composable
private fun RetryLockedBanner(restoredFromDisk: Boolean = false) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.tertiaryContainer),
    ) {
        Text(
            text = stringResource(
                if (restoredFromDisk) R.string.advances_pending_attempt_restored
                else R.string.advances_retry_locked_note,
            ),
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onTertiaryContainer,
            modifier = Modifier.padding(10.dp),
        )
    }
}

// ─── Reusable Picker Dropdowns ───────────────────────────────────────────────

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun EmployeePickerDropdown(
    label: String,
    selectedId: String?,
    options: List<Pair<String, String>>,
    includeAllOptionLabel: String?,
    enabled: Boolean,
    onSelect: (String?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedLabel = when {
        selectedId.isNullOrBlank() -> includeAllOptionLabel ?: ""
        else -> options.firstOrNull { it.first == selectedId }?.second ?: selectedId
    }

    ExposedDropdownMenuBox(
        expanded = expanded && enabled,
        onExpandedChange = { if (enabled) expanded = !expanded },
    ) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(label) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            modifier = Modifier
                .fillMaxWidth()
                .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable),
        )
        ExposedDropdownMenu(
            expanded = expanded && enabled,
            onDismissRequest = { expanded = false },
        ) {
            if (includeAllOptionLabel != null) {
                DropdownMenuItem(
                    text = { Text(includeAllOptionLabel) },
                    onClick = {
                        expanded = false
                        onSelect(null)
                    },
                )
            }
            options.forEach { (id, name) ->
                DropdownMenuItem(
                    text = { Text(name) },
                    onClick = {
                        expanded = false
                        onSelect(id)
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun BranchPickerDropdown(
    label: String,
    selectedBranchId: String?,
    branches: List<BranchEntity>,
    noneLabel: String?,
    enabled: Boolean,
    onSelect: (String?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedLabel = selectedBranchId?.let { id ->
        branches.firstOrNull { it.id == id }?.name ?: id
    } ?: noneLabel.orEmpty()

    ExposedDropdownMenuBox(
        expanded = expanded && enabled,
        onExpandedChange = { if (enabled) expanded = !expanded },
    ) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(label) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            modifier = Modifier
                .fillMaxWidth()
                .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable),
        )
        ExposedDropdownMenu(
            expanded = expanded && enabled,
            onDismissRequest = { expanded = false },
        ) {
            if (noneLabel != null) {
                DropdownMenuItem(
                    text = { Text(noneLabel) },
                    onClick = {
                        expanded = false
                        onSelect(null)
                    },
                )
            }
            branches.forEach { branch ->
                DropdownMenuItem(
                    text = { Text("${branch.name} (${branch.code})") },
                    onClick = {
                        expanded = false
                        onSelect(branch.id)
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun PaymentAccountPickerDropdown(
    label: String,
    selectedAccountId: String?,
    accounts: List<FinancialAccountDto>,
    noneLabel: String,
    enabled: Boolean,
    onSelect: (String?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedLabel = selectedAccountId?.let { id ->
        accounts.firstOrNull { it.id == id }?.let { "${it.name.orEmpty()} (${it.code.orEmpty()})" } ?: id
    } ?: noneLabel

    ExposedDropdownMenuBox(
        expanded = expanded && enabled,
        onExpandedChange = { if (enabled) expanded = !expanded },
    ) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(label) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            modifier = Modifier
                .fillMaxWidth()
                .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable),
        )
        ExposedDropdownMenu(
            expanded = expanded && enabled,
            onDismissRequest = { expanded = false },
        ) {
            DropdownMenuItem(
                text = { Text(noneLabel) },
                onClick = {
                    expanded = false
                    onSelect(null)
                },
            )
            accounts.forEach { acct ->
                val id = acct.id ?: return@forEach
                DropdownMenuItem(
                    text = { Text("${acct.name.orEmpty()} (${acct.code.orEmpty()})") },
                    onClick = {
                        expanded = false
                        onSelect(id)
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ExpensePickerDropdown(
    label: String,
    selectedExpenseId: String?,
    expenses: List<ExpenseDto>,
    noneLabel: String,
    enabled: Boolean,
    onSelect: (String?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedLabel = selectedExpenseId?.let { id ->
        expenses.firstOrNull { it.id == id }?.let {
            "${it.description} • ${Formatters.currency(it.amount)} (${it.expenseDate})"
        } ?: id
    } ?: noneLabel

    ExposedDropdownMenuBox(
        expanded = expanded && enabled,
        onExpandedChange = { if (enabled) expanded = !expanded },
    ) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(label) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            modifier = Modifier
                .fillMaxWidth()
                .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable),
        )
        ExposedDropdownMenu(
            expanded = expanded && enabled,
            onDismissRequest = { expanded = false },
        ) {
            DropdownMenuItem(
                text = { Text(noneLabel) },
                onClick = {
                    expanded = false
                    onSelect(null)
                },
            )
            expenses.forEach { exp ->
                DropdownMenuItem(
                    text = {
                        Text("${exp.description} • ${Formatters.currency(exp.amount)} (${exp.expenseDate})")
                    },
                    onClick = {
                        expanded = false
                        onSelect(exp.id)
                    },
                )
            }
        }
    }
}

// ─── Localized Label Helpers ─────────────────────────────────────────────────

@Composable
private fun advanceTypeLabel(type: String): String = when (type) {
    EmployeeAdvanceTypes.SALARY_ADVANCE -> stringResource(R.string.advances_type_salary_advance)
    EmployeeAdvanceTypes.EMPLOYEE_LOAN -> stringResource(R.string.advances_type_employee_loan)
    else -> type
}

@Composable
private fun advanceStatusLabel(status: String): String = when (status) {
    EmployeeAdvanceStatuses.APPROVED -> stringResource(R.string.advances_status_approved)
    EmployeeAdvanceStatuses.DISBURSED -> stringResource(R.string.advances_status_disbursed)
    EmployeeAdvanceStatuses.SETTLED -> stringResource(R.string.advances_status_settled)
    EmployeeAdvanceStatuses.CANCELLED -> stringResource(R.string.advances_status_cancelled)
    else -> status
}

@Composable
private fun paymentModeLabel(mode: String): String = when (mode) {
    ExpensePaymentModes.CASH -> stringResource(R.string.advances_payment_mode_cash)
    ExpensePaymentModes.UPI -> stringResource(R.string.advances_payment_mode_upi)
    ExpensePaymentModes.BANK_TRANSFER -> stringResource(R.string.advances_payment_mode_bank_transfer)
    ExpensePaymentModes.CHEQUE -> stringResource(R.string.advances_payment_mode_cheque)
    else -> mode
}

@Composable
private fun ledgerEntryTypeLabel(entryType: String): String = when (entryType) {
    EmployeeAdvanceLedgerEntryTypes.DISBURSEMENT -> stringResource(R.string.advances_entry_disbursement)
    EmployeeAdvanceLedgerEntryTypes.REPAYMENT -> stringResource(R.string.advances_entry_repayment)
    EmployeeAdvanceLedgerEntryTypes.SALARY_DEDUCTION -> stringResource(R.string.advances_entry_salary_deduction)
    EmployeeAdvanceLedgerEntryTypes.DISBURSEMENT_REVERSAL -> stringResource(R.string.advances_entry_disbursement_reversal)
    EmployeeAdvanceLedgerEntryTypes.REPAYMENT_REVERSAL -> stringResource(R.string.advances_entry_repayment_reversal)
    else -> entryType
}
