package com.muhaasib.app.ui.pos

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.CloudQueue
import androidx.compose.material.icons.filled.Person
import androidx.compose.material.icons.filled.Print
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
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
import androidx.compose.ui.draw.clip
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.PosBarcodeLookupDto
import com.muhaasib.app.core.uom.ParsedQuantityResult
import com.muhaasib.app.core.uom.QuantityUtils
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.PaymentVerificationStatuses
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.FilterSheet
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.MuhaasibThemeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal

@Composable
internal fun PosBarcodeMatchesSheet(
    matches: List<PosBarcodeLookupDto>,
    onSelect: (PosBarcodeLookupDto) -> Unit,
    onDismiss: () -> Unit,
) {
    FilterSheet(
        title = stringResource(R.string.barcode_select_variant_title),
        onDismiss = onDismiss,
    ) {
        LazyColumn(
            modifier = Modifier
                .fillMaxWidth()
                .heightIn(max = 320.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            items(
                matches,
                key = { "${it.productId}_${it.productVariantId}" },
            ) { match ->
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.surfaceContainer,
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(MaterialTheme.shapes.medium)
                        .clickable(role = Role.Button) { onSelect(match) },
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
                                text = "${match.productName.orEmpty()} (${match.variantName.orEmpty()})",
                                style = MaterialTheme.typography.bodyMedium,
                                fontWeight = FontWeight.SemiBold,
                            )
                            Text(
                                text = stringResource(R.string.pos_stock_badge, match.stockQty ?: 0),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        Spacer(Modifier.width(8.dp))
                        CurrencyText(
                            amount = match.sellPrice ?: BigDecimal.ZERO,
                            style = MaterialTheme.typography.titleSmall,
                        )
                    }
                }
            }
        }
    }
}

