package com.muhaasib.app.ui.sync

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.Print
import androidx.compose.material.icons.filled.Sync
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.PaymentVerificationDto
import com.muhaasib.app.data.local.OutboxOperationEntity
import com.muhaasib.app.data.local.OutboxOperationTypes
import com.muhaasib.app.data.local.OutboxStatuses
import com.muhaasib.app.data.local.PaymentVerificationStatuses
import com.muhaasib.app.data.offline.GlobalSyncBadgeState
import com.muhaasib.app.data.offline.GlobalSyncStatus
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.outboxOperationTypeLabelRes
import com.muhaasib.app.ui.components.outboxStatusPresentation
import com.muhaasib.app.ui.components.paymentVerificationPresentation
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.theme.MuhaasibMotion
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.MuhaasibThemeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal

@Composable
fun syncBadgeLabel(status: GlobalSyncStatus): String = when (status.badgeState) {
    GlobalSyncBadgeState.ONLINE -> stringResource(R.string.status_online)
    GlobalSyncBadgeState.OFFLINE -> stringResource(R.string.status_offline)
    GlobalSyncBadgeState.SYNCING -> stringResource(R.string.sync_status_syncing_count, status.syncingCount)
    GlobalSyncBadgeState.PENDING_SYNC -> stringResource(R.string.sync_status_pending_count, status.pendingCount)
    GlobalSyncBadgeState.NEEDS_ATTENTION -> stringResource(
        R.string.sync_status_needs_attention_count,
        status.needsAttentionCount + status.failedCount,
    )
    GlobalSyncBadgeState.ALL_SYNCED -> stringResource(R.string.sync_status_all_synced)
}

