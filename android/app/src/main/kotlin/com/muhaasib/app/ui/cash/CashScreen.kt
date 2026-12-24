package com.muhaasib.app.ui.cash

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Badge
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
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
import com.muhaasib.app.api.generated.models.DailyCashSessionDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.FinancialAccountLedgerResponseDto
import com.muhaasib.app.api.generated.models.InternalTransferDto
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.CashAccountTypes
import com.muhaasib.app.data.repository.CashSessionStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.StatusChip
import com.muhaasib.app.ui.components.parseBoundedNonNegativeMoney
import java.math.BigDecimal

@Composable
fun CashScreen(
    state: CashUiState,
    onSelectTab: (CashTab) -> Unit,
    onSetIncludeInactive: (Boolean) -> Unit,
    onRefresh: () -> Unit,
    onEnsureDefaultAccounts: () -> Unit,
    onCreateAccount: (
        code: String,
        name: String,
        accountType: String,
        branchId: String?,
        ownerUserId: String?,
        bankName: String?,
        accountNumberLast4: String?,
        upiVpa: String?,
    ) -> Unit,
    onUpdateAccount: (
        account: FinancialAccountDto,
        name: String,
        bankName: String?,
        accountNumberLast4: String?,
        upiVpa: String?,
    ) -> Unit,
    onToggleAccountStatus: (FinancialAccountDto) -> Unit,
    onOpenAccountLedger: (accountId: String, fromDate: String?, toDate: String?) -> Unit,
    onCloseAccountLedger: () -> Unit,
    onPrepareTransfer: (
        fromAccountId: String,
        toAccountId: String,
        amountText: String,
        transferDate: String?,
        reference: String?,
        notes: String?,
    ) -> Unit,
    onConfirmTransfer: () -> Unit,
    onDismissTransferConfirmation: () -> Unit,
    onOpenTransferDetail: (String) -> Unit,
    onCloseTransferDetail: () -> Unit,
    onReverseTransfer: (InternalTransferDto, reason: String, reversalDate: String?) -> Unit,
    onOpenDailySession: (openingCashText: String, businessDate: String?, notes: String?) -> Unit,
    onOpenSessionDetail: (String) -> Unit,
    onCloseSessionDetail: () -> Unit,
    onSubmitClosing: (
        session: DailyCashSessionDto,
        countedCashText: String,
        discrepancyReason: String?,
        liveExpectedCash: BigDecimal?,
    ) -> Unit,
    onApproveClosing: (session: DailyCashSessionDto, notes: String?) -> Unit,
    onRejectClosing: (session: DailyCashSessionDto, reason: String) -> Unit,
    onReopenSession: (session: DailyCashSessionDto, reason: String) -> Unit,
    onDismissError: () -> Unit,
    onDismissActionError: () -> Unit,
) {
    var showCreateAccountDialog by remember { mutableStateOf(false) }
    var editingAccount by remember { mutableStateOf<FinancialAccountDto?>(null) }
    var showCreateTransferDialog by remember { mutableStateOf(false) }
    var showOpenSessionDialog by remember { mutableStateOf(false) }

    LaunchedEffect(state.actionSuccessSeq) {
        if (state.actionSuccessSeq > 0L) {
            showCreateAccountDialog = false
            editingAccount = null
            showCreateTransferDialog = false
            showOpenSessionDialog = false
        }
    }

    Column(modifier = Modifier.fillMaxSize()) {
        // Header row
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = stringResource(R.string.cash_screen_title),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.SemiBold,
                )
                state.activeBranch?.let { branch ->
                    Text(
                        text = "${branch.name} (${branch.code})",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
            IconButton(onClick = onRefresh, enabled = !state.isLoading) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }

        if (state.isLoading || state.isSubmitting) {
            LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
        }

        state.error?.let { err ->
            ApiErrorBanner(
                error = err,
                onDismiss = onDismissError,
                actionLabel = stringResource(R.string.action_retry),
                onAction = onRefresh,
                screenContext = "Cash & Daily Close",
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
            )
        }

        // Tabs
        val tabs = CashTab.entries
        TabRow(selectedTabIndex = state.selectedTab.ordinal) {
            tabs.forEach { tab ->
                val labelRes = when (tab) {
                    CashTab.ACCOUNTS -> R.string.cash_tab_accounts
                    CashTab.TRANSFERS -> R.string.cash_tab_transfers
                    CashTab.DAILY_CLOSE -> R.string.cash_tab_daily_close
                }
                Tab(
                    selected = state.selectedTab == tab,
                    onClick = { onSelectTab(tab) },
                    text = {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Text(stringResource(labelRes))
                            if (tab == CashTab.DAILY_CLOSE && state.pendingApprovalCount > 0) {
                                Spacer(Modifier.width(4.dp))
                                Badge { Text(state.pendingApprovalCount.toString()) }
                            }
                        }
                    },
                )
            }
        }

        // Tab content
        when (state.selectedTab) {
            CashTab.ACCOUNTS -> AccountsTabContent(
                state = state,
                onSetIncludeInactive = onSetIncludeInactive,
                onEnsureDefaultAccounts = onEnsureDefaultAccounts,
                onOpenCreateDialog = {
                    onDismissActionError()
                    showCreateAccountDialog = true
                },
                onEditAccount = {
                    onDismissActionError()
                    editingAccount = it
                },
                onToggleAccountStatus = onToggleAccountStatus,
                onOpenLedger = { id ->
                    onDismissActionError()
                    onOpenAccountLedger(id, null, null)
                },
            )
            CashTab.TRANSFERS -> TransfersTabContent(
                state = state,
                onOpenCreateDialog = {
                    onDismissActionError()
                    showCreateTransferDialog = true
                },
                onOpenTransferDetail = { id ->
                    onDismissActionError()
                    onOpenTransferDetail(id)
                },
            )
            CashTab.DAILY_CLOSE -> DailyCloseTabContent(
                state = state,
                onOpenNewSessionDialog = {
                    onDismissActionError()
                    showOpenSessionDialog = true
                },
                onOpenSessionDetail = { id ->
                    onDismissActionError()
                    onOpenSessionDetail(id)
                },
            )
        }
    }

    // Dialogs
    if (showCreateAccountDialog) {
        CreateFinancialAccountDialog(
            branches = state.branches,
            defaultBranchId = state.activeBranch?.id,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showCreateAccountDialog = false },
            onSubmit = onCreateAccount,
        )
    }

    editingAccount?.let { account ->
        EditFinancialAccountDialog(
            account = account,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { editingAccount = null },
            onSubmit = { name, bankName, last4, upiVpa ->
                onUpdateAccount(account, name, bankName, last4, upiVpa)
            },
        )
    }

    state.selectedAccountLedger?.let { ledger ->
        AccountLedgerDialog(
            ledger = ledger,
            isLoading = state.isLoadingLedger,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onRefresh = { from, to ->
                ledger.account?.id?.let { id -> onOpenAccountLedger(id, from, to) }
            },
            onDismiss = onCloseAccountLedger,
        )
    }

    if (showCreateTransferDialog) {
        CreateTransferDialog(
            transferableAccounts = state.transferableAccounts,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showCreateTransferDialog = false },
            onContinueToConfirm = onPrepareTransfer,
        )
    }

    state.pendingTransferConfirmation?.let { draft ->
        ConfirmTransferDialog(
            draft = draft,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = onDismissTransferConfirmation,
            onConfirm = onConfirmTransfer,
        )
    }

    state.selectedTransfer?.let { transfer ->
        TransferDetailDialog(
            transfer = transfer,
            isOwner = state.isOwner,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = onCloseTransferDetail,
            onReverse = { reason, date -> onReverseTransfer(transfer, reason, date) },
        )
    }

    if (showOpenSessionDialog) {
        OpenDailyCashSessionDialog(
            branchLabel = state.activeBranch?.let { "${it.name} (${it.code})" }.orEmpty(),
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showOpenSessionDialog = false },
            onSubmit = onOpenDailySession,
        )
    }

    state.selectedSessionDetail?.let { detail ->
        DailyCashSessionDetailDialog(
            detail = detail,
            isOwner = state.isOwner,
            isLoading = state.isLoadingSessionDetail,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = onCloseSessionDetail,
            onSubmitClosing = { counted, reason ->
                onSubmitClosing(
                    detail.session!!,
                    counted,
                    reason,
                    detail.liveCashCalculation?.expectedClosingCash,
                )
            },
            onApprove = { notes -> onApproveClosing(detail.session!!, notes) },
            onReject = { reason -> onRejectClosing(detail.session!!, reason) },
            onReopen = { reason -> onReopenSession(detail.session!!, reason) },
        )
    }
}

