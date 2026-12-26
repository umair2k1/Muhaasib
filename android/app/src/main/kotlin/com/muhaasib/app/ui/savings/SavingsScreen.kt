package com.muhaasib.app.ui.savings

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
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.CardGiftcard
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Discount
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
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
import androidx.compose.material3.ScrollableTabRow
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
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.CustomerSavingsAccountDto
import com.muhaasib.app.api.generated.models.CustomerSavingsLedgerEntryDto
import com.muhaasib.app.api.generated.models.CustomerSavingsSummaryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.ProductDto
import com.muhaasib.app.api.generated.models.ProductVariantDto
import com.muhaasib.app.api.generated.models.SavingsGiftDto
import com.muhaasib.app.api.generated.models.SavingsSchemePolicyDto
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.ApprovalOperationTypes
import com.muhaasib.app.data.repository.SavingsAccountStatuses
import com.muhaasib.app.data.repository.SavingsGiftTypes
import com.muhaasib.app.data.repository.SavingsLedgerEntryTypes
import com.muhaasib.app.data.repository.SavingsLimits
import com.muhaasib.app.data.repository.SavingsPaymentModes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.Formatters
import java.math.BigDecimal

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SavingsScreen(
    state: SavingsUiState,
    onSelectTab: (SavingsTab) -> Unit,
    onRefreshAll: () -> Unit,
    onSyncCustomers: () -> Unit,
    onStatusFilterChanged: (String?) -> Unit,
    onSearchQueryChanged: (String) -> Unit,
    onApplySearch: () -> Unit,
    onOpenCustomerDetail: (String, String?) -> Unit,
    onCloseCustomerDetail: () -> Unit,
    onUpdateLedgerDateFilter: (String, String) -> Unit,
    onApplyLedgerDateFilter: () -> Unit,
    onOpenEnrollDialog: (String) -> Unit,
    onUpdateEnrollCustomer: (String) -> Unit,
    onDismissEnrollDialog: () -> Unit,
    onDiscardEnrollRetry: () -> Unit = {},
    onSubmitEnroll: (String?, Boolean) -> Unit,
    onOpenCloseDialog: (CustomerSavingsSummaryDto) -> Unit,
    onUpdateCloseReason: (String) -> Unit,
    onDismissCloseDialog: () -> Unit,
    onDiscardCloseRetry: () -> Unit = {},
    onSubmitCloseAccount: () -> Unit,
    onOpenDepositDialog: (CustomerSavingsSummaryDto) -> Unit,
    onUpdateDepositDraft: ((SavingsDepositDraft) -> SavingsDepositDraft) -> Unit,
    onDismissDepositDialog: () -> Unit,
    onDiscardDepositRetry: () -> Unit,
    onSubmitDeposit: () -> Unit,
    onOpenBonusDialog: (CustomerSavingsSummaryDto) -> Unit,
    onUpdateBonusDraft: ((SavingsBonusDraft) -> SavingsBonusDraft) -> Unit,
    onDismissBonusDialog: () -> Unit,
    onDiscardBonusRetry: () -> Unit,
    onSubmitBonus: () -> Unit,
    onOpenWithdrawalDialog: (CustomerSavingsSummaryDto) -> Unit,
    onUpdateWithdrawalDraft: ((SavingsWithdrawalDraft) -> SavingsWithdrawalDraft) -> Unit,
    onDismissWithdrawalDialog: () -> Unit,
    onDiscardWithdrawalRetry: () -> Unit,
    onSubmitWithdrawal: (Boolean) -> Unit,
    onOpenTransferDialog: (CustomerSavingsSummaryDto) -> Unit,
    onUpdateTransferDraft: ((SavingsTransferDraft) -> SavingsTransferDraft) -> Unit,
    onDismissTransferDialog: () -> Unit,
    onDiscardTransferRetry: () -> Unit,
    onSubmitTransfer: (Boolean) -> Unit,
    onOpenUdhaarSettlementDialog: (CustomerSavingsSummaryDto) -> Unit,
    onUpdateUdhaarSettlementDraft: ((SavingsUdhaarSettlementDraft) -> SavingsUdhaarSettlementDraft) -> Unit,
    onDismissUdhaarSettlementDialog: () -> Unit,
    onDiscardUdhaarSettlementRetry: () -> Unit,
    onSubmitUdhaarSettlement: (Boolean) -> Unit,
    onOpenGiftDialog: (String, String) -> Unit,
    onUpdateGiftDraft: ((SavingsGiftDraft) -> SavingsGiftDraft) -> Unit,
    onDismissGiftDialog: () -> Unit,
    onDiscardGiftRetry: () -> Unit,
    onSubmitGift: () -> Unit,
    onSetGiftsCustomerFilter: (String?) -> Unit,
    onSetApprovalDecisionFilter: (String?) -> Unit,
    onSetApprovalOperationFilter: (String?) -> Unit,
    onLoadMoreApprovals: () -> Unit = {},
    onExecuteApprovedRequest: (ApprovalRequestDto) -> Unit,
    onOpenPolicyDialog: () -> Unit,
    onUpdatePolicyDraft: ((SavingsPolicyDraft) -> SavingsPolicyDraft) -> Unit,
    onDismissPolicyDialog: () -> Unit,
    onDiscardPolicyRetry: () -> Unit = {},
    onSubmitPolicy: () -> Unit,
    onLoadProducts: (String?) -> Unit,
    onLoadMoreProducts: () -> Unit = {},
    onLoadVariantsForProduct: (String) -> Unit,
    onOpenSpecialPriceDialog: (ProductDto, ProductVariantDto?) -> Unit,
    onUpdateSpecialPriceText: (String) -> Unit,
    onDismissSpecialPriceDialog: () -> Unit,
    onDiscardSpecialPriceRetry: () -> Unit = {},
    onSubmitSpecialPrice: (Boolean) -> Unit,
    onDismissAccountsError: () -> Unit,
    onDismissDetailError: () -> Unit,
    onDismissGiftsError: () -> Unit,
    onDismissApprovalsError: () -> Unit,
    onDismissPolicyError: () -> Unit,
    onDismissProductsError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val savingsFabSpec = when (state.selectedTab) {
        SavingsTab.ACCOUNTS -> RootFabSpec(
            icon = Icons.Default.Add,
            contentDescription = stringResource(R.string.savings_enroll_button),
            onClick = { onOpenEnrollDialog("") },
        )
        SavingsTab.GIFTS -> RootFabSpec(
            icon = Icons.Default.CardGiftcard,
            contentDescription = stringResource(R.string.savings_record_gift_button),
            onClick = { onOpenGiftDialog("", "") },
        )
        else -> null
    }
    ScreenFabContainer(
        modifier = modifier.fillMaxSize(),
        fabSpec = savingsFabSpec,
    ) {
        Column(
            modifier = Modifier.fillMaxSize(),
        ) {
            SavingsPolicyBanner(
                policy = state.policy,
                isOwner = state.isOwner,
                onRefresh = onRefreshAll,
                onEditPolicy = onOpenPolicyDialog,
            )

            ScrollableTabRow(selectedTabIndex = state.selectedTab.ordinal) {
                Tab(
                    selected = state.selectedTab == SavingsTab.ACCOUNTS,
                    onClick = { onSelectTab(SavingsTab.ACCOUNTS) },
                    text = { Text(stringResource(R.string.savings_tab_accounts)) },
                )
                Tab(
                    selected = state.selectedTab == SavingsTab.GIFTS,
                    onClick = { onSelectTab(SavingsTab.GIFTS) },
                    text = { Text(stringResource(R.string.savings_tab_gifts)) },
                )
                Tab(
                    selected = state.selectedTab == SavingsTab.APPROVALS,
                    onClick = { onSelectTab(SavingsTab.APPROVALS) },
                    text = { Text(stringResource(R.string.savings_tab_approvals)) },
                )
                Tab(
                    selected = state.selectedTab == SavingsTab.POLICY,
                    onClick = { onSelectTab(SavingsTab.POLICY) },
                    text = { Text(stringResource(R.string.savings_tab_policy)) },
                )
            }

            if (state.actionError != null) {
                ApiErrorBanner(
                    error = state.actionError,
                    onDismiss = onDismissActionError,
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp),
                )
            }

            when (state.selectedTab) {
                SavingsTab.ACCOUNTS -> AccountsTabContent(
                    state = state,
                    onStatusFilterChanged = onStatusFilterChanged,
                    onSearchQueryChanged = onSearchQueryChanged,
                    onApplySearch = onApplySearch,
                    onOpenCustomerDetail = onOpenCustomerDetail,
                    onDismissError = onDismissAccountsError,
                    modifier = Modifier.weight(1f),
                )
                SavingsTab.GIFTS -> GiftsTabContent(
                    state = state,
                    onSetCustomerFilter = onSetGiftsCustomerFilter,
                    onDismissError = onDismissGiftsError,
                    modifier = Modifier.weight(1f),
                )
                SavingsTab.APPROVALS -> ApprovalsTabContent(
                    state = state,
                    onSetDecisionFilter = onSetApprovalDecisionFilter,
                    onSetOperationFilter = onSetApprovalOperationFilter,
                    onLoadMore = onLoadMoreApprovals,
                    onExecuteApproved = onExecuteApprovedRequest,
                    onDismissError = onDismissApprovalsError,
                    modifier = Modifier.weight(1f),
                )
                SavingsTab.POLICY -> PolicyTabContent(
                    state = state,
                    onOpenPolicyDialog = onOpenPolicyDialog,
                    onLoadProducts = onLoadProducts,
                    onLoadMoreProducts = onLoadMoreProducts,
                    onOpenSpecialPriceDialog = onOpenSpecialPriceDialog,
                    onDismissPolicyError = onDismissPolicyError,
                    onDismissProductsError = onDismissProductsError,
                    modifier = Modifier.weight(1f),
                )
            }
        }
    }

    // Selected customer detail / ledger modal
    if (state.selectedCustomerId != null) {
        CustomerSavingsDetailDialog(
            state = state,
            onDismiss = onCloseCustomerDetail,
            onRefresh = { onOpenCustomerDetail(state.selectedCustomerId, state.selectedCustomerNameHint) },
            onEnrollCustomer = { onSubmitEnroll(state.selectedCustomerId, false) },
            onReopenAccount = { onSubmitEnroll(state.selectedCustomerId, true) },
            onUpdateDateFilter = onUpdateLedgerDateFilter,
            onApplyDateFilter = onApplyLedgerDateFilter,
            onOpenDeposit = onOpenDepositDialog,
            onOpenBonus = onOpenBonusDialog,
            onOpenWithdrawal = onOpenWithdrawalDialog,
            onOpenTransfer = onOpenTransferDialog,
            onOpenSettleUdhaar = onOpenUdhaarSettlementDialog,
            onOpenGift = onOpenGiftDialog,
            onOpenClose = onOpenCloseDialog,
            onDismissError = onDismissDetailError,
        )
    }

    state.enrollDraft?.let { draft ->
        EnrollCustomerDialog(
            draft = draft,
            customers = state.customers,
            isSubmitting = state.isSubmittingAction,
            onCustomerChanged = onUpdateEnrollCustomer,
            onSyncCustomers = onSyncCustomers,
            onDiscardRetry = onDiscardEnrollRetry,
            onDismiss = onDismissEnrollDialog,
            onSubmit = { onSubmitEnroll(null, false) },
        )
    }

    state.closeDraft?.let { draft ->
        CloseSavingsAccountDialog(
            draft = draft,
            isSubmitting = state.isSubmittingAction,
            onReasonChanged = onUpdateCloseReason,
            onDiscardRetry = onDiscardCloseRetry,
            onDismiss = onDismissCloseDialog,
            onSubmit = onSubmitCloseAccount,
        )
    }

    state.depositDraft?.let { draft ->
        SavingsDepositDialog(
            draft = draft,
            branches = state.branches,
            paymentAccounts = state.paymentAccounts,
            isSubmitting = state.isSubmittingAction,
            onUpdate = onUpdateDepositDraft,
            onDismiss = onDismissDepositDialog,
            onDiscardRetry = onDiscardDepositRetry,
            onSubmit = onSubmitDeposit,
        )
    }

    state.bonusDraft?.let { draft ->
        SavingsBonusDialog(
            draft = draft,
            branches = state.branches,
            isSubmitting = state.isSubmittingAction,
            onUpdate = onUpdateBonusDraft,
            onDismiss = onDismissBonusDialog,
            onDiscardRetry = onDiscardBonusRetry,
            onSubmit = onSubmitBonus,
        )
    }

    state.withdrawalDraft?.let { draft ->
        SavingsWithdrawalDialog(
            draft = draft,
            isOwner = state.isOwner,
            branches = state.branches,
            paymentAccounts = state.paymentAccounts,
            isSubmitting = state.isSubmittingAction,
            onUpdate = onUpdateWithdrawalDraft,
            onDismiss = onDismissWithdrawalDialog,
            onDiscardRetry = onDiscardWithdrawalRetry,
            onSubmit = onSubmitWithdrawal,
        )
    }

    state.transferDraft?.let { draft ->
        SavingsTransferDialog(
            draft = draft,
            isOwner = state.isOwner,
            customers = state.customers,
            branches = state.branches,
            isSubmitting = state.isSubmittingAction,
            onUpdate = onUpdateTransferDraft,
            onDismiss = onDismissTransferDialog,
            onDiscardRetry = onDiscardTransferRetry,
            onSubmit = onSubmitTransfer,
        )
    }

    state.udhaarSettlementDraft?.let { draft ->
        SavingsUdhaarSettlementDialog(
            draft = draft,
            isOwner = state.isOwner,
            branches = state.branches,
            isSubmitting = state.isSubmittingAction,
            onUpdate = onUpdateUdhaarSettlementDraft,
            onDismiss = onDismissUdhaarSettlementDialog,
            onDiscardRetry = onDiscardUdhaarSettlementRetry,
            onSubmit = onSubmitUdhaarSettlement,
        )
    }

    state.giftDraft?.let { draft ->
        SavingsGiftDialog(
            draft = draft,
            customers = state.customers,
            branches = state.branches,
            products = state.products,
            productsSearchQuery = state.productsSearchQuery,
            productsHasMore = state.productsHasMore,
            isLoadingProducts = state.isLoadingProducts,
            variantsByProductId = state.variantsByProductId,
            isSubmitting = state.isSubmittingAction,
            onSearchProducts = onLoadProducts,
            onLoadMoreProducts = onLoadMoreProducts,
            onLoadVariants = onLoadVariantsForProduct,
            onUpdate = onUpdateGiftDraft,
            onDismiss = onDismissGiftDialog,
            onDiscardRetry = onDiscardGiftRetry,
            onSubmit = onSubmitGift,
        )
    }

    state.policyDraft?.let { draft ->
        SavingsPolicyEditDialog(
            draft = draft,
            isSubmitting = state.isSubmittingAction,
            onUpdate = onUpdatePolicyDraft,
            onDiscardRetry = onDiscardPolicyRetry,
            onDismiss = onDismissPolicyDialog,
            onSubmit = onSubmitPolicy,
        )
    }

    state.specialPriceDraft?.let { draft ->
        SavingsSpecialPriceDialog(
            draft = draft,
            isSubmitting = state.isSubmittingAction,
            onPriceChanged = onUpdateSpecialPriceText,
            onDiscardRetry = onDiscardSpecialPriceRetry,
            onDismiss = onDismissSpecialPriceDialog,
            onSave = { onSubmitSpecialPrice(false) },
            onClear = { onSubmitSpecialPrice(true) },
        )
    }
}

