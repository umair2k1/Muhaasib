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
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowForward
import androidx.compose.material.icons.filled.AccountBalance
import androidx.compose.material.icons.filled.AccountBalanceWallet
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.CreditCard
import androidx.compose.material.icons.filled.HourglassTop
import androidx.compose.material.icons.filled.QrCode2
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Savings
import androidx.compose.material.icons.filled.Storefront
import androidx.compose.material3.Badge
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.PrimaryTabRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.DailyCashSessionDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.InternalTransferDto
import com.muhaasib.app.data.repository.CashAccountTypes
import com.muhaasib.app.data.repository.CashSessionStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.KpiCard
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLinearLoadingIndicator
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.MuhaasibThemeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.util.Locale

@OptIn(ExperimentalMaterial3Api::class)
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

    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

    LaunchedEffect(state.actionSuccessSeq) {
        if (state.actionSuccessSeq > 0L) {
            showCreateAccountDialog = false
            editingAccount = null
            showCreateTransferDialog = false
            showOpenSessionDialog = false
        }
    }

    Column(modifier = Modifier.fillMaxSize()) {
        // Subtle branch chip & refresh row (title lives in the single root TopAppBar)
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            state.activeBranch?.let { branch ->
                StatusPill(
                    text = "${branch.name} (${branch.code})",
                    tone = StatusTone.NEUTRAL,
                    icon = Icons.Default.Storefront,
                )
            } ?: Spacer(modifier = Modifier.weight(1f))
            IconButton(
                onClick = onRefresh,
                enabled = !state.isLoading,
                modifier = Modifier.size(48.dp),
            ) {
                if (state.isLoading) {
                    MuhaasibLoadingIndicator(size = 20.dp)
                } else {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        }

        if (state.isLoading || state.isSubmitting) {
            MuhaasibLinearLoadingIndicator()
        }

        state.error?.let { err ->
            ApiErrorBanner(
                error = err,
                onDismiss = onDismissError,
                actionLabel = stringResource(R.string.action_retry),
                onAction = onRefresh,
                screenContext = "Cash & Daily Close",
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
            )
        }

        val tabs = CashTab.entries
        PrimaryTabRow(selectedTabIndex = state.selectedTab.ordinal) {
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
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            Text(
                                text = stringResource(labelRes),
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                            if (tab == CashTab.DAILY_CLOSE && state.pendingApprovalCount > 0) {
                                Badge {
                                    Text(
                                        text = state.pendingApprovalCount.toString(),
                                        style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                    )
                                }
                            }
                        }
                    },
                )
            }
        }

        PullToRefreshBox(
            isRefreshing = state.isLoading && (state.accounts.isNotEmpty() || state.transfers.isNotEmpty() || state.sessions.isNotEmpty()),
            onRefresh = onRefresh,
            modifier = Modifier
                .weight(1f)
                .fillMaxWidth(),
        ) {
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
                    locale = activeLocale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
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
                    locale = activeLocale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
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
    }

    if (showCreateAccountDialog) {
        CreateFinancialAccountSheet(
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
        EditFinancialAccountSheet(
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
        AccountLedgerSheet(
            ledger = ledger,
            locale = activeLocale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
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
        CreateTransferSheet(
            transferableAccounts = state.transferableAccounts,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showCreateTransferDialog = false },
            onContinueToConfirm = onPrepareTransfer,
        )
    }

    state.pendingTransferConfirmation?.let { draft ->
        ConfirmTransferSheet(
            draft = draft,
            locale = activeLocale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = onDismissTransferConfirmation,
            onConfirm = onConfirmTransfer,
        )
    }

    state.selectedTransfer?.let { transfer ->
        TransferDetailSheet(
            transfer = transfer,
            locale = activeLocale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
            isOwner = state.isOwner,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = onCloseTransferDetail,
            onReverse = { reason, date -> onReverseTransfer(transfer, reason, date) },
        )
    }

    if (showOpenSessionDialog) {
        OpenDailyCashSessionSheet(
            branchLabel = state.activeBranch?.let { "${it.name} (${it.code})" }.orEmpty(),
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showOpenSessionDialog = false },
            onSubmit = onOpenDailySession,
        )
    }

    state.selectedSessionDetail?.let { detail ->
        val session = detail.session
        if (session != null) {
            DailyCashSessionDetailSheet(
                detail = detail,
                locale = activeLocale,
                todayLabel = todayLabel,
                yesterdayLabel = yesterdayLabel,
                isOwner = state.isOwner,
                isLoading = state.isLoadingSessionDetail,
                isSubmitting = state.isSubmitting,
                actionError = state.actionError,
                onDismissError = onDismissActionError,
                onDismiss = onCloseSessionDetail,
                onSubmitClosing = { counted, reason ->
                    onSubmitClosing(
                        session,
                        counted,
                        reason,
                        detail.liveCashCalculation?.expectedClosingCash,
                    )
                },
                onApprove = { notes -> onApproveClosing(session, notes) },
                onReject = { reason -> onRejectClosing(session, reason) },
                onReopen = { reason -> onReopenSession(session, reason) },
            )
        }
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
    val activeTransferableTotal = remember(transferable) {
        transferable.filter { it.isActive != false }
            .fold(BigDecimal.ZERO) { acc, acct -> acc.add(acct.balance ?: BigDecimal.ZERO) }
    }

    if (state.isLoading && state.accounts.isEmpty()) {
        SkeletonListPlaceholder(rowCount = 5)
        return
    }

    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (transferable.isNotEmpty()) {
            item(key = "hero-total") {
                KpiCard(
                    label = stringResource(R.string.cash_total_transferable),
                    value = Formatters.currency(activeTransferableTotal),
                    supportingText = stringResource(R.string.cash_section_transferable),
                    icon = Icons.Default.AccountBalanceWallet,
                    tone = StatusTone.PRIMARY,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        }

        item(key = "controls") {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                FilterChip(
                    selected = state.includeInactiveAccounts,
                    onClick = { onSetIncludeInactive(!state.includeInactiveAccounts) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.cash_show_inactive), maxLines = 1, softWrap = false) },
                )
                if (state.isOwner) {
                    Spacer(Modifier.weight(1f))
                    OutlinedButton(
                        onClick = onEnsureDefaultAccounts,
                        enabled = !state.isSubmitting,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.cash_ensure_defaults), maxLines = 1, softWrap = false)
                    }
                    Button(
                        onClick = onOpenCreateDialog,
                        enabled = !state.isSubmitting,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.cash_new_account), maxLines = 1, softWrap = false)
                    }
                }
            }
        }

        if (state.accounts.isEmpty() && !state.isLoading) {
            item(key = "empty") {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_accounts,
                    title = stringResource(R.string.cash_accounts_empty),
                    message = stringResource(R.string.cash_accounts_empty_cta_subtitle),
                    actionLabel = if (state.isOwner) stringResource(R.string.cash_ensure_defaults) else null,
                    onAction = if (state.isOwner) onEnsureDefaultAccounts else null,
                )
            }
        }

        if (transferable.isNotEmpty()) {
            item(key = "sec-transferable") {
                Text(
                    text = stringResource(R.string.cash_section_transferable),
                    style = MaterialTheme.typography.labelLarge,
                    color = MaterialTheme.colorScheme.primary,
                    modifier = Modifier.padding(start = 4.dp, top = 4.dp),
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
            item(key = "sec-specialized") {
                Text(
                    text = stringResource(R.string.cash_section_specialized),
                    style = MaterialTheme.typography.labelLarge,
                    color = MaterialTheme.colorScheme.secondary,
                    modifier = Modifier.padding(start = 4.dp, top = 8.dp),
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
    val semantic = MuhaasibThemeTokens.semanticColors
    val cs = MaterialTheme.colorScheme
    val container = when {
        account.isActive == false -> cs.surfaceContainerLowest.copy(alpha = 0.7f)
        isPendingClearing -> semantic.warningContainer.copy(alpha = 0.45f)
        else -> cs.surfaceContainerLow
    }

    Surface(
        shape = MaterialTheme.shapes.large,
        color = container,
        modifier = Modifier
            .fillMaxWidth()
            .clip(MaterialTheme.shapes.large)
            .clickable(onClick = onViewLedger),
    ) {
        Column(
            modifier = Modifier.padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(12.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = if (isPendingClearing) semantic.warningContainer else cs.primaryContainer,
                    modifier = Modifier.size(44.dp),
                ) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(
                            imageVector = accountTypeIcon(account.accountType.orEmpty()),
                            contentDescription = null,
                            tint = if (isPendingClearing) semantic.onWarningContainer else cs.onPrimaryContainer,
                            modifier = Modifier.size(22.dp),
                        )
                    }
                }
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = account.name.orEmpty(),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Text(
                        text = buildString {
                            append(account.code.orEmpty())
                            account.branchName?.takeIf { it.isNotBlank() }?.let { append(" • $it") }
                            account.ownerUserName?.takeIf { it.isNotBlank() }?.let { append(" • $it") }
                        },
                        style = MaterialTheme.typography.bodySmall,
                        color = cs.onSurfaceVariant,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
                CurrencyText(
                    amount = account.balance,
                    style = MaterialTheme.typography.titleMedium,
                )
            }

            Row(
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                StatusPill(
                    text = localizedAccountType(account.accountType.orEmpty()),
                    tone = if (isPendingClearing) StatusTone.WARNING else StatusTone.INFO,
                )
                if (account.isActive == false) {
                    StatusPill(stringResource(R.string.settings_branch_status_inactive), tone = StatusTone.NEUTRAL)
                }
                if (account.isSystem == true) {
                    StatusPill(stringResource(R.string.cash_badge_system), tone = StatusTone.NEUTRAL)
                }
            }

            val detailLine = listOfNotNull(
                account.bankName?.takeIf { it.isNotBlank() },
                account.accountNumberLast4?.takeIf { it.isNotBlank() }?.let { "••••$it" },
                account.upiVpa?.takeIf { it.isNotBlank() },
            ).joinToString(" • ")
            if (detailLine.isNotEmpty()) {
                Text(
                    text = detailLine,
                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                    color = cs.onSurfaceVariant,
                )
            }

            if (isPendingClearing) {
                Text(
                    text = stringResource(R.string.cash_pending_clearing_note),
                    style = MaterialTheme.typography.labelSmall,
                    color = semantic.onWarningContainer,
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
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onOpenCreateDialog: () -> Unit,
    onOpenTransferDetail: (String) -> Unit,
) {
    if (state.isLoading && state.transfers.isEmpty()) {
        SkeletonListPlaceholder(rowCount = 4)
        return
    }

    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        item(key = "header") {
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
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.cash_new_transfer), maxLines = 1, softWrap = false)
                    }
                }
            }
        }

        if (state.transfers.isEmpty() && !state.isLoading) {
            item(key = "empty") {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_inbox,
                    title = stringResource(R.string.cash_transfers_empty),
                    message = stringResource(R.string.cash_transfers_note),
                )
            }
        }

        items(state.transfers, key = { it.id ?: it.transferNumber.orEmpty() }) { transfer ->
            Surface(
                shape = MaterialTheme.shapes.large,
                color = MaterialTheme.colorScheme.surfaceContainerLow,
                modifier = Modifier
                    .fillMaxWidth()
                    .clip(MaterialTheme.shapes.large)
                    .clickable { transfer.id?.let(onOpenTransferDetail) },
            ) {
                Column(
                    modifier = Modifier.padding(16.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = transfer.transferNumber.orEmpty(),
                            style = MaterialTheme.typography.labelLarge.withTabularNumerals(),
                            fontWeight = FontWeight.SemiBold,
                        )
                        CurrencyText(
                            amount = transfer.amount,
                            style = MaterialTheme.typography.titleMedium,
                        )
                    }
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Text(
                            text = transfer.fromAccountName.orEmpty(),
                            style = MaterialTheme.typography.bodyMedium,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f, fill = false),
                        )
                        Icon(
                            imageVector = Icons.AutoMirrored.Filled.ArrowForward,
                            contentDescription = null,
                            tint = MaterialTheme.colorScheme.primary,
                            modifier = Modifier.size(16.dp),
                        )
                        Text(
                            text = transfer.toAccountName.orEmpty(),
                            style = MaterialTheme.typography.bodyMedium,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f, fill = false),
                        )
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = MuhaasibDateFormatters.friendlyDate(
                                isoDate = transfer.transferDate,
                                locale = locale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                            ),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        transfer.reference?.takeIf { it.isNotBlank() }?.let {
                            Text(
                                text = "• ${stringResource(R.string.sync_ref_label, it)}",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                        if (transfer.isReversal == true) {
                            StatusPill(stringResource(R.string.cash_badge_reversal), tone = StatusTone.WARNING)
                        } else if (!transfer.reversedByTransferId.isNullOrBlank()) {
                            StatusPill(stringResource(R.string.cash_badge_reversed), tone = StatusTone.NEUTRAL)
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
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onOpenNewSessionDialog: () -> Unit,
    onOpenSessionDetail: (String) -> Unit,
) {
    if (state.isLoading && state.sessions.isEmpty()) {
        SkeletonListPlaceholder(rowCount = 4)
        return
    }

    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        item(key = "header") {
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
                Button(
                    onClick = onOpenNewSessionDialog,
                    enabled = !state.isSubmitting && state.activeBranch != null,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.cash_open_day), maxLines = 1, softWrap = false)
                }
            }
        }

        if (state.sessions.isEmpty() && !state.isLoading) {
            item(key = "empty") {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_accounts,
                    title = stringResource(R.string.cash_sessions_empty),
                    message = stringResource(R.string.cash_daily_close_note),
                    actionLabel = if (state.activeBranch != null) stringResource(R.string.cash_open_day) else null,
                    onAction = if (state.activeBranch != null) onOpenNewSessionDialog else null,
                )
            }
        }

        items(state.sessions, key = { it.id ?: "${it.branchId}-${it.businessDate}" }) { session ->
            val semantic = MuhaasibThemeTokens.semanticColors
            val container = when (session.status) {
                CashSessionStatuses.PENDING_APPROVAL -> semantic.warningContainer.copy(alpha = 0.45f)
                else -> MaterialTheme.colorScheme.surfaceContainerLow
            }
            Surface(
                shape = MaterialTheme.shapes.large,
                color = container,
                modifier = Modifier
                    .fillMaxWidth()
                    .clip(MaterialTheme.shapes.large)
                    .clickable { session.id?.let(onOpenSessionDetail) },
            ) {
                Column(
                    modifier = Modifier.padding(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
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
                                style = MaterialTheme.typography.titleSmall,
                                fontWeight = FontWeight.SemiBold,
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
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(
                            text = "${stringResource(R.string.cash_label_opening)}: ${Formatters.currency(session.openingCash)}",
                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        )
                        session.countedClosingCash?.let { counted ->
                            Text(
                                text = "${stringResource(R.string.cash_label_counted)}: ${Formatters.currency(counted)}",
                                style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                            )
                        }
                    }
                    session.discrepancyAmount?.takeIf { it.compareTo(BigDecimal.ZERO) != 0 }?.let { disc ->
                        Text(
                            text = "${stringResource(R.string.cash_label_discrepancy)}: ${Formatters.currency(disc)}",
                            style = MaterialTheme.typography.labelMedium.withTabularNumerals(),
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

internal fun accountTypeIcon(type: String): ImageVector = when (type) {
    CashAccountTypes.SHOP_CASH -> Icons.Default.Storefront
    CashAccountTypes.WORKER_CASH -> Icons.Default.AccountBalanceWallet
    CashAccountTypes.BANK -> Icons.Default.AccountBalance
    CashAccountTypes.UPI -> Icons.Default.QrCode2
    CashAccountTypes.CARD_CLEARING -> Icons.Default.CreditCard
    CashAccountTypes.PENDING_VERIFICATION_CLEARING -> Icons.Default.HourglassTop
    CashAccountTypes.CUSTOMER_SAVINGS_LIABILITY -> Icons.Default.Savings
    else -> Icons.Default.AccountBalanceWallet
}

@Composable
internal fun localizedAccountType(type: String): String = when (type) {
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
internal fun localizedSessionStatus(status: String): String = when (status) {
    CashSessionStatuses.OPEN -> stringResource(R.string.cash_status_open)
    CashSessionStatuses.PENDING_APPROVAL -> stringResource(R.string.cash_status_pending_approval)
    CashSessionStatuses.CLOSED -> stringResource(R.string.cash_status_closed)
    else -> status
}

internal fun sessionStatusTone(status: String): StatusTone = when (status) {
    CashSessionStatuses.OPEN -> StatusTone.INFO
    CashSessionStatuses.PENDING_APPROVAL -> StatusTone.WARNING
    CashSessionStatuses.CLOSED -> StatusTone.SUCCESS
    else -> StatusTone.NEUTRAL
}
