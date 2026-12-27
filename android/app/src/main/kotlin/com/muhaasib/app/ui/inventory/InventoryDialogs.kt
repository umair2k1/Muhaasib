package com.muhaasib.app.ui.inventory

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Print
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.CategoryDto
import com.muhaasib.app.api.generated.models.ProductDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.uom.QuantityUtils
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.repository.CategoryAttributeDataTypes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.BarcodeScannerDialog
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.localizedLocationTypeLabel
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals

@Composable
internal fun VariantBarcodesDialog(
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
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp)
            .imePadding(),
        title = { Text(stringResource(R.string.inventory_barcodes_title, state.product.name)) },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Barcodes")
                }

                if (state.variants.size > 1) {
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(state.variants, key = { it.id.orEmpty() }) { variant ->
                            val vid = variant.id.orEmpty()
                            FilterChip(
                                selected = vid == state.selectedVariantId,
                                onClick = { onSelectVariant(vid) },
                                shape = MuhaasibShapeTokens.Pill,
                                label = { Text(variant.name ?: variant.sku.orEmpty(), maxLines = 1) },
                            )
                        }
                    }
                }

                if (state.isLoading && state.barcodes.isEmpty()) {
                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(vertical = 12.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        MuhaasibLoadingIndicator(size = 28.dp)
                    }
                } else if (state.barcodes.isEmpty()) {
                    Text(
                        text = stringResource(R.string.inventory_barcodes_empty),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                } else {
                    LazyColumn(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(max = 200.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        items(state.barcodes, key = { it.id.orEmpty() }) { bc ->
                            val bcId = bc.id.orEmpty()
                            val bcText = bc.barcode.orEmpty()
                            Surface(
                                shape = MaterialTheme.shapes.medium,
                                color = MaterialTheme.colorScheme.surfaceContainer,
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(start = 12.dp, end = 4.dp, top = 6.dp, bottom = 6.dp),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(
                                            text = bcText,
                                            fontWeight = FontWeight.SemiBold,
                                            fontFamily = FontFamily.Monospace,
                                        )
                                        Text(
                                            text = "${bc.barcodeType.orEmpty()} · ${bc.format.orEmpty()}",
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        )
                                    }
                                    Row {
                                        IconButton(
                                            onClick = { onPrintLabel(bcId, bcText) },
                                            modifier = Modifier.size(48.dp),
                                        ) {
                                            Icon(
                                                Icons.Default.Print,
                                                contentDescription = stringResource(R.string.inventory_barcode_print_label),
                                            )
                                        }
                                        IconButton(
                                            onClick = { onDeleteBarcode(bcId) },
                                            modifier = Modifier.size(48.dp),
                                        ) {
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
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.weight(1f),
                    )
                    IconButton(
                        onClick = { showScanner = true },
                        enabled = !state.isLoading,
                        modifier = Modifier.size(48.dp),
                    ) {
                        Icon(
                            Icons.Default.QrCodeScanner,
                            contentDescription = stringResource(R.string.pos_scan_barcode),
                        )
                    }
                    Button(
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = {
                            onAddBarcode(newBarcodeText)
                            newBarcodeText = ""
                        },
                        enabled = !state.isLoading && newBarcodeText.isNotBlank() && state.selectedVariantId != null,
                    ) {
                        Text(stringResource(R.string.inventory_barcode_attach), maxLines = 1, softWrap = false)
                    }
                }

                OutlinedButton(
                    onClick = onGenerateInternal,
                    enabled = !state.isLoading && state.selectedVariantId != null,
                    shape = MuhaasibShapeTokens.Pill,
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
internal fun ProductEditorDialog(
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
        unitOfMeasure: String,
        allowDecimalQty: Boolean,
        secondaryUnitOfMeasure: String?,
        secondaryToBaseFactorText: String,
        clearSecondaryUnit: Boolean,
        mrpText: String,
        exchangePriceText: String,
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
    var unitOfMeasure by remember(editingProduct) {
        mutableStateOf(QuantityUtils.normalizeUnit(editingProduct?.unitOfMeasure))
    }
    var baseUnitMenuExpanded by remember { mutableStateOf(false) }
    var allowDecimalQty by remember(editingProduct) {
        mutableStateOf(editingProduct?.allowDecimalQty ?: false)
    }
    var secondaryUnit by remember(editingProduct) {
        mutableStateOf(QuantityUtils.tryNormalizeUnit(editingProduct?.secondaryUnitOfMeasure))
    }
    var secondaryUnitMenuExpanded by remember { mutableStateOf(false) }
    var secondaryFactorText by remember(editingProduct) {
        mutableStateOf(editingProduct?.secondaryToBaseFactor?.let { QuantityUtils.format(it) }.orEmpty())
    }
    var isSerialized by remember(editingProduct) { mutableStateOf(false) }
    var hadSecondaryUnit by remember(editingProduct) {
        mutableStateOf(!editingProduct?.secondaryUnitOfMeasure.isNullOrBlank())
    }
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
            editingProductDetail.unitOfMeasure?.let { unitOfMeasure = QuantityUtils.normalizeUnit(it) }
            val serialized = editingProductDetail.isSerialized == true
            isSerialized = serialized
            allowDecimalQty = if (serialized) false else (editingProductDetail.allowDecimalQty ?: allowDecimalQty)
            val detailSecondary = QuantityUtils.tryNormalizeUnit(editingProductDetail.secondaryUnitOfMeasure)
            secondaryUnit = detailSecondary
            hadSecondaryUnit = hadSecondaryUnit || detailSecondary != null
            secondaryFactorText = editingProductDetail.secondaryToBaseFactor?.let { QuantityUtils.format(it) }.orEmpty()
        }
    }

    val selectedCategoryDto = availableCategories.firstOrNull { it.id == selectedCategoryId }
    var hsnCode by remember(editingProduct) { mutableStateOf(editingProduct?.hsnCode.orEmpty()) }
    var isTaxable by remember(editingProduct) { mutableStateOf(editingProduct?.isTaxable ?: true) }
    var gstRate by remember(editingProduct) { mutableStateOf(editingProduct?.gstRate?.toPlainString() ?: "18") }
    var purchasePrice by remember(editingProduct) { mutableStateOf(editingProduct?.purchasePrice?.toPlainString().orEmpty()) }
    var sellPrice by remember(editingProduct) { mutableStateOf(editingProduct?.sellPrice?.toPlainString().orEmpty()) }
    var mrp by remember(editingProduct) { mutableStateOf(editingProduct?.mrp?.toPlainString().orEmpty()) }
    var exchangePrice by remember(editingProduct) { mutableStateOf(editingProduct?.exchangePrice?.toPlainString().orEmpty()) }
    var branchOverride by remember(editingProduct) { mutableStateOf("") }
    var description by remember(editingProduct) { mutableStateOf(editingProduct?.description.orEmpty()) }

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 520.dp)
            .imePadding(),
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
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Product Editor")
                }
                if (isLoadingDetail) {
                    Box(modifier = Modifier.fillMaxWidth(), contentAlignment = Alignment.Center) {
                        MuhaasibLoadingIndicator(size = 28.dp)
                    }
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
                    shape = MaterialTheme.shapes.medium,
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
                                    Icon(
                                        Icons.Default.ArrowDropDown,
                                        contentDescription = stringResource(
                                            R.string.action_show_options_format,
                                            stringResource(R.string.inventory_field_category),
                                        ),
                                    )
                                }
                            }
                        } else {
                            null
                        },
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    DropdownMenu(
                        expanded = categoryMenuExpanded,
                        onDismissRequest = { categoryMenuExpanded = false },
                    ) {
                        DropdownMenuItem(
                            text = { Text(stringResource(R.string.inventory_category_none)) },
                            onClick = {
                                categoryMenuExpanded = false
                                category = ""
                                selectedCategoryId = null
                            },
                        )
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
                        color = MaterialTheme.colorScheme.primary,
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
                                            Icon(
                                                Icons.Default.ArrowDropDown,
                                                contentDescription = stringResource(
                                                    R.string.action_show_options_format,
                                                    attr.name.orEmpty(),
                                                ),
                                            )
                                        }
                                    },
                                    singleLine = true,
                                    shape = MaterialTheme.shapes.medium,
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
                                } else {
                                    null
                                },
                                keyboardOptions = if (attr.dataType == CategoryAttributeDataTypes.NUMBER) {
                                    KeyboardOptions(keyboardType = KeyboardType.Decimal)
                                } else {
                                    KeyboardOptions.Default
                                },
                                singleLine = true,
                                shape = MaterialTheme.shapes.medium,
                                modifier = Modifier.fillMaxWidth(),
                            )
                        }
                    }
                }
                OutlinedTextField(
                    value = hsnCode,
                    onValueChange = { hsnCode = it },
                    label = { Text(stringResource(R.string.inventory_field_hsn)) },
                    textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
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
                        textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    OutlinedTextField(
                        value = purchasePrice,
                        onValueChange = { purchasePrice = it },
                        label = { Text(stringResource(R.string.inventory_field_purchase_price)) },
                        textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = sellPrice,
                        onValueChange = { sellPrice = it },
                        label = { Text(stringResource(R.string.inventory_field_sell_price)) },
                        textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.weight(1f),
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    OutlinedTextField(
                        value = mrp,
                        onValueChange = { mrp = it },
                        label = { Text(stringResource(R.string.inventory_field_mrp)) },
                        textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = exchangePrice,
                        onValueChange = { exchangePrice = it },
                        label = { Text(stringResource(R.string.inventory_field_exchange_price)) },
                        textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.weight(1f),
                    )
                }
                if (activeBranchName != null) {
                    OutlinedTextField(
                        value = branchOverride,
                        onValueChange = { branchOverride = it },
                        label = { Text(stringResource(R.string.inventory_field_branch_override, activeBranchName)) },
                        textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                Text(
                    text = stringResource(R.string.inventory_uom_section),
                    style = MaterialTheme.typography.labelLarge,
                    color = MaterialTheme.colorScheme.primary,
                )
                Box(modifier = Modifier.fillMaxWidth()) {
                    OutlinedTextField(
                        value = unitOfMeasure,
                        onValueChange = {},
                        readOnly = true,
                        label = { Text(stringResource(R.string.inventory_field_base_unit)) },
                        trailingIcon = {
                            IconButton(onClick = { baseUnitMenuExpanded = true }) {
                                Icon(
                                    Icons.Default.ArrowDropDown,
                                    contentDescription = stringResource(
                                        R.string.action_show_options_format,
                                        stringResource(R.string.inventory_field_base_unit),
                                    ),
                                )
                            }
                        },
                        supportingText = QuantityUtils.metricCounterpart(unitOfMeasure)?.let { counterpart ->
                            {
                                Text(stringResource(R.string.inventory_uom_metric_hint, counterpart))
                            }
                        },
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    DropdownMenu(
                        expanded = baseUnitMenuExpanded,
                        onDismissRequest = { baseUnitMenuExpanded = false },
                    ) {
                        QuantityUtils.ALL_UNITS.forEach { unit ->
                            DropdownMenuItem(
                                text = { Text(unit) },
                                onClick = {
                                    baseUnitMenuExpanded = false
                                    unitOfMeasure = unit
                                    val sec = secondaryUnit
                                    if (sec == unit) {
                                        secondaryUnit = null
                                        secondaryFactorText = ""
                                    } else if (sec != null) {
                                        QuantityUtils.metricFactor(sec, unit)?.let { fixed ->
                                            secondaryFactorText = QuantityUtils.format(fixed)
                                        }
                                    }
                                },
                            )
                        }
                    }
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = stringResource(R.string.inventory_field_allow_decimal_qty),
                        modifier = Modifier
                            .weight(1f)
                            .padding(end = 8.dp),
                    )
                    Switch(
                        checked = !isSerialized && allowDecimalQty,
                        onCheckedChange = { allowDecimalQty = it },
                        enabled = !isSerialized,
                    )
                }
                if (isSerialized) {
                    Text(
                        text = stringResource(R.string.inventory_uom_serialized_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                Box(modifier = Modifier.fillMaxWidth()) {
                    OutlinedTextField(
                        value = secondaryUnit ?: stringResource(R.string.inventory_uom_none),
                        onValueChange = {},
                        readOnly = true,
                        label = { Text(stringResource(R.string.inventory_field_secondary_unit)) },
                        trailingIcon = {
                            IconButton(onClick = { secondaryUnitMenuExpanded = true }) {
                                Icon(
                                    Icons.Default.ArrowDropDown,
                                    contentDescription = stringResource(
                                        R.string.action_show_options_format,
                                        stringResource(R.string.inventory_field_secondary_unit),
                                    ),
                                )
                            }
                        },
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    DropdownMenu(
                        expanded = secondaryUnitMenuExpanded,
                        onDismissRequest = { secondaryUnitMenuExpanded = false },
                    ) {
                        DropdownMenuItem(
                            text = { Text(stringResource(R.string.inventory_uom_none)) },
                            onClick = {
                                secondaryUnitMenuExpanded = false
                                secondaryUnit = null
                                secondaryFactorText = ""
                            },
                        )
                        QuantityUtils.ALL_UNITS.filter { it != unitOfMeasure }.forEach { unit ->
                            DropdownMenuItem(
                                text = { Text(unit) },
                                onClick = {
                                    secondaryUnitMenuExpanded = false
                                    secondaryUnit = unit
                                    val fixedMetric = QuantityUtils.metricFactor(unit, unitOfMeasure)
                                    secondaryFactorText = if (fixedMetric != null) {
                                        QuantityUtils.format(fixedMetric)
                                    } else {
                                        ""
                                    }
                                },
                            )
                        }
                    }
                }
                secondaryUnit?.let { secUnit ->
                    val fixedMetric = QuantityUtils.metricFactor(secUnit, unitOfMeasure)
                    val parsedPreviewFactor = QuantityUtils.parseDecimal(secondaryFactorText)
                    OutlinedTextField(
                        value = secondaryFactorText,
                        onValueChange = { if (fixedMetric == null) secondaryFactorText = it },
                        readOnly = fixedMetric != null,
                        label = {
                            Text(stringResource(R.string.inventory_field_secondary_factor, secUnit, unitOfMeasure))
                        },
                        supportingText = parsedPreviewFactor?.let { factor ->
                            {
                                Text(
                                    stringResource(
                                        R.string.inventory_uom_factor_preview,
                                        secUnit,
                                        QuantityUtils.format(factor),
                                        unitOfMeasure,
                                    ),
                                )
                            }
                        },
                        textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                OutlinedTextField(
                    value = description,
                    onValueChange = { description = it },
                    label = { Text(stringResource(R.string.inventory_field_description)) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                shape = MuhaasibShapeTokens.Pill,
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
                        } else {
                            null
                        },
                        unitOfMeasure,
                        !isSerialized && allowDecimalQty,
                        secondaryUnit,
                        if (secondaryUnit != null) secondaryFactorText else "",
                        editingProduct != null && secondaryUnit == null && hadSecondaryUnit,
                        mrp,
                        exchangePrice,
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
internal fun StockInDialog(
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
            .widthIn(max = 520.dp)
            .imePadding(),
        title = { Text(stringResource(R.string.inventory_stock_in)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Stock In")
                }

                Box(modifier = Modifier.fillMaxWidth()) {
                    OutlinedTextField(
                        value = selectedBranch?.let { "${it.name} (${localizedLocationTypeLabel(it.locationType)})" }.orEmpty(),
                        onValueChange = {},
                        readOnly = true,
                        label = { Text(stringResource(R.string.inventory_stock_in_branch)) },
                        trailingIcon = {
                            IconButton(onClick = { branchExpanded = true }) {
                                Icon(
                                    Icons.Default.ArrowDropDown,
                                    contentDescription = stringResource(
                                        R.string.action_show_options_format,
                                        stringResource(R.string.inventory_stock_in_branch),
                                    ),
                                )
                            }
                        },
                        shape = MaterialTheme.shapes.medium,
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
                                Icon(
                                    Icons.Default.ArrowDropDown,
                                    contentDescription = stringResource(
                                        R.string.action_show_options_format,
                                        stringResource(R.string.inventory_stock_in_product),
                                    ),
                                )
                            }
                        },
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    DropdownMenu(
                        expanded = productExpanded,
                        onDismissRequest = { productExpanded = false },
                    ) {
                        products.forEach { product ->
                            val categoryLabel = product.category.ifBlank { stringResource(R.string.category_uncategorized) }
                            DropdownMenuItem(
                                text = { Text("${product.name} ($categoryLabel)") },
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

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    OutlinedTextField(
                        value = qty,
                        onValueChange = { qty = it },
                        label = { Text(stringResource(R.string.inventory_stock_in_qty)) },
                        suffix = selectedProduct?.unitOfMeasure?.takeIf { it.isNotBlank() }?.let { unit ->
                            { Text(unit) }
                        },
                        textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = unitCost,
                        onValueChange = { unitCost = it },
                        label = { Text(stringResource(R.string.inventory_stock_in_unit_cost)) },
                        textStyle = MaterialTheme.typography.bodyLarge.withTabularNumerals(),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.weight(1f),
                    )
                }
                OutlinedTextField(
                    value = supplierName,
                    onValueChange = { supplierName = it },
                    label = { Text(stringResource(R.string.inventory_stock_in_supplier)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = supplierPhone,
                    onValueChange = { supplierPhone = it },
                    label = { Text(stringResource(R.string.inventory_stock_in_supplier_phone)) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Phone),
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = supplierInvoiceNo,
                    onValueChange = { supplierInvoiceNo = it },
                    label = { Text(stringResource(R.string.inventory_stock_in_invoice)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                shape = MuhaasibShapeTokens.Pill,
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
