package com.muhaasib.app.ui.components

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.widget.Toast
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.CloudDone
import androidx.compose.material.icons.filled.CloudOff
import androidx.compose.material.icons.filled.ContentCopy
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
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.core.diagnostics.ErrorDiagnosticContext
import com.muhaasib.app.core.diagnostics.ErrorDiagnosticFormatter
import com.muhaasib.app.core.network.ApiError
import kotlinx.coroutines.delay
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

val LocalErrorDiagnosticContext = compositionLocalOf { ErrorDiagnosticContext() }

@Composable
fun ApiErrorBanner(
    error: ApiError,
    onDismiss: (() -> Unit)? = null,
    actionLabel: String? = null,
    onAction: (() -> Unit)? = null,
    screenContext: String? = null,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val diagnosticContext = LocalErrorDiagnosticContext.current
    var copied by remember(error) { mutableStateOf(false) }

    LaunchedEffect(copied) {
        if (copied) {
            delay(2000)
            copied = false
        }
    }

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
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.End,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                TextButton(
                    onClick = {
                        val payload = ErrorDiagnosticFormatter.formatMarkdown(
                            error = error,
                            context = diagnosticContext,
                            screenOverride = screenContext,
                        )
                        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
                        clipboard?.setPrimaryClip(
                            ClipData.newPlainText(context.getString(R.string.error_details_clip_label), payload),
                        )
                        copied = true
                        Toast.makeText(context, context.getString(R.string.error_copied), Toast.LENGTH_SHORT).show()
                    },
                ) {
                    Icon(
                        imageVector = if (copied) Icons.Default.Check else Icons.Default.ContentCopy,
                        contentDescription = null,
                        modifier = Modifier.size(16.dp),
                    )
                    Spacer(Modifier.width(4.dp))
                    Text(
                        text = stringResource(if (copied) R.string.error_copied else R.string.error_copy_details),
                    )
                }
                if (actionLabel != null && onAction != null) {
                    TextButton(onClick = onAction) {
                        Text(actionLabel)
                    }
                }
                if (onDismiss != null) {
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

@Composable
fun localizedLocationTypeLabel(canonicalType: String): String = when (canonicalType) {
    "Shop" -> stringResource(R.string.location_type_shop)
    "Godown" -> stringResource(R.string.location_type_godown)
    "ServiceCounter" -> stringResource(R.string.location_type_service_counter)
    else -> canonicalType
}

/**
 * Wraps signed numeric deltas in Unicode LRI (U+2066) / PDI (U+2069) isolates so RTL locales
 * (e.g. Urdu) preserve the sign before the digits ("-2" / "+5") rather than mirroring ("2-" / "5+").
 */
fun formatIsolatedSignedDelta(delta: Int): String {
    val signed = if (delta > 0) "+$delta" else "$delta"
    return "\u2066$signed\u2069"
}

fun formatIsolatedSignedDelta(delta: java.math.BigDecimal): String {
    val formatted = com.muhaasib.app.core.uom.QuantityUtils.format(delta)
    val signed = if (delta > java.math.BigDecimal.ZERO) "+$formatted" else formatted
    return "\u2066$signed\u2069"
}

data class PendingPaymentDraft(
    val saleId: String,
    val amountText: String,
    val paymentMode: String,
    val isInFlight: Boolean = false,
    val isExpired: Boolean = false,
)

data class BillPaymentDialogDefaults(
    val amountText: String,
    val paymentMode: String,
    val isPendingRetry: Boolean,
    val isInFlight: Boolean = false,
    val isExpired: Boolean = false,
)

fun PendingPaymentDraft?.dialogDefaultsFor(saleId: String): BillPaymentDialogDefaults =
    if (this != null && this.saleId == saleId) {
        BillPaymentDialogDefaults(
            amountText = amountText,
            paymentMode = paymentMode,
            isPendingRetry = true,
            isInFlight = isInFlight,
            isExpired = isExpired,
        )
    } else {
        BillPaymentDialogDefaults(
            amountText = "",
            paymentMode = "Cash",
            isPendingRetry = false,
        )
    }

fun Map<String, PendingPaymentDraft>.dialogDefaultsFor(saleId: String): BillPaymentDialogDefaults =
    this[saleId].dialogDefaultsFor(saleId)

private val PLAIN_DECIMAL_REGEX = Regex("""^(?:\d{1,12}(?:\.\d{0,6})?|\.\d{1,6})$""")
private val MAX_BOUNDED_MONEY = BigDecimal("999999999999.99")

/**
 * Parses a plain non-negative monetary amount up to 12 whole digits and 6 fractional digits
 * before applying HALF_UP 2-decimal rounding, rejecting values whose rounded output exceeds
 * [MAX_BOUNDED_MONEY] so every accepted value remains valid on retry.
 */
fun parseBoundedNonNegativeMoney(rawText: String): BigDecimal? {
    val trimmed = rawText.trim()
    if (trimmed.isEmpty() || !PLAIN_DECIMAL_REGEX.matches(trimmed)) {
        return null
    }
    val parsed = trimmed.toBigDecimalOrNull() ?: return null
    if (parsed < BigDecimal.ZERO) return null
    val rounded = parsed.setScale(2, RoundingMode.HALF_UP)
    if (rounded > MAX_BOUNDED_MONEY) return null
    return rounded
}

fun parsePositivePaymentAmount(amountText: String): BigDecimal? {
    val normalized = parseBoundedNonNegativeMoney(amountText) ?: return null
    return normalized.takeIf { it > BigDecimal.ZERO }
}

@Composable
fun OwnerOnlyAccessCard(
    title: String,
    message: String,
    modifier: Modifier = Modifier,
) {
    Card(
        modifier = modifier
            .fillMaxWidth()
            .padding(16.dp),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
    ) {
        Column(
            modifier = Modifier.padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Text(
                text = title,
                style = MaterialTheme.typography.titleMedium,
                fontWeight = FontWeight.Bold,
            )
            Text(
                text = message,
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}
