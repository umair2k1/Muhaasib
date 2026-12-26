package com.muhaasib.app.ui.approvals

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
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
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.FilterList
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Badge
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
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
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.ApprovalOperationTypes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.theme.MuhaasibMotion
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import java.math.BigDecimal
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

internal data class PriceSuggestionTerms(
    val sellPrice: BigDecimal?,
    val wholesalePrice: BigDecimal?,
    val minimumSellingPrice: BigDecimal?,
)

internal data class ManualUdhaariApprovalTerms(
    val customerName: String?,
    val isNewCustomer: Boolean,
    val newCustomerPhone: String?,
    val udhaariType: String?,
    val amount: BigDecimal?,
    val entryDate: String?,
    val dueDate: String?,
    val paymentMode: String?,
    val paymentAccountName: String?,
    val notes: String?,
    val creditLimitBreached: Boolean,
    val thresholdExceeded: Boolean,
)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ApprovalsScreen(
    state: ApprovalsUiState,
    onSelectFilter: (ApprovalFilterTab) -> Unit,
    onSelectOperationType: (String?) -> Unit,
    onSetBranchScoped: (Boolean) -> Unit,
    onRefresh: () -> Unit,
    onLoadMore: () -> Unit,
    onOpenDetail: (ApprovalRequestDto) -> Unit,
    onCloseDetail: () -> Unit,
    onRetryDetailReload: () -> Unit = {},
    onApprove: (ApprovalRequestDto, String?) -> Unit,
    onReject: (ApprovalRequestDto, String?) -> Unit,
    onDismissError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    if (!state.isOwner) {
        OwnerOnlyBlockedState(modifier = modifier)
        return
    }

    var showFilterSheet by remember { mutableStateOf(false) }
    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)
    val activeFilterCount = (if (state.branchScoped && state.activeBranch != null) 1 else 0) +
        (if (state.selectedOperationType != null) 1 else 0)

    Column(
        modifier = modifier
            .fillMaxSize()
            .padding(horizontal = 16.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        // Compact expressive status bar (no duplicate screen title)
        Surface(
            modifier = Modifier.fillMaxWidth(),
            shape = MuhaasibShapeTokens.HeroCard,
            color = if (state.pendingCountStale) {
                MaterialTheme.colorScheme.errorContainer.copy(alpha = 0.7f)
            } else {
                MaterialTheme.colorScheme.surfaceContainerLow
            },
        ) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 10.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                if (state.pendingCount > 0) {
                    Badge(
                        containerColor = MaterialTheme.colorScheme.primary,
                        contentColor = MaterialTheme.colorScheme.onPrimary,
                    ) {
                        Text(
                            text = state.pendingCount.toString(),
                            style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                        )
                    }
                }
                Text(
                    text = if (state.pendingCountStale) {
                        stringResource(R.string.approvals_pending_stale_summary, state.pendingCount)
                    } else {
                        stringResource(R.string.approvals_pending_summary, state.pendingCount)
                    },
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.Medium,
                    color = if (state.pendingCountStale) {
                        MaterialTheme.colorScheme.onErrorContainer
                    } else {
                        MaterialTheme.colorScheme.onSurface
                    },
                    modifier = Modifier.weight(1f),
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
                IconButton(
                    onClick = { showFilterSheet = true },
                    modifier = Modifier.size(48.dp),
                ) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(
                            imageVector = Icons.Default.FilterList,
                            contentDescription = stringResource(R.string.action_filter),
                            tint = if (activeFilterCount > 0) {
                                MaterialTheme.colorScheme.primary
                            } else {
                                MaterialTheme.colorScheme.onSurfaceVariant
                            },
                        )
                        if (activeFilterCount > 0) {
                            Badge(modifier = Modifier.align(Alignment.TopEnd)) {
                                Text(activeFilterCount.toString())
                            }
                        }
                    }
                }
                IconButton(
                    onClick = onRefresh,
                    enabled = !state.isLoading,
                    modifier = Modifier.size(48.dp),
                ) {
                    if (state.isLoading) {
                        MuhaasibLoadingIndicator(size = 20.dp)
                    } else {
                        Icon(
                            imageVector = Icons.Default.Refresh,
                            contentDescription = stringResource(R.string.action_refresh),
                        )
                    }
                }
            }
        }

        // Scrollable decision pills (prevents clipping in English/Hindi/Urdu)
        LazyRow(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            contentPadding = PaddingValues(end = 4.dp),
        ) {
            items(ApprovalFilterTab.entries) { tab ->
                val label = approvalFilterLabel(tab)
                FilterChip(
                    selected = state.selectedFilter == tab,
                    onClick = { onSelectFilter(tab) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = {
                        Text(
                            text = label,
                            maxLines = 1,
                            softWrap = false,
                        )
                    },
                )
            }
        }

        // Active secondary filter summary pills
        if (activeFilterCount > 0) {
            LazyRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (state.branchScoped && state.activeBranch != null) {
                    item(key = "branch-chip") {
                        StatusPill(
                            text = stringResource(R.string.approvals_branch_filter_active, state.activeBranch.code),
                            tone = StatusTone.INFO,
                        )
                    }
                }
                state.selectedOperationType?.let { opType ->
                    item(key = "op-chip") {
                        StatusPill(
                            text = localizedOperationType(opType),
                            tone = StatusTone.PRIMARY,
                        )
                    }
                }
            }
        }

        if (state.error != null) {
            ApiErrorBanner(
                error = state.error,
                actionLabel = stringResource(R.string.action_retry),
                onAction = onRefresh,
                onDismiss = onDismissError,
                screenContext = "Approvals Inbox",
            )
        }

        if (state.actionError != null && state.selectedDetail == null) {
            ApiErrorBanner(
                error = state.actionError,
                onDismiss = onDismissActionError,
                screenContext = "Approvals Decision",
            )
        }

        PullToRefreshBox(
            isRefreshing = state.isLoading && state.items.isNotEmpty(),
            onRefresh = onRefresh,
            modifier = Modifier
                .weight(1f)
                .fillMaxWidth(),
        ) {
            AnimatedContent(
                targetState = Triple(
                    state.isLoading && state.items.isEmpty(),
                    state.items.isEmpty(),
                    state.selectedFilter,
                ),
                transitionSpec = {
                    fadeIn(MuhaasibMotion.calmEffects()) togetherWith fadeOut(MuhaasibMotion.calmEffects())
                },
                label = "approvals_body",
            ) { (isInitialLoading, isEmpty, _) ->
                when {
                    isInitialLoading -> SkeletonListPlaceholder(rowCount = 5)
                    isEmpty -> Box(
                        modifier = Modifier.fillMaxSize(),
                        contentAlignment = Alignment.Center,
                    ) {
                        EmptyState(
                            illustrationRes = R.drawable.ic_empty_inbox,
                            title = stringResource(R.string.approvals_empty),
                            message = stringResource(R.string.approvals_empty_subtitle),
                            actionLabel = stringResource(R.string.action_refresh),
                            onAction = onRefresh,
                        )
                    }
                    else -> LazyColumn(
                        modifier = Modifier.fillMaxSize(),
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                        contentPadding = PaddingValues(bottom = 24.dp),
                    ) {
                        items(
                            items = state.items,
                            key = { it.id ?: "${it.operationType}-${it.requestedAt}-${it.requesterUserId}" },
                        ) { item ->
                            val isBusy = item.id != null && item.id in state.decidingIds
                            ApprovalRequestCard(
                                item = item,
                                locale = activeLocale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                                isBusy = isBusy,
                                onOpenDetail = { onOpenDetail(item) },
                                onApprove = { onApprove(item, null) },
                                onReject = { onReject(item, null) },
                            )
                        }

                        if (state.hasMore) {
                            item(key = "load-more") {
                                Box(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(vertical = 8.dp),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    OutlinedButton(
                                        onClick = onLoadMore,
                                        enabled = !state.isLoadingMore,
                                        shape = MuhaasibShapeTokens.Pill,
                                        modifier = Modifier.heightIn(min = 48.dp),
                                    ) {
                                        if (state.isLoadingMore) {
                                            MuhaasibLoadingIndicator(size = 16.dp)
                                            Spacer(Modifier.width(8.dp))
                                        }
                                        Text(stringResource(R.string.approvals_load_more))
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    if (showFilterSheet) {
        ApprovalsFilterSheet(
            activeBranchCode = state.activeBranch?.code,
            branchScoped = state.branchScoped,
            selectedOperationType = state.selectedOperationType,
            onSetBranchScoped = onSetBranchScoped,
            onSelectOperationType = onSelectOperationType,
            onDismiss = { showFilterSheet = false },
        )
    }

    val detail = state.selectedDetail
    if (detail != null) {
        val isBusy = detail.id != null && detail.id in state.decidingIds
        ApprovalDetailSheet(
            item = detail,
            locale = activeLocale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
            isLoadingDetail = state.isLoadingDetail,
            detailReloadRequired = state.detailReloadRequired,
            isBusy = isBusy,
            actionError = state.actionError,
            onDismissActionError = onDismissActionError,
            onRetryDetailReload = onRetryDetailReload,
            onApprove = { note -> onApprove(detail, note) },
            onReject = { note -> onReject(detail, note) },
            onDismiss = onCloseDetail,
        )
    }
}

@Composable
private fun OwnerOnlyBlockedState(modifier: Modifier = Modifier) {
    Box(
        modifier = modifier
            .fillMaxSize()
            .padding(24.dp),
        contentAlignment = Alignment.Center,
    ) {
        Surface(
            shape = MuhaasibShapeTokens.HeroCard,
            color = MaterialTheme.colorScheme.errorContainer,
            contentColor = MaterialTheme.colorScheme.onErrorContainer,
        ) {
            Column(
                modifier = Modifier.padding(24.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Icon(
                    imageVector = Icons.Default.Lock,
                    contentDescription = null,
                    modifier = Modifier.size(36.dp),
                )
                Text(
                    text = stringResource(R.string.approvals_owner_only_title),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold,
                )
                Text(
                    text = stringResource(R.string.approvals_owner_only_message),
                    style = MaterialTheme.typography.bodyMedium,
                )
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ApprovalRequestCard(
    item: ApprovalRequestDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    isBusy: Boolean,
    onOpenDetail: () -> Unit,
    onApprove: () -> Unit,
    onReject: () -> Unit,
) {
    val isPending = item.decision == ApprovalDecisions.PENDING
    val isPriceSuggestion = item.operationType == ApprovalOperationTypes.PRICE_SUGGESTION
    val isStandaloneUdhaari = item.operationType == ApprovalOperationTypes.MANUAL_UDHAARI_THRESHOLD ||
        (item.operationType == ApprovalOperationTypes.CREDIT_LIMIT_BREACH &&
            item.entityType.equals("CustomerUdhaari", ignoreCase = true))
    val priceTerms = remember(item.operationType, item.metadataJson) {
        if (isPriceSuggestion) parsePriceSuggestionTerms(item.metadataJson) else null
    }
    val udhaariTerms = remember(item.operationType, item.entityType, item.metadataJson) {
        if (isStandaloneUdhaari) parseManualUdhaariTerms(item.metadataJson) else null
    }
    val requesterText = item.requesterDisplayName?.takeIf { it.isNotBlank() }
        ?: item.requesterUserId.orEmpty().take(8)
    val branchText = formatBranchLabel(item)

    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier
            .fillMaxWidth()
            .clip(MaterialTheme.shapes.large)
            .clickable(onClick = onOpenDetail),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(12.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                InitialsAvatar(name = requesterText, size = 40.dp)
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = localizedOperationType(item.operationType),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Text(
                        text = if (branchText != null) "$requesterText • $branchText" else requesterText,
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
                DecisionBadge(decision = item.decision)
            }

            if (udhaariTerms != null) {
                val typeLabel = if (udhaariTerms.udhaariType == "CashGiven") {
                    stringResource(R.string.udhaari_type_cash_given)
                } else {
                    stringResource(R.string.udhaari_type_unitemized)
                }
                val customerLabel = buildString {
                    append(udhaariTerms.customerName.orEmpty().ifBlank { "-" })
                    if (udhaariTerms.isNewCustomer) {
                        append(" (")
                        append(stringResource(R.string.udhaari_new_customer_badge))
                        append(")")
                    }
                }
                Text(
                    text = stringResource(R.string.approvals_udhaari_summary, customerLabel, typeLabel),
                    style = MaterialTheme.typography.bodySmall,
                    fontWeight = FontWeight.Medium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                if (!udhaariTerms.paymentAccountName.isNullOrBlank()) {
                    Text(
                        text = stringResource(
                            R.string.approvals_udhaari_account,
                            udhaariTerms.paymentMode.orEmpty(),
                            udhaariTerms.paymentAccountName,
                        ),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }

            if (isPriceSuggestion) {
                val targetLabel = listOfNotNull(item.entityType, item.entityId?.takeIf { it.isNotBlank() })
                    .joinToString(" • ")
                if (targetLabel.isNotBlank()) {
                    Text(
                        text = stringResource(R.string.approvals_target_variant, targetLabel),
                        style = MaterialTheme.typography.bodySmall,
                        fontWeight = FontWeight.Medium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                if (priceTerms != null) {
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        if (priceTerms.sellPrice != null) {
                            Text(
                                text = stringResource(R.string.approvals_tier_sell, Formatters.currency(priceTerms.sellPrice)),
                                style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                                fontWeight = FontWeight.SemiBold,
                            )
                        }
                        if (priceTerms.wholesalePrice != null) {
                            Text(
                                text = stringResource(R.string.approvals_tier_wholesale, Formatters.currency(priceTerms.wholesalePrice)),
                                style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                                fontWeight = FontWeight.SemiBold,
                            )
                        }
                        if (priceTerms.minimumSellingPrice != null) {
                            Text(
                                text = stringResource(R.string.approvals_tier_msp, Formatters.currency(priceTerms.minimumSellingPrice)),
                                style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                                fontWeight = FontWeight.SemiBold,
                            )
                        }
                    }
                }
                if (item.baselineValue != null) {
                    Text(
                        text = stringResource(
                            R.string.approvals_baseline_value,
                            Formatters.currency(item.baselineValue),
                        ),
                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            } else if (item.requestedValue != null || item.baselineValue != null) {
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    if (item.requestedValue != null) {
                        Text(
                            text = stringResource(
                                R.string.approvals_requested_value,
                                Formatters.currency(item.requestedValue),
                            ),
                            style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                            fontWeight = FontWeight.SemiBold,
                        )
                    }
                    if (item.baselineValue != null) {
                        Text(
                            text = stringResource(
                                R.string.approvals_baseline_value,
                                Formatters.currency(item.baselineValue),
                            ),
                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }

            if (!item.requestReason.isNullOrBlank()) {
                Text(
                    text = item.requestReason,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurface,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
            }

            val requestedAtFormatted = item.requestedAt?.let {
                MuhaasibDateFormatters.friendlyDateTime(
                    isoTimestamp = it.toString(),
                    locale = locale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
                )
            }
            if (!requestedAtFormatted.isNullOrBlank()) {
                Text(
                    text = requestedAtFormatted,
                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }

            if (!isPending && !item.decisionComment.isNullOrBlank()) {
                Text(
                    text = stringResource(R.string.approvals_decision_note_format, item.decisionComment),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
            }

            if (isPending) {
                HorizontalDivider(
                    color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f),
                    modifier = Modifier.padding(top = 2.dp),
                )
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    if (isBusy) {
                        MuhaasibLoadingIndicator(size = 20.dp)
                    }
                    OutlinedButton(
                        onClick = onReject,
                        enabled = !isBusy,
                        shape = MuhaasibShapeTokens.Pill,
                        colors = ButtonDefaults.outlinedButtonColors(
                            contentColor = MaterialTheme.colorScheme.error,
                        ),
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Default.Close,
                            contentDescription = null,
                            modifier = Modifier.size(16.dp),
                        )
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.approvals_action_reject), maxLines = 1, softWrap = false)
                    }
                    if (isPriceSuggestion) {
                        // Force explicit review of target variant & all tier prices before approving.
                        Button(
                            onClick = onOpenDetail,
                            enabled = !isBusy,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.approvals_action_review), maxLines = 1, softWrap = false)
                        }
                    } else {
                        Button(
                            onClick = onApprove,
                            enabled = !isBusy,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Default.Check,
                                contentDescription = null,
                                modifier = Modifier.size(16.dp),
                            )
                            Spacer(Modifier.width(4.dp))
                            Text(stringResource(R.string.approvals_action_approve), maxLines = 1, softWrap = false)
                        }
                    }
                }
            }
        }
    }
}

@Composable
internal fun DecisionBadge(decision: String?) {
    val (tone, label) = when (decision) {
        ApprovalDecisions.PENDING -> StatusTone.WARNING to stringResource(R.string.approvals_filter_pending)
        ApprovalDecisions.APPROVED -> StatusTone.SUCCESS to stringResource(R.string.approvals_filter_approved)
        ApprovalDecisions.REJECTED -> StatusTone.ERROR to stringResource(R.string.approvals_filter_rejected)
        ApprovalDecisions.CANCELLED -> StatusTone.NEUTRAL to stringResource(R.string.approvals_filter_cancelled)
        else -> StatusTone.NEUTRAL to decision.orEmpty()
    }
    StatusPill(text = label, tone = tone, showDot = decision == ApprovalDecisions.PENDING)
}

@Composable
internal fun approvalFilterLabel(tab: ApprovalFilterTab): String = when (tab) {
    ApprovalFilterTab.PENDING -> stringResource(R.string.approvals_filter_pending)
    ApprovalFilterTab.APPROVED -> stringResource(R.string.approvals_filter_approved)
    ApprovalFilterTab.REJECTED -> stringResource(R.string.approvals_filter_rejected)
    ApprovalFilterTab.CANCELLED -> stringResource(R.string.approvals_filter_cancelled)
    ApprovalFilterTab.ALL -> stringResource(R.string.approvals_filter_all)
}

@Composable
internal fun localizedOperationType(operationType: String?): String = when (operationType) {
    ApprovalOperationTypes.EXCESS_DISCOUNT -> stringResource(R.string.approvals_op_excess_discount)
    ApprovalOperationTypes.BELOW_MSP_SALE -> stringResource(R.string.approvals_op_below_msp)
    ApprovalOperationTypes.PRICE_SUGGESTION -> stringResource(R.string.approvals_op_price_suggestion)
    ApprovalOperationTypes.CREDIT_LIMIT_BREACH -> stringResource(R.string.approvals_op_credit_limit)
    ApprovalOperationTypes.MANUAL_UDHAARI_THRESHOLD -> stringResource(R.string.approvals_op_manual_udhaari)
    ApprovalOperationTypes.EXPENSE_THRESHOLD -> stringResource(R.string.approvals_op_expense)
    ApprovalOperationTypes.SUPPLIER_PAYMENT_THRESHOLD -> stringResource(R.string.approvals_op_supplier_payment)
    ApprovalOperationTypes.NO_BILL_RETURN -> stringResource(R.string.approvals_op_no_bill_return)
    ApprovalOperationTypes.COMPLETED_SALE_CORRECTION -> stringResource(R.string.approvals_op_sale_correction)
    ApprovalOperationTypes.SAVINGS_WITHDRAWAL -> stringResource(R.string.approvals_op_savings_withdrawal)
    ApprovalOperationTypes.SAVINGS_TRANSFER -> stringResource(R.string.approvals_op_savings_transfer)
    ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT -> stringResource(R.string.approvals_op_savings_udhaar)
    ApprovalOperationTypes.SAVINGS_DISCOUNT_STACK_OVERRIDE -> stringResource(R.string.approvals_op_savings_discount_override)
    ApprovalOperationTypes.EMPLOYEE_ADVANCE -> stringResource(R.string.approvals_op_employee_advance)
    ApprovalOperationTypes.CASH_DISCREPANCY -> stringResource(R.string.approvals_op_cash_discrepancy)
    ApprovalOperationTypes.SHOP_DAY_REOPEN -> stringResource(R.string.approvals_op_shop_day_reopen)
    ApprovalOperationTypes.OFFLINE_QUEUE_LIMIT_BREACH -> stringResource(R.string.approvals_op_offline_queue_limit)
    ApprovalOperationTypes.OFFLINE_DUPLICATE_SALE -> stringResource(R.string.approvals_op_offline_duplicate_sale)
    else -> operationType.orEmpty().ifBlank { stringResource(R.string.approvals_op_unknown) }
}

internal fun formatBranchLabel(item: ApprovalRequestDto): String? {
    val name = item.branchName?.takeIf { it.isNotBlank() }
    val code = item.branchCode?.takeIf { it.isNotBlank() }
    return when {
        name != null && code != null -> "$name ($code)"
        name != null -> name
        code != null -> code
        else -> null
    }
}

internal fun formatApprovalTimestamp(
    value: OffsetDateTime?,
    formatter: DateTimeFormatter,
): String? {
    if (value == null) return null
    return value.atZoneSameInstant(ZoneId.systemDefault()).format(formatter)
}

internal fun parsePriceSuggestionTerms(metadataJson: String?): PriceSuggestionTerms? {
    if (metadataJson.isNullOrBlank()) return null
    val obj = runCatching {
        MuhaasibJson.instance.parseToJsonElement(metadataJson) as? JsonObject
    }.getOrNull() ?: return null
    val ci = obj.entries.associate { (k, v) -> k.lowercase(Locale.ROOT) to v }
    fun readDecimal(key: String): BigDecimal? {
        val primitive = ci[key] as? JsonPrimitive ?: return null
        if (primitive.content == "null") return null
        return primitive.content.toBigDecimalOrNull()
    }
    val sell = readDecimal("sellprice")
    val wholesale = readDecimal("wholesaleprice")
    val msp = readDecimal("minimumsellingprice")
    if (sell == null && wholesale == null && msp == null) return null
    return PriceSuggestionTerms(
        sellPrice = sell,
        wholesalePrice = wholesale,
        minimumSellingPrice = msp,
    )
}

internal fun parseManualUdhaariTerms(metadataJson: String?): ManualUdhaariApprovalTerms? {
    if (metadataJson.isNullOrBlank()) return null
    val obj = runCatching {
        MuhaasibJson.instance.parseToJsonElement(metadataJson) as? JsonObject
    }.getOrNull() ?: return null
    val ci = obj.entries.associate { (k, v) -> k.lowercase(Locale.ROOT) to v }
    fun readStr(key: String): String? {
        val primitive = ci[key] as? JsonPrimitive ?: return null
        return primitive.content.takeIf { it.isNotBlank() && it != "null" }
    }
    fun readDecimal(key: String): BigDecimal? = readStr(key)?.toBigDecimalOrNull()
    fun readBool(key: String): Boolean = readStr(key).equals("true", ignoreCase = true)
    val newCustomerObj = ci["newcustomer"] as? JsonObject
    val newCustomerCi = newCustomerObj?.entries?.associate { (k, v) -> k.lowercase(Locale.ROOT) to v }
    val newCustomerPhone = (newCustomerCi?.get("phone") as? JsonPrimitive)
        ?.content?.takeIf { it.isNotBlank() && it != "null" }
    return ManualUdhaariApprovalTerms(
        customerName = readStr("customername"),
        isNewCustomer = newCustomerObj != null,
        newCustomerPhone = newCustomerPhone,
        udhaariType = readStr("udhaaritype"),
        amount = readDecimal("amount"),
        entryDate = readStr("entrydate"),
        dueDate = readStr("duedate"),
        paymentMode = readStr("paymentmode"),
        paymentAccountName = readStr("paymentaccountname"),
        notes = readStr("notes"),
        creditLimitBreached = readBool("creditlimitbreached"),
        thresholdExceeded = readBool("thresholdexceeded"),
    )
}

internal fun parseMetadataEntries(metadataJson: String?): List<Pair<String, String>> {
    if (metadataJson.isNullOrBlank()) return emptyList()
    val obj = runCatching {
        MuhaasibJson.instance.parseToJsonElement(metadataJson) as? JsonObject
    }.getOrNull() ?: return emptyList()
    return obj.entries.map { (key, element) ->
        val formatted = when (element) {
            is JsonPrimitive -> element.content
            is JsonArray -> element.joinToString(", ") { (it as? JsonPrimitive)?.content ?: it.toString() }
            else -> element.toString()
        }
        key to formatted
    }
}
