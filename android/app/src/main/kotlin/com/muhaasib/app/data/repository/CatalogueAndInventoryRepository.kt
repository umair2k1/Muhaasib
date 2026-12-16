package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.PosProductDetailDto
import com.muhaasib.app.api.generated.models.PosSearchResultDto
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
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
class CatalogueAndInventoryRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    private val productDao: ProductDao,
    private val inventoryDao: InventoryDao,
    private val syncMetadataDao: SyncMetadataDao,
    private val clock: ClockProvider,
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
        val all = mutableListOf<ProductCacheEntity>()
        val now = clock.nowEpochMs()
        var page = 1
        while (true) {
            when (val res = safeApiCall { apiProvider.productsApi().productsList(isActive = true, page = page, pageSize = PAGE_SIZE) }) {
                is AppResult.Failure -> return@withContext res
                is AppResult.Success -> {
                    val paged = res.value
                    val pageItems = paged.items.orEmpty().mapNotNull { dto ->
                        val id = dto.id ?: return@mapNotNull null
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
                        )
                    }
                    all.addAll(pageItems)
                    val total = paged.totalCount ?: all.size
                    if (all.size >= total || pageItems.isEmpty()) break
                    page++
                }
            }
        }
        productDao.replaceAllWithSync(all, now, syncMetadataDao)
        AppResult.Success(all.size)
    }

    suspend fun syncBranchInventory(branchId: String): AppResult<Int> = withContext(ioDispatcher) {
        val all = mutableListOf<InventoryCacheEntity>()
        val now = clock.nowEpochMs()
        var page = 1
        while (true) {
            when (
                val res = safeApiCall {
                    apiProvider.inventoryApi().inventoryList(
                        branchIds = listOf(branchId),
                        page = page,
                        pageSize = PAGE_SIZE,
                    )
                }
            ) {
                is AppResult.Failure -> return@withContext res
                is AppResult.Success -> {
                    val paged = res.value
                    val pageItems = paged.items.orEmpty().mapNotNull { dto ->
                        val productId = dto.productId ?: return@mapNotNull null
                        InventoryCacheEntity(
                            productId = productId,
                            branchId = dto.branchId ?: branchId,
                            productName = dto.productName.orEmpty(),
                            category = dto.category.orEmpty(),
                            stockQty = dto.stockQty ?: 0,
                            costPrice = dto.costPrice ?: BigDecimal.ZERO,
                            effectiveSellPrice = dto.effectiveSellPrice ?: BigDecimal.ZERO,
                            gstRate = dto.gstRate ?: BigDecimal.ZERO,
                            hsnCode = dto.hsnCode,
                            stockStatus = dto.stockStatus ?: "OutOfStock",
                            lastSyncedAtEpochMs = now,
                        )
                    }
                    all.addAll(pageItems)
                    val total = paged.totalCount ?: all.size
                    if (all.size >= total || pageItems.isEmpty()) break
                    page++
                }
            }
        }
        inventoryDao.replaceForBranchWithSync(branchId, all, now, syncMetadataDao)
        AppResult.Success(all.size)
    }

    suspend fun searchLivePos(query: String): AppResult<List<PosSearchResultDto>> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.posApi().posSearch(q = query) }
    }

    suspend fun getLivePosProduct(productId: String): AppResult<PosProductDetailDto> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.posApi().posGetProduct(productId) }
    }

    companion object {
        private const val PAGE_SIZE = 100
    }
}
