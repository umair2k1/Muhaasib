package com.muhaasib.app

import android.content.Context
import android.content.Intent
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BarcodeCacheEntity
import com.muhaasib.app.data.local.InventoryCacheEntity
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.components.HardwareScannerIntents
import kotlinx.coroutines.runBlocking
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import java.math.BigDecimal

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class BarcodeSupportTests {
    private lateinit var context: Context
    private lateinit var server: MockWebServer
    private lateinit var db: MuhaasibDatabase
    private lateinit var barcodeRepo: BarcodeRepository

    @Before
    fun setUp() {
        context = ApplicationProvider.getApplicationContext()
        server = MockWebServer()
        server.start()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        val vault = InMemoryKeyValueVault()
        val sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok",
                refreshToken = "ref",
                expiresAt = "2026-12-30T00:00:00Z",
                userId = "u1",
                displayName = "Owner",
                tenantId = "t1",
                allBranches = false,
                branchIds = listOf("b1"),
                permissions = listOf("inventory:manage", "pos:checkout"),
                isOwner = true,
                deviceId = "d1",
                activeBranchId = "b1",
            ),
        )
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val sessionEventBus = SessionEventBus()
        val clock = object : ClockProvider {
            override fun nowEpochMs(): Long = 1_700_000_000_000L
        }
        val apiProvider = MuhaasibApiProvider(
            sessionVault = sessionVault,
            headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            tokenAuthenticator = TokenAuthenticator(sessionVault, deviceProvider, sessionEventBus),
        )
        barcodeRepo = BarcodeRepository(
            apiProvider = apiProvider,
            barcodeCacheDao = db.barcodeCacheDao(),
            inventoryDao = db.inventoryDao(),
            productDao = db.productDao(),
            syncMetadataDao = db.syncMetadataDao(),
            clock = clock,
            cacheCoordinator = SessionCacheCoordinator(),
        )
    }

    @After
    fun tearDown() {
        db.close()
        server.shutdown()
    }

    @Test
    fun hardwareScannerIntents_extractBarcodeFromSupportedExtras() {
        val dataWedge = Intent("com.symbol.datawedge.api.RESULT_ACTION")
            .putExtra("com.symbol.datawedge.data_string", "  8901234567890  ")
        assertEquals("8901234567890", HardwareScannerIntents.extractBarcode(dataWedge))

        val generic = Intent("android.intent.action.SCANRESULT")
            .putExtra("SCAN_BARCODE1", "MHB-AABBCCDD")
        assertEquals("MHB-AABBCCDD", HardwareScannerIntents.extractBarcode(generic))

        assertNull(HardwareScannerIntents.extractBarcode(Intent("android.intent.action.SCANRESULT")))
        assertNull(HardwareScannerIntents.extractBarcode(null))
    }

    @Test
    fun offlineBarcodeResolution_matchesManufacturerOrInternalBarcodeForVariant() = runBlocking {
        db.inventoryDao().insertAll(
            listOf(
                InventoryCacheEntity(
                    productId = "p1",
                    branchId = "b1",
                    productName = "Galaxy A55",
                    category = "Phones",
                    stockQty = BigDecimal("7"),
                    costPrice = BigDecimal("30000.00"),
                    effectiveSellPrice = BigDecimal("38999.00"),
                    gstRate = BigDecimal("18.00"),
                    hsnCode = "8517",
                    stockStatus = "InStock",
                    lastSyncedAtEpochMs = 1000L,
                ),
            ),
        )
        db.barcodeCacheDao().insertAll(
            listOf(
                BarcodeCacheEntity(
                    id = "bc-mfg",
                    productId = "p1",
                    productVariantId = "v1",
                    barcode = "8901234567890",
                    normalizedBarcode = "8901234567890",
                    barcodeType = "Manufacturer",
                    format = "EAN13",
                    isPrimary = true,
                    lastSyncedAtEpochMs = 1000L,
                    productName = "Galaxy A55",
                    variantName = "128GB Black",
                    sku = "SAM-A55-128",
                    category = "Phones",
                    sellPrice = BigDecimal("38999.00"),
                    gstRate = BigDecimal("18.00"),
                    hsnCode = "8517",
                ),
                BarcodeCacheEntity(
                    id = "bc-int",
                    productId = "p1",
                    productVariantId = "v1",
                    barcode = "MHB-11223344",
                    normalizedBarcode = "MHB-11223344",
                    barcodeType = "Internal",
                    format = "CODE128",
                    isPrimary = false,
                    lastSyncedAtEpochMs = 1000L,
                    productName = "Galaxy A55",
                    variantName = "128GB Black",
                    sku = "SAM-A55-128",
                    category = "Phones",
                    sellPrice = BigDecimal("38999.00"),
                    gstRate = BigDecimal("18.00"),
                    hsnCode = "8517",
                ),
            ),
        )

        val mfgRes = barcodeRepo.resolveBarcode("8901234567890", "b1", isOnline = false)
        assertTrue(mfgRes is AppResult.Success)
        val mfgList = (mfgRes as AppResult.Success).value
        assertEquals(1, mfgList.size)
        assertEquals("v1", mfgList[0].productVariantId)
        assertEquals(BigDecimal("7"), mfgList[0].stockQty)

        val intRes = barcodeRepo.resolveBarcode("mhb-11223344", "b1", isOnline = false)
        assertTrue(intRes is AppResult.Success)
        val intList = (intRes as AppResult.Success).value
        assertEquals(1, intList.size)
        assertEquals("v1", intList[0].productVariantId)
    }

    @Test
    fun resolveEffectiveUom_prefersInventoryThenProductThenBarcodeCache() = runBlocking {
        db.inventoryDao().insertAll(
            listOf(
                InventoryCacheEntity(
                    productId = "p-inv",
                    branchId = "b1",
                    productName = "Basmati Rice",
                    category = "Grains",
                    stockQty = BigDecimal("20.5"),
                    costPrice = BigDecimal("80.00"),
                    effectiveSellPrice = BigDecimal("110.00"),
                    gstRate = BigDecimal("5.00"),
                    hsnCode = "1006",
                    stockStatus = "InStock",
                    lastSyncedAtEpochMs = 1000L,
                    unitOfMeasure = "kg",
                    allowDecimalQty = true,
                    secondaryUnitOfMeasure = "bag",
                    secondaryToBaseFactor = BigDecimal("25"),
                ),
            ),
        )
        db.productDao().insertAll(
            listOf(
                com.muhaasib.app.data.local.ProductCacheEntity(
                    id = "p-prod",
                    name = "Cooking Oil",
                    category = "Oil",
                    sellPrice = BigDecimal("150.00"),
                    purchasePrice = BigDecimal("120.00"),
                    gstRate = BigDecimal("5.00"),
                    isTaxable = true,
                    hsnCode = "1512",
                    description = null,
                    isActive = true,
                    lastSyncedAtEpochMs = 1000L,
                    unitOfMeasure = "L",
                    allowDecimalQty = true,
                ),
            ),
        )
        db.barcodeCacheDao().insertAll(
            listOf(
                BarcodeCacheEntity(
                    id = "bc-only",
                    productId = "p-bc",
                    productVariantId = "v-bc",
                    barcode = "99001122",
                    normalizedBarcode = "99001122",
                    barcodeType = "Internal",
                    format = "CODE128",
                    isPrimary = true,
                    lastSyncedAtEpochMs = 1000L,
                    unitOfMeasure = "box",
                    allowDecimalQty = false,
                ),
            ),
        )

        val invUom = barcodeRepo.resolveEffectiveUom("p-inv", "b1", "v-inv")
        assertEquals("kg", invUom.baseUnit)
        assertTrue(invUom.allowDecimalQty)
        assertEquals("bag", invUom.secondaryUnit)
        assertEquals(BigDecimal("25"), invUom.secondaryToBaseFactor)

        val prodUom = barcodeRepo.resolveEffectiveUom("p-prod", "b1", "v-prod")
        assertEquals("L", prodUom.baseUnit)
        assertTrue(prodUom.allowDecimalQty)

        val bcUom = barcodeRepo.resolveEffectiveUom("p-bc", "b1", "v-bc")
        assertEquals("box", bcUom.baseUnit)
    }
}
