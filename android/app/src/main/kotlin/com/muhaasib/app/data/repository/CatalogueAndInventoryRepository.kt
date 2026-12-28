package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.CreateProductCommand
import com.muhaasib.app.api.generated.models.PosProductDetailDto
import com.muhaasib.app.api.generated.models.PosSearchResultDto
import com.muhaasib.app.api.generated.models.ProductDto
import com.muhaasib.app.api.generated.models.SetBranchPriceBody
import com.muhaasib.app.api.generated.models.StockInCommand
import com.muhaasib.app.api.generated.models.StockInResult
import com.muhaasib.app.api.generated.models.UpdateProductBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.data.local.InventoryCacheEntity
import com.muhaasib.app.data.local.InventoryDao
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.local.ProductDao
import com.muhaasib.app.data.local.SyncMetadataDao
import com.muhaasib.app.data.local.SyncMetadataEntity
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.withContext
import java.math.BigDecimal
import java.time.Instant
import java.time.ZoneId
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
class CatalogueAndInventoryRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    private val productDao: ProductDao,
    private val inventoryDao: InventoryDao,
    private val syncMetadataDao: SyncMetadataDao,
    private val clock: ClockProvider,
    private val cacheCoordinator: SessionCacheCoordinator,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    fun observeProducts(query: String): Flow<List<ProductCacheEntity>> = productDao.observeProducts(query)

    fun observeProductsSync(): Flow<SyncMetadataEntity?> =
        syncMetadataDao.observeScope(ProductDao.SCOPE_PRODUCTS)

    fun observeBranchInventory(
        branchId: String,
        category: String?,
        query: String,
    ): Flow<List<InventoryCacheEntity>> = inventoryDao.observeForBranch(branchId, category, query)

    fun observeBranchCategories(branchId: String): Flow<List<String>> =
        inventoryDao.observeCategoriesForBranch(branchId)

    fun observeInventorySync(branchId: String): Flow<SyncMetadataEntity?> =
        syncMetadataDao.observeScope(InventoryDao.scopeKey(branchId))

    suspend fun syncProducts(): AppResult<Int> = withContext(ioDispatcher) {
        val (capturedGen, session) = apiProvider.sessionVault.snapshotWithGeneration()
        if (session == null) {
            return@withContext AppResult.Failure(ApiError(code = "unauthenticated", message = "Sign in before syncing products."))
        }
        val fetchSeq = cacheCoordinator.beginScopeFetch(ProductDao.SCOPE_PRODUCTS)
        val now = clock.nowEpochMs()
        val fetched = fetchAllDisjointPages(
            pageSize = PAGE_SIZE,
            fetchPage = { page, pageSize ->
                when (val res = safeApiCall { apiProvider.productsApi().productsList(isActive = true, page = page, pageSize = pageSize) }) {
                    is AppResult.Failure -> res
                    is AppResult.Success -> AppResult.Success(OffsetPage(res.value.items.orEmpty(), res.value.totalCount))
                }
            },
            idOf = { it.id },
            map = { dto ->
                val id = dto.id ?: return@fetchAllDisjointPages null
                ProductCacheEntity(
                    id = id,
                    name = dto.name.orEmpty(),
                    category = dto.category.orEmpty(),
                    sellPrice = dto.sellPrice ?: BigDecimal.ZERO,
                    purchasePrice = dto.purchasePrice ?: BigDecimal.ZERO,
                    gstRate = dto.gstRate ?: BigDecimal.ZERO,
                    isTaxable = dto.isTaxable ?: true,
                    hsnCode = dto.hsnCode,
                    description = dto.description,
                    isActive = dto.isActive ?: true,
                    lastSyncedAtEpochMs = now,
                    unitOfMeasure = dto.unitOfMeasure ?: "pcs",
                    allowDecimalQty = dto.allowDecimalQty ?: false,
                    secondaryUnitOfMeasure = dto.secondaryUnitOfMeasure,
                    secondaryToBaseFactor = dto.secondaryToBaseFactor,
                    mrp = dto.mrp,
                    exchangePrice = dto.exchangePrice,
                )
            },
        )
        when (fetched) {
            is AppResult.Failure -> fetched
            is AppResult.Success -> {
                val commitResult = cacheCoordinator.commitScopeIfLatest(
                    sessionVault = apiProvider.sessionVault,
                    capturedGeneration = capturedGen,
                    scopeKey = ProductDao.SCOPE_PRODUCTS,
                    fetchSequence = fetchSeq,
                ) {
                    productDao.replaceAllWithSync(fetched.value, now, syncMetadataDao)
                }
                if (commitResult == ScopeCommitResult.SESSION_RETIRED) {
                    AppResult.Failure(ApiError(code = "session_retired", message = "Session changed before products could be cached."))
                } else {
                    AppResult.Success(fetched.value.size)
                }
            }
        }
    }

    suspend fun syncBranchInventory(branchId: String): AppResult<Int> = withContext(ioDispatcher) {
        val (capturedGen, session) = apiProvider.sessionVault.snapshotWithGeneration()
        if (session == null) {
            return@withContext AppResult.Failure(ApiError(code = "unauthenticated", message = "Sign in before syncing inventory."))
        }
        val scopeKey = InventoryDao.scopeKey(branchId)
        val fetchSeq = cacheCoordinator.beginScopeFetch(scopeKey)
        val now = clock.nowEpochMs()
        val fetched = fetchAllDisjointPages(
            pageSize = PAGE_SIZE,
            fetchPage = { page, pageSize ->
                when (
                    val res = safeApiCall {
                        apiProvider.inventoryApi().inventoryList(
                            branchIds = listOf(branchId),
                            page = page,
                            pageSize = pageSize,
                        )
                    }
                ) {
                    is AppResult.Failure -> res
                    is AppResult.Success -> AppResult.Success(OffsetPage(res.value.items.orEmpty(), res.value.totalCount))
                }
            },
            idOf = { dto -> dto.productId?.let { pid -> pid to (dto.branchId ?: branchId) } },
            map = { dto ->
                val productId = dto.productId ?: return@fetchAllDisjointPages null
                InventoryCacheEntity(
                    productId = productId,
                    branchId = dto.branchId ?: branchId,
                    productName = dto.productName.orEmpty(),
                    category = dto.category.orEmpty(),
                    stockQty = dto.stockQty ?: BigDecimal.ZERO,
                    costPrice = dto.costPrice ?: BigDecimal.ZERO,
                    effectiveSellPrice = dto.effectiveSellPrice ?: BigDecimal.ZERO,
                    gstRate = dto.gstRate ?: BigDecimal.ZERO,
                    hsnCode = dto.hsnCode,
                    stockStatus = dto.stockStatus ?: "OutOfStock",
                    lastSyncedAtEpochMs = now,
                    unitOfMeasure = dto.unitOfMeasure ?: "pcs",
                    allowDecimalQty = dto.allowDecimalQty ?: false,
                    secondaryUnitOfMeasure = dto.secondaryUnitOfMeasure,
                    secondaryToBaseFactor = dto.secondaryToBaseFactor,
                    mrp = dto.mrp,
                    exchangePrice = dto.exchangePrice,
                )
            },
        )
        when (fetched) {
            is AppResult.Failure -> fetched
            is AppResult.Success -> {
                val commitResult = cacheCoordinator.commitScopeIfLatest(
                    sessionVault = apiProvider.sessionVault,
                    capturedGeneration = capturedGen,
                    scopeKey = scopeKey,
                    fetchSequence = fetchSeq,
                ) {
                    inventoryDao.replaceForBranchWithSync(branchId, fetched.value, now, syncMetadataDao)
                }
                if (commitResult == ScopeCommitResult.SESSION_RETIRED) {
                    AppResult.Failure(ApiError(code = "session_retired", message = "Session changed before inventory could be cached."))
                } else {
                    AppResult.Success(fetched.value.size)
                }
            }
        }
    }

    suspend fun searchLivePos(query: String): AppResult<List<PosSearchResultDto>> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.posApi().posSearch(q = query) }
    }

    suspend fun getLivePosProduct(productId: String): AppResult<PosProductDetailDto> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.posApi().posGetProduct(productId) }
    }

    suspend fun getProductById(productId: String): AppResult<ProductDto> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.productsApi().productsGetById(productId) }
    }

    suspend fun createProduct(
        name: String,
        category: String,
        sellPrice: BigDecimal,
        purchasePrice: BigDecimal,
        gstRate: BigDecimal,
        isTaxable: Boolean,
        hsnCode: String?,
        description: String?,
        branchIdForOverride: String?,
        branchSellPriceOverride: BigDecimal?,
        categoryId: String? = null,
        attributeValues: Map<String, String>? = null,
        unitOfMeasure: String = "pcs",
        allowDecimalQty: Boolean = false,
        secondaryUnitOfMeasure: String? = null,
        secondaryToBaseFactor: BigDecimal? = null,
        mrp: BigDecimal? = null,
        exchangePrice: BigDecimal? = null,
    ): AppResult<String> = withContext(ioDispatcher) {
        val created = safeApiCall {
            apiProvider.productsApi().productsCreate(
                CreateProductCommand(
                    name = name.trim(),
                    category = category.trim().ifEmpty { null },
                    sellPrice = sellPrice,
                    purchasePrice = purchasePrice,
                    gstRate = gstRate,
                    hsnCode = hsnCode?.trim()?.ifEmpty { null },
                    description = description?.trim()?.ifEmpty { null },
                    isTaxable = isTaxable,
                    categoryId = categoryId?.trim()?.ifEmpty { null },
                    attributeValues = attributeValues?.takeIf { it.isNotEmpty() },
                    unitOfMeasure = unitOfMeasure,
                    allowDecimalQty = allowDecimalQty,
                    secondaryUnitOfMeasure = secondaryUnitOfMeasure?.trim()?.ifEmpty { null },
                    secondaryToBaseFactor = secondaryToBaseFactor,
                    mrp = mrp,
                    exchangePrice = exchangePrice,
                ),
            )
        }
        val productId = when (created) {
            is AppResult.Failure -> return@withContext created
            is AppResult.Success -> created.value.id
                ?: return@withContext AppResult.Failure(
                    ApiError(code = "invalid_response", message = "Server did not return created product ID."),
                )
        }

        if (branchIdForOverride != null && branchSellPriceOverride != null) {
            val overrideRes = safeApiCall {
                apiProvider.productsApi().productsSetBranchPrice(
                    id = productId,
                    setBranchPriceBody = SetBranchPriceBody(
                        branchId = branchIdForOverride,
                        sellPriceOverride = branchSellPriceOverride,
                    ),
                )
            }
            if (overrideRes is AppResult.Failure) {
                syncProducts()
                return@withContext overrideRes
            }
        }

        syncProducts()
        if (branchIdForOverride != null) {
            syncBranchInventory(branchIdForOverride)
        }
        AppResult.Success(productId)
    }

    suspend fun updateProduct(
        productId: String,
        name: String,
        category: String,
        sellPrice: BigDecimal,
        purchasePrice: BigDecimal,
        gstRate: BigDecimal,
        isTaxable: Boolean,
        hsnCode: String?,
        description: String?,
        isActive: Boolean = true,
        branchIdForOverride: String?,
        branchSellPriceOverride: BigDecimal?,
        applyBranchOverride: Boolean = false,
        categoryId: String? = null,
        attributeValues: Map<String, String>? = null,
        unitOfMeasure: String? = null,
        allowDecimalQty: Boolean? = null,
        secondaryUnitOfMeasure: String? = null,
        secondaryToBaseFactor: BigDecimal? = null,
        clearSecondaryUnit: Boolean = false,
        mrp: BigDecimal? = null,
        exchangePrice: BigDecimal? = null,
        clearMrp: Boolean = false,
        clearExchangePrice: Boolean = false,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        val trimmedCategory = category.trim()
        val updated = safeApiCall {
            apiProvider.productsApi().productsUpdate(
                id = productId,
                updateProductBody = UpdateProductBody(
                    name = name.trim(),
                    category = trimmedCategory.ifEmpty { null },
                    clearCategory = trimmedCategory.isEmpty(),
                    sellPrice = sellPrice,
                    purchasePrice = purchasePrice,
                    gstRate = gstRate,
                    hsnCode = hsnCode?.trim().orEmpty(),
                    description = description?.trim().orEmpty(),
                    isTaxable = isTaxable,
                    isActive = isActive,
                    categoryId = categoryId?.trim()?.ifEmpty { null },
                    attributeValues = attributeValues,
                    unitOfMeasure = unitOfMeasure,
                    allowDecimalQty = allowDecimalQty,
                    secondaryUnitOfMeasure = secondaryUnitOfMeasure?.trim()?.ifEmpty { null },
                    secondaryToBaseFactor = secondaryToBaseFactor,
                    clearSecondaryUnit = clearSecondaryUnit,
                    mrp = mrp,
                    exchangePrice = exchangePrice,
                    clearMrp = clearMrp,
                    clearExchangePrice = clearExchangePrice,
                ),
            )
        }
        if (updated is AppResult.Failure) {
            return@withContext updated
        }

        if (applyBranchOverride && branchIdForOverride != null) {
            val overrideRes = safeApiCall {
                apiProvider.productsApi().productsSetBranchPrice(
                    id = productId,
                    setBranchPriceBody = SetBranchPriceBody(
                        branchId = branchIdForOverride,
                        sellPriceOverride = branchSellPriceOverride,
                    ),
                )
            }
            if (overrideRes is AppResult.Failure) {
                syncProducts()
                return@withContext overrideRes
            }
        }

        syncProducts()
        if (branchIdForOverride != null) {
            syncBranchInventory(branchIdForOverride)
        }
        AppResult.Success(Unit)
    }

    suspend fun stockIn(
        branchId: String,
        productId: String,
        qty: BigDecimal,
        purchaseRate: BigDecimal,
        supplierName: String?,
        supplierPhone: String?,
        supplierInvoiceNo: String?,
        idempotencyKey: String,
        unit: String? = null,
    ): AppResult<StockInResult> = withContext(ioDispatcher) {
        val purchaseDate = Instant.ofEpochMilli(clock.nowEpochMs())
            .atZone(ZoneId.of("Asia/Kolkata"))
            .toLocalDate()
            .toString()
        val result = safeApiCall {
            apiProvider.purchasesApi(branchId = branchId).purchasesStockIn(
                stockInCommand = StockInCommand(
                    productId = productId,
                    qty = qty,
                    purchaseRate = purchaseRate,
                    supplierName = supplierName?.trim()?.ifEmpty { null },
                    supplierPhone = supplierPhone?.trim()?.ifEmpty { null },
                    purchaseDate = purchaseDate,
                    supplierInvoiceNo = supplierInvoiceNo?.trim()?.ifEmpty { null },
                    idempotencyKey = idempotencyKey,
                    unit = unit,
                ),
                idempotencyKey = idempotencyKey,
            )
        }
        if (result is AppResult.Success) {
            syncBranchInventory(branchId)
        }
        result
    }

    companion object {
        private const val PAGE_SIZE = 100
    }
}
