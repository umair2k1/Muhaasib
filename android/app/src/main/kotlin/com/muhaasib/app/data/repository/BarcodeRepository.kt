package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.AddProductBarcodeBody
import com.muhaasib.app.api.generated.models.BarcodeLookupResponseDto
import com.muhaasib.app.api.generated.models.GenerateInternalBarcodeBody
import com.muhaasib.app.api.generated.models.HsnReferenceItem
import com.muhaasib.app.api.generated.models.PosBarcodeLookupDto
import com.muhaasib.app.api.generated.models.ProductBarcodeDto
import com.muhaasib.app.api.generated.models.ProductVariantDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.core.uom.EffectiveUom
import com.muhaasib.app.data.local.BarcodeCacheDao
import com.muhaasib.app.data.local.BarcodeCacheEntity
import com.muhaasib.app.data.local.InventoryDao
import com.muhaasib.app.data.local.ProductDao
import com.muhaasib.app.data.local.SyncMetadataDao
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.math.BigDecimal
import java.util.Locale
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
class BarcodeRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    private val barcodeCacheDao: BarcodeCacheDao,
    private val inventoryDao: InventoryDao,
    private val productDao: ProductDao,
    private val syncMetadataDao: SyncMetadataDao,
    private val clock: ClockProvider,
    private val cacheCoordinator: SessionCacheCoordinator,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun syncAllBarcodes(branchId: String? = null): AppResult<Int> = withContext(ioDispatcher) {
        val (capturedGen, session) = apiProvider.sessionVault.snapshotWithGeneration()
        if (session == null) {
            return@withContext AppResult.Failure(ApiError(code = "unauthenticated", message = "Sign in before syncing barcodes."))
        }
        val effectiveBranchId = branchId ?: session.activeBranchId
        val fetchSeq = cacheCoordinator.beginScopeFetch(BarcodeCacheDao.SCOPE_BARCODES)
        val now = clock.nowEpochMs()
        val res = safeApiCall {
            apiProvider.productsApi(branchId = effectiveBranchId).productsListAllBarcodes()
        }
        when (res) {
            is AppResult.Failure -> res
            is AppResult.Success -> {
                val uomCache = mutableMapOf<String, EffectiveUom>()
                val entities = res.value.mapNotNull { dto ->
                    val id = dto.id ?: return@mapNotNull null
                    val productId = dto.productId ?: return@mapNotNull null
                    val variantId = dto.productVariantId ?: return@mapNotNull null
                    val barcode = dto.barcode?.trim().orEmpty()
                    if (barcode.isEmpty()) return@mapNotNull null
                    val uom = uomCache.getOrPut(productId) {
                        val inv = if (!effectiveBranchId.isNullOrBlank()) {
                            inventoryDao.getByProductAndBranch(effectiveBranchId, productId)
                        } else {
                            null
                        }
                        val prod = if (inv == null) productDao.getById(productId) else null
                        when {
                            inv != null -> EffectiveUom(
                                baseUnit = inv.unitOfMeasure,
                                allowDecimalQty = inv.allowDecimalQty,
                                secondaryUnit = inv.secondaryUnitOfMeasure,
                                secondaryToBaseFactor = inv.secondaryToBaseFactor,
                            )
                            prod != null -> EffectiveUom(
                                baseUnit = prod.unitOfMeasure,
                                allowDecimalQty = prod.allowDecimalQty,
                                secondaryUnit = prod.secondaryUnitOfMeasure,
                                secondaryToBaseFactor = prod.secondaryToBaseFactor,
                            )
                            else -> EffectiveUom()
                        }
                    }
                    BarcodeCacheEntity(
                        id = id,
                        productId = productId,
                        productVariantId = variantId,
                        barcode = barcode,
                        normalizedBarcode = barcode.uppercase(Locale.ROOT),
                        barcodeType = dto.barcodeType ?: "Manufacturer",
                        format = dto.format ?: "CODE128",
                        isPrimary = dto.isPrimary ?: false,
                        lastSyncedAtEpochMs = now,
                        productName = dto.productName,
                        variantName = dto.variantName,
                        sku = dto.sku,
                        category = dto.category,
                        sellPrice = dto.sellPrice,
                        gstRate = dto.gstRate,
                        hsnCode = dto.hsnCode,
                        syncedBranchId = effectiveBranchId,
                        unitOfMeasure = uom.baseUnit,
                        allowDecimalQty = uom.allowDecimalQty,
                        secondaryUnitOfMeasure = uom.secondaryUnit,
                        secondaryToBaseFactor = uom.secondaryToBaseFactor,
                        mrp = dto.mrp,
                        exchangePrice = dto.exchangePrice,
                    )
                }
                val commit = cacheCoordinator.commitScopeIfLatest(
                    sessionVault = apiProvider.sessionVault,
                    capturedGeneration = capturedGen,
                    scopeKey = BarcodeCacheDao.SCOPE_BARCODES,
                    fetchSequence = fetchSeq,
                ) {
                    barcodeCacheDao.replaceAllWithSync(entities, now, syncMetadataDao)
                }
                if (commit == ScopeCommitResult.SESSION_RETIRED) {
                    AppResult.Failure(ApiError(code = "session_retired", message = "Session changed before barcodes could be cached."))
                } else {
                    AppResult.Success(entities.size)
                }
            }
        }
    }

    suspend fun resolveBarcode(
        code: String,
        branchId: String?,
        isOnline: Boolean,
    ): AppResult<List<PosBarcodeLookupDto>> = withContext(ioDispatcher) {
        val trimmed = code.trim()
        if (trimmed.isEmpty()) {
            return@withContext AppResult.Success(emptyList())
        }

        if (isOnline) {
            when (val res = safeApiCall { apiProvider.posApi().posResolveBarcodeByQuery(trimmed) }) {
                is AppResult.Success -> return@withContext AppResult.Success(res.value)
                is AppResult.Failure -> {
                    // Fall back to local cache when network/server is unreachable
                    val cached = resolveFromLocalCache(trimmed, branchId)
                    if (cached.isNotEmpty()) {
                        return@withContext AppResult.Success(cached)
                    }
                    return@withContext res
                }
            }
        }

        AppResult.Success(resolveFromLocalCache(trimmed, branchId))
    }

    suspend fun resolveEffectiveUom(
        productId: String,
        branchId: String?,
        productVariantId: String? = null,
    ): EffectiveUom = withContext(ioDispatcher) {
        val inv = if (!branchId.isNullOrBlank()) {
            inventoryDao.getByProductAndBranch(branchId, productId)
        } else {
            null
        }
        if (inv != null) {
            return@withContext EffectiveUom(
                baseUnit = inv.unitOfMeasure,
                allowDecimalQty = inv.allowDecimalQty,
                secondaryUnit = inv.secondaryUnitOfMeasure,
                secondaryToBaseFactor = inv.secondaryToBaseFactor,
            )
        }
        val prod = productDao.getById(productId)
        if (prod != null) {
            return@withContext EffectiveUom(
                baseUnit = prod.unitOfMeasure,
                allowDecimalQty = prod.allowDecimalQty,
                secondaryUnit = prod.secondaryUnitOfMeasure,
                secondaryToBaseFactor = prod.secondaryToBaseFactor,
            )
        }
        val cachedBc = if (!productVariantId.isNullOrBlank()) {
            barcodeCacheDao.getForVariant(productVariantId).firstOrNull()
        } else {
            null
        }
        if (cachedBc != null) {
            return@withContext EffectiveUom(
                baseUnit = cachedBc.unitOfMeasure,
                allowDecimalQty = cachedBc.allowDecimalQty,
                secondaryUnit = cachedBc.secondaryUnitOfMeasure,
                secondaryToBaseFactor = cachedBc.secondaryToBaseFactor,
            )
        }
        EffectiveUom()
    }

    private suspend fun resolveFromLocalCache(
        rawCode: String,
        branchId: String?,
    ): List<PosBarcodeLookupDto> {
        val normalized = rawCode.trim().uppercase(Locale.ROOT)
        val cachedBarcodes = barcodeCacheDao.findByNormalizedBarcode(normalized)
        if (cachedBarcodes.isEmpty()) return emptyList()

        return cachedBarcodes.mapNotNull { bc ->
            if (!branchId.isNullOrBlank() && !bc.syncedBranchId.isNullOrBlank() && bc.syncedBranchId != branchId) {
                return@mapNotNull null
            }
            val inv = if (!branchId.isNullOrBlank()) {
                inventoryDao.getByProductAndBranch(branchId, bc.productId)
            } else {
                null
            }
            val prod = if (inv == null) productDao.getById(bc.productId) else null
            // Require variant-specific sellPrice in cached barcode so parent product price is never misapplied
            val variantPrice = bc.sellPrice ?: return@mapNotNull null
            val productName = bc.productName ?: inv?.productName ?: prod?.name ?: return@mapNotNull null

            PosBarcodeLookupDto(
                productId = bc.productId,
                productVariantId = bc.productVariantId,
                productName = productName,
                variantName = bc.variantName ?: "Default",
                sku = bc.sku.orEmpty(),
                category = bc.category ?: inv?.category ?: prod?.category.orEmpty(),
                sellPrice = variantPrice,
                wholesalePrice = null,
                minimumSellingPrice = null,
                gstRate = bc.gstRate ?: inv?.gstRate ?: prod?.gstRate ?: BigDecimal.ZERO,
                hsnCode = bc.hsnCode ?: inv?.hsnCode ?: prod?.hsnCode,
                stockQty = inv?.stockQty ?: BigDecimal.ZERO,
                stockStatus = inv?.stockStatus ?: "OutOfStock",
                matchedBarcode = bc.barcode,
                barcodeType = bc.barcodeType,
                format = bc.format,
                mrp = bc.mrp ?: inv?.mrp ?: prod?.mrp,
                exchangePrice = bc.exchangePrice ?: inv?.exchangePrice ?: prod?.exchangePrice,
            )
        }
    }

    suspend fun lookupExternalBarcode(
        code: String,
        refresh: Boolean = false,
    ): AppResult<BarcodeLookupResponseDto> = withContext(ioDispatcher) {
        val trimmed = code.trim()
        if (trimmed.isEmpty()) {
            return@withContext AppResult.Failure(
                ApiError(code = "barcode_lookup_invalid", message = "Enter a valid barcode."),
            )
        }
        safeApiCall {
            apiProvider.catalogLookupApi().catalogLookupLookupBarcode(
                code = trimmed,
                refresh = refresh,
            )
        }
    }

    suspend fun searchHsn(
        query: String,
        limit: Int = 25,
    ): AppResult<List<HsnReferenceItem>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.catalogLookupApi().catalogLookupSearchHsn(
                q = query.trim().ifEmpty { null },
                limit = limit,
            )
        }
    }

    suspend fun listProductVariants(productId: String): AppResult<List<ProductVariantDto>> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.productsApi().productsListVariants(productId, isActive = true) }
    }

    suspend fun listVariantBarcodes(productId: String, variantId: String): AppResult<List<ProductBarcodeDto>> =
        withContext(ioDispatcher) {
            safeApiCall { apiProvider.productsApi().productsListVariantBarcodes(productId, variantId) }
        }

    suspend fun addVariantBarcode(
        productId: String,
        variantId: String,
        barcode: String,
        barcodeType: String = "Manufacturer",
        format: String? = null,
        isPrimary: Boolean = false,
    ): AppResult<ProductBarcodeDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.productsApi().productsAddVariantBarcode(
                id = productId,
                variantId = variantId,
                addProductBarcodeBody = AddProductBarcodeBody(
                    barcode = barcode.trim(),
                    barcodeType = barcodeType,
                    format = format,
                    isPrimary = isPrimary,
                ),
            )
        }
    }

    suspend fun generateInternalBarcode(
        productId: String,
        variantId: String,
        format: String? = null,
        isPrimary: Boolean = false,
    ): AppResult<ProductBarcodeDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.productsApi().productsGenerateInternalBarcode(
                id = productId,
                variantId = variantId,
                generateInternalBarcodeBody = GenerateInternalBarcodeBody(
                    format = format,
                    isPrimary = isPrimary,
                ),
            )
        }
    }

    suspend fun deleteVariantBarcode(
        productId: String,
        variantId: String,
        barcodeId: String,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.productsApi().productsDeleteVariantBarcode(productId, variantId, barcodeId) }
    }

    suspend fun fetchBarcodeLabelPdf(
        productId: String,
        variantId: String,
        barcodeId: String,
        quantity: Int = 1,
    ): AppResult<ByteArray> = withContext(ioDispatcher) {
        try {
            val response = apiProvider.productsApi().productsGetBarcodeLabel(productId, variantId, barcodeId, quantity)
            if (response.isSuccessful) {
                val bytes = response.body()?.bytes()
                if (bytes != null && bytes.isNotEmpty()) {
                    AppResult.Success(bytes)
                } else {
                    AppResult.Failure(ApiError(code = "empty_pdf", message = "Empty barcode label PDF returned."))
                }
            } else {
                AppResult.Failure(
                    ApiError(
                        code = "label_fetch_failed",
                        message = "Failed to fetch barcode label (HTTP ${response.code()}).",
                        httpStatus = response.code(),
                    ),
                )
            }
        } catch (ex: Exception) {
            AppResult.Failure(ApiError(code = "network_error", message = ex.message ?: "Failed to download barcode label."))
        }
    }
}
