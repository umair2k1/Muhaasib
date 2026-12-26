package com.muhaasib.app.ui.savings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.CardGiftcard
import androidx.compose.material.icons.filled.Discount
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.PrimaryScrollableTabRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.CustomerSavingsSummaryDto
import com.muhaasib.app.api.generated.models.ProductDto
import com.muhaasib.app.api.generated.models.ProductVariantDto
import com.muhaasib.app.api.generated.models.SavingsSchemePolicyDto
import com.muhaasib.app.data.repository.SavingsLimits
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens

@OptIn(ExperimentalMaterial3Api::class)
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
    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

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
        Column(modifier = Modifier.fillMaxSize()) {
            SavingsPolicyBanner(
                policy = state.policy,
                isOwner = state.isOwner,
                onRefresh = onRefreshAll,
                onEditPolicy = onOpenPolicyDialog,
            )

            PrimaryScrollableTabRow(
                selectedTabIndex = state.selectedTab.ordinal,
                edgePadding = 12.dp,
            ) {
                Tab(
                    selected = state.selectedTab == SavingsTab.ACCOUNTS,
                    onClick = { onSelectTab(SavingsTab.ACCOUNTS) },
                    text = { Text(stringResource(R.string.savings_tab_accounts), maxLines = 1, softWrap = false) },
                )
                Tab(
                    selected = state.selectedTab == SavingsTab.GIFTS,
                    onClick = { onSelectTab(SavingsTab.GIFTS) },
                    text = { Text(stringResource(R.string.savings_tab_gifts), maxLines = 1, softWrap = false) },
                )
                Tab(
                    selected = state.selectedTab == SavingsTab.APPROVALS,
                    onClick = { onSelectTab(SavingsTab.APPROVALS) },
                    text = { Text(stringResource(R.string.savings_tab_approvals), maxLines = 1, softWrap = false) },
                )
                Tab(
                    selected = state.selectedTab == SavingsTab.POLICY,
                    onClick = { onSelectTab(SavingsTab.POLICY) },
                    text = { Text(stringResource(R.string.savings_tab_policy), maxLines = 1, softWrap = false) },
                )
            }

            if (state.actionError != null) {
                ApiErrorBanner(
                    error = state.actionError,
                    onDismiss = onDismissActionError,
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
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
                    locale = activeLocale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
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

    if (state.selectedCustomerId != null) {
        CustomerSavingsDetailSheet(
            state = state,
            locale = activeLocale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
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
        EnrollCustomerSheet(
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
        CloseSavingsAccountSheet(
            draft = draft,
            isSubmitting = state.isSubmittingAction,
            onReasonChanged = onUpdateCloseReason,
            onDiscardRetry = onDiscardCloseRetry,
            onDismiss = onDismissCloseDialog,
            onSubmit = onSubmitCloseAccount,
        )
    }

    state.depositDraft?.let { draft ->
        SavingsDepositSheet(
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
        SavingsBonusSheet(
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
        SavingsWithdrawalSheet(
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
        SavingsTransferSheet(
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
        SavingsUdhaarSettlementSheet(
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
        SavingsGiftSheet(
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
        SavingsPolicyEditSheet(
            draft = draft,
            isSubmitting = state.isSubmittingAction,
            onUpdate = onUpdatePolicyDraft,
            onDiscardRetry = onDiscardPolicyRetry,
            onDismiss = onDismissPolicyDialog,
            onSubmit = onSubmitPolicy,
        )
    }

    state.specialPriceDraft?.let { draft ->
        SavingsSpecialPriceSheet(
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
    Surface(
        modifier = Modifier
            .fillMaxWidth()
            .padding(horizontal = 16.dp, vertical = 8.dp),
        shape = MuhaasibShapeTokens.HeroCard,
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
            Icon(
                imageVector = Icons.Default.Discount,
                contentDescription = null,
                modifier = Modifier.size(20.dp),
            )
            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(
                    text = stringResource(
                        R.string.savings_benefit_banner_title,
                        pct.stripTrailingZeros().toPlainString(),
                        stackingLabel,
                    ),
                    style = MaterialTheme.typography.labelLarge,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    text = stringResource(R.string.savings_separation_disclaimer),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSecondaryContainer.copy(alpha = 0.85f),
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            if (isOwner) {
                IconButton(onClick = onEditPolicy, modifier = Modifier.size(48.dp)) {
                    Icon(Icons.Default.Edit, contentDescription = stringResource(R.string.savings_edit_policy_button))
                }
            }
            IconButton(onClick = onRefresh, modifier = Modifier.size(48.dp)) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }
    }
}
