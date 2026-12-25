package com.muhaasib.app.ui.inventory

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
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
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Inventory
import androidx.compose.material.icons.filled.Print
import androidx.compose.material.icons.filled.QrCode2
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.CategoryDto
import com.muhaasib.app.api.generated.models.ProductDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.repository.CategoryAttributeDataTypes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.BarcodeScannerDialog
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.formatIsolatedSignedDelta
import com.muhaasib.app.ui.components.localizedLocationTypeLabel
import com.muhaasib.app.ui.components.StatusChip
import com.muhaasib.app.ui.components.SyncFreshnessBar
import java.util.UUID

private enum class InventoryViewTab {
    STOCK,
    CATALOGUE,
    CATEGORIES,
}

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
    ) -> Unit = { _, _, _, _, _, _, _, _, _, _, _, _ -> },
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
    var selectedTab by remember { mutableStateOf(InventoryViewTab.STOCK) }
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

    Column(
        modifier = modifier
            .fillMaxSize()
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        SyncFreshnessBar(
            isOnline = state.isOnline,
            isSyncing = state.isSyncing,
            lastSyncedEpochMs = state.lastSyncedMs,
            onRefresh = onSync,
        )

        if (state.canManageInventory || state.canManagePurchases) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (state.canManageInventory) {
                    Button(
                        onClick = {
                            editingProduct = null
                            onOpenProductEditor(null)
                            onDismissActionError()
                            showProductDialog = true
                        },
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Default.Add, contentDescription = null)
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.inventory_add_product))
                    }
                }
                if (state.canManagePurchases) {
                    OutlinedButton(
                        onClick = {
                            preselectedStockInProduct = state.products.firstOrNull()
                            stockInDialogOpenSeq += 1
                            onDismissActionError()
                            showStockInDialog = true
                        },
                        enabled = state.products.isNotEmpty() && state.branches.isNotEmpty(),
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Default.Inventory, contentDescription = null)
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.inventory_stock_in))
                    }
                }
            }
        }

        Card(
            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
            modifier = Modifier.fillMaxWidth(),
        ) {
            Text(
                text = stringResource(R.string.inventory_provisional_warning),
                modifier = Modifier.padding(10.dp),
                style = MaterialTheme.typography.bodySmall,
            )
        }

        if (state.error != null) {
            ApiErrorBanner(error = state.error, onDismiss = onDismissError)
        }

        LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            item {
                FilterChip(
                    selected = selectedTab == InventoryViewTab.STOCK,
                    onClick = { selectedTab = InventoryViewTab.STOCK },
                    label = { Text(stringResource(R.string.inventory_tab_stock, state.items.size)) },
                )
            }
            item {
                FilterChip(
                    selected = selectedTab == InventoryViewTab.CATALOGUE,
                    onClick = { selectedTab = InventoryViewTab.CATALOGUE },
                    label = { Text(stringResource(R.string.inventory_tab_catalogue, state.products.size)) },
                )
            }
            item {
                FilterChip(
                    selected = selectedTab == InventoryViewTab.CATEGORIES,
                    onClick = { selectedTab = InventoryViewTab.CATEGORIES },
                    label = { Text(stringResource(R.string.categories_tab_label, state.categoryManagement.categories.size)) },
                )
            }
        }

        if (selectedTab != InventoryViewTab.CATEGORIES) {
            OutlinedTextField(
                value = state.searchQuery,
                onValueChange = onSearchQueryChanged,
                placeholder = { Text(stringResource(R.string.inventory_search_hint)) },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                singleLine = true,
                modifier = Modifier.fillMaxWidth(),
            )
        }

        if (selectedTab == InventoryViewTab.STOCK) {
            LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                item {
                    FilterChip(
                        selected = state.selectedCategory == null,
                        onClick = { onCategorySelected(null) },
                        label = { Text(stringResource(R.string.inventory_all_categories)) },
                    )
                }
                items(state.categories) { category ->
                    FilterChip(
                        selected = state.selectedCategory == category,
                        onClick = { onCategorySelected(category) },
                        label = { Text(category) },
                    )
                }
            }
        }

        LazyColumn(
            modifier = Modifier.weight(1f),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            if (selectedTab == InventoryViewTab.STOCK) {
                if (state.items.isEmpty()) {
                    item {
                        Text(stringResource(R.string.inventory_none_found), style = MaterialTheme.typography.bodyMedium)
                    }
                } else {
                    items(state.items, key = { "${it.branchId}_${it.productId}" }) { item ->
                        val matchingProduct = state.products.firstOrNull { it.id == item.productId }
                        Card(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(12.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(item.productName, fontWeight = FontWeight.SemiBold)
                                    Text(item.category, style = MaterialTheme.typography.bodySmall)
                                    val qtyLabel = com.muhaasib.app.core.uom.QuantityUtils.format(
                                        item.stockQty,
                                        item.unitOfMeasure,
                                    )
                                    Text(
                                        text = stringResource(
                                            R.string.inventory_qty_price,
                                            qtyLabel,
                                            Formatters.currency(item.effectiveSellPrice),
                                            item.gstRate.toPlainString(),
                                        ),
                                        style = MaterialTheme.typography.bodySmall,
                                    )
                                    val pendingDelta = state.provisionalDeltaByBranchProduct[item.branchId to item.productId]
                                        ?: java.math.BigDecimal.ZERO
                                    if (pendingDelta.compareTo(java.math.BigDecimal.ZERO) != 0) {
                                        val estStock = item.stockQty.add(pendingDelta).max(java.math.BigDecimal.ZERO)
                                        val deltaText = formatIsolatedSignedDelta(pendingDelta)
                                        val estLabel = com.muhaasib.app.core.uom.QuantityUtils.format(estStock, item.unitOfMeasure)
                                        Text(
                                            text = stringResource(R.string.inventory_provisional_delta, deltaText, estLabel),
                                            style = MaterialTheme.typography.labelSmall,
                                            color = MaterialTheme.colorScheme.tertiary,
                                        )
                                    }
                                }
                                Column(horizontalAlignment = Alignment.End, verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                    StatusChip(text = item.stockStatus)
                                    Row {
                                        if (state.canManagePurchases && matchingProduct != null) {
                                            TextButton(
                                                onClick = {
                                                    preselectedStockInProduct = matchingProduct
                                                    stockInDialogOpenSeq += 1
                                                    onDismissActionError()
                                                    showStockInDialog = true
                                                },
                                            ) {
                                                Text(stringResource(R.string.inventory_stock_in_short))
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
                                            ) {
                                                Icon(Icons.Default.Edit, contentDescription = stringResource(R.string.inventory_edit_product))
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            } else if (selectedTab == InventoryViewTab.CATALOGUE) {
                if (state.products.isEmpty()) {
                    item {
                        Text(stringResource(R.string.inventory_no_products), style = MaterialTheme.typography.bodyMedium)
                    }
                } else {
                    items(state.products, key = { it.id }) { product ->
                        Card(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(12.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(product.name, fontWeight = FontWeight.SemiBold)
                                    Text(
                                        text = listOfNotNull(
                                            product.category,
                                            product.hsnCode?.takeIf { it.isNotBlank() }?.let { stringResource(R.string.inventory_hsn_prefix, it) },
                                        ).joinToString(" • "),
                                        style = MaterialTheme.typography.bodySmall,
                                    )
                                    Text(
                                        text = stringResource(
                                            R.string.inventory_product_prices,
                                            Formatters.currency(product.sellPrice),
                                            Formatters.currency(product.purchasePrice),
                                            if (product.isTaxable) "${product.gstRate.toPlainString()}%" else stringResource(R.string.inventory_tax_exempt),
                                        ),
                                        style = MaterialTheme.typography.bodySmall,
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
                                            Text(stringResource(R.string.inventory_stock_in_short))
                                        }
                                    }
                                    if (state.canManageInventory) {
                                        if (state.isOnline) {
                                            IconButton(onClick = { onOpenBarcodeManager(product) }) {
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
                                        ) {
                                            Icon(Icons.Default.Edit, contentDescription = stringResource(R.string.inventory_edit_product))
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            } else {
                val catMgmt = state.categoryManagement
                if (catMgmt.error != null) {
                    item {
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
                    item {
                        ApiErrorBanner(
                            error = state.actionError,
                            onDismiss = onDismissActionError,
                            screenContext = "Product Categories",
                        )
                    }
                }
                item {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        FilterChip(
                            selected = catMgmt.showInactive,
                            onClick = { onShowInactiveCategoriesChanged(!catMgmt.showInactive) },
                            label = { Text(stringResource(R.string.categories_show_inactive)) },
                        )
                        Spacer(Modifier.weight(1f))
                        IconButton(onClick = onRefreshCategories, enabled = !catMgmt.isLoading) {
                            Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_retry))
                        }
                        if (state.canManageInventory) {
                            Button(
                                onClick = {
                                    editingCategory = null
                                    onDismissActionError()
                                    showCategoryDialog = true
                                },
                            ) {
                                Icon(Icons.Default.Add, contentDescription = null)
                                Spacer(Modifier.width(4.dp))
                                Text(stringResource(R.string.categories_add_button))
                            }
                        }
                    }
                }
                item {
                    OutlinedTextField(
                        value = catMgmt.searchQuery,
                        onValueChange = onCategorySearchChanged,
                        placeholder = { Text(stringResource(R.string.categories_search_hint)) },
                        leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                val filteredCats = catMgmt.filteredCategories
                if (catMgmt.isLoading && filteredCats.isEmpty()) {
                    item {
                        Box(modifier = Modifier.fillMaxWidth().padding(24.dp), contentAlignment = Alignment.Center) {
                            CircularProgressIndicator()
                        }
                    }
                } else if (filteredCats.isEmpty()) {
                    item {
                        Text(
                            text = stringResource(R.string.categories_empty),
                            style = MaterialTheme.typography.bodyMedium,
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
            onSave = { name, category, hsn, gst, taxable, purchase, sell, overridePrice, desc, catId, attrVals ->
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

    val bcState = state.barcodeManager
    if (bcState != null) {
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

@Composable
private fun VariantBarcodesDialog(
    state: BarcodeManagerState,
    error: ApiError?,
    onDismissError: () -> Unit,
    onSelectVariant: (String) -> Unit,
    onAddBarcode: (String) -> Unit,
    onGenerateInternal: () -> Unit,
    onDeleteBarcode: (String) -> Unit,
    onPrintLabel: (String, String) -> Unit,
    onDismiss: () -> Unit,
) {
    var newBarcodeText by remember { mutableStateOf("") }
    var showScanner by remember { mutableStateOf(false) }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.inventory_barcodes_title, state.product.name)) },
        text = {
            Column(
                modifier = Modifier.fillMaxWidth(),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError)
                }

                if (state.variants.size > 1) {
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(state.variants, key = { it.id.orEmpty() }) { variant ->
                            val vid = variant.id.orEmpty()
                            FilterChip(
                                selected = vid == state.selectedVariantId,
                                onClick = { onSelectVariant(vid) },
                                label = { Text(variant.name ?: variant.sku.orEmpty()) },
                            )
                        }
                    }
                }

                if (state.barcodes.isEmpty() && !state.isLoading) {
                    Text(
                        text = stringResource(R.string.inventory_barcodes_empty),
                        style = MaterialTheme.typography.bodySmall,
                    )
                } else {
                    LazyColumn(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(max = 180.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        items(state.barcodes, key = { it.id.orEmpty() }) { bc ->
                            val bcId = bc.id.orEmpty()
                            val bcText = bc.barcode.orEmpty()
                            Card(modifier = Modifier.fillMaxWidth()) {
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(horizontal = 10.dp, vertical = 6.dp),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(bcText, fontWeight = FontWeight.SemiBold)
                                        Text(
                                            text = "${bc.barcodeType.orEmpty()} • ${bc.format.orEmpty()}",
                                            style = MaterialTheme.typography.bodySmall,
                                        )
                                    }
                                    Row {
                                        IconButton(onClick = { onPrintLabel(bcId, bcText) }) {
                                            Icon(
                                                Icons.Default.Print,
                                                contentDescription = stringResource(R.string.inventory_barcode_print_label),
                                            )
                                        }
                                        IconButton(onClick = { onDeleteBarcode(bcId) }) {
                                            Icon(
                                                Icons.Default.Delete,
                                                contentDescription = stringResource(R.string.inventory_barcode_delete),
                                            )
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    OutlinedTextField(
                        value = newBarcodeText,
                        onValueChange = { newBarcodeText = it },
                        label = { Text(stringResource(R.string.barcode_manual_entry_label)) },
                        singleLine = true,
                        modifier = Modifier.weight(1f),
                    )
                    IconButton(onClick = { showScanner = true }, enabled = !state.isLoading) {
                        Icon(Icons.Default.QrCodeScanner, contentDescription = stringResource(R.string.pos_scan_barcode))
                    }
                    Button(
                        onClick = {
                            onAddBarcode(newBarcodeText)
                            newBarcodeText = ""
                        },
                        enabled = !state.isLoading && newBarcodeText.isNotBlank() && state.selectedVariantId != null,
                    ) {
                        Text(stringResource(R.string.inventory_barcode_attach))
                    }
                }

                OutlinedButton(
                    onClick = onGenerateInternal,
                    enabled = !state.isLoading && state.selectedVariantId != null,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(stringResource(R.string.inventory_barcode_generate_internal))
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) {
                Text(stringResource(R.string.common_cancel))
            }
        },
    )

    if (showScanner) {
        BarcodeScannerDialog(
            onBarcodeDetected = { code ->
                showScanner = false
                onAddBarcode(code)
            },
            onDismiss = { showScanner = false },
        )
    }
}

@Composable
private fun ProductEditorDialog(
    editingProduct: ProductCacheEntity?,
    editingProductDetail: ProductDto?,
    isLoadingDetail: Boolean,
    detailError: ApiError?,
    onRetryLoadDetail: () -> Unit,
    availableCategories: List<CategoryDto>,
    activeBranchName: String?,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSave: (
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
    ) -> Unit,
) {
    var name by remember(editingProduct) { mutableStateOf(editingProduct?.name.orEmpty()) }
    var category by remember(editingProduct) { mutableStateOf(editingProduct?.category.orEmpty()) }
    var selectedCategoryId by remember(editingProduct) {
        mutableStateOf(
            availableCategories.firstOrNull {
                it.name.equals(editingProduct?.category, ignoreCase = true)
            }?.id,
        )
    }
    var categoryMenuExpanded by remember { mutableStateOf(false) }
    val attributeValues = remember(editingProduct) { mutableStateMapOf<String, String>() }
    var detailApplied by remember(editingProduct) { mutableStateOf(false) }

    LaunchedEffect(editingProductDetail) {
        if (!detailApplied && editingProductDetail != null && editingProductDetail.id == editingProduct?.id) {
            detailApplied = true
            editingProductDetail.categoryId
                ?.takeIf { id -> availableCategories.any { it.id == id } }
                ?.let { selectedCategoryId = it }
            editingProductDetail.attributeValues?.forEach { (k, v) ->
                attributeValues[k] = v
            }
        }
    }

    val selectedCategoryDto = availableCategories.firstOrNull { it.id == selectedCategoryId }
    var hsnCode by remember(editingProduct) { mutableStateOf(editingProduct?.hsnCode.orEmpty()) }
    var isTaxable by remember(editingProduct) { mutableStateOf(editingProduct?.isTaxable ?: true) }
    var gstRate by remember(editingProduct) { mutableStateOf(editingProduct?.gstRate?.toPlainString() ?: "18") }
    var purchasePrice by remember(editingProduct) { mutableStateOf(editingProduct?.purchasePrice?.toPlainString().orEmpty()) }
    var sellPrice by remember(editingProduct) { mutableStateOf(editingProduct?.sellPrice?.toPlainString().orEmpty()) }
    var branchOverride by remember(editingProduct) { mutableStateOf("") }
    var description by remember(editingProduct) { mutableStateOf(editingProduct?.description.orEmpty()) }

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp),
        title = {
            Text(
                stringResource(
                    if (editingProduct == null) R.string.inventory_add_product else R.string.inventory_edit_product,
                ),
            )
        },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError)
                }
                if (isLoadingDetail) {
                    CircularProgressIndicator()
                }
                if (detailError != null) {
                    ApiErrorBanner(
                        error = detailError,
                        actionLabel = stringResource(R.string.action_retry),
                        onAction = onRetryLoadDetail,
                        screenContext = "Product Details",
                    )
                }
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(stringResource(R.string.inventory_field_name)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                Box(modifier = Modifier.fillMaxWidth()) {
                    OutlinedTextField(
                        value = category,
                        onValueChange = {
                            category = it
                            selectedCategoryId = availableCategories.firstOrNull { cat ->
                                cat.name.equals(it.trim(), ignoreCase = true)
                            }?.id
                        },
                        label = { Text(stringResource(R.string.inventory_field_category)) },
                        trailingIcon = if (availableCategories.isNotEmpty()) {
                            {
                                IconButton(onClick = { categoryMenuExpanded = true }) {
                                    Icon(Icons.Default.ArrowDropDown, contentDescription = null)
                                }
                            }
                        } else null,
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    DropdownMenu(
                        expanded = categoryMenuExpanded,
                        onDismissRequest = { categoryMenuExpanded = false },
                    ) {
                        availableCategories.forEach { cat ->
                            DropdownMenuItem(
                                text = { Text(cat.name.orEmpty()) },
                                onClick = {
                                    categoryMenuExpanded = false
                                    category = cat.name.orEmpty()
                                    selectedCategoryId = cat.id
                                },
                            )
                        }
                    }
                }
                val categoryAttrs = selectedCategoryDto?.attributes.orEmpty()
                if (categoryAttrs.isNotEmpty()) {
                    Text(
                        text = stringResource(R.string.categories_attributes_header),
                        style = MaterialTheme.typography.labelLarge,
                        fontWeight = FontWeight.SemiBold,
                    )
                    categoryAttrs.forEach { attr ->
                        val attrKey = attr.key.orEmpty()
                        val reqMark = if (attr.isRequired == true) " *" else ""
                        val unitMark = attr.unit?.takeIf { it.isNotBlank() }?.let { " ($it)" }.orEmpty()
                        val labelText = "${attr.name.orEmpty()}$unitMark$reqMark"
                        val currentVal = attributeValues[attrKey].orEmpty()
                        if (attr.dataType == CategoryAttributeDataTypes.ENUM && !attr.allowedValues.isNullOrEmpty()) {
                            var enumExpanded by remember(attrKey) { mutableStateOf(false) }
                            Box(modifier = Modifier.fillMaxWidth()) {
                                OutlinedTextField(
                                    value = currentVal,
                                    onValueChange = {},
                                    readOnly = true,
                                    label = { Text(labelText) },
                                    trailingIcon = {
                                        IconButton(onClick = { enumExpanded = true }) {
                                            Icon(Icons.Default.ArrowDropDown, contentDescription = null)
                                        }
                                    },
                                    singleLine = true,
                                    modifier = Modifier.fillMaxWidth(),
                                )
                                DropdownMenu(
                                    expanded = enumExpanded,
                                    onDismissRequest = { enumExpanded = false },
                                ) {
                                    if (attr.isRequired != true) {
                                        DropdownMenuItem(
                                            text = { Text("—") },
                                            onClick = {
                                                enumExpanded = false
                                                attributeValues.remove(attrKey)
                                            },
                                        )
                                    }
                                    attr.allowedValues.forEach { option ->
                                        DropdownMenuItem(
                                            text = { Text(option) },
                                            onClick = {
                                                enumExpanded = false
                                                attributeValues[attrKey] = option
                                            },
                                        )
                                    }
                                }
                            }
                        } else {
                            OutlinedTextField(
                                value = currentVal,
                                onValueChange = { attributeValues[attrKey] = it },
                                label = { Text(labelText) },
                                placeholder = if (attr.dataType == CategoryAttributeDataTypes.DATE) {
                                    { Text("YYYY-MM-DD") }
                                } else null,
                                keyboardOptions = if (attr.dataType == CategoryAttributeDataTypes.NUMBER) {
                                    KeyboardOptions(keyboardType = KeyboardType.Decimal)
                                } else KeyboardOptions.Default,
                                singleLine = true,
                                modifier = Modifier.fillMaxWidth(),
                            )
                        }
                    }
                }
                OutlinedTextField(
                    value = hsnCode,
                    onValueChange = { hsnCode = it },
                    label = { Text(stringResource(R.string.inventory_field_hsn)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(stringResource(R.string.inventory_field_taxable))
                    Switch(checked = isTaxable, onCheckedChange = { isTaxable = it })
                }
                if (isTaxable) {
                    OutlinedTextField(
                        value = gstRate,
                        onValueChange = { gstRate = it },
                        label = { Text(stringResource(R.string.inventory_field_gst)) },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                OutlinedTextField(
                    value = purchasePrice,
                    onValueChange = { purchasePrice = it },
                    label = { Text(stringResource(R.string.inventory_field_purchase_price)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = sellPrice,
                    onValueChange = { sellPrice = it },
                    label = { Text(stringResource(R.string.inventory_field_sell_price)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (activeBranchName != null) {
                    OutlinedTextField(
                        value = branchOverride,
                        onValueChange = { branchOverride = it },
                        label = { Text(stringResource(R.string.inventory_field_branch_override, activeBranchName)) },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                OutlinedTextField(
                    value = description,
                    onValueChange = { description = it },
                    label = { Text(stringResource(R.string.inventory_field_description)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                onClick = {
                    onSave(
                        name,
                        category,
                        hsnCode.ifBlank { null },
                        gstRate,
                        isTaxable,
                        purchasePrice,
                        sellPrice,
                        branchOverride,
                        description.ifBlank { null },
                        if (editingProduct == null || detailApplied) selectedCategoryId else null,
                        if (selectedCategoryDto != null && (editingProduct == null || detailApplied)) {
                            selectedCategoryDto.attributes.orEmpty()
                                .mapNotNull { it.key }
                                .associateWith { key -> attributeValues[key].orEmpty() }
                        } else null,
                    )
                },
                enabled = !isSubmitting && !isLoadingDetail,
            ) {
                Text(stringResource(if (isSubmitting) R.string.action_saving else R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@Composable
private fun StockInDialog(
    branches: List<BranchEntity>,
    initialBranch: BranchEntity?,
    products: List<ProductCacheEntity>,
    initialProduct: ProductCacheEntity?,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (
        branchId: String,
        productId: String,
        qtyText: String,
        unitCostText: String,
        supplierName: String?,
        supplierPhone: String?,
        supplierInvoiceNo: String?,
    ) -> Unit,
) {
    var selectedBranch by remember(initialBranch) { mutableStateOf(initialBranch ?: branches.firstOrNull()) }
    var selectedProduct by remember(initialProduct) { mutableStateOf(initialProduct ?: products.firstOrNull()) }
    var branchExpanded by remember { mutableStateOf(false) }
    var productExpanded by remember { mutableStateOf(false) }
    var qty by remember { mutableStateOf("1") }
    var unitCost by remember(initialProduct) {
        mutableStateOf((initialProduct ?: products.firstOrNull())?.purchasePrice?.toPlainString().orEmpty())
    }
    var supplierName by remember { mutableStateOf("") }
    var supplierPhone by remember { mutableStateOf("") }
    var supplierInvoiceNo by remember { mutableStateOf("") }

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp),
        title = { Text(stringResource(R.string.inventory_stock_in)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError)
                }

                Box(modifier = Modifier.fillMaxWidth()) {
                    OutlinedTextField(
                        value = selectedBranch?.let { "${it.name} (${localizedLocationTypeLabel(it.locationType)})" }.orEmpty(),
                        onValueChange = {},
                        readOnly = true,
                        label = { Text(stringResource(R.string.inventory_stock_in_branch)) },
                        trailingIcon = {
                            IconButton(onClick = { branchExpanded = true }) {
                                Icon(Icons.Default.ArrowDropDown, contentDescription = null)
                            }
                        },
                        modifier = Modifier.fillMaxWidth(),
                    )
                    DropdownMenu(
                        expanded = branchExpanded,
                        onDismissRequest = { branchExpanded = false },
                    ) {
                        branches.forEach { branch ->
                            DropdownMenuItem(
                                text = { Text("${branch.name} (${localizedLocationTypeLabel(branch.locationType)})") },
                                onClick = {
                                    selectedBranch = branch
                                    branchExpanded = false
                                },
                            )
                        }
                    }
                }

                Box(modifier = Modifier.fillMaxWidth()) {
                    OutlinedTextField(
                        value = selectedProduct?.name.orEmpty(),
                        onValueChange = {},
                        readOnly = true,
                        label = { Text(stringResource(R.string.inventory_stock_in_product)) },
                        trailingIcon = {
                            IconButton(onClick = { productExpanded = true }) {
                                Icon(Icons.Default.ArrowDropDown, contentDescription = null)
                            }
                        },
                        modifier = Modifier.fillMaxWidth(),
                    )
                    DropdownMenu(
                        expanded = productExpanded,
                        onDismissRequest = { productExpanded = false },
                    ) {
                        products.forEach { product ->
                            DropdownMenuItem(
                                text = { Text("${product.name} (${product.category})") },
                                onClick = {
                                    selectedProduct = product
                                    if (unitCost.isBlank()) {
                                        unitCost = product.purchasePrice.toPlainString()
                                    }
                                    productExpanded = false
                                },
                            )
                        }
                    }
                }

                OutlinedTextField(
                    value = qty,
                    onValueChange = { qty = it },
                    label = { Text(stringResource(R.string.inventory_stock_in_qty)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = unitCost,
                    onValueChange = { unitCost = it },
                    label = { Text(stringResource(R.string.inventory_stock_in_unit_cost)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = supplierName,
                    onValueChange = { supplierName = it },
                    label = { Text(stringResource(R.string.inventory_stock_in_supplier)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = supplierPhone,
                    onValueChange = { supplierPhone = it },
                    label = { Text(stringResource(R.string.inventory_stock_in_supplier_phone)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Phone),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = supplierInvoiceNo,
                    onValueChange = { supplierInvoiceNo = it },
                    label = { Text(stringResource(R.string.inventory_stock_in_invoice)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                onClick = {
                    onSubmit(
                        selectedBranch?.id.orEmpty(),
                        selectedProduct?.id.orEmpty(),
                        qty,
                        unitCost,
                        supplierName.ifBlank { null },
                        supplierPhone.ifBlank { null },
                        supplierInvoiceNo.ifBlank { null },
                    )
                },
                enabled = !isSubmitting,
            ) {
                Text(stringResource(if (isSubmitting) R.string.action_saving else R.string.inventory_stock_in_submit))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}
