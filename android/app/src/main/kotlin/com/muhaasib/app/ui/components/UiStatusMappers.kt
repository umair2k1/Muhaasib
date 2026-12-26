package com.muhaasib.app.ui.components

import androidx.annotation.StringRes
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CloudDone
import androidx.compose.material.icons.filled.CloudOff
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.data.local.OutboxOperationTypes
import com.muhaasib.app.data.local.OutboxStatuses
import com.muhaasib.app.ui.theme.MuhaasibMotion
import com.muhaasib.app.ui.theme.MuhaasibThemeTokens
import java.math.BigDecimal
import java.util.Locale

data class StatusPresentation(
    @param:StringRes val labelRes: Int,
    val tone: StatusTone,
)

fun stockStatusPresentation(rawStatus: String?): StatusPresentation = when (rawStatus?.trim()?.lowercase(Locale.ROOT)) {
    "instock", "in_stock", "in stock" -> StatusPresentation(R.string.status_in_stock, StatusTone.SUCCESS)
    "lowstock", "low_stock", "low stock" -> StatusPresentation(R.string.status_low_stock, StatusTone.WARNING)
    "outofstock", "out_of_stock", "out of stock" -> StatusPresentation(R.string.status_out_of_stock, StatusTone.ERROR)
    else -> StatusPresentation(R.string.status_in_stock, StatusTone.NEUTRAL)
}

fun saleStatusPresentation(
    status: String?,
    balance: BigDecimal?,
    amountPaid: BigDecimal?,
): StatusPresentation {
    val normalizedStatus = status?.trim()?.lowercase(Locale.ROOT)
    val safeBalance = balance ?: BigDecimal.ZERO
    val safePaid = amountPaid ?: BigDecimal.ZERO
    return when {
        normalizedStatus == "refunded" ->
            StatusPresentation(R.string.status_refunded, StatusTone.NEUTRAL)
        normalizedStatus == "voided" || normalizedStatus == "cancelled" ->
            StatusPresentation(R.string.status_voided, StatusTone.NEUTRAL)
        safeBalance <= BigDecimal.ZERO ->
            StatusPresentation(R.string.status_paid, StatusTone.SUCCESS)
        safePaid > BigDecimal.ZERO ->
            StatusPresentation(R.string.status_partial, StatusTone.WARNING)
        else ->
            StatusPresentation(R.string.status_due, StatusTone.ERROR)
    }
}

fun paymentVerificationPresentation(rawStatus: String?): StatusPresentation = when (rawStatus?.trim()?.lowercase(Locale.ROOT)) {
    "verified" -> StatusPresentation(R.string.status_verified, StatusTone.SUCCESS)
    "mismatch" -> StatusPresentation(R.string.status_mismatch, StatusTone.ERROR)
    "reversed" -> StatusPresentation(R.string.status_reversed, StatusTone.NEUTRAL)
    else -> StatusPresentation(R.string.status_awaiting_check, StatusTone.WARNING)
}

fun outboxStatusPresentation(rawStatus: String?): StatusPresentation = when (rawStatus) {
    OutboxStatuses.SYNCED -> StatusPresentation(R.string.sync_state_done, StatusTone.SUCCESS)
    OutboxStatuses.SYNCING -> StatusPresentation(R.string.status_syncing, StatusTone.PRIMARY)
    OutboxStatuses.PENDING_SYNC, OutboxStatuses.DRAFT -> StatusPresentation(R.string.sync_state_waiting, StatusTone.PRIMARY)
    OutboxStatuses.NEEDS_ATTENTION -> StatusPresentation(R.string.sync_state_attention, StatusTone.ERROR)
    OutboxStatuses.FAILED -> StatusPresentation(R.string.sync_state_failed, StatusTone.ERROR)
    else -> StatusPresentation(R.string.sync_state_waiting, StatusTone.NEUTRAL)
}