@Composable
private fun AccountsTabContent(
    state: CashUiState,
    onSetIncludeInactive: (Boolean) -> Unit,
    onEnsureDefaultAccounts: () -> Unit,
    onOpenCreateDialog: () -> Unit,
    onEditAccount: (FinancialAccountDto) -> Unit,
    onToggleAccountStatus: (FinancialAccountDto) -> Unit,
    onOpenLedger: (String) -> Unit,
) {
    val transferable = state.accounts.filter { it.accountType in CashAccountTypes.transferable }
    val specialized = state.accounts.filter { it.accountType !in CashAccountTypes.transferable }

    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        item {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                FilterChip(
                    selected = state.includeInactiveAccounts,
                    onClick = { onSetIncludeInactive(!state.includeInactiveAccounts) },
                    label = { Text(stringResource(R.string.cash_show_inactive)) },
                )
                if (state.isOwner) {
                    Spacer(Modifier.weight(1f))
                    OutlinedButton(onClick = onEnsureDefaultAccounts, enabled = !state.isSubmitting) {
                        Text(stringResource(R.string.cash_ensure_defaults))
                    }
                    Button(onClick = onOpenCreateDialog, enabled = !state.isSubmitting) {
                        Icon(Icons.Default.Add, contentDescription = null)
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.cash_new_account))
                    }
                }
            }
        }

        if (state.accounts.isEmpty() && !state.isLoading) {
            item {
                Text(
                    text = stringResource(R.string.cash_accounts_empty),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(vertical = 24.dp),
                )
            }
        }

        if (transferable.isNotEmpty()) {
            item {
                Text(
                    text = stringResource(R.string.cash_section_transferable),
                    style = MaterialTheme.typography.titleSmall,
                    color = MaterialTheme.colorScheme.primary,
                    modifier = Modifier.padding(top = 4.dp),
                )
            }
            items(transferable, key = { it.id ?: it.code.orEmpty() }) { account ->
                FinancialAccountCard(
                    account = account,
                    isOwner = state.isOwner,
                    onViewLedger = { account.id?.let(onOpenLedger) },
                    onEdit = { onEditAccount(account) },
                    onToggleStatus = { onToggleAccountStatus(account) },
                )
            }
        }

        if (specialized.isNotEmpty()) {
            item {
                Text(
                    text = stringResource(R.string.cash_section_specialized),
                    style = MaterialTheme.typography.titleSmall,
                    color = MaterialTheme.colorScheme.secondary,
                    modifier = Modifier.padding(top = 8.dp),
                )
            }
            items(specialized, key = { it.id ?: it.code.orEmpty() }) { account ->
                FinancialAccountCard(
                    account = account,
                    isOwner = state.isOwner,
                    onViewLedger = { account.id?.let(onOpenLedger) },
                    onEdit = { onEditAccount(account) },
                    onToggleStatus = { onToggleAccountStatus(account) },
                )
            }
        }
    }
}

