package com.muhaasib.app

import android.content.Context
import androidx.compose.material3.Text
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.hasScrollAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollToNode
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.ShopProfilePayload
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BusinessSettingsRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.LedgerHubScreen
import com.muhaasib.app.ui.navigation.LedgerSubTab
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.navigation.MoreModulesScreen
import com.muhaasib.app.ui.theme.MuhaasibTheme
import kotlinx.coroutines.test.runTest
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal
import java.util.concurrent.TimeUnit

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class NavigationAndGeneratedApiTests {

    @get:Rule
    val composeRule = createComposeRule()

    private lateinit var server: MockWebServer
    private lateinit var vault: InMemoryKeyValueVault
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var db: MuhaasibDatabase
    private lateinit var clock: FakeClockProvider
    private lateinit var cacheCoordinator: SessionCacheCoordinator
    private lateinit var authRepo: AuthRepository

    @Before
    fun setUp() {
        server = MockWebServer()
        server.start()
        vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val sessionEventBus = SessionEventBus()
        cacheCoordinator = SessionCacheCoordinator()
        clock = FakeClockProvider()
        apiProvider = MuhaasibApiProvider(
            sessionVault = sessionVault,
            headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            tokenAuthenticator = TokenAuthenticator(sessionVault, deviceProvider, sessionEventBus),
        )
        val context = ApplicationProvider.getApplicationContext<Context>()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        authRepo = AuthRepository(
            apiProvider,
            sessionVault,
            deviceProvider,
            db.branchDao(),
            db.syncMetadataDao(),
            db,
            clock,
            cacheCoordinator,
        )
    }

    @After
    fun tearDown() {
        db.close()
        server.shutdown()
    }

    private fun sampleSession(
        isOwner: Boolean,
        permissions: List<String>,
        activeBranchId: String = "branch-1",
    ) = StoredSession(
        accessToken = "tok",
        refreshToken = "t1.r",
        expiresAt = "2026-12-24T12:00:00Z",
        userId = if (isOwner) "u-owner" else "u-worker",
        displayName = if (isOwner) "Owner" else "Worker",
        tenantId = "t-1",
        allBranches = isOwner,
        branchIds = listOf("branch-1", "branch-2"),
        permissions = permissions,
        isOwner = isOwner,
        deviceId = "dev-1",
        activeBranchId = activeBranchId,
    )

    @Test
    fun moduleCatalog_enforcesOwnerAndLivePermissionGating() {
        assertTrue(ModuleCatalog.visibleModules(null).isEmpty())
        assertTrue(ModuleCatalog.visibleGroups(null).isEmpty())

        val ownerIds = ModuleCatalog.visibleModules(sampleSession(isOwner = true, permissions = emptyList())).map { it.id }.toSet()
        assertEquals(ModuleId.entries.toSet(), ownerIds)

        val defaultWorkerPerms = listOf(
            BackendPermissions.POS_CHECKOUT,
            "sales:discount:apply",
            "sales:read:any-branch",
            BackendPermissions.INVENTORY_MANAGE,
            BackendPermissions.PURCHASES_MANAGE,
            BackendPermissions.EXPENSES_MANAGE,
            BackendPermissions.WASOOLI_COLLECT,
        )
        val workerIds = ModuleCatalog.visibleModules(sampleSession(isOwner = false, permissions = defaultWorkerPerms)).map { it.id }.toSet()
        assertFalse(ModuleId.APPROVALS in workerIds)
        assertFalse(ModuleId.EMPLOYEE_ADVANCES in workerIds)
        assertFalse(ModuleId.DIAGNOSTICS in workerIds)
        assertFalse(ModuleId.REPORTS in workerIds)
        assertFalse(ModuleId.OPENING_BALANCES in workerIds)
        assertFalse(ModuleId.SETUP_ADMIN in workerIds)
        assertTrue(ModuleId.CASH in workerIds)
        assertTrue(ModuleId.EXPENSES in workerIds)
        assertTrue(ModuleId.SUPPLIERS_PURCHASES in workerIds)
        assertTrue(ModuleId.TRANSFERS in workerIds)
        assertTrue(ModuleId.WARRANTIES in workerIds)
        assertTrue(ModuleId.WASOOLI in workerIds)
        assertTrue(ModuleId.SAVINGS in workerIds)
        assertTrue(ModuleId.SYNC_QUEUE in workerIds)
        assertTrue(ModuleId.ACCOUNT_SETTINGS in workerIds)

        val strippedWorkerGroups = ModuleCatalog.visibleGroups(sampleSession(isOwner = false, permissions = emptyList()))
        val strippedIds = strippedWorkerGroups.flatMap { it.second }.map { it.id }.toSet()
        assertEquals(setOf(ModuleId.SYNC_QUEUE, ModuleId.ACCOUNT_SETTINGS), strippedIds)
        assertTrue(strippedWorkerGroups.all { it.second.isNotEmpty() })

        val profitWorkerIds = ModuleCatalog.visibleModules(
            sampleSession(
                isOwner = false,
                permissions = listOf(
                    BackendPermissions.REPORTS_PROFIT_VIEW,
                    BackendPermissions.SETTINGS_MANAGE,
                    BackendPermissions.USERS_MANAGE,
                    BackendPermissions.BRANCHES_MANAGE,
                ),
            ),
        ).map { it.id }.toSet()
        assertTrue(ModuleId.REPORTS in profitWorkerIds)
        assertFalse(ModuleId.OPENING_BALANCES in profitWorkerIds)
        assertFalse(ModuleId.ADMIN_ACCESS in profitWorkerIds)
        assertFalse(ModuleId.LIABILITIES in profitWorkerIds)
        assertFalse(ModuleId.DOCUMENTS in profitWorkerIds)
        assertFalse(ModuleId.KEY_MANAGEMENT in profitWorkerIds)
        assertFalse(ModuleId.SETUP_ADMIN in profitWorkerIds)
        assertFalse(ModuleId.APPROVALS in profitWorkerIds)
        assertFalse(ModuleId.DIAGNOSTICS in profitWorkerIds)
    }

    @Test
    fun generatedSettingsApi_handlesGet204Malformed404AndPatch204() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true, permissions = listOf(BackendPermissions.SETTINGS_MANAGE)))
        val repo = BusinessSettingsRepository(apiProvider, authRepo)

        // 200 OK JSON body
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"shopName":"Apex Store","gstin":"27ABCDE1234F1Z5","phone":"9999988888"}""",
            ),
        )
        val okRes = repo.getShopProfile()
        assertTrue(okRes is AppResult.Success)
        val loaded = (okRes as AppResult.Success).value
        assertEquals("Apex Store", loaded.shopName)
        assertEquals("27ABCDE1234F1Z5", loaded.gstin)
        assertEquals("/api/settings/shop_profile", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        // 204 empty response
        server.enqueue(MockResponse().setResponseCode(204))
        val emptyRes = repo.getShopProfile()
        assertTrue(emptyRes is AppResult.Success)
        assertEquals("", (emptyRes as AppResult.Success).value.shopName)
        server.takeRequest(5, TimeUnit.SECONDS)

        // 404 falls back to public profile
        server.enqueue(MockResponse().setResponseCode(404))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"name":"Public Name"}"""))
        val fallbackRes = repo.getShopProfile()
        assertTrue(fallbackRes is AppResult.Success)
        assertEquals("Public Name", (fallbackRes as AppResult.Success).value.shopName)
        server.takeRequest(5, TimeUnit.SECONDS)
        server.takeRequest(5, TimeUnit.SECONDS)

        // Malformed JSON returns invalid_response failure (does not crash)
        server.enqueue(MockResponse().setResponseCode(200).setBody("{not-valid-json"))
        val badRes = repo.getShopProfile()
        assertTrue(badRes is AppResult.Failure)
        assertEquals("invalid_response", (badRes as AppResult.Failure).error.code)
        server.takeRequest(5, TimeUnit.SECONDS)

        // PATCH sends JSON body via JsonElementAnyConverterFactory and succeeds on 204
        server.enqueue(MockResponse().setResponseCode(204))
        val patchRes = repo.updateShopProfile(ShopProfilePayload(shopName = "Updated Store", phone = "9876543210"))
        assertTrue(patchRes is AppResult.Success)
        val patchReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("PATCH", patchReq.method)
        assertEquals("/api/settings/shop_profile", patchReq.path)
        assertTrue(patchReq.getHeader("Content-Type").orEmpty().startsWith("application/json"))
        val bodyText = patchReq.body.readUtf8()
        assertTrue(bodyText.contains("Updated Store"))
        assertTrue(bodyText.contains("9876543210"))
    }

    @Test
    fun generatedPurchasesApi_pinsExplicitBranchHeaderAndIdempotencyKey() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true, permissions = emptyList(), activeBranchId = "branch-active"))
        val catRepo = CatalogueAndInventoryRepository(
            apiProvider,
            db.productDao(),
            db.inventoryDao(),
            db.syncMetadataDao(),
            clock,
            cacheCoordinator,
        )

        server.enqueue(
            MockResponse().setResponseCode(201).setBody(
                """{"purchaseId":"pur-1","newStockQty":12,"newWeightedAvgCost":100.00}""",
            ),
        )
        server.enqueue(
            MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""),
        )

        val res = catRepo.stockIn(
            branchId = "branch-pinned",
            productId = "prod-1",
            qty = BigDecimal("5"),
            purchaseRate = BigDecimal("100.00"),
            supplierName = "Supplier A",
            supplierPhone = "9999900000",
            supplierInvoiceNo = "INV-1",
            idempotencyKey = "idem-pur-1",
        )
        assertTrue(res is AppResult.Success)
        val req = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("POST", req.method)
        assertEquals("/api/purchases", req.path)
        assertEquals("branch-pinned", req.getHeader("X-Branch-Id"))
        assertEquals("idem-pur-1", req.getHeader("Idempotency-Key"))
    }

    @Test
    fun moreModulesScreen_hidesOwnerModulesFromWorker_andReusesCopyErrorDetails() {
        var session by mutableStateOf(
            sampleSession(
                isOwner = false,
                permissions = listOf(BackendPermissions.EXPENSES_MANAGE, BackendPermissions.PURCHASES_MANAGE),
            ),
        )
        val openedRoutes = mutableListOf<String>()

        composeRule.setContent {
            MuhaasibTheme {
                MoreModulesScreen(
                    session = session,
                    onOpenRoute = { openedRoutes.add(it) },
                    error = ApiError(code = "test_error", message = "Hub load error", correlationId = "corr-hub-1"),
                )
            }
        }

        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
        assertEquals(0, composeRule.onAllNodesWithText("Approvals").fetchSemanticsNodes().size)
        assertEquals(0, composeRule.onAllNodesWithText("Employee Advances").fetchSemanticsNodes().size)
        assertEquals(0, composeRule.onAllNodesWithText("Setup / Admin").fetchSemanticsNodes().size)
        assertEquals(0, composeRule.onAllNodesWithText("Diagnostics").fetchSemanticsNodes().size)
        assertEquals(0, composeRule.onAllNodesWithText("Reports").fetchSemanticsNodes().size)
        composeRule.onNodeWithText("Expenses").assertIsDisplayed()
        composeRule.onNode(hasScrollAction()).performScrollToNode(hasText("Settings & Account"))
        composeRule.onNodeWithText("Settings & Account").performClick()
        assertEquals(listOf(AppRoutes.SETTINGS), openedRoutes)

        // Switching to Owner reveals owner-only modules
        composeRule.runOnIdle {
            session = sampleSession(isOwner = true, permissions = emptyList())
        }
        composeRule.waitForIdle()
        composeRule.onNode(hasScrollAction()).performScrollToNode(hasText("Approvals"))
        composeRule.onNodeWithText("Approvals").assertIsDisplayed()
        composeRule.onNode(hasScrollAction()).performScrollToNode(hasText("Diagnostics"))
        composeRule.onNodeWithText("Diagnostics").assertIsDisplayed()
    }

    @Test
    fun ledgerHubScreen_switchesBetweenCustomersAndSales() {
        var selected by mutableStateOf(LedgerSubTab.CUSTOMERS)
        composeRule.setContent {
            MuhaasibTheme {
                LedgerHubScreen(
                    selectedTab = selected,
                    onSelectTab = { selected = it },
                    customersContent = { Text("Customers Pane") },
                    salesContent = { Text("Sales Pane") },
                )
            }
        }

        composeRule.onNodeWithText("Customers Pane").assertIsDisplayed()
        composeRule.onNodeWithText("Sales").performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Sales Pane").assertIsDisplayed()
    }
}
