package com.muhaasib.app

import android.content.Context
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.CategoryAttributeDto
import com.muhaasib.app.api.generated.models.CategoryDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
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
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CategoriesRepository
import com.muhaasib.app.data.repository.CategoryAttributeDataTypes
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.data.repository.parseAllowedAttributeValues
import com.muhaasib.app.ui.inventory.CategoryAttributeDraft
import com.muhaasib.app.ui.inventory.CategoryManagementState
import com.muhaasib.app.ui.inventory.InventoryScreen
import com.muhaasib.app.ui.inventory.InventoryUiState
import com.muhaasib.app.ui.inventory.InventoryViewModel
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.theme.MuhaasibTheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withTimeout
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.util.concurrent.CopyOnWriteArrayList

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class CategoriesRepositoryAndViewModelTests {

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

    private fun sampleCategoryJson(id: String = "cat-1", name: String = "Mixer Grinder", isActive: Boolean = true): String = """
        {
          "id": "$id",
          "name": "$name",
          "description": "Kitchen mixer grinders",
          "isActive": $isActive,
          "attributes": [
            {
              "id": "attr-1",
              "key": "wattage",
              "name": "Wattage",
              "dataType": "number",
              "isRequired": true,
              "unit": "W",
              "allowedValues": [],
              "sortOrder": 0
            },
            {
              "id": "attr-2",
              "key": "color",
              "name": "Colour",
              "dataType": "enum",
              "isRequired": false,
              "unit": null,
              "allowedValues": ["White", "Black"],
              "sortOrder": 1
            }
          ]
        }
    """.trimIndent()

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
                    expiresAt = "2026-12-25T12:00:00Z",
                    userId = "u-1",
                    displayName = "Manager",
                    tenantId = "t-1",
                    activeBranchId = "branch-1",
                    branchIds = listOf("branch-1"),
                    allBranches = true,
                    isOwner = false,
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
    fun parseAllowedAttributeValues_trimsAndDeduplicatesCaseInsensitively() {
        assertEquals(listOf("Steel", "Copper", "Brass"), parseAllowedAttributeValues(" Steel, steel , Copper\nBrass, "))
        assertTrue(parseAllowedAttributeValues("  ,  ").isEmpty())
    }

    @Test
    fun repository_callsAllFourCategoriesEndpoints() = runTest {
        val methods = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                methods += "${request.method} ${request.path}"
                return when {
                    request.method == "GET" && request.path!!.startsWith("/api/categories/cat-1") ->
                        MockResponse().setResponseCode(200).setBody(sampleCategoryJson())
                    request.method == "GET" && request.path!!.startsWith("/api/categories") ->
                        MockResponse().setResponseCode(200).setBody("[${sampleCategoryJson()}]")
                    request.method == "POST" && request.path == "/api/categories" ->
                        MockResponse().setResponseCode(201).setBody("""{"id":"cat-2"}""")
                    request.method == "PATCH" && request.path == "/api/categories/cat-1" ->
                        MockResponse().setResponseCode(204)
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val listRes = categoriesRepo.listCategories(isActive = true, search = "Mixer")
        assertTrue(listRes is AppResult.Success)
        assertEquals(1, (listRes as AppResult.Success).value.size)

        val getRes = categoriesRepo.getCategoryById("cat-1")
        assertTrue(getRes is AppResult.Success)
        assertEquals(2, (getRes as AppResult.Success).value.attributes?.size)

        val createRes = categoriesRepo.createCategory(name = "Pressure Cooker", description = "Aluminium")
        assertTrue(createRes is AppResult.Success)
        assertEquals("cat-2", (createRes as AppResult.Success).value.id)

        val updateRes = categoriesRepo.updateCategory(id = "cat-1", isActive = false)
        assertTrue(updateRes is AppResult.Success)
        assertEquals(4, methods.size)
    }

    @Test
    fun viewModel_validatesAttributesAndSavesProductWithCategoryAttrs() = runBlocking {
        val recordedBodies = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when {
                request.method == "GET" && request.path!!.startsWith("/api/products?") ->
                    MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                request.method == "GET" && request.path!!.startsWith("/api/inventory?") ->
                    MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                request.method == "GET" && request.path!!.startsWith("/api/categories") ->
                    MockResponse().setResponseCode(200).setBody("[${sampleCategoryJson()}]")
                request.method == "POST" && request.path == "/api/categories" -> {
                    recordedBodies += request.body.readUtf8()
                    MockResponse().setResponseCode(201).setBody("""{"id":"cat-2"}""")
                }
                request.method == "POST" && request.path == "/api/products" -> {
                    recordedBodies += request.body.readUtf8()
                    MockResponse().setResponseCode(201).setBody("""{"id":"prod-new"}""")
                }
                else -> MockResponse().setResponseCode(404)
            }
        }

        val vm = track(InventoryViewModel(authRepo, catalogueRepo, outboxRepo, networkMonitor, barcodeRepo, categoriesRepo))
        withTimeout(5_000) {
            vm.uiState.first { !it.isSyncing && it.categoryManagement.categories.isNotEmpty() }
        }

        // Enum without allowed values fails validation
        vm.saveCategory(
            editingId = null,
            name = "Cooktop",
            description = "",
            isActive = true,
            attributes = listOf(
                CategoryAttributeDraft(name = "Burners", dataType = CategoryAttributeDataTypes.ENUM, allowedValues = emptyList()),
            ),
        )
        val enumErr = withTimeout(5_000) { vm.uiState.first { it.actionError?.code == "validation_error" } }
        assertEquals("validation_error", enumErr.actionError?.code)
        vm.dismissActionError()
        withTimeout(5_000) { vm.uiState.first { it.actionError == null } }

        // Duplicate derived keys fail validation
        vm.saveCategory(
            editingId = null,
            name = "Cooktop",
            description = "",
            isActive = true,
            attributes = listOf(
                CategoryAttributeDraft(name = "Body Material", dataType = CategoryAttributeDataTypes.TEXT),
                CategoryAttributeDraft(name = "Body Material!", dataType = CategoryAttributeDataTypes.TEXT),
            ),
        )
        val dupErr = withTimeout(5_000) { vm.uiState.first { it.actionError?.code == "validation_error" } }
        assertEquals("validation_error", dupErr.actionError?.code)

        // Valid category create succeeds and preserves comma-containing enum option as a single token
        vm.saveCategory(
            editingId = null,
            name = "Cooktop",
            description = "Gas & Induction",
            isActive = true,
            attributes = listOf(
                CategoryAttributeDraft(
                    name = "Fuel Type",
                    dataType = CategoryAttributeDataTypes.ENUM,
                    isRequired = true,
                    allowedValues = listOf("Red, White", "Induction"),
                ),
            ),
        )
        withTimeout(5_000) { vm.uiState.first { it.categoryManagement.actionSuccessSeq == 1L } }
        assertTrue(recordedBodies.first().contains("\"Red, White\""))

        // Product save passes categoryId and attributeValues
        vm.saveProduct(
            editingProductId = null,
            name = "Prestige Trio 750W",
            category = "Mixer Grinder",
            hsnCode = "8509",
            gstRateText = "18",
            isTaxable = true,
            purchasePriceText = "2500",
            sellPriceText = "3400",
            branchOverrideText = "",
            description = "3 jars",
            categoryId = "cat-1",
            attributeValues = mapOf("wattage" to "750", "color" to " "),
        )
        withTimeout(5_000) { vm.uiState.first { it.actionSuccessSeq == 1L } }
        val productPayload = recordedBodies.last()
        assertTrue(productPayload.contains("\"categoryId\":\"cat-1\""))
        assertTrue(productPayload.contains("\"wattage\":\"750\""))
        assertTrue(!productPayload.contains("\"color\""))
    }

    @Test
    @Config(qualifiers = "w411dp-h915dp")
    fun inventoryScreen_categoriesTabRendersCategoriesAndErrorCopyButton() {
        val cat = CategoryDto(
            id = "cat-1",
            name = "Pressure Cooker",
            description = "Hard anodised & steel",
            isActive = true,
            attributes = listOf(
                CategoryAttributeDto(
                    id = "a-1",
                    key = "capacity",
                    name = "Capacity",
                    dataType = CategoryAttributeDataTypes.NUMBER,
                    isRequired = true,
                    unit = "L",
                ),
            ),
        )
        composeRule.setContent {
            MuhaasibTheme {
                InventoryScreen(
                    state = InventoryUiState(
                        canManageInventory = true,
                        categoryManagement = CategoryManagementState(
                            categories = listOf(cat),
                            error = ApiError(code = "network_error", message = "Could not load categories."),
                        ),
                    ),
                    onSearchQueryChanged = {},
                    onCategorySelected = {},
                    onSync = {},
                    onDismissError = {},
                )
            }
        }
        composeRule.onNodeWithText("Categories (1)").performClick()
        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
        composeRule.onNodeWithText("Pressure Cooker").assertIsDisplayed()
        composeRule.onNodeWithText("Capacity * (L) • number").assertIsDisplayed()
    }
}