@Composable
private fun FinancialAccountCard(
    account: FinancialAccountDto,
    isOwner: Boolean,
    onViewLedger: () -> Unit,
    onEdit: () -> Unit,
    onToggleStatus: () -> Unit,
) {
    val isPendingClearing = account.accountType == CashAccountTypes.PENDING_VERIFICATION_CLEARING
    Card(
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onViewLedger),
        colors = CardDefaults.cardColors(
            containerColor = when {
                account.isActive == false -> MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.6f)
                isPendingClearing -> MaterialTheme.colorScheme.tertiaryContainer.copy(alpha = 0.5f)
                else -> MaterialTheme.colorScheme.surface
            },
        ),
        elevation = CardDefaults.cardElevation(defaultElevation = 1.dp),
    ) {
        Column(modifier = Modifier.padding(12.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.Top,
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = account.name.orEmpty(),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                    Text(
                        text = buildString {
                            append(account.code.orEmpty())
                            account.branchName?.takeIf { it.isNotBlank() }?.let { append(" • $it") }
                            account.ownerUserName?.takeIf { it.isNotBlank() }?.let { append(" • $it") }
                        },
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                Text(
                    text = Formatters.currency(account.balance),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold,
                )
            }

            Spacer(Modifier.height(6.dp))
            Row(
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                StatusChip(localizedAccountType(account.accountType.orEmpty()))
                if (account.isActive == false) {
                    StatusChip(stringResource(R.string.settings_branch_status_inactive))
                }
                if (account.isSystem == true) {
                    StatusChip(stringResource(R.string.cash_badge_system))
                }
            }

            val detailLine = listOfNotNull(
                account.bankName?.takeIf { it.isNotBlank() },
                account.accountNumberLast4?.takeIf { it.isNotBlank() }?.let { "••••$it" },
                account.upiVpa?.takeIf { it.isNotBlank() },
            ).joinToString(" • ")
            if (detailLine.isNotEmpty()) {
                Spacer(Modifier.height(4.dp))
                Text(
                    text = detailLine,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }

            if (isPendingClearing) {
                Spacer(Modifier.height(4.dp))
                Text(
                    text = stringResource(R.string.cash_pending_clearing_note),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onTertiaryContainer,
                )
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.End,
            ) {
                TextButton(onClick = onViewLedger) {
                    Text(stringResource(R.string.cash_view_ledger))
                }
                if (isOwner) {
                    TextButton(onClick = onEdit) {
                        Text(stringResource(R.string.action_edit))
                    }
                    if (account.isSystem != true) {
                        TextButton(onClick = onToggleStatus) {
                            Text(
                                stringResource(
                                    if (account.isActive == true) R.string.cash_deactivate
                                    else R.string.cash_activate,
                                ),
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun TransfersTabContent(
    state: CashUiState,
    onOpenCreateDialog: () -> Unit,
    onOpenTransferDetail: (String) -> Unit,
) {
    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        item {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = stringResource(R.string.cash_transfers_note),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.weight(1f),
                )
                if (state.canCreateTransfer) {
                    Spacer(Modifier.width(8.dp))
                    Button(
                        onClick = onOpenCreateDialog,
                        enabled = !state.isSubmitting && state.transferableAccounts.size >= 2,
                    ) {
                        Icon(Icons.Default.Add, contentDescription = null)
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.cash_new_transfer))
                    }
                }
            }
        }

        if (state.transfers.isEmpty() && !state.isLoading) {
            item {
                Text(
                    text = stringResource(R.string.cash_transfers_empty),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(vertical = 24.dp),
                )
            }
        }

        items(state.transfers, key = { it.id ?: it.transferNumber.orEmpty() }) { transfer ->
            Card(
                modifier = Modifier
                    .fillMaxWidth()
                    .clickable { transfer.id?.let(onOpenTransferDetail) },
                elevation = CardDefaults.cardElevation(defaultElevation = 1.dp),
            ) {
                Column(modifier = Modifier.padding(12.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(
                            text = transfer.transferNumber.orEmpty(),
                            style = MaterialTheme.typography.labelLarge,
                            fontWeight = FontWeight.SemiBold,
                        )
                        Text(
                            text = Formatters.currency(transfer.amount),
                            style = MaterialTheme.typography.titleSmall,
                            fontWeight = FontWeight.Bold,
                        )
                    }
                    Spacer(Modifier.height(4.dp))
                    Text(
                        text = "${transfer.fromAccountName.orEmpty()} → ${transfer.toAccountName.orEmpty()}",
                        style = MaterialTheme.typography.bodyMedium,
                    )
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = transfer.transferDate.orEmpty(),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        transfer.reference?.takeIf { it.isNotBlank() }?.let {
                            Text(
                                text = "• Ref: $it",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        if (transfer.isReversal == true) {
                            StatusChip(stringResource(R.string.cash_badge_reversal))
                        } else if (!transfer.reversedByTransferId.isNullOrBlank()) {
                            StatusChip(stringResource(R.string.cash_badge_reversed))
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun DailyCloseTabContent(
    state: CashUiState,
    onOpenNewSessionDialog: () -> Unit,
    onOpenSessionDetail: (String) -> Unit,
) {
    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        item {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = stringResource(R.string.cash_daily_close_note),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.weight(1f),
                )
                Spacer(Modifier.width(8.dp))
                Button(onClick = onOpenNewSessionDialog, enabled = !state.isSubmitting && state.activeBranch != null) {
                    Icon(Icons.Default.Add, contentDescription = null)
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.cash_open_day))
                }
            }
        }

        if (state.sessions.isEmpty() && !state.isLoading) {
            item {
                Text(
                    text = stringResource(R.string.cash_sessions_empty),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(vertical = 24.dp),
                )
            }
        }

        items(state.sessions, key = { it.id ?: "${it.branchId}-${it.businessDate}" }) { session ->
            Card(
                modifier = Modifier
                    .fillMaxWidth()
                    .clickable { session.id?.let(onOpenSessionDetail) },
                colors = CardDefaults.cardColors(
                    containerColor = when (session.status) {
                        CashSessionStatuses.PENDING_APPROVAL -> MaterialTheme.colorScheme.tertiaryContainer.copy(alpha = 0.55f)
                        else -> MaterialTheme.colorScheme.surface
                    },
                ),
                elevation = CardDefaults.cardElevation(defaultElevation = 1.dp),
            ) {
                Column(modifier = Modifier.padding(12.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = session.businessDate.orEmpty(),
                                style = MaterialTheme.typography.titleSmall,
                                fontWeight = FontWeight.SemiBold,
                            )
                            Text(
                                text = session.branchName.orEmpty(),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        StatusChip(localizedSessionStatus(session.status.orEmpty()))
                    }
                    Spacer(Modifier.height(6.dp))
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(
                            text = "${stringResource(R.string.cash_label_opening)}: ${Formatters.currency(session.openingCash)}",
                            style = MaterialTheme.typography.bodySmall,
                        )
                        session.countedClosingCash?.let { counted ->
                            Text(
                                text = "${stringResource(R.string.cash_label_counted)}: ${Formatters.currency(counted)}",
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                    }
                    session.discrepancyAmount?.takeIf { it.compareTo(BigDecimal.ZERO) != 0 }?.let { disc ->
                        Text(
                            text = "${stringResource(R.string.cash_label_discrepancy)}: ${Formatters.currency(disc)}",
                            style = MaterialTheme.typography.labelMedium,
                            color = MaterialTheme.colorScheme.error,
                        )
                    }
                    if ((session.reopenCount ?: 0) > 0) {
                        Text(
                            text = stringResource(R.string.cash_reopen_count_format, session.reopenCount ?: 0),
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }
        }
    }
}

// ─── Dialogs ──────────────────────────────────────────────────────────────────

@Composable
private fun CreateFinancialAccountDialog(
    branches: List<BranchEntity>,
    defaultBranchId: String?,
    isSubmitting: Boolean,
    actionError: com.muhaasib.app.core.network.ApiError?,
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

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.cash_new_account)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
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
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(stringResource(R.string.cash_field_name)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                Box {
                    OutlinedButton(onClick = { typeMenuOpen = true }, modifier = Modifier.fillMaxWidth()) {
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
                        OutlinedButton(onClick = { branchMenuOpen = true }, modifier = Modifier.fillMaxWidth()) {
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
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                if (accountType == CashAccountTypes.BANK) {
                    OutlinedTextField(
                        value = bankName,
                        onValueChange = { bankName = it },
                        label = { Text(stringResource(R.string.cash_field_bank_name)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = last4,
                        onValueChange = { last4 = it.take(4) },
                        label = { Text(stringResource(R.string.cash_field_last4)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                if (accountType == CashAccountTypes.UPI) {
                    OutlinedTextField(
                        value = upiVpa,
                        onValueChange = { upiVpa = it },
                        label = { Text(stringResource(R.string.cash_field_upi_vpa)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            }
        },
        confirmButton = {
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
            ) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun EditFinancialAccountDialog(
    account: FinancialAccountDto,
    isSubmitting: Boolean,
    actionError: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (name: String, bankName: String?, last4: String?, upiVpa: String?) -> Unit,
) {
    var name by remember(account.id) { mutableStateOf(account.name.orEmpty()) }
    var bankName by remember(account.id) { mutableStateOf(account.bankName.orEmpty()) }
    var last4 by remember(account.id) { mutableStateOf(account.accountNumberLast4.orEmpty()) }
    var upiVpa by remember(account.id) { mutableStateOf(account.upiVpa.orEmpty()) }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.cash_edit_account_title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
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
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = bankName,
                    onValueChange = { bankName = it },
                    label = { Text(stringResource(R.string.cash_field_bank_name)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = last4,
                    onValueChange = { last4 = it.take(4) },
                    label = { Text(stringResource(R.string.cash_field_last4)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = upiVpa,
                    onValueChange = { upiVpa = it },
                    label = { Text(stringResource(R.string.cash_field_upi_vpa)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                onClick = {
                    onSubmit(name, bankName.ifBlank { null }, last4.ifBlank { null }, upiVpa.ifBlank { null })
                },
                enabled = !isSubmitting,
            ) { Text(stringResource(R.string.action_save)) }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun AccountLedgerDialog(
    ledger: FinancialAccountLedgerResponseDto,
    isLoading: Boolean,
    actionError: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onRefresh: (fromDate: String?, toDate: String?) -> Unit,
    onDismiss: () -> Unit,
) {
    var fromDate by remember(ledger.account?.id) { mutableStateOf("") }
    var toDate by remember(ledger.account?.id) { mutableStateOf("") }
    val entries = ledger.propertyEntries.orEmpty()

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(ledger.account?.name ?: stringResource(R.string.cash_view_ledger)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (isLoading) LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
                actionError?.let {
                    ApiErrorBanner(
                        error = it,
                        onDismiss = onDismissError,
                        screenContext = "Cash / Account Ledger",
                    )
                }
                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                    Text("${stringResource(R.string.cash_label_opening)}: ${Formatters.currency(ledger.openingBalance)}", style = MaterialTheme.typography.labelMedium)
                    Text("${stringResource(R.string.cash_label_closing)}: ${Formatters.currency(ledger.closingBalance)}", style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.Bold)
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    OutlinedTextField(
                        value = fromDate,
                        onValueChange = { fromDate = it },
                        label = { Text(stringResource(R.string.cash_field_from_date)) },
                        singleLine = true,
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = toDate,
                        onValueChange = { toDate = it },
                        label = { Text(stringResource(R.string.cash_field_to_date)) },
                        singleLine = true,
                        modifier = Modifier.weight(1f),
                    )
                }
                OutlinedButton(
                    onClick = { onRefresh(fromDate.ifBlank { null }, toDate.ifBlank { null }) },
                    enabled = !isLoading,
                ) {
                    Text(stringResource(R.string.action_refresh))
                }
                HorizontalDivider()
                if (entries.isEmpty()) {
                    Text(stringResource(R.string.cash_ledger_empty), style = MaterialTheme.typography.bodySmall)
                } else {
                    entries.forEach { entry ->
                        Column(modifier = Modifier.fillMaxWidth().padding(vertical = 4.dp)) {
                            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                                Text(entry.entryType.orEmpty(), style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.SemiBold)
                                Text(entry.entryDate.orEmpty(), style = MaterialTheme.typography.labelSmall)
                            }
                            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                                Text(
                                    text = "Dr ${Formatters.currency(entry.debit)} • Cr ${Formatters.currency(entry.credit)}",
                                    style = MaterialTheme.typography.bodySmall,
                                )
                                Text(
                                    text = Formatters.currency(entry.runningBalance),
                                    style = MaterialTheme.typography.bodySmall,
                                    fontWeight = FontWeight.Medium,
                                )
                            }
                            entry.notes?.takeIf { it.isNotBlank() }?.let {
                                Text(it, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                        HorizontalDivider()
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
        },
    )
}

@Composable
private fun CreateTransferDialog(
    transferableAccounts: List<FinancialAccountDto>,
    isSubmitting: Boolean,
    actionError: com.muhaasib.app.core.network.ApiError?,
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

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.cash_new_transfer)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                actionError?.let {
                    ApiErrorBanner(
                        error = it,
                        onDismiss = onDismissError,
                        screenContext = "Cash / New Transfer",
                    )
                }
                Text(stringResource(R.string.cash_field_from_account), style = MaterialTheme.typography.labelMedium)
                Box {
                    OutlinedButton(onClick = { fromMenuOpen = true }, modifier = Modifier.fillMaxWidth()) {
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
                    OutlinedButton(onClick = { toMenuOpen = true }, modifier = Modifier.fillMaxWidth()) {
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
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = transferDate,
                    onValueChange = { transferDate = it },
                    label = { Text(stringResource(R.string.cash_field_date_optional)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = reference,
                    onValueChange = { reference = it },
                    label = { Text(stringResource(R.string.cash_field_reference)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = notes,
                    onValueChange = { notes = it },
                    label = { Text(stringResource(R.string.cash_field_notes)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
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
            ) {
                Text(stringResource(R.string.cash_review_transfer))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun ConfirmTransferDialog(
    draft: TransferConfirmationDraft,
    isSubmitting: Boolean,
    actionError: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onConfirm: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.cash_confirm_transfer_title)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                actionError?.let {
                    ApiErrorBanner(
                        error = it,
                        onDismiss = onDismissError,
                        screenContext = "Cash / Confirm Transfer",
                    )
                }
                Text("${stringResource(R.string.cash_field_from_account)}: ${draft.fromAccount.name}")
                Text("${stringResource(R.string.cash_field_to_account)}: ${draft.toAccount.name}")
                Text(
                    "${stringResource(R.string.cash_field_amount)}: ${Formatters.currency(draft.amount)}",
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold,
                )
                draft.transferDate?.let { Text("Date: $it", style = MaterialTheme.typography.bodySmall) }
                draft.reference?.let { Text("Ref: $it", style = MaterialTheme.typography.bodySmall) }
                draft.notes?.let { Text("Notes: $it", style = MaterialTheme.typography.bodySmall) }
                Text(
                    text = stringResource(R.string.cash_transfers_note),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        },
        confirmButton = {
            Button(onClick = onConfirm, enabled = !isSubmitting) {
                Text(stringResource(R.string.cash_confirm_post_transfer))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_back)) }
        },
    )
}

@Composable
private fun TransferDetailDialog(
    transfer: InternalTransferDto,
    isOwner: Boolean,
    isSubmitting: Boolean,
    actionError: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onReverse: (reason: String, reversalDate: String?) -> Unit,
) {
    var reversalReason by remember(transfer.id) { mutableStateOf("") }
    var reversalDate by remember(transfer.id) { mutableStateOf("") }
    val canReverse = isOwner && transfer.isReversal != true && transfer.reversedByTransferId.isNullOrBlank()

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(transfer.transferNumber.orEmpty()) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                actionError?.let {
                    ApiErrorBanner(
                        error = it,
                        onDismiss = onDismissError,
                        screenContext = "Cash / Transfer Detail",
                    )
                }
                Text("${transfer.fromAccountName.orEmpty()} → ${transfer.toAccountName.orEmpty()}", fontWeight = FontWeight.SemiBold)
                Text(Formatters.currency(transfer.amount), style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                Text("Date: ${transfer.transferDate.orEmpty()}", style = MaterialTheme.typography.bodySmall)
                transfer.reference?.takeIf { it.isNotBlank() }?.let { Text("Ref: $it", style = MaterialTheme.typography.bodySmall) }
                transfer.notes?.takeIf { it.isNotBlank() }?.let { Text("Notes: $it", style = MaterialTheme.typography.bodySmall) }
                transfer.reversalReason?.takeIf { it.isNotBlank() }?.let { Text("Reversal reason: $it", style = MaterialTheme.typography.bodySmall) }

                if (canReverse) {
                    HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                    Text(stringResource(R.string.cash_reverse_transfer), style = MaterialTheme.typography.titleSmall)
                    OutlinedTextField(
                        value = reversalReason,
                        onValueChange = { reversalReason = it },
                        label = { Text(stringResource(R.string.cash_field_reason)) },
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = reversalDate,
                        onValueChange = { reversalDate = it },
                        label = { Text(stringResource(R.string.cash_field_date_optional)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Button(
                        onClick = { onReverse(reversalReason, reversalDate.ifBlank { null }) },
                        enabled = !isSubmitting,
                    ) {
                        Text(stringResource(R.string.cash_reverse_transfer))
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
        },
    )
}

@Composable
private fun OpenDailyCashSessionDialog(
    branchLabel: String,
    isSubmitting: Boolean,
    actionError: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (openingCashText: String, businessDate: String?, notes: String?) -> Unit,
) {
    var openingCash by remember { mutableStateOf("") }
    var businessDate by remember { mutableStateOf("") }
    var notes by remember { mutableStateOf("") }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.cash_open_day)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                actionError?.let {
                    ApiErrorBanner(
                        error = it,
                        onDismiss = onDismissError,
                        screenContext = "Cash / Open Day",
                    )
                }
                if (branchLabel.isNotBlank()) {
                    Text(branchLabel, style = MaterialTheme.typography.labelMedium)
                }
                OutlinedTextField(
                    value = openingCash,
                    onValueChange = { openingCash = it },
                    label = { Text(stringResource(R.string.cash_label_opening)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = businessDate,
                    onValueChange = { businessDate = it },
                    label = { Text(stringResource(R.string.cash_field_date_optional)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = notes,
                    onValueChange = { notes = it },
                    label = { Text(stringResource(R.string.cash_field_notes)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                onClick = { onSubmit(openingCash, businessDate.ifBlank { null }, notes.ifBlank { null }) },
                enabled = !isSubmitting,
            ) {
                Text(stringResource(R.string.cash_open_day))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun DailyCashSessionDetailDialog(
    detail: DailyCashSessionDetailDto,
    isOwner: Boolean,
    isLoading: Boolean,
    isSubmitting: Boolean,
    actionError: com.muhaasib.app.core.network.ApiError?,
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

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("${session.businessDate.orEmpty()} • ${session.branchName.orEmpty()}") },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (isLoading) LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
                actionError?.let {
                    ApiErrorBanner(
                        error = it,
                        onDismiss = onDismissError,
                        screenContext = "Cash / Daily Session",
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    StatusChip(localizedSessionStatus(session.status.orEmpty()))
                    Text(
                        "${stringResource(R.string.cash_label_opening)}: ${Formatters.currency(session.openingCash)}",
                        style = MaterialTheme.typography.labelMedium,
                    )
                }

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
                            modifier = Modifier.fillMaxWidth(),
                        )
                        previewDiscrepancy?.let { diff ->
                            Text(
                                text = "${stringResource(R.string.cash_label_discrepancy)}: ${Formatters.currency(diff)}",
                                style = MaterialTheme.typography.labelLarge,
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
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Button(
                            onClick = { onSubmitClosing(countedCash, discrepancyReason.ifBlank { null }) },
                            enabled = !isSubmitting,
                        ) {
                            Text(stringResource(R.string.cash_submit_closing))
                        }
                    }

                    CashSessionStatuses.PENDING_APPROVAL -> {
                        HorizontalDivider()
                        Text(
                            "${stringResource(R.string.cash_label_expected)}: ${Formatters.currency(session.expectedClosingCash)}",
                            style = MaterialTheme.typography.bodySmall,
                        )
                        Text(
                            "${stringResource(R.string.cash_label_counted)}: ${Formatters.currency(session.countedClosingCash)}",
                            style = MaterialTheme.typography.bodySmall,
                        )
                        Text(
                            "${stringResource(R.string.cash_label_discrepancy)}: ${Formatters.currency(session.discrepancyAmount)}",
                            style = MaterialTheme.typography.labelLarge,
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
                                modifier = Modifier.fillMaxWidth(),
                            )
                            Button(onClick = { onApprove(approvalNotes.ifBlank { null }) }, enabled = !isSubmitting) {
                                Text(stringResource(R.string.cash_approve_closing))
                            }
                            OutlinedTextField(
                                value = actionReason,
                                onValueChange = { actionReason = it },
                                label = { Text(stringResource(R.string.cash_field_reject_reason)) },
                                modifier = Modifier.fillMaxWidth(),
                            )
                            OutlinedButton(onClick = { onReject(actionReason) }, enabled = !isSubmitting) {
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
                            style = MaterialTheme.typography.bodySmall,
                        )
                        Text(
                            "${stringResource(R.string.cash_label_counted)}: ${Formatters.currency(session.countedClosingCash)}",
                            style = MaterialTheme.typography.bodySmall,
                        )
                        if (isOwner) {
                            OutlinedTextField(
                                value = actionReason,
                                onValueChange = { actionReason = it },
                                label = { Text(stringResource(R.string.cash_field_reopen_reason)) },
                                modifier = Modifier.fillMaxWidth(),
                            )
                            OutlinedButton(onClick = { onReopen(actionReason) }, enabled = !isSubmitting) {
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
                        Column(modifier = Modifier.fillMaxWidth().padding(vertical = 2.dp)) {
                            Text(evt.eventType.orEmpty(), style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.SemiBold)
                            evt.reason?.takeIf { it.isNotBlank() }?.let {
                                Text(it, style = MaterialTheme.typography.bodySmall)
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
        },
    )
}

@Composable
private fun CashMovementBreakdown(summary: CashMovementSummaryDto) {
    Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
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
        HorizontalDivider(modifier = Modifier.padding(vertical = 2.dp))
        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Text(stringResource(R.string.cash_label_expected), fontWeight = FontWeight.Bold, style = MaterialTheme.typography.bodyMedium)
            Text(Formatters.currency(summary.expectedClosingCash), fontWeight = FontWeight.Bold, style = MaterialTheme.typography.bodyMedium)
        }
    }
}

@Composable
private fun SummaryRow(label: String, amount: BigDecimal?) {
    if (amount == null || amount.compareTo(BigDecimal.ZERO) == 0) return
    Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        Text(label, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(Formatters.currency(amount), style = MaterialTheme.typography.bodySmall)
    }
}

@Composable
private fun localizedAccountType(type: String): String = when (type) {
    CashAccountTypes.SHOP_CASH -> stringResource(R.string.cash_type_shop_cash)
    CashAccountTypes.WORKER_CASH -> stringResource(R.string.cash_type_worker_cash)
    CashAccountTypes.BANK -> stringResource(R.string.cash_type_bank)
    CashAccountTypes.UPI -> stringResource(R.string.cash_type_upi)
    CashAccountTypes.CARD_CLEARING -> stringResource(R.string.cash_type_card_clearing)
    CashAccountTypes.PENDING_VERIFICATION_CLEARING -> stringResource(R.string.cash_type_pending_verification)
    CashAccountTypes.SUPPLIER_PAYABLES -> stringResource(R.string.cash_type_supplier_payables)
    CashAccountTypes.CUSTOMER_SAVINGS_LIABILITY -> stringResource(R.string.cash_type_customer_savings)
    else -> type
}

@Composable
private fun localizedSessionStatus(status: String): String = when (status) {
    CashSessionStatuses.OPEN -> stringResource(R.string.cash_status_open)
    CashSessionStatuses.PENDING_APPROVAL -> stringResource(R.string.cash_status_pending_approval)
    CashSessionStatuses.CLOSED -> stringResource(R.string.cash_status_closed)
    else -> status
}
