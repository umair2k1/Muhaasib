package com.muhaasib.app.ui.sync

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.data.local.OutboxOperationEntity
import com.muhaasib.app.data.local.OutboxStatuses
import com.muhaasib.app.data.local.PaymentVerificationStatuses
import com.muhaasib.app.data.offline.GlobalSyncBadgeState
import com.muhaasib.app.data.offline.GlobalSyncStatus
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.StatusChip

@Composable
fun GlobalSyncStatusBar(
    status: GlobalSyncStatus,
    onOpenQueue: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val label = when (status.badgeState) {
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
    val containerColor = when (status.badgeState) {
        GlobalSyncBadgeState.NEEDS_ATTENTION -> MaterialTheme.colorScheme.errorContainer
        GlobalSyncBadgeState.OFFLINE -> MaterialTheme.colorScheme.secondaryContainer
        GlobalSyncBadgeState.SYNCING, GlobalSyncBadgeState.PENDING_SYNC -> MaterialTheme.colorScheme.tertiaryContainer
        else -> MaterialTheme.colorScheme.surfaceVariant
    }

    Card(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 4.dp),
        colors = CardDefaults.cardColors(containerColor = containerColor),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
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

@Composable
fun SyncQueueScreen(
    state: SyncQueueUiState,
    onSyncNow: () -> Unit,
    onRetryOperation: (String) -> Unit,
    onRequestOwnerReview: (String) -> Unit,
    onDismissError: () -> Unit,
    onDismissStatusMessage: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(
        modifier = modifier
            .fillMaxSize()
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Card(modifier = Modifier.fillMaxWidth()) {
            Column(
                modifier = Modifier.padding(12.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text(stringResource(R.string.sync_queue_title), style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                        Text(
                            text = stringResource(
                                R.string.sync_queue_summary,
                                state.globalStatus.pendingCount,
                                state.globalStatus.needsAttentionCount,
                                Formatters.currency(state.globalStatus.pendingValue),
                            ),
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                    Button(onClick = onSyncNow, enabled = !state.isManualSyncing) {
                        Text(stringResource(if (state.isManualSyncing) R.string.status_syncing else R.string.sync_now_button))
                    }
                }
                Text(
                    text = stringResource(R.string.sync_verification_note),
                    style = MaterialTheme.typography.bodySmall,
                )
            }
        }

        if (state.lastError != null) {
            ApiErrorBanner(error = state.lastError, onDismiss = onDismissError)
        }

        if (!state.statusMessage.isNullOrBlank()) {
            Card(
                modifier = Modifier.fillMaxWidth(),
                colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 12.dp, vertical = 8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(state.statusMessage, style = MaterialTheme.typography.bodySmall, modifier = Modifier.weight(1f))
                    TextButton(onClick = onDismissStatusMessage) { Text(stringResource(R.string.sync_dismiss_button)) }
                }
            }
        }

        if (state.operations.isEmpty()) {
            Card(modifier = Modifier.fillMaxWidth()) {
                Text(
                    text = stringResource(R.string.sync_queue_empty),
                    style = MaterialTheme.typography.bodyMedium,
                    modifier = Modifier.padding(16.dp),
                )
            }
        } else {
            LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                items(state.operations, key = { it.operationId }) { op ->
                    SyncOperationCard(
                        op = op,
                        isOnline = state.globalStatus.isOnline,
                        onRetry = { onRetryOperation(op.operationId) },
                        onRequestOwnerReview = { onRequestOwnerReview(op.operationId) },
                    )
                }
            }
        }
    }
}

@Composable
private fun SyncOperationCard(
    op: OutboxOperationEntity,
    isOnline: Boolean,
    onRetry: () -> Unit,
    onRequestOwnerReview: () -> Unit,
) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(
            modifier = Modifier.padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text("${op.operationType}: ${op.title}", fontWeight = FontWeight.SemiBold)
                    if (!op.summary.isNullOrBlank()) {
                        Text(op.summary, style = MaterialTheme.typography.bodySmall)
                    }
                }
                StatusChip(text = op.status)
            }

            if (op.amount != null) {
                Text(
                    text = stringResource(
                        R.string.sync_op_amount_ref,
                        Formatters.currency(op.amount),
                        op.serverReference ?: op.operationId.take(8),
                    ),
                    style = MaterialTheme.typography.bodySmall,
                )
            }
            Text(
                text = stringResource(
                    R.string.sync_op_created_shop,
                    Formatters.syncTimestamp(op.createdAtEpochMs) ?: "-",
                    op.branchId ?: stringResource(R.string.sync_op_tenant_scope),
                ),
                style = MaterialTheme.typography.bodySmall,
            )
            Text(
                text = stringResource(
                    R.string.sync_op_user_device,
                    op.userId ?: "-",
                    op.deviceId ?: "-",
                ),
                style = MaterialTheme.typography.bodySmall,
            )
            if (op.paymentVerificationStatus == PaymentVerificationStatuses.PENDING_VERIFICATION) {
                Text(
                    text = stringResource(
                        R.string.sync_op_payment_verification,
                        op.paymentMode ?: stringResource(R.string.sync_op_electronic_fallback),
                    ),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.tertiary,
                )
            }
            if (op.lastAttemptAtEpochMs != null) {
                Text(
                    text = stringResource(
                        R.string.sync_op_last_attempt,
                        Formatters.syncTimestamp(op.lastAttemptAtEpochMs) ?: "-",
                        op.retryCount,
                    ),
                    style = MaterialTheme.typography.bodySmall,
                )
            }
            if (!op.lastErrorMessage.isNullOrBlank()) {
                Text(
                    text = stringResource(
                        R.string.sync_op_reason,
                        op.lastErrorCode ?: stringResource(R.string.sync_op_error_fallback),
                        op.lastErrorMessage,
                    ),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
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
                )
            }

            if (op.status == OutboxStatuses.NEEDS_ATTENTION || op.status == OutboxStatuses.FAILED) {
                Spacer(modifier = Modifier.height(4.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = onRetry) {
                        Text(stringResource(R.string.action_retry))
                    }
                    val canRequestReview = op.needsOwnerReview && (
                        op.approvalRequestId.isNullOrBlank() ||
                            (
                                op.lastErrorCode == com.muhaasib.app.data.offline.OutboxRepository.CONFLICT_DUPLICATE_SALE &&
                                    op.approvalStatus?.contains("Duplicate", ignoreCase = true) != true
                                ) ||
                            (
                                op.lastErrorCode == com.muhaasib.app.data.offline.OutboxRepository.CONFLICT_QUEUE_LIMIT_BREACH &&
                                    op.approvalStatus?.contains("Queue Limit", ignoreCase = true) != true
                                )
                        )
                    if (canRequestReview) {
                        Button(onClick = onRequestOwnerReview, enabled = isOnline) {
                            Text(stringResource(R.string.sync_op_request_owner_review))
                        }
                    }
                }
            }
        }
    }
}
