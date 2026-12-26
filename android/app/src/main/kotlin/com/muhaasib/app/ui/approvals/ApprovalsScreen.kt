package com.muhaasib.app.ui.approvals

import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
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
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Badge
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.ApprovalOperationTypes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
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

    var opMenuExpanded by remember { mutableStateOf(false) }
    val activeLocale = LocalConfiguration.current.locales.let { locales ->
        if (locales.isEmpty) Locale.getDefault() else locales.get(0)
    }
    val timestampFormatter = remember(activeLocale) {
        DateTimeFormatter.ofPattern("dd MMM yyyy, HH:mm", activeLocale)
    }

    Column(
        modifier = modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        // Header summary card
        Card(
            modifier = Modifier.fillMaxWidth(),
            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
        ) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 12.dp, vertical = 10.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Text(
                            text = stringResource(R.string.approvals_screen_title),
                            style = MaterialTheme.typography.titleMedium,
                            fontWeight = FontWeight.Bold,
                        )
                        if (state.pendingCount > 0) {
                            Badge {
                                Text(state.pendingCount.toString())
                            }
                        }
                    }
                    Text(
                        text = if (state.pendingCountStale) {
                            stringResource(R.string.approvals_pending_stale_summary, state.pendingCount)
                        } else {
                            stringResource(R.string.approvals_pending_summary, state.pendingCount)
                        },
                        style = MaterialTheme.typography.bodySmall,
                        color = if (state.pendingCountStale) {
                            MaterialTheme.colorScheme.error
                        } else {
                            MaterialTheme.colorScheme.onSurfaceVariant
                        },
                    )
                }
                IconButton(
                    onClick = onRefresh,
                    enabled = !state.isLoading,
                ) {
                    if (state.isLoading) {
                        CircularProgressIndicator(
                            modifier = Modifier.size(18.dp),
                            strokeWidth = 2.dp,
                        )
                    } else {
                        Icon(
                            imageVector = Icons.Default.Refresh,
                            contentDescription = stringResource(R.string.action_refresh),
                        )
                    }
                }
            }
        }

        // Decision filter chips
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            ApprovalFilterTab.entries.forEach { tab ->
                val label = when (tab) {
                    ApprovalFilterTab.PENDING -> stringResource(R.string.approvals_filter_pending)
                    ApprovalFilterTab.APPROVED -> stringResource(R.string.approvals_filter_approved)
                    ApprovalFilterTab.REJECTED -> stringResource(R.string.approvals_filter_rejected)
                    ApprovalFilterTab.CANCELLED -> stringResource(R.string.approvals_filter_cancelled)
                    ApprovalFilterTab.ALL -> stringResource(R.string.approvals_filter_all)
                }
                FilterChip(
                    selected = state.selectedFilter == tab,
                    onClick = { onSelectFilter(tab) },
                    label = { Text(label) },
                )
            }
        }

        // Scope & Operation Type filter row
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (state.activeBranch != null) {
                FilterChip(
                    selected = state.branchScoped,
                    onClick = { onSetBranchScoped(!state.branchScoped) },
                    label = {
                        Text(
                            text = if (state.branchScoped) {
                                stringResource(R.string.approvals_branch_filter_active, state.activeBranch.code)
                            } else {
                                stringResource(R.string.approvals_branch_filter_all)
                            },
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    },
                )
            }

            Box {
                val activeOpLabel = state.selectedOperationType?.let { localizedOperationType(it) }
                    ?: stringResource(R.string.approvals_op_filter_all)
                FilterChip(
                    selected = state.selectedOperationType != null,
                    onClick = { opMenuExpanded = true },
                    label = {
                        Text(
                            text = activeOpLabel,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    },
                )
                DropdownMenu(
                    expanded = opMenuExpanded,
                    onDismissRequest = { opMenuExpanded = false },
                ) {
                    DropdownMenuItem(
                        text = { Text(stringResource(R.string.approvals_op_filter_all)) },
                        onClick = {
                            opMenuExpanded = false
                            onSelectOperationType(null)
                        },
                    )
                    ApprovalOperationTypes.filterable.forEach { opType ->
                        DropdownMenuItem(
                            text = { Text(localizedOperationType(opType)) },
                            onClick = {
                                opMenuExpanded = false
                                onSelectOperationType(opType)
                            },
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

        if (state.isLoading && state.items.isEmpty()) {
            Box(
                modifier = Modifier
                    .weight(1f)
                    .fillMaxWidth(),
                contentAlignment = Alignment.Center,
            ) {
                CircularProgressIndicator()
            }
        } else if (state.items.isEmpty()) {
            Box(
                modifier = Modifier
                    .weight(1f)
                    .fillMaxWidth(),
                contentAlignment = Alignment.Center,
            ) {
                Text(
                    text = stringResource(R.string.approvals_empty),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        } else {
            LazyColumn(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                items(
                    items = state.items,
                    key = { it.id ?: "${it.operationType}-${it.requestedAt}-${it.requesterUserId}" },
                ) { item ->
                    val isBusy = item.id != null && item.id in state.decidingIds
                    ApprovalRequestCard(
                        item = item,
                        timestampFormatter = timestampFormatter,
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
                            ) {
                                if (state.isLoadingMore) {
                                    CircularProgressIndicator(
                                        modifier = Modifier.size(16.dp),
                                        strokeWidth = 2.dp,
                                    )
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

    val detail = state.selectedDetail
    if (detail != null) {
        val isBusy = detail.id != null && detail.id in state.decidingIds
        ApprovalDetailDialog(
            item = detail,
            timestampFormatter = timestampFormatter,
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
        Card(
            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer),
        ) {
            Column(
                modifier = Modifier.padding(20.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Icon(
                    imageVector = Icons.Default.Lock,
                    contentDescription = null,
                    tint = MaterialTheme.colorScheme.onErrorContainer,
                    modifier = Modifier.size(32.dp),
                )
                Text(
                    text = stringResource(R.string.approvals_owner_only_title),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold,
                    color = MaterialTheme.colorScheme.onErrorContainer,
                )
                Text(
                    text = stringResource(R.string.approvals_owner_only_message),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onErrorContainer,
                )
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ApprovalRequestCard(
    item: ApprovalRequestDto,
    timestampFormatter: DateTimeFormatter,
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
    Card(
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onOpenDetail),
        elevation = CardDefaults.cardElevation(defaultElevation = 1.dp),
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
                verticalAlignment = Alignment.Top,
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = localizedOperationType(item.operationType),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                    val branchText = formatBranchLabel(item)
                    val requesterText = item.requesterDisplayName?.takeIf { it.isNotBlank() }
                        ?: item.requesterUserId.orEmpty().take(8)
                    Text(
                        text = if (branchText != null) "$requesterText • $branchText" else requesterText,
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                Spacer(Modifier.width(8.dp))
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
                                style = MaterialTheme.typography.bodyMedium,
                                fontWeight = FontWeight.SemiBold,
                            )
                        }
                        if (priceTerms.wholesalePrice != null) {
                            Text(
                                text = stringResource(R.string.approvals_tier_wholesale, Formatters.currency(priceTerms.wholesalePrice)),
                                style = MaterialTheme.typography.bodyMedium,
                                fontWeight = FontWeight.SemiBold,
                            )
                        }
                        if (priceTerms.minimumSellingPrice != null) {
                            Text(
                                text = stringResource(R.string.approvals_tier_msp, Formatters.currency(priceTerms.minimumSellingPrice)),
                                style = MaterialTheme.typography.bodyMedium,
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
                        style = MaterialTheme.typography.bodySmall,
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
                            style = MaterialTheme.typography.bodyMedium,
                            fontWeight = FontWeight.SemiBold,
                        )
                    }
                    if (item.baselineValue != null) {
                        Text(
                            text = stringResource(
                                R.string.approvals_baseline_value,
                                Formatters.currency(item.baselineValue),
                            ),
                            style = MaterialTheme.typography.bodySmall,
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

            val requestedAtFormatted = formatApprovalTimestamp(item.requestedAt, timestampFormatter)
            if (requestedAtFormatted != null) {
                Text(
                    text = requestedAtFormatted,
                    style = MaterialTheme.typography.labelSmall,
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
                HorizontalDivider(modifier = Modifier.padding(top = 2.dp))
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    if (isBusy) {
                        CircularProgressIndicator(
                            modifier = Modifier.size(18.dp),
                            strokeWidth = 2.dp,
                        )
                    }
                    OutlinedButton(
                        onClick = onReject,
                        enabled = !isBusy,
                        colors = ButtonDefaults.outlinedButtonColors(
                            contentColor = MaterialTheme.colorScheme.error,
                        ),
                    ) {
                        Icon(
                            imageVector = Icons.Default.Close,
                            contentDescription = null,
                            modifier = Modifier.size(16.dp),
                        )
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.approvals_action_reject))
                    }
                    if (isPriceSuggestion) {
                        // Force explicit review of target variant & all tier prices before approving.
                        Button(
                            onClick = onOpenDetail,
                            enabled = !isBusy,
                        ) {
                            Text(stringResource(R.string.approvals_action_review))
                        }
                    } else {
                        Button(
                            onClick = onApprove,
                            enabled = !isBusy,
                        ) {
                            Icon(
                                imageVector = Icons.Default.Check,
                                contentDescription = null,
                                modifier = Modifier.size(16.dp),
                            )
                            Spacer(Modifier.width(4.dp))
                            Text(stringResource(R.string.approvals_action_approve))
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun ApprovalDetailDialog(
    item: ApprovalRequestDto,
    timestampFormatter: DateTimeFormatter,
    isLoadingDetail: Boolean,
    detailReloadRequired: Boolean,
    isBusy: Boolean,
    actionError: com.muhaasib.app.core.network.ApiError?,
    onDismissActionError: () -> Unit,
    onRetryDetailReload: () -> Unit,
    onApprove: (String?) -> Unit,
    onReject: (String?) -> Unit,
    onDismiss: () -> Unit,
) {
    val isPending = item.decision == ApprovalDecisions.PENDING
    val actionsBlocked = isBusy || isLoadingDetail || detailReloadRequired
    var note by remember(item.id) { mutableStateOf("") }

    AlertDialog(
        onDismissRequest = { if (!isBusy) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .padding(horizontal = 20.dp)
            .widthIn(max = 480.dp)
            .fillMaxWidth(),
        title = {
            Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                Text(
                    text = localizedOperationType(item.operationType),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold,
                )
                DecisionBadge(decision = item.decision)
            }
        },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (isLoadingDetail) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        CircularProgressIndicator(modifier = Modifier.size(16.dp), strokeWidth = 2.dp)
                        Text(
                            text = stringResource(R.string.approvals_loading_detail),
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                }

                if (actionError != null) {
                    ApiErrorBanner(
                        error = actionError,
                        actionLabel = if (detailReloadRequired && !isLoadingDetail) {
                            stringResource(R.string.action_retry)
                        } else {
                            null
                        },
                        onAction = if (detailReloadRequired && !isLoadingDetail) onRetryDetailReload else null,
                        onDismiss = onDismissActionError,
                        screenContext = "Approval Detail",
                    )
                } else if (detailReloadRequired && !isLoadingDetail) {
                    OutlinedButton(onClick = onRetryDetailReload) {
                        Text(stringResource(R.string.action_retry))
                    }
                }

                DetailRow(
                    label = stringResource(R.string.approvals_label_requester),
                    value = item.requesterDisplayName?.takeIf { it.isNotBlank() }
                        ?: item.requesterUserId.orEmpty(),
                )
                if (!item.requesterDeviceId.isNullOrBlank()) {
                    DetailRow(
                        label = stringResource(R.string.approvals_label_device),
                        value = item.requesterDeviceId,
                    )
                }
                val branchLabel = formatBranchLabel(item)
                if (branchLabel != null) {
                    DetailRow(
                        label = stringResource(R.string.approvals_label_branch),
                        value = branchLabel,
                    )
                }
                val requestedAtText = formatApprovalTimestamp(item.requestedAt, timestampFormatter)
                if (requestedAtText != null) {
                    DetailRow(
                        label = stringResource(R.string.approvals_label_requested_at),
                        value = requestedAtText,
                    )
                }
                if (!item.entityType.isNullOrBlank()) {
                    val entityValue = listOfNotNull(item.entityType, item.entityId?.takeIf { it.isNotBlank() })
                        .joinToString(" • ")
                    DetailRow(
                        label = stringResource(R.string.approvals_label_entity),
                        value = entityValue,
                    )
                }
                if (item.requestedValue != null) {
                    DetailRow(
                        label = stringResource(R.string.approvals_label_amount),
                        value = Formatters.currency(item.requestedValue),
                    )
                }
                if (item.baselineValue != null) {
                    DetailRow(
                        label = stringResource(R.string.approvals_label_baseline),
                        value = Formatters.currency(item.baselineValue),
                    )
                }
                if (!item.requestReason.isNullOrBlank()) {
                    DetailRow(
                        label = stringResource(R.string.approvals_label_reason),
                        value = item.requestReason,
                    )
                }

                if (item.operationType == ApprovalOperationTypes.PRICE_SUGGESTION) {
                    val terms = remember(item.metadataJson) { parsePriceSuggestionTerms(item.metadataJson) }
                    if (terms != null) {
                        if (terms.sellPrice != null) {
                            DetailRow(
                                label = stringResource(R.string.approvals_tier_label_sell),
                                value = Formatters.currency(terms.sellPrice),
                            )
                        }
                        if (terms.wholesalePrice != null) {
                            DetailRow(
                                label = stringResource(R.string.approvals_tier_label_wholesale),
                                value = Formatters.currency(terms.wholesalePrice),
                            )
                        }
                        if (terms.minimumSellingPrice != null) {
                            DetailRow(
                                label = stringResource(R.string.approvals_tier_label_msp),
                                value = Formatters.currency(terms.minimumSellingPrice),
                            )
                        }
                    }
                }
                val isUdhaariApproval = item.operationType == ApprovalOperationTypes.MANUAL_UDHAARI_THRESHOLD ||
                    (item.operationType == ApprovalOperationTypes.CREDIT_LIMIT_BREACH &&
                        item.entityType.equals("CustomerUdhaari", ignoreCase = true))
                if (isUdhaariApproval) {
                    val uTerms = remember(item.metadataJson) { parseManualUdhaariTerms(item.metadataJson) }
                    if (uTerms != null) {
                        val typeLabel = if (uTerms.udhaariType == "CashGiven") {
                            stringResource(R.string.udhaari_type_cash_given)
                        } else {
                            stringResource(R.string.udhaari_type_unitemized)
                        }
                        DetailRow(
                            label = stringResource(R.string.udhaari_customer_label),
                            value = buildString {
                                append(uTerms.customerName.orEmpty().ifBlank { "-" })
                                if (uTerms.isNewCustomer) {
                                    append(" (")
                                    append(stringResource(R.string.udhaari_new_customer_badge))
                                    append(")")
                                }
                            },
                        )
                        if (!uTerms.newCustomerPhone.isNullOrBlank()) {
                            DetailRow(
                                label = stringResource(R.string.udhaari_phone_label),
                                value = uTerms.newCustomerPhone,
                            )
                        }
                        DetailRow(
                            label = stringResource(R.string.udhaari_type_label),
                            value = typeLabel,
                        )
                        if (uTerms.amount != null) {
                            DetailRow(
                                label = stringResource(R.string.udhaari_amount_label),
                                value = Formatters.currency(uTerms.amount),
                            )
                        }
                        if (!uTerms.entryDate.isNullOrBlank()) {
                            DetailRow(
                                label = stringResource(R.string.udhaari_entry_date_label),
                                value = uTerms.entryDate,
                            )
                        }
                        if (!uTerms.dueDate.isNullOrBlank()) {
                            DetailRow(
                                label = stringResource(R.string.udhaari_due_date_label),
                                value = uTerms.dueDate,
                            )
                        }
                        if (!uTerms.paymentAccountName.isNullOrBlank()) {
                            DetailRow(
                                label = stringResource(R.string.udhaari_account_label),
                                value = "${uTerms.paymentMode.orEmpty()} • ${uTerms.paymentAccountName}",
                            )
                        }
                        if (!uTerms.notes.isNullOrBlank()) {
                            DetailRow(
                                label = stringResource(R.string.udhaari_notes_label),
                                value = uTerms.notes,
                            )
                        }
                    }
                }
                val metadataEntries = remember(item.metadataJson) { parseMetadataEntries(item.metadataJson) }
                if (metadataEntries.isNotEmpty()) {
                    HorizontalDivider()
                    Text(
                        text = stringResource(R.string.approvals_label_metadata),
                        style = MaterialTheme.typography.labelLarge,
                        fontWeight = FontWeight.SemiBold,
                    )
                    Surface(
                        color = MaterialTheme.colorScheme.surfaceVariant,
                        shape = MaterialTheme.shapes.small,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(10.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            metadataEntries.forEach { (key, value) ->
                                Text(
                                    text = "$key: $value",
                                    style = MaterialTheme.typography.bodySmall,
                                    fontFamily = FontFamily.Monospace,
                                )
                            }
                        }
                    }
                } else if (!item.metadataJson.isNullOrBlank()) {
                    HorizontalDivider()
                    Text(
                        text = stringResource(R.string.approvals_label_metadata),
                        style = MaterialTheme.typography.labelLarge,
                        fontWeight = FontWeight.SemiBold,
                    )
                    Surface(
                        color = MaterialTheme.colorScheme.surfaceVariant,
                        shape = MaterialTheme.shapes.small,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(
                            text = item.metadataJson,
                            style = MaterialTheme.typography.bodySmall,
                            fontFamily = FontFamily.Monospace,
                            modifier = Modifier.padding(10.dp),
                        )
                    }
                }

                if (!isPending) {
                    HorizontalDivider()
                    if (!item.approverDisplayName.isNullOrBlank() || !item.approverUserId.isNullOrBlank()) {
                        DetailRow(
                            label = stringResource(R.string.approvals_label_decided_by),
                            value = item.approverDisplayName?.takeIf { it.isNotBlank() }
                                ?: item.approverUserId.orEmpty(),
                        )
                    }
                    val decidedAtText = formatApprovalTimestamp(item.decidedAt, timestampFormatter)
                    if (decidedAtText != null) {
                        DetailRow(
                            label = stringResource(R.string.approvals_label_decided_at),
                            value = decidedAtText,
                        )
                    }
                    if (!item.decisionComment.isNullOrBlank()) {
                        DetailRow(
                            label = stringResource(R.string.approvals_label_owner_note),
                            value = item.decisionComment,
                        )
                    }
                } else {
                    HorizontalDivider()
                    OutlinedTextField(
                        value = note,
                        onValueChange = { note = it },
                        label = { Text(stringResource(R.string.approvals_note_field_label)) },
                        placeholder = { Text(stringResource(R.string.approvals_note_field_hint)) },
                        enabled = !actionsBlocked,
                        maxLines = 3,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isBusy) {
                Text(stringResource(R.string.action_close))
            }
        },
        confirmButton = {
            if (isPending) {
                Row(
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    OutlinedButton(
                        onClick = { onReject(note) },
                        enabled = !actionsBlocked,
                        colors = ButtonDefaults.outlinedButtonColors(
                            contentColor = MaterialTheme.colorScheme.error,
                        ),
                    ) {
                        Text(stringResource(R.string.approvals_action_reject))
                    }
                    Button(
                        onClick = { onApprove(note) },
                        enabled = !actionsBlocked,
                    ) {
                        Text(stringResource(R.string.approvals_action_approve))
                    }
                }
            } else {
                Spacer(Modifier.height(0.dp))
            }
        },
    )
}

@Composable
private fun DetailRow(label: String, value: String) {
    Column(verticalArrangement = Arrangement.spacedBy(1.dp)) {
        Text(
            text = label,
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Text(
            text = value,
            style = MaterialTheme.typography.bodyMedium,
        )
    }
}

@Composable
private fun DecisionBadge(decision: String?) {
    val (bg, fg, label) = when (decision) {
        ApprovalDecisions.PENDING -> Triple(
            MaterialTheme.colorScheme.tertiaryContainer,
            MaterialTheme.colorScheme.onTertiaryContainer,
            stringResource(R.string.approvals_filter_pending),
        )
        ApprovalDecisions.APPROVED -> Triple(
            MaterialTheme.colorScheme.primaryContainer,
            MaterialTheme.colorScheme.onPrimaryContainer,
            stringResource(R.string.approvals_filter_approved),
        )
        ApprovalDecisions.REJECTED -> Triple(
            MaterialTheme.colorScheme.errorContainer,
            MaterialTheme.colorScheme.onErrorContainer,
            stringResource(R.string.approvals_filter_rejected),
        )
        ApprovalDecisions.CANCELLED -> Triple(
            MaterialTheme.colorScheme.surfaceVariant,
            MaterialTheme.colorScheme.onSurfaceVariant,
            stringResource(R.string.approvals_filter_cancelled),
        )
        else -> Triple(
            MaterialTheme.colorScheme.surfaceVariant,
            MaterialTheme.colorScheme.onSurfaceVariant,
            decision.orEmpty(),
        )
    }
    Surface(
        color = bg,
        contentColor = fg,
        shape = MaterialTheme.shapes.small,
    ) {
        Text(
            text = label,
            style = MaterialTheme.typography.labelSmall,
            fontWeight = FontWeight.SemiBold,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp),
        )
    }
}

@Composable
private fun localizedOperationType(operationType: String?): String = when (operationType) {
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

private fun formatBranchLabel(item: ApprovalRequestDto): String? {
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
