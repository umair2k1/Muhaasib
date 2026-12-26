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
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.PaymentVerificationDto
import com.muhaasib.app.data.local.OutboxOperationEntity
import com.muhaasib.app.data.local.OutboxOperationTypes
import com.muhaasib.app.data.local.OutboxStatuses
import com.muhaasib.app.data.local.PaymentVerificationStatuses
import com.muhaasib.app.data.offline.GlobalSyncBadgeState
import com.muhaasib.app.data.offline.GlobalSyncStatus
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.StatusChip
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
    val semantic = com.muhaasib.app.ui.theme.MuhaasibThemeTokens.semanticColors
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

    Card(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 4.dp),
        colors = CardDefaults.cardColors(
            containerColor = containerColor,
            contentColor = contentColor,
        ),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            if (status.badgeState == GlobalSyncBadgeState.SYNCING) {
                com.muhaasib.app.ui.components.MuhaasibLoadingIndicator(size = 18.dp)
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
                val statusTone = when (state.globalStatus.badgeState) {
                    GlobalSyncBadgeState.NEEDS_ATTENTION -> com.muhaasib.app.ui.components.StatusTone.ERROR
                    GlobalSyncBadgeState.OFFLINE -> com.muhaasib.app.ui.components.StatusTone.WARNING
                    GlobalSyncBadgeState.SYNCING, GlobalSyncBadgeState.PENDING_SYNC -> com.muhaasib.app.ui.components.StatusTone.PRIMARY
                    GlobalSyncBadgeState.ONLINE, GlobalSyncBadgeState.ALL_SYNCED -> com.muhaasib.app.ui.components.StatusTone.SUCCESS
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    com.muhaasib.app.ui.components.StatusPill(
                        text = syncBadgeLabel(state.globalStatus),
                        tone = statusTone,
                        showDot = true,
                    )
                }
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
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.error,
                        fontWeight = FontWeight.Medium,
                    )
                }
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

        LazyColumn(
            modifier = Modifier.weight(1f),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            item(key = "invoice-ranges-card") {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(12.dp),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(stringResource(R.string.sync_ranges_card_title), fontWeight = FontWeight.SemiBold)
                            Text(
                                text = stringResource(R.string.sync_ranges_remaining, state.remainingInvoiceNumbers),
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                        OutlinedButton(
                            onClick = onReserveInvoiceRange,
                            enabled = state.globalStatus.isOnline && !state.isAllocatingRange,
                        ) {
                            Text(stringResource(R.string.sync_ranges_reserve_button))
                        }
                    }
                }
            }

            item(key = "verifications-header") {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = stringResource(R.string.sync_verifications_title, state.pendingVerificationCount) +
                            if (state.pendingVerificationTotal > BigDecimal.ZERO) {
                                " • ${Formatters.currency(state.pendingVerificationTotal)}"
                            } else {
                                ""
                            },
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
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
                        text = stringResource(R.string.sync_verifications_empty),
                        style = MaterialTheme.typography.bodySmall,
                        modifier = Modifier.padding(horizontal = 4.dp),
                    )
                }
            } else {
                items(state.paymentVerifications, key = { "pv-${it.id.orEmpty()}" }) { pv ->
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(
                                        text = "${pv.invoiceNumber ?: pv.saleId.orEmpty().take(8)} • ${pv.paymentMode.orEmpty()}",
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                    Text(
                                        text = Formatters.currency(pv.amount ?: BigDecimal.ZERO),
                                        style = MaterialTheme.typography.bodySmall,
                                    )
                                }
                                StatusChip(text = pv.status.orEmpty())
                            }
                            pv.paymentReference?.takeIf { it.isNotBlank() }?.let {
                                Text("Ref: $it", style = MaterialTheme.typography.bodySmall)
                            }
                            pv.maskedPayerDetails?.takeIf { it.isNotBlank() }?.let {
                                Text("Payer: $it", style = MaterialTheme.typography.bodySmall)
                            }
                            pv.mismatchReason?.takeIf { it.isNotBlank() }?.let {
                                Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error)
                            }
                            val canVerify = pv.settlementTransferId.isNullOrBlank() &&
                                (pv.status == "PendingVerification" || pv.status == "Mismatch")
                            val canFlag = pv.status == "PendingVerification" ||
                                pv.status == "Verified"
                            if (canVerify || canFlag) {
                                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                    if (state.isOwner && canVerify) {
                                        Button(
                                            onClick = { verifyTarget = pv },
                                            enabled = state.globalStatus.isOnline && !state.isLoadingVerifications,
                                        ) {
                                            Text(stringResource(R.string.sync_verify_button))
                                        }
                                    }
                                    if (canFlag) {
                                        OutlinedButton(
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
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Text(
                            text = stringResource(R.string.sync_queue_empty),
                            style = MaterialTheme.typography.bodyMedium,
                            modifier = Modifier.padding(16.dp),
                        )
                    }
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
        var evidence by remember(pv.id) { mutableStateOf("") }
        var ref by remember(pv.id) { mutableStateOf(pv.paymentReference.orEmpty()) }
        var selectedAccountId by remember(pv.id, state.settlementAccounts) {
            mutableStateOf(state.settlementAccounts.firstOrNull()?.id.orEmpty())
        }
        AlertDialog(
            onDismissRequest = { verifyTarget = null },
            title = { Text(stringResource(R.string.sync_verify_dialog_title)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(
                        "${pv.invoiceNumber.orEmpty()} • ${Formatters.currency(pv.amount ?: BigDecimal.ZERO)} (${pv.paymentMode.orEmpty()})",
                        style = MaterialTheme.typography.bodySmall,
                    )
                    Text(stringResource(R.string.sync_settlement_account_label), style = MaterialTheme.typography.labelMedium)
                    state.settlementAccounts.forEach { acct ->
                        FilterChip(
                            selected = selectedAccountId == acct.id,
                            onClick = { selectedAccountId = acct.id.orEmpty() },
                            label = { Text("${acct.name.orEmpty()} (${acct.accountType.orEmpty()})") },
                        )
                    }
                    OutlinedTextField(
                        value = ref,
                        onValueChange = { ref = it },
                        label = { Text(stringResource(R.string.pos_payment_ref_label)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = evidence,
                        onValueChange = { evidence = it },
                        label = { Text(stringResource(R.string.sync_evidence_label)) },
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            },
            confirmButton = {
                Button(
                    onClick = {
                        onVerifyPayment(pv.id.orEmpty(), selectedAccountId, evidence, ref.ifBlank { null })
                        verifyTarget = null
                    },
                    enabled = selectedAccountId.isNotBlank() && evidence.isNotBlank(),
                ) {
                    Text(stringResource(R.string.sync_verify_button))
                }
            },
            dismissButton = {
                TextButton(onClick = { verifyTarget = null }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }

    flagTarget?.let { pv ->
        var selectedStatus by remember(pv.id) { mutableStateOf("Mismatch") }
        var reason by remember(pv.id) { mutableStateOf("") }
        var evidence by remember(pv.id) { mutableStateOf("") }
        var actualText by remember(pv.id) { mutableStateOf("") }
        val trimmedActual = actualText.trim()
        val parsedActual = if (trimmedActual.isEmpty()) null else trimmedActual.toBigDecimalOrNull()
        val actualInvalid = trimmedActual.isNotEmpty() && (parsedActual == null || parsedActual < BigDecimal.ZERO)
        AlertDialog(
            onDismissRequest = { flagTarget = null },
            title = { Text(stringResource(R.string.sync_flag_dialog_title)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        FilterChip(
                            selected = selectedStatus == "Mismatch",
                            onClick = { selectedStatus = "Mismatch" },
                            label = { Text(stringResource(R.string.sync_status_mismatch)) },
                        )
                        FilterChip(
                            selected = selectedStatus == "Reversed",
                            onClick = { selectedStatus = "Reversed" },
                            label = { Text(stringResource(R.string.sync_status_reversed)) },
                        )
                    }
                    OutlinedTextField(
                        value = reason,
                        onValueChange = { reason = it },
                        label = { Text(stringResource(R.string.sync_mismatch_reason_label)) },
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = evidence,
                        onValueChange = { evidence = it },
                        label = { Text(stringResource(R.string.sync_evidence_label)) },
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = actualText,
                        onValueChange = { actualText = it },
                        label = { Text(stringResource(R.string.sync_actual_settled_label)) },
                        isError = actualInvalid,
                        supportingText = if (actualInvalid) {
                            { Text("Enter a valid non-negative amount (e.g. 1400.00) or leave blank.") }
                        } else {
                            null
                        },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            },
            confirmButton = {
                Button(
                    onClick = {
                        onFlagMismatch(
                            pv.id.orEmpty(),
                            selectedStatus,
                            reason,
                            evidence,
                            parsedActual,
                        )
                        flagTarget = null
                    },
                    enabled = reason.isNotBlank() && evidence.isNotBlank() && !actualInvalid,
                ) {
                    Text(stringResource(R.string.sync_flag_mismatch_button))
                }
            },
            dismissButton = {
                TextButton(onClick = { flagTarget = null }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }
}

@Composable
private fun SyncOperationCard(
    op: OutboxOperationEntity,
    isOnline: Boolean,
    onRetry: () -> Unit,
    onRequestOwnerReview: () -> Unit,
    onPrintCopy: (() -> Unit)? = null,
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

            if (onPrintCopy != null) {
                Spacer(modifier = Modifier.height(4.dp))
                TextButton(onClick = onPrintCopy) {
                    Text(stringResource(R.string.sync_print_copy_button))
                }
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