@Composable
internal fun PosCustomerPickerSheet(
    customers: List<CustomerCacheEntity>,
    selectedCustomerId: String?,
    onSelect: (CustomerCacheEntity?) -> Unit,
    onAddNew: () -> Unit,
    onDismiss: () -> Unit,
) {
    var query by remember { mutableStateOf("") }
    val filtered = remember(customers, query) {
        val term = query.trim().lowercase(java.util.Locale.ROOT)
        if (term.isEmpty()) customers
        else customers.filter {
            it.name.lowercase(java.util.Locale.ROOT).contains(term) ||
                it.phone.orEmpty().lowercase(java.util.Locale.ROOT).contains(term)
        }
    }

    FilterSheet(
        title = stringResource(R.string.pos_customer_picker_title),
        onDismiss = onDismiss,
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            OutlinedTextField(
                value = query,
                onValueChange = { query = it },
                placeholder = {
                    Text(
                        text = stringResource(R.string.pos_customer_search_hint),
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                singleLine = true,
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier.weight(1f),
            )
            OutlinedButton(
                onClick = {
                    onDismiss()
                    onAddNew()
                },
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier.heightIn(min = 48.dp),
            ) {
                Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(4.dp))
                Text(
                    text = stringResource(R.string.pos_new_customer),
                    maxLines = 1,
                    softWrap = false,
                )
            }
        }

        LazyColumn(
            modifier = Modifier
                .fillMaxWidth()
                .heightIn(max = 360.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            item(key = "walk-in") {
                val isSelected = selectedCustomerId == null
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = if (isSelected) {
                        MaterialTheme.colorScheme.primaryContainer
                    } else {
                        MaterialTheme.colorScheme.surfaceContainer
                    },
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(MaterialTheme.shapes.medium)
                        .clickable(role = Role.Button) {
                            onSelect(null)
                            onDismiss()
                        },
                ) {
                    Row(
                        modifier = Modifier.padding(horizontal = 14.dp, vertical = 12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Default.Person,
                            contentDescription = null,
                            tint = MaterialTheme.colorScheme.onPrimaryContainer,
                        )
                        Text(
                            text = stringResource(R.string.pos_customer_walkin),
                            fontWeight = FontWeight.SemiBold,
                            modifier = Modifier.weight(1f),
                        )
                    }
                }
            }

            items(filtered, key = { it.id }) { cust ->
                val isSelected = selectedCustomerId == cust.id
                val hasDue = cust.currentCreditBalance > BigDecimal.ZERO
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = if (isSelected) {
                        MaterialTheme.colorScheme.primaryContainer
                    } else {
                        MaterialTheme.colorScheme.surfaceContainer
                    },
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(MaterialTheme.shapes.medium)
                        .clickable(role = Role.Button) {
                            onSelect(cust)
                            onDismiss()
                        },
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        InitialsAvatar(name = cust.name, size = 38.dp)
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = cust.name,
                                fontWeight = FontWeight.SemiBold,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                            if (!cust.phone.isNullOrBlank()) {
                                Text(
                                    text = cust.phone,
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                        }
                        if (hasDue) {
                            StatusPill(
                                text = stringResource(
                                    R.string.sales_balance_due_inline,
                                    Formatters.currency(cust.currentCreditBalance),
                                ),
                                tone = StatusTone.ERROR,
                            )
                        } else {
                            StatusPill(
                                text = stringResource(R.string.customers_settled_badge),
                                tone = StatusTone.SUCCESS,
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
internal fun PosReceiptDialog(
    invoiceNumber: String,
    grandTotal: BigDecimal?,
    amountPaid: BigDecimal?,
    balance: BigDecimal?,
    onDismiss: () -> Unit,
) {
    val semantic = MuhaasibThemeTokens.semanticColors
    AlertDialog(
        onDismissRequest = onDismiss,
        icon = {
            Icon(
                imageVector = Icons.Default.CheckCircle,
                contentDescription = null,
                tint = semantic.success,
                modifier = Modifier.size(36.dp),
            )
        },
        title = { Text(stringResource(R.string.pos_receipt_title)) },
        text = {
            Column(
                verticalArrangement = Arrangement.spacedBy(10.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text(
                    text = stringResource(R.string.pos_receipt_invoice, invoiceNumber),
                    style = MaterialTheme.typography.labelLarge.withTabularNumerals(),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                CurrencyText(
                    amount = grandTotal,
                    style = MaterialTheme.typography.headlineMedium,
                )
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.surfaceContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(12.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        ReceiptSummaryRow(
                            label = stringResource(R.string.pos_receipt_paid, Formatters.currency(amountPaid)),
                            tone = StatusTone.SUCCESS,
                        )
                        ReceiptSummaryRow(
                            label = stringResource(R.string.pos_receipt_balance, Formatters.currency(balance)),
                            tone = if ((balance ?: BigDecimal.ZERO) > BigDecimal.ZERO) StatusTone.ERROR else StatusTone.NEUTRAL,
                        )
                    }
                }
            }
        },
        confirmButton = {
            Button(
                onClick = onDismiss,
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text(stringResource(R.string.action_close))
            }
        },
    )
}

@Composable
internal fun PosOfflineReceiptDialog(
    offlineReceipt: OfflineQueuedReceiptInfo,
    onPrint: (com.muhaasib.app.core.printing.PrintableReceipt) -> Unit,
    onDismiss: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        icon = {
            Icon(
                imageVector = Icons.Default.CloudQueue,
                contentDescription = null,
                tint = MaterialTheme.colorScheme.primary,
                modifier = Modifier.size(36.dp),
            )
        },
        title = { Text(stringResource(R.string.pos_offline_receipt_title)) },
        text = {
            Column(
                verticalArrangement = Arrangement.spacedBy(8.dp),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text(
                    text = stringResource(R.string.pos_offline_receipt_invoice, offlineReceipt.localInvoiceNumber),
                    style = MaterialTheme.typography.labelLarge.withTabularNumerals(),
                    fontWeight = FontWeight.Bold,
                )
                CurrencyText(
                    amount = offlineReceipt.grandTotal,
                    style = MaterialTheme.typography.headlineSmall,
                )
                Text(
                    text = stringResource(R.string.pos_receipt_paid, Formatters.currency(offlineReceipt.amountPaid)),
                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                )
                Text(
                    text = stringResource(R.string.pos_receipt_balance, Formatters.currency(offlineReceipt.balance)),
                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                )
                if (offlineReceipt.paymentVerificationStatus == PaymentVerificationStatuses.PENDING_VERIFICATION) {
                    StatusPill(
                        text = stringResource(R.string.status_awaiting_check),
                        tone = StatusTone.WARNING,
                        showDot = true,
                    )
                    Text(
                        text = stringResource(R.string.pos_offline_payment_pending_note),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                if (!offlineReceipt.warningMessage.isNullOrBlank()) {
                    Text(
                        text = offlineReceipt.warningMessage,
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.tertiary,
                    )
                }
                Text(
                    text = stringResource(R.string.pos_whatsapp_offline_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        },
        confirmButton = {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                val printable = offlineReceipt.printableReceipt
                if (printable != null) {
                    OutlinedButton(
                        onClick = { onPrint(printable) },
                        shape = MuhaasibShapeTokens.Pill,
                    ) {
                        Icon(Icons.Default.Print, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(stringResource(R.string.pos_print_receipt_button))
                    }
                }
                Button(
                    onClick = onDismiss,
                    shape = MuhaasibShapeTokens.Pill,
                ) {
                    Text(stringResource(R.string.action_close))
                }
            }
        },
    )
}

@Composable
private fun ReceiptSummaryRow(
    label: String,
    tone: StatusTone,
) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(
            text = label,
            style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
            fontWeight = FontWeight.Medium,
            modifier = Modifier.weight(1f),
        )
        if (tone == StatusTone.ERROR) {
            StatusPill(text = stringResource(R.string.status_due), tone = tone, showDot = true)
        }
    }
}

@Composable
internal fun PosQueueLimitDialog(
    limitPrompt: QueueLimitPromptState,
    onConfirm: () -> Unit,
    onDismiss: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.pos_queue_limit_title)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                Text(limitPrompt.reason)
                Text(
                    text = stringResource(
                        R.string.pos_queue_limit_stats,
                        limitPrompt.pendingCount,
                        Formatters.currency(limitPrompt.pendingValue),
                    ),
                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                )
                Text(
                    text = stringResource(R.string.pos_queue_limit_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        },
        confirmButton = {
            Button(onClick = onConfirm, shape = MuhaasibShapeTokens.Pill) {
                Text(stringResource(R.string.pos_save_with_owner_review))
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
fun NewCustomerDialog(
    includeGstin: Boolean,
    onDismiss: () -> Unit,
    onSave: (name: String, phone: String?, gstin: String?) -> Unit,
) {
    var name by remember { mutableStateOf("") }
    var phone by remember { mutableStateOf("") }
    var gstin by remember { mutableStateOf("") }

    AlertDialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .padding(horizontal = 24.dp)
            .widthIn(max = 420.dp)
            .fillMaxWidth()
            .imePadding(),
        title = { Text(stringResource(R.string.customers_add_button)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(stringResource(R.string.customer_name_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = phone,
                    onValueChange = { phone = it },
                    label = { Text(stringResource(R.string.customer_phone_label)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Phone),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (includeGstin) {
                    OutlinedTextField(
                        value = gstin,
                        onValueChange = { gstin = it },
                        label = { Text(stringResource(R.string.customer_gstin_label)) },
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            }
        },
        confirmButton = {
            Button(
                onClick = { onSave(name, phone, gstin) },
                enabled = name.isNotBlank(),
                shape = MuhaasibShapeTokens.Pill,
            ) {
                Text(stringResource(R.string.action_save))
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
internal fun PosQuantityUnitDialog(
    line: PosCartLine,
    onDismiss: () -> Unit,
    onConfirm: (rawQty: String, selectedUnit: String) -> String?,
) {
    var qtyText by remember(line.lineKey) {
        mutableStateOf(QuantityUtils.format(line.enteredQty))
    }
    var selectedUnit by remember(line.lineKey) { mutableStateOf(line.selectedUnit) }
    var errorMessage by remember(line.lineKey) { mutableStateOf<String?>(null) }

    val allowedUnits = remember(line.uom) { line.uom.allowedUnits }
    val allowDecimalKeyboard = line.uom.allowDecimalQty || selectedUnit != line.uom.baseUnit
    val livePreview = remember(qtyText, selectedUnit, line.uom, line.activeUnitPrice) {
        QuantityUtils.parseAndConvertToBase(
            rawQty = qtyText,
            selectedUnit = selectedUnit,
            uom = line.uom,
        )
    }

    AlertDialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.92f)
            .widthIn(max = 440.dp)
            .imePadding(),
        title = { Text(line.displayName) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = stringResource(
                        R.string.pos_base_price_format,
                        Formatters.currency(line.activeUnitPrice),
                        line.uom.baseUnit,
                    ),
                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                OutlinedTextField(
                    value = qtyText,
                    onValueChange = {
                        qtyText = it
                        errorMessage = null
                    },
                    label = { Text(stringResource(R.string.pos_quantity_unit_label, selectedUnit)) },
                    keyboardOptions = KeyboardOptions(
                        keyboardType = if (allowDecimalKeyboard) KeyboardType.Decimal else KeyboardType.Number,
                    ),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    isError = errorMessage != null,
                    supportingText = errorMessage?.let { msg -> { Text(msg) } },
                    modifier = Modifier.fillMaxWidth(),
                )
                if (allowedUnits.size > 1) {
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(allowedUnits) { unit ->
                            FilterChip(
                                selected = selectedUnit == unit,
                                onClick = {
                                    selectedUnit = unit
                                    errorMessage = null
                                },
                                shape = MuhaasibShapeTokens.Pill,
                                label = { Text(unit, maxLines = 1, softWrap = false) },
                            )
                        }
                    }
                }
                when (val preview = livePreview) {
                    is ParsedQuantityResult.Valid -> {
                        val total = QuantityUtils.calculateLineTotal(preview.baseQty, line.activeUnitPrice)
                        val baseLabel = QuantityUtils.format(preview.baseQty, preview.baseUnit)
                        Text(
                            text = if (preview.enteredUnit != preview.baseUnit) {
                                stringResource(R.string.pos_converts_line_total, baseLabel, Formatters.currency(total))
                            } else {
                                stringResource(R.string.pos_line_total_format, Formatters.currency(total))
                            },
                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                            fontWeight = FontWeight.Medium,
                            color = MaterialTheme.colorScheme.primary,
                        )
                    }
                    is ParsedQuantityResult.Invalid -> {
                        Text(
                            text = preview.message,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.error,
                        )
                    }
                }
            }
        },
        confirmButton = {
            Button(
                shape = MuhaasibShapeTokens.Pill,
                onClick = {
                    val err = onConfirm(qtyText, selectedUnit)
                    if (err != null) {
                        errorMessage = err
                    }
                },
            ) {
                Text(stringResource(R.string.action_save))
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
internal fun PosLineDiscountDialog(
    line: PosCartLine,
    onDismiss: () -> Unit,
    onConfirm: (DiscountInputMode, String) -> String?,
) {
    var mode by remember(line.lineKey) { mutableStateOf(line.discountMode) }
    var text by remember(line.lineKey) { mutableStateOf(line.discountText) }
    var errorMessage by remember(line.lineKey) { mutableStateOf<String?>(null) }

    val parsed = text.trim().takeIf { it.isNotEmpty() }?.toBigDecimalOrNull()
    val previewDiscount = when {
        parsed == null || parsed < BigDecimal.ZERO -> BigDecimal.ZERO
        mode == DiscountInputMode.AMOUNT -> parsed.min(line.lineGross)
        else -> line.lineGross.multiply(parsed.min(BigDecimal(100)))
            .divide(BigDecimal(100), 2, java.math.RoundingMode.HALF_UP)
    }
    val previewNet = line.lineGross.subtract(previewDiscount).max(BigDecimal.ZERO)

    AlertDialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.92f)
            .widthIn(max = 420.dp)
            .imePadding(),
        title = { Text(stringResource(R.string.pos_line_discount_title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = "${line.displayName} · ${Formatters.currency(line.lineGross)}",
                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    FilterChip(
                        selected = mode == DiscountInputMode.AMOUNT,
                        onClick = {
                            mode = DiscountInputMode.AMOUNT
                            errorMessage = null
                        },
                        shape = MuhaasibShapeTokens.Pill,
                        label = { Text(stringResource(R.string.pos_discount_mode_amount)) },
                    )
                    FilterChip(
                        selected = mode == DiscountInputMode.PERCENT,
                        onClick = {
                            mode = DiscountInputMode.PERCENT
                            errorMessage = null
                        },
                        shape = MuhaasibShapeTokens.Pill,
                        label = { Text(stringResource(R.string.pos_discount_mode_percent)) },
                    )
                }
                OutlinedTextField(
                    value = text,
                    onValueChange = {
                        text = it
                        errorMessage = null
                    },
                    label = {
                        Text(
                            stringResource(
                                if (mode == DiscountInputMode.PERCENT) {
                                    R.string.pos_discount_percent_label
                                } else {
                                    R.string.pos_discount_label
                                },
                            ),
                        )
                    },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    isError = errorMessage != null,
                    supportingText = errorMessage?.let { msg -> { Text(msg) } },
                    textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                    modifier = Modifier.fillMaxWidth(),
                )
                if (previewDiscount > BigDecimal.ZERO) {
                    Text(
                        text = stringResource(
                            R.string.pos_discount_preview_format,
                            Formatters.currency(previewDiscount),
                            Formatters.currency(previewNet),
                        ),
                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        fontWeight = FontWeight.Medium,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }
            }
        },
        confirmButton = {
            Button(
                shape = MuhaasibShapeTokens.Pill,
                onClick = {
                    val err = onConfirm(mode, text)
                    if (err != null) errorMessage = err
                },
            ) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}
