package com.muhaasib.app.ui.components

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.widget.Toast
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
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
import androidx.compose.material.icons.filled.ErrorOutline
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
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
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.core.diagnostics.ErrorDiagnosticContext
import com.muhaasib.app.core.diagnostics.ErrorDiagnosticFormatter
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.ui.theme.MuhaasibMotion
import kotlinx.coroutines.delay
import java.math.BigDecimal
import java.math.RoundingMode
import java.text.NumberFormat
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

object Formatters {
    private val inrLocale = Locale.forLanguageTag("en-IN")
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

private val SCHEMA_MISMATCH_MARKERS = listOf(
    "jsondecodingexception",
    "serializationexception",
    "unexpected json token",
    "failed to parse",
    "missingfieldexception",
    "numberformatexception",
    "expected integer",
    "expected long",
    "expected int",
    "illegal input at offset",
    "path: $",
    "$.",
)

/**
 * Returns true when an [ApiError] represents a client/server JSON contract or schema mismatch
 * (for example, decimal quantities returned to an older APK expecting integers).
 */
fun isSchemaMismatchError(error: ApiError): Boolean {
    val combined = "${error.code} ${error.exceptionSummary.orEmpty()} ${error.message}".lowercase(Locale.ROOT)
    return SCHEMA_MISMATCH_MARKERS.any { marker -> marker in combined }
}

private fun friendlyBannerMessage(context: Context, error: ApiError): String = when {
    isSchemaMismatchError(error) -> context.getString(R.string.error_friendly_schema_mismatch)
    error.isNetworkError || error.code == "network_unavailable" -> context.getString(R.string.error_friendly_network)
    else -> error.message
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

    Surface(
        modifier = modifier.fillMaxWidth(),
        shape = MaterialTheme.shapes.medium,
        color = if (isOnline) MaterialTheme.colorScheme.surfaceContainerLow else MaterialTheme.colorScheme.errorContainer,
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                when {
                    isSyncing -> MuhaasibLoadingIndicator(size = 20.dp)
                    isOnline -> Icon(
                        imageVector = Icons.Default.CloudDone,
                        contentDescription = null,
                        tint = MaterialTheme.colorScheme.primary,
                        modifier = Modifier.size(20.dp),
                    )
                    else -> Icon(
                        imageVector = Icons.Default.CloudOff,
                        contentDescription = null,
                        tint = MaterialTheme.colorScheme.error,
                        modifier = Modifier.size(20.dp),
                    )
                }
                Spacer(Modifier.width(10.dp))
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
                        color = if (isOnline) {
                            MaterialTheme.colorScheme.onSurfaceVariant
                        } else {
                            MaterialTheme.colorScheme.onErrorContainer
                        },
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

/**
 * Friendly actionable error banner that hides raw parser traces, correlation IDs, and HTTP
 * metadata inside a collapsible "Technical details" toggle while preserving the #64
 * "Copy details" action.
 */
@Composable
fun ApiErrorBanner(
    error: ApiError,
    onDismiss: (() -> Unit)? = null,
    actionLabel: String? = null,
    onAction: (() -> Unit)? = null,
    screenContext: String? = null,
    modifier: Modifier = Modifier,
) {
    CollapsibleErrorBanner(
        error = error,
        onDismiss = onDismiss,
        actionLabel = actionLabel,
        onAction = onAction,
        screenContext = screenContext,
        modifier = modifier,
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun CollapsibleErrorBanner(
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
    var detailsExpanded by remember(error) { mutableStateOf(false) }
    val errorDetailsClipLabel = stringResource(R.string.error_details_clip_label)
    val errorCopiedText = stringResource(R.string.error_copied)

    val displayMessage = remember(context, error) { friendlyBannerMessage(context, error) }
    val hasTechnicalDetails = !error.correlationId.isNullOrBlank() ||
        !error.traceId.isNullOrBlank() ||
        !error.exceptionSummary.isNullOrBlank() ||
        error.httpStatus != null ||
        !error.requestPath.isNullOrBlank() ||
        displayMessage != error.message

    LaunchedEffect(copied) {
        if (copied) {
            delay(2000)
            copied = false
        }
    }

    Surface(
        modifier = modifier.fillMaxWidth(),
        shape = MaterialTheme.shapes.medium,
        color = MaterialTheme.colorScheme.errorContainer,
        contentColor = MaterialTheme.colorScheme.onErrorContainer,
    ) {
        Column(modifier = Modifier.padding(horizontal = 14.dp, vertical = 12.dp)) {
            Row(
                verticalAlignment = Alignment.Top,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Icon(
                    imageVector = Icons.Default.ErrorOutline,
                    contentDescription = null,
                    tint = MaterialTheme.colorScheme.error,
                    modifier = Modifier
                        .padding(top = 2.dp)
                        .size(20.dp),
                )
                Text(
                    text = displayMessage,
                    color = MaterialTheme.colorScheme.onErrorContainer,
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.Medium,
                    modifier = Modifier.weight(1f),
                )
            }

            AnimatedVisibility(
                visible = detailsExpanded && hasTechnicalDetails,
                enter = expandVertically(MuhaasibMotion.snappySpatial()) + fadeIn(MuhaasibMotion.calmEffects()),
                exit = shrinkVertically(MuhaasibMotion.snappySpatial()) + fadeOut(MuhaasibMotion.calmEffects()),
            ) {
                Surface(
                    shape = MaterialTheme.shapes.small,
                    color = MaterialTheme.colorScheme.surface.copy(alpha = 0.65f),
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(top = 10.dp),
                ) {
                    Column(
                        modifier = Modifier.padding(10.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        Text(
                            text = stringResource(R.string.error_code_label, error.code),
                            style = MaterialTheme.typography.labelSmall,
                            fontFamily = FontFamily.Monospace,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        error.httpStatus?.let { status ->
                            Text(
                                text = stringResource(R.string.error_http_status_label, status),
                                style = MaterialTheme.typography.labelSmall,
                                fontFamily = FontFamily.Monospace,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        if (!error.correlationId.isNullOrBlank()) {
                            Text(
                                text = stringResource(R.string.error_correlation_id, error.correlationId),
                                style = MaterialTheme.typography.labelSmall,
                                fontFamily = FontFamily.Monospace,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        if (!error.requestPath.isNullOrBlank()) {
                            Text(
                                text = "${error.requestMethod.orEmpty()} ${error.requestPath}".trim(),
                                style = MaterialTheme.typography.labelSmall,
                                fontFamily = FontFamily.Monospace,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        if (displayMessage != error.message) {
                            Text(
                                text = error.message,
                                style = MaterialTheme.typography.labelSmall,
                                fontFamily = FontFamily.Monospace,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        if (!error.exceptionSummary.isNullOrBlank()) {
                            Text(
                                text = error.exceptionSummary,
                                style = MaterialTheme.typography.labelSmall,
                                fontFamily = FontFamily.Monospace,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                }
            }

            FlowRow(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(top = 4.dp),
                horizontalArrangement = Arrangement.spacedBy(4.dp, Alignment.End),
                verticalArrangement = Arrangement.spacedBy(2.dp),
            ) {
                if (hasTechnicalDetails) {
                    TextButton(
                        onClick = { detailsExpanded = !detailsExpanded },
                    ) {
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
                TextButton(
                    onClick = {
                        val payload = ErrorDiagnosticFormatter.formatMarkdown(
                            error = error,
                            context = diagnosticContext,
                            screenOverride = screenContext,
                        )
                        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
                        clipboard?.setPrimaryClip(
                            ClipData.newPlainText(errorDetailsClipLabel, payload),
                        )
                        copied = true
                        Toast.makeText(context, errorCopiedText, Toast.LENGTH_SHORT).show()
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
                        style = MaterialTheme.typography.labelMedium,
                    )
                }
                if (actionLabel != null && onAction != null) {
                    TextButton(onClick = onAction) {
                        Text(actionLabel, style = MaterialTheme.typography.labelMedium)
                    }
                }
                if (onDismiss != null) {
                    TextButton(onClick = onDismiss) {
                        Text(stringResource(R.string.action_close), style = MaterialTheme.typography.labelMedium)
                    }
                }
            }
        }
    }
}

@Composable
fun StatusChip(text: String, modifier: Modifier = Modifier) {
    StatusPill(
        text = text,
        tone = StatusTone.NEUTRAL,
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

fun formatIsolatedSignedDelta(delta: BigDecimal): String {
    val formatted = com.muhaasib.app.core.uom.QuantityUtils.format(delta)
    val signed = if (delta > BigDecimal.ZERO) "+$formatted" else formatted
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
    EmptyState(
        illustrationRes = R.drawable.ic_empty_accounts,
        title = title,
        message = message,
        modifier = modifier.padding(16.dp),
    )
}
