package com.muhaasib.app.ui.inventory

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.CategoryAttributeInput
import com.muhaasib.app.api.generated.models.CategoryDto
import com.muhaasib.app.api.generated.models.ProductBarcodeDto
import com.muhaasib.app.api.generated.models.ProductDto
import com.muhaasib.app.api.generated.models.ProductVariantDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.InventoryCacheEntity
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.local.ProvisionalInventoryMovementEntity
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CategoriesRepository
import com.muhaasib.app.data.repository.CategoryAttributeDataTypes
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import java.math.BigDecimal
import java.util.UUID
import javax.inject.Inject

data class BarcodeManagerState(
    val product: ProductCacheEntity,
    val variants: List<ProductVariantDto> = emptyList(),
    val selectedVariantId: String? = null,
    val barcodes: List<ProductBarcodeDto> = emptyList(),
    val isLoading: Boolean = false,
)

data class CategoryManagementState(
    val categories: List<CategoryDto> = emptyList(),
    val isLoading: Boolean = false,
    val searchQuery: String = "",
    val showInactive: Boolean = true,
    val error: ApiError? = null,
    val actionSuccessSeq: Long = 0L,
    val editingProductDetail: ProductDto? = null,
    val isEditingProductLoading: Boolean = false,
    val editingProductDetailError: ApiError? = null,
) {
    val activeCategories: List<CategoryDto> get() = categories.filter { it.isActive != false }
    val filteredCategories: List<CategoryDto>
        get() {
            val term = searchQuery.trim().lowercase()
            return categories.filter { cat ->
                (showInactive || cat.isActive != false) &&
                    (term.isEmpty() || cat.name.orEmpty().lowercase().contains(term) ||
                        cat.description.orEmpty().lowercase().contains(term))
            }
        }
}

data class InventoryUiState(
    val activeBranch: BranchEntity? = null,
    val branches: List<BranchEntity> = emptyList(),
    val isOnline: Boolean = true,
    val isSyncing: Boolean = false,
    val isSubmitting: Boolean = false,
    val canManageInventory: Boolean = false,
    val canManagePurchases: Boolean = false,
    val searchQuery: String = "",
    val selectedCategory: String? = null,
    val categories: List<String> = emptyList(),
    val items: List<InventoryCacheEntity> = emptyList(),
    val products: List<ProductCacheEntity> = emptyList(),
    val provisionalDeltaByBranchProduct: Map<Pair<String, String>, BigDecimal> = emptyMap(),
    val provisionalMovementCount: Int = 0,
    val lastSyncedMs: Long? = null,
    val actionSuccessSeq: Long = 0L,
    val actionError: ApiError? = null,
    val barcodeManager: BarcodeManagerState? = null,
    val categoryManagement: CategoryManagementState = CategoryManagementState(),
    val error: ApiError? = null,
)