@Composable
private fun SavingsPolicyBanner(
    policy: SavingsSchemePolicyDto,
    isOwner: Boolean,
    onRefresh: () -> Unit,
    onEditPolicy: () -> Unit,
) {
    val pct = policy.benefitDiscountPercent ?: SavingsLimits.DEFAULT_BENEFIT_DISCOUNT_PERCENT
    val stackingLabel = if (policy.allowDiscountStacking == true) {
        stringResource(R.string.savings_benefit_stackable)
    } else {
        stringResource(R.string.savings_benefit_non_stackable)
    }
    Card(
        modifier = Modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 6.dp),
        colors = CardDefaults.cardColors(
            containerColor = MaterialTheme.colorScheme.secondaryContainer,
        ),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Icon(
                imageVector = Icons.Default.Discount,
                contentDescription = null,
                tint = MaterialTheme.colorScheme.onSecondaryContainer,
            )
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = stringResource(R.string.savings_benefit_banner_title, pct.stripTrailingZeros().toPlainString(), stackingLabel),
                    style = MaterialTheme.typography.labelLarge,
                    fontWeight = FontWeight.SemiBold,
                    color = MaterialTheme.colorScheme.onSecondaryContainer,
                )
                Text(
                    text = stringResource(R.string.savings_separation_disclaimer),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSecondaryContainer,
                )
            }
            if (isOwner) {
                IconButton(onClick = onEditPolicy) {
                    Icon(Icons.Default.Edit, contentDescription = stringResource(R.string.savings_edit_policy_button))
                }
            }
            IconButton(onClick = onRefresh) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }
    }
}

