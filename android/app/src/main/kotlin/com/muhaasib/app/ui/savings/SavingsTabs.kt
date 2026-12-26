package com.muhaasib.app.ui.savings

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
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
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.CustomerSavingsAccountDto
import com.muhaasib.app.api.generated.models.ProductDto
import com.muhaasib.app.api.generated.models.ProductVariantDto
import com.muhaasib.app.api.generated.models.SavingsGiftDto
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.ApprovalOperationTypes
import com.muhaasib.app.data.repository.SavingsAccountStatuses
import com.muhaasib.app.data.repository.SavingsLimits
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.util.Locale

@Composable
internal fun AccountsTabContent(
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
            .padding(horizontal = 16.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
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
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onStatusFilterChanged(SavingsAccountStatuses.ACTIVE) },
                label = { Text(stringResource(R.string.savings_status_active), maxLines = 1, softWrap = false) },
            )
            FilterChip(
                selected = state.statusFilter == SavingsAccountStatuses.CLOSED,
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onStatusFilterChanged(SavingsAccountStatuses.CLOSED) },
                label = { Text(stringResource(R.string.savings_status_closed), maxLines = 1, softWrap = false) },
            )
            FilterChip(
                selected = state.statusFilter == null,
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onStatusFilterChanged(null) },
                label = { Text(stringResource(R.string.savings_filter_all), maxLines = 1, softWrap = false) },
            )
        }
        OutlinedTextField(
            value = state.searchQuery,
            onValueChange = onSearchQueryChanged,
            placeholder = {
                Text(
                    stringResource(R.string.savings_search_hint),
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            },
            leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
            trailingIcon = {
                IconButton(onClick = onApplySearch, modifier = Modifier.size(48.dp)) {
                    Icon(Icons.Default.Search, contentDescription = stringResource(R.string.action_search))
                }
            },
            singleLine = true,
            shape = MuhaasibShapeTokens.Pill,
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
            keyboardActions = KeyboardActions(onSearch = { onApplySearch() }),
            modifier = Modifier.fillMaxWidth(),
        )
        if (state.isLoadingAccounts && state.accounts.isEmpty()) {
            SkeletonListPlaceholder(rowCount = 4)
        } else if (state.accounts.isEmpty()) {
            Box(
                modifier = Modifier
                    .weight(1f)
                    .fillMaxWidth()
                    .padding(bottom = 80.dp),
                contentAlignment = Alignment.Center,
            ) {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_accounts,
                    title = stringResource(R.string.savings_no_accounts),
                    message = stringResource(R.string.savings_separation_disclaimer),
                )
            }
        } else {
            LazyColumn(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(10.dp),
                contentPadding = PaddingValues(bottom = 96.dp),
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
    val isClosed = account.status.equals(SavingsAccountStatuses.CLOSED, ignoreCase = true)

    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier
            .fillMaxWidth()
            .clip(MaterialTheme.shapes.large)
            .clickable(onClick = onClick),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(12.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                InitialsAvatar(name = account.customerName.orEmpty(), size = 40.dp)
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        account.customerName.orEmpty(),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                    if (!account.customerPhone.isNullOrBlank()) {
                        Text(
                            account.customerPhone,
                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
                StatusPill(
                    text = stringResource(if (isClosed) R.string.savings_status_closed else R.string.savings_status_active),
                    tone = if (isClosed) StatusTone.NEUTRAL else StatusTone.SUCCESS,
                )
            }
            HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f))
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
                    CurrencyText(
                        amount = savingsBalance,
                        style = MaterialTheme.typography.titleMedium,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }
                Column(horizontalAlignment = Alignment.End) {
                    Text(
                        text = stringResource(R.string.savings_udhaar_separate_label),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    CurrencyText(
                        amount = udhaarBalance,
                        style = MaterialTheme.typography.titleMedium,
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
internal fun GiftsTabContent(
    state: SavingsUiState,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onSetCustomerFilter: (String?) -> Unit,
    onDismissError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 16.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.giftsError != null) {
            ApiErrorBanner(error = state.giftsError, onDismiss = onDismissError)
        }
        if (state.giftsCustomerFilterId != null) {
            val name = state.customers.firstOrNull { it.id == state.giftsCustomerFilterId }?.name
                ?: state.giftsCustomerFilterId
            FilterChip(
                selected = true,
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onSetCustomerFilter(null) },
                label = { Text(stringResource(R.string.savings_gift_filter_chip, name)) },
            )
        }
        if (state.isLoadingGifts && state.gifts.isEmpty()) {
            SkeletonListPlaceholder(rowCount = 4)
        } else if (state.gifts.isEmpty()) {
            Box(
                modifier = Modifier
                    .weight(1f)
                    .fillMaxWidth()
                    .padding(bottom = 80.dp),
                contentAlignment = Alignment.Center,
            ) {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_inbox,
                    title = stringResource(R.string.savings_no_gifts),
                    message = stringResource(R.string.savings_separation_disclaimer),
                )
            }
        } else {
            LazyColumn(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(10.dp),
                contentPadding = PaddingValues(bottom = 96.dp),
            ) {
                items(state.gifts, key = { it.id ?: "${it.customerId}_${it.createdAt}" }) { gift ->
                    SavingsGiftCard(gift = gift, locale = locale, todayLabel = todayLabel, yesterdayLabel = yesterdayLabel)
                }
            }
        }
    }
}

@Composable
private fun SavingsGiftCard(
    gift: SavingsGiftDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
) {
    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(gift.itemDescription.orEmpty(), fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
                CurrencyText(
                    amount = gift.estimatedValue ?: BigDecimal.ZERO,
                    style = MaterialTheme.typography.titleSmall,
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
                    gift.givenDate?.let {
                        MuhaasibDateFormatters.friendlyDate(it, locale = locale, todayLabel = todayLabel, yesterdayLabel = yesterdayLabel)
                    },
                    gift.branchName,
                    if (gift.stockDeducted == true) stringResource(R.string.savings_gift_stock_deducted) else null,
                    gift.recordedByUserName?.takeIf { it.isNotBlank() },
                ).joinToString(" • "),
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            if (!gift.notes.isNullOrBlank()) {
                Text(gift.notes, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun ApprovalsTabContent(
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
            .padding(horizontal = 16.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        if (state.approvalsError != null) {
            ApiErrorBanner(error = state.approvalsError, onDismiss = onDismissError)
        }
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            FilterChip(
                selected = state.approvalDecisionFilter == null,
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onSetDecisionFilter(null) },
                label = { Text(stringResource(R.string.savings_filter_all)) },
            )
            FilterChip(
                selected = state.approvalDecisionFilter == ApprovalDecisions.PENDING,
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onSetDecisionFilter(ApprovalDecisions.PENDING) },
                label = { Text(stringResource(R.string.savings_approval_pending)) },
            )
            FilterChip(
                selected = state.approvalDecisionFilter == ApprovalDecisions.APPROVED,
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onSetDecisionFilter(ApprovalDecisions.APPROVED) },
                label = { Text(stringResource(R.string.savings_approval_approved)) },
            )
            FilterChip(
                selected = state.approvalDecisionFilter == ApprovalDecisions.REJECTED,
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onSetDecisionFilter(ApprovalDecisions.REJECTED) },
                label = { Text(stringResource(R.string.savings_approval_rejected)) },
            )
        }
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            FilterChip(
                selected = state.approvalOperationFilter == null,
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onSetOperationFilter(null) },
                label = { Text(stringResource(R.string.savings_filter_all)) },
            )
            FilterChip(
                selected = state.approvalOperationFilter == ApprovalOperationTypes.SAVINGS_WITHDRAWAL,
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onSetOperationFilter(ApprovalOperationTypes.SAVINGS_WITHDRAWAL) },
                label = { Text(stringResource(R.string.approvals_op_savings_withdrawal)) },
            )
            FilterChip(
                selected = state.approvalOperationFilter == ApprovalOperationTypes.SAVINGS_TRANSFER,
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onSetOperationFilter(ApprovalOperationTypes.SAVINGS_TRANSFER) },
                label = { Text(stringResource(R.string.approvals_op_savings_transfer)) },
            )
            FilterChip(
                selected = state.approvalOperationFilter == ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT,
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onSetOperationFilter(ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT) },
                label = { Text(stringResource(R.string.approvals_op_savings_udhaar)) },
            )
        }
        if (state.isLoadingApprovals && state.approvals.isEmpty()) {
            SkeletonListPlaceholder(rowCount = 4)
        } else if (state.approvals.isEmpty()) {
            Box(
                modifier = Modifier
                    .weight(1f)
                    .fillMaxWidth(),
                contentAlignment = Alignment.Center,
            ) {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_inbox,
                    title = stringResource(R.string.savings_no_approvals),
                    message = stringResource(R.string.savings_separation_disclaimer),
                )
            }
        } else {
            LazyColumn(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(10.dp),
                contentPadding = PaddingValues(bottom = 24.dp),
            ) {
                items(state.approvals, key = { it.id ?: "${it.operationType}_${it.requestedAt}" }) { req ->
                    SavingsApprovalCard(req = req, onExecute = { onExecuteApproved(req) })
                }
                if (state.approvalsHasMore) {
                    item(key = "approvals_load_more") {
                        OutlinedButton(
                            onClick = onLoadMore,
                            enabled = !state.isLoadingApprovals,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp),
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
    val tone = when {
        req.decision.equals(ApprovalDecisions.APPROVED, ignoreCase = true) -> StatusTone.SUCCESS
        req.decision.equals(ApprovalDecisions.PENDING, ignoreCase = true) -> StatusTone.WARNING
        req.decision.equals(ApprovalDecisions.REJECTED, ignoreCase = true) -> StatusTone.ERROR
        else -> StatusTone.NEUTRAL
    }
    val customerName = SavingsViewModel.extractMetadataString(req.metadataJson, "customerName")
    val toCustomerName = SavingsViewModel.extractMetadataString(req.metadataJson, "toCustomerName")
    val paymentMode = SavingsViewModel.extractMetadataString(req.metadataJson, "paymentMode")
    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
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
                CurrencyText(
                    amount = req.requestedValue ?: BigDecimal.ZERO,
                    style = MaterialTheme.typography.titleSmall,
                )
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                StatusPill(text = req.decision.orEmpty(), tone = tone)
                val metaLine = listOfNotNull(
                    customerName,
                    if (!toCustomerName.isNullOrBlank()) "→ $toCustomerName" else null,
                    if (!paymentMode.isNullOrBlank()) stringResource(R.string.savings_approval_mode_label, paymentMode) else null,
                    req.branchName,
                ).joinToString(" • ")
                if (metaLine.isNotBlank()) {
                    Text(
                        metaLine,
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        modifier = Modifier.weight(1f),
                    )
                }
            }
            if (!req.requestReason.isNullOrBlank()) {
                Text(req.requestReason, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            if (!req.decisionComment.isNullOrBlank()) {
                Text(req.decisionComment, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.secondary)
            }
            if (isApproved) {
                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
                    Button(
                        onClick = onExecute,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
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
internal fun PolicyTabContent(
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
            .padding(horizontal = 16.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.policyError != null) {
            ApiErrorBanner(error = state.policyError, onDismiss = onDismissPolicyError)
        }
        if (state.productsError != null) {
            ApiErrorBanner(error = state.productsError, onDismiss = onDismissProductsError)
        }
        Surface(
            shape = MuhaasibShapeTokens.HeroCard,
            color = MaterialTheme.colorScheme.surfaceContainerLow,
            modifier = Modifier.fillMaxWidth(),
        ) {
            Column(
                modifier = Modifier.padding(16.dp),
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
                    OutlinedButton(
                        onClick = onOpenPolicyDialog,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.savings_edit_policy_button))
                    }
                }
            }
        }
        Text(
            text = stringResource(R.string.savings_special_prices_title),
            style = MaterialTheme.typography.labelLarge,
            color = MaterialTheme.colorScheme.primary,
        )
        OutlinedTextField(
            value = productSearch,
            onValueChange = { productSearch = it },
            placeholder = {
                Text(
                    stringResource(R.string.savings_product_search_hint),
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            },
            trailingIcon = {
                IconButton(onClick = { onLoadProducts(productSearch) }, modifier = Modifier.size(48.dp)) {
                    Icon(Icons.Default.Search, contentDescription = stringResource(R.string.action_search))
                }
            },
            singleLine = true,
            shape = MuhaasibShapeTokens.Pill,
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
            keyboardActions = KeyboardActions(onSearch = { onLoadProducts(productSearch) }),
            modifier = Modifier.fillMaxWidth(),
        )
        if (state.isLoadingProducts && state.products.isEmpty()) {
            SkeletonListPlaceholder(rowCount = 4)
        } else {
            LazyColumn(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(8.dp),
                contentPadding = PaddingValues(bottom = 24.dp),
            ) {
                items(state.products, key = { it.id ?: it.name.orEmpty() }) { product ->
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.surfaceContainerLow,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(14.dp),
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
                                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                )
                                val special = product.savingsSpecialPrice
                                Text(
                                    text = if (special != null) {
                                        stringResource(R.string.savings_special_price_value, Formatters.currency(special))
                                    } else {
                                        stringResource(R.string.savings_special_price_not_set)
                                    },
                                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                    color = if (special != null) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant,
                                    fontWeight = if (special != null) FontWeight.SemiBold else FontWeight.Normal,
                                )
                            }
                            if (state.isOwner) {
                                OutlinedButton(
                                    onClick = { onOpenSpecialPriceDialog(product, null) },
                                    shape = MuhaasibShapeTokens.Pill,
                                    modifier = Modifier.heightIn(min = 48.dp),
                                ) {
                                    Text(stringResource(R.string.savings_set_price_button), maxLines = 1, softWrap = false)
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
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp),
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
