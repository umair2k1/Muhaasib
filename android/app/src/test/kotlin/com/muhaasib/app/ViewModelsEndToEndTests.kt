package com.muhaasib.app

import android.content.Context
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.DatabaseKeyManager
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.DeviceRepository
import com.muhaasib.app.data.repository.PosAndSalesRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.components.PendingPaymentDraft
import com.muhaasib.app.ui.components.dialogDefaultsFor
import com.muhaasib.app.ui.customers.CustomersViewModel
import com.muhaasib.app.ui.inventory.InventoryViewModel
import com.muhaasib.app.ui.login.LoginViewModel
import com.muhaasib.app.ui.pos.PosViewModel
import com.muhaasib.app.ui.sales.SalesViewModel
import com.muhaasib.app.ui.session.SessionViewModel
import com.muhaasib.app.ui.settings.SettingsViewModel
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.StateFlow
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
import okhttp3.mockwebserver.SocketPolicy
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class ViewModelsEndToEndTests {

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

    private suspend fun <T> StateFlow<T>.awaitState(predicate: (T) -> Boolean): T =
        withTimeout(10_000) { first(predicate) }

    @Test
    fun loginViewModel_handlesPendingApproval_andEnrollmentFlow() = runBlocking {
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path) {
                "/api/tenant/public-profile" -> MockResponse().setResponseCode(404)
                "/api/auth/login" -> MockResponse().setResponseCode(403).setBody(
                    """
                    {
                      "status": 403,
                      "code": "device_pending_approval",
                      "title": "This device is awaiting owner approval before it can sign in.",
                      "deviceId": "dev-1",
                      "enrollmentStatus": "Pending"
                    }
                    """.trimIndent(),
                )
                "/api/devices/enroll" -> MockResponse().setResponseCode(200).setBody(
                    """
                    {
                      "id": "d-row-1",
                      "deviceId": "dev-1",
                      "friendlyName": "Shop Phone",
                      "platform": "Android",
                      "status": "Pending",
                      "enrolledAt": "2026-12-16T09:00:00+00:00"
                    }
                    """.trimIndent(),
                )
                else -> MockResponse().setResponseCode(404)
            }
        }

        val vm = LoginViewModel(authRepo)
        vm.onEmailChanged("worker@apex.com")
        vm.onPasswordChanged("Pass123!")
        vm.signIn()

        val pendingState = vm.uiState.awaitState { !it.isSubmitting && it.error != null }
        assertEquals("Pending", pendingState.deviceStatusBanner)
        assertEquals("device_pending_approval", pendingState.error?.code)

        vm.requestEnrollment()
        val enrolledState = vm.uiState.awaitState { !it.isSubmitting && it.error == null && it.deviceStatusBanner == "Pending" }
        assertEquals("Pending", enrolledState.deviceStatusBanner)
        assertNull(enrolledState.error)
    }

    @Test
    fun posViewModel_billsFromCachedCatalogue_preservesIdempotencyOnRetry_andBlocksNonShop() = runBlocking {
        sessionVault.saveSession(
            StoredSession(
                accessToken = "tok-1",
                refreshToken = "t1.ref-1",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-1",
                displayName = "Cashier",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("shop-1", "godown-1"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = "dev-1",
                activeBranchId = "shop-1",
            ),
        )
        authRepo.reloadSessionState()
        db.branchDao().replaceAllWithSync(
            listOf(
                BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs()),
                BranchEntity("godown-1", "G01", "Godown 1", null, null, "Godown", false, true, true, clock.nowEpochMs()),
            ),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )

        val cachedInvJson = """
            {
              "items": [
                {
                  "productId": "prod-1",
                  "branchId": "shop-1",
                  "productName": "Hawkins Pan",
                  "category": "Cookware",
                  "stockQty": 8,
                  "costPrice": 700.00,
                  "effectiveSellPrice": 950.00,
                  "gstRate": 12.00,
                  "hsnCode": "7615",
                  "stockStatus": "InStock"
                }
              ],
              "totalCount": 1,
              "page": 1,
              "pageSize": 100
            }
        """.trimIndent()
        server.enqueue(MockResponse().setResponseCode(200).setBody(cachedInvJson))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))

        val vm = PosViewModel(authRepo, catalogueRepo, customerRepo, salesRepo, clock, networkMonitor)
        val loadedState = vm.uiState.awaitState { it.cachedCatalogue.isNotEmpty() && !it.isSyncing }
        val cachedItem = loadedState.cachedCatalogue.single()
        vm.addCachedItemToCart(cachedItem)
        vm.uiState.awaitState { it.cart.size == 1 }

        // First checkout attempt fails -> keeps same Idempotency-Key on retry
        server.enqueue(MockResponse().setResponseCode(500).setBody("""{"code":"internal_error","title":"Transient failure"}"""))
        vm.submitOnlineCheckout()
        val failedState = vm.uiState.awaitState { !it.isSubmittingCheckout && it.error != null }
        assertNotNull(failedState.error)

        // Retry succeeds -> same Idempotency-Key sent!
        server.enqueue(
            MockResponse().setResponseCode(201).setBody(
                """{"saleId":"s-1","invoiceNumber":"S01/26-27/000010","grandTotal":950.00,"amountPaid":950.00,"balance":0.00,"saleDate":"2026-12-16T10:00:00+00:00"}""",
            ),
        )
        server.enqueue(MockResponse().setResponseCode(200).setBody(cachedInvJson))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))

        vm.submitOnlineCheckout()
        val successState = vm.uiState.awaitState { !it.isSubmittingCheckout && it.receipt != null }
        assertEquals("S01/26-27/000010", successState.receipt?.invoiceNumber)

        val recordedRequests = (1..server.requestCount).map { server.takeRequest() }
        val checkoutReqs = recordedRequests.filter { it.path == "/api/pos/checkout" }
        assertEquals(2, checkoutReqs.size)
        assertEquals(checkoutReqs[0].getHeader("Idempotency-Key"), checkoutReqs[1].getHeader("Idempotency-Key"))
        assertEquals("shop-1", checkoutReqs[1].getHeader("X-Branch-Id"))

        // Switching to non-shop Godown blocks checkout client-side too
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))
        authRepo.selectBranch("godown-1")
        vm.uiState.awaitState { it.activeBranch?.id == "godown-1" }
        vm.addCachedItemToCart(cachedItem)
        vm.uiState.awaitState { it.cart.size == 1 }
        vm.submitOnlineCheckout()
        val blockedState = vm.uiState.awaitState { it.error?.code == "non_shop_location_not_allowed" }
        assertEquals("non_shop_location_not_allowed", blockedState.error?.code)
    }

    @Test
    fun customersSalesAndInventoryViewModels_syncAndRecordPaymentsWithFreshness() = runBlocking {
        sessionVault.saveSession(
            StoredSession(
                accessToken = "tok-owner",
                refreshToken = "t1.ref-o",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-o",
                displayName = "Owner",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("shop-1"),
                permissions = listOf("pos:checkout"),
                isOwner = true,
                deviceId = "dev-o",
                activeBranchId = "shop-1",
            ),
        )
        authRepo.reloadSessionState()
        db.branchDao().replaceAllWithSync(
            listOf(BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs())),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )

        // InventoryViewModel test
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"items":[{"productId":"p1","branchId":"shop-1","productName":"Steel Pot","category":"Cookware","stockQty":4,"costPrice":100,"effectiveSellPrice":150,"gstRate":12,"stockStatus":"LowStock"}],"totalCount":1,"page":1,"pageSize":100}""",
            ),
        )
        val invVm = InventoryViewModel(authRepo, catalogueRepo, networkMonitor)
        val invState = invVm.uiState.awaitState { it.items.isNotEmpty() && it.lastSyncedMs != null && !it.isSyncing }
        assertEquals(1, invState.items.size)
        assertEquals(clock.nowEpochMs(), invState.lastSyncedMs)

        // CustomersViewModel create + sync
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))
        val custVm = CustomersViewModel(authRepo, customerRepo, salesRepo, networkMonitor)
        custVm.uiState.awaitState { it.lastSyncedMs != null && !it.isSyncing }

        server.enqueue(MockResponse().setResponseCode(201).setBody("""{"id":"c-new"}"""))
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"items":[{"id":"c-new","name":"Zayd","phone":"9811122233","totalPurchases":0,"currentCreditBalance":0}],"totalCount":1,"page":1,"pageSize":100}""",
            ),
        )
        custVm.createCustomer("Zayd", "9811122233", null)
        val custState = custVm.uiState.awaitState { it.customers.isNotEmpty() && it.lastSyncedMs != null && !it.isSyncing }
        assertEquals(1, custState.customers.size)
        assertEquals(clock.nowEpochMs(), custState.lastSyncedMs)

        // SalesViewModel sync + record payment
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"items":[{"id":"sale-1","invoiceNumber":"S01/26-27/000005","saleDate":"2026-12-16T09:00:00+00:00","customerName":"Zayd","grandTotal":500.00,"amountPaid":200.00,"balance":300.00,"status":"Completed","invoiceType":"TaxInvoice","paymentMode":"Credit","branchId":"shop-1"}],"totalCount":1,"page":1,"pageSize":100}""",
            ),
        )
        val salesVm = SalesViewModel(authRepo, salesRepo, networkMonitor)
        val salesState = salesVm.uiState.awaitState { it.sales.isNotEmpty() && it.lastSyncedMs != null && !it.isSyncing }
        assertEquals(1, salesState.sales.size)
        assertEquals(clock.nowEpochMs(), salesState.lastSyncedMs)

        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"paymentId":"pay-1","newAmountPaid":350.00,"newBalance":150.00}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"id":"sale-1","invoiceNumber":"S01/26-27/000005","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","customerName":"Zayd","totalTaxable":446.43,"totalCgst":26.79,"totalSgst":26.78,"grandTotal":500.00,"discount":0,"amountPaid":350.00,"balance":150.00,"status":"Completed","items":[],"payments":[{"id":"pay-1","amount":150.00,"paymentMode":"UPI","paymentDate":"2026-12-16"}],"branchId":"shop-1"}""",
            ),
        )
        salesVm.recordPayment("sale-1", "150.00", "UPI")
        val detailState = salesVm.uiState.awaitState { !it.isSyncing && it.selectedSale != null }
        assertEquals(BigDecimal("150.00"), detailState.selectedSale?.balance)
    }

    @Test
    fun settingsViewModel_rejectsUnauthorizedWorkerActionFromServer() = runBlocking {
        sessionVault.saveSession(
            StoredSession(
                accessToken = "tok-worker",
                refreshToken = "t1.ref-w",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-w",
                displayName = "Worker",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("shop-1"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = "dev-w",
            ),
        )
        authRepo.reloadSessionState()
        server.enqueue(MockResponse().setResponseCode(403).setBody("""{"code":"forbidden","title":"Owner role required."}"""))

        val vm = SettingsViewModel(authRepo, deviceRepo, databaseKeyManager)
        vm.loadDevices()
        val state = vm.uiState.awaitState { !it.isLoadingDevices && it.error != null }
        assertEquals("forbidden", state.error?.code)
        assertNotEquals("", state.encryptionStatus?.protectionLevel?.name)
    }

    @Test
    fun posViewModel_omitsCreditPaymentEntry_validatesMalformedNumbers_andLocksDuringSubmit() = runBlocking {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-1",
                refreshToken = "t1.ref-1",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-1",
                displayName = "Cashier",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("shop-1"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = "dev-1",
                activeBranchId = "shop-1",
            ),
        )
        db.branchDao().replaceAllWithSync(
            listOf(BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs())),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )
        val creditPaymentsBodies = java.util.concurrent.CopyOnWriteArrayList<String>()
        val partCheckoutBodies = java.util.concurrent.CopyOnWriteArrayList<String>()
        var failOrDelayPartial = false
        val releaseCheckout = CompletableDeferred<Unit>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/inventory" -> MockResponse().setResponseCode(200).setBody(
                    """{"items":[{"productId":"prod-1","branchId":"shop-1","productName":"Mixer","category":"Appliances","stockQty":5,"costPrice":400.00,"effectiveSellPrice":500.00,"gstRate":0.00,"stockStatus":"InStock"}],"totalCount":1,"page":1,"pageSize":100}""",
                )
                "/api/pos/checkout" -> {
                    val body = request.body.readUtf8()
                    if (!failOrDelayPartial) {
                        creditPaymentsBodies.add(body)
                        MockResponse().setResponseCode(201).setBody("""{"saleId":"s-cr","invoiceNumber":"INV-CR","grandTotal":500.00,"amountPaid":0.00,"balance":500.00,"saleDate":"2026-12-16T10:00:00+00:00"}""")
                    } else {
                        partCheckoutBodies.add(body)
                        runBlocking { releaseCheckout.await() }
                        MockResponse().setResponseCode(201).setBody("""{"saleId":"s-part","invoiceNumber":"INV-P","grandTotal":500.00,"amountPaid":200.00,"balance":300.00,"saleDate":"2026-12-16T10:05:00+00:00"}""")
                    }
                }
                else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
            }
        }

        val vm = PosViewModel(authRepo, catalogueRepo, customerRepo, salesRepo, clock, networkMonitor)
        val loaded = vm.uiState.awaitState { it.cachedCatalogue.isNotEmpty() && !it.isSyncing }
        val item = loaded.cachedCatalogue.single()
        vm.addCachedItemToCart(item)
        vm.uiState.awaitState { it.cart.size == 1 }

        // Malformed inputs fail client-side validation cleanly
        vm.onDiscountChanged(".")
        vm.submitOnlineCheckout()
        val badDiscount = vm.uiState.awaitState { it.error?.code == "validation_error" }
        assertNotNull(badDiscount.error)
        vm.onDiscountChanged("0")
        vm.onAmountPaidChanged(".")
        vm.submitOnlineCheckout()
        val badPaid = vm.uiState.awaitState { it.error?.code == "validation_error" }
        assertNotNull(badPaid.error)

        // Full Credit sends empty payments[] (no Credit payment row!)
        vm.onPaymentModeSelected("Credit")
        vm.submitOnlineCheckout()
        vm.uiState.awaitState { !it.isSubmittingCheckout && it.receipt?.saleId == "s-cr" }
        vm.dismissReceipt()
        assertEquals(1, creditPaymentsBodies.size)
        assertEquals(true, creditPaymentsBodies.single().contains("\"payments\":[]"))

        // Partial Cash (200 on 500) sends ONLY Cash: 200 (no Credit entry!) and locks edits while pending
        failOrDelayPartial = true
        vm.addCachedItemToCart(item)
        vm.onPaymentModeSelected("Cash")
        vm.onAmountPaidChanged("200")
        vm.uiState.awaitState { it.cart.size == 1 && it.paymentMode == "Cash" && it.amountPaidText == "200" }
        vm.submitOnlineCheckout()
        vm.uiState.awaitState { it.isSubmittingCheckout }
        // Attempted draft mutation while submitting must be blocked
        vm.addCachedItemToCart(item)
        releaseCheckout.complete(Unit)
        val partState = vm.uiState.awaitState { !it.isSubmittingCheckout && it.receipt?.saleId == "s-part" }
        assertEquals(0, partState.cart.size)
        assertEquals(1, partCheckoutBodies.size)
        val partBody = partCheckoutBodies.single()
        assertEquals(true, partBody.contains(""""paymentMode":"Cash","amount":200"""))
        assertEquals(false, partBody.contains("Credit"))
    }

    @Test
    fun customersAndSalesViewModels_preservePaymentKeys_surfaceSectionErrors_andGuardClosedDetail() = runBlocking {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-o",
                refreshToken = "t1.ro",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-o",
                displayName = "Owner",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("shop-1"),
                permissions = listOf("pos:checkout"),
                isOwner = true,
                deviceId = "dev-o",
                activeBranchId = "shop-1",
            ),
        )
        db.branchDao().replaceAllWithSync(
            listOf(BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs())),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )

        val paymentKeys = java.util.concurrent.CopyOnWriteArrayList<String>()
        var failNextPayment = true
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val p = request.path?.substringBefore('?')
                return when (p) {
                    "/api/customers" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    "/api/customers/c1" -> MockResponse().setResponseCode(200).setBody("""{"id":"c1","name":"Ali","phone":"999","creditLimit":1000,"currentCreditBalance":300,"branchBalances":[]}""")
                    "/api/customers/c1/credit-balance",
                    "/api/customers/c1/sales",
                    "/api/customers/c1/ledger" -> MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Section unavailable"}""")
                    "/api/sales" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    "/api/sales/s-1" -> MockResponse().setResponseCode(200).setBody(
                        """{"id":"s-1","invoiceNumber":"INV-1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":300,"discount":0,"amountPaid":150,"balance":150,"status":"Completed","items":[],"payments":[],"branchId":"shop-1"}""",
                    )
                    "/api/sales/s-1/payments" -> {
                        request.getHeader("Idempotency-Key")?.let { paymentKeys.add(it) }
                        if (failNextPayment) {
                            MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Transient timeout"}""")
                        } else {
                            MockResponse().setResponseCode(200).setBody("""{"paymentId":"p1","newAmountPaid":100,"newBalance":200}""")
                        }
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val custVm = CustomersViewModel(authRepo, customerRepo, salesRepo, networkMonitor)
        custVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }

        custVm.openCustomerAccount("c1")
        val custAccount = custVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount != null }.selectedAccount!!
        assertNotNull(custAccount.balanceError)
        assertNotNull(custAccount.salesError)
        assertNotNull(custAccount.ledgerError)

        // Retrying failed customer payment keeps identical Idempotency-Key
        custVm.recordBillPayment("c1", "s-1", "100", "Cash")
        custVm.uiState.awaitState { !it.isSubmittingPayment && it.error != null }

        failNextPayment = false
        custVm.recordBillPayment("c1", "s-1", "100", "Cash")
        custVm.closeCustomerAccount() // Closing before completion prevents reopening
        custVm.uiState.awaitState { !it.isSubmittingPayment }
        assertEquals(2, paymentKeys.size)
        assertEquals(paymentKeys[0], paymentKeys[1])
        assertNull(custVm.uiState.value.selectedAccount)

        // Same retry protection on SalesViewModel
        paymentKeys.clear()
        failNextPayment = true
        val salesVm = SalesViewModel(authRepo, salesRepo, networkMonitor)
        salesVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }
        salesVm.recordPayment("s-1", "50", "UPI")
        salesVm.uiState.awaitState { !it.isSubmittingPayment && it.error != null }

        failNextPayment = false
        salesVm.recordPayment("s-1", "50", "UPI")
        val settled = salesVm.uiState.awaitState { !it.isSubmittingPayment && it.selectedSale != null }
        assertEquals(BigDecimal("150"), settled.selectedSale?.balance)
        assertEquals(2, paymentKeys.size)
        assertEquals(paymentKeys[0], paymentKeys[1])
    }

    @Test
    fun loginAndSessionViewModels_blockServerSwitchDuringLogin_andSurfaceBranchLoadRetry() = runBlocking {
        val releaseLogin = CompletableDeferred<Unit>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path) {
                "/api/tenant/public-profile" -> MockResponse().setResponseCode(404)
                "/api/auth/login" -> {
                    runBlocking { releaseLogin.await() }
                    MockResponse().setResponseCode(401).setBody("""{"code":"invalid_credentials","title":"Invalid login"}""")
                }
                else -> MockResponse().setResponseCode(404)
            }
        }
        val loginVm = LoginViewModel(authRepo)
        loginVm.onEmailChanged("owner@apex.com")
        loginVm.onPasswordChanged("Pass123!")
        loginVm.signIn()
        loginVm.uiState.awaitState { it.isSubmitting }
        loginVm.applyServerUrl()
        val blockedState = loginVm.uiState.awaitState { it.error?.code == "request_in_progress" }
        assertEquals("request_in_progress", blockedState.error?.code)
        releaseLogin.complete(Unit)
        loginVm.uiState.awaitState { !it.isSubmitting }

        // Restored session syncs branches automatically and retains cached branches if refresh fails
        db.branchDao().replaceAllWithSync(
            listOf(BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs())),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-restored",
                refreshToken = "t1.r-restored",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-1",
                displayName = "Owner",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("shop-1"),
                permissions = listOf("pos:checkout"),
                isOwner = true,
                deviceId = "dev-1",
                activeBranchId = "shop-1",
            ),
        )
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path) {
                "/api/auth/me" -> MockResponse().setResponseCode(200).setBody("""{"userId":"u-1","tenantId":"t-1","allBranches":true,"branchIds":["shop-1"],"permissions":["pos:checkout"],"isOwner":true}""")
                "/api/branches" -> MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Branches unavailable"}""")
                else -> MockResponse().setResponseCode(404)
            }
        }
        val sessionVm = SessionViewModel(authRepo, networkMonitor, sessionEventBus)
        val errState = sessionVm.state.awaitState { it.branchLoadError != null }
        assertEquals(1, errState.branches.size)
        assertNotNull(errState.branchLoadError)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path) {
                "/api/auth/me" -> MockResponse().setResponseCode(200).setBody("""{"userId":"u-1","tenantId":"t-1","allBranches":true,"branchIds":["shop-1"],"permissions":["pos:checkout"],"isOwner":true}""")
                "/api/branches" -> MockResponse().setResponseCode(200).setBody("""[{"id":"shop-1","code":"S01","name":"Shop 1","isActive":true,"locationType":"Shop","maintainsCashBalance":true,"holdsInventory":true}]""")
                else -> MockResponse().setResponseCode(404)
            }
        }
        sessionVm.refreshProfileAndBranches()
        val recovered = sessionVm.state.awaitState { it.branchLoadError == null && it.branches.isNotEmpty() }
        assertNull(recovered.branchLoadError)
    }

    @Test
    fun posViewModel_retainsOperationKeyWhenNormalizedPayloadIsUnchangedAcrossEquivalentEdits() = runBlocking {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-norm",
                refreshToken = "t1.rn",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-1",
                displayName = "Cashier",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("shop-1"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = "dev-1",
                activeBranchId = "shop-1",
            ),
        )
        db.branchDao().replaceAllWithSync(
            listOf(BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs())),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )
        val checkoutKeys = java.util.concurrent.CopyOnWriteArrayList<String>()
        var failNext = true
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/inventory" -> MockResponse().setResponseCode(200).setBody(
                    """{"items":[{"productId":"prod-1","branchId":"shop-1","productName":"Mixer","category":"Appliances","stockQty":5,"costPrice":400.00,"effectiveSellPrice":500.00,"gstRate":0.00,"stockStatus":"InStock"}],"totalCount":1,"page":1,"pageSize":100}""",
                )
                "/api/pos/checkout" -> {
                    request.getHeader("Idempotency-Key")?.let { checkoutKeys.add(it) }
                    if (failNext) {
                        MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Timeout"}""")
                    } else {
                        MockResponse().setResponseCode(201).setBody("""{"saleId":"s-n1","invoiceNumber":"INV-N1","grandTotal":500.00,"amountPaid":500.00,"balance":0.00,"saleDate":"2026-12-16T10:10:00+00:00"}""")
                    }
                }
                else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
            }
        }

        val vm = PosViewModel(authRepo, catalogueRepo, customerRepo, salesRepo, clock, networkMonitor)
        val item = vm.uiState.awaitState { it.cachedCatalogue.isNotEmpty() && !it.isSyncing }.cachedCatalogue.single()
        vm.addCachedItemToCart(item)

        // First attempt with discount="0", amountPaid="" fails
        vm.submitOnlineCheckout()
        vm.uiState.awaitState { !it.isSubmittingCheckout && it.error != null }

        // Change discount from "0" -> "" and amountPaid from "" -> "500.00" (equivalent normalized payload!)
        vm.onDiscountChanged("")
        vm.onAmountPaidChanged("500.00")
        vm.onPaymentModeSelected("Cash")
        failNext = false
        vm.submitOnlineCheckout()
        vm.uiState.awaitState { !it.isSubmittingCheckout && it.receipt?.saleId == "s-n1" }
        assertEquals(2, checkoutKeys.size)
        assertEquals(checkoutKeys[0], checkoutKeys[1])

        // Next sale after confirmed completion uses a new Idempotency-Key even with identical payload
        vm.dismissReceipt()
        vm.addCachedItemToCart(item)
        vm.submitOnlineCheckout()
        vm.uiState.awaitState { !it.isSubmittingCheckout && it.receipt != null }
        assertEquals(3, checkoutKeys.size)
        assertNotEquals(checkoutKeys[1], checkoutKeys[2])
    }

    @Test
    fun loginViewModel_rejectsDelayedSuccessfulLoginAfterForcedServerSwitch_andLeaksNoTokensToSecondServer() = runBlocking {
        val server2 = MockWebServer()
        server2.start()
        try {
            val profileRequestedOnServer1 = CompletableDeferred<Unit>()
            val loginStartedOnServer1 = CompletableDeferred<Unit>()
            val releaseLoginSuccess = CompletableDeferred<Unit>()
            server.dispatcher = object : Dispatcher() {
                override fun dispatch(request: RecordedRequest): MockResponse = when (request.path) {
                    "/api/tenant/public-profile" -> {
                        profileRequestedOnServer1.complete(Unit)
                        MockResponse().setResponseCode(404)
                    }
                    "/api/auth/login" -> {
                        loginStartedOnServer1.complete(Unit)
                        runBlocking { releaseLoginSuccess.await() }
                        MockResponse().setResponseCode(200).setBody(
                            """{"accessToken":"secret-s1-access","refreshToken":"t1.secret-s1-refresh","expiresAt":"2026-12-16T12:00:00+00:00","userId":"u-1","displayName":"Owner","tenantId":"t-1","allBranches":true,"branchIds":["shop-1"],"permissions":["pos:checkout"],"isOwner":true,"deviceId":"dev-1"}""",
                        )
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
            server2.dispatcher = object : Dispatcher() {
                override fun dispatch(request: RecordedRequest): MockResponse =
                    MockResponse().setResponseCode(200).setBody("""[]""")
            }

            val loginVm = LoginViewModel(authRepo)
            withTimeout(5_000) { profileRequestedOnServer1.await() }
            loginVm.onEmailChanged("owner@apex.com")
            loginVm.onPasswordChanged("Pass123!")
            loginVm.signIn()
            loginVm.uiState.awaitState { it.isSubmitting }
            withTimeout(5_000) { loginStartedOnServer1.await() }

            // UI URL change is blocked while submitting
            loginVm.onServerUrlChanged(server2.url("/").toString())
            loginVm.applyServerUrl()
            assertEquals("request_in_progress", loginVm.uiState.value.error?.code)

            // Even if base URL changes beneath the in-flight request, delayed 200 login is discarded
            sessionVault.setServerBaseUrl(server2.url("/").toString())
            releaseLoginSuccess.complete(Unit)
            loginVm.uiState.awaitState { !it.isSubmitting }

            assertNull(sessionVault.getSession())
            assertNull(authRepo.session.value)
            assertEquals(0, server2.requestCount)
        } finally {
            server2.shutdown()
        }
    }

    @Test
    fun customersAndSalesViewModels_preservePendingUpiDraftAndKeyAcrossUncertainResponseLoss() = runBlocking {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-o",
                refreshToken = "t1.ro",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-o",
                displayName = "Owner",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("shop-1"),
                permissions = listOf("pos:checkout"),
                isOwner = true,
                deviceId = "dev-o",
                activeBranchId = "shop-1",
            ),
        )
        db.branchDao().replaceAllWithSync(
            listOf(BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs())),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )

        val recordedKeys = java.util.Collections.synchronizedSet(linkedSetOf<String>())
        val paymentRequests = java.util.concurrent.CopyOnWriteArrayList<Pair<String?, String>>()
        var dropNextResponse = true
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val p = request.path?.substringBefore('?')
                return when (p) {
                    "/api/customers" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    "/api/customers/c1" -> MockResponse().setResponseCode(200).setBody("""{"id":"c1","name":"Ali","phone":"999","creditLimit":1000,"currentCreditBalance":1000,"branchBalances":[]}""")
                    "/api/customers/c1/credit-balance" -> MockResponse().setResponseCode(200).setBody("""{"customerId":"c1","consolidatedBalance":900,"branchBalances":[]}""")
                    "/api/customers/c1/sales",
                    "/api/customers/c1/ledger",
                    "/api/sales" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    "/api/sales/s-1" -> MockResponse().setResponseCode(200).setBody(
                        """{"id":"s-1","invoiceNumber":"INV-1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":1000,"discount":0,"amountPaid":100,"balance":900,"status":"PartiallyPaid","items":[],"payments":[],"branchId":"shop-1"}""",
                    )
                    "/api/sales/s-1/payments" -> {
                        val key = request.getHeader("Idempotency-Key")
                        val body = request.body.readUtf8()
                        paymentRequests.add(key to body)
                        // Server commits once per unique Idempotency-Key even if first HTTP response is lost
                        if (key != null) {
                            recordedKeys.add(key)
                        }
                        if (dropNextResponse) {
                            MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AFTER_REQUEST)
                        } else {
                            MockResponse().setResponseCode(200).setBody("""{"paymentId":"p1","newAmountPaid":100,"newBalance":900}""")
                        }
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        // 1. CustomersViewModel: ₹100 UPI succeeds on server, response lost -> draft & key stay preserved for dialog retry
        val custVm = CustomersViewModel(authRepo, customerRepo, salesRepo, networkMonitor)
        custVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }
        custVm.openCustomerAccount("c1")
        custVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount != null }

        custVm.recordBillPayment("c1", "s-1", "100", "UPI")
        val custFailed = custVm.uiState.awaitState { !it.isSubmittingPayment && it.error != null }
        assertEquals(PendingPaymentDraft("s-1", "100", "UPI"), custFailed.pendingPayment)

        val custDefaultsSameSale = custFailed.pendingPayment.dialogDefaultsFor("s-1")
        assertEquals("100", custDefaultsSameSale.amountText)
        assertEquals("UPI", custDefaultsSameSale.paymentMode)
        assertEquals(true, custDefaultsSameSale.isPendingRetry)

        val custDefaultsOtherSale = custFailed.pendingPayment.dialogDefaultsFor("s-2")
        assertEquals("", custDefaultsOtherSale.amountText)
        assertEquals("Cash", custDefaultsOtherSale.paymentMode)
        assertEquals(false, custDefaultsOtherSale.isPendingRetry)

        dropNextResponse = false
        custVm.recordBillPayment("c1", "s-1", custDefaultsSameSale.amountText, custDefaultsSameSale.paymentMode)
        val custSettled = custVm.uiState.awaitState { !it.isSubmittingPayment && it.pendingPayment == null && !it.isLoadingAccount }
        assertNull(custSettled.pendingPayment)
        assertEquals("", custSettled.pendingPayment.dialogDefaultsFor("s-1").amountText)
        assertEquals("Cash", custSettled.pendingPayment.dialogDefaultsFor("s-1").paymentMode)
        assertEquals(1, recordedKeys.size)
        assertEquals(true, paymentRequests.size >= 2)
        val expectedCustomerKey = recordedKeys.single()
        assertEquals(true, paymentRequests.all { it.first == expectedCustomerKey })
        assertEquals(true, paymentRequests.all { it.second.contains(""""paymentMode":"UPI"""") })

        // 2. SalesViewModel: same uncertain ₹100 UPI result retains ("100", "UPI") defaults and idempotency key
        recordedKeys.clear()
        paymentRequests.clear()
        dropNextResponse = true

        val salesVm = SalesViewModel(authRepo, salesRepo, networkMonitor)
        salesVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }
        salesVm.openSaleDetail("s-1")
        salesVm.uiState.awaitState { !it.isSyncing && it.selectedSale != null }

        salesVm.recordPayment("s-1", "100", "UPI")
        val salesFailed = salesVm.uiState.awaitState { !it.isSubmittingPayment && it.error != null }
        assertEquals(PendingPaymentDraft("s-1", "100", "UPI"), salesFailed.pendingPayment)

        val salesDefaults = salesFailed.pendingPayment.dialogDefaultsFor("s-1")
        assertEquals("100", salesDefaults.amountText)
        assertEquals("UPI", salesDefaults.paymentMode)
        assertEquals(true, salesDefaults.isPendingRetry)

        dropNextResponse = false
        salesVm.recordPayment("s-1", salesDefaults.amountText, salesDefaults.paymentMode)
        val salesSettled = salesVm.uiState.awaitState { !it.isSubmittingPayment && it.pendingPayment == null && !it.isSyncing }
        assertNull(salesSettled.pendingPayment)
        assertEquals("", salesSettled.pendingPayment.dialogDefaultsFor("s-1").amountText)
        assertEquals("Cash", salesSettled.pendingPayment.dialogDefaultsFor("s-1").paymentMode)
        assertEquals(1, recordedKeys.size)
        assertEquals(true, paymentRequests.size >= 2)
        val expectedSalesKey = recordedKeys.single()
        assertEquals(true, paymentRequests.all { it.first == expectedSalesKey })
        assertEquals(true, paymentRequests.all { it.second.contains(""""paymentMode":"UPI"""") })
    }
}
