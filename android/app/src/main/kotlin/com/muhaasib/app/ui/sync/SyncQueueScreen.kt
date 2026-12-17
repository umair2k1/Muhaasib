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
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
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
        GlobalSyncBadgeState.ONLINE -> "Online"
        GlobalSyncBadgeState.OFFLINE -> "Offline"
        GlobalSyncBadgeState.SYNCING -> "Syncing (${status.syncingCount})"
        GlobalSyncBadgeState.PENDING_SYNC -> "Pending sync (${status.pendingCount})"
        GlobalSyncBadgeState.NEEDS_ATTENTION -> "Needs attention (${status.needsAttentionCount + status.failedCount})"
        GlobalSyncBadgeState.ALL_SYNCED -> "All synced"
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
                        text = "${status.pendingVerificationCount} UPI/Card payment(s) pending verification (upload ≠ verified)",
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
                Text("Queue")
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
                        Text("Sync Queue", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                        Text(
                            text = "Pending: ${state.globalStatus.pendingCount} • Needs attention: ${state.globalStatus.needsAttentionCount} • Value: ${Formatters.currency(state.globalStatus.pendingValue)}",
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                    Button(onClick = onSyncNow, enabled = !state.isManualSyncing) {
                        Text(if (state.isManualSyncing) "Syncing…" else "Sync Now")
                    }
                }
                Text(
                    text = "Note: Upload completion (SYNCED) is distinct from UPI/Card payment verification (PENDING_VERIFICATION).",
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
                    TextButton(onClick = onDismissStatusMessage) { Text("Dismiss") }
                }
            }
        }

        if (state.operations.isEmpty()) {
            Card(modifier = Modifier.fillMaxWidth()) {
                Text(
                    text = "No queued offline operations.",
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
                    text = "Amount: ${Formatters.currency(op.amount)} • Ref: ${op.serverReference ?: op.operationId.take(8)}",
                    style = MaterialTheme.typography.bodySmall,
                )
            }
            Text(
                text = "Created: ${Formatters.syncTimestamp(op.createdAtEpochMs) ?: "-"} • Shop: ${op.branchId ?: "Tenant"}",
                style = MaterialTheme.typography.bodySmall,
            )
            Text(
                text = "User: ${op.userId ?: "-"} • Device: ${op.deviceId ?: "-"}",
                style = MaterialTheme.typography.bodySmall,
            )
            if (op.paymentVerificationStatus == PaymentVerificationStatuses.PENDING_VERIFICATION) {
                Text(
                    text = "Payment verification: PENDING_VERIFICATION (${op.paymentMode ?: "Electronic"})",
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.tertiary,
                )
            }
            if (op.lastAttemptAtEpochMs != null) {
                Text(
                    text = "Last attempt: ${Formatters.syncTimestamp(op.lastAttemptAtEpochMs) ?: "-"} • Retries: ${op.retryCount}",
                    style = MaterialTheme.typography.bodySmall,
                )
            }
            if (!op.lastErrorMessage.isNullOrBlank()) {
                Text(
                    text = "Reason (${op.lastErrorCode ?: "error"}): ${op.lastErrorMessage}",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }
            if (!op.approvalRequestId.isNullOrBlank()) {
                Text(
                    text = "Owner Review: #${op.approvalRequestId} (requested status: ${op.approvalStatus ?: "Pending"})",
                    style = MaterialTheme.typography.labelSmall,
                )
            }

            if (op.status == OutboxStatuses.NEEDS_ATTENTION || op.status == OutboxStatuses.FAILED) {
                Spacer(modifier = Modifier.height(4.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = onRetry) {
                        Text("Retry")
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
                            Text("Request Owner Review")
                        }
                    }
                }
            }
        }
    }
}
