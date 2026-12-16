package com.muhaasib.app.ui.components

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CloudDone
import androidx.compose.material.icons.filled.CloudOff
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.core.network.ApiError
import java.math.BigDecimal
import java.math.RoundingMode
import java.text.NumberFormat
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale
import java.util.UUID

object Formatters {
    private val inrLocale = Locale("en", "IN")
    private val timeFormatter = DateTimeFormatter.ofPattern("dd MMM, HH:mm:ss")

    fun currency(amount: BigDecimal?): String {
        val value = (amount ?: BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
        val nf = NumberFormat.getCurrencyInstance(inrLocale)
        nf.minimumFractionDigits = 2
        nf.maximumFractionDigits = 2
        return nf.format(value)
    }

    fun syncTimestamp(epochMs: Long?): String? {
        if (epochMs == null || epochMs <= 0L) return null
        return Instant.ofEpochMilli(epochMs)
            .atZone(ZoneId.systemDefault())
            .format(timeFormatter)
    }
}

@Composable
fun SyncFreshnessBar(
    isOnline: Boolean,
    isSyncing: Boolean,
    lastSyncedEpochMs: Long?,
    onRefresh: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val formattedTime = Formatters.syncTimestamp(lastSyncedEpochMs)
        ?: stringResource(R.string.last_synced_never)

    Card(
        modifier = modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(
            containerColor = if (isOnline) MaterialTheme.colorScheme.surfaceVariant else MaterialTheme.colorScheme.errorContainer,
        ),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                Icon(
                    imageVector = if (isOnline) Icons.Default.CloudDone else Icons.Default.CloudOff,
                    contentDescription = null,
                    tint = if (isOnline) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.error,
                )
                Spacer(Modifier.width(8.dp))
                Column {
                    Text(
                        text = when {
                            isSyncing -> stringResource(R.string.status_syncing)
                            isOnline -> stringResource(R.string.status_online)
                            else -> stringResource(R.string.status_offline)
                        },
                        style = MaterialTheme.typography.labelLarge,
                        fontWeight = FontWeight.SemiBold,
                    )
                    Text(
                        text = stringResource(R.string.last_synced_format, formattedTime),
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }
            IconButton(onClick = onRefresh, enabled = isOnline && !isSyncing) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }
    }
}

@Composable
fun ApiErrorBanner(
    error: ApiError,
    onDismiss: (() -> Unit)? = null,
    modifier: Modifier = Modifier,
) {
    Card(
        modifier = modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer),
    ) {
        Column(modifier = Modifier.padding(12.dp)) {
            Text(
                text = error.message,
                color = MaterialTheme.colorScheme.onErrorContainer,
                style = MaterialTheme.typography.bodyMedium,
                fontWeight = FontWeight.Medium,
            )
            if (!error.correlationId.isNullOrBlank()) {
                Text(
                    text = stringResource(R.string.error_correlation_id, error.correlationId),
                    color = MaterialTheme.colorScheme.onErrorContainer,
                    style = MaterialTheme.typography.labelSmall,
                )
            }
            if (onDismiss != null) {
                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
                    TextButton(onClick = onDismiss) {
                        Text(stringResource(R.string.action_close))
                    }
                }
            }
        }
    }
}

@Composable
fun StatusChip(text: String, modifier: Modifier = Modifier) {
    AssistChip(
        onClick = {},
        label = { Text(text, style = MaterialTheme.typography.labelSmall) },
        modifier = modifier,
    )
}

data class PendingPaymentDraft(
    val saleId: String,
    val amountText: String,
    val paymentMode: String,
)

data class BillPaymentDialogDefaults(
    val amountText: String,
    val paymentMode: String,
    val isPendingRetry: Boolean,
)

data class TrackedPaymentAttempt(
    val draft: PendingPaymentDraft,
    val idempotencyKey: String,
)

fun PendingPaymentDraft?.dialogDefaultsFor(saleId: String): BillPaymentDialogDefaults =
    if (this != null && this.saleId == saleId) {
        BillPaymentDialogDefaults(
            amountText = amountText,
            paymentMode = paymentMode,
            isPendingRetry = true,
        )
    } else {
        BillPaymentDialogDefaults(
            amountText = "",
            paymentMode = "Cash",
            isPendingRetry = false,
        )
    }

fun parsePositivePaymentAmount(amountText: String): BigDecimal? {
    val amount = amountText.trim().toBigDecimalOrNull() ?: return null
    return amount.takeIf { it > BigDecimal.ZERO }
}

/**
 * Retains the idempotency key and payload draft for an identical payment attempt across
 * failed/uncertain retries, resetting only on confirmed success or when the payment target,
 * amount, or mode changes.
 */
class PendingPaymentKeyTracker {
    private var currentTargetId: String? = null
    private var currentAmount: BigDecimal? = null
    private var currentAmountText: String? = null
    private var currentMode: String? = null
    private var currentKey: String? = null

    @Synchronized
    fun acquireKey(
        targetId: String,
        amount: BigDecimal,
        paymentMode: String,
        amountText: String = amount.toPlainString(),
    ): String {
        val trimmedText = amountText.trim()
        val sameIntent = currentKey != null
            && currentTargetId == targetId
            && currentAmount?.compareTo(amount) == 0
            && currentMode == paymentMode
        if (sameIntent) {
            currentAmountText = trimmedText
            return currentKey!!
        }
        return UUID.randomUUID().toString().also { generated ->
            currentTargetId = targetId
            currentAmount = amount
            currentAmountText = trimmedText
            currentMode = paymentMode
            currentKey = generated
        }
    }

    @Synchronized
    fun acquireAttempt(
        targetId: String,
        amount: BigDecimal,
        paymentMode: String,
        amountText: String,
    ): TrackedPaymentAttempt {
        val trimmedText = amountText.trim()
        val key = acquireKey(targetId, amount, paymentMode, trimmedText)
        return TrackedPaymentAttempt(
            draft = PendingPaymentDraft(
                saleId = targetId,
                amountText = trimmedText,
                paymentMode = paymentMode,
            ),
            idempotencyKey = key,
        )
    }

    @Synchronized
    fun markSucceeded() {
        currentTargetId = null
        currentAmount = null
        currentAmountText = null
        currentMode = null
        currentKey = null
    }
}
