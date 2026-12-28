package com.muhaasib.app.ui.pos

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.Person
import androidx.compose.material.icons.filled.PersonAdd
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.Remove
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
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
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.PosBarcodeLookupDto
import com.muhaasib.app.api.generated.models.PosSearchResultDto
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.SystemClockProvider
import com.muhaasib.app.core.printing.PrintableReceipt
import com.muhaasib.app.core.uom.QuantityUtils
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.InventoryCacheEntity
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.BarcodeScannerDialog
import com.muhaasib.app.ui.components.CompactSyncRow
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.HardwareScannerBroadcastEffect
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.localizedLocationTypeLabel
import com.muhaasib.app.ui.components.stockStatusPresentation
import com.muhaasib.app.ui.theme.MuhaasibMotion
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.time.Instant
import java.time.ZoneId

private val DefaultPosClock: ClockProvider = SystemClockProvider()

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun PosScreen(
    state: PosUiState,
    onSearchQueryChanged: (String) -> Unit,
    onSyncCatalogue: () -> Unit,
    onLiveSearch: () -> Unit,
    onAddCachedItem: (InventoryCacheEntity) -> Unit,
    onAddLiveItem: (PosSearchResultDto) -> Unit,
    onUpdateQty: (String, Int) -> Unit,
    onSetLineQtyAndUnit: (String, String, String) -> String? = { _, _, _ -> null },
    onSelectCustomer: (CustomerCacheEntity?) -> Unit,
    onCreateQuickCustomer: (String, String?) -> Unit,
    onDiscountChanged: (String) -> Unit,
    onDiscountModeChanged: (DiscountInputMode) -> Unit = {},
    onToggleLineExchangePrice: (String) -> Unit = {},
    onSetLineDiscount: (String, DiscountInputMode, String) -> String? = { _, _, _ -> null },
    onPaymentModeSelected: (String) -> Unit,
    onAmountPaidChanged: (String) -> Unit,
    onPaymentReferenceChanged: (String) -> Unit = {},
    onMaskedPayerDetailsChanged: (String) -> Unit = {},
    onDueDateChanged: (String) -> Unit = {},
    onPrintOfflineReceipt: (PrintableReceipt) -> Unit = {},
    onSubmitCheckout: () -> Unit,
    onDismissReceipt: () -> Unit,
    onDismissError: () -> Unit,
    onConfirmSaveWithOwnerReview: () -> Unit = {},
    onDismissQueueLimitPrompt: () -> Unit = {},
    onDismissOfflineReceipt: () -> Unit = {},
    onBarcodeScanned: (String) -> Unit = {},
    onSelectBarcodeMatch: (PosBarcodeLookupDto) -> Unit = {},
    onDismissBarcodeMatches: () -> Unit = {},
    clock: ClockProvider = DefaultPosClock,
    modifier: Modifier = Modifier,
) {
    val haptics = LocalHapticFeedback.current
    var showCustomerPicker by remember { mutableStateOf(false) }
    var showNewCustomerDialog by remember { mutableStateOf(false) }
    var showScannerDialog by remember { mutableStateOf(false) }
    var editingQtyLine by remember { mutableStateOf<PosCartLine?>(null) }
    var editingDiscountLine by remember { mutableStateOf<PosCartLine?>(null) }
    var billDetailsExpanded by rememberSaveable { mutableStateOf(false) }
    var hadCartItems by rememberSaveable { mutableStateOf(state.cart.isNotEmpty()) }

    LaunchedEffect(state.cart.isNotEmpty()) {
        val hasItems = state.cart.isNotEmpty()
        if (hadCartItems && !hasItems) {
            billDetailsExpanded = false
        }
        hadCartItems = hasItems
    }

    HardwareScannerBroadcastEffect(
        enabled = !state.isSubmittingCheckout,
        onBarcodeScanned = { code ->
            haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
            onBarcodeScanned(code)
        },
    )

    val paymentModes = listOf(
        "Cash" to stringResource(R.string.pos_payment_cash),
        "UPI" to stringResource(R.string.pos_payment_upi),
        "Card" to stringResource(R.string.pos_payment_card),
        "Credit" to stringResource(R.string.pos_payment_credit),
    )

    val cartQtyByProductId = remember(state.cart) {
        state.cart.groupBy { it.productId }
            .mapValues { (_, lines) -> lines.fold(BigDecimal.ZERO) { acc, line -> acc.add(line.qty) } }
    }
    val totalQty = remember(state.cart) {
        state.cart.fold(BigDecimal.ZERO) { acc, line -> acc.add(line.qty) }
    }
    val totalQtyPluralCount = if (totalQty.compareTo(BigDecimal.ONE) == 0) 1 else 2
    val cartTitle = pluralStringResource(
        R.plurals.pos_cart_items,
        totalQtyPluralCount,
        QuantityUtils.format(totalQty),
    )
    val activeBranch = state.activeBranch
    val canBillOnBranch = activeBranch?.maintainsCashBalance == true

    BoxWithConstraints(modifier = modifier.fillMaxSize()) {
    val maxDockHeight = (maxHeight * 0.72f).coerceAtLeast(180.dp)
    Column(modifier = Modifier.fillMaxSize()) {
        // Top search & lightweight status area
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 6.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            CompactSyncRow(
                isOnline = state.isOnline,
                isSyncing = state.isSyncing,
                lastSyncedEpochMs = state.catalogueLastSyncedMs,
                onRefresh = onSyncCatalogue,
                leadingNote = stringResource(R.string.pos_cached_catalogue_badge),
            )

            if (activeBranch != null && !activeBranch.maintainsCashBalance) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.errorContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(
                        text = stringResource(
                            R.string.pos_non_shop_warning,
                            activeBranch.name,
                            localizedLocationTypeLabel(activeBranch.locationType),
                        ),
                        modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp),
                        color = MaterialTheme.colorScheme.onErrorContainer,
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }

            if (state.error != null) {
                ApiErrorBanner(error = state.error, onDismiss = onDismissError, screenContext = "POS")
            }

            // Pill search bar with inline clear & camera scan
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                OutlinedTextField(
                    value = state.searchQuery,
                    onValueChange = onSearchQueryChanged,
                    placeholder = {
                        Text(
                            text = stringResource(R.string.pos_search_hint),
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    },
                    leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                    trailingIcon = {
                        if (state.searchQuery.isNotEmpty()) {
                            IconButton(onClick = { onSearchQueryChanged("") }) {
                                Icon(
                                    imageVector = Icons.Default.Close,
                                    contentDescription = stringResource(R.string.pos_clear_search_desc),
                                )
                            }
                        }
                    },
                    singleLine = true,
                    shape = MuhaasibShapeTokens.Pill,
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                    keyboardActions = KeyboardActions(
                        onSearch = {
                            if (state.searchQuery.isNotBlank()) {
                                haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                                onBarcodeScanned(state.searchQuery)
                            }
                        },
                    ),
                    modifier = Modifier.weight(1f),
                )
                Surface(
                    shape = MuhaasibShapeTokens.Pill,
                    color = MaterialTheme.colorScheme.secondaryContainer,
                    contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
                    modifier = Modifier
                        .size(52.dp)
                        .clip(MuhaasibShapeTokens.Pill)
                        .clickable(enabled = !state.isSubmittingCheckout, role = Role.Button) {
                            showScannerDialog = true
                        },
                ) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(
                            imageVector = Icons.Default.QrCodeScanner,
                            contentDescription = stringResource(R.string.pos_scan_barcode),
                        )
                    }
                }
            }

            AnimatedVisibility(visible = state.isOnline && state.searchQuery.isNotBlank()) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.End,
                ) {
                    OutlinedButton(
                        onClick = onLiveSearch,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 40.dp),
                    ) {
                        Icon(Icons.Default.Search, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(
                            text = stringResource(R.string.pos_live_search),
                            maxLines = 1,
                            softWrap = false,
                        )
                    }
                }
            }
        }

        // Scrollable catalogue fills remaining space
        PullToRefreshBox(
            isRefreshing = state.isSyncing,
            onRefresh = onSyncCatalogue,
            modifier = Modifier
                .fillMaxWidth()
                .weight(1f),
        ) {
            LazyColumn(
                modifier = Modifier.fillMaxSize(),
                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (state.liveSearchResults.isNotEmpty()) {
                    item(key = "live-header") {
                        Text(
                            text = stringResource(R.string.pos_live_results_title),
                            style = MaterialTheme.typography.labelLarge,
                            color = MaterialTheme.colorScheme.primary,
                            modifier = Modifier.padding(horizontal = 4.dp, vertical = 2.dp),
                        )
                    }
                    items(state.liveSearchResults, key = { "live_${it.productId}" }) { item ->
                        PosCatalogueItemCard(
                            name = item.name.orEmpty(),
                            category = item.category.orEmpty(),
                            stockQty = item.stockQty ?: BigDecimal.ZERO,
                            unit = item.unitOfMeasure?.takeIf { it.isNotBlank() } ?: QuantityUtils.DEFAULT_UNIT,
                            price = item.sellPrice,
                            mrp = item.mrp,
                            exchangePrice = item.exchangePrice,
                            stockStatus = item.stockStatus,
                            inCartQty = cartQtyByProductId[item.productId],
                            enabled = !state.isSubmittingCheckout,
                            onClick = {
                                haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                                onAddLiveItem(item)
                            },
                        )
                    }
                }

                if (state.cachedCatalogue.isEmpty() && state.liveSearchResults.isEmpty()) {
                    item(key = "empty-catalogue") {
                        EmptyState(
                            illustrationRes = R.drawable.ic_empty_search,
                            title = stringResource(R.string.pos_empty_catalogue_title),
                            message = stringResource(R.string.pos_empty_catalogue_message),
                            actionLabel = if (state.isOnline) stringResource(R.string.action_refresh) else null,
                            onAction = if (state.isOnline) onSyncCatalogue else null,
                        )
                    }
                } else {
                    items(state.cachedCatalogue, key = { "${it.branchId}_${it.productId}" }) { item ->
                        PosCatalogueItemCard(
                            name = item.productName,
                            category = item.category,
                            stockQty = item.stockQty,
                            unit = item.unitOfMeasure,
                            price = item.effectiveSellPrice,
                            mrp = item.mrp,
                            exchangePrice = item.exchangePrice,
                            stockStatus = item.stockStatus,
                            inCartQty = cartQtyByProductId[item.productId],
                            enabled = !state.isSubmittingCheckout,
                            onClick = {
                                haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                                onAddCachedItem(item)
                            },
                        )
                    }
                }
            }
        }

        // Recorder-inspired sticky checkout dock
        Surface(
            shape = MuhaasibShapeTokens.DockCard,
            color = MaterialTheme.colorScheme.surfaceContainer,
            tonalElevation = 4.dp,
            shadowElevation = 6.dp,
            modifier = Modifier
                .fillMaxWidth()
                .heightIn(max = maxDockHeight),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 14.dp, vertical = 10.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                // Header row: pluralized bill count + expand toggle (always visible even when empty)
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(MaterialTheme.shapes.small)
                        .clickable(
                            enabled = state.cart.isNotEmpty(),
                            role = Role.Button,
                        ) {
                            billDetailsExpanded = !billDetailsExpanded
                        }
                        .padding(vertical = 2.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween,
                ) {
                    Text(
                        text = cartTitle,
                        style = MaterialTheme.typography.titleSmall.withTabularNumerals(),
                        fontWeight = FontWeight.Bold,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.weight(1f),
                    )
                    if (state.cart.isNotEmpty()) {
                        Spacer(Modifier.width(8.dp))
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Text(
                                text = stringResource(
                                    if (billDetailsExpanded) R.string.pos_bill_details_hide else R.string.pos_bill_details_show,
                                ),
                                style = MaterialTheme.typography.labelMedium,
                                color = MaterialTheme.colorScheme.primary,
                                maxLines = 1,
                                softWrap = false,
                            )
                            Icon(
                                imageVector = if (billDetailsExpanded) Icons.Default.ExpandMore else Icons.Default.ExpandLess,
                                contentDescription = null,
                                tint = MaterialTheme.colorScheme.primary,
                                modifier = Modifier.size(18.dp),
                            )
                        }
                    }
                }

                if (state.cart.isEmpty()) {
                    Text(
                        text = stringResource(R.string.pos_cart_empty),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                } else {
                    // Expandable bill details: customer, lines, discount, paid now, payment mode, due date
                    AnimatedVisibility(
                        modifier = Modifier.weight(1f, fill = false),
                        visible = billDetailsExpanded,
                        enter = expandVertically(MuhaasibMotion.snappySpatial()) + fadeIn(MuhaasibMotion.calmEffects()),
                        exit = shrinkVertically(MuhaasibMotion.snappySpatial()) + fadeOut(MuhaasibMotion.calmEffects()),
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .verticalScroll(rememberScrollState()),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            // Customer selector row without vertical wrapping
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                OutlinedButton(
                                    onClick = { showCustomerPicker = true },
                                    enabled = !state.isSubmittingCheckout && !state.isCreatingCustomer,
                                    shape = MuhaasibShapeTokens.Pill,
                                    modifier = Modifier
                                        .weight(1f)
                                        .heightIn(min = 44.dp),
                                ) {
                                    Icon(Icons.Default.Person, contentDescription = null, modifier = Modifier.size(18.dp))
                                    Spacer(Modifier.width(6.dp))
                                    Text(
                                        text = state.selectedCustomer?.name ?: stringResource(R.string.pos_customer_walkin),
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                }
                                OutlinedButton(
                                    onClick = { showNewCustomerDialog = true },
                                    enabled = !state.isSubmittingCheckout && !state.isCreatingCustomer,
                                    shape = MuhaasibShapeTokens.Pill,
                                    modifier = Modifier.heightIn(min = 48.dp),
                                ) {
                                    Icon(Icons.Default.PersonAdd, contentDescription = null, modifier = Modifier.size(18.dp))
                                    Spacer(Modifier.width(4.dp))
                                    Text(
                                        text = stringResource(R.string.pos_new_customer),
                                        maxLines = 1,
                                        softWrap = false,
                                    )
                                }
                            }

                            state.cart.forEach { line ->
                                PosCartLineRow(
                                    line = line,
                                    enabled = !state.isSubmittingCheckout,
                                    onDecrease = {
                                        haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                                        onUpdateQty(line.lineKey, -1)
                                    },
                                    onIncrease = {
                                        haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                                        onUpdateQty(line.lineKey, 1)
                                    },
                                    onEditQty = { editingQtyLine = line },
                                    onToggleExchange = {
                                        haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                                        onToggleLineExchangePrice(line.lineKey)
                                    },
                                    onEditDiscount = { editingDiscountLine = line },
                                )
                            }

                            HorizontalDivider()

                            // Bill-level discount mode toggle (₹ | %)
                            Row(
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                FilterChip(
                                    selected = state.invoiceDiscountMode == DiscountInputMode.AMOUNT,
                                    enabled = !state.isSubmittingCheckout,
                                    shape = MuhaasibShapeTokens.Pill,
                                    onClick = { onDiscountModeChanged(DiscountInputMode.AMOUNT) },
                                    label = { Text(stringResource(R.string.pos_discount_mode_amount)) },
                                )
                                FilterChip(
                                    selected = state.invoiceDiscountMode == DiscountInputMode.PERCENT,
                                    enabled = !state.isSubmittingCheckout,
                                    shape = MuhaasibShapeTokens.Pill,
                                    onClick = { onDiscountModeChanged(DiscountInputMode.PERCENT) },
                                    label = { Text(stringResource(R.string.pos_discount_mode_percent)) },
                                )
                                if (state.discount > BigDecimal.ZERO) {
                                    Text(
                                        text = stringResource(
                                            R.string.pos_discount_preview_format,
                                            Formatters.currency(state.discount),
                                            Formatters.currency(state.estimatedNetTotal),
                                        ),
                                        style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                        color = MaterialTheme.colorScheme.primary,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                        modifier = Modifier.weight(1f),
                                    )
                                }
                            }

                            // Equal-height single-line discount & paid-now inputs
                            Row(
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                OutlinedTextField(
                                    value = state.invoiceDiscountText,
                                    onValueChange = onDiscountChanged,
                                    enabled = !state.isSubmittingCheckout,
                                    label = {
                                        Text(
                                            text = stringResource(
                                                if (state.invoiceDiscountMode == DiscountInputMode.PERCENT) {
                                                    R.string.pos_discount_percent_label
                                                } else {
                                                    R.string.pos_discount_label
                                                },
                                            ),
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                    },
                                    textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                                    singleLine = true,
                                    shape = MaterialTheme.shapes.medium,
                                    modifier = Modifier.weight(1f),
                                )
                                if (state.paymentMode != "Credit") {
                                    OutlinedTextField(
                                        value = state.amountPaidText,
                                        onValueChange = onAmountPaidChanged,
                                        enabled = !state.isSubmittingCheckout,
                                        label = {
                                            Text(
                                                text = stringResource(R.string.pos_amount_paid_label),
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                        },
                                        placeholder = { Text("0.00") },
                                        textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                                        singleLine = true,
                                        shape = MaterialTheme.shapes.medium,
                                        modifier = Modifier.weight(1f),
                                    )
                                }
                            }

                            LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                items(paymentModes) { (mode, label) ->
                                    FilterChip(
                                        selected = state.paymentMode == mode,
                                        enabled = !state.isSubmittingCheckout,
                                        shape = MuhaasibShapeTokens.Pill,
                                        onClick = {
                                            haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                                            onPaymentModeSelected(mode)
                                        },
                                        label = { Text(label, maxLines = 1, softWrap = false) },
                                    )
                                }
                            }

                            if (!state.isOnline && OutboxRepository.isElectronicPaymentMode(state.paymentMode)) {
                                Row(
                                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                                    modifier = Modifier.fillMaxWidth(),
                                ) {
                                    OutlinedTextField(
                                        value = state.paymentReferenceText,
                                        onValueChange = onPaymentReferenceChanged,
                                        enabled = !state.isSubmittingCheckout,
                                        label = { Text(stringResource(R.string.pos_payment_ref_label), maxLines = 1) },
                                        singleLine = true,
                                        shape = MaterialTheme.shapes.medium,
                                        modifier = Modifier.weight(1f),
                                    )
                                    OutlinedTextField(
                                        value = state.maskedPayerDetailsText,
                                        onValueChange = onMaskedPayerDetailsChanged,
                                        enabled = !state.isSubmittingCheckout,
                                        label = { Text(stringResource(R.string.pos_masked_payer_label), maxLines = 1) },
                                        singleLine = true,
                                        shape = MaterialTheme.shapes.medium,
                                        modifier = Modifier.weight(1f),
                                    )
                                }
                            }

                            val paidPreview = if (state.paymentMode == "Credit") {
                                BigDecimal.ZERO
                            } else {
                                state.amountPaidText.trim().toBigDecimalOrNull() ?: BigDecimal.ZERO
                            }
                            if (state.selectedCustomer != null && state.estimatedNetTotal > paidPreview) {
                                val remainingDue = state.estimatedNetTotal.subtract(paidPreview).max(BigDecimal.ZERO)
                                StatusPill(
                                    text = stringResource(R.string.pos_credit_due_preview, Formatters.currency(remainingDue)),
                                    tone = StatusTone.WARNING,
                                    showDot = true,
                                )
                                val today = Instant.ofEpochMilli(clock.nowEpochMs())
                                    .atZone(ZoneId.of("Asia/Kolkata"))
                                    .toLocalDate()
                                val quickOffsets = listOf(
                                    "" to stringResource(R.string.pos_due_date_none),
                                    today.plusDays(7).toString() to stringResource(R.string.pos_due_date_7d),
                                    today.plusDays(15).toString() to stringResource(R.string.pos_due_date_15d),
                                    today.plusDays(30).toString() to stringResource(R.string.pos_due_date_30d),
                                )
                                LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                    items(quickOffsets) { (iso, label) ->
                                        FilterChip(
                                            selected = state.dueDateText.trim() == iso,
                                            enabled = !state.isSubmittingCheckout,
                                            shape = MuhaasibShapeTokens.Pill,
                                            onClick = { onDueDateChanged(iso) },
                                            label = { Text(label, maxLines = 1, softWrap = false) },
                                        )
                                    }
                                }
                                OutlinedTextField(
                                    value = state.dueDateText,
                                    onValueChange = onDueDateChanged,
                                    enabled = !state.isSubmittingCheckout,
                                    label = { Text(stringResource(R.string.pos_due_date_label)) },
                                    singleLine = true,
                                    shape = MaterialTheme.shapes.medium,
                                    modifier = Modifier.fillMaxWidth(),
                                )
                            }

                            if (!state.isOnline) {
                                Text(
                                    text = stringResource(R.string.pos_offline_mode_notice),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.secondary,
                                )
                            }
                            if (!state.queueWarningMessage.isNullOrBlank()) {
                                Text(
                                    text = state.queueWarningMessage,
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.tertiary,
                                )
                            }
                        }
                    }

                    // Compact summary keeping retained customer and payment mode visible while collapsed
                    if (!billDetailsExpanded) {
                        val activeModeLabel = paymentModes.firstOrNull { it.first == state.paymentMode }?.second
                            ?: state.paymentMode
                        val modeTone = when (state.paymentMode) {
                            "Credit" -> StatusTone.WARNING
                            "Cash" -> StatusTone.SUCCESS
                            else -> StatusTone.PRIMARY
                        }
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(MaterialTheme.shapes.small)
                                .clickable(
                                    enabled = !state.isSubmittingCheckout && !state.isCreatingCustomer,
                                    role = Role.Button,
                                ) { showCustomerPicker = true }
                                .padding(vertical = 2.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Default.Person,
                                contentDescription = null,
                                tint = MaterialTheme.colorScheme.onSurfaceVariant,
                                modifier = Modifier.size(16.dp),
                            )
                            Text(
                                text = state.selectedCustomer?.name ?: stringResource(R.string.pos_customer_walkin),
                                style = MaterialTheme.typography.labelMedium,
                                color = MaterialTheme.colorScheme.onSurface,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                                modifier = Modifier.weight(1f),
                            )
                            StatusPill(
                                text = activeModeLabel,
                                tone = modeTone,
                                showDot = state.paymentMode == "Credit",
                            )
                        }
                    }

                    // Always-reachable checkout action bar
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column {
                            val discountSuffix = if (state.discount > BigDecimal.ZERO) {
                                " · −${Formatters.currency(state.discount)}"
                            } else {
                                ""
                            }
                            Text(
                                text = stringResource(R.string.pos_cart_subtotal, Formatters.currency(state.subtotal)) + discountSuffix,
                                style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                maxLines = 1,
                            )
                            AnimatedContent(
                                targetState = state.estimatedNetTotal,
                                transitionSpec = {
                                    fadeIn(MuhaasibMotion.calmEffects()) togetherWith fadeOut(MuhaasibMotion.calmEffects())
                                },
                                label = "pos_total_anim",
                            ) { net ->
                                CurrencyText(
                                    amount = net,
                                    style = MaterialTheme.typography.titleLarge,
                                )
                            }
                        }
                        Spacer(Modifier.width(10.dp))
                        Button(
                            onClick = {
                                haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                                onSubmitCheckout()
                            },
                            enabled = canBillOnBranch && !state.isSubmittingCheckout && !state.isCreatingCustomer,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .weight(1f)
                                .heightIn(min = 50.dp),
                        ) {
                            Text(
                                text = if (state.isOnline) {
                                    stringResource(R.string.pos_complete_sale, Formatters.currency(state.estimatedNetTotal))
                                } else {
                                    stringResource(R.string.pos_save_offline_sale, Formatters.currency(state.estimatedNetTotal))
                                },
                                maxLines = 1,
                                softWrap = false,
                                overflow = TextOverflow.Ellipsis,
                                style = MaterialTheme.typography.labelLarge.withTabularNumerals(),
                            )
                        }
                    }
                }
            }
        }
    }
    }

    editingQtyLine?.let { target ->
        PosQuantityUnitDialog(
            line = target,
            onDismiss = { editingQtyLine = null },
            onConfirm = { rawQty, selectedUnit ->
                val error = onSetLineQtyAndUnit(target.lineKey, rawQty, selectedUnit)
                if (error == null) {
                    editingQtyLine = null
                }
                error
            },
        )
    }

    editingDiscountLine?.let { target ->
        PosLineDiscountDialog(
            line = target,
            onDismiss = { editingDiscountLine = null },
            onConfirm = { mode, text ->
                val error = onSetLineDiscount(target.lineKey, mode, text)
                if (error == null) {
                    editingDiscountLine = null
                }
                error
            },
        )
    }

    if (showScannerDialog) {
        BarcodeScannerDialog(
            onBarcodeDetected = { code ->
                showScannerDialog = false
                haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                onBarcodeScanned(code)
            },
            onDismiss = { showScannerDialog = false },
        )
    }

    if (state.pendingBarcodeMatches.isNotEmpty()) {
        PosBarcodeMatchesSheet(
            matches = state.pendingBarcodeMatches,
            onSelect = {
                haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                onSelectBarcodeMatch(it)
            },
            onDismiss = onDismissBarcodeMatches,
        )
    }

    if (showCustomerPicker) {
        PosCustomerPickerSheet(
            customers = state.customers,
            selectedCustomerId = state.selectedCustomer?.id,
            onSelect = onSelectCustomer,
            onAddNew = { showNewCustomerDialog = true },
            onDismiss = { showCustomerPicker = false },
        )
    }

    if (showNewCustomerDialog) {
        NewCustomerDialog(
            includeGstin = false,
            onDismiss = { showNewCustomerDialog = false },
            onSave = { name, phone, _ ->
                onCreateQuickCustomer(name, phone)
                showNewCustomerDialog = false
            },
        )
    }

    state.receipt?.let { receipt ->
        PosReceiptDialog(
            invoiceNumber = receipt.invoiceNumber.orEmpty(),
            grandTotal = receipt.grandTotal,
            amountPaid = receipt.amountPaid,
            balance = receipt.balance,
            onDismiss = onDismissReceipt,
        )
    }

    state.offlineReceiptInfo?.let { offlineReceipt ->
        PosOfflineReceiptDialog(
            offlineReceipt = offlineReceipt,
            onPrint = onPrintOfflineReceipt,
            onDismiss = onDismissOfflineReceipt,
        )
    }

    state.queueLimitPrompt?.let { limitPrompt ->
        PosQueueLimitDialog(
            limitPrompt = limitPrompt,
            onConfirm = onConfirmSaveWithOwnerReview,
            onDismiss = onDismissQueueLimitPrompt,
        )
    }
}

