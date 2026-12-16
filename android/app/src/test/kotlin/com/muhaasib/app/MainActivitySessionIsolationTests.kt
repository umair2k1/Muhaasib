package com.muhaasib.app

import android.content.Context
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsEnabled
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.hasScrollAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollToNode
import androidx.compose.ui.test.performTextInput
import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import androidx.room.Room
import androidx.test.core.app.ActivityScenario
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.CustomerDetailDto
import com.muhaasib.app.api.generated.models.SaleDetailDto
import com.muhaasib.app.api.generated.models.SaleSummaryDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.DatabaseKeyManager
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.DeviceRepository
import com.muhaasib.app.data.repository.PendingPaymentCoordinator
import com.muhaasib.app.data.repository.PosAndSalesRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.components.PendingPaymentDraft
import com.muhaasib.app.ui.customers.CustomerAccountView
import com.muhaasib.app.ui.customers.CustomersScreen
import com.muhaasib.app.ui.customers.CustomersUiState
import com.muhaasib.app.ui.customers.CustomersViewModel
import com.muhaasib.app.ui.inventory.InventoryViewModel
import com.muhaasib.app.ui.login.LoginViewModel
import com.muhaasib.app.ui.pos.PosViewModel
import com.muhaasib.app.ui.sales.SalesScreen
import com.muhaasib.app.ui.sales.SalesUiState
import com.muhaasib.app.ui.sales.SalesViewModel
import com.muhaasib.app.ui.session.SessionViewModel
import com.muhaasib.app.ui.settings.SettingsViewModel
import com.muhaasib.app.ui.theme.MuhaasibTheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withTimeout
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotSame
import org.junit.Assert.assertSame
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class MainActivitySessionIsolationTests {

    @get:Rule
    val composeRule = createAndroidComposeRule<ComponentActivity>()

    private val mainDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var context: Context
    private lateinit var db: MuhaasibDatabase
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var clock: FakeClockProvider
    private lateinit var authRepo: AuthRepository
    private lateinit var catalogueRepo: CatalogueAndInventoryRepository
    private lateinit var customerRepo: CustomerRepository
    private lateinit var salesRepo: PosAndSalesRepository
    private lateinit var deviceRepo: DeviceRepository
    private lateinit var databaseKeyManager: DatabaseKeyManager
    private lateinit var networkMonitor: NetworkMonitor
    private lateinit var sessionEventBus: SessionEventBus
    private lateinit var cacheCoordinator: SessionCacheCoordinator
    private lateinit var paymentCoordinator: PendingPaymentCoordinator

    @Before
    fun setUp() {
        Dispatchers.setMain(mainDispatcher)
        server = MockWebServer()
        server.start()
        context = ApplicationProvider.getApplicationContext()
        val vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        sessionEventBus = SessionEventBus()
        cacheCoordinator = SessionCacheCoordinator()
        paymentCoordinator = PendingPaymentCoordinator(sessionVault)
        apiProvider = MuhaasibApiProvider(
            sessionVault,
            MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            TokenAuthenticator(sessionVault, deviceProvider, sessionEventBus),
        )
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        clock = FakeClockProvider()
        databaseKeyManager = DatabaseKeyManager(vault, JceAesGcmWrappingCipher())
        networkMonitor = NetworkMonitor(context)
        authRepo = AuthRepository(apiProvider, sessionVault, deviceProvider, db.branchDao(), db.syncMetadataDao(), db, clock, cacheCoordinator)
        catalogueRepo = CatalogueAndInventoryRepository(apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        salesRepo = PosAndSalesRepository(apiProvider, db.saleDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        deviceRepo = DeviceRepository(apiProvider)
    }

    @After
    fun tearDown() {
        db.close()
        server.shutdown()
        Dispatchers.resetMain()
    }

    private fun testVmFactory(): ViewModelProvider.Factory = object : ViewModelProvider.Factory {
        @Suppress("UNCHECKED_CAST")
        override fun <T : ViewModel> create(modelClass: Class<T>): T = when (modelClass) {
            SessionViewModel::class.java -> SessionViewModel(authRepo, networkMonitor, sessionEventBus) as T
            LoginViewModel::class.java -> LoginViewModel(authRepo) as T
            PosViewModel::class.java -> PosViewModel(authRepo, catalogueRepo, customerRepo, salesRepo, clock, networkMonitor) as T
            CustomersViewModel::class.java -> CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor) as T
            SalesViewModel::class.java -> SalesViewModel(authRepo, salesRepo, paymentCoordinator, networkMonitor) as T
            InventoryViewModel::class.java -> InventoryViewModel(authRepo, catalogueRepo, networkMonitor) as T
            SettingsViewModel::class.java -> SettingsViewModel(authRepo, deviceRepo, databaseKeyManager) as T
            else -> throw IllegalArgumentException("Unexpected ViewModel: ${modelClass.name}")
        }
    }

    @Test
    fun sameActivity_clearsSelectedSaleAndOwnerDevicesWhenSwitchingFromOwnerToWorker() {
        var currentUserIsOwner = true
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val p = request.path?.substringBefore('?')
                return when (p) {
                    "/api/tenant/public-profile" -> MockResponse().setResponseCode(404)
                    "/api/auth/login" -> if (currentUserIsOwner) {
                        MockResponse().setResponseCode(200).setBody(
                            """{"accessToken":"tok-owner","refreshToken":"t1.ro","expiresAt":"2026-12-16T12:00:00+00:00","userId":"u-owner","displayName":"Owner A","tenantId":"t-1","allBranches":true,"branchIds":["shop-1"],"permissions":["pos:checkout","settings:manage"],"isOwner":true,"deviceId":"dev-owner"}""",
                        )
                    } else {
                        MockResponse().setResponseCode(200).setBody(
                            """{"accessToken":"tok-worker","refreshToken":"t1.rw","expiresAt":"2026-12-16T12:00:00+00:00","userId":"u-worker","displayName":"Worker B","tenantId":"t-1","allBranches":false,"branchIds":["shop-1"],"permissions":["pos:checkout"],"isOwner":false,"deviceId":"dev-worker"}""",
                        )
                    }
                    "/api/auth/logout" -> MockResponse().setResponseCode(204)
                    "/api/branches" -> MockResponse().setResponseCode(200).setBody(
                        """[{"id":"shop-1","code":"S01","name":"Main Shop","isActive":true,"locationType":"Shop","maintainsCashBalance":true,"holdsInventory":true}]""",
                    )
                    "/api/sales" -> if (currentUserIsOwner) {
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"sale-a","invoiceNumber":"INV-A1","saleDate":"2026-12-16T09:00:00+00:00","customerName":"Owner Client","grandTotal":450.00,"amountPaid":150.00,"balance":300.00,"status":"Active","invoiceType":"TaxInvoice","paymentMode":"Cash","branchId":"shop-1"}],"totalCount":1,"page":1,"pageSize":100}""",
                        )
                    } else {
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    }
                    "/api/sales/sale-a" -> MockResponse().setResponseCode(200).setBody(
                        """{"id":"sale-a","invoiceNumber":"INV-A1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","customerName":"Owner Client","grandTotal":450.00,"discount":0.00,"amountPaid":150.00,"balance":300.00,"status":"Active","items":[],"payments":[],"branchId":"shop-1"}""",
                    )
                    "/api/devices" -> if (currentUserIsOwner) {
                        MockResponse().setResponseCode(200).setBody(
                            """[{"id":"dev-row-1","deviceId":"dev-owner-secret","friendlyName":"Owner-Managed-Terminal","platform":"Android","status":"Approved"}]""",
                        )
                    } else {
                        MockResponse().setResponseCode(403).setBody("""{"code":"forbidden","title":"Owner role required."}""")
                    }
                    else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                }
            }
        }

        val vmFactory = testVmFactory()
        val bindings = RootScreenBindings(
            loginViewModel = { ViewModelProvider(composeRule.activity, vmFactory)[LoginViewModel::class.java] },
            posViewModel = { owner -> ViewModelProvider(owner, vmFactory)[PosViewModel::class.java] },
            customersViewModel = { owner -> ViewModelProvider(owner, vmFactory)[CustomersViewModel::class.java] },
            salesViewModel = { owner -> ViewModelProvider(owner, vmFactory)[SalesViewModel::class.java] },
            inventoryViewModel = { owner -> ViewModelProvider(owner, vmFactory)[InventoryViewModel::class.java] },
            settingsViewModel = { owner -> ViewModelProvider(owner, vmFactory)[SettingsViewModel::class.java] },
        )
        val sessionViewModel = ViewModelProvider(composeRule.activity, vmFactory)[SessionViewModel::class.java]
        val sessionStoreHolder = ViewModelProvider(composeRule.activity)[SessionScopedViewModelStoreHolder::class.java]

        composeRule.activity.runOnUiThread {
            composeRule.activity.setContent {
                MuhaasibTheme {
                    MuhaasibRoot(
                        sessionViewModel = sessionViewModel,
                        sessionStoreHolder = sessionStoreHolder,
                        bindings = bindings,
                    )
                }
            }
        }

        // 1. Owner A signs in -> opens Sales tab -> opens Sale INV-A1 detail -> checks Admin devices -> leaves INV-A1 open across logout
        runBlocking { authRepo.login("owner@apex.com", "Pass123!") }
        composeRule.waitUntil(5_000) { composeRule.onAllNodesWithText("Sales").fetchSemanticsNodes().isNotEmpty() }

        composeRule.onNodeWithText("Sales").performClick()
        composeRule.waitUntil(5_000) { composeRule.onAllNodesWithText("INV-A1").fetchSemanticsNodes().isNotEmpty() }
        composeRule.onNodeWithText("INV-A1").performClick()
        composeRule.waitUntil(5_000) { composeRule.onAllNodesWithText("Sale INV-A1").fetchSemanticsNodes().isNotEmpty() }
        composeRule.onNodeWithText("Sale INV-A1").assertIsDisplayed()

        // Close dialog briefly to inspect Admin tab, load Owner-Managed-Terminal, then switch back and re-open Sale INV-A1
        composeRule.onNodeWithText("Close").performClick()
        composeRule.onNodeWithText("Admin").performClick()
        composeRule.waitUntil(5_000) {
            composeRule.onAllNodes(hasScrollAction()).fetchSemanticsNodes().isNotEmpty()
        }
        composeRule.waitForIdle()
        val settingsVm = ViewModelProvider(
            sessionStoreHolder.ownerFor(sessionVault.currentGeneration(), composeRule.activity),
            vmFactory,
        )[SettingsViewModel::class.java]
        composeRule.waitUntil(5_000) {
            settingsVm.uiState.value.devices.any { it.friendlyName == "Owner-Managed-Terminal" }
        }
        composeRule.onNode(hasScrollAction()).performScrollToNode(hasText("Owner-Managed-Terminal"))
        composeRule.onNodeWithText("Owner-Managed-Terminal").assertIsDisplayed()

        composeRule.onNodeWithText("Sales").performClick()
        composeRule.onNodeWithText("INV-A1").performClick()
        composeRule.waitUntil(5_000) { composeRule.onAllNodesWithText("Sale INV-A1").fetchSemanticsNodes().isNotEmpty() }
        val ownerSalesVm = ViewModelProvider(sessionStoreHolder.ownerFor(sessionVault.currentGeneration(), composeRule.activity), vmFactory)[SalesViewModel::class.java]
        assertEquals("sale-a", ownerSalesVm.uiState.value.selectedSale?.id)

        // 2. Sign out Owner A -> sign in Worker B in the SAME Activity!
        runBlocking { authRepo.logout() }
        composeRule.waitUntil(5_000) { composeRule.onAllNodesWithText("Sign In").fetchSemanticsNodes().isNotEmpty() }

        currentUserIsOwner = false
        runBlocking { authRepo.login("worker@apex.com", "Pass123!") }
        composeRule.waitUntil(5_000) { composeRule.onAllNodesWithText("Sales").fetchSemanticsNodes().isNotEmpty() }

        // 3. Worker B opens Sales & Admin -> zero Owner A sale detail or Owner A device rows retained!
        composeRule.onNodeWithText("Sales").performClick()
        composeRule.waitForIdle()
        assertEquals(0, composeRule.onAllNodesWithText("Sale INV-A1").fetchSemanticsNodes().size)

        composeRule.onNodeWithText("Admin").performClick()
        composeRule.waitForIdle()
        assertEquals(0, composeRule.onAllNodesWithText("Owner-Managed-Terminal").fetchSemanticsNodes().size)
        composeRule.onNodeWithText("Only Owner accounts can list, approve, reject, or revoke devices.").assertIsDisplayed()
    }

    @Test
    fun activityRecreation_retainsSessionStoreAcrossConfigChange_andClearsOnSignOut() {
        val scenario = ActivityScenario.launch(ComponentActivity::class.java)
        try {
            val vmFactory = testVmFactory()
            var firstStoreOwnerVm: PosViewModel? = null
            scenario.onActivity { activity ->
                val holder = ViewModelProvider(activity)[SessionScopedViewModelStoreHolder::class.java]
                val owner = holder.ownerFor(1L, activity)
                firstStoreOwnerVm = ViewModelProvider(owner, vmFactory)[PosViewModel::class.java]
                firstStoreOwnerVm!!.onDiscountChanged("25")
            }

            // Simulate configuration change (Activity recreation while same sessionGeneration=1)
            scenario.recreate()
            scenario.onActivity { activity ->
                val holder = ViewModelProvider(activity)[SessionScopedViewModelStoreHolder::class.java]
                val ownerAfterRotation = holder.ownerFor(1L, activity)
                val vmAfterRotation = ViewModelProvider(ownerAfterRotation, vmFactory)[PosViewModel::class.java]
                assertSame("Session ViewModel must survive Activity configuration change", firstStoreOwnerVm, vmAfterRotation)
                val restoredDiscount = runBlocking {
                    withTimeout(5_000) { vmAfterRotation.uiState.first { it.invoiceDiscountText == "25" } }
                }.invoiceDiscountText
                assertEquals("25", restoredDiscount)

                // Clearing on sign-out creates a fresh ViewModel for the next session
                holder.clear()
                val nextSessionOwner = holder.ownerFor(2L, activity)
                val nextSessionVm = ViewModelProvider(nextSessionOwner, vmFactory)[PosViewModel::class.java]
                assertNotSame("Sign-out must clear ViewModelStore for next session", vmAfterRotation, nextSessionVm)
                val freshDiscount = runBlocking {
                    withTimeout(5_000) { nextSessionVm.uiState.first() }
                }.invoiceDiscountText
                assertEquals("0", freshDiscount)
            }
        } finally {
            scenario.close()
        }
    }

    @Test
    fun customersAndSalesScreens_hidePaymentForVoidedSales_disableRetriesWhileSubmitting_andShowDialogErrors() {
        val voidedSale = SaleSummaryDto(
            id = "sale-voided",
            invoiceNumber = "INV-VOID",
            saleDate = java.time.OffsetDateTime.parse("2026-12-16T09:00:00Z"),
            grandTotal = BigDecimal("300.00"),
            amountPaid = BigDecimal.ZERO,
            balance = BigDecimal("300.00"),
            status = "Voided",
            invoiceType = "TaxInvoice",
        )
        val activeSale = SaleSummaryDto(
            id = "sale-active",
            invoiceNumber = "INV-ACT",
            saleDate = java.time.OffsetDateTime.parse("2026-12-16T09:00:00Z"),
            grandTotal = BigDecimal("300.00"),
            amountPaid = BigDecimal.ZERO,
            balance = BigDecimal("300.00"),
            status = "Active",
            invoiceType = "TaxInvoice",
        )
        var custState by mutableStateOf(
            CustomersUiState(
                isSubmittingPayment = true,
                selectedAccount = CustomerAccountView(
                    detail = CustomerDetailDto(id = "c1", name = "Ali", currentCreditBalance = BigDecimal("300.00")),
                    creditBalance = null,
                    sales = listOf(voidedSale, activeSale),
                    ledger = emptyList(),
                    balanceError = ApiError("err", "Balance failed"),
                ),
            ),
        )
        val voidedDetail = SaleDetailDto(
            id = "sale-voided",
            invoiceNumber = "INV-VOID",
            grandTotal = BigDecimal("300.00"),
            amountPaid = BigDecimal.ZERO,
            balance = BigDecimal("300.00"),
            status = "Voided",
        )
        var salesState by mutableStateOf(SalesUiState(selectedSale = voidedDetail))
        var showSalesScreen by mutableStateOf(false)
        val discardedSaleIds = mutableListOf<String>()
        composeRule.activity.runOnUiThread {
            composeRule.activity.setContent {
                MuhaasibTheme {
                    if (!showSalesScreen) {
                        CustomersScreen(
                            state = custState,
                            onSearchQueryChanged = {},
                            onSyncCustomers = {},
                            onCreateCustomer = { _, _, _ -> },
                            onOpenCustomer = {},
                            onRecordPayment = { _, _, _, _ -> },
                            onDiscardPendingRetry = { saleId ->
                                discardedSaleIds.add(saleId)
                                custState = custState.copy(pendingPayments = custState.pendingPayments - saleId)
                            },
                            onCloseCustomerAccount = {},
                            onDismissError = {},
                        )
                    } else {
                        SalesScreen(
                            state = salesState,
                            onSearchQueryChanged = {},
                            onDueOnlyChanged = {},
                            onSyncSales = {},
                            onOpenSale = {},
                            onRecordPayment = { _, _, _ -> },
                            onCloseSaleDetail = {},
                            onDismissError = {},
                        )
                    }
                }
            }
        }

        // Only 1 Record Payment button (for INV-ACT, NOT INV-VOID), disabled while isSubmittingPayment=true, and Retry is disabled
        assertEquals(1, composeRule.onAllNodesWithText("Record Payment").fetchSemanticsNodes().size)
        composeRule.onNodeWithText("Record Payment").assertIsNotEnabled()
        composeRule.onNodeWithText("Retry").assertIsNotEnabled()

        // When submitting completes with an open payment dialog error, dialog remains open and shows the error inline
        custState = custState.copy(
            isSubmittingPayment = false,
            paymentDialogError = ApiError("validation_error", "Enter a valid positive payment amount."),
        )
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Record Payment").performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Payment Amount (₹)").performTextInput(".")
        composeRule.onNodeWithText("Save").performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Enter a valid positive payment amount.").assertIsDisplayed()
        composeRule.onNodeWithText("Cancel").performClick()

        // Zero-balance sale with a pending retry STILL shows Retry Payment (even when requiresBalanceRefresh=true),
        // opens with locked amount/mode, and omits Discard & Enter New when due == 0
        val settledPendingSale = activeSale.copy(
            id = "sale-settled",
            invoiceNumber = "INV-PAID",
            amountPaid = BigDecimal("300.00"),
            balance = BigDecimal.ZERO,
        )
        custState = custState.copy(
            paymentDialogError = null,
            pendingPayments = mapOf(
                "sale-settled" to PendingPaymentDraft("sale-settled", "50.00", "UPI"),
            ),
            selectedAccount = custState.selectedAccount!!.copy(
                requiresBalanceRefresh = true,
                sales = listOf(settledPendingSale),
            ),
        )
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Retry Payment").assertIsEnabled().performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Payment Amount (₹)").assertIsNotEnabled()
        assertEquals(0, composeRule.onAllNodesWithText("Discard & Enter New").fetchSemanticsNodes().size)
        composeRule.onNodeWithText("Cancel").performClick()

        // Active due > 0 pending retry shows Discard & Enter New and clicking it unlocks fresh entry
        custState = custState.copy(
            pendingPayments = mapOf(
                "sale-active" to PendingPaymentDraft("sale-active", "75.00", "UPI"),
            ),
            selectedAccount = custState.selectedAccount!!.copy(
                requiresBalanceRefresh = false,
                sales = listOf(activeSale),
            ),
        )
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Retry Payment").performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Payment Amount (₹)").assertIsNotEnabled()
        composeRule.onNodeWithText("Discard & Enter New").assertIsEnabled().performClick()
        composeRule.waitForIdle()
        assertEquals(listOf("sale-active"), discardedSaleIds)
        composeRule.onNodeWithText("Payment Amount (₹)").assertIsEnabled()
        composeRule.onNodeWithText("Cancel").performClick()

        // SalesScreen hides Record Payment on Voided sale, and keeps Retry Payment when Active due == 0 has pending retry
        showSalesScreen = true
        composeRule.waitForIdle()
        assertEquals(0, composeRule.onAllNodesWithText("Record Payment").fetchSemanticsNodes().size)

        salesState = SalesUiState(
            selectedSale = voidedDetail.copy(
                id = "sale-settled",
                invoiceNumber = "INV-PAID",
                status = "Active",
                amountPaid = BigDecimal("300.00"),
                balance = BigDecimal.ZERO,
            ),
            isDetailBalanceStale = true,
            pendingPayments = mapOf(
                "sale-settled" to PendingPaymentDraft("sale-settled", "50.00", "UPI"),
            ),
        )
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Retry Payment").assertIsEnabled()
    }
}
