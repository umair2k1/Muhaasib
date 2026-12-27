package com.muhaasib.app

import android.content.Context
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.assertIsOff
import androidx.compose.ui.test.isNotEnabled
import androidx.compose.ui.test.isToggleable
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performTextInput
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.ProductDto
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CategoriesRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.inventory.InventoryScreen
import com.muhaasib.app.ui.inventory.InventoryUiState
import com.muhaasib.app.ui.inventory.InventoryViewModel
import com.muhaasib.app.ui.inventory.ProductEditorDialog
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.theme.MuhaasibTheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withTimeout
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal
import java.util.concurrent.CopyOnWriteArrayList

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class InventoryProductUomTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val testDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var db: MuhaasibDatabase
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var authRepo: AuthRepository
    private lateinit var catalogueRepo: CatalogueAndInventoryRepository
    private lateinit var barcodeRepo: BarcodeRepository
    private lateinit var categoriesRepo: CategoriesRepository
    private lateinit var outboxRepo: OutboxRepository
    private lateinit var networkMonitor: NetworkMonitor
    private val createdViewModels = mutableListOf<InventoryViewModel>()

    private fun track(vm: InventoryViewModel): InventoryViewModel = vm.also { createdViewModels += it }

    @Before
    fun setup() {
        Dispatchers.setMain(testDispatcher)
        val context = ApplicationProvider.getApplicationContext<Context>()
        server = MockWebServer()
        server.start()
        val vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val sessionEventBus = SessionEventBus()
        val clock = FakeClockProvider()
        val cacheCoordinator = SessionCacheCoordinator()
        apiProvider = MuhaasibApiProvider(
            sessionVault,
            MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            TokenAuthenticator(sessionVault, deviceProvider, sessionEventBus),
        )
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        networkMonitor = NetworkMonitor(context)
        authRepo = AuthRepository(
            apiProvider, sessionVault, deviceProvider, db.branchDao(), db.syncMetadataDao(), db, clock, cacheCoordinator, testDispatcher,
        )
        catalogueRepo = CatalogueAndInventoryRepository(
            apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator, testDispatcher,
        )
        barcodeRepo = BarcodeRepository(
            apiProvider, db.barcodeCacheDao(), db.inventoryDao(), db.productDao(), db.syncMetadataDao(), clock, cacheCoordinator, testDispatcher,
        )
        categoriesRepo = CategoriesRepository(apiProvider, testDispatcher)
        outboxRepo = OutboxRepository(
            db = db,
            outboxDao = db.outboxDao(),
            provisionalInventoryDao = db.provisionalInventoryDao(),
            queueLimitCacheDao = db.queueLimitCacheDao(),
            customerDao = db.customerDao(),
            saleDao = db.saleDao(),
            branchDao = db.branchDao(),
            apiProvider = apiProvider,
            deviceIdentityProvider = deviceProvider,
            networkMonitor = networkMonitor,
            clock = clock,
        )
        runBlocking {
            db.branchDao().replaceAllWithSync(
                listOf(
                    BranchEntity(
                        id = "branch-1",
                        code = "SHP1",
                        name = "Main Shop",
                        address = null,
                        phone = null,
                        locationType = "Shop",
                        maintainsCashBalance = true,
                        holdsInventory = true,
                        isActive = true,
                        lastSyncedAtEpochMs = 1_700_000_000_000L,
                    ),
                ),
                1_700_000_000_000L,
                db.syncMetadataDao(),
            )
            sessionVault.saveNewSession(
                StoredSession(
                    accessToken = "tok",
                    refreshToken = "ref",
                    expiresAt = "2099-12-25T12:00:00Z",
                    userId = "u-1",
                    displayName = "Owner",
                    tenantId = "t-1",
                    activeBranchId = "branch-1",
                    branchIds = listOf("branch-1"),
                    allBranches = true,
                    isOwner = true,
                    permissions = listOf(BackendPermissions.INVENTORY_MANAGE),
                    deviceId = "dev-1",
                ),
            )
        }
    }

    @After
    fun tearDown() {
        try {
            createdViewModels.forEach { it.viewModelScope.cancel() }
            createdViewModels.clear()
            db.close()
            server.shutdown()
        } finally {
            Dispatchers.resetMain()
        }
    }

    @Test
    fun saveProduct_validatesAndSendsUomFieldsOnCreateUpdateAndClear() = runBlocking {
        val recordedRequests = CopyOnWriteArrayList<Pair<String, String>>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                return when {
                    path.startsWith("/api/categories") -> MockResponse().setBody("[]").addHeader("Content-Type", "application/json")
                    path.startsWith("/api/products/p-serial") && request.method == "GET" -> {
                        MockResponse()
                            .setBody(
                                """
                                {"id":"p-serial","name":"Phone","category":"Electronics","sellPrice":20000,"purchasePrice":15000,"gstRate":18,"isTaxable":true,"isActive":true,"isSerialized":true,"unitOfMeasure":"pcs","allowDecimalQty":false}
                                """.trimIndent(),
                            )
                            .addHeader("Content-Type", "application/json")
                    }
                    path.startsWith("/api/products") && request.method == "GET" -> {
                        MockResponse()
                            .setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                            .addHeader("Content-Type", "application/json")
                    }
                    path == "/api/products" && request.method == "POST" -> {
                        recordedRequests += "POST" to request.body.readUtf8()
                        MockResponse().setResponseCode(201).setBody("""{"id":"p-rice"}""").addHeader("Content-Type", "application/json")
                    }
                    path == "/api/products/p-rice" && request.method == "PATCH" -> {
                        recordedRequests += "PATCH" to request.body.readUtf8()
                        MockResponse().setResponseCode(204)
                    }
                    path.startsWith("/api/inventory") -> {
                        MockResponse()
                            .setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                            .addHeader("Content-Type", "application/json")
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = track(InventoryViewModel(authRepo, catalogueRepo, outboxRepo, networkMonitor, barcodeRepo, categoriesRepo))
        withTimeout(5_000) { vm.uiState.first { !it.isSyncing && it.canManageInventory && it.activeBranch?.id == "branch-1" } }

        // 1. Secondary unit without factor rejected
        vm.saveProduct(
            editingProductId = null,
            name = "Sugar",
            category = "Grocery",
            hsnCode = null,
            gstRateText = "5",
            isTaxable = true,
            purchasePriceText = "38",
            sellPriceText = "44",
            branchOverrideText = "",
            description = null,
            unitOfMeasure = "kg",
            allowDecimalQty = true,
            secondaryUnitOfMeasure = "bag",
            secondaryToBaseFactorText = "",
        )
        assertEquals("invalid_unit_conversion_factor", withTimeout(5_000) { vm.uiState.first { it.actionError != null } }.actionError?.code)
        vm.dismissActionError()
        withTimeout(5_000) { vm.uiState.first { it.actionError == null } }

        // 2. Wrong metric conversion factor rejected
        vm.saveProduct(
            editingProductId = null,
            name = "Sugar",
            category = "Grocery",
            hsnCode = null,
            gstRateText = "5",
            isTaxable = true,
            purchasePriceText = "38",
            sellPriceText = "44",
            branchOverrideText = "",
            description = null,
            unitOfMeasure = "kg",
            allowDecimalQty = true,
            secondaryUnitOfMeasure = "g",
            secondaryToBaseFactorText = "100",
        )
        assertEquals("invalid_unit_conversion_factor", withTimeout(5_000) { vm.uiState.first { it.actionError != null } }.actionError?.code)
        vm.dismissActionError()
        withTimeout(5_000) { vm.uiState.first { it.actionError == null } }

        // 3. Same secondary and base unit rejected
        vm.saveProduct(
            editingProductId = null,
            name = "Sugar",
            category = "Grocery",
            hsnCode = null,
            gstRateText = "5",
            isTaxable = true,
            purchasePriceText = "38",
            sellPriceText = "44",
            branchOverrideText = "",
            description = null,
            unitOfMeasure = "kg",
            allowDecimalQty = true,
            secondaryUnitOfMeasure = "kg",
            secondaryToBaseFactorText = "1",
        )
        assertEquals("invalid_unit_of_measure", withTimeout(5_000) { vm.uiState.first { it.actionError != null } }.actionError?.code)
        vm.dismissActionError()
        withTimeout(5_000) { vm.uiState.first { it.actionError == null } }

        // 4. Factor exceeding 3 decimal places rejected
        vm.saveProduct(
            editingProductId = null,
            name = "Sugar",
            category = "Grocery",
            hsnCode = null,
            gstRateText = "5",
            isTaxable = true,
            purchasePriceText = "38",
            sellPriceText = "44",
            branchOverrideText = "",
            description = null,
            unitOfMeasure = "kg",
            allowDecimalQty = true,
            secondaryUnitOfMeasure = "bag",
            secondaryToBaseFactorText = "12.3456",
        )
        assertEquals("invalid_unit_conversion_factor", withTimeout(5_000) { vm.uiState.first { it.actionError != null } }.actionError?.code)
        vm.dismissActionError()
        withTimeout(5_000) { vm.uiState.first { it.actionError == null } }

        // 5. Valid create sends full UoM payload
        vm.saveProduct(
            editingProductId = null,
            name = "Basmati Rice",
            category = "Grocery",
            hsnCode = "1006",
            gstRateText = "5",
            isTaxable = true,
            purchasePriceText = "70",
            sellPriceText = "90",
            branchOverrideText = "",
            description = null,
            unitOfMeasure = "kg",
            allowDecimalQty = true,
            secondaryUnitOfMeasure = "bag",
            secondaryToBaseFactorText = "25",
        )
        withTimeout(5_000) { vm.uiState.first { it.actionSuccessSeq == 1L } }
        val createJson = Json.parseToJsonElement(recordedRequests[0].second).jsonObject
        assertEquals("kg", createJson["unitOfMeasure"]?.jsonPrimitive?.content)
        assertTrue(createJson["allowDecimalQty"]?.jsonPrimitive?.boolean == true)
        assertEquals("bag", createJson["secondaryUnitOfMeasure"]?.jsonPrimitive?.content)
        assertEquals(0, BigDecimal(createJson["secondaryToBaseFactor"]!!.jsonPrimitive.content).compareTo(BigDecimal("25")))

        // 6. Edit clearing secondary unit sends clearSecondaryUnit = true
        vm.saveProduct(
            editingProductId = "p-rice",
            name = "Basmati Rice",
            category = "Grocery",
            hsnCode = "1006",
            gstRateText = "5",
            isTaxable = true,
            purchasePriceText = "70",
            sellPriceText = "90",
            branchOverrideText = "",
            description = null,
            unitOfMeasure = "kg",
            allowDecimalQty = true,
            secondaryUnitOfMeasure = null,
            secondaryToBaseFactorText = "",
            clearSecondaryUnit = true,
        )
        withTimeout(5_000) { vm.uiState.first { it.actionSuccessSeq == 2L } }
        val updateJson = Json.parseToJsonElement(recordedRequests[1].second).jsonObject
        assertEquals("kg", updateJson["unitOfMeasure"]?.jsonPrimitive?.content)
        assertTrue(updateJson["clearSecondaryUnit"]?.jsonPrimitive?.boolean == true)
        assertNull(updateJson["secondaryUnitOfMeasure"])

        // 7. Serialized product blocks enabling decimal quantities
        vm.loadProductDetailForEditor("p-serial")
        withTimeout(5_000) { vm.uiState.first { it.categoryManagement.editingProductDetail?.id == "p-serial" } }
        vm.saveProduct(
            editingProductId = "p-serial",
            name = "Phone",
            category = "Electronics",
            hsnCode = null,
            gstRateText = "18",
            isTaxable = true,
            purchasePriceText = "15000",
            sellPriceText = "20000",
            branchOverrideText = "",
            description = null,
            unitOfMeasure = "pcs",
            allowDecimalQty = true,
        )
        assertEquals(
            "serialized_product_decimal_not_allowed",
            withTimeout(5_000) { vm.uiState.first { it.actionError != null } }.actionError?.code,
        )
    }

    @Test
    fun productEditorDialog_allowsConfiguringBaseUnitDecimalsAndSecondaryUnit() {
        var savedUom: String? = null
        var savedAllowDecimal: Boolean? = null
        var savedSecondary: String? = null
        var savedFactor: String? = null
        var savedClearSecondary: Boolean? = null

        composeRule.setContent {
            MuhaasibTheme {
                ProductEditorDialog(
                    editingProduct = null,
                    editingProductDetail = null,
                    isLoadingDetail = false,
                    detailError = null,
                    onRetryLoadDetail = {},
                    availableCategories = emptyList(),
                    activeBranchName = null,
                    isSubmitting = false,
                    error = null,
                    onDismissError = {},
                    onDismiss = {},
                    onSave = { _, _, _, _, _, _, _, _, _, _, _, uom, allowDecimal, secUnit, secFactor, clearSec, _, _ ->
                        savedUom = uom
                        savedAllowDecimal = allowDecimal
                        savedSecondary = secUnit
                        savedFactor = secFactor
                        savedClearSecondary = clearSec
                    },
                )
            }
        }

        composeRule.onNodeWithText("Unit & Quantity").performScrollTo().assertIsDisplayed()
        composeRule.onNodeWithContentDescription("Show Base Unit * options").performScrollTo().performClick()
        composeRule.onNodeWithText("kg").performClick()

        composeRule.onNodeWithText("Built-in conversion available: g").performScrollTo().assertIsDisplayed()
        composeRule.onNodeWithText("Allow decimal quantities (e.g. 0.5 kg)").performScrollTo().assertIsDisplayed()
        composeRule.onAllNodes(isToggleable())[1].performScrollTo().performClick()

        composeRule.onNodeWithContentDescription("Show Secondary Unit (optional) options").performScrollTo().performClick()
        composeRule.onNodeWithText("bag").performClick()

        composeRule.onNodeWithText("1 bag equals how many kg? *").performScrollTo().performTextInput("25")
        composeRule.onNodeWithText("1 bag = 25 kg").performScrollTo().assertIsDisplayed()

        composeRule.onNodeWithText("Save").performClick()

        assertEquals("kg", savedUom)
        assertEquals(true, savedAllowDecimal)
        assertEquals("bag", savedSecondary)
        assertEquals("25", savedFactor)
        assertEquals(false, savedClearSecondary)
    }

    @Test
    fun productEditorDialog_disablesDecimalToggleForSerializedProduct() {
        val product = ProductCacheEntity(
            id = "p-ser",
            name = "Smartwatch",
            category = "Electronics",
            sellPrice = BigDecimal("10000"),
            purchasePrice = BigDecimal("8000"),
            gstRate = BigDecimal("18"),
            isTaxable = true,
            hsnCode = null,
            description = null,
            isActive = true,
            lastSyncedAtEpochMs = 1L,
            unitOfMeasure = "pcs",
            allowDecimalQty = false,
        )
        val detail = ProductDto(
            id = "p-ser",
            name = "Smartwatch",
            category = "Electronics",
            isSerialized = true,
            unitOfMeasure = "pcs",
            allowDecimalQty = false,
        )
        composeRule.setContent {
            MuhaasibTheme {
                ProductEditorDialog(
                    editingProduct = product,
                    editingProductDetail = detail,
                    isLoadingDetail = false,
                    detailError = null,
                    onRetryLoadDetail = {},
                    availableCategories = emptyList(),
                    activeBranchName = null,
                    isSubmitting = false,
                    error = null,
                    onDismissError = {},
                    onDismiss = {},
                    onSave = { _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _ -> },
                )
            }
        }

        composeRule.onNodeWithText("Serialized items must use whole-number quantities.")
            .performScrollTo()
            .assertIsDisplayed()
        composeRule.onNode(isToggleable() and isNotEnabled()).assertIsOff().assertIsNotEnabled()
    }

    @Test
    fun inventoryScreen_catalogueCardDisplaysUnitDecimalAndSecondaryConversion() {
        val product = ProductCacheEntity(
            id = "p-rice",
            name = "Basmati Rice",
            category = "Grocery",
            sellPrice = BigDecimal("90"),
            purchasePrice = BigDecimal("70"),
            gstRate = BigDecimal("5"),
            isTaxable = true,
            hsnCode = "1006",
            description = null,
            isActive = true,
            lastSyncedAtEpochMs = 1L,
            unitOfMeasure = "kg",
            allowDecimalQty = true,
            secondaryUnitOfMeasure = "bag",
            secondaryToBaseFactor = BigDecimal("25"),
        )
        composeRule.setContent {
            MuhaasibTheme {
                InventoryScreen(
                    state = InventoryUiState(
                        products = listOf(product),
                        canManageInventory = true,
                    ),
                    onSearchQueryChanged = {},
                    onCategorySelected = {},
                    onSync = {},
                    onDismissError = {},
                )
            }
        }

        composeRule.onNodeWithText("Catalogue (1)").performClick()
        composeRule.onNodeWithText("Unit: kg · Decimals · 1 bag = 25 kg").assertIsDisplayed()
    }
}
