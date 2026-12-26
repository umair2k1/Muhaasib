package com.muhaasib.app.ui.employeeadvances

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.FilterList
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Badge
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenu
import androidx.compose.material3.ExposedDropdownMenuAnchorType
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.PrimaryTabRow
import androidx.compose.material3.Surface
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
import androidx.compose.ui.draw.clip
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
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
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.KpiCard
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter

private val advanceDateTimeFormatter: DateTimeFormatter = DateTimeFormatter.ofPattern("dd MMM yyyy, HH:mm")

internal fun formatAdvanceTimestamp(value: OffsetDateTime?): String =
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

    var showFilterSheet by remember { mutableStateOf(false) }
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

    val fabCreateAdvanceLabel = stringResource(R.string.advances_create_button)
    ScreenFabContainer(
        modifier = modifier.fillMaxSize(),
        fabSpec = RootFabSpec(
            icon = Icons.Default.Add,
            contentDescription = fabCreateAdvanceLabel,
            onClick = onOpenCreateDialog,
        ),
    ) {
        Column(modifier = Modifier.fillMaxSize()) {
            ReceivableAccountingBanner(
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp),
            )

            PrimaryTabRow(selectedTabIndex = state.selectedTab.ordinal) {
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
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
                )
            }
            state.workersError?.let { err ->
                ApiErrorBanner(
                    error = err,
                    onDismiss = onDismissWorkersError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRetryWorkers,
                    screenContext = "Employee Advances / Employees",
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
                )
            }
            state.listError?.let { err ->
                ApiErrorBanner(
                    error = err,
                    onDismiss = onDismissListError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefreshAll,
                    screenContext = "Employee Advances / List",
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
                )
            }

            when (state.selectedTab) {
                EmployeeAdvancesTab.ADVANCES -> AdvancesListPane(
                    state = state,
                    onRefresh = onRefreshAll,
                    onOpenFilters = { showFilterSheet = true },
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

    if (showFilterSheet) {
        AdvancesFilterSheet(
            employeeFilterId = state.employeeFilterId,
            employeeFilterOptions = employeeFilterOptions,
            branchScoped = state.branchScoped,
            typeFilter = state.typeFilter,
            statusFilter = state.statusFilter,
            onSetEmployeeFilter = onSetEmployeeFilter,
            onSetBranchScoped = onSetBranchScoped,
            onSetTypeFilter = onSetTypeFilter,
            onSetStatusFilter = onSetStatusFilter,
            onClearFilters = onClearFilters,
            onDismiss = { showFilterSheet = false },
        )
    }

    val detailAdvanceId = state.selectedAdvanceId
    if (detailAdvanceId != null) {
        AdvanceDetailSheet(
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

    state.createDraft?.let { draft ->
        CreateAdvanceSheet(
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
        DisburseAdvanceSheet(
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
        RecordRepaymentSheet(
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
        ReverseEntrySheet(
            draft = draft,
            isSubmitting = state.isSubmittingAction,
            onUpdateDraft = onUpdateReverseDraft,
            onDismiss = onDismissReverseDialog,
            onDiscardRetry = onDiscardReverseRetry,
            onSubmit = onSubmitReverseEntry,
        )
    }
    state.cancelDraft?.let { draft ->
        CancelAdvanceSheet(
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
        Surface(
            shape = MuhaasibShapeTokens.HeroCard,
            color = MaterialTheme.colorScheme.surfaceContainerLow,
            modifier = Modifier.fillMaxWidth(),
        ) {
            Column(
                modifier = Modifier.padding(24.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Icon(
                    imageVector = Icons.Default.Lock,
                    contentDescription = null,
                    tint = MaterialTheme.colorScheme.primary,
                    modifier = Modifier.size(36.dp),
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
    Surface(
        modifier = modifier.fillMaxWidth(),
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.secondaryContainer,
        contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 14.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Icon(imageVector = Icons.Default.Info, contentDescription = null, modifier = Modifier.size(18.dp))
            Text(
                text = stringResource(R.string.advances_receivable_notice),
                style = MaterialTheme.typography.bodySmall,
            )
        }
    }
}

@Composable
private fun AdvancesListPane(
    state: EmployeeAdvancesUiState,
    onRefresh: () -> Unit,
    onOpenFilters: () -> Unit,
    onLoadMore: () -> Unit,
    onOpenAdvanceDetail: (String) -> Unit,
) {
    val activeFilterCount = listOfNotNull(
        state.employeeFilterId,
        state.typeFilter,
        state.statusFilter,
    ).size + if (!state.branchScoped) 1 else 0
    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 12.dp, bottom = 96.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        item(key = "adv-summary") {
            AdvancesSummaryGrid(
                totals = state.totals,
                loadedCount = state.advances.size,
                totalCount = state.totalCount,
                hasMore = state.hasMoreAdvances,
            )
        }

        item(key = "adv-toolbar") {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                OutlinedButton(
                    onClick = onOpenFilters,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.FilterList, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(stringResource(R.string.action_filter))
                    if (activeFilterCount > 0) {
                        Spacer(Modifier.width(6.dp))
                        Badge { Text(activeFilterCount.toString()) }
                    }
                }
                IconButton(onClick = onRefresh, enabled = !state.isLoadingList, modifier = Modifier.size(48.dp)) {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        }

        if (state.isLoadingList && state.advances.isEmpty()) {
            item(key = "adv-loading") { SkeletonListPlaceholder(rowCount = 4) }
        } else if (state.advances.isEmpty()) {
            item(key = "adv-empty") {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_accounts,
                    title = stringResource(R.string.advances_empty_message),
                    message = stringResource(R.string.advances_empty_subtitle),
                )
            }
        } else {
            items(state.advances, key = { it.id ?: it.hashCode().toString() }) { advance ->
                AdvanceListCard(
                    advance = advance,
                    locale = activeLocale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
                    onClick = { advance.id?.let(onOpenAdvanceDetail) },
                )
            }
        }

        if (state.hasMoreAdvances) {
            item(key = "adv-load-more") {
                OutlinedButton(
                    onClick = onLoadMore,
                    enabled = !state.isLoadingMore && !state.isLoadingList,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp)
                        .padding(vertical = 4.dp),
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
    }
}

@Composable
private fun AdvancesSummaryGrid(
    totals: EmployeeAdvancesTotals,
    loadedCount: Int,
    totalCount: Int,
    hasMore: Boolean,
) {
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            KpiCard(
                label = stringResource(R.string.advances_total_outstanding),
                value = Formatters.currency(totals.totalOutstanding),
                tone = StatusTone.PRIMARY,
                modifier = Modifier.weight(1f),
            )
            KpiCard(
                label = stringResource(R.string.advances_total_awaiting),
                value = Formatters.currency(totals.totalAwaitingDisbursement),
                tone = StatusTone.WARNING,
                modifier = Modifier.weight(1f),
            )
        }
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            KpiCard(
                label = stringResource(R.string.advances_total_disbursed),
                value = Formatters.currency(totals.totalDisbursed),
                tone = StatusTone.NEUTRAL,
                modifier = Modifier.weight(1f),
            )
            KpiCard(
                label = stringResource(R.string.advances_total_recovered),
                value = Formatters.currency(totals.totalRepaid + totals.totalSalaryDeducted),
                tone = StatusTone.SUCCESS,
                modifier = Modifier.weight(1f),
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

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AdvanceListCard(
    advance: EmployeeAdvanceDto,
    locale: java.util.Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onClick: () -> Unit,
) {
    val status = advance.status.orEmpty()
    val recovered = (advance.totalRepaid ?: BigDecimal.ZERO) + (advance.totalSalaryDeducted ?: BigDecimal.ZERO)

    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier
            .fillMaxWidth()
            .clip(MaterialTheme.shapes.large)
            .clickable(onClick = onClick),
    ) {
        Column(
            modifier = Modifier.padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(12.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                val name = advance.employeeName?.takeIf { it.isNotBlank() } ?: advance.employeeUserId.orEmpty()
                InitialsAvatar(name = name, size = 40.dp)
                Column(modifier = Modifier.weight(1f)) {
                    Text(name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                    val dateText = advance.advanceDate?.takeIf { it.isNotBlank() }?.let {
                        MuhaasibDateFormatters.friendlyDate(
                            isoDate = it,
                            locale = locale,
                            todayLabel = todayLabel,
                            yesterdayLabel = yesterdayLabel,
                        )
                    }
                    Text(
                        text = listOfNotNull(dateText, advance.branchName?.takeIf { it.isNotBlank() }).joinToString(" • "),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                Text(
                    text = Formatters.currency(advance.outstandingBalance),
                    style = MaterialTheme.typography.titleMedium.withTabularNumerals(),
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
                StatusPill(text = advanceTypeLabel(advance.advanceType.orEmpty()), tone = StatusTone.INFO)
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(
                    text = stringResource(R.string.advances_card_principal, Formatters.currency(advance.principalAmount)),
                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                )
                Text(
                    text = stringResource(R.string.advances_card_disbursed, Formatters.currency(advance.totalDisbursed)),
                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                )
                Text(
                    text = stringResource(R.string.advances_card_recovered, Formatters.currency(recovered)),
                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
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
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 12.dp, bottom = 96.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        item(key = "emp-header") {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = stringResource(R.string.advances_by_employee_header, summaries.size),
                        style = MaterialTheme.typography.titleMedium,
                        fontWeight = FontWeight.SemiBold,
                    )
                    IconButton(onClick = onRefresh, enabled = !state.isLoadingList, modifier = Modifier.size(48.dp)) {
                        Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }
                if (activeFilterLabels.isNotEmpty()) {
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.secondaryContainer,
                        contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(horizontal = 14.dp, vertical = 10.dp),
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
                                    StatusPill(text = label, tone = StatusTone.NEUTRAL)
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
        }

        if (state.isLoadingList && summaries.isEmpty()) {
            item(key = "emp-loading") { SkeletonListPlaceholder(rowCount = 4) }
        } else if (summaries.isEmpty()) {
            item(key = "emp-empty") {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_accounts,
                    title = stringResource(R.string.advances_empty_message),
                    message = stringResource(R.string.advances_empty_subtitle),
                )
            }
        } else {
            items(summaries, key = { it.employeeUserId }) { row ->
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(MaterialTheme.shapes.large)
                        .clickable { onSelectEmployee(row.employeeUserId) },
                ) {
                    Column(
                        modifier = Modifier.padding(14.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            InitialsAvatar(name = row.employeeName, size = 40.dp)
                            Column(modifier = Modifier.weight(1f)) {
                                Text(row.employeeName, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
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
                            }
                            Text(
                                text = Formatters.currency(row.totalOutstanding),
                                style = MaterialTheme.typography.titleMedium.withTabularNumerals(),
                                fontWeight = FontWeight.Bold,
                                color = MaterialTheme.colorScheme.primary,
                            )
                        }
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Text(
                                text = stringResource(R.string.advances_card_disbursed, Formatters.currency(row.totalDisbursed)),
                                style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                            )
                            Text(
                                text = stringResource(R.string.advances_card_cash_repaid, Formatters.currency(row.totalCashRepaid)),
                                style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                            )
                            Text(
                                text = stringResource(R.string.advances_card_salary_deducted, Formatters.currency(row.totalSalaryDeducted)),
                                style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                            )
                        }
                    }
                }
            }
        }

        if (state.hasMoreAdvances) {
            item(key = "emp-load-more") {
                OutlinedButton(
                    onClick = onLoadMore,
                    enabled = !state.isLoadingMore && !state.isLoadingList,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp)
                        .padding(vertical = 4.dp),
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
    }
}

@Composable
internal fun AdvanceStatusChip(status: String) {
    val tone = when (status) {
        EmployeeAdvanceStatuses.APPROVED -> StatusTone.WARNING
        EmployeeAdvanceStatuses.DISBURSED -> StatusTone.PRIMARY
        EmployeeAdvanceStatuses.SETTLED -> StatusTone.SUCCESS
        EmployeeAdvanceStatuses.CANCELLED -> StatusTone.ERROR
        else -> StatusTone.NEUTRAL
    }
    StatusPill(
        text = advanceStatusLabel(status),
        tone = tone,
        showDot = true,
    )
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun EmployeePickerDropdown(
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
            shape = MaterialTheme.shapes.medium,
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
internal fun BranchPickerDropdown(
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
            shape = MaterialTheme.shapes.medium,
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
internal fun PaymentAccountPickerDropdown(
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
            shape = MaterialTheme.shapes.medium,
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
internal fun ExpensePickerDropdown(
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
            shape = MaterialTheme.shapes.medium,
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

@Composable
internal fun advanceTypeLabel(type: String): String = when (type) {
    EmployeeAdvanceTypes.SALARY_ADVANCE -> stringResource(R.string.advances_type_salary_advance)
    EmployeeAdvanceTypes.EMPLOYEE_LOAN -> stringResource(R.string.advances_type_employee_loan)
    else -> type
}

@Composable
internal fun advanceStatusLabel(status: String): String = when (status) {
    EmployeeAdvanceStatuses.APPROVED -> stringResource(R.string.advances_status_approved)
    EmployeeAdvanceStatuses.DISBURSED -> stringResource(R.string.advances_status_disbursed)
    EmployeeAdvanceStatuses.SETTLED -> stringResource(R.string.advances_status_settled)
    EmployeeAdvanceStatuses.CANCELLED -> stringResource(R.string.advances_status_cancelled)
    else -> status
}

@Composable
internal fun ledgerEntryTypeLabel(entryType: String): String = when (entryType) {
    EmployeeAdvanceLedgerEntryTypes.DISBURSEMENT -> stringResource(R.string.advances_entry_disbursement)
    EmployeeAdvanceLedgerEntryTypes.REPAYMENT -> stringResource(R.string.advances_entry_repayment)
    EmployeeAdvanceLedgerEntryTypes.SALARY_DEDUCTION -> stringResource(R.string.advances_entry_salary_deduction)
    EmployeeAdvanceLedgerEntryTypes.DISBURSEMENT_REVERSAL -> stringResource(R.string.advances_entry_disbursement_reversal)
    EmployeeAdvanceLedgerEntryTypes.REPAYMENT_REVERSAL -> stringResource(R.string.advances_entry_repayment_reversal)
    else -> entryType
}

@Composable
internal fun paymentModeLabel(mode: String): String = when (mode) {
    ExpensePaymentModes.CASH -> stringResource(R.string.advances_payment_mode_cash)
    ExpensePaymentModes.UPI -> stringResource(R.string.advances_payment_mode_upi)
    ExpensePaymentModes.BANK_TRANSFER -> stringResource(R.string.advances_payment_mode_bank_transfer)
    ExpensePaymentModes.CHEQUE -> stringResource(R.string.advances_payment_mode_cheque)
    else -> mode
}