@StringRes
fun outboxOperationTypeLabelRes(operationType: String?): Int? = when (operationType) {
    OutboxOperationTypes.SALE_CHECKOUT -> R.string.sync_op_type_sale
    OutboxOperationTypes.CUSTOMER_CREATE -> R.string.sync_op_type_customer
    OutboxOperationTypes.SALE_PAYMENT -> R.string.sync_op_type_payment
    OutboxOperationTypes.PURCHASE_CREATE -> R.string.sync_op_type_purchase
    OutboxOperationTypes.EXPENSE_CREATE -> R.string.sync_op_type_expense
    OutboxOperationTypes.WASOOLI_COLLECTION -> R.string.sync_op_type_wasooli
    OutboxOperationTypes.SALE_RETURN -> R.string.sync_op_type_return
    OutboxOperationTypes.SALE_EXCHANGE -> R.string.sync_op_type_exchange
    OutboxOperationTypes.SUPPLIER_PAYMENT -> R.string.sync_op_type_supplier_payment
    OutboxOperationTypes.TRANSFER_DISPATCH -> R.string.sync_op_type_transfer_out
    OutboxOperationTypes.TRANSFER_RECEIPT -> R.string.sync_op_type_transfer_in
    else -> null
}

/**
 * Resolves the active Compose locale cleanly for lint-safe formatting (`NonObservableLocale`).
 */
@Composable
fun rememberActiveLocale(): Locale {
    val configuration = LocalConfiguration.current
    return configuration.locales.get(0) ?: Locale.forLanguageTag("en-IN")
}

/**
 * Low-chrome sync status strip that replaces tall [SyncFreshnessBar] cards inside primary tabs,
 * expanding into a tinted offline banner only when disconnected.
 */
@Composable
fun CompactSyncRow(
    isOnline: Boolean,
    isSyncing: Boolean,
    lastSyncedEpochMs: Long?,
    onRefresh: () -> Unit,
    modifier: Modifier = Modifier,
    leadingNote: String? = null,
) {
    val locale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)
    val formatted = MuhaasibDateFormatters.friendlyEpochTime(
        epochMs = lastSyncedEpochMs,
        locale = locale,
        todayLabel = todayLabel,
        yesterdayLabel = yesterdayLabel,
    ) ?: stringResource(R.string.last_synced_never)

    val semantic = MuhaasibThemeTokens.semanticColors
    val cs = MaterialTheme.colorScheme
    val container = if (isOnline) cs.surface else semantic.warningContainer
    val contentColor = if (isOnline) cs.onSurfaceVariant else semantic.onWarningContainer

    Surface(
        shape = MaterialTheme.shapes.small,
        color = container,
        contentColor = contentColor,
        modifier = modifier.fillMaxWidth(),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = if (isOnline) 4.dp else 12.dp, vertical = 2.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            AnimatedContent(
                targetState = isSyncing to isOnline,
                transitionSpec = {
                    fadeIn(MuhaasibMotion.calmEffects()) togetherWith fadeOut(MuhaasibMotion.calmEffects())
                },
                label = "compact_sync_icon",
            ) { (syncing, online) ->
                when {
                    syncing -> MuhaasibLoadingIndicator(size = 16.dp)
                    online -> Icon(
                        imageVector = Icons.Default.CloudDone,
                        contentDescription = null,
                        tint = semantic.success,
                        modifier = Modifier.size(16.dp),
                    )
                    else -> Icon(
                        imageVector = Icons.Default.CloudOff,
                        contentDescription = null,
                        tint = semantic.warning,
                        modifier = Modifier.size(16.dp),
                    )
                }
            }
            val labelText = when {
                isSyncing -> "${stringResource(R.string.status_syncing)} · $formatted"
                !isOnline -> "${stringResource(R.string.status_offline)} · $formatted"
                !leadingNote.isNullOrBlank() -> "$leadingNote · $formatted"
                else -> stringResource(R.string.last_synced_format, formatted)
            }
            Text(
                text = labelText,
                style = MaterialTheme.typography.labelSmall,
                fontWeight = if (isOnline) FontWeight.Normal else FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f),
            )
            IconButton(
                onClick = onRefresh,
                enabled = isOnline && !isSyncing,
                modifier = Modifier.size(36.dp),
            ) {
                Icon(
                    imageVector = Icons.Default.Refresh,
                    contentDescription = stringResource(R.string.action_refresh),
                    modifier = Modifier.size(18.dp),
                )
            }
        }
    }
}