@OptIn(ExperimentalCoroutinesApi::class)
@HiltViewModel
class InventoryViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val catalogueRepository: CatalogueAndInventoryRepository,
    private val outboxRepository: OutboxRepository,
    networkMonitor: NetworkMonitor,
    private val barcodeRepository: BarcodeRepository,
    private val categoriesRepository: CategoriesRepository,
) : ViewModel() {

    private val searchQuery = MutableStateFlow("")
    private val selectedCategory = MutableStateFlow<String?>(null)
    private val isSyncing = MutableStateFlow(false)
    private val isSubmitting = MutableStateFlow(false)
    private val actionSuccessSeq = MutableStateFlow(0L)
    private val actionError = MutableStateFlow<ApiError?>(null)
    private val barcodeManager = MutableStateFlow<BarcodeManagerState?>(null)
    private val categoryManagement = MutableStateFlow(CategoryManagementState())
    private val error = MutableStateFlow<ApiError?>(null)
    private var managerGeneration = 0L
    private var variantLoadGeneration = 0L
    private var categoriesRequestSeq = 0L
    private var productDetailRequestSeq = 0L

    private val _messages = MutableSharedFlow<String>(extraBufferCapacity = 8)
    val messages: SharedFlow<String> = _messages.asSharedFlow()

    private val _labelPdfEvents = MutableSharedFlow<Pair<String, ByteArray>>(extraBufferCapacity = 4)
    val labelPdfEvents: SharedFlow<Pair<String, ByteArray>> = _labelPdfEvents.asSharedFlow()

    private val activeBranchFlow = combine(
        authRepository.session,
        authRepository.observeBranches(),
    ) { session, branches ->
        AuthRepository.resolveDisplayedActiveBranch(session, branches)
    }

    private val permissionsFlow = authRepository.session.flatMapLatest { session ->
        val canManageInv = session != null && (session.isOwner || session.permissions.contains("inventory:manage"))
        val canManagePur = session != null && (session.isOwner || session.permissions.contains("purchases:manage"))
        flowOf(canManageInv to canManagePur)
    }

    private val itemsFlow = combine(activeBranchFlow, selectedCategory, searchQuery) { branch, cat, q ->
        Triple(branch, cat, q)
    }.flatMapLatest { (branch, cat, q) ->
        if (branch == null) flowOf(emptyList())
        else catalogueRepository.observeBranchInventory(branch.id, cat, q)
    }

    private val productsFlow = searchQuery.flatMapLatest { q ->
        catalogueRepository.observeProducts(q)
    }

    private val categoriesFlow = activeBranchFlow.flatMapLatest { branch ->
        if (branch == null) flowOf(emptyList())
        else catalogueRepository.observeBranchCategories(branch.id)
    }

    private val syncMetaFlow = activeBranchFlow.flatMapLatest { branch ->
        if (branch == null) flowOf(null)
        else catalogueRepository.observeInventorySync(branch.id)
    }

    private val provisionalFlow = activeBranchFlow.flatMapLatest { branch ->
        if (branch == null) flowOf(emptyList())
        else outboxRepository.observeProvisionalMovements(branch.id)
    }

    val uiState: StateFlow<InventoryUiState> = combine(
        activeBranchFlow,
        authRepository.observeBranches(),
        permissionsFlow,
        networkMonitor.isOnline,
        isSyncing,
        isSubmitting,
        searchQuery,
        selectedCategory,
        categoriesFlow,
        itemsFlow,
        productsFlow,
        syncMetaFlow,
        provisionalFlow,
        actionSuccessSeq,
        actionError,
        barcodeManager,
        categoryManagement,
        error,
    ) { values ->
        @Suppress("UNCHECKED_CAST")
        val branch = values[0] as BranchEntity?
        @Suppress("UNCHECKED_CAST")
        val branches = (values[1] as List<BranchEntity>).filter { it.isActive && it.holdsInventory }
        @Suppress("UNCHECKED_CAST")
        val perms = values[2] as Pair<Boolean, Boolean>
        val (canManageInv, canManagePur) = perms
        val online = values[3] as Boolean
        val syncing = values[4] as Boolean
        val submitting = values[5] as Boolean
        val query = values[6] as String
        val category = values[7] as String?
        @Suppress("UNCHECKED_CAST")
        val categories = values[8] as List<String>
        @Suppress("UNCHECKED_CAST")
        val items = values[9] as List<InventoryCacheEntity>
        @Suppress("UNCHECKED_CAST")
        val products = values[10] as List<ProductCacheEntity>
        val syncMeta = values[11] as com.muhaasib.app.data.local.SyncMetadataEntity?
        @Suppress("UNCHECKED_CAST")
        val provisional = values[12] as List<ProvisionalInventoryMovementEntity>
        val successSeq = values[13] as Long
        val actErr = values[14] as ApiError?
        val bcMgr = values[15] as BarcodeManagerState?
        val catMgmt = values[16] as CategoryManagementState
        val apiErr = values[17] as ApiError?

        val deltaByBranchProduct = provisional.groupBy { it.branchId to it.productId }
            .mapValues { (_, list) -> list.fold(BigDecimal.ZERO) { acc, m -> acc.add(m.qtyDelta) } }

        InventoryUiState(
            activeBranch = branch,
            branches = branches,
            isOnline = online,
            isSyncing = syncing,
            isSubmitting = submitting,
            canManageInventory = canManageInv,
            canManagePurchases = canManagePur,
            searchQuery = query,
            selectedCategory = category,
            categories = categories,
            items = items,
            products = products,
            provisionalDeltaByBranchProduct = deltaByBranchProduct,
            provisionalMovementCount = provisional.size,
            lastSyncedMs = syncMeta?.lastSyncedAtEpochMs,
            actionSuccessSeq = successSeq,
            actionError = actErr,
            barcodeManager = bcMgr,
            categoryManagement = catMgmt,
            error = apiErr,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), InventoryUiState())

    init {
        viewModelScope.launch {
            activeBranchFlow.collect { branch ->
                if (branch != null) {
                    syncBranch(branch.id)
                }
            }
        }
    }

    fun onSearchQueryChanged(query: String) {
        searchQuery.value = query
    }

    fun onCategorySelected(category: String?) {
        selectedCategory.value = category
    }

    fun sync() {
        val branchId = uiState.value.activeBranch?.id ?: return
        viewModelScope.launch { syncBranch(branchId) }
    }

    private suspend fun syncBranch(branchId: String) {
        isSyncing.value = true
        error.value = null
        val productsRes = catalogueRepository.syncProducts()
        val invRes = catalogueRepository.syncBranchInventory(branchId)
        refreshCategoriesInternal()
        isSyncing.value = false
        if (invRes is AppResult.Failure) {
            error.value = invRes.error
        } else if (productsRes is AppResult.Failure) {
            error.value = productsRes.error
        }
    }

    fun onCategorySearchQueryChanged(query: String) {
        categoryManagement.value = categoryManagement.value.copy(searchQuery = query)
    }

    fun onShowInactiveCategoriesChanged(showInactive: Boolean) {
        categoryManagement.value = categoryManagement.value.copy(showInactive = showInactive)
    }

    fun dismissCategoriesError() {
        categoryManagement.value = categoryManagement.value.copy(error = null)
    }

    fun refreshCategories() {
        viewModelScope.launch { refreshCategoriesInternal() }
    }

    private suspend fun refreshCategoriesInternal() {
        val reqSeq = ++categoriesRequestSeq
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        categoryManagement.value = categoryManagement.value.copy(isLoading = true, error = null)
        val res = categoriesRepository.listCategories(isActive = null, expectedGeneration = capturedGen)
        if (authRepository.sessionSnapshotWithGeneration().first != capturedGen || reqSeq != categoriesRequestSeq) {
            return
        }
        when (res) {
            is AppResult.Failure -> {
                categoryManagement.value = categoryManagement.value.copy(isLoading = false, error = res.error)
            }
            is AppResult.Success -> {
                categoryManagement.value = categoryManagement.value.copy(
                    isLoading = false,
                    categories = res.value,
                    error = null,
                )
            }
        }
    }

    fun loadProductDetailForEditor(productId: String?) {
        val reqSeq = ++productDetailRequestSeq
        if (productId == null) {
            categoryManagement.value = categoryManagement.value.copy(
                editingProductDetail = null,
                isEditingProductLoading = false,
                editingProductDetailError = null,
            )
            return
        }
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        categoryManagement.value = categoryManagement.value.copy(
            editingProductDetail = null,
            isEditingProductLoading = true,
            editingProductDetailError = null,
        )
        viewModelScope.launch {
            val res = catalogueRepository.getProductById(productId)
            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen || reqSeq != productDetailRequestSeq) {
                return@launch
            }
            categoryManagement.value = when (res) {
                is AppResult.Success -> categoryManagement.value.copy(
                    editingProductDetail = res.value,
                    isEditingProductLoading = false,
                    editingProductDetailError = null,
                )
                is AppResult.Failure -> categoryManagement.value.copy(
                    editingProductDetail = null,
                    isEditingProductLoading = false,
                    editingProductDetailError = res.error,
                )
            }
        }
    }

    fun clearProductDetailForEditor() {
        productDetailRequestSeq++
        categoryManagement.value = categoryManagement.value.copy(
            editingProductDetail = null,
            isEditingProductLoading = false,
            editingProductDetailError = null,
        )
    }

    fun saveCategory(
        editingId: String?,
        name: String,
        description: String,
        isActive: Boolean,
        attributes: List<CategoryAttributeDraft>,
    ) {
        if (!uiState.value.canManageInventory) {
            actionError.value = ApiError(
                code = "forbidden",
                message = "You do not have permission (inventory:manage) to manage categories.",
            )
            return
        }
        val trimmedName = name.trim()
        if (trimmedName.isEmpty() || trimmedName.length > 100) {
            actionError.value = ApiError(
                code = "validation_error",
                message = "Category name is required and must be 100 characters or fewer.",
            )
            return
        }
        val trimmedDesc = description.trim()
        if (trimmedDesc.length > 500) {
            actionError.value = ApiError(
                code = "validation_error",
                message = "Category description must be 500 characters or fewer.",
            )
            return
        }

        val mappedAttrs = mutableListOf<CategoryAttributeInput>()
        val seenKeys = mutableSetOf<String>()
        for ((idx, attr) in attributes.withIndex()) {
            val attrName = attr.name.trim()
            if (attrName.isEmpty() || attrName.length > 100) {
                actionError.value = ApiError(
                    code = "validation_error",
                    message = "Attribute #${idx + 1} name is required (max 100 characters).",
                )
                return
            }
            val attrKey = attr.key.trim().lowercase().ifEmpty { null }
            if (attrKey != null && (attrKey.length > 64 || !Regex("^[a-z0-9][a-z0-9_-]*$").matches(attrKey))) {
                actionError.value = ApiError(
                    code = "validation_error",
                    message = "Attribute '$attrName' key must start with a letter/digit and contain only lowercase letters, digits, '_' or '-'.",
                )
                return
            }
            val effectiveKey = attrKey ?: attrName.lowercase().replace(Regex("[^a-z0-9_-]+"), "_").trim('_').ifEmpty { "attr" }
            if (!seenKeys.add(effectiveKey)) {
                actionError.value = ApiError(
                    code = "validation_error",
                    message = "Duplicate attribute key '$effectiveKey'.",
                )
                return
            }
            val attrType = attr.dataType.trim().lowercase()
            if (attrType !in CategoryAttributeDataTypes.all) {
                actionError.value = ApiError(
                    code = "validation_error",
                    message = "Attribute '$attrName' has an invalid data type '$attrType'.",
                )
                return
            }
            val attrUnit = attr.unit.trim().ifEmpty { null }
            if (attrUnit != null && attrUnit.length > 30) {
                actionError.value = ApiError(
                    code = "validation_error",
                    message = "Attribute '$attrName' unit must be 30 characters or fewer.",
                )
                return
            }
            val allowed = if (attrType == CategoryAttributeDataTypes.ENUM) {
                val combined = LinkedHashMap<String, String>()
                (attr.allowedValues + listOfNotNull(attr.pendingAllowedValue.trim().takeIf { it.isNotEmpty() }))
                    .map { it.trim() }
                    .filter { it.isNotEmpty() }
                    .forEach { value ->
                        val k = value.lowercase()
                        if (k !in combined) combined[k] = value
                    }
                val parsed = combined.values.toList()
                if (parsed.isEmpty()) {
                    actionError.value = ApiError(
                        code = "validation_error",
                        message = "Enum attribute '$attrName' must define at least one allowed value.",
                    )
                    return
                }
                parsed
            } else {
                null
            }
            mappedAttrs.add(
                CategoryAttributeInput(
                    key = attrKey,
                    name = attrName,
                    dataType = attrType,
                    isRequired = attr.isRequired,
                    unit = attrUnit,
                    allowedValues = allowed,
                    sortOrder = idx,
                ),
            )
        }

        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        viewModelScope.launch {
            isSubmitting.value = true
            actionError.value = null
            val res = if (editingId == null) {
                categoriesRepository.createCategory(
                    name = trimmedName,
                    description = trimmedDesc.ifEmpty { null },
                    attributes = mappedAttrs,
                    expectedGeneration = capturedGen,
                )
            } else {
                categoriesRepository.updateCategory(
                    id = editingId,
                    name = trimmedName,
                    description = trimmedDesc,
                    isActive = isActive,
                    attributes = mappedAttrs,
                    expectedGeneration = capturedGen,
                )
            }
            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen) {
                isSubmitting.value = false
                return@launch
            }
            isSubmitting.value = false
            when (res) {
                is AppResult.Failure -> actionError.value = res.error
                is AppResult.Success<*> -> {
                    refreshCategoriesInternal()
                    if (editingId != null) {
                        catalogueRepository.syncProducts()
                    }
                    categoryManagement.value = categoryManagement.value.copy(
                        actionSuccessSeq = categoryManagement.value.actionSuccessSeq + 1L,
                    )
                    _messages.tryEmit(if (editingId == null) "Category created." else "Category updated.")
                }
            }
        }
    }

    fun toggleCategoryActive(category: CategoryDto) {
        val id = category.id ?: return
        if (!uiState.value.canManageInventory) {
            actionError.value = ApiError(
                code = "forbidden",
                message = "You do not have permission (inventory:manage) to update categories.",
            )
            return
        }
        val targetActive = !(category.isActive ?: true)
        val (capturedGen, _) = authRepository.sessionSnapshotWithGeneration()
        viewModelScope.launch {
            isSubmitting.value = true
            actionError.value = null
            val res = categoriesRepository.updateCategory(
                id = id,
                isActive = targetActive,
                expectedGeneration = capturedGen,
            )
            if (authRepository.sessionSnapshotWithGeneration().first != capturedGen) {
                isSubmitting.value = false
                return@launch
            }
            isSubmitting.value = false
            when (res) {
                is AppResult.Failure -> actionError.value = res.error
                is AppResult.Success -> {
                    refreshCategoriesInternal()
                    _messages.tryEmit(if (targetActive) "Category activated." else "Category deactivated.")
                }
            }
        }
    }

    fun saveProduct(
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
        categoryId: String? = null,
        attributeValues: Map<String, String>? = null,
        unitOfMeasure: String? = null,
        allowDecimalQty: Boolean? = null,
        secondaryUnitOfMeasure: String? = null,
        secondaryToBaseFactorText: String = "",
        clearSecondaryUnit: Boolean = false,
        mrpText: String = "",
        exchangePriceText: String = "",
    ) {
        if (!uiState.value.canManageInventory) {
            actionError.value = ApiError(
                code = "forbidden",
                message = "You do not have permission (inventory:manage) to create or edit products.",
            )
            return
        }
        val trimmedName = name.trim()
        val trimmedCategory = category.trim()
        if (trimmedName.isEmpty()) {
            actionError.value = ApiError(code = "validation_error", message = "Product name is required.")
            return
        }
        val sellPrice = sellPriceText.trim().toBigDecimalOrNull()
        val purchasePrice = purchasePriceText.trim().toBigDecimalOrNull()
        val gstRate = if (isTaxable) gstRateText.trim().toBigDecimalOrNull() else BigDecimal.ZERO
        if (sellPrice == null || sellPrice < BigDecimal.ZERO) {
            actionError.value = ApiError(code = "validation_error", message = "Enter a valid non-negative sell price.")
            return
        }
        if (purchasePrice == null || purchasePrice < BigDecimal.ZERO) {
            actionError.value = ApiError(code = "validation_error", message = "Enter a valid non-negative purchase price.")
            return
        }
        if (gstRate == null || gstRate < BigDecimal.ZERO) {
            actionError.value = ApiError(code = "validation_error", message = "Enter a valid non-negative GST rate.")
            return
        }
        val trimmedMrp = mrpText.trim()
        val mrp = if (trimmedMrp.isEmpty()) null else trimmedMrp.toBigDecimalOrNull()
        if (trimmedMrp.isNotEmpty() && (mrp == null || mrp < BigDecimal.ZERO || mrp.scale() > 2)) {
            actionError.value = ApiError(code = "invalid_mrp", message = "Enter a valid non-negative MRP (up to 2 decimals).")
            return
        }
        val trimmedExchangePrice = exchangePriceText.trim()
        val exchangePrice = if (trimmedExchangePrice.isEmpty()) null else trimmedExchangePrice.toBigDecimalOrNull()
        if (trimmedExchangePrice.isNotEmpty() && (exchangePrice == null || exchangePrice < BigDecimal.ZERO || exchangePrice.scale() > 2)) {
            actionError.value = ApiError(code = "invalid_exchange_price", message = "Enter a valid non-negative exchange price (up to 2 decimals).")
            return
        }
        val trimmedOverride = branchOverrideText.trim()
        val branchOverride = if (trimmedOverride.isEmpty()) null else trimmedOverride.toBigDecimalOrNull()
        if (trimmedOverride.isNotEmpty() && (branchOverride == null || branchOverride < BigDecimal.ZERO)) {
            actionError.value = ApiError(code = "validation_error", message = "Enter a valid non-negative branch sell price override.")
            return
        }

        val detailForProduct = categoryManagement.value.editingProductDetail
            ?.takeIf { editingProductId != null && it.id == editingProductId }
        val cachedForProduct = editingProductId?.let { id ->
            uiState.value.products.firstOrNull { it.id == id }
        }
        val normalizedBaseUnit = when {
            unitOfMeasure.isNullOrBlank() -> null
            else -> com.muhaasib.app.core.uom.QuantityUtils.tryNormalizeUnit(unitOfMeasure) ?: run {
                actionError.value = ApiError(
                    code = "invalid_unit_of_measure",
                    message = "Unsupported unit of measure '${unitOfMeasure.trim()}'.",
                )
                return
            }
        }
        val effectiveBaseUnit = normalizedBaseUnit
            ?: detailForProduct?.unitOfMeasure?.let { com.muhaasib.app.core.uom.QuantityUtils.tryNormalizeUnit(it) }
            ?: cachedForProduct?.unitOfMeasure?.let { com.muhaasib.app.core.uom.QuantityUtils.tryNormalizeUnit(it) }
            ?: com.muhaasib.app.core.uom.QuantityUtils.DEFAULT_UNIT
        val effectiveAllowDecimal = allowDecimalQty
            ?: detailForProduct?.allowDecimalQty
            ?: cachedForProduct?.allowDecimalQty
            ?: false
        if (detailForProduct?.isSerialized == true && effectiveAllowDecimal) {
            actionError.value = ApiError(
                code = "serialized_product_decimal_not_allowed",
                message = "Serialized products cannot allow decimal quantities.",
            )
            return
        }

        val trimmedSecondaryUnit = secondaryUnitOfMeasure?.trim().orEmpty()
        val trimmedFactor = secondaryToBaseFactorText.trim()
        var validatedSecondaryUnit: String? = null
        var validatedSecondaryFactor: BigDecimal? = null
        if (!clearSecondaryUnit && (trimmedSecondaryUnit.isNotEmpty() || trimmedFactor.isNotEmpty())) {
            if (trimmedSecondaryUnit.isEmpty() || trimmedFactor.isEmpty()) {
                actionError.value = ApiError(
                    code = "invalid_unit_conversion_factor",
                    message = "Both secondary unit and conversion factor must be specified together.",
                )
                return
            }
            val normalizedSecondary = com.muhaasib.app.core.uom.QuantityUtils.tryNormalizeUnit(trimmedSecondaryUnit)
            if (normalizedSecondary == null) {
                actionError.value = ApiError(
                    code = "invalid_unit_of_measure",
                    message = "Unsupported secondary unit of measure '$trimmedSecondaryUnit'.",
                )
                return
            }
            if (normalizedSecondary == effectiveBaseUnit) {
                actionError.value = ApiError(
                    code = "invalid_unit_of_measure",
                    message = "Secondary unit cannot be the same as the base unit.",
                )
                return
            }
            val parsedFactor = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(trimmedFactor)
            if (parsedFactor == null) {
                actionError.value = ApiError(
                    code = "invalid_unit_conversion_factor",
                    message = "Conversion factor must be a positive number (up to 3 decimals).",
                )
                return
            }
            val expectedMetric = com.muhaasib.app.core.uom.QuantityUtils.metricFactor(normalizedSecondary, effectiveBaseUnit)
            if (expectedMetric != null && parsedFactor.compareTo(expectedMetric) != 0) {
                actionError.value = ApiError(
                    code = "invalid_unit_conversion_factor",
                    message = "Conversion factor for '$normalizedSecondary' to '$effectiveBaseUnit' must be ${com.muhaasib.app.core.uom.QuantityUtils.format(expectedMetric)}.",
                )
                return
            }
            validatedSecondaryUnit = normalizedSecondary
            validatedSecondaryFactor = parsedFactor
        }

        val cleanedAttrValues = attributeValues
            ?.mapValues { it.value.trim() }
            ?.filterValues { it.isNotEmpty() }
            ?.takeIf { it.isNotEmpty() }

        val activeBranchId = uiState.value.activeBranch?.id
        viewModelScope.launch {
            isSubmitting.value = true
            actionError.value = null
            val res = if (editingProductId == null) {
                catalogueRepository.createProduct(
                    name = trimmedName,
                    category = trimmedCategory,
                    sellPrice = sellPrice,
                    purchasePrice = purchasePrice,
                    gstRate = gstRate,
                    isTaxable = isTaxable,
                    hsnCode = hsnCode,
                    description = description,
                    branchIdForOverride = activeBranchId,
                    branchSellPriceOverride = branchOverride,
                    categoryId = categoryId,
                    attributeValues = cleanedAttrValues,
                    unitOfMeasure = effectiveBaseUnit,
                    allowDecimalQty = allowDecimalQty ?: false,
                    secondaryUnitOfMeasure = validatedSecondaryUnit,
                    secondaryToBaseFactor = validatedSecondaryFactor,
                    mrp = mrp,
                    exchangePrice = exchangePrice,
                )
            } else {
                catalogueRepository.updateProduct(
                    productId = editingProductId,
                    name = trimmedName,
                    category = trimmedCategory,
                    sellPrice = sellPrice,
                    purchasePrice = purchasePrice,
                    gstRate = gstRate,
                    isTaxable = isTaxable,
                    hsnCode = hsnCode,
                    description = description,
                    isActive = true,
                    branchIdForOverride = activeBranchId,
                    branchSellPriceOverride = branchOverride,
                    applyBranchOverride = branchOverride != null,
                    categoryId = categoryId,
                    attributeValues = cleanedAttrValues ?: attributeValues?.let { emptyMap() },
                    unitOfMeasure = normalizedBaseUnit,
                    allowDecimalQty = allowDecimalQty,
                    secondaryUnitOfMeasure = validatedSecondaryUnit,
                    secondaryToBaseFactor = validatedSecondaryFactor,
                    clearSecondaryUnit = clearSecondaryUnit,
                    mrp = mrp,
                    exchangePrice = exchangePrice,
                    clearMrp = mrp == null,
                    clearExchangePrice = exchangePrice == null,
                )
            }
            isSubmitting.value = false
            when (res) {
                is AppResult.Success<*> -> {
                    actionSuccessSeq.value = actionSuccessSeq.value + 1L
                    _messages.tryEmit(if (editingProductId == null) "Product created." else "Product updated.")
                }
                is AppResult.Failure -> actionError.value = res.error
            }
        }
    }

    fun recordStockIn(
        branchId: String,
        productId: String,
        qtyText: String,
        unitCostText: String,
        supplierName: String?,
        supplierPhone: String?,
        supplierInvoiceNo: String?,
        idempotencyKey: String = UUID.randomUUID().toString(),
    ) {
        if (!uiState.value.canManagePurchases) {
            actionError.value = ApiError(
                code = "forbidden",
                message = "You do not have permission (purchases:manage) to record stock-in.",
            )
            return
        }
        if (branchId.isBlank()) {
            actionError.value = ApiError(code = "validation_error", message = "Select a branch or godown.")
            return
        }
        if (productId.isBlank()) {
            actionError.value = ApiError(code = "validation_error", message = "Select a product.")
            return
        }
        val qty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(qtyText)
        if (qty == null) {
            actionError.value = ApiError(code = "validation_error", message = "Quantity must be a positive number (up to 3 decimals).")
            return
        }
        val unitCost = unitCostText.trim().toBigDecimalOrNull()
        if (unitCost == null || unitCost < BigDecimal.ZERO) {
            actionError.value = ApiError(code = "validation_error", message = "Enter a valid non-negative unit cost.")
            return
        }

        viewModelScope.launch {
            isSubmitting.value = true
            actionError.value = null
            when (
                val res = catalogueRepository.stockIn(
                    branchId = branchId,
                    productId = productId,
                    qty = qty,
                    purchaseRate = unitCost,
                    supplierName = supplierName,
                    supplierPhone = supplierPhone,
                    supplierInvoiceNo = supplierInvoiceNo,
                    idempotencyKey = idempotencyKey,
                )
            ) {
                is AppResult.Success -> {
                    isSubmitting.value = false
                    actionSuccessSeq.value = actionSuccessSeq.value + 1L
                    _messages.tryEmit("Stock-in recorded. New branch qty: ${res.value.newStockQty}")
                }
                is AppResult.Failure -> {
                    isSubmitting.value = false
                    actionError.value = res.error
                }
            }
        }
    }

    fun dismissActionError() {
        actionError.value = null
    }

    fun dismissError() {
        error.value = null
    }

    fun openBarcodeManager(product: ProductCacheEntity) {
        val gen = ++managerGeneration
        val loadGen = ++variantLoadGeneration
        viewModelScope.launch {
            actionError.value = null
            barcodeManager.value = BarcodeManagerState(product = product, isLoading = true)
            when (val variantsRes = barcodeRepository.listProductVariants(product.id)) {
                is AppResult.Failure -> {
                    if (managerGeneration != gen) return@launch
                    barcodeManager.value = BarcodeManagerState(product = product, isLoading = false)
                    actionError.value = variantsRes.error
                }
                is AppResult.Success -> {
                    if (managerGeneration != gen) return@launch
                    val variants = variantsRes.value
                    val selected = variants.firstOrNull { it.isDefault == true }?.id ?: variants.firstOrNull()?.id
                    barcodeManager.value = BarcodeManagerState(
                        product = product,
                        variants = variants,
                        selectedVariantId = selected,
                        isLoading = selected != null,
                    )
                    if (selected != null) {
                        loadBarcodesForVariant(product.id, selected, gen, loadGen)
                    }
                }
            }
        }
    }

    fun selectBarcodeVariant(variantId: String) {
        val current = barcodeManager.value ?: return
        val gen = managerGeneration
        val loadGen = ++variantLoadGeneration
        barcodeManager.value = current.copy(selectedVariantId = variantId, isLoading = true)
        viewModelScope.launch {
            loadBarcodesForVariant(current.product.id, variantId, gen, loadGen)
        }
    }

    private suspend fun loadBarcodesForVariant(
        productId: String,
        variantId: String,
        gen: Long = managerGeneration,
        loadGen: Long = variantLoadGeneration,
    ) {
        when (val res = barcodeRepository.listVariantBarcodes(productId, variantId)) {
            is AppResult.Failure -> {
                if (managerGeneration != gen || variantLoadGeneration != loadGen) return
                barcodeManager.value = barcodeManager.value?.copy(isLoading = false)
                actionError.value = res.error
            }
            is AppResult.Success -> {
                if (managerGeneration != gen || variantLoadGeneration != loadGen) return
                barcodeManager.value = barcodeManager.value?.copy(barcodes = res.value, isLoading = false)
            }
        }
    }

    fun addVariantBarcode(code: String) {
        val current = barcodeManager.value ?: return
        val variantId = current.selectedVariantId ?: return
        val trimmed = code.trim()
        if (trimmed.isEmpty()) return
        viewModelScope.launch {
            actionError.value = null
            barcodeManager.value = current.copy(isLoading = true)
            when (val res = barcodeRepository.addVariantBarcode(current.product.id, variantId, trimmed)) {
                is AppResult.Failure -> {
                    barcodeManager.value = barcodeManager.value?.copy(isLoading = false)
                    actionError.value = res.error
                }
                is AppResult.Success -> {
                    barcodeRepository.syncAllBarcodes()
                    loadBarcodesForVariant(current.product.id, variantId)
                    _messages.tryEmit("Barcode '${res.value.barcode}' linked.")
                }
            }
        }
    }

    fun generateInternalBarcode() {
        val current = barcodeManager.value ?: return
        val variantId = current.selectedVariantId ?: return
        viewModelScope.launch {
            actionError.value = null
            barcodeManager.value = current.copy(isLoading = true)
            when (val res = barcodeRepository.generateInternalBarcode(current.product.id, variantId)) {
                is AppResult.Failure -> {
                    barcodeManager.value = barcodeManager.value?.copy(isLoading = false)
                    actionError.value = res.error
                }
                is AppResult.Success -> {
                    barcodeRepository.syncAllBarcodes()
                    loadBarcodesForVariant(current.product.id, variantId)
                    _messages.tryEmit("Generated internal barcode '${res.value.barcode}'.")
                }
            }
        }
    }

    fun deleteVariantBarcode(barcodeId: String) {
        val current = barcodeManager.value ?: return
        val variantId = current.selectedVariantId ?: return
        viewModelScope.launch {
            actionError.value = null
            barcodeManager.value = current.copy(isLoading = true)
            when (val res = barcodeRepository.deleteVariantBarcode(current.product.id, variantId, barcodeId)) {
                is AppResult.Failure -> {
                    barcodeManager.value = barcodeManager.value?.copy(isLoading = false)
                    actionError.value = res.error
                }
                is AppResult.Success -> {
                    barcodeRepository.syncAllBarcodes()
                    loadBarcodesForVariant(current.product.id, variantId)
                }
            }
        }
    }

    fun printBarcodeLabel(barcodeId: String, barcodeText: String) {
        val current = barcodeManager.value ?: return
        val variantId = current.selectedVariantId ?: return
        viewModelScope.launch {
            actionError.value = null
            when (val res = barcodeRepository.fetchBarcodeLabelPdf(current.product.id, variantId, barcodeId, quantity = 1)) {
                is AppResult.Failure -> actionError.value = res.error
                is AppResult.Success -> _labelPdfEvents.tryEmit("Barcode-$barcodeText" to res.value)
            }
        }
    }

    fun closeBarcodeManager() {
        managerGeneration += 1L
        variantLoadGeneration += 1L
        barcodeManager.value = null
        actionError.value = null
    }
}