@Composable
private fun PosCatalogueItemCard(
    name: String,
    category: String,
    stockQty: BigDecimal,
    unit: String,
    price: BigDecimal?,
    mrp: BigDecimal? = null,
    exchangePrice: BigDecimal? = null,
    stockStatus: String? = null,
    inCartQty: BigDecimal? = null,
    enabled: Boolean,
    onClick: () -> Unit,
) {
    val derivedStatus = stockStatus ?: when {
        stockQty <= BigDecimal.ZERO -> "OutOfStock"
        stockQty <= BigDecimal("5") -> "LowStock"
        else -> "InStock"
    }
    val statusInfo = stockStatusPresentation(derivedStatus)
    val inCart = inCartQty != null && inCartQty > BigDecimal.ZERO
    val safeInCartQty = if (inCart) inCartQty else null

    Surface(
        shape = MaterialTheme.shapes.large,
        color = if (inCart) {
            MaterialTheme.colorScheme.primaryContainer.copy(alpha = 0.45f)
        } else {
            MaterialTheme.colorScheme.surfaceContainerLow
        },
        modifier = Modifier
            .fillMaxWidth()
            .clip(MaterialTheme.shapes.large)
            .clickable(enabled = enabled, role = Role.Button, onClick = onClick),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 14.dp, vertical = 12.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(4.dp),
            ) {
                Text(
                    text = name,
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    if (category.isNotBlank()) {
                        Text(
                            text = category,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f, fill = false),
                        )
                    }
                    StatusPill(
                        text = "${QuantityUtils.format(stockQty, unit)} · ${stringResource(statusInfo.labelRes)}",
                        tone = statusInfo.tone,
                    )
                }
            }
            Spacer(Modifier.width(10.dp))
            Column(
                horizontalAlignment = Alignment.End,
                verticalArrangement = Arrangement.spacedBy(4.dp),
            ) {
                CurrencyText(
                    amount = price,
                    style = MaterialTheme.typography.titleMedium,
                )
                if (mrp != null && mrp > BigDecimal.ZERO) {
                    Text(
                        text = stringResource(R.string.pos_mrp_badge, Formatters.currency(mrp)),
                        style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 1,
                    )
                }
                if (exchangePrice != null) {
                    Text(
                        text = stringResource(R.string.pos_exchange_price_label, Formatters.currency(exchangePrice)),
                        style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                        color = MaterialTheme.colorScheme.primary,
                        maxLines = 1,
                    )
                }
                if (safeInCartQty != null) {
                    StatusPill(
                        text = stringResource(R.string.pos_in_cart_badge, QuantityUtils.format(safeInCartQty, unit)),
                        tone = StatusTone.PRIMARY,
                    )
                }
            }
        }
    }
}

