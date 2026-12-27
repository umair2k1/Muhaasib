package com.muhaasib.app.ui.inventory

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
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Inventory
import androidx.compose.material.icons.filled.QrCode2
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.PrimaryTabRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.CategoryDto
import com.muhaasib.app.core.uom.QuantityUtils
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CompactSyncRow
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.formatIsolatedSignedDelta
import com.muhaasib.app.ui.components.stockStatusPresentation
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.util.UUID

private enum class InventoryViewTab {
    STOCK,
    CATALOGUE,
    CATEGORIES,
}

@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
fun InventoryScreen(
    state: InventoryUiState,
    onSearchQueryChanged: (String) -> Unit,
    onCategorySelected: (String?) -> Unit,
    onSync: () -> Unit,
    onSaveProduct: (
        editingProductId: String?,
        name: String,
        category: String,
        hsnCode: String?,
        gstRateText: String,
        isTaxable: Boolean,
        purchasePriceText: String,
        sellPriceText: String,
        branchOverrideText: String,
        description: String?,
        categoryId: String?,
        attributeValues: Map<String, String>?,
        unitOfMeasure: String?,
        allowDecimalQty: Boolean?,
        secondaryUnitOfMeasure: String?,
        secondaryToBaseFactorText: String,
        clearSecondaryUnit: Boolean,
        mrpText: String,
        exchangePriceText: String,
    ) -> Unit = { _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _ -> },
    onOpenProductEditor: (ProductCacheEntity?) -> Unit = {},
    onCloseProductEditor: () -> Unit = {},
    onRecordStockIn: (
        branchId: String,
        productId: String,
        qtyText: String,
        unitCostText: String,
        supplierName: String?,
        supplierPhone: String?,
        supplierInvoiceNo: String?,
        idempotencyKey: String,
    ) -> Unit = { _, _, _, _, _, _, _, _ -> },
    onDismissActionError: () -> Unit = {},
    onDismissError: () -> Unit,
    onOpenBarcodeManager: (ProductCacheEntity) -> Unit = {},
    onSelectBarcodeVariant: (String) -> Unit = {},
    onAddVariantBarcode: (String) -> Unit = {},
    onGenerateInternalBarcode: () -> Unit = {},
    onDeleteVariantBarcode: (String) -> Unit = {},
    onPrintBarcodeLabel: (String, String) -> Unit = { _, _ -> },
    onCloseBarcodeManager: () -> Unit = {},
    onCategorySearchChanged: (String) -> Unit = {},
    onShowInactiveCategoriesChanged: (Boolean) -> Unit = {},
    onRefreshCategories: () -> Unit = {},
    onDismissCategoriesError: () -> Unit = {},
    onSaveCategory: (
        editingId: String?,
        name: String,
        description: String,
        isActive: Boolean,
        attributes: List<CategoryAttributeDraft>,
    ) -> Unit = { _, _, _, _, _ -> },
    onToggleCategoryActive: (CategoryDto) -> Unit = {},
    modifier: Modifier = Modifier,
) {
    var selectedTab by rememberSaveable { mutableStateOf(InventoryViewTab.STOCK) }
    var showProductDialog by remember { mutableStateOf(false) }
    var editingProduct by remember { mutableStateOf<ProductCacheEntity?>(null) }
    var showStockInDialog by remember { mutableStateOf(false) }
    var preselectedStockInProduct by remember { mutableStateOf<ProductCacheEntity?>(null) }
    var showCategoryDialog by remember { mutableStateOf(false) }
    var editingCategory by remember { mutableStateOf<CategoryDto?>(null) }
    var stockInDialogOpenSeq by remember { mutableIntStateOf(0) }

    LaunchedEffect(state.actionSuccessSeq) {
        if (state.actionSuccessSeq > 0L) {
            showProductDialog = false
            editingProduct = null
            onCloseProductEditor()
            showStockInDialog = false
            preselectedStockInProduct = null
        }
    }
    LaunchedEffect(state.categoryManagement.actionSuccessSeq) {
        if (state.categoryManagement.actionSuccessSeq > 0L) {
            showCategoryDialog = false
            editingCategory = null
        }
    }

    val addProductLabel = stringResource(R.string.inventory_add_product)
    val addCategoryLabel = stringResource(R.string.categories_add_button)
    val fabSpec = if (state.canManageInventory) {
        if (selectedTab == InventoryViewTab.CATEGORIES) {
            RootFabSpec(
                icon = Icons.Default.Add,
                contentDescription = addCategoryLabel,
                label = stringResource(R.string.inventory_add_category_short),
                onClick = {
                    editingCategory = null
                    onDismissActionError()
                    showCategoryDialog = true
                },
            )
        } else {
            RootFabSpec(
                icon = Icons.Default.Add,
                contentDescription = addProductLabel,
                onClick = {
                    editingProduct = null
                    onOpenProductEditor(null)
                    onDismissActionError()
                    showProductDialog = true
                },
            )
        }
    } else {
        null
    }

    ScreenFabContainer(
        modifier = modifier.fillMaxSize(),
        fabSpec = fabSpec,
    ) {
        Column(modifier = Modifier.fillMaxSize()) {
            PrimaryTabRow(
                selectedTabIndex = selectedTab.ordinal,
                containerColor = MaterialTheme.colorScheme.surface,
            ) {
                Tab(
                    selected = selectedTab == InventoryViewTab.STOCK,
                    onClick = { selectedTab = InventoryViewTab.STOCK },
                    text = {
                        Text(
                            text = stringResource(R.string.inventory_tab_stock, state.items.size),
                            maxLines = 1,
                            softWrap = false,
                            overflow = TextOverflow.Ellipsis,
                        )
                    },
                )
                Tab(
                    selected = selectedTab == InventoryViewTab.CATALOGUE,
                    onClick = { selectedTab = InventoryViewTab.CATALOGUE },
                    text = {
                        Text(
                            text = stringResource(R.string.inventory_tab_catalogue, state.products.size),
                            maxLines = 1,
                            softWrap = false,
                            overflow = TextOverflow.Ellipsis,
                        )
                    },
                )
                Tab(
                    selected = selectedTab == InventoryViewTab.CATEGORIES,
                    onClick = { selectedTab = InventoryViewTab.CATEGORIES },
                    text = {
                        Text(
                            text = stringResource(R.string.categories_tab_label, state.categoryManagement.categories.size),
                            maxLines = 1,
                            softWrap = false,
                            overflow = TextOverflow.Ellipsis,
                        )
                    },
                )
            }

            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 12.dp, vertical = 6.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                CompactSyncRow(
                    isOnline = state.isOnline,
                    isSyncing = state.isSyncing,
                    lastSyncedEpochMs = state.lastSyncedMs,
                    onRefresh = onSync,
                )

                if (state.provisionalMovementCount > 0) {
                    Surface(
                        shape = MaterialTheme.shapes.small,
                        color = MaterialTheme.colorScheme.secondaryContainer,
                        contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(
                            text = stringResource(R.string.inventory_provisional_warning),
                            style = MaterialTheme.typography.bodySmall,
                            modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp),
                        )
                    }
                }

                if (state.error != null) {
                    ApiErrorBanner(error = state.error, onDismiss = onDismissError, screenContext = "Inventory")
                }

                if (selectedTab != InventoryViewTab.CATEGORIES) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        OutlinedTextField(
                            value = state.searchQuery,
                            onValueChange = onSearchQueryChanged,
                            placeholder = {
                                Text(
                                    text = stringResource(R.string.inventory_search_hint),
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
                            modifier = Modifier.weight(1f),
                        )
                        if (state.canManagePurchases) {
                            FilledTonalButton(
                                onClick = {
                                    preselectedStockInProduct = state.products.firstOrNull()
                                    stockInDialogOpenSeq += 1
                                    onDismissActionError()
                                    showStockInDialog = true
                                },
                                enabled = state.products.isNotEmpty() && state.branches.isNotEmpty(),
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 50.dp),
                            ) {
                                Icon(Icons.Default.Inventory, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(6.dp))
                                Text(
                                    text = stringResource(R.string.inventory_stock_in),
                                    maxLines = 1,
                                    softWrap = false,
                                )
                            }
                        }
                    }

                    if (selectedTab == InventoryViewTab.STOCK && state.categories.isNotEmpty()) {
                        LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            item {
                                FilterChip(
                                    selected = state.selectedCategory == null,
                                    onClick = { onCategorySelected(null) },
                                    shape = MuhaasibShapeTokens.Pill,
                                    label = { Text(stringResource(R.string.inventory_all_categories), maxLines = 1) },
                                )
                            }
                            items(state.categories) { category ->
                                FilterChip(
                                    selected = state.selectedCategory == category,
                                    onClick = { onCategorySelected(category) },
                                    shape = MuhaasibShapeTokens.Pill,
                                    label = { Text(category, maxLines = 1, softWrap = false) },
                                )
                            }
                        }
                    }
                }
            }

            PullToRefreshBox(
                isRefreshing = if (selectedTab == InventoryViewTab.CATEGORIES) {
                    state.categoryManagement.isLoading
                } else {
                    state.isSyncing
                },
                onRefresh = {
                    if (selectedTab == InventoryViewTab.CATEGORIES) onRefreshCategories() else onSync()
                },
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f),
            ) {
                LazyColumn(
                    modifier = Modifier.fillMaxSize(),
                    contentPadding = PaddingValues(start = 12.dp, end = 12.dp, top = 4.dp, bottom = 88.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    when (selectedTab) {
                        InventoryViewTab.STOCK -> {
                            if (state.isSyncing && state.items.isEmpty()) {
                                item(key = "stock-skeleton") { SkeletonListPlaceholder(rowCount = 5) }
                            } else if (state.items.isEmpty()) {
                                item(key = "stock-empty") {
                                    EmptyState(
                                        illustrationRes = R.drawable.ic_empty_search,
                                        title = stringResource(R.string.inventory_empty_stock_title),
                                        message = stringResource(R.string.inventory_empty_stock_message),
                                        actionLabel = if (state.isOnline) stringResource(R.string.action_refresh) else null,
                                        onAction = if (state.isOnline) onSync else null,
                                    )
                                }
                            } else {
                                items(state.items, key = { "${it.branchId}_${it.productId}" }) { item ->
                                    val matchingProduct = state.products.firstOrNull { it.id == item.productId }
                                    val statusInfo = stockStatusPresentation(item.stockStatus)
                                    val qtyLabel = QuantityUtils.format(item.stockQty, item.unitOfMeasure)
                                    val pendingDelta = state.provisionalDeltaByBranchProduct[item.branchId to item.productId]
                                        ?: BigDecimal.ZERO

                                    Surface(
                                        shape = MaterialTheme.shapes.large,
                                        color = MaterialTheme.colorScheme.surfaceContainerLow,
                                        modifier = Modifier.fillMaxWidth(),
                                    ) {
                                        Column(
                                            modifier = Modifier
                                                .fillMaxWidth()
                                                .padding(horizontal = 14.dp, vertical = 12.dp),
                                            verticalArrangement = Arrangement.spacedBy(6.dp),
                                        ) {
                                            Row(
                                                modifier = Modifier.fillMaxWidth(),
                                                horizontalArrangement = Arrangement.SpaceBetween,
                                                verticalAlignment = Alignment.Top,
                                            ) {
                                                Column(
                                                    modifier = Modifier.weight(1f),
                                                    verticalArrangement = Arrangement.spacedBy(2.dp),
                                                ) {
                                                    Text(
                                                        text = item.productName,
                                                        style = MaterialTheme.typography.titleSmall,
                                                        fontWeight = FontWeight.SemiBold,
                                                        maxLines = 2,
                                                        overflow = TextOverflow.Ellipsis,
                                                    )
                                                    Text(
                                                        text = "${item.category.ifBlank { stringResource(R.string.category_uncategorized) }} · GST ${item.gstRate.toPlainString()}%",
                                                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                        maxLines = 1,
                                                        overflow = TextOverflow.Ellipsis,
                                                    )
                                                    val extraPrices = buildList {
                                                        item.mrp?.let { add(stringResource(R.string.pos_mrp_badge, Formatters.currency(it))) }
                                                        item.exchangePrice?.let { add(stringResource(R.string.pos_exchange_price_label, Formatters.currency(it))) }
                                                    }
                                                    if (extraPrices.isNotEmpty()) {
                                                        Text(
                                                            text = extraPrices.joinToString(" · "),
                                                            style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                            maxLines = 1,
                                                            overflow = TextOverflow.Ellipsis,
                                                        )
                                                    }
                                                }
                                                Spacer(Modifier.width(8.dp))
                                                CurrencyText(
                                                    amount = item.effectiveSellPrice,
                                                    style = MaterialTheme.typography.titleMedium,
                                                )
                                            }
                                            Row(
                                                modifier = Modifier.fillMaxWidth(),
                                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                                verticalAlignment = Alignment.CenterVertically,
                                            ) {
                                                FlowRow(
                                                    modifier = Modifier.weight(1f),
                                                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                                                    verticalArrangement = Arrangement.spacedBy(4.dp),
                                                ) {
                                                    StatusPill(
                                                        text = "$qtyLabel · ${stringResource(statusInfo.labelRes)}",
                                                        tone = statusInfo.tone,
                                                        showDot = true,
                                                    )
                                                    if (pendingDelta.compareTo(BigDecimal.ZERO) != 0) {
                                                        val estStock = item.stockQty.add(pendingDelta).max(BigDecimal.ZERO)
                                                        StatusPill(
                                                            text = formatIsolatedSignedDelta(pendingDelta) +
                                                                " → ${QuantityUtils.format(estStock, item.unitOfMeasure)}",
                                                            tone = StatusTone.INFO,
                                                        )
                                                    }
                                                }
                                                Row(verticalAlignment = Alignment.CenterVertically) {
                                                    if (state.canManagePurchases && matchingProduct != null) {
                                                        TextButton(
                                                            onClick = {
                                                                preselectedStockInProduct = matchingProduct
                                                                stockInDialogOpenSeq += 1
                                                                onDismissActionError()
                                                                showStockInDialog = true
                                                            },
                                                        ) {
                                                            Text(
                                                                text = stringResource(R.string.inventory_stock_in_short),
                                                                maxLines = 1,
                                                                softWrap = false,
                                                            )
                                                        }
                                                    }
                                                    if (state.canManageInventory && matchingProduct != null) {
                                                        IconButton(
                                                            onClick = {
                                                                editingProduct = matchingProduct
                                                                onOpenProductEditor(matchingProduct)
                                                                onDismissActionError()
                                                                showProductDialog = true
                                                            },
                                                            modifier = Modifier.size(48.dp),
                                                        ) {
                                                            Icon(
                                                                Icons.Default.Edit,
                                                                contentDescription = stringResource(R.string.inventory_edit_product),
                                                            )
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }

                        InventoryViewTab.CATALOGUE -> {
                            if (state.products.isEmpty()) {
                                item(key = "catalogue-empty") {
                                    EmptyState(
                                        illustrationRes = R.drawable.ic_empty_inbox,
                                        title = stringResource(R.string.inventory_empty_catalogue_title),
                                        message = stringResource(R.string.inventory_empty_catalogue_message),
                                        actionLabel = if (state.canManageInventory) addProductLabel else null,
                                        onAction = if (state.canManageInventory) {
                                            {
                                                editingProduct = null
                                                onOpenProductEditor(null)
                                                onDismissActionError()
                                                showProductDialog = true
                                            }
                                        } else {
                                            null
                                        },
                                    )
                                }
                            } else {
                                items(state.products, key = { it.id }) { product ->
                                    Surface(
                                        shape = MaterialTheme.shapes.large,
                                        color = MaterialTheme.colorScheme.surfaceContainerLow,
                                        modifier = Modifier.fillMaxWidth(),
                                    ) {
                                        Row(
                                            modifier = Modifier
                                                .fillMaxWidth()
                                                .padding(start = 14.dp, end = 6.dp, top = 12.dp, bottom = 12.dp),
                                            horizontalArrangement = Arrangement.SpaceBetween,
                                            verticalAlignment = Alignment.CenterVertically,
                                        ) {
                                            Column(
                                                modifier = Modifier.weight(1f),
                                                verticalArrangement = Arrangement.spacedBy(3.dp),
                                            ) {
                                                Text(
                                                    text = product.name,
                                                    style = MaterialTheme.typography.titleSmall,
                                                    fontWeight = FontWeight.SemiBold,
                                                    maxLines = 2,
                                                    overflow = TextOverflow.Ellipsis,
                                                )
                                                Text(
                                                    text = listOfNotNull(
                                                        product.category.ifBlank { stringResource(R.string.category_uncategorized) },
                                                        product.hsnCode?.takeIf { it.isNotBlank() }
                                                            ?.let { stringResource(R.string.inventory_hsn_prefix, it) },
                                                    ).joinToString(" · "),
                                                    style = MaterialTheme.typography.bodySmall,
                                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                    maxLines = 1,
                                                    overflow = TextOverflow.Ellipsis,
                                                )
                                                Text(
                                                    text = stringResource(
                                                        R.string.inventory_product_prices,
                                                        Formatters.currency(product.sellPrice),
                                                        Formatters.currency(product.purchasePrice),
                                                        if (product.isTaxable) {
                                                            "${product.gstRate.toPlainString()}%"
                                                        } else {
                                                            stringResource(R.string.inventory_tax_exempt)
                                                        },
                                                    ),
                                                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                )
                                                val extraPrices = buildList {
                                                    product.mrp?.let { add(stringResource(R.string.pos_mrp_badge, Formatters.currency(it))) }
                                                    product.exchangePrice?.let { add(stringResource(R.string.pos_exchange_price_label, Formatters.currency(it))) }
                                                }
                                                if (extraPrices.isNotEmpty()) {
                                                    Text(
                                                        text = extraPrices.joinToString(" · "),
                                                        style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                        maxLines = 1,
                                                        overflow = TextOverflow.Ellipsis,
                                                    )
                                                }
                                                val uomParts = buildList {
                                                    add(stringResource(R.string.inventory_unit_badge, product.unitOfMeasure))
                                                    if (product.allowDecimalQty) {
                                                        add(stringResource(R.string.inventory_decimals_allowed_short))
                                                    }
                                                    val secUnit = product.secondaryUnitOfMeasure
                                                    val secFactor = product.secondaryToBaseFactor
                                                    if (!secUnit.isNullOrBlank() && secFactor != null) {
                                                        add(
                                                            stringResource(
                                                                R.string.inventory_uom_factor_preview,
                                                                secUnit,
                                                                QuantityUtils.format(secFactor),
                                                                product.unitOfMeasure,
                                                            ),
                                                        )
                                                    }
                                                }
                                                Text(
                                                    text = uomParts.joinToString(" · "),
                                                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                    maxLines = 1,
                                                    overflow = TextOverflow.Ellipsis,
                                                )
                                            }
                                            Row(verticalAlignment = Alignment.CenterVertically) {
                                                if (state.canManagePurchases && state.branches.isNotEmpty()) {
                                                    TextButton(
                                                        onClick = {
                                                            preselectedStockInProduct = product
                                                            stockInDialogOpenSeq += 1
                                                            onDismissActionError()
                                                            showStockInDialog = true
                                                        },
                                                    ) {
                                                        Text(
                                                            text = stringResource(R.string.inventory_stock_in_short),
                                                            maxLines = 1,
                                                            softWrap = false,
                                                        )
                                                    }
                                                }
                                                if (state.canManageInventory) {
                                                    if (state.isOnline) {
                                                        IconButton(
                                                            onClick = { onOpenBarcodeManager(product) },
                                                            modifier = Modifier.size(48.dp),
                                                        ) {
                                                            Icon(
                                                                Icons.Default.QrCode2,
                                                                contentDescription = stringResource(R.string.inventory_manage_barcodes),
                                                            )
                                                        }
                                                    }
                                                    IconButton(
                                                        onClick = {
                                                            editingProduct = product
                                                            onOpenProductEditor(product)
                                                            onDismissActionError()
                                                            showProductDialog = true
                                                        },
                                                        modifier = Modifier.size(48.dp),
                                                    ) {
                                                        Icon(
                                                            Icons.Default.Edit,
                                                            contentDescription = stringResource(R.string.inventory_edit_product),
                                                        )
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }

                        InventoryViewTab.CATEGORIES -> {
                            val catMgmt = state.categoryManagement
                            if (catMgmt.error != null) {
                                item(key = "cat-error") {
                                    ApiErrorBanner(
                                        error = catMgmt.error,
                                        onDismiss = onDismissCategoriesError,
                                        actionLabel = stringResource(R.string.action_retry),
                                        onAction = onRefreshCategories,
                                        screenContext = "Product Categories",
                                    )
                                }
                            }
                            if (state.actionError != null && !showCategoryDialog && !showProductDialog && !showStockInDialog) {
                                item(key = "cat-action-error") {
                                    ApiErrorBanner(
                                        error = state.actionError,
                                        onDismiss = onDismissActionError,
                                        screenContext = "Product Categories",
                                    )
                                }
                            }
                            item(key = "cat-controls") {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    FilterChip(
                                        selected = catMgmt.showInactive,
                                        onClick = { onShowInactiveCategoriesChanged(!catMgmt.showInactive) },
                                        shape = MuhaasibShapeTokens.Pill,
                                        label = { Text(stringResource(R.string.categories_show_inactive), maxLines = 1) },
                                    )
                                    Spacer(Modifier.weight(1f))
                                    IconButton(
                                        onClick = onRefreshCategories,
                                        enabled = !catMgmt.isLoading,
                                        modifier = Modifier.size(48.dp),
                                    ) {
                                        Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_retry))
                                    }
                                }
                            }
                            item(key = "cat-search") {
                                OutlinedTextField(
                                    value = catMgmt.searchQuery,
                                    onValueChange = onCategorySearchChanged,
                                    placeholder = {
                                        Text(
                                            text = stringResource(R.string.categories_search_hint),
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                    },
                                    leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                                    trailingIcon = {
                                        if (catMgmt.searchQuery.isNotEmpty()) {
                                            IconButton(onClick = { onCategorySearchChanged("") }) {
                                                Icon(
                                                    imageVector = Icons.Default.Close,
                                                    contentDescription = stringResource(R.string.pos_clear_search_desc),
                                                )
                                            }
                                        }
                                    },
                                    singleLine = true,
                                    shape = MuhaasibShapeTokens.Pill,
                                    modifier = Modifier.fillMaxWidth(),
                                )
                            }
                            val filteredCats = catMgmt.filteredCategories
                            if (catMgmt.isLoading && filteredCats.isEmpty()) {
                                item(key = "cat-skeleton") { SkeletonListPlaceholder(rowCount = 4) }
                            } else if (filteredCats.isEmpty()) {
                                item(key = "cat-empty") {
                                    EmptyState(
                                        illustrationRes = R.drawable.ic_empty_inbox,
                                        title = stringResource(R.string.inventory_empty_categories_title),
                                        message = stringResource(R.string.inventory_empty_categories_message),
                                        actionLabel = if (state.canManageInventory) addCategoryLabel else null,
                                        onAction = if (state.canManageInventory) {
                                            {
                                                editingCategory = null
                                                onDismissActionError()
                                                showCategoryDialog = true
                                            }
                                        } else {
                                            null
                                        },
                                    )
                                }
                            } else {
                                items(filteredCats, key = { it.id ?: it.name.orEmpty() }) { cat ->
                                    ProductCategoryCard(
                                        category = cat,
                                        canManageInventory = state.canManageInventory,
                                        onEdit = {
                                            editingCategory = cat
                                            onDismissActionError()
                                            showCategoryDialog = true
                                        },
                                        onToggleActive = { onToggleCategoryActive(cat) },
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    if (showCategoryDialog) {
        CategoryEditorDialog(
            editingCategory = editingCategory,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = {
                showCategoryDialog = false
                editingCategory = null
            },
            onSave = onSaveCategory,
        )
    }

    if (showProductDialog) {
        ProductEditorDialog(
            editingProduct = editingProduct,
            editingProductDetail = state.categoryManagement.editingProductDetail,
            isLoadingDetail = state.categoryManagement.isEditingProductLoading,
            detailError = state.categoryManagement.editingProductDetailError,
            onRetryLoadDetail = { onOpenProductEditor(editingProduct) },
            availableCategories = state.categoryManagement.activeCategories,
            activeBranchName = state.activeBranch?.name,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = {
                showProductDialog = false
                editingProduct = null
                onCloseProductEditor()
            },
            onSave = { name, category, hsn, gst, taxable, purchase, sell, overridePrice, desc, catId, attrVals, uom, allowDecimal, secUnit, secFactor, clearSec, mrpText, exchangePriceText ->
                onSaveProduct(
                    editingProduct?.id,
                    name,
                    category,
                    hsn,
                    gst,
                    taxable,
                    purchase,
                    sell,
                    overridePrice,
                    desc,
                    catId,
                    attrVals,
                    uom,
                    allowDecimal,
                    secUnit,
                    secFactor,
                    clearSec,
                    mrpText,
                    exchangePriceText,
                )
            },
        )
    }

    if (showStockInDialog) {
        val idempotencyKey = remember(stockInDialogOpenSeq) { UUID.randomUUID().toString() }
        StockInDialog(
            branches = state.branches,
            initialBranch = state.activeBranch ?: state.branches.firstOrNull(),
            products = state.products,
            initialProduct = preselectedStockInProduct ?: state.products.firstOrNull(),
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = {
                showStockInDialog = false
                preselectedStockInProduct = null
            },
            onSubmit = { branchId, productId, qty, unitCost, supplierName, supplierPhone, invoiceNo ->
                onRecordStockIn(
                    branchId,
                    productId,
                    qty,
                    unitCost,
                    supplierName,
                    supplierPhone,
                    invoiceNo,
                    idempotencyKey,
                )
            },
        )
    }

    state.barcodeManager?.let { bcState ->
        VariantBarcodesDialog(
            state = bcState,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onSelectVariant = onSelectBarcodeVariant,
            onAddBarcode = onAddVariantBarcode,
            onGenerateInternal = onGenerateInternalBarcode,
            onDeleteBarcode = onDeleteVariantBarcode,
            onPrintLabel = onPrintBarcodeLabel,
            onDismiss = onCloseBarcodeManager,
        )
    }
}