@Composable
private fun AccountsTabContent(
    state: SavingsUiState,
    onStatusFilterChanged: (String?) -> Unit,
    onSearchQueryChanged: (String) -> Unit,
    onApplySearch: () -> Unit,
    onOpenCustomerDetail: (String, String?) -> Unit,
    onDismissError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        if (state.accountsError != null) {
            ApiErrorBanner(error = state.accountsError, onDismiss = onDismissError)
        }
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            FilterChip(
                selected = state.statusFilter == SavingsAccountStatuses.ACTIVE,
                onClick = { onStatusFilterChanged(SavingsAccountStatuses.ACTIVE) },
                label = { Text(stringResource(R.string.savings_status_active)) },
            )
            FilterChip(
                selected = state.statusFilter == SavingsAccountStatuses.CLOSED,
                onClick = { onStatusFilterChanged(SavingsAccountStatuses.CLOSED) },
                label = { Text(stringResource(R.string.savings_status_closed)) },
            )
            FilterChip(
                selected = state.statusFilter == null,
                onClick = { onStatusFilterChanged(null) },
                label = { Text(stringResource(R.string.savings_filter_all)) },
            )
        }
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            OutlinedTextField(
                value = state.searchQuery,
                onValueChange = onSearchQueryChanged,
                placeholder = { Text(stringResource(R.string.savings_search_hint)) },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                singleLine = true,
                modifier = Modifier.weight(1f),
            )
            OutlinedButton(onClick = onApplySearch) {
                Text(stringResource(R.string.action_search))
            }
        }
        if (state.isLoadingAccounts && state.accounts.isEmpty()) {
            Box(modifier = Modifier.fillMaxWidth().padding(24.dp), contentAlignment = Alignment.Center) {
                CircularProgressIndicator()
            }
        } else if (state.accounts.isEmpty()) {
            Text(
                text = stringResource(R.string.savings_no_accounts),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.padding(vertical = 16.dp),
            )
        } else {
            LazyColumn(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                items(state.accounts, key = { it.id ?: it.customerId.orEmpty() }) { account ->
                    SavingsAccountCard(
                        account = account,
                        onClick = {
                            val cId = account.customerId ?: return@SavingsAccountCard
                            onOpenCustomerDetail(cId, account.customerName)
                        },
                    )
                }
            }
        }
    }
}

@Composable
private fun SavingsAccountCard(
    account: CustomerSavingsAccountDto,
    onClick: () -> Unit,
) {
    val savingsBalance = account.balance ?: BigDecimal.ZERO
    val udhaarBalance = account.udhaarBalance ?: BigDecimal.ZERO
    Card(
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(account.customerName.orEmpty(), fontWeight = FontWeight.SemiBold)
                    if (!account.customerPhone.isNullOrBlank()) {
                        Text(account.customerPhone, style = MaterialTheme.typography.bodySmall)
                    }
                }
                AssistChip(
                    onClick = onClick,
                    label = {
                        Text(
                            if (account.status.equals(SavingsAccountStatuses.CLOSED, ignoreCase = true)) {
                                stringResource(R.string.savings_status_closed)
                            } else {
                                stringResource(R.string.savings_status_active)
                            },
                        )
                    },
                )
            }
            HorizontalDivider()
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Column {
                    Text(
                        text = stringResource(R.string.savings_balance_label),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    Text(
                        text = Formatters.currency(savingsBalance),
                        fontWeight = FontWeight.Bold,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }
                Column(horizontalAlignment = Alignment.End) {
                    Text(
                        text = stringResource(R.string.savings_udhaar_separate_label),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    Text(
                        text = Formatters.currency(udhaarBalance),
                        fontWeight = FontWeight.Bold,
                        color = if (udhaarBalance > BigDecimal.ZERO) {
                            MaterialTheme.colorScheme.error
                        } else {
                            MaterialTheme.colorScheme.onSurface
                        },
                    )
                }
            }
        }
    }
}

@Composable
private fun GiftsTabContent(
    state: SavingsUiState,
    onSetCustomerFilter: (String?) -> Unit,
    onDismissError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        if (state.giftsError != null) {
            ApiErrorBanner(error = state.giftsError, onDismiss = onDismissError)
        }
        if (state.giftsCustomerFilterId != null) {
            val name = state.customers.firstOrNull { it.id == state.giftsCustomerFilterId }?.name
                ?: state.giftsCustomerFilterId
            AssistChip(
                onClick = { onSetCustomerFilter(null) },
                label = { Text(stringResource(R.string.savings_gift_filter_chip, name)) },
            )
        }
        if (state.isLoadingGifts && state.gifts.isEmpty()) {
            Box(modifier = Modifier.fillMaxWidth().padding(24.dp), contentAlignment = Alignment.Center) {
                CircularProgressIndicator()
            }
        } else if (state.gifts.isEmpty()) {
            Text(
                text = stringResource(R.string.savings_no_gifts),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.padding(vertical = 16.dp),
            )
        } else {
            LazyColumn(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                items(state.gifts, key = { it.id ?: "${it.customerId}_${it.createdAt}" }) { gift ->
                    SavingsGiftCard(gift = gift)
                }
            }
        }
    }
}