@Composable
private fun PosCartLineRow(
    line: PosCartLine,
    enabled: Boolean,
    onDecrease: () -> Unit,
    onIncrease: () -> Unit,
    onEditQty: () -> Unit,
    onToggleExchange: () -> Unit = {},
    onEditDiscount: () -> Unit = {},
) {
    val decDesc = stringResource(R.string.pos_decrease_qty_desc, line.displayName)
    val incDesc = stringResource(R.string.pos_increase_qty_desc, line.displayName)
    val editDesc = stringResource(R.string.pos_edit_qty_desc, line.displayName)

    Surface(
        shape = MaterialTheme.shapes.medium,
        color = MaterialTheme.colorScheme.surfaceContainerLowest,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(start = 12.dp, end = 4.dp, top = 6.dp, bottom = 4.dp),
            verticalArrangement = Arrangement.spacedBy(2.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = line.displayName,
                        style = MaterialTheme.typography.bodyMedium,
                        fontWeight = FontWeight.Medium,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    val unitPriceLabel = "${Formatters.currency(line.activeUnitPrice)}/${line.uom.baseUnit}"
                    val qtySummary = if (line.selectedUnit != line.uom.baseUnit) {
                        "${line.formattedEnteredQty} (${line.formattedBaseQty})"
                    } else {
                        line.formattedEnteredQty
                    }
                    Text(
                        text = "$unitPriceLabel × $qtySummary = ${Formatters.currency(line.lineTotal)}",
                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconButton(
                        onClick = onDecrease,
                        enabled = enabled,
                        modifier = Modifier.size(48.dp),
                    ) {
                        Icon(Icons.Default.Remove, contentDescription = decDesc)
                    }
                    Text(
                        text = line.formattedEnteredQty,
                        style = MaterialTheme.typography.titleSmall.withTabularNumerals(),
                        fontWeight = FontWeight.SemiBold,
                        modifier = Modifier
                            .clip(MaterialTheme.shapes.small)
                            .clickable(enabled = enabled, role = Role.Button, onClick = onEditQty)
                            .semantics { contentDescription = editDesc }
                            .padding(horizontal = 6.dp, vertical = 8.dp),
                    )
                    IconButton(
                        onClick = onIncrease,
                        enabled = enabled,
                        modifier = Modifier.size(48.dp),
                    ) {
                        Icon(Icons.Default.Add, contentDescription = incDesc)
                    }
                }
            }
            Row(
                modifier = Modifier.padding(end = 8.dp),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (line.exchangePrice != null) {
                    FilterChip(
                        selected = line.useExchangePrice,
                        enabled = enabled,
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = onToggleExchange,
                        label = {
                            Text(
                                text = stringResource(R.string.pos_with_exchange_chip),
                                style = MaterialTheme.typography.labelSmall,
                                maxLines = 1,
                            )
                        },
                    )
                }
                FilterChip(
                    selected = line.lineDiscountAmount > BigDecimal.ZERO,
                    enabled = enabled,
                    shape = MuhaasibShapeTokens.Pill,
                    onClick = onEditDiscount,
                    label = {
                        Text(
                            text = if (line.lineDiscountAmount > BigDecimal.ZERO) {
                                val applied = if (line.discountMode == DiscountInputMode.PERCENT) {
                                    "${line.discountText.trim()}%"
                                } else {
                                    Formatters.currency(line.lineDiscountAmount)
                                }
                                stringResource(R.string.pos_line_discount_applied, applied)
                            } else {
                                stringResource(R.string.pos_line_discount_chip)
                            },
                            style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                            maxLines = 1,
                        )
                    },
                )
            }
        }
    }
}