@Composable
fun GlobalSyncStatusBar(
    status: GlobalSyncStatus,
    onOpenQueue: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val label = syncBadgeLabel(status)
    val semantic = MuhaasibThemeTokens.semanticColors
    val (containerColor, contentColor) = when (status.badgeState) {
        GlobalSyncBadgeState.NEEDS_ATTENTION ->
            MaterialTheme.colorScheme.errorContainer to MaterialTheme.colorScheme.onErrorContainer
        GlobalSyncBadgeState.OFFLINE ->
            semantic.warningContainer to semantic.onWarningContainer
        GlobalSyncBadgeState.SYNCING, GlobalSyncBadgeState.PENDING_SYNC ->
            MaterialTheme.colorScheme.primaryContainer to MaterialTheme.colorScheme.onPrimaryContainer
        else ->
            MaterialTheme.colorScheme.surfaceContainerLow to MaterialTheme.colorScheme.onSurface
    }

    Surface(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 4.dp),
        shape = MaterialTheme.shapes.large,
        color = containerColor,
        contentColor = contentColor,
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            if (status.badgeState == GlobalSyncBadgeState.SYNCING) {
                MuhaasibLoadingIndicator(size = 18.dp)
            }
            Column(modifier = Modifier.weight(1f)) {
                Text(label, style = MaterialTheme.typography.labelLarge, fontWeight = FontWeight.SemiBold)
                if (status.pendingVerificationCount > 0) {
                    Text(
                        text = stringResource(R.string.sync_pending_verification_banner, status.pendingVerificationCount),
                        style = MaterialTheme.typography.labelSmall,
                    )
                }
                if (!status.warningMessage.isNullOrBlank()) {
                    Text(
                        text = status.warningMessage,
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
            }
            TextButton(onClick = onOpenQueue) {
                Text(stringResource(R.string.sync_open_queue_button))
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
fun SyncQueueScreen(
    state: SyncQueueUiState,
    onSyncNow: () -> Unit,
    onRetryOperation: (String) -> Unit,
    onRequestOwnerReview: (String) -> Unit,
    onReserveInvoiceRange: () -> Unit = {},
    onRefreshVerifications: () -> Unit = {},
    onVerifyPayment: (verificationId: String, settlementAccountId: String, evidence: String, reference: String?) -> Unit = { _, _, _, _ -> },
    onFlagMismatch: (verificationId: String, status: String, reason: String, evidence: String, actualAmount: BigDecimal?) -> Unit = { _, _, _, _, _ -> },
    onPrintOperationCopy: (OutboxOperationEntity) -> Unit = {},
    onDismissError: () -> Unit,
    onDismissStatusMessage: () -> Unit,
    modifier: Modifier = Modifier,
) {
    var verifyTarget by remember { mutableStateOf<PaymentVerificationDto?>(null) }
    var flagTarget by remember { mutableStateOf<PaymentVerificationDto?>(null) }

    val statusTone = when (state.globalStatus.badgeState) {
        GlobalSyncBadgeState.NEEDS_ATTENTION -> StatusTone.ERROR
        GlobalSyncBadgeState.OFFLINE -> StatusTone.WARNING
        GlobalSyncBadgeState.SYNCING, GlobalSyncBadgeState.PENDING_SYNC -> StatusTone.PRIMARY
        GlobalSyncBadgeState.ONLINE, GlobalSyncBadgeState.ALL_SYNCED -> StatusTone.SUCCESS
    }
    val attentionTotal = state.globalStatus.needsAttentionCount + state.globalStatus.failedCount

    PullToRefreshBox(
        isRefreshing = state.isManualSyncing || state.isLoadingVerifications,
        onRefresh = {
            onSyncNow()
            if (state.globalStatus.isOnline) onRefreshVerifications()
        },
        modifier = modifier.fillMaxSize(),
    ) {
        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            // Expressive Sync Health Hero Card
            item(key = "sync-hero") {
                Surface(
                    shape = MuhaasibShapeTokens.HeroCard,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(16.dp),
                        verticalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(
                                modifier = Modifier.weight(1f),
                                verticalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                Text(
                                    text = stringResource(R.string.sync_queue_title),
                                    style = MaterialTheme.typography.titleLarge,
                                    fontWeight = FontWeight.Bold,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                                StatusPill(
                                    text = syncBadgeLabel(state.globalStatus),
                                    tone = statusTone,
                                    showDot = true,
                                )
                            }
                            Spacer(Modifier.width(10.dp))
                            Button(
                                onClick = onSyncNow,
                                enabled = !state.isManualSyncing,
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                if (state.isManualSyncing) {
                                    MuhaasibLoadingIndicator(size = 18.dp)
                                } else {
                                    Icon(Icons.Default.Sync, contentDescription = null, modifier = Modifier.size(18.dp))
                                }
                                Spacer(Modifier.width(6.dp))
                                Text(
                                    text = stringResource(
                                        if (state.isManualSyncing) R.string.status_syncing else R.string.sync_now_button,
                                    ),
                                    maxLines = 1,
                                    softWrap = false,
                                )
                            }
                        }

                        // Compact 3-metric tabular row
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            SyncMiniMetric(
                                label = stringResource(R.string.sync_kpi_waiting),
                                value = state.globalStatus.pendingCount.toString(),
                                isAlert = false,
                                modifier = Modifier.weight(1f),
                            )
                            SyncMiniMetric(
                                label = stringResource(R.string.sync_kpi_attention),
                                value = attentionTotal.toString(),
                                isAlert = attentionTotal > 0,
                                modifier = Modifier.weight(1f),
                            )
                            SyncMiniMetric(
                                label = stringResource(R.string.sync_kpi_value),
                                value = Formatters.currency(state.globalStatus.pendingValue),
                                isAlert = false,
                                modifier = Modifier.weight(1.4f),
                            )
                        }

                        Text(
                            text = stringResource(R.string.sync_verification_note),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )

                        if (state.globalStatus.pendingVerificationCount > 0) {
                            Text(
                                text = stringResource(
                                    R.string.sync_pending_verification_banner,
                                    state.globalStatus.pendingVerificationCount,
                                ),
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        if (!state.globalStatus.warningMessage.isNullOrBlank()) {
                            Text(
                                text = state.globalStatus.warningMessage,
                                style = MaterialTheme.typography.labelMedium,
                                color = MaterialTheme.colorScheme.error,
                                fontWeight = FontWeight.Medium,
                            )
                        }
                    }
                }
            }

            if (state.lastError != null) {
                item(key = "sync-error") {
                    ApiErrorBanner(error = state.lastError, onDismiss = onDismissError, screenContext = "Sync Queue")
                }
            }

            if (!state.statusMessage.isNullOrBlank()) {
                item(key = "sync-status-msg") {
                    Surface(
                        modifier = Modifier.fillMaxWidth(),
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.secondaryContainer,
                        contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(start = 14.dp, end = 6.dp, top = 8.dp, bottom = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(
                                text = state.statusMessage,
                                style = MaterialTheme.typography.bodySmall,
                                modifier = Modifier.weight(1f),
                            )
                            TextButton(onClick = onDismissStatusMessage) {
                                Text(stringResource(R.string.sync_dismiss_button))
                            }
                        }
                    }
                }
            }

            item(key = "invoice-ranges-card") {
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 14.dp, vertical = 12.dp),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = stringResource(R.string.sync_ranges_card_title),
                                style = MaterialTheme.typography.titleSmall,
                                fontWeight = FontWeight.SemiBold,
                            )
                            Text(
                                text = stringResource(R.string.sync_ranges_remaining, state.remainingInvoiceNumbers),
                                style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        Spacer(Modifier.width(8.dp))
                        OutlinedButton(
                            onClick = onReserveInvoiceRange,
                            enabled = state.globalStatus.isOnline && !state.isAllocatingRange,
                            shape = MuhaasibShapeTokens.Pill,
                        ) {
                            Text(stringResource(R.string.sync_ranges_reserve_button), maxLines = 1, softWrap = false)
                        }
                    }
                }
            }

            item(key = "verifications-header") {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 4.dp),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = stringResource(R.string.sync_verifications_title, state.pendingVerificationCount) +
                            if (state.pendingVerificationTotal > BigDecimal.ZERO) {
                                " · ${Formatters.currency(state.pendingVerificationTotal)}"
                            } else {
                                ""
                            },
                        style = MaterialTheme.typography.labelLarge.withTabularNumerals(),
                        color = MaterialTheme.colorScheme.primary,
                        modifier = Modifier.weight(1f),
                    )
                    TextButton(
                        onClick = onRefreshVerifications,
                        enabled = state.globalStatus.isOnline && !state.isLoadingVerifications,
                    ) {
                        Text(stringResource(R.string.sync_verifications_refresh))
                    }
                }
            }

            if (state.paymentVerifications.isEmpty()) {
                item(key = "verifications-empty") {
                    Text(
                        text = stringResource(R.string.sync_verifications_empty_short),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        modifier = Modifier.padding(horizontal = 6.dp),
                    )
                }
            } else {
                items(state.paymentVerifications, key = { "pv-${it.id.orEmpty()}" }) { pv ->
                    val statusInfo = paymentVerificationPresentation(pv.status)
                    val canVerify = pv.settlementTransferId.isNullOrBlank() &&
                        (pv.status == "PendingVerification" || pv.status == "Mismatch")
                    val canFlag = pv.status == "PendingVerification" || pv.status == "Verified"

                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.surfaceContainerLow,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(14.dp),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(
                                        text = "${pv.invoiceNumber ?: pv.saleId.orEmpty().take(8)} · ${pv.paymentMode.orEmpty()}",
                                        style = MaterialTheme.typography.titleSmall.withTabularNumerals(),
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                    CurrencyText(
                                        amount = pv.amount ?: BigDecimal.ZERO,
                                        style = MaterialTheme.typography.bodyMedium,
                                    )
                                }
                                StatusPill(
                                    text = stringResource(statusInfo.labelRes),
                                    tone = statusInfo.tone,
                                    showDot = true,
                                )
                            }
                            pv.paymentReference?.takeIf { it.isNotBlank() }?.let {
                                Text(
                                    text = stringResource(R.string.sync_ref_label, it),
                                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            pv.maskedPayerDetails?.takeIf { it.isNotBlank() }?.let {
                                Text(
                                    text = stringResource(R.string.sync_payer_label, it),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            pv.mismatchReason?.takeIf { it.isNotBlank() }?.let {
                                Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error)
                            }
                            if (canVerify || canFlag) {
                                FlowRow(
                                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                                    verticalArrangement = Arrangement.spacedBy(6.dp),
                                ) {
                                    if (state.isOwner && canVerify) {
                                        Button(
                                            shape = MuhaasibShapeTokens.Pill,
                                            onClick = { verifyTarget = pv },
                                            enabled = state.globalStatus.isOnline && !state.isLoadingVerifications,
                                        ) {
                                            Text(stringResource(R.string.sync_verify_button))
                                        }
                                    }
                                    if (canFlag) {
                                        OutlinedButton(
                                            shape = MuhaasibShapeTokens.Pill,
                                            onClick = { flagTarget = pv },
                                            enabled = state.globalStatus.isOnline && !state.isLoadingVerifications,
                                        ) {
                                            Text(stringResource(R.string.sync_flag_mismatch_button))
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if (state.operations.isEmpty()) {
                item(key = "queue-empty") {
                    EmptyState(
                        illustrationRes = R.drawable.ic_empty_sync_done,
                        title = stringResource(R.string.sync_empty_title),
                        message = stringResource(R.string.sync_empty_message),
                    )
                }
            } else {
                items(state.operations, key = { it.operationId }) { op ->
                    SyncOperationCard(
                        op = op,
                        isOnline = state.globalStatus.isOnline,
                        onRetry = { onRetryOperation(op.operationId) },
                        onRequestOwnerReview = { onRequestOwnerReview(op.operationId) },
                        onPrintCopy = if (op.operationType == OutboxOperationTypes.SALE_CHECKOUT) {
                            { onPrintOperationCopy(op) }
                        } else {
                            null
                        },
                    )
                }
            }
        }
    }

    verifyTarget?.let { pv ->
        VerifyPaymentDialog(
            pv = pv,
            settlementAccounts = state.settlementAccounts,
            onVerify = { acctId, evidence, ref ->
                onVerifyPayment(pv.id.orEmpty(), acctId, evidence, ref)
                verifyTarget = null
            },
            onDismiss = { verifyTarget = null },
        )
    }

    flagTarget?.let { pv ->
        FlagPaymentMismatchDialog(
            onFlag = { status, reason, evidence, actualAmount ->
                onFlagMismatch(pv.id.orEmpty(), status, reason, evidence, actualAmount)
                flagTarget = null
            },
            onDismiss = { flagTarget = null },
        )
    }
}

@Composable
private fun SyncMiniMetric(
    label: String,
    value: String,
    isAlert: Boolean,
    modifier: Modifier = Modifier,
) {
    Surface(
        shape = MaterialTheme.shapes.medium,
        color = if (isAlert) {
            MaterialTheme.colorScheme.errorContainer
        } else {
            MaterialTheme.colorScheme.surfaceContainerHigh
        },
        contentColor = if (isAlert) {
            MaterialTheme.colorScheme.onErrorContainer
        } else {
            MaterialTheme.colorScheme.onSurface
        },
        modifier = modifier,
    ) {
        Column(
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(2.dp),
        ) {
            Text(
                text = label,
                style = MaterialTheme.typography.labelSmall,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            Text(
                text = value,
                style = MaterialTheme.typography.titleSmall.withTabularNumerals(),
                fontWeight = FontWeight.Bold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun SyncOperationCard(
    op: OutboxOperationEntity,
    isOnline: Boolean,
    onRetry: () -> Unit,
    onRequestOwnerReview: () -> Unit,
    onPrintCopy: (() -> Unit)? = null,
) {
    var detailsExpanded by remember(op.operationId) { mutableStateOf(false) }
    val locale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

    val statusInfo = outboxStatusPresentation(op.status)
    val typeLabel = outboxOperationTypeLabelRes(op.operationType)
        ?.let { stringResource(it) }
        ?: op.operationType
    val createdFriendly = MuhaasibDateFormatters.friendlyEpochTime(
        epochMs = op.createdAtEpochMs,
        locale = locale,
        todayLabel = todayLabel,
        yesterdayLabel = yesterdayLabel,
    ) ?: "-"

    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(
            modifier = Modifier.padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.Top,
            ) {
                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                    Text(
                        text = "$typeLabel · ${op.title}",
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                    if (!op.summary.isNullOrBlank()) {
                        Text(
                            text = op.summary,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
                Spacer(Modifier.width(8.dp))
                StatusPill(
                    text = stringResource(statusInfo.labelRes),
                    tone = statusInfo.tone,
                    showDot = true,
                )
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = createdFriendly,
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                if (op.amount != null) {
                    CurrencyText(
                        amount = op.amount,
                        style = MaterialTheme.typography.titleSmall,
                    )
                }
            }

            if (op.paymentVerificationStatus == PaymentVerificationStatuses.PENDING_VERIFICATION) {
                StatusPill(
                    text = stringResource(
                        R.string.sync_op_payment_verification,
                        op.paymentMode ?: stringResource(R.string.sync_op_electronic_fallback),
                    ),
                    tone = StatusTone.WARNING,
                    showDot = true,
                )
            }

            if (!op.lastErrorMessage.isNullOrBlank()) {
                Text(
                    text = op.lastErrorMessage,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                    fontWeight = FontWeight.Medium,
                )
            }

            AnimatedVisibility(
                visible = detailsExpanded,
                enter = expandVertically(MuhaasibMotion.snappySpatial()) + fadeIn(MuhaasibMotion.calmEffects()),
                exit = shrinkVertically(MuhaasibMotion.snappySpatial()) + fadeOut(MuhaasibMotion.calmEffects()),
            ) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.surfaceContainer,
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(top = 4.dp),
                ) {
                    Column(
                        modifier = Modifier.padding(10.dp),
                        verticalArrangement = Arrangement.spacedBy(3.dp),
                    ) {
                        Text(
                            text = stringResource(
                                R.string.sync_op_amount_ref,
                                Formatters.currency(op.amount),
                                op.serverReference ?: op.operationId.take(8),
                            ),
                            style = MaterialTheme.typography.labelSmall,
                            fontFamily = FontFamily.Monospace,
                        )
                        Text(
                            text = stringResource(
                                R.string.sync_op_created_shop,
                                createdFriendly,
                                op.branchId ?: stringResource(R.string.sync_op_tenant_scope),
                            ),
                            style = MaterialTheme.typography.labelSmall,
                            fontFamily = FontFamily.Monospace,
                        )
                        Text(
                            text = stringResource(
                                R.string.sync_op_user_device,
                                op.userId ?: "-",
                                op.deviceId ?: "-",
                            ),
                            style = MaterialTheme.typography.labelSmall,
                            fontFamily = FontFamily.Monospace,
                        )
                        if (op.lastAttemptAtEpochMs != null) {
                            Text(
                                text = stringResource(
                                    R.string.sync_op_last_attempt,
                                    Formatters.syncTimestamp(op.lastAttemptAtEpochMs) ?: "-",
                                    op.retryCount,
                                ),
                                style = MaterialTheme.typography.labelSmall,
                                fontFamily = FontFamily.Monospace,
                            )
                        }
                        if (!op.lastErrorCode.isNullOrBlank()) {
                            Text(
                                text = stringResource(R.string.error_code_label, op.lastErrorCode),
                                style = MaterialTheme.typography.labelSmall,
                                fontFamily = FontFamily.Monospace,
                            )
                        }
                        if (!op.approvalRequestId.isNullOrBlank()) {
                            Text(
                                text = stringResource(
                                    R.string.sync_op_owner_review,
                                    op.approvalRequestId,
                                    op.approvalStatus ?: stringResource(R.string.sync_op_status_pending),
                                ),
                                style = MaterialTheme.typography.labelSmall,
                                fontFamily = FontFamily.Monospace,
                            )
                        }
                    }
                }
            }

            FlowRow(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                if (op.status == OutboxStatuses.NEEDS_ATTENTION || op.status == OutboxStatuses.FAILED) {
                    OutlinedButton(onClick = onRetry, shape = MuhaasibShapeTokens.Pill) {
                        Text(stringResource(R.string.action_retry))
                    }
                    val canRequestReview = op.needsOwnerReview && (
                        op.approvalRequestId.isNullOrBlank() ||
                            (
                                op.lastErrorCode == OutboxRepository.CONFLICT_DUPLICATE_SALE &&
                                    op.approvalStatus?.contains("Duplicate", ignoreCase = true) != true
                                ) ||
                            (
                                op.lastErrorCode == OutboxRepository.CONFLICT_QUEUE_LIMIT_BREACH &&
                                    op.approvalStatus?.contains("Queue Limit", ignoreCase = true) != true
                                )
                        )
                    if (canRequestReview) {
                        Button(
                            onClick = onRequestOwnerReview,
                            enabled = isOnline,
                            shape = MuhaasibShapeTokens.Pill,
                        ) {
                            Text(stringResource(R.string.sync_op_request_owner_review))
                        }
                    }
                }
                if (onPrintCopy != null) {
                    TextButton(onClick = onPrintCopy) {
                        Icon(Icons.Default.Print, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.sync_print_copy_button))
                    }
                }
                TextButton(onClick = { detailsExpanded = !detailsExpanded }) {
                    Icon(
                        imageVector = if (detailsExpanded) Icons.Default.ExpandLess else Icons.Default.ExpandMore,
                        contentDescription = null,
                        modifier = Modifier.size(16.dp),
                    )
                    Spacer(Modifier.width(4.dp))
                    Text(
                        text = stringResource(
                            if (detailsExpanded) R.string.error_technical_details_hide else R.string.error_technical_details_show,
                        ),
                        style = MaterialTheme.typography.labelMedium,
                    )
                }
            }
        }
    }
}

@Composable
private fun VerifyPaymentDialog(
    pv: PaymentVerificationDto,
    settlementAccounts: List<com.muhaasib.app.api.generated.models.FinancialAccountDto>,
    onVerify: (settlementAccountId: String, evidence: String, reference: String?) -> Unit,
    onDismiss: () -> Unit,
) {
    var evidence by remember(pv.id) { mutableStateOf("") }
    var ref by remember(pv.id) { mutableStateOf(pv.paymentReference.orEmpty()) }
    var selectedAccountId by remember(pv.id, settlementAccounts) {
        mutableStateOf(settlementAccounts.firstOrNull()?.id.orEmpty())
    }
    AlertDialog(
        onDismissRequest = onDismiss,
        properties = androidx.compose.ui.window.DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .padding(horizontal = 24.dp)
            .widthIn(max = 460.dp)
            .fillMaxWidth()
            .imePadding(),
        title = { Text(stringResource(R.string.sync_verify_dialog_title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = "${pv.invoiceNumber.orEmpty()} · ${Formatters.currency(pv.amount ?: BigDecimal.ZERO)} (${pv.paymentMode.orEmpty()})",
                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                )
                Text(stringResource(R.string.sync_settlement_account_label), style = MaterialTheme.typography.labelMedium)
                settlementAccounts.forEach { acct ->
                    FilterChip(
                        selected = selectedAccountId == acct.id,
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = { selectedAccountId = acct.id.orEmpty() },
                        label = { Text("${acct.name.orEmpty()} (${acct.accountType.orEmpty()})") },
                    )
                }
                OutlinedTextField(
                    value = ref,
                    onValueChange = { ref = it },
                    label = { Text(stringResource(R.string.pos_payment_ref_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = evidence,
                    onValueChange = { evidence = it },
                    label = { Text(stringResource(R.string.sync_evidence_label)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onVerify(selectedAccountId, evidence, ref.ifBlank { null }) },
                enabled = selectedAccountId.isNotBlank() && evidence.isNotBlank(),
            ) {
                Text(stringResource(R.string.sync_verify_button))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@Composable
private fun FlagPaymentMismatchDialog(
    onFlag: (status: String, reason: String, evidence: String, actualAmount: BigDecimal?) -> Unit,
    onDismiss: () -> Unit,
) {
    var selectedStatus by remember { mutableStateOf("Mismatch") }
    var reason by remember { mutableStateOf("") }
    var evidence by remember { mutableStateOf("") }
    var actualText by remember { mutableStateOf("") }
    val trimmedActual = actualText.trim()
    val parsedActual = if (trimmedActual.isEmpty()) null else trimmedActual.toBigDecimalOrNull()
    val actualInvalid = trimmedActual.isNotEmpty() && (parsedActual == null || parsedActual < BigDecimal.ZERO)

    AlertDialog(
        onDismissRequest = onDismiss,
        properties = androidx.compose.ui.window.DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .padding(horizontal = 24.dp)
            .widthIn(max = 460.dp)
            .fillMaxWidth()
            .imePadding(),
        title = { Text(stringResource(R.string.sync_flag_dialog_title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    FilterChip(
                        selected = selectedStatus == "Mismatch",
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = { selectedStatus = "Mismatch" },
                        label = { Text(stringResource(R.string.sync_status_mismatch)) },
                    )
                    FilterChip(
                        selected = selectedStatus == "Reversed",
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = { selectedStatus = "Reversed" },
                        label = { Text(stringResource(R.string.sync_status_reversed)) },
                    )
                }
                OutlinedTextField(
                    value = reason,
                    onValueChange = { reason = it },
                    label = { Text(stringResource(R.string.sync_mismatch_reason_label)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = evidence,
                    onValueChange = { evidence = it },
                    label = { Text(stringResource(R.string.sync_evidence_label)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = actualText,
                    onValueChange = { actualText = it },
                    label = { Text(stringResource(R.string.sync_actual_settled_label)) },
                    textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    isError = actualInvalid,
                    supportingText = if (actualInvalid) {
                        { Text(stringResource(R.string.sync_flag_actual_amount_error)) }
                    } else {
                        null
                    },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                shape = MuhaasibShapeTokens.Pill,
                onClick = { onFlag(selectedStatus, reason, evidence, parsedActual) },
                enabled = reason.isNotBlank() && evidence.isNotBlank() && !actualInvalid,
            ) {
                Text(stringResource(R.string.sync_flag_mismatch_button))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}