@Composable
private fun SavingsGiftCard(gift: SavingsGiftDto) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(gift.itemDescription.orEmpty(), fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
                Text(
                    text = Formatters.currency(gift.estimatedValue ?: BigDecimal.ZERO),
                    fontWeight = FontWeight.Bold,
                )
            }
            Text(
                text = listOfNotNull(
                    gift.customerName,
                    gift.giftType,
                    gift.occasionName?.takeIf { it.isNotBlank() },
                    "Qty ${gift.quantity ?: 1}",
                ).joinToString(" • "),
                style = MaterialTheme.typography.bodySmall,
            )
            Text(
                text = listOfNotNull(
                    gift.givenDate,
                    gift.branchName,
                    if (gift.stockDeducted == true) stringResource(R.string.savings_gift_stock_deducted) else null,
                    gift.recordedByUserName?.takeIf { it.isNotBlank() },
                ).joinToString(" • "),
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            if (!gift.notes.isNullOrBlank()) {
                Text(gift.notes, style = MaterialTheme.typography.bodySmall)
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ApprovalsTabContent(
    state: SavingsUiState,
    onSetDecisionFilter: (String?) -> Unit,
    onSetOperationFilter: (String?) -> Unit,
    onLoadMore: () -> Unit,
    onExecuteApproved: (ApprovalRequestDto) -> Unit,
    onDismissError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        if (state.approvalsError != null) {
            ApiErrorBanner(error = state.approvalsError, onDismiss = onDismissError)
        }
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            FilterChip(
                selected = state.approvalDecisionFilter == null,
                onClick = { onSetDecisionFilter(null) },
                label = { Text(stringResource(R.string.savings_filter_all)) },
            )
            FilterChip(
                selected = state.approvalDecisionFilter == ApprovalDecisions.PENDING,
                onClick = { onSetDecisionFilter(ApprovalDecisions.PENDING) },
                label = { Text(stringResource(R.string.savings_approval_pending)) },
            )
            FilterChip(
                selected = state.approvalDecisionFilter == ApprovalDecisions.APPROVED,
                onClick = { onSetDecisionFilter(ApprovalDecisions.APPROVED) },
                label = { Text(stringResource(R.string.savings_approval_approved)) },
            )
            FilterChip(
                selected = state.approvalDecisionFilter == ApprovalDecisions.REJECTED,
                onClick = { onSetDecisionFilter(ApprovalDecisions.REJECTED) },
                label = { Text(stringResource(R.string.savings_approval_rejected)) },
            )
        }
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            FilterChip(
                selected = state.approvalOperationFilter == null,
                onClick = { onSetOperationFilter(null) },
                label = { Text(stringResource(R.string.savings_filter_all)) },
            )
            FilterChip(
                selected = state.approvalOperationFilter == ApprovalOperationTypes.SAVINGS_WITHDRAWAL,
                onClick = { onSetOperationFilter(ApprovalOperationTypes.SAVINGS_WITHDRAWAL) },
                label = { Text(stringResource(R.string.approvals_op_savings_withdrawal)) },
            )
            FilterChip(
                selected = state.approvalOperationFilter == ApprovalOperationTypes.SAVINGS_TRANSFER,
                onClick = { onSetOperationFilter(ApprovalOperationTypes.SAVINGS_TRANSFER) },
                label = { Text(stringResource(R.string.approvals_op_savings_transfer)) },
            )
            FilterChip(
                selected = state.approvalOperationFilter == ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT,
                onClick = { onSetOperationFilter(ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT) },
                label = { Text(stringResource(R.string.approvals_op_savings_udhaar)) },
            )
        }
        if (state.isLoadingApprovals && state.approvals.isEmpty()) {
            Box(modifier = Modifier.fillMaxWidth().padding(24.dp), contentAlignment = Alignment.Center) {
                CircularProgressIndicator()
            }
        } else if (state.approvals.isEmpty()) {
            Text(
                text = stringResource(R.string.savings_no_approvals),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.padding(vertical = 16.dp),
            )
        } else {
            LazyColumn(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                items(state.approvals, key = { it.id ?: "${it.operationType}_${it.requestedAt}" }) { req ->
                    SavingsApprovalCard(req = req, onExecute = { onExecuteApproved(req) })
                }
                if (state.approvalsHasMore) {
                    item(key = "approvals_load_more") {
                        OutlinedButton(
                            onClick = onLoadMore,
                            enabled = !state.isLoadingApprovals,
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Text(
                                stringResource(
                                    R.string.savings_load_more,
                                    state.approvals.size,
                                    state.approvalsTotalCount,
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
private fun SavingsApprovalCard(
    req: ApprovalRequestDto,
    onExecute: () -> Unit,
) {
    val isApproved = req.decision.equals(ApprovalDecisions.APPROVED, ignoreCase = true)
    val customerName = SavingsViewModel.extractMetadataString(req.metadataJson, "customerName")
    val toCustomerName = SavingsViewModel.extractMetadataString(req.metadataJson, "toCustomerName")
    val paymentMode = SavingsViewModel.extractMetadataString(req.metadataJson, "paymentMode")
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = localizedSavingsApprovalType(req.operationType),
                    fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.weight(1f),
                )
                Text(
                    text = Formatters.currency(req.requestedValue ?: BigDecimal.ZERO),
                    fontWeight = FontWeight.Bold,
                )
            }
            val metaLine = listOfNotNull(
                req.decision,
                customerName,
                if (!toCustomerName.isNullOrBlank()) "→ $toCustomerName" else null,
                if (!paymentMode.isNullOrBlank()) stringResource(R.string.savings_approval_mode_label, paymentMode) else null,
                req.branchName,
            ).joinToString(" • ")
            Text(metaLine, style = MaterialTheme.typography.bodySmall)
            if (!req.requestReason.isNullOrBlank()) {
                Text(req.requestReason, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            if (!req.decisionComment.isNullOrBlank()) {
                Text(req.decisionComment, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.secondary)
            }
            if (isApproved) {
                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
                    Button(onClick = onExecute) {
                        Text(stringResource(R.string.savings_execute_approved_button))
                    }
                }
            }
        }
    }
}

@Composable
private fun localizedSavingsApprovalType(operationType: String?): String = when (operationType) {
    ApprovalOperationTypes.SAVINGS_WITHDRAWAL -> stringResource(R.string.approvals_op_savings_withdrawal)
    ApprovalOperationTypes.SAVINGS_TRANSFER -> stringResource(R.string.approvals_op_savings_transfer)
    ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT -> stringResource(R.string.approvals_op_savings_udhaar)
    else -> operationType.orEmpty()
}

@Composable
private fun PolicyTabContent(
    state: SavingsUiState,
    onOpenPolicyDialog: () -> Unit,
    onLoadProducts: (String?) -> Unit,
    onLoadMoreProducts: () -> Unit,
    onOpenSpecialPriceDialog: (ProductDto, ProductVariantDto?) -> Unit,
    onDismissPolicyError: () -> Unit,
    onDismissProductsError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    var productSearch by remember(state.productsSearchQuery) { mutableStateOf(state.productsSearchQuery) }
    Column(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        if (state.policyError != null) {
            ApiErrorBanner(error = state.policyError, onDismiss = onDismissPolicyError)
        }
        if (state.productsError != null) {
            ApiErrorBanner(error = state.productsError, onDismiss = onDismissProductsError)
        }
        Card(modifier = Modifier.fillMaxWidth()) {
            Column(
                modifier = Modifier.padding(12.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                Text(stringResource(R.string.savings_policy_card_title), fontWeight = FontWeight.SemiBold)
                val pct = state.policy.benefitDiscountPercent ?: SavingsLimits.DEFAULT_BENEFIT_DISCOUNT_PERCENT
                Text(stringResource(R.string.savings_policy_discount_value, pct.stripTrailingZeros().toPlainString()))
                Text(
                    text = if (state.policy.allowDiscountStacking == true) {
                        stringResource(R.string.savings_policy_stacking_allowed)
                    } else {
                        stringResource(R.string.savings_policy_stacking_disallowed)
                    },
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                if (state.isOwner) {
                    OutlinedButton(onClick = onOpenPolicyDialog) {
                        Text(stringResource(R.string.savings_edit_policy_button))
                    }
                }
            }
        }
        Text(
            text = stringResource(R.string.savings_special_prices_title),
            style = MaterialTheme.typography.titleSmall,
            fontWeight = FontWeight.SemiBold,
        )
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            OutlinedTextField(
                value = productSearch,
                onValueChange = { productSearch = it },
                placeholder = { Text(stringResource(R.string.savings_product_search_hint)) },
                singleLine = true,
                modifier = Modifier.weight(1f),
            )
            OutlinedButton(onClick = { onLoadProducts(productSearch) }) {
                Text(stringResource(R.string.action_search))
            }
        }
        if (state.isLoadingProducts && state.products.isEmpty()) {
            Box(modifier = Modifier.fillMaxWidth().padding(24.dp), contentAlignment = Alignment.Center) {
                CircularProgressIndicator()
            }
        } else {
            LazyColumn(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                items(state.products, key = { it.id ?: it.name.orEmpty() }) { product ->
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(12.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(product.name.orEmpty(), fontWeight = FontWeight.Medium)
                                Text(
                                    text = stringResource(
                                        R.string.savings_regular_price_label,
                                        Formatters.currency(product.sellPrice ?: BigDecimal.ZERO),
                                    ),
                                    style = MaterialTheme.typography.bodySmall,
                                )
                                val special = product.savingsSpecialPrice
                                Text(
                                    text = if (special != null) {
                                        stringResource(R.string.savings_special_price_value, Formatters.currency(special))
                                    } else {
                                        stringResource(R.string.savings_special_price_not_set)
                                    },
                                    style = MaterialTheme.typography.bodySmall,
                                    color = if (special != null) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant,
                                    fontWeight = if (special != null) FontWeight.SemiBold else FontWeight.Normal,
                                )
                            }
                            if (state.isOwner) {
                                OutlinedButton(onClick = { onOpenSpecialPriceDialog(product, null) }) {
                                    Text(stringResource(R.string.savings_set_price_button))
                                }
                            }
                        }
                    }
                }
                if (state.productsHasMore) {
                    item(key = "products_load_more") {
                        OutlinedButton(
                            onClick = onLoadMoreProducts,
                            enabled = !state.isLoadingProducts,
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Text(
                                stringResource(
                                    R.string.savings_load_more,
                                    state.products.size,
                                    state.productsTotalCount,
                                ),
                            )
                        }
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun CustomerSavingsDetailDialog(
    state: SavingsUiState,
    onDismiss: () -> Unit,
    onRefresh: () -> Unit,
    onEnrollCustomer: () -> Unit,
    onReopenAccount: () -> Unit,
    onUpdateDateFilter: (String, String) -> Unit,
    onApplyDateFilter: () -> Unit,
    onOpenDeposit: (CustomerSavingsSummaryDto) -> Unit,
    onOpenBonus: (CustomerSavingsSummaryDto) -> Unit,
    onOpenWithdrawal: (CustomerSavingsSummaryDto) -> Unit,
    onOpenTransfer: (CustomerSavingsSummaryDto) -> Unit,
    onOpenSettleUdhaar: (CustomerSavingsSummaryDto) -> Unit,
    onOpenGift: (String, String) -> Unit,
    onOpenClose: (CustomerSavingsSummaryDto) -> Unit,
    onDismissError: () -> Unit,
) {
    val summary = state.selectedSummary
    val titleName = summary?.customerName ?: state.selectedCustomerNameHint ?: stringResource(R.string.savings_account_detail_title)
    AlertDialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .padding(horizontal = 12.dp, vertical = 20.dp)
            .widthIn(max = 520.dp)
            .fillMaxWidth(),
        title = { Text(titleName) },
        text = {
            LazyColumn(
                modifier = Modifier.fillMaxWidth(),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (state.detailError != null) {
                    item { ApiErrorBanner(error = state.detailError, onDismiss = onDismissError) }
                }
                if (state.isLoadingDetail && summary == null) {
                    item {
                        Box(modifier = Modifier.fillMaxWidth().padding(24.dp), contentAlignment = Alignment.Center) {
                            CircularProgressIndicator()
                        }
                    }
                } else if (state.selectedCustomerNotEnrolled) {
                    item {
                        Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            Text(
                                text = stringResource(R.string.savings_not_enrolled_message),
                                style = MaterialTheme.typography.bodyMedium,
                            )
                            Button(
                                onClick = onEnrollCustomer,
                                enabled = !state.isSubmittingAction,
                            ) {
                                Text(stringResource(R.string.savings_enroll_button))
                            }
                        }
                    }
                } else if (summary != null) {
                    val isActive = !summary.status.equals(SavingsAccountStatuses.CLOSED, ignoreCase = true)
                    val breakdown = summary.reconciliation
                    val policy = summary.policy ?: state.policy
                    val pct = policy.benefitDiscountPercent ?: SavingsLimits.DEFAULT_BENEFIT_DISCOUNT_PERCENT
                    item {
                        val stackingLabel = if (policy.allowDiscountStacking == true) {
                            stringResource(R.string.savings_benefit_stackable)
                        } else {
                            stringResource(R.string.savings_benefit_non_stackable)
                        }
                        Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                AssistChip(
                                    onClick = {},
                                    label = {
                                        Text(
                                            if (isActive) stringResource(R.string.savings_status_active)
                                            else stringResource(R.string.savings_status_closed),
                                        )
                                    },
                                )
                                AssistChip(
                                    onClick = {},
                                    leadingIcon = { Icon(Icons.Default.Discount, contentDescription = null) },
                                    label = {
                                        Text(
                                            stringResource(
                                                R.string.savings_benefit_chip,
                                                pct.stripTrailingZeros().toPlainString(),
                                                stackingLabel,
                                            ),
                                        )
                                    },
                                )
                            }
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                Card(
                                    modifier = Modifier.weight(1f),
                                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.primaryContainer),
                                ) {
                                    Column(modifier = Modifier.padding(10.dp)) {
                                        Text(stringResource(R.string.savings_balance_label), style = MaterialTheme.typography.labelSmall)
                                        Text(
                                            Formatters.currency(breakdown?.balance ?: BigDecimal.ZERO),
                                            style = MaterialTheme.typography.titleMedium,
                                            fontWeight = FontWeight.Bold,
                                        )
                                    }
                                }
                                Card(
                                    modifier = Modifier.weight(1f),
                                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer),
                                ) {
                                    Column(modifier = Modifier.padding(10.dp)) {
                                        Text(stringResource(R.string.savings_udhaar_separate_label), style = MaterialTheme.typography.labelSmall)
                                        Text(
                                            Formatters.currency(summary.udhaarBalance ?: BigDecimal.ZERO),
                                            style = MaterialTheme.typography.titleMedium,
                                            fontWeight = FontWeight.Bold,
                                        )
                                    }
                                }
                            }
                            if (breakdown != null) {
                                Card(modifier = Modifier.fillMaxWidth()) {
                                    Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                                            Icon(
                                                if (breakdown.isReconciled == true) Icons.Default.CheckCircle else Icons.Default.Warning,
                                                contentDescription = null,
                                                tint = if (breakdown.isReconciled == true) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.error,
                                            )
                                            Text(
                                                if (breakdown.isReconciled == true) stringResource(R.string.savings_reconciled_ok)
                                                else stringResource(R.string.savings_reconciled_mismatch),
                                                style = MaterialTheme.typography.labelMedium,
                                                fontWeight = FontWeight.SemiBold,
                                            )
                                        }
                                        Text(
                                            stringResource(
                                                R.string.savings_breakdown_credits,
                                                Formatters.currency(breakdown.deposits ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.bonuses ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.transfersIn ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.redemptionReversals ?: BigDecimal.ZERO),
                                            ),
                                            style = MaterialTheme.typography.labelSmall,
                                        )
                                        Text(
                                            stringResource(
                                                R.string.savings_breakdown_debits,
                                                Formatters.currency(breakdown.redemptions ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.withdrawals ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.transfersOut ?: BigDecimal.ZERO),
                                                Formatters.currency(breakdown.udhaarSettlements ?: BigDecimal.ZERO),
                                            ),
                                            style = MaterialTheme.typography.labelSmall,
                                        )
                                        Text(
                                            stringResource(
                                                R.string.savings_gift_stats_summary,
                                                summary.giftCount ?: 0,
                                                Formatters.currency(summary.totalGiftValue ?: BigDecimal.ZERO),
                                            ),
                                            style = MaterialTheme.typography.labelSmall,
                                        )
                                    }
                                }
                            }
                            FlowRow(
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                                verticalArrangement = Arrangement.spacedBy(4.dp),
                            ) {
                                if (isActive) {
                                    Button(onClick = { onOpenDeposit(summary) }) {
                                        Text(stringResource(R.string.savings_action_deposit))
                                    }
                                    OutlinedButton(onClick = { onOpenWithdrawal(summary) }) {
                                        Text(
                                            if (state.isOwner) stringResource(R.string.savings_action_withdraw)
                                            else stringResource(R.string.savings_action_request_withdrawal),
                                        )
                                    }
                                    OutlinedButton(onClick = { onOpenTransfer(summary) }) {
                                        Text(
                                            if (state.isOwner) stringResource(R.string.savings_action_transfer)
                                            else stringResource(R.string.savings_action_request_transfer),
                                        )
                                    }
                                    OutlinedButton(onClick = { onOpenSettleUdhaar(summary) }) {
                                        Text(
                                            if (state.isOwner) stringResource(R.string.savings_action_settle_udhaar)
                                            else stringResource(R.string.savings_action_request_settlement),
                                        )
                                    }
                                    OutlinedButton(onClick = {
                                        onOpenGift(summary.customerId.orEmpty(), summary.customerName.orEmpty())
                                    }) {
                                        Text(stringResource(R.string.savings_action_gift))
                                    }
                                    if (state.isOwner) {
                                        OutlinedButton(onClick = { onOpenBonus(summary) }) {
                                            Text(stringResource(R.string.savings_action_bonus))
                                        }
                                        TextButton(onClick = { onOpenClose(summary) }) {
                                            Text(stringResource(R.string.savings_action_close_account))
                                        }
                                    }
                                } else if (state.isOwner) {
                                    Button(onClick = onReopenAccount, enabled = !state.isSubmittingAction) {
                                        Text(stringResource(R.string.savings_action_reopen_account))
                                    }
                                }
                            }
                            HorizontalDivider()
                            Text(stringResource(R.string.savings_ledger_title), fontWeight = FontWeight.SemiBold)
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                OutlinedTextField(
                                    value = state.ledgerFromDate,
                                    onValueChange = { onUpdateDateFilter(it, state.ledgerToDate) },
                                    label = { Text(stringResource(R.string.savings_from_date_label)) },
                                    singleLine = true,
                                    modifier = Modifier.weight(1f),
                                )
                                OutlinedTextField(
                                    value = state.ledgerToDate,
                                    onValueChange = { onUpdateDateFilter(state.ledgerFromDate, it) },
                                    label = { Text(stringResource(R.string.savings_to_date_label)) },
                                    singleLine = true,
                                    modifier = Modifier.weight(1f),
                                )
                                TextButton(onClick = onApplyDateFilter) {
                                    Text(stringResource(R.string.action_refresh))
                                }
                            }
                        }
                    }
                    if (state.selectedLedger.isEmpty()) {
                        item {
                            Text(
                                text = stringResource(R.string.savings_ledger_empty),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    } else {
                        items(state.selectedLedger, key = { it.id ?: "${it.entryType}_${it.createdAt}" }) { entry ->
                            SavingsLedgerEntryRow(entry = entry)
                        }
                    }
                }
            }
        },
        confirmButton = {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                TextButton(onClick = onRefresh) { Text(stringResource(R.string.action_refresh)) }
                TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
            }
        },
    )
}

@Composable
private fun SavingsLedgerEntryRow(entry: CustomerSavingsLedgerEntryDto) {
    val isCredit = entry.entryType in SavingsLedgerEntryTypes.creditTypes || (entry.credit ?: BigDecimal.ZERO) > BigDecimal.ZERO
    val amount = if (isCredit) entry.credit ?: BigDecimal.ZERO else entry.debit ?: BigDecimal.ZERO
    val sign = if (isCredit) "+" else "-"
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(8.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(entry.entryType.orEmpty(), fontWeight = FontWeight.Medium, style = MaterialTheme.typography.bodySmall)
                Text(
                    text = "$sign${Formatters.currency(amount)}",
                    fontWeight = FontWeight.Bold,
                    style = MaterialTheme.typography.bodySmall,
                    color = if (isCredit) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.error,
                )
            }
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(
                    text = listOfNotNull(entry.entryDate, entry.branchName, entry.paymentMode).joinToString(" • "),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Text(
                    text = stringResource(R.string.savings_running_balance_label, Formatters.currency(entry.runningBalance ?: BigDecimal.ZERO)),
                    style = MaterialTheme.typography.labelSmall,
                )
            }
            val extra = listOfNotNull(
                entry.counterpartyCustomerName?.takeIf { it.isNotBlank() },
                entry.reference?.takeIf { it.isNotBlank() },
                entry.approvedByUserName?.let { stringResource(R.string.savings_approved_by_label, it) },
                entry.notes?.takeIf { it.isNotBlank() },
            ).joinToString(" • ")
            if (extra.isNotBlank()) {
                Text(extra, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

@Composable
private fun EnrollCustomerDialog(
    draft: SavingsEnrollDraft,
    customers: List<CustomerCacheEntity>,
    isSubmitting: Boolean,
    onCustomerChanged: (String) -> Unit,
    onSyncCustomers: () -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val editable = !isSubmitting && !draft.isLockedForRetry
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.savings_enroll_dialog_title)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
                if (draft.lastError != null) {
                    ApiErrorBanner(error = draft.lastError, onDismiss = {})
                }
                CustomerDropdownPicker(
                    label = stringResource(R.string.savings_customer_label),
                    customers = customers,
                    selectedCustomerId = draft.customerId,
                    enabled = editable,
                    onSelect = { c -> onCustomerChanged(c.id) },
                )
                TextButton(onClick = onSyncCustomers, enabled = !isSubmitting) {
                    Text(stringResource(R.string.savings_sync_customers_button))
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting && draft.customerId.isNotBlank()) {
                Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.savings_enroll_button))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun CloseSavingsAccountDialog(
    draft: SavingsCloseDraft,
    isSubmitting: Boolean,
    onReasonChanged: (String) -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val editable = !isSubmitting && !draft.isLockedForRetry
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.savings_close_dialog_title, draft.customerName)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
                if (draft.lastError != null) {
                    ApiErrorBanner(error = draft.lastError, onDismiss = {})
                }
                Text(
                    text = stringResource(R.string.savings_close_balance_warning, Formatters.currency(draft.currentBalance)),
                    style = MaterialTheme.typography.bodySmall,
                )
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = onReasonChanged,
                    enabled = editable,
                    label = { Text(stringResource(R.string.savings_reason_label)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.savings_action_close_account))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun SavingsDepositDialog(
    draft: SavingsDepositDraft,
    branches: List<BranchEntity>,
    paymentAccounts: List<FinancialAccountDto>,
    isSubmitting: Boolean,
    onUpdate: ((SavingsDepositDraft) -> SavingsDepositDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.savings_deposit_dialog_title, draft.customerName)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Text(
                    text = stringResource(R.string.savings_deposit_liability_note),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.secondary,
                )
                if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
                if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
                OutlinedTextField(
                    value = draft.amountText,
                    onValueChange = { txt -> onUpdate { it.copy(amountText = txt) } },
                    label = { Text(stringResource(R.string.savings_amount_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                SimpleDropdownPicker(
                    label = stringResource(R.string.savings_payment_mode_label),
                    options = SavingsPaymentModes.supported,
                    selected = draft.paymentMode,
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    onSelect = { mode -> onUpdate { it.copy(paymentMode = mode) } },
                )
                PaymentAccountDropdownPicker(
                    accounts = paymentAccounts,
                    paymentMode = draft.paymentMode,
                    branchId = draft.branchId,
                    selectedId = draft.paymentAccountId,
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    onSelect = { id -> onUpdate { it.copy(paymentAccountId = id) } },
                )
                BranchDropdownPicker(
                    branches = branches,
                    selectedBranchId = draft.branchId,
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    onSelect = { id -> onUpdate { it.copy(branchId = id) } },
                )
                OutlinedTextField(
                    value = draft.entryDateText,
                    onValueChange = { txt -> onUpdate { it.copy(entryDateText = txt) } },
                    label = { Text(stringResource(R.string.savings_entry_date_optional_label)) },
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.reference,
                    onValueChange = { txt -> onUpdate { it.copy(reference = txt) } },
                    label = { Text(stringResource(R.string.savings_reference_label)) },
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdate { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.savings_notes_label)) },
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.savings_action_deposit))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun SavingsBonusDialog(
    draft: SavingsBonusDraft,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    onUpdate: ((SavingsBonusDraft) -> SavingsBonusDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.savings_bonus_dialog_title, draft.customerName)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
                if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
                OutlinedTextField(
                    value = draft.amountText,
                    onValueChange = { txt -> onUpdate { it.copy(amountText = txt) } },
                    label = { Text(stringResource(R.string.savings_amount_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                BranchDropdownPicker(
                    branches = branches,
                    selectedBranchId = draft.branchId,
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    onSelect = { id -> onUpdate { it.copy(branchId = id) } },
                )
                OutlinedTextField(
                    value = draft.reference,
                    onValueChange = { txt -> onUpdate { it.copy(reference = txt) } },
                    label = { Text(stringResource(R.string.savings_reference_label)) },
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdate { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.savings_notes_label)) },
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.savings_action_bonus))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun SavingsWithdrawalDialog(
    draft: SavingsWithdrawalDraft,
    isOwner: Boolean,
    branches: List<BranchEntity>,
    paymentAccounts: List<FinancialAccountDto>,
    isSubmitting: Boolean,
    onUpdate: ((SavingsWithdrawalDraft) -> SavingsWithdrawalDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: (Boolean) -> Unit,
) {
    val canExecuteDirectly = isOwner || draft.approvalLocked
    val isLocked = isSubmitting || draft.isLockedForRetry || draft.lockedForApprovalRetry
    val showRetryBanner = draft.isLockedForRetry || draft.lockedForApprovalRetry
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.savings_withdrawal_dialog_title, draft.customerName)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Text(
                    text = stringResource(R.string.savings_available_balance_note, Formatters.currency(draft.availableBalance)),
                    style = MaterialTheme.typography.bodySmall,
                    fontWeight = FontWeight.Medium,
                )
                if (draft.approvalLocked) {
                    Text(
                        text = stringResource(R.string.savings_using_approved_request, draft.approvalRequestId.orEmpty()),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.primary,
                    )
                } else if (!isOwner) {
                    Text(
                        text = stringResource(R.string.savings_approval_required_note),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.secondary,
                    )
                }
                if (showRetryBanner) RetryLockedBanner(onDiscardRetry)
                if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
                OutlinedTextField(
                    value = draft.amountText,
                    onValueChange = { txt -> onUpdate { it.copy(amountText = txt) } },
                    label = { Text(stringResource(R.string.savings_amount_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    enabled = !isLocked && !draft.approvalLocked,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                SimpleDropdownPicker(
                    label = stringResource(R.string.savings_payment_mode_label),
                    options = SavingsPaymentModes.supported,
                    selected = draft.paymentMode,
                    enabled = !isLocked && !draft.approvalLocked,
                    onSelect = { mode -> onUpdate { it.copy(paymentMode = mode) } },
                )
                if (canExecuteDirectly) {
                    PaymentAccountDropdownPicker(
                        accounts = paymentAccounts,
                        paymentMode = draft.paymentMode,
                        branchId = draft.branchId,
                        selectedId = draft.paymentAccountId,
                        enabled = !isLocked,
                        onSelect = { id -> onUpdate { it.copy(paymentAccountId = id) } },
                    )
                }
                BranchDropdownPicker(
                    branches = branches,
                    selectedBranchId = draft.branchId,
                    enabled = !isLocked && !draft.approvalLocked,
                    onSelect = { id -> onUpdate { it.copy(branchId = id) } },
                )
                OutlinedTextField(
                    value = draft.reference,
                    onValueChange = { txt -> onUpdate { it.copy(reference = txt) } },
                    label = { Text(stringResource(R.string.savings_reference_label)) },
                    enabled = !isLocked,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdate { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.savings_notes_label)) },
                    enabled = !isLocked,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                onClick = { onSubmit(!canExecuteDirectly || draft.lockedForApprovalRetry) },
                enabled = !isSubmitting,
            ) {
                Text(
                    when {
                        showRetryBanner -> stringResource(R.string.action_retry)
                        canExecuteDirectly -> stringResource(R.string.savings_action_withdraw)
                        else -> stringResource(R.string.savings_submit_approval_request)
                    },
                )
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun SavingsTransferDialog(
    draft: SavingsTransferDraft,
    isOwner: Boolean,
    customers: List<CustomerCacheEntity>,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    onUpdate: ((SavingsTransferDraft) -> SavingsTransferDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: (Boolean) -> Unit,
) {
    val canExecuteDirectly = isOwner || draft.approvalLocked
    val isLocked = isSubmitting || draft.isLockedForRetry || draft.lockedForApprovalRetry
    val showRetryBanner = draft.isLockedForRetry || draft.lockedForApprovalRetry
    val eligibleDestinations = remember(customers, draft.fromCustomerId) {
        customers.filter { it.id != draft.fromCustomerId }
    }
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.savings_transfer_dialog_title, draft.fromCustomerName)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Text(
                    text = stringResource(R.string.savings_available_balance_note, Formatters.currency(draft.availableBalance)),
                    style = MaterialTheme.typography.bodySmall,
                    fontWeight = FontWeight.Medium,
                )
                if (draft.approvalLocked) {
                    Text(
                        text = stringResource(R.string.savings_using_approved_request, draft.approvalRequestId.orEmpty()),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.primary,
                    )
                } else if (!isOwner) {
                    Text(
                        text = stringResource(R.string.savings_approval_required_note),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.secondary,
                    )
                }
                if (showRetryBanner) RetryLockedBanner(onDiscardRetry)
                if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
                CustomerDropdownPicker(
                    label = stringResource(R.string.savings_destination_customer_label),
                    customers = eligibleDestinations,
                    selectedCustomerId = draft.toCustomerId,
                    fallbackLabel = draft.toCustomerName,
                    enabled = !isLocked && !draft.approvalLocked,
                    onSelect = { c -> onUpdate { it.copy(toCustomerId = c.id, toCustomerName = c.name) } },
                )
                OutlinedTextField(
                    value = draft.amountText,
                    onValueChange = { txt -> onUpdate { it.copy(amountText = txt) } },
                    label = { Text(stringResource(R.string.savings_amount_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    enabled = !isLocked && !draft.approvalLocked,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                BranchDropdownPicker(
                    branches = branches,
                    selectedBranchId = draft.branchId,
                    enabled = !isLocked,
                    onSelect = { id -> onUpdate { it.copy(branchId = id) } },
                )
                OutlinedTextField(
                    value = draft.reference,
                    onValueChange = { txt -> onUpdate { it.copy(reference = txt) } },
                    label = { Text(stringResource(R.string.savings_reference_label)) },
                    enabled = !isLocked,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdate { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.savings_notes_label)) },
                    enabled = !isLocked,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                onClick = { onSubmit(!canExecuteDirectly || draft.lockedForApprovalRetry) },
                enabled = !isSubmitting,
            ) {
                Text(
                    when {
                        showRetryBanner -> stringResource(R.string.action_retry)
                        canExecuteDirectly -> stringResource(R.string.savings_action_transfer)
                        else -> stringResource(R.string.savings_submit_approval_request)
                    },
                )
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun SavingsUdhaarSettlementDialog(
    draft: SavingsUdhaarSettlementDraft,
    isOwner: Boolean,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    onUpdate: ((SavingsUdhaarSettlementDraft) -> SavingsUdhaarSettlementDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: (Boolean) -> Unit,
) {
    val canExecuteDirectly = isOwner || draft.approvalLocked
    val isLocked = isSubmitting || draft.isLockedForRetry || draft.lockedForApprovalRetry
    val showRetryBanner = draft.isLockedForRetry || draft.lockedForApprovalRetry
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.savings_settle_udhaar_dialog_title, draft.customerName)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Text(
                    text = stringResource(
                        R.string.savings_settle_balances_summary,
                        Formatters.currency(draft.availableSavings),
                        Formatters.currency(draft.outstandingUdhaar),
                    ),
                    style = MaterialTheme.typography.bodySmall,
                    fontWeight = FontWeight.Medium,
                )
                Text(
                    text = stringResource(R.string.savings_settle_no_cash_note),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.secondary,
                )
                if (draft.approvalLocked) {
                    Text(
                        text = stringResource(R.string.savings_using_approved_request, draft.approvalRequestId.orEmpty()),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }
                if (showRetryBanner) RetryLockedBanner(onDiscardRetry)
                if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
                OutlinedTextField(
                    value = draft.amountText,
                    onValueChange = { txt -> onUpdate { it.copy(amountText = txt) } },
                    label = { Text(stringResource(R.string.savings_amount_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    enabled = !isLocked && !draft.approvalLocked,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                BranchDropdownPicker(
                    branches = branches,
                    selectedBranchId = draft.branchId,
                    enabled = !isLocked && !draft.approvalLocked,
                    onSelect = { id -> onUpdate { it.copy(branchId = id) } },
                )
                OutlinedTextField(
                    value = draft.reference,
                    onValueChange = { txt -> onUpdate { it.copy(reference = txt) } },
                    label = { Text(stringResource(R.string.savings_reference_label)) },
                    enabled = !isLocked,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdate { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.savings_notes_label)) },
                    enabled = !isLocked,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                onClick = { onSubmit(!canExecuteDirectly || draft.lockedForApprovalRetry) },
                enabled = !isSubmitting,
            ) {
                Text(
                    when {
                        showRetryBanner -> stringResource(R.string.action_retry)
                        canExecuteDirectly -> stringResource(R.string.savings_action_settle_udhaar)
                        else -> stringResource(R.string.savings_submit_approval_request)
                    },
                )
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun SavingsGiftDialog(
    draft: SavingsGiftDraft,
    customers: List<CustomerCacheEntity>,
    branches: List<BranchEntity>,
    products: List<ProductDto>,
    productsSearchQuery: String,
    productsHasMore: Boolean,
    isLoadingProducts: Boolean,
    variantsByProductId: Map<String, List<ProductVariantDto>>,
    isSubmitting: Boolean,
    onSearchProducts: (String?) -> Unit,
    onLoadMoreProducts: () -> Unit,
    onLoadVariants: (String) -> Unit,
    onUpdate: ((SavingsGiftDraft) -> SavingsGiftDraft) -> Unit,
    onDismiss: () -> Unit,
    onDiscardRetry: () -> Unit,
    onSubmit: () -> Unit,
) {
    val variants = draft.productId?.let { variantsByProductId[it].orEmpty() }.orEmpty()
    val editable = !isSubmitting && !draft.isLockedForRetry
    var productSearch by remember(productsSearchQuery) { mutableStateOf(productsSearchQuery) }
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.savings_record_gift_button)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
                if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
                CustomerDropdownPicker(
                    label = stringResource(R.string.savings_customer_label),
                    customers = customers,
                    selectedCustomerId = draft.customerId,
                    fallbackLabel = draft.customerName,
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    onSelect = { c -> onUpdate { it.copy(customerId = c.id, customerName = c.name) } },
                )
                SimpleDropdownPicker(
                    label = stringResource(R.string.savings_gift_type_label),
                    options = SavingsGiftTypes.all,
                    selected = draft.giftType,
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    onSelect = { type -> onUpdate { it.copy(giftType = type) } },
                )
                if (draft.giftType == SavingsGiftTypes.WITH_PURCHASE) {
                    OutlinedTextField(
                        value = draft.saleId,
                        onValueChange = { txt -> onUpdate { it.copy(saleId = txt) } },
                        label = { Text(stringResource(R.string.savings_gift_sale_id_label)) },
                        enabled = !isSubmitting && !draft.isLockedForRetry,
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                } else {
                    OutlinedTextField(
                        value = draft.occasionName,
                        onValueChange = { txt -> onUpdate { it.copy(occasionName = txt) } },
                        label = { Text(stringResource(R.string.savings_gift_occasion_label)) },
                        enabled = !isSubmitting && !draft.isLockedForRetry,
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                OutlinedTextField(
                    value = draft.itemDescription,
                    onValueChange = { txt -> onUpdate { it.copy(itemDescription = txt) } },
                    label = { Text(stringResource(R.string.savings_gift_description_label)) },
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    modifier = Modifier.fillMaxWidth(),
                )
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(
                        value = draft.quantityText,
                        onValueChange = { txt -> onUpdate { it.copy(quantityText = txt) } },
                        label = { Text(stringResource(R.string.savings_gift_qty_label)) },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        enabled = !isSubmitting && !draft.isLockedForRetry,
                        singleLine = true,
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = draft.estimatedValueText,
                        onValueChange = { txt -> onUpdate { it.copy(estimatedValueText = txt) } },
                        label = { Text(stringResource(R.string.savings_gift_value_label)) },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        enabled = !isSubmitting && !draft.isLockedForRetry,
                        singleLine = true,
                        modifier = Modifier.weight(1f),
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    OutlinedTextField(
                        value = productSearch,
                        onValueChange = { productSearch = it },
                        placeholder = { Text(stringResource(R.string.savings_product_search_hint)) },
                        enabled = editable,
                        singleLine = true,
                        modifier = Modifier.weight(1f),
                    )
                    TextButton(
                        onClick = { onSearchProducts(productSearch) },
                        enabled = editable && !isLoadingProducts,
                    ) {
                        Text(stringResource(R.string.action_search))
                    }
                }
                ProductDropdownPicker(
                    products = products,
                    selectedProductId = draft.productId,
                    enabled = editable,
                    onSelect = { product ->
                        onUpdate {
                            it.copy(
                                productId = product?.id,
                                productVariantId = null,
                                deductStock = if (product == null) false else it.deductStock,
                                itemDescription = it.itemDescription.ifBlank { product?.name.orEmpty() },
                            )
                        }
                        if (product?.id != null) onLoadVariants(product.id)
                    },
                )
                if (productsHasMore && editable) {
                    TextButton(onClick = onLoadMoreProducts, enabled = !isLoadingProducts) {
                        Text(stringResource(R.string.savings_load_more_simple))
                    }
                }
                if (variants.isNotEmpty()) {
                    VariantDropdownPicker(
                        variants = variants,
                        selectedVariantId = draft.productVariantId,
                        enabled = !isSubmitting && !draft.isLockedForRetry,
                        onSelect = { v -> onUpdate { it.copy(productVariantId = v?.id) } },
                    )
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(
                        checked = draft.deductStock,
                        onCheckedChange = { checked -> onUpdate { it.copy(deductStock = checked) } },
                        enabled = !isSubmitting && !draft.isLockedForRetry && !draft.productId.isNullOrBlank(),
                    )
                    Text(stringResource(R.string.savings_gift_deduct_stock_label))
                }
                BranchDropdownPicker(
                    branches = branches,
                    selectedBranchId = draft.branchId,
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    onSelect = { id -> onUpdate { it.copy(branchId = id) } },
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { txt -> onUpdate { it.copy(notes = txt) } },
                    label = { Text(stringResource(R.string.savings_notes_label)) },
                    enabled = !isSubmitting && !draft.isLockedForRetry,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.savings_record_gift_button))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun SavingsPolicyEditDialog(
    draft: SavingsPolicyDraft,
    isSubmitting: Boolean,
    onUpdate: ((SavingsPolicyDraft) -> SavingsPolicyDraft) -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val editable = !isSubmitting && !draft.isLockedForRetry
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.savings_edit_policy_button)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
                if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
                OutlinedTextField(
                    value = draft.benefitDiscountPercentText,
                    onValueChange = { txt -> onUpdate { it.copy(benefitDiscountPercentText = txt) } },
                    label = { Text(stringResource(R.string.savings_policy_percent_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    enabled = editable,
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(stringResource(R.string.savings_policy_allow_stacking_label), modifier = Modifier.weight(1f))
                    Switch(
                        checked = draft.allowDiscountStacking,
                        enabled = editable,
                        onCheckedChange = { checked -> onUpdate { it.copy(allowDiscountStacking = checked) } },
                    )
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun SavingsSpecialPriceDialog(
    draft: SavingsSpecialPriceDraft,
    isSubmitting: Boolean,
    onPriceChanged: (String) -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSave: () -> Unit,
    onClear: () -> Unit,
) {
    val editable = !isSubmitting && !draft.isLockedForRetry
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(draft.productName) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (draft.isLockedForRetry) RetryLockedBanner(onDiscardRetry)
                if (draft.lastError != null) ApiErrorBanner(error = draft.lastError, onDismiss = {})
                if (draft.regularSellPrice != null) {
                    Text(
                        text = stringResource(R.string.savings_regular_price_label, Formatters.currency(draft.regularSellPrice)),
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
                OutlinedTextField(
                    value = draft.specialPriceText,
                    onValueChange = onPriceChanged,
                    enabled = editable,
                    label = { Text(stringResource(R.string.savings_special_price_input_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                TextButton(onClick = onClear, enabled = editable) {
                    Text(stringResource(R.string.savings_clear_price_button))
                }
                Button(onClick = onSave, enabled = !isSubmitting) {
                    Text(if (draft.isLockedForRetry) stringResource(R.string.action_retry) else stringResource(R.string.action_save))
                }
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun RetryLockedBanner(onDiscard: () -> Unit) {
    Card(
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.tertiaryContainer),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Row(
            modifier = Modifier.padding(8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Text(
                text = stringResource(R.string.savings_retry_locked_note),
                style = MaterialTheme.typography.labelSmall,
                modifier = Modifier.weight(1f),
            )
            TextButton(onClick = onDiscard) { Text(stringResource(R.string.savings_discard_retry_button)) }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SimpleDropdownPicker(
    label: String,
    options: List<String>,
    selected: String,
    enabled: Boolean,
    onSelect: (String) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selected,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(label) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            options.forEach { option ->
                DropdownMenuItem(
                    text = { Text(option) },
                    onClick = {
                        onSelect(option)
                        expanded = false
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun CustomerDropdownPicker(
    label: String,
    customers: List<CustomerCacheEntity>,
    selectedCustomerId: String,
    fallbackLabel: String = "",
    enabled: Boolean,
    onSelect: (CustomerCacheEntity) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedText = customers.firstOrNull { it.id == selectedCustomerId }?.name
        ?: fallbackLabel.ifBlank { "" }
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selectedText,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(label) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            customers.forEach { customer ->
                DropdownMenuItem(
                    text = {
                        Text(
                            if (!customer.phone.isNullOrBlank()) "${customer.name} (${customer.phone})"
                            else customer.name,
                        )
                    },
                    onClick = {
                        onSelect(customer)
                        expanded = false
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun BranchDropdownPicker(
    branches: List<BranchEntity>,
    selectedBranchId: String?,
    enabled: Boolean,
    onSelect: (String) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedLabel = branches.firstOrNull { it.id == selectedBranchId }?.let { "${it.name} (${it.code})" }.orEmpty()
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.savings_branch_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            branches.forEach { b ->
                DropdownMenuItem(
                    text = { Text("${b.name} (${b.code})") },
                    onClick = {
                        onSelect(b.id)
                        expanded = false
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun PaymentAccountDropdownPicker(
    accounts: List<FinancialAccountDto>,
    paymentMode: String,
    branchId: String?,
    selectedId: String?,
    enabled: Boolean,
    onSelect: (String?) -> Unit,
) {
    val compatibleAccounts = remember(accounts, paymentMode, branchId) {
        accounts.filter { SavingsViewModel.isPaymentAccountCompatible(it, paymentMode, branchId) }
    }
    if (compatibleAccounts.isEmpty()) return
    var expanded by remember { mutableStateOf(false) }
    val noneLabel = stringResource(R.string.savings_payment_account_none)
    val selectedLabel = compatibleAccounts.firstOrNull { it.id == selectedId }?.name ?: noneLabel
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.savings_payment_account_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            DropdownMenuItem(
                text = { Text(noneLabel) },
                onClick = {
                    onSelect(null)
                    expanded = false
                },
            )
            compatibleAccounts.forEach { acc ->
                DropdownMenuItem(
                    text = { Text("${acc.name.orEmpty()} (${acc.accountType.orEmpty()})") },
                    onClick = {
                        onSelect(acc.id)
                        expanded = false
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ProductDropdownPicker(
    products: List<ProductDto>,
    selectedProductId: String?,
    enabled: Boolean,
    onSelect: (ProductDto?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val noneLabel = stringResource(R.string.savings_product_none)
    val selectedLabel = products.firstOrNull { it.id == selectedProductId }?.name ?: noneLabel
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.savings_product_optional_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            DropdownMenuItem(
                text = { Text(noneLabel) },
                onClick = {
                    onSelect(null)
                    expanded = false
                },
            )
            products.forEach { product ->
                DropdownMenuItem(
                    text = { Text(product.name.orEmpty()) },
                    onClick = {
                        onSelect(product)
                        expanded = false
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun VariantDropdownPicker(
    variants: List<ProductVariantDto>,
    selectedVariantId: String?,
    enabled: Boolean,
    onSelect: (ProductVariantDto?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val noneLabel = stringResource(R.string.savings_variant_default)
    val selectedLabel = variants.firstOrNull { it.id == selectedVariantId }?.name ?: noneLabel
    ExposedDropdownMenuBox(expanded = expanded && enabled, onExpandedChange = { if (enabled) expanded = !expanded }) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.savings_variant_optional_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded && enabled) },
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = expanded && enabled, onDismissRequest = { expanded = false }) {
            DropdownMenuItem(
                text = { Text(noneLabel) },
                onClick = {
                    onSelect(null)
                    expanded = false
                },
            )
            variants.forEach { variant ->
                DropdownMenuItem(
                    text = { Text(variant.name.orEmpty()) },
                    onClick = {
                        onSelect(variant)
                        expanded = false
                    },
                )
            }
        }
    }
}
