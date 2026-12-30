package com.muhaasib.app

import android.content.Context
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.i18n.AppLocale
import com.muhaasib.app.core.i18n.LocalePreferences
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.DatabaseKeyManager
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.CustomerDao
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.offline.OfflineSyncEngine
import com.muhaasib.app.data.offline.OfflineSyncScheduler
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.local.SaleCacheEntity
import com.muhaasib.app.data.local.SaleDao
import com.muhaasib.app.data.local.SyncMetadataDao
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.BusinessSettingsRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.DeviceRepository
import com.muhaasib.app.data.repository.PendingPaymentCoordinator
import com.muhaasib.app.data.repository.PosAndSalesRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.components.PendingPaymentDraft
import com.muhaasib.app.ui.components.dialogDefaultsFor
import com.muhaasib.app.ui.components.parseBoundedNonNegativeMoney
import com.muhaasib.app.ui.components.parsePositivePaymentAmount
import com.muhaasib.app.ui.customers.CustomersViewModel
import com.muhaasib.app.ui.inventory.InventoryViewModel
import com.muhaasib.app.ui.login.LoginViewModel
import com.muhaasib.app.ui.pos.PosViewModel
import com.muhaasib.app.ui.sales.SalesViewModel
import com.muhaasib.app.ui.session.SessionViewModel
import com.muhaasib.app.ui.settings.SettingsViewModel
import kotlinx.coroutines.CompletableDeferred
import androidx.lifecycle.ViewModel
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import okhttp3.mockwebserver.SocketPolicy
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class ViewModelsEndToEndTests {

    private val mainDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var context: Context
    private lateinit var db: MuhaasibDatabase
    private lateinit var vault: InMemoryKeyValueVault
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var clock: FakeClockProvider
    private lateinit var authRepo: AuthRepository
    private lateinit var catalogueRepo: CatalogueAndInventoryRepository
    private lateinit var barcodeRepo: BarcodeRepository
    private lateinit var customerRepo: CustomerRepository
    private lateinit var salesRepo: PosAndSalesRepository
    private lateinit var deviceRepo: DeviceRepository
    private lateinit var databaseKeyManager: DatabaseKeyManager
    private lateinit var networkMonitor: NetworkMonitor
    private lateinit var sessionEventBus: SessionEventBus
    private lateinit var cacheCoordinator: SessionCacheCoordinator
    private lateinit var paymentCoordinator: PendingPaymentCoordinator
    private lateinit var outboxRepo: OutboxRepository
    private lateinit var syncEngine: OfflineSyncEngine
    private lateinit var syncScheduler: OfflineSyncScheduler

    @Before
    fun setUp() {
        Dispatchers.setMain(mainDispatcher)
        server = MockWebServer()
        server.start()
        context = ApplicationProvider.getApplicationContext()
        vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        sessionEventBus = SessionEventBus()
        cacheCoordinator = SessionCacheCoordinator()
        clock = FakeClockProvider()
        paymentCoordinator = PendingPaymentCoordinator(sessionVault, clock, vault)
        apiProvider = MuhaasibApiProvider(
            sessionVault,
            MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            TokenAuthenticator(sessionVault, deviceProvider, sessionEventBus),
        )
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        databaseKeyManager = DatabaseKeyManager(vault, JceAesGcmWrappingCipher())
        networkMonitor = NetworkMonitor(context)
        val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as android.net.ConnectivityManager
        cm.activeNetwork?.let { net ->
            val caps = org.robolectric.shadows.ShadowNetworkCapabilities.newInstance()
            org.robolectric.Shadows.shadowOf(caps).addCapability(android.net.NetworkCapabilities.NET_CAPABILITY_INTERNET)
            networkMonitor.networkCallback.onCapabilitiesChanged(net, caps)
        }
        authRepo = AuthRepository(apiProvider, sessionVault, deviceProvider, db.branchDao(), db.syncMetadataDao(), db, clock, cacheCoordinator)
        catalogueRepo = CatalogueAndInventoryRepository(apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        barcodeRepo = BarcodeRepository(apiProvider, db.barcodeCacheDao(), db.inventoryDao(), db.productDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        salesRepo = PosAndSalesRepository(apiProvider, db.saleDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        deviceRepo = DeviceRepository(apiProvider)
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
        syncEngine = OfflineSyncEngine(
            db = db,
            outboxDao = db.outboxDao(),
            provisionalInventoryDao = db.provisionalInventoryDao(),
            customerDao = db.customerDao(),
            saleDao = db.saleDao(),
            outboxRepository = outboxRepo,
            apiProvider = apiProvider,
            networkMonitor = networkMonitor,
            clock = clock,
        )
        syncScheduler = OfflineSyncScheduler(context, networkMonitor, syncEngine)
    }

    private val createdViewModels = mutableListOf<ViewModel>()

    private fun <T : ViewModel> track(vm: T): T = vm.also { createdViewModels += it }

    @After
    fun tearDown() {
        try {
            val jobs = createdViewModels.mapNotNull { it.viewModelScope.coroutineContext[Job] }
            jobs.forEach { it.cancel() }
            runBlocking {
                withTimeoutOrNull(2_000) {
                    jobs.forEach { it.join() }
                }
            }
            createdViewModels.clear()
            if (::db.isInitialized) {
                db.close()
            }
            if (::server.isInitialized) {
                server.shutdown()
            }
        } finally {
            Dispatchers.resetMain()
        }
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

        val vm = track(LoginViewModel(authRepo))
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
        server.enqueue(MockResponse().setResponseCode(200).setBody("[]"))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))

        val vm = track(PosViewModel(authRepo, catalogueRepo, customerRepo, salesRepo, clock, networkMonitor, outboxRepo, syncScheduler, barcodeRepo))
        val loadedState = vm.uiState.awaitState { it.cachedCatalogue.isNotEmpty() && !it.isSyncing }
        val cachedItem = loadedState.cachedCatalogue.single()
        vm.addCachedItemToCart(cachedItem)
        vm.uiState.awaitState { it.cart.size == 1 }

        // Blank Cash amount requires explicit received tender (never substitutes cached estimate)
        vm.submitOnlineCheckout()
        val blankErr = vm.uiState.awaitState { it.error?.code == "validation_error" }
        assertEquals("validation_error", blankErr.error?.code)

        // First checkout attempt with explicit amount fails -> keeps same Idempotency-Key on retry
        vm.onAmountPaidChanged("950.00")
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

        // InventoryViewModel test (syncs products + branch inventory)
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"items":[{"id":"p1","name":"Steel Pot","category":"Cookware","sellPrice":150,"purchasePrice":100,"gstRate":12,"isTaxable":true,"isActive":true}],"totalCount":1,"page":1,"pageSize":100}""",
            ),
        )
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"items":[{"productId":"p1","branchId":"shop-1","productName":"Steel Pot","category":"Cookware","stockQty":4,"costPrice":100,"effectiveSellPrice":150,"gstRate":12,"stockStatus":"LowStock"}],"totalCount":1,"page":1,"pageSize":100}""",
            ),
        )
        server.enqueue(MockResponse().setResponseCode(200).setBody("[]"))
        val invVm = track(InventoryViewModel(authRepo, catalogueRepo, outboxRepo, networkMonitor, barcodeRepo, com.muhaasib.app.data.repository.CategoriesRepository(apiProvider)))
        val invState = invVm.uiState.awaitState { it.items.isNotEmpty() && it.lastSyncedMs != null && !it.isSyncing }
        assertEquals(1, invState.items.size)
        assertEquals(clock.nowEpochMs(), invState.lastSyncedMs)

        // CustomersViewModel create + sync
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))
        val custVm = track(CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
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
                """{"items":[{"id":"sale-1","invoiceNumber":"S01/26-27/000005","saleDate":"2026-12-16T09:00:00+00:00","customerName":"Zayd","grandTotal":500.00,"amountPaid":200.00,"balance":300.00,"status":"Active","invoiceType":"TaxInvoice","paymentMode":"Credit","branchId":"shop-1"}],"totalCount":1,"page":1,"pageSize":100}""",
            ),
        )
        val salesVm = track(SalesViewModel(authRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler))
        val salesState = salesVm.uiState.awaitState { it.sales.isNotEmpty() && it.lastSyncedMs != null && !it.isSyncing }
        assertEquals(1, salesState.sales.size)
        assertEquals(clock.nowEpochMs(), salesState.lastSyncedMs)

        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"paymentId":"pay-1","newAmountPaid":350.00,"newBalance":150.00}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"id":"sale-1","invoiceNumber":"S01/26-27/000005","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","customerName":"Zayd","totalTaxable":446.43,"totalCgst":26.79,"totalSgst":26.78,"grandTotal":500.00,"discount":0,"amountPaid":350.00,"balance":150.00,"status":"Active","items":[],"payments":[{"id":"pay-1","amount":150.00,"paymentMode":"UPI","paymentDate":"2026-12-16"}],"branchId":"shop-1"}""",
            ),
        )
        salesVm.recordPayment("sale-1", "150.00", "UPI")
        val detailState = salesVm.uiState.awaitState { !it.isSyncing && !it.isLoadingDetail && it.selectedSale != null }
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

        val vm = track(SettingsViewModel(authRepo, deviceRepo, BusinessSettingsRepository(apiProvider, authRepo), databaseKeyManager, com.muhaasib.app.core.printing.PrinterPreferences(context), com.muhaasib.app.ocr.OcrPreferences(context)))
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

        val vm = track(PosViewModel(authRepo, catalogueRepo, customerRepo, salesRepo, clock, networkMonitor, outboxRepo, syncScheduler, barcodeRepo))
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
        try {
            vm.submitOnlineCheckout()
            val pendingDraft = vm.uiState.awaitState { it.isSubmittingCheckout }
            assertEquals(BigDecimal("1"), pendingDraft.cart.single().qty)
            // Attempted draft mutation while submitting must be blocked
            vm.addCachedItemToCart(item)
            assertEquals(BigDecimal("1"), vm.uiState.value.cart.single().qty)
        } finally {
            releaseCheckout.complete(Unit)
        }
        val partState = vm.uiState.awaitState { !it.isSubmittingCheckout && it.receipt?.saleId == "s-part" }
        assertEquals(0, partState.cart.size)
        assertEquals(1, partCheckoutBodies.size)
        val partBody = partCheckoutBodies.single()
        assertEquals(true, partBody.contains(""""paymentMode":"Cash","amount":200.00"""))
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
        val paymentDispatched = CompletableDeferred<Unit>()
        var holdSecondPayment = false
        val releaseHeldPayment = CompletableDeferred<Unit>()
        val customersFollowUpSynced = CompletableDeferred<Unit>()
        var countCustomerSyncAfterPayment = false
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val p = request.path?.substringBefore('?')
                return when (p) {
                    "/api/customers" -> {
                        if (countCustomerSyncAfterPayment) {
                            customersFollowUpSynced.complete(Unit)
                        }
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    }
                    "/api/customers/c1" -> MockResponse().setResponseCode(200).setBody("""{"id":"c1","name":"Ali","phone":"999","creditLimit":1000,"currentCreditBalance":300,"branchBalances":[]}""")
                    "/api/customers/c1/credit-balance",
                    "/api/customers/c1/sales",
                    "/api/customers/c1/ledger" -> MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Section unavailable"}""")
                    "/api/sales" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    "/api/sales/s-1" -> MockResponse().setResponseCode(200).setBody(
                        """{"id":"s-1","invoiceNumber":"INV-1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":300,"discount":0,"amountPaid":150,"balance":150,"status":"Active","items":[],"payments":[],"branchId":"shop-1"}""",
                    )
                    "/api/sales/s-1/payments/reconcile" -> MockResponse().setResponseCode(200).setBody(
                        """{"status":"AbortedNotRecorded","sale":{"id":"s-1","invoiceNumber":"INV-1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":300,"discount":0,"amountPaid":150,"balance":150,"status":"Active","items":[],"payments":[],"branchId":"shop-1"}}""",
                    )
                    "/api/sales/s-1/payments" -> {
                        request.getHeader("Idempotency-Key")?.let { paymentKeys.add(it) }
                        if (holdSecondPayment) {
                            paymentDispatched.complete(Unit)
                            runBlocking { releaseHeldPayment.await() }
                        }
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

        val custVm = track(CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
        custVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }

        custVm.openCustomerAccount("c1")
        val custAccount = custVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount != null }.selectedAccount!!
        assertNotNull(custAccount.balanceError)
        assertNotNull(custAccount.salesError)
        assertNotNull(custAccount.ledgerError)

        // Retrying failed customer payment keeps identical Idempotency-Key and keeps error inside paymentDialogError
        custVm.recordBillPayment("c1", "s-1", "100", "Cash")
        custVm.uiState.awaitState { !it.isSubmittingPayment && it.paymentDialogError != null }

        failNextPayment = false
        holdSecondPayment = true
        countCustomerSyncAfterPayment = true
        custVm.recordBillPayment("c1", "s-1", "100", "Cash")
        try {
            withTimeout(5_000) { paymentDispatched.await() }
            custVm.closeCustomerAccount() // Closing while payment is still in flight prevents reopening after settlement
            assertNull(custVm.uiState.value.selectedAccount)
        } finally {
            releaseHeldPayment.complete(Unit)
        }
        withTimeout(5_000) { customersFollowUpSynced.await() }
        custVm.uiState.awaitState { !it.isSubmittingPayment && !it.isLoadingAccount }
        assertEquals(2, paymentKeys.size)
        assertEquals(paymentKeys[0], paymentKeys[1])
        assertNull(custVm.uiState.value.selectedAccount)

        // Same retry protection on SalesViewModel
        paymentKeys.clear()
        holdSecondPayment = false
        failNextPayment = true
        val salesVm = track(SalesViewModel(authRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler))
        salesVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }
        salesVm.recordPayment("s-1", "50", "UPI")
        salesVm.uiState.awaitState { !it.isSubmittingPayment && it.paymentDialogError != null }

        failNextPayment = false
        salesVm.recordPayment("s-1", "50", "UPI")
        val settled = salesVm.uiState.awaitState { !it.isSubmittingPayment && !it.isLoadingDetail && it.selectedSale != null }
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
        val loginVm = track(LoginViewModel(authRepo))
        loginVm.onEmailChanged("owner@apex.com")
        loginVm.onPasswordChanged("Pass123!")
        try {
            loginVm.signIn()
            loginVm.uiState.awaitState { it.isSubmitting }
            loginVm.applyServerUrl()
            val blockedState = loginVm.uiState.awaitState { it.error?.code == "request_in_progress" }
            assertEquals("request_in_progress", blockedState.error?.code)
        } finally {
            releaseLogin.complete(Unit)
        }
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
        val sessionVm = track(SessionViewModel(authRepo, networkMonitor, sessionEventBus, LocalePreferences(vault)))
        val errState = sessionVm.state.awaitState { it.branchLoadError != null }
        assertEquals(1, errState.branches.size)
        assertNotNull(errState.branchLoadError)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path) {
                "/api/auth/me" -> MockResponse().setResponseCode(200).setBody("""{"userId":"u-1","tenantId":"t-1","allBranches":true,"branchIds":["shop-1"],"permissions":["pos:checkout"],"isOwner":true}""")
                "/api/branches" -> MockResponse().setResponseCode(200).setBody("""[{"id":"shop-1","code":"S01","name":"Shop 1 Updated","isActive":true,"locationType":"Shop","maintainsCashBalance":true,"holdsInventory":true}]""")
                else -> MockResponse().setResponseCode(404)
            }
        }
        clock.currentEpochMs += 5_000L
        sessionVm.refreshProfileAndBranches()
        val recovered = sessionVm.state.awaitState {
            it.branchLoadError == null && it.branches.any { b -> b.name == "Shop 1 Updated" }
        }
        assertNull(recovered.branchLoadError)
        assertEquals("Shop 1 Updated", recovered.branches.single().name)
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

        val vm = track(PosViewModel(authRepo, catalogueRepo, customerRepo, salesRepo, clock, networkMonitor, outboxRepo, syncScheduler, barcodeRepo))
        val item = vm.uiState.awaitState { it.cachedCatalogue.isNotEmpty() && !it.isSyncing }.cachedCatalogue.single()
        vm.addCachedItemToCart(item)

        // Blank Cash amount is rejected client-side (zero HTTP checkout calls)
        vm.submitOnlineCheckout()
        val blankPaidErr = vm.uiState.awaitState { it.error?.code == "validation_error" }
        assertEquals("validation_error", blankPaidErr.error?.code)
        assertEquals(0, checkoutKeys.size)

        // First attempt with discount="0", amountPaid="500" fails
        vm.onDiscountChanged("0")
        vm.onAmountPaidChanged("500")
        vm.submitOnlineCheckout()
        vm.uiState.awaitState { !it.isSubmittingCheckout && it.error != null }

        // Change discount from "0" -> "" and amountPaid from "500" -> "500.00" (equivalent normalized payload!)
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
        vm.onAmountPaidChanged("500.00")
        vm.submitOnlineCheckout()
        vm.uiState.awaitState { !it.isSubmittingCheckout && it.receipt != null }
        assertEquals(3, checkoutKeys.size)
        assertNotEquals(checkoutKeys[1], checkoutKeys[2])
    }

    @Test
    fun loginViewModel_rejectsDelayedSuccessfulLoginAfterForcedServerSwitch_andLeaksNoTokensToSecondServer() = runBlocking {
        val server2 = MockWebServer()
        server2.start()
        val profileRequestedOnServer1 = CompletableDeferred<Unit>()
        val loginStartedOnServer1 = CompletableDeferred<Unit>()
        val releaseLoginSuccess = CompletableDeferred<Unit>()
        try {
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

            val loginVm = track(LoginViewModel(authRepo))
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
            profileRequestedOnServer1.complete(Unit)
            loginStartedOnServer1.complete(Unit)
            releaseLoginSuccess.complete(Unit)
            server2.shutdown()
        }
    }

    @Test
    fun customersAndSalesViewModels_preservePendingUpiDraftAndKeyAcrossTabsBranchesAndDifferentScales() = runBlocking {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-o",
                refreshToken = "t1.ro",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-o",
                displayName = "Owner",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("shop-1", "shop-2"),
                permissions = listOf("pos:checkout"),
                isOwner = true,
                deviceId = "dev-o",
                activeBranchId = "shop-1",
            ),
        )
        db.branchDao().replaceAllWithSync(
            listOf(
                BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs()),
                BranchEntity("shop-2", "S02", "Shop 2", null, null, "Shop", true, true, true, clock.nowEpochMs()),
            ),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )

        val s1Keys = java.util.Collections.synchronizedSet(linkedSetOf<String>())
        val s1Requests = java.util.concurrent.CopyOnWriteArrayList<Triple<String?, String?, String>>()
        val s2Keys = java.util.Collections.synchronizedSet(linkedSetOf<String>())
        val s2Requests = java.util.concurrent.CopyOnWriteArrayList<Triple<String?, String?, String>>()
        var dropNextS1Response = true
        var failNextS2Response = true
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
                        """{"id":"s-1","invoiceNumber":"INV-1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":1000,"discount":0,"amountPaid":100,"balance":900,"status":"Active","items":[],"payments":[],"branchId":"shop-1"}""",
                    )
                    "/api/sales/s-1/payments/reconcile" -> MockResponse().setResponseCode(200).setBody(
                        """{"status":"AbortedNotRecorded","sale":{"id":"s-1","invoiceNumber":"INV-1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":1000,"discount":0,"amountPaid":100,"balance":900,"status":"Active","items":[],"payments":[],"branchId":"shop-1"}}""",
                    )
                    "/api/sales/s-1/payments" -> {
                        val key = request.getHeader("Idempotency-Key")
                        val branch = request.getHeader("X-Branch-Id")
                        val body = request.body.readUtf8()
                        s1Requests.add(Triple(key, branch, body))
                        if (key != null) s1Keys.add(key)
                        if (dropNextS1Response) {
                            MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AFTER_REQUEST)
                        } else {
                            MockResponse().setResponseCode(200).setBody("""{"paymentId":"p1","newAmountPaid":200.00,"newBalance":800.00}""")
                        }
                    }
                    "/api/sales/s-2" -> MockResponse().setResponseCode(200).setBody(
                        """{"id":"s-2","invoiceNumber":"INV-2","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":100,"discount":0,"amountPaid":50,"balance":50,"status":"Active","items":[],"payments":[],"branchId":"shop-1"}""",
                    )
                    "/api/sales/s-2/payments" -> {
                        val key = request.getHeader("Idempotency-Key")
                        val branch = request.getHeader("X-Branch-Id")
                        val body = request.body.readUtf8()
                        s2Requests.add(Triple(key, branch, body))
                        if (key != null) s2Keys.add(key)
                        if (failNextS2Response) {
                            MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Timeout"}""")
                        } else {
                            MockResponse().setResponseCode(200).setBody("""{"paymentId":"p2","newAmountPaid":50.00,"newBalance":50.00}""")
                        }
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        // 1. Submit ₹100 UPI for s-1 on SalesViewModel (shop-1) -> connection drops after server received it
        val salesVm = track(SalesViewModel(authRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler))
        salesVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }
        salesVm.openSaleDetail("s-1")
        salesVm.uiState.awaitState { !it.isLoadingDetail && it.selectedSale != null }

        salesVm.recordPayment("s-1", "100", "UPI")
        val salesFailed = salesVm.uiState.awaitState { !it.isSubmittingPayment && it.paymentDialogError != null }
        assertEquals(PendingPaymentDraft("s-1", "100.00", "UPI"), salesFailed.pendingPayments["s-1"])

        // 2. Starting an unrelated payment on s-2 keeps s-1's unresolved intent intact!
        salesVm.recordPayment("s-2", "50", "Cash")
        val bothPending = salesVm.uiState.awaitState { !it.isSubmittingPayment && it.pendingPayments.size == 2 }
        assertEquals(PendingPaymentDraft("s-1", "100.00", "UPI"), bothPending.pendingPayments["s-1"])
        assertEquals(PendingPaymentDraft("s-2", "50.00", "Cash"), bothPending.pendingPayments["s-2"])

        // 3. Switch branch to shop-2 and open CustomersViewModel -> s-1 is still pending with ("100.00", "UPI")!
        authRepo.selectBranch("shop-2")
        val custVm = track(CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
        custVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }
        custVm.openCustomerAccount("c1")
        val custOpen = custVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount != null }
        val custDefaultsSameSale = custOpen.pendingPayments.dialogDefaultsFor("s-1")
        assertEquals("100.00", custDefaultsSameSale.amountText)
        assertEquals("UPI", custDefaultsSameSale.paymentMode)
        assertEquals(true, custDefaultsSameSale.isPendingRetry)

        // 4. Retry s-1 from CustomersViewModel using unscaled "100" vs "100.00" while shop-2 is active ->
        // must send exact same Idempotency-Key, exact same JSON amount 100.00, and original X-Branch-Id shop-1!
        dropNextS1Response = false
        custVm.recordBillPayment("c1", "s-1", "100", custDefaultsSameSale.paymentMode)
        val custSettled = custVm.uiState.awaitState {
            !it.isSubmittingPayment && !it.isLoadingAccount && !it.pendingPayments.containsKey("s-1")
        }
        assertNull(custSettled.pendingPayments["s-1"])
        assertEquals(PendingPaymentDraft("s-2", "50.00", "Cash"), custSettled.pendingPayments["s-2"])
        assertEquals(1, s1Keys.size)
        assertEquals(true, s1Requests.size >= 2)
        val expectedS1Key = s1Keys.single()
        assertEquals(true, s1Requests.all { it.first == expectedS1Key })
        assertEquals(true, s1Requests.all { it.second == "shop-1" })
        assertTrue(
            s1Requests.all {
                val obj = MuhaasibJson.instance.parseToJsonElement(it.third).jsonObject
                BigDecimal(obj["amount"]!!.jsonPrimitive.content).compareTo(BigDecimal("100.00")) == 0
                    && obj["paymentMode"]!!.jsonPrimitive.content == "UPI"
            },
        )

        // Retry s-2 as well (in SalesViewModel while shop-2 is active) and assert original s-2 amount/mode/branch
        failNextS2Response = false
        val s2Defaults = salesVm.uiState.value.pendingPayments.dialogDefaultsFor("s-2")
        salesVm.recordPayment("s-2", s2Defaults.amountText, s2Defaults.paymentMode)
        salesVm.uiState.awaitState { !it.isSubmittingPayment && !it.pendingPayments.containsKey("s-2") }
        val expectedS2Key = s2Keys.single()
        assertEquals(2, s2Requests.size)
        assertTrue(s2Requests.all { it.first == expectedS2Key && it.second == "shop-1" })
        assertTrue(
            s2Requests.all {
                val obj = MuhaasibJson.instance.parseToJsonElement(it.third).jsonObject
                BigDecimal(obj["amount"]!!.jsonPrimitive.content).compareTo(BigDecimal("50.00")) == 0
                    && obj["paymentMode"]!!.jsonPrimitive.content == "Cash"
            },
        )

        // 5. After s-1 settles, a genuinely new payment on s-1 gets a fresh Idempotency-Key
        custVm.recordBillPayment("c1", "s-1", "25", "Cash")
        custVm.uiState.awaitState { !it.isSubmittingPayment && !it.isLoadingAccount }
        assertEquals(2, s1Keys.size)
    }

    @Test
    fun customersAndSalesViewModels_scopeLatePaymentErrorsToSubmittingDetail_andGuardOriginalBranch() = runBlocking {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-o",
                refreshToken = "t1.ro",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-o",
                displayName = "Owner",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("shop-1", "shop-2"),
                permissions = listOf("pos:checkout"),
                isOwner = true,
                deviceId = "dev-o",
                activeBranchId = "shop-1",
            ),
        )
        db.branchDao().replaceAllWithSync(
            listOf(
                BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs()),
                BranchEntity("shop-2", "S02", "Shop 2", null, null, "Shop", true, true, true, clock.nowEpochMs()),
            ),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )

        var paymentDispatched = CompletableDeferred<Unit>()
        var releasePaymentFailure = CompletableDeferred<Unit>()
        var holdNextPayment = true
        var failReconcileAsNotFound = false
        var hitCount = 0
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/customers" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                "/api/customers/c1" -> MockResponse().setResponseCode(200).setBody("""{"id":"c1","name":"Ali","phone":"999","creditLimit":1000,"currentCreditBalance":300,"branchBalances":[]}""")
                "/api/customers/c2" -> MockResponse().setResponseCode(200).setBody("""{"id":"c2","name":"Bina","phone":"888","creditLimit":1000,"currentCreditBalance":200,"branchBalances":[]}""")
                "/api/customers/c1/credit-balance" -> MockResponse().setResponseCode(200).setBody("""{"customerId":"c1","consolidatedBalance":300,"branchBalances":[]}""")
                "/api/customers/c2/credit-balance" -> MockResponse().setResponseCode(200).setBody("""{"customerId":"c2","consolidatedBalance":200,"branchBalances":[]}""")
                "/api/customers/c1/sales" -> MockResponse().setResponseCode(200).setBody(
                    """{"items":[{"id":"s-1","invoiceNumber":"INV-A1","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":300,"amountPaid":0,"balance":300,"status":"Active","invoiceType":"TaxInvoice","branchId":"shop-1"}],"totalCount":1,"page":1,"pageSize":100}""",
                )
                "/api/customers/c2/sales" -> MockResponse().setResponseCode(200).setBody(
                    """{"items":[{"id":"s-2","invoiceNumber":"INV-B2","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":200,"amountPaid":0,"balance":200,"status":"Active","invoiceType":"TaxInvoice","branchId":"shop-1"}],"totalCount":1,"page":1,"pageSize":100}""",
                )
                "/api/customers/c1/ledger", "/api/customers/c2/ledger" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                "/api/sales" -> MockResponse().setResponseCode(200).setBody(
                    """{"items":[{"id":"s-1","invoiceNumber":"INV-A1","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":300,"amountPaid":0,"balance":300,"status":"Active","invoiceType":"TaxInvoice","branchId":"shop-1"},{"id":"s-2","invoiceNumber":"INV-B2","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":200,"amountPaid":0,"balance":200,"status":"Active","invoiceType":"TaxInvoice","branchId":"shop-1"}],"totalCount":2,"page":1,"pageSize":100}""",
                )
                "/api/sales/s-1" -> MockResponse().setResponseCode(200).setBody(
                    """{"id":"s-1","invoiceNumber":"INV-A1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":300,"discount":0,"amountPaid":0,"balance":300,"status":"Active","items":[],"payments":[],"branchId":"shop-1"}""",
                )
                "/api/sales/s-2" -> MockResponse().setResponseCode(200).setBody(
                    """{"id":"s-2","invoiceNumber":"INV-B2","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":200,"discount":0,"amountPaid":0,"balance":200,"status":"Active","items":[],"payments":[],"branchId":"shop-1"}""",
                )
                "/api/sales/s-1/payments/reconcile" -> if (failReconcileAsNotFound) {
                    MockResponse().setResponseCode(422).setBody("""{"code":"sale_not_found","title":"Sale was not found."}""")
                } else {
                    MockResponse().setResponseCode(200).setBody(
                        """{"status":"AbortedNotRecorded","sale":{"id":"s-1","invoiceNumber":"INV-A1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":300,"discount":0,"amountPaid":0,"balance":300,"status":"Active","items":[],"payments":[],"branchId":"shop-1"}}""",
                    )
                }
                "/api/sales/s-1/payments" -> {
                    hitCount++
                    if (holdNextPayment) {
                        paymentDispatched.complete(Unit)
                        runBlocking { releasePaymentFailure.await() }
                    }
                    MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Payment timed out"}""")
                }
                else -> MockResponse().setResponseCode(404)
            }
        }

        val custVm = track(CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
        val custMessages = MutableStateFlow<List<String>>(emptyList())
        val custMsgJob = launch { custVm.messages.collect { msg -> custMessages.update { it + msg } } }
        try {
            custVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }
            custVm.openCustomerAccount("c1")
            custVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount?.detail?.id == "c1" }

            custVm.recordBillPayment("c1", "s-1", "100", "Cash")
            try {
                withTimeout(5_000) { paymentDispatched.await() }
                custVm.closeCustomerAccount()
                custVm.openCustomerAccount("c2")
                custVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount?.detail?.id == "c2" }
            } finally {
                releasePaymentFailure.complete(Unit)
            }

            val receivedCustMsgs = withTimeout(5_000) {
                custMessages.first { msgs -> msgs.any { it.contains("INV-A1") && it.contains("timed out", ignoreCase = true) } }
            }
            assertTrue(receivedCustMsgs.any { it.contains("INV-A1") && it.contains("timed out", ignoreCase = true) })
            val afterCustFail = custVm.uiState.awaitState { !it.isSubmittingPayment }
            assertEquals("c2", afterCustFail.selectedAccount?.detail?.id)
            assertNull(afterCustFail.paymentDialogError)
            assertTrue(afterCustFail.pendingPayments.containsKey("s-1"))
        } finally {
            custMsgJob.cancel()
        }

        // Same late-error detail isolation check on SalesViewModel (close s-1 & open s-2 while s-1 failure is in flight)
        paymentDispatched = CompletableDeferred()
        releasePaymentFailure = CompletableDeferred()
        val salesVm = track(SalesViewModel(authRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler))
        val salesMessages = MutableStateFlow<List<String>>(emptyList())
        val salesMsgJob = launch { salesVm.messages.collect { msg -> salesMessages.update { it + msg } } }
        try {
            salesVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }
            salesVm.openSaleDetail("s-1")
            salesVm.uiState.awaitState { !it.isLoadingDetail && it.selectedSale?.id == "s-1" }

            salesVm.recordPayment("s-1", "100", "Cash")
            try {
                withTimeout(5_000) { paymentDispatched.await() }
                salesVm.closeSaleDetail()
                salesVm.openSaleDetail("s-2")
                salesVm.uiState.awaitState { !it.isLoadingDetail && it.selectedSale?.id == "s-2" }
            } finally {
                releasePaymentFailure.complete(Unit)
            }

            val receivedSalesMsgs = withTimeout(5_000) {
                salesMessages.first { msgs -> msgs.any { it.contains("INV-A1") && it.contains("timed out", ignoreCase = true) } }
            }
            assertTrue(receivedSalesMsgs.any { it.contains("INV-A1") && it.contains("timed out", ignoreCase = true) })
            val afterSalesFail = salesVm.uiState.awaitState { !it.isSubmittingPayment }
            assertEquals("s-2", afterSalesFail.selectedSale?.id)
            assertNull(afterSalesFail.paymentDialogError)
        } finally {
            salesMsgJob.cancel()
        }

        // Branch-access restriction within the SAME session generation (e.g., refreshed token loses shop-1 access)
        holdNextPayment = false
        val currentGen = sessionVault.currentGeneration()
        val updatedSameGen = sessionVault.saveRefreshedSessionIfGeneration(
            expectedGeneration = currentGen,
            updated = sessionVault.getSession()!!.copy(
                allBranches = false,
                branchIds = listOf("shop-2"),
                activeBranchId = "shop-2",
            ),
        )
        assertTrue(updatedSameGen)

        custVm.openCustomerAccount("c1")
        custVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount?.detail?.id == "c1" }
        val hitsBeforeRestrictedRetry = hitCount
        custVm.recordBillPayment("c1", "s-1", "100", "Cash")
        val restrictedState = custVm.uiState.awaitState { it.paymentDialogError?.code == "original_branch_unavailable" }
        assertEquals("original_branch_unavailable", restrictedState.paymentDialogError?.code)
        assertEquals(hitsBeforeRestrictedRetry, hitCount)

        // Direct discard of an UNRECONCILED pending retry is blocked until server Verify runs
        custVm.discardPendingRetry("s-1")
        assertEquals("payment_reconciliation_required", custVm.uiState.value.paymentDialogError?.code)
        assertEquals(true, custVm.uiState.value.pendingPayments.containsKey("s-1"))

        // While restricted to shop-2 (no access to shop-1 sale), server verify returns 422 sale_not_found -> draft remains
        failReconcileAsNotFound = true
        custVm.reconcilePendingPayment("c1", "s-1")
        val restrictedVerifyErr = custVm.uiState.awaitState { !it.isSubmittingPayment && it.paymentDialogError?.code == "sale_not_found" }
        assertEquals("sale_not_found", restrictedVerifyErr.paymentDialogError?.code)
        assertEquals(true, restrictedVerifyErr.pendingPayments.containsKey("s-1"))

        // Restoring shop-1 access allows Verify on Server (AbortedNotRecorded) to fence key and clear pending retry cleanly
        failReconcileAsNotFound = false
        assertTrue(
            sessionVault.saveRefreshedSessionIfGeneration(
                expectedGeneration = currentGen,
                updated = sessionVault.getSession()!!.copy(
                    allBranches = false,
                    branchIds = listOf("shop-1", "shop-2"),
                    activeBranchId = "shop-1",
                ),
            ),
        )
        custVm.reconcilePendingPayment("c1", "s-1")
        custVm.uiState.awaitState { !it.isSubmittingPayment && !it.pendingPayments.containsKey("s-1") }
        assertNull(custVm.uiState.value.paymentDialogError)
        assertEquals(false, custVm.uiState.value.pendingPayments.containsKey("s-1"))
    }

    @Test
    fun posViewModel_normalizesTransmittedAmounts_andBlocksCheckoutWhileQuickCustomerPending() = runBlocking {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-qc",
                refreshToken = "t1.rqc",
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
        val createEntered = CompletableDeferred<Unit>()
        val releaseCreate = CompletableDeferred<Unit>()
        val checkoutCalls = java.util.concurrent.CopyOnWriteArrayList<Pair<String?, String>>()
        var failFirstCheckout = true
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/inventory" -> MockResponse().setResponseCode(200).setBody(
                    """{"items":[{"productId":"prod-1","branchId":"shop-1","productName":"Mixer","category":"Appliances","stockQty":5,"costPrice":400.00,"effectiveSellPrice":500.00,"gstRate":0.00,"stockStatus":"InStock"}],"totalCount":1,"page":1,"pageSize":100}""",
                )
                "/api/customers" -> {
                    if (request.method == "POST") {
                        createEntered.complete(Unit)
                        runBlocking { releaseCreate.await() }
                        MockResponse().setResponseCode(201).setBody("""{"id":"cust-b"}""")
                    } else {
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"cust-b","name":"Cust B","phone":"999","totalPurchases":0,"currentCreditBalance":0}],"totalCount":1,"page":1,"pageSize":100}""",
                        )
                    }
                }
                "/api/pos/checkout" -> {
                    checkoutCalls.add(request.getHeader("Idempotency-Key") to request.body.readUtf8())
                    if (failFirstCheckout) {
                        MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Lost reply"}""")
                    } else {
                        MockResponse().setResponseCode(201).setBody("""{"saleId":"s-qc","invoiceNumber":"INV-QC","grandTotal":499.00,"amountPaid":499.00,"balance":0.00,"saleDate":"2026-12-16T10:15:00+00:00"}""")
                    }
                }
                else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
            }
        }

        val vm = track(PosViewModel(authRepo, catalogueRepo, customerRepo, salesRepo, clock, networkMonitor, outboxRepo, syncScheduler, barcodeRepo))
        val item = vm.uiState.awaitState { it.cachedCatalogue.isNotEmpty() && !it.isSyncing }.cachedCatalogue.single()
        vm.addCachedItemToCart(item)

        // Start quick customer B while creating -> checkout must be blocked!
        vm.createQuickCustomer("Cust B", "999")
        try {
            withTimeout(5_000) { createEntered.await() }
            vm.uiState.awaitState { it.isCreatingCustomer }
            vm.submitOnlineCheckout()
            val blocked = vm.uiState.awaitState { it.error?.code == "customer_creation_in_progress" }
            assertEquals(0, checkoutCalls.size)
            assertEquals("customer_creation_in_progress", blocked.error?.code)
        } finally {
            releaseCreate.complete(Unit)
        }
        val withCustB = vm.uiState.awaitState { !it.isCreatingCustomer && it.selectedCustomer?.id == "cust-b" }
        assertEquals("cust-b", withCustB.selectedCustomer?.id)

        // Transmitted discount & payment are normalized once ("1.00" vs "1.001") and reuse identical key + JSON body!
        vm.onDiscountChanged("1.00")
        vm.onAmountPaidChanged("499.00")
        vm.submitOnlineCheckout()
        vm.uiState.awaitState { !it.isSubmittingCheckout && it.error != null }

        vm.onDiscountChanged("1.001")
        vm.onAmountPaidChanged("499.004")
        failFirstCheckout = false
        vm.submitOnlineCheckout()
        vm.uiState.awaitState { !it.isSubmittingCheckout && it.receipt?.saleId == "s-qc" }

        assertEquals(2, checkoutCalls.size)
        assertEquals(checkoutCalls[0].first, checkoutCalls[1].first)
        assertEquals(checkoutCalls[0].second, checkoutCalls[1].second)
        assertEquals(true, checkoutCalls[0].second.contains(""""invoiceDiscount":1.00"""))
        assertEquals(true, checkoutCalls[0].second.contains(""""amount":499.00"""))
        assertEquals(true, checkoutCalls[0].second.contains(""""customerId":"cust-b""""))
    }

    @Test
    fun customersAndSalesViewModels_handlePostPaymentRefreshFailures_separateDetailLoading_andGuardOlderDevices() = runBlocking {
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

        var failPostPaymentDetail = true
        var returnNullBalance = false
        val firstDeviceLoadEntered = CompletableDeferred<Unit>()
        val releaseFirstDeviceLoad = CompletableDeferred<Unit>()
        var deviceGetCount = 0
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val p = request.path?.substringBefore('?')
                return when (p) {
                    "/api/customers" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    "/api/customers/c1" -> MockResponse().setResponseCode(200).setBody("""{"id":"c1","name":"Ali","phone":"999","creditLimit":1000,"currentCreditBalance":300,"branchBalances":[]}""")
                    "/api/customers/c1/credit-balance" -> MockResponse().setResponseCode(200).setBody("""{"customerId":"c1","consolidatedBalance":300,"branchBalances":[]}""")
                    "/api/customers/c1/sales" -> if (failPostPaymentDetail) {
                        MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Sales refresh failed"}""")
                    } else {
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"s-1","invoiceNumber":"INV-1","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":300,"amountPaid":100,"balance":200,"status":"Active","invoiceType":"TaxInvoice","branchId":"shop-1"}],"totalCount":1,"page":1,"pageSize":100}""",
                        )
                    }
                    "/api/customers/c1/ledger" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    "/api/sales" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    "/api/sales/s-1" -> if (failPostPaymentDetail) {
                        MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Detail refresh failed"}""")
                    } else {
                        MockResponse().setResponseCode(200).setBody(
                            """{"id":"s-1","invoiceNumber":"INV-1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":300,"discount":0,"amountPaid":150,"balance":150,"status":"Active","items":[],"payments":[],"branchId":"shop-1"}""",
                        )
                    }
                    "/api/sales/s-1/payments" -> if (returnNullBalance) {
                        MockResponse().setResponseCode(200).setBody("""{"paymentId":"p2"}""")
                    } else {
                        MockResponse().setResponseCode(200).setBody("""{"paymentId":"p1","newAmountPaid":200.00,"newBalance":100.00}""")
                    }
                    "/api/devices" -> {
                        val idx = ++deviceGetCount
                        if (idx == 1) {
                            firstDeviceLoadEntered.complete(Unit)
                            runBlocking { releaseFirstDeviceLoad.await() }
                            MockResponse().setResponseCode(200).setBody("""[{"id":"d1","deviceId":"dev-1","friendlyName":"Phone","platform":"Android","status":"Pending"}]""")
                        } else {
                            MockResponse().setResponseCode(200).setBody("""[{"id":"d1","deviceId":"dev-1","friendlyName":"Phone","platform":"Android","status":"Approved"}]""")
                        }
                    }
                    "/api/devices/d1/approve" -> MockResponse().setResponseCode(200).setBody(
                        """{"id":"d1","deviceId":"dev-1","friendlyName":"Phone","platform":"Android","status":"Approved"}""",
                    )
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        // 1. CustomersViewModel keeps requiresBalanceRefresh=true when post-payment refresh fails, then clears on retry
        failPostPaymentDetail = false
        val custVm = track(CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
        custVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }
        custVm.openCustomerAccount("c1")
        custVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount != null }

        failPostPaymentDetail = true
        custVm.recordBillPayment("c1", "s-1", "100", "Cash")
        val custStale = custVm.uiState.awaitState { !it.isSubmittingPayment && it.selectedAccount?.requiresBalanceRefresh == true }
        assertNotNull(custStale.selectedAccount?.accountRefreshError)

        failPostPaymentDetail = false
        custVm.openCustomerAccount("c1")
        val custRefreshed = custVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount?.requiresBalanceRefresh == false }
        assertNull(custRefreshed.selectedAccount?.accountRefreshError)

        // 2. SalesViewModel updates selectedSale balance immediately from confirmed payment, separates isLoadingDetail from isSyncing, and marks stale if balance null
        val salesVm = track(SalesViewModel(authRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler))
        salesVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }
        salesVm.openSaleDetail("s-1")
        salesVm.uiState.awaitState { !it.isLoadingDetail && it.selectedSale != null }

        failPostPaymentDetail = true
        salesVm.recordPayment("s-1", "50", "Cash")
        val salesWithConfirmedBalance = salesVm.uiState.awaitState { !it.isSubmittingPayment && !it.isLoadingDetail && it.detailError != null }
        assertEquals(BigDecimal("100.00"), salesWithConfirmedBalance.selectedSale?.balance)
        assertEquals(false, salesWithConfirmedBalance.isDetailBalanceStale)
        assertEquals(false, salesWithConfirmedBalance.isSyncing)

        returnNullBalance = true
        salesVm.recordPayment("s-1", "25", "Cash")
        val salesUnknownBalance = salesVm.uiState.awaitState { !it.isSubmittingPayment && !it.isLoadingDetail && it.isDetailBalanceStale }
        assertEquals(true, salesUnknownBalance.isDetailBalanceStale)
        salesVm.closeSaleDetail()
        val salesClosed = salesVm.uiState.awaitState { it.selectedSale == null }
        assertEquals(false, salesClosed.isLoadingDetail)
        assertNull(salesClosed.detailError)

        // 3. SettingsViewModel ignores an older listDevices response that completes after post-approval refresh
        val singleThreadMain = Executors.newSingleThreadExecutor().asCoroutineDispatcher()
        Dispatchers.setMain(singleThreadMain)
        try {
            val firstListReturned = CompletableDeferred<Unit>()
            val trackingDeviceRepo = object : DeviceRepository(apiProvider, singleThreadMain) {
                private val callNum = AtomicInteger(0)
                override suspend fun listDevices(status: String?): com.muhaasib.app.core.network.AppResult<List<com.muhaasib.app.api.generated.models.DeviceDto>> {
                    val callIndex = callNum.incrementAndGet()
                    return super.listDevices(status).also {
                        if (callIndex == 1) {
                            firstListReturned.complete(Unit)
                        }
                    }
                }
            }
            val settingsVm = track(SettingsViewModel(authRepo, trackingDeviceRepo, BusinessSettingsRepository(apiProvider, authRepo), databaseKeyManager, com.muhaasib.app.core.printing.PrinterPreferences(context), com.muhaasib.app.ocr.OcrPreferences(context)))
            try {
                withTimeout(5_000) { firstDeviceLoadEntered.await() }
                settingsVm.approveDevice(
                    com.muhaasib.app.api.generated.models.DeviceDto(
                        id = "d1",
                        deviceId = "dev-1",
                        friendlyName = "Phone",
                        platform = "Android",
                        status = "Pending",
                    ),
                )
                settingsVm.uiState.awaitState { !it.isLoadingDevices && it.devices.singleOrNull()?.status == "Approved" }
            } finally {
                releaseFirstDeviceLoad.complete(Unit)
            }
            // Wait for the stale Pending response to actually return to SettingsViewModel, then queue a barrier
            // on singleThreadMain so SettingsViewModel's continuation has deterministically executed.
            withTimeout(5_000) { firstListReturned.await() }
            withContext(singleThreadMain) { }
            val finalSettings = settingsVm.uiState.awaitState { !it.isLoadingDevices }
            assertEquals("Approved", finalSettings.devices.single().status)

            // Failed durable sign-out surfaces local_signout_failed on SettingsViewModel & SessionViewModel
            val sessionVm = track(SessionViewModel(authRepo, networkMonitor, sessionEventBus, LocalePreferences(vault)))
            val sessionMsgs = MutableStateFlow<List<String>>(emptyList())
            val msgJob = launch { sessionVm.snackbarMessages.collect { msg -> sessionMsgs.update { it + msg } } }
            try {
                vault.failRemoves = true
                settingsVm.signOut()
                val errState = settingsVm.uiState.awaitState { it.error?.code == "local_signout_failed" }
                assertEquals("local_signout_failed", errState.error?.code)

                sessionVm.signOut()
                val received = withTimeout(5_000) { sessionMsgs.first { it.isNotEmpty() } }
                assertTrue(received.any { it.contains("clear saved", ignoreCase = true) })
            } finally {
                vault.failRemoves = false
                msgJob.cancel()
            }

            // Cache-purge error on signed-out transition surfaces via SessionViewModel.signedOutCleanupError
            // even after Settings ViewModel is disposed, and retryPendingCleanup() clears it when DB recovers
            // while removing seeded Room rows.
            db.productDao().replaceAllWithSync(
                listOf(
                    com.muhaasib.app.data.local.ProductCacheEntity(
                        id = "p-vm-purge",
                        name = "VM Cleanup Item",
                        category = "Cat",
                        sellPrice = BigDecimal("50.00"),
                        purchasePrice = BigDecimal("25.00"),
                        gstRate = BigDecimal.ZERO,
                        isTaxable = false,
                        hsnCode = null,
                        description = null,
                        isActive = true,
                        lastSyncedAtEpochMs = clock.nowEpochMs(),
                    ),
                ),
                clock.nowEpochMs(),
                db.syncMetadataDao(),
            )
            assertEquals(1, db.productDao().observeProducts("").first().size)
            var failDbCacheClear = true
            val clearRetryDb = object : MuhaasibDatabase() {
                override fun branchDao() = db.branchDao()
                override fun productDao() = db.productDao()
                override fun inventoryDao() = db.inventoryDao()
                override fun customerDao() = db.customerDao()
                override fun saleDao() = db.saleDao()
                override fun syncMetadataDao() = db.syncMetadataDao()
                override fun outboxDao() = db.outboxDao()
                override fun provisionalInventoryDao() = db.provisionalInventoryDao()
                override fun queueLimitCacheDao() = db.queueLimitCacheDao()
                override fun barcodeCacheDao() = db.barcodeCacheDao()
                override fun invoiceRangeDao() = db.invoiceRangeDao()
                override fun createOpenHelper(config: androidx.room.DatabaseConfiguration) = db.openHelper
                override fun createInvalidationTracker() = db.invalidationTracker
                override fun clearAllTables() = db.clearAllTables()
                override suspend fun clearAllCachedData() {
                    if (failDbCacheClear) throw java.io.IOException("Simulated cache delete error")
                    db.clearAllCachedData()
                }
            }
            val cleanupAuthRepo = AuthRepository(
                apiProvider,
                sessionVault,
                DeviceIdentityProvider(sessionVault),
                db.branchDao(),
                db.syncMetadataDao(),
                clearRetryDb,
                clock,
                cacheCoordinator,
            )
            val cleanupSessionVm = track(SessionViewModel(cleanupAuthRepo, networkMonitor, sessionEventBus, LocalePreferences(vault)))
            cleanupSessionVm.signOut()
            val withCleanupErr = cleanupSessionVm.state.awaitState { it.session == null && it.signedOutCleanupError?.code == "local_cache_purge_failed" }
            assertEquals("local_cache_purge_failed", withCleanupErr.signedOutCleanupError?.code)
            assertEquals("Seeded row must remain while purge fails", 1, db.productDao().observeProducts("").first().size)
            failDbCacheClear = false
            cleanupSessionVm.retryPendingCleanup()
            val afterCleanupRetry = cleanupSessionVm.state.awaitState { it.signedOutCleanupError == null }
            assertNull(afterCleanupRetry.signedOutCleanupError)
            assertTrue("retryPendingCleanup must remove seeded Room rows", db.productDao().observeProducts("").first().isEmpty())
        } finally {
            // Drain all active ViewModels before swapping Dispatchers.Main back to avoid TestMainDispatcher races with Room flows.
            val jobs = createdViewModels.mapNotNull { it.viewModelScope.coroutineContext[Job] }
            jobs.forEach { it.cancel() }
            withTimeoutOrNull(2_000) {
                jobs.forEach { it.join() }
            }
            createdViewModels.clear()
            Dispatchers.setMain(mainDispatcher)
            singleThreadMain.close()
        }
    }

    @Test
    fun paymentSafety_guardsInFlightCrossTab_reconcilesConfirmedAndExpired_preventsHistoricalReplayOverwrite_andBoundsPosMoney() = runBlocking {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-safety",
                refreshToken = "t1.rs",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-s",
                displayName = "Cashier",
                tenantId = "t-1",
                allBranches = true,
                branchIds = emptyList(),
                permissions = listOf("pos:checkout"),
                isOwner = true,
                deviceId = "dev-s",
                activeBranchId = null, // No active branch initially
            ),
        )
        assertNull(sessionVault.getSession()?.activeBranchId)

        var failNextCustomerSync = false
        var saleDetailBalance = BigDecimal("700.00")
        var salePaymentsJson = "[]"
        var reconcileStatus = "AbortedNotRecorded"
        val paymentInFlightEntered = CompletableDeferred<Unit>()
        val releasePaymentInFlight = CompletableDeferred<Unit>()
        var holdPaymentInFlight = true
        var failPaymentWithReplayOnNext = false
        var holdNextSaleDetail = false
        var detailGetEntered = CompletableDeferred<Unit>()
        var releaseDetailGet = CompletableDeferred<Unit>()
        val totalPaymentPosts = AtomicInteger(0)
        val reconciledCaptures = java.util.concurrent.CopyOnWriteArrayList<Pair<String?, String?>>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/customers" -> if (failNextCustomerSync) {
                    MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Customer list failed"}""")
                } else {
                    MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                }
                "/api/customers/c1" -> MockResponse().setResponseCode(200).setBody("""{"id":"c1","name":"Ali","phone":"999","creditLimit":1000,"currentCreditBalance":$saleDetailBalance,"branchBalances":[]}""")
                "/api/customers/c1/credit-balance" -> MockResponse().setResponseCode(200).setBody("""{"customerId":"c1","consolidatedBalance":$saleDetailBalance,"branchBalances":[]}""")
                "/api/customers/c1/sales" -> MockResponse().setResponseCode(200).setBody(
                    """{"items":[{"id":"s-1","invoiceNumber":"INV-S1","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":1000,"amountPaid":${BigDecimal("1000.00").subtract(saleDetailBalance)},"balance":$saleDetailBalance,"status":"Active","invoiceType":"TaxInvoice","branchId":"shop-1"}],"totalCount":1,"page":1,"pageSize":100}""",
                )
                "/api/customers/c1/ledger" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                "/api/sales" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                "/api/sales/s-1" -> {
                    if (holdNextSaleDetail) {
                        detailGetEntered.complete(Unit)
                        runBlocking { releaseDetailGet.await() }
                    }
                    MockResponse().setResponseCode(200).setBody(
                        """{"id":"s-1","invoiceNumber":"INV-S1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":1000.00,"discount":0.00,"amountPaid":${BigDecimal("1000.00").subtract(saleDetailBalance)},"balance":$saleDetailBalance,"status":"Active","items":[],"payments":$salePaymentsJson,"branchId":"shop-1"}""",
                    )
                }
                "/api/sales/s-1/payments/reconcile" -> {
                    val bodyText = request.body.readUtf8()
                    val obj = MuhaasibJson.instance.parseToJsonElement(bodyText) as kotlinx.serialization.json.JsonObject
                    val reqOpId = (obj["operationId"] as? kotlinx.serialization.json.JsonPrimitive)?.content
                    val reqIdemKey = (obj["idempotencyKey"] as? kotlinx.serialization.json.JsonPrimitive)?.content
                    reconciledCaptures.add(reqOpId to reqIdemKey)
                    MockResponse().setResponseCode(200).setBody(
                        """{"status":"$reconcileStatus","sale":{"id":"s-1","invoiceNumber":"INV-S1","invoiceType":"TaxInvoice","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":1000.00,"discount":0.00,"amountPaid":${BigDecimal("1000.00").subtract(saleDetailBalance)},"balance":$saleDetailBalance,"status":"Active","items":[],"payments":$salePaymentsJson,"branchId":"shop-1"}}""",
                    )
                }
                "/api/sales/s-1/payments" -> {
                    val idx = totalPaymentPosts.incrementAndGet()
                    if (holdPaymentInFlight && idx == 1) {
                        paymentInFlightEntered.complete(Unit)
                        runBlocking { releasePaymentInFlight.await() }
                        MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Timeout"}""")
                    } else if (failPaymentWithReplayOnNext) {
                        // Simulate replayed historical balance 900.00 while actual server detail has 700.00 (another terminal posted 200)
                        MockResponse()
                            .setResponseCode(200)
                            .addHeader("Idempotent-Replayed", "true")
                            .setBody("""{"paymentId":"p-1","newAmountPaid":100.00,"newBalance":900.00}""")
                    } else {
                        MockResponse().setResponseCode(200).setBody("""{"paymentId":"p-2","newAmountPaid":300.00,"newBalance":700.00}""")
                    }
                }
                "/api/inventory" -> MockResponse().setResponseCode(200).setBody(
                    """{"items":[{"productId":"prod-1","branchId":"shop-1","productName":"Mixer","category":"Appliances","stockQty":5,"costPrice":400.00,"effectiveSellPrice":500.00,"gstRate":0.00,"stockStatus":"InStock"}],"totalCount":1,"page":1,"pageSize":100}""",
                )
                else -> MockResponse().setResponseCode(404)
            }
        }

        // 1. No active branch blocks payment before creating any unscoped request (branch_context_required)
        val custVm = track(CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
        val salesVm = track(SalesViewModel(authRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler))
        custVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null }
        salesVm.uiState.awaitState { !it.isSyncing && it.activeBranch == null }

        custVm.openCustomerAccount("c1")
        custVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount != null }
        custVm.recordBillPayment("c1", "s-1", "100", "Cash")
        val branchReqErr = custVm.uiState.awaitState { it.paymentDialogError?.code == "branch_context_required" }
        assertEquals("branch_context_required", branchReqErr.paymentDialogError?.code)
        assertEquals(0, totalPaymentPosts.get())

        // 2. Sync branches and select shop-1, start payment in Customers -> Sales cannot discard or replace while in-flight across tabs!
        runBlocking {
            db.branchDao().replaceAllWithSync(
                listOf(BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs())),
                clock.nowEpochMs(),
                db.syncMetadataDao(),
            )
        }
        authRepo.selectBranch("shop-1")
        salesVm.uiState.awaitState { it.activeBranch?.id == "shop-1" && !it.isSyncing && it.lastSyncedMs != null }
        salesVm.openSaleDetail("s-1")
        salesVm.uiState.awaitState { !it.isLoadingDetail && it.selectedSale != null }
        custVm.recordBillPayment("c1", "s-1", "100", "UPI")
        try {
            withTimeout(5_000) { paymentInFlightEntered.await() }
            val inFlightDraft = salesVm.uiState.awaitState { it.pendingPayments["s-1"]?.isInFlight == true }.pendingPayments["s-1"]!!
            assertTrue(inFlightDraft.isInFlight)
            salesVm.discardPendingRetry("s-1")
            assertEquals("payment_in_flight", salesVm.uiState.value.paymentDialogError?.code)
            salesVm.dismissPaymentDialogError()
            assertNull(salesVm.uiState.value.paymentDialogError)
            salesVm.recordPayment("s-1", "100", "UPI")
            val blockedSalesErr = salesVm.uiState.awaitState { it.paymentDialogError?.code == "payment_in_flight" }
            assertEquals("payment_in_flight", blockedSalesErr.paymentDialogError?.code)
            assertEquals(1, totalPaymentPosts.get())
        } finally {
            releasePaymentInFlight.complete(Unit)
        }
        custVm.uiState.awaitState { !it.isSubmittingPayment && it.pendingPayments["s-1"]?.isInFlight == false }

        // 3. Replayed response with historical newBalance=900.00 must NOT overwrite current detail balance 700.00
        // even WHILE detail refresh GET is still pending, and non-replayed Customers payment surfaces + clears listRefreshError!
        holdPaymentInFlight = false
        failPaymentWithReplayOnNext = true
        holdNextSaleDetail = true
        failNextCustomerSync = true
        val salesMsgs = MutableStateFlow<List<String>>(emptyList())
        val salesMsgJob = launch { salesVm.messages.collect { m -> salesMsgs.update { it + m } } }
        try {
            salesVm.recordPayment("s-1", "100", "UPI")
            withTimeout(5_000) { detailGetEntered.await() }
            // Detail GET is still blocked -> verify balance was NOT overwritten to historical 900.00!
            assertEquals(BigDecimal("700.00"), salesVm.uiState.value.selectedSale?.balance)
            val replayedMsg = withTimeout(5_000) { salesMsgs.first { it.isNotEmpty() } }.single()
            assertTrue(replayedMsg.contains("confirmed", ignoreCase = true))
            assertFalse("Replayed confirmation must not quote historical balance", replayedMsg.contains("900"))
        } finally {
            holdNextSaleDetail = false
            releaseDetailGet.complete(Unit)
            salesMsgJob.cancel()
        }
        val afterSalesReplay = salesVm.uiState.awaitState { !it.isSubmittingPayment && !it.isLoadingDetail }
        assertEquals(BigDecimal("700.00"), afterSalesReplay.selectedSale?.balance)

        // Reset replay flag -> fresh Customers payment while customer list sync fails -> confirms AND surfaces listRefreshError,
        // then subsequent sync clears listRefreshError back to null!
        failPaymentWithReplayOnNext = false
        val custMsgs = MutableStateFlow<List<String>>(emptyList())
        val custMsgJob = launch { custVm.messages.collect { m -> custMsgs.update { it + m } } }
        try {
            custVm.recordBillPayment("c1", "s-1", "50", "Cash")
            val custConfirmed = withTimeout(5_000) { custMsgs.first { it.isNotEmpty() } }.single()
            assertTrue(custConfirmed.contains("Payment recorded", ignoreCase = true))
            val custWithListWarn = custVm.uiState.awaitState { !it.isSubmittingPayment && it.listRefreshError != null }
            assertNotNull(custWithListWarn.listRefreshError)
        } finally {
            custMsgJob.cancel()
        }
        failNextCustomerSync = false
        // Subsequent confirmed payment with succeeding customer list sync clears listRefreshError back to null
        custVm.recordBillPayment("c1", "s-1", "50", "Cash")
        val clearedWarnState = custVm.uiState.awaitState { !it.isSubmittingPayment && it.listRefreshError == null }
        assertNull(clearedWarnState.listRefreshError)

        // Non-cancellation IOException inside CustomerDao during confirmed payment keeps payment confirmed,
        // sets listRefreshError (cache_write_failed), and reloads customer account!
        val failingCustomerDao = object : CustomerDao by db.customerDao() {
            override suspend fun replaceAllWithSync(
                items: List<CustomerCacheEntity>,
                syncedAtEpochMs: Long,
                syncDao: SyncMetadataDao,
            ) {
                throw java.io.IOException("Simulated disk full")
            }
        }
        val ioCustomerRepo = CustomerRepository(apiProvider, failingCustomerDao, db.syncMetadataDao(), clock, cacheCoordinator)
        val ioCustVm = track(CustomersViewModel(authRepo, ioCustomerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
        ioCustVm.uiState.awaitState { !it.isSyncing }
        ioCustVm.openCustomerAccount("c1")
        ioCustVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount?.detail?.id == "c1" }
        ioCustVm.recordBillPayment("c1", "s-1", "50", "Cash")
        val ioConfirmedState = ioCustVm.uiState.awaitState { !it.isSubmittingPayment && it.listRefreshError != null }
        assertEquals("cache_write_failed", ioConfirmedState.listRefreshError?.code)
        assertEquals(false, ioConfirmedState.selectedAccount?.requiresBalanceRefresh)

        // Non-cancellation IOException inside SaleDao during confirmed Sales payment keeps payment confirmed,
        // sets listRefreshError (cache_write_failed), clears isSyncing, and reloads sale detail (reflecting server GET balance 650.00 != POST 700.00)!
        val failingSaleDao = object : SaleDao by db.saleDao() {
            override suspend fun replaceForBranchWithSync(
                branchId: String,
                items: List<SaleCacheEntity>,
                syncedAtEpochMs: Long,
                syncDao: SyncMetadataDao,
            ) {
                throw java.io.IOException("Simulated disk full in sales cache")
            }
        }
        val ioSalesRepo = PosAndSalesRepository(apiProvider, failingSaleDao, db.syncMetadataDao(), clock, cacheCoordinator)
        val ioSalesVm = track(SalesViewModel(authRepo, ioSalesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler))
        ioSalesVm.uiState.awaitState { !it.isSyncing && it.error != null }
        ioSalesVm.openSaleDetail("s-1")
        ioSalesVm.uiState.awaitState { !it.isLoadingDetail && it.selectedSale?.id == "s-1" }
        saleDetailBalance = BigDecimal("650.00")
        ioSalesVm.recordPayment("s-1", "50", "Cash")
        val ioSalesConfirmed = ioSalesVm.uiState.awaitState {
            !it.isSubmittingPayment && !it.isSyncing && !it.isLoadingDetail && it.listRefreshError != null && it.lastPaymentSuccessSaleId == "s-1"
        }
        assertEquals("cache_write_failed", ioSalesConfirmed.listRefreshError?.code)
        assertFalse(ioSalesConfirmed.isSyncing)
        assertFalse(ioSalesConfirmed.isDetailBalanceStale)
        assertEquals(BigDecimal("650.00"), ioSalesConfirmed.selectedSale?.balance)
        saleDetailBalance = BigDecimal("700.00")

        // 4. Persistence across cold restart, ViewModel cancellation recovery, monotonic elapsed-time expiry,
        // stale Verify rejection, and authoritative Verify on Server reconciliation:
        val secondDispatched = CompletableDeferred<Unit>()
        val releaseSecond = CompletableDeferred<Unit>()
        var capturedOpKey: String? = null
        val prevDispatcher = server.dispatcher
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse =
                if (request.path?.substringBefore('?') == "/api/sales/s-1/payments") {
                    totalPaymentPosts.incrementAndGet()
                    capturedOpKey = request.getHeader("Idempotency-Key")
                    secondDispatched.complete(Unit)
                    runBlocking { releaseSecond.await() }
                    MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Lost reply"}""")
                } else {
                    prevDispatcher.dispatch(request)
                }
        }

        // Launch submission on a disposable ViewModel and cancel mid-flight -> releaseAbandonedInFlight clears inFlight
        // while keeping the uncertain attempt persisted in vault!
        val cancelableCustVm = track(CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
        cancelableCustVm.uiState.awaitState { !it.isSyncing }
        cancelableCustVm.recordBillPayment("c1", "s-1", "25", "Cash")
        try {
            withTimeout(5_000) { secondDispatched.await() }
            cancelableCustVm.viewModelScope.cancel()
        } finally {
            releaseSecond.complete(Unit)
        }
        val opKey = capturedOpKey!!
        salesVm.uiState.awaitState { it.pendingPayments["s-1"]?.isInFlight == false }
        assertEquals("25.00", salesVm.uiState.value.pendingPayments["s-1"]?.amountText)

        // Pre-startup cancellation via already-cancelled scope AND queued-before-dispatch cancellation on BOTH ViewModels
        val postsBeforePreCancel = totalPaymentPosts.get()
        val preCancelCustVm = track(CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
        preCancelCustVm.uiState.awaitState { !it.isSyncing }
        preCancelCustVm.viewModelScope.cancel()
        preCancelCustVm.recordBillPayment("c1", "s-1", "25", "Cash")
        assertEquals(false, salesVm.uiState.awaitState { it.pendingPayments["s-1"]?.isInFlight == false }.pendingPayments["s-1"]?.isInFlight)
        assertEquals(postsBeforePreCancel, totalPaymentPosts.get())

        val preCancelReconcileCustVm = track(CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
        preCancelReconcileCustVm.uiState.awaitState { !it.isSyncing }
        preCancelReconcileCustVm.viewModelScope.cancel()
        preCancelReconcileCustVm.reconcilePendingPayment("c1", "s-1")
        assertEquals(false, salesVm.uiState.awaitState { it.pendingPayments["s-1"]?.isInFlight == false }.pendingPayments["s-1"]?.isInFlight)

        val preCancelSalesVm = track(SalesViewModel(authRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler))
        preCancelSalesVm.uiState.awaitState { !it.isSyncing }
        preCancelSalesVm.viewModelScope.cancel()
        preCancelSalesVm.recordPayment("s-1", "25", "Cash")
        assertEquals(false, salesVm.uiState.awaitState { it.pendingPayments["s-1"]?.isInFlight == false }.pendingPayments["s-1"]?.isInFlight)
        assertEquals(postsBeforePreCancel, totalPaymentPosts.get())

        val preCancelReconcileSalesVm = track(SalesViewModel(authRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler))
        preCancelReconcileSalesVm.uiState.awaitState { !it.isSyncing }
        preCancelReconcileSalesVm.viewModelScope.cancel()
        preCancelReconcileSalesVm.reconcilePendingPayment("s-1")
        assertEquals(false, salesVm.uiState.awaitState { it.pendingPayments["s-1"]?.isInFlight == false }.pendingPayments["s-1"]?.isInFlight)

        // Queued-before-dispatch cancellation (launch queued on StandardTestDispatcher, cancelled before scheduler runs)
        val expectedDraftBeforeQueuedCancel = paymentCoordinator.observePendingDrafts().first()["s-1"]!!
        val strictPausedDispatcher = kotlinx.coroutines.test.StandardTestDispatcher()
        val reconcilesBeforeQueued = reconciledCaptures.size
        Dispatchers.setMain(strictPausedDispatcher)
        try {
            val strictQueuedCustVm = track(CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
            val strictQueuedSalesVm = track(SalesViewModel(authRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler))
            val cJob = launch { strictQueuedCustVm.uiState.collect {} }
            val sJob = launch { strictQueuedSalesVm.uiState.collect {} }
            try {
                strictPausedDispatcher.scheduler.advanceUntilIdle()
                strictQueuedCustVm.recordBillPayment("c1", "s-1", "99", "Cash")
                assertTrue("Customers isSubmittingPayment must flip true at state owner before cancel", strictQueuedCustVm.isSubmittingPaymentForTest())
                strictQueuedCustVm.viewModelScope.cancel()
                strictQueuedSalesVm.recordPayment("s-1", "99", "Cash")
                assertTrue("Sales isSubmittingPayment must flip true at state owner before cancel", strictQueuedSalesVm.isSubmittingPaymentForTest())
                strictQueuedSalesVm.viewModelScope.cancel()
                strictPausedDispatcher.scheduler.advanceUntilIdle()
                assertFalse(strictQueuedCustVm.isSubmittingPaymentForTest())
                assertFalse(strictQueuedSalesVm.isSubmittingPaymentForTest())
                assertFalse(strictQueuedCustVm.uiState.value.isSubmittingPayment)
                assertFalse(strictQueuedSalesVm.uiState.value.isSubmittingPayment)
                assertEquals(postsBeforePreCancel, totalPaymentPosts.get())
                assertEquals(reconcilesBeforeQueued, reconciledCaptures.size)
                assertEquals(expectedDraftBeforeQueuedCancel, paymentCoordinator.observePendingDrafts().first()["s-1"])
            } finally {
                cJob.cancel()
                sJob.cancel()
            }
        } finally {
            Dispatchers.setMain(mainDispatcher)
        }
        assertEquals(false, salesVm.uiState.awaitState { it.pendingPayments["s-1"]?.isInFlight == false }.pendingPayments["s-1"]?.isInFlight)

        // Bump submissionRevision to 2L via an explicit retry abandonment so cold-restart test verifies non-default revision=2L persists
        val activeGen = sessionVault.currentGeneration()
        val rev2Attempt = (paymentCoordinator.acquireAttempt(activeGen, "s-1", BigDecimal("25"), "Cash") as com.muhaasib.app.data.repository.AttemptAcquisition.Acquired).attempt
        assertEquals(2L, rev2Attempt.submissionRevision)
        paymentCoordinator.releaseAbandonedInFlight(rev2Attempt.sessionGeneration, "s-1", rev2Attempt.idempotencyKey, rev2Attempt.submissionToken)

        // Simulate cold process restart -> new PendingPaymentCoordinator restores persisted key/branch/amount/elapsed/revision=2L as uncertain, not in-flight!
        val restartedCoordinator = PendingPaymentCoordinator(sessionVault, clock, vault)
        val restoredDraft = restartedCoordinator.observePendingDrafts().first()["s-1"]!!
        assertEquals("25.00", restoredDraft.amountText)
        assertEquals("Cash", restoredDraft.paymentMode)
        assertFalse(restoredDraft.isInFlight)
        val restartedTarget = (restartedCoordinator.beginReconciliation(activeGen, "s-1") as com.muhaasib.app.data.repository.ReconciliationStartResult.Ready).target
        assertEquals(opKey, restartedTarget.idempotencyKey)
        assertEquals(2L, restartedTarget.submissionRevision)
        restartedCoordinator.releaseAbandonedInFlight(
            expectedGeneration = restartedTarget.sessionGeneration,
            saleId = "s-1",
            idempotencyKey = restartedTarget.idempotencyKey,
            submissionToken = restartedTarget.submissionToken,
        )
        val restartedAttempt = (restartedCoordinator.acquireAttempt(activeGen, "s-1", BigDecimal("25"), "Cash") as com.muhaasib.app.data.repository.AttemptAcquisition.Acquired).attempt
        assertEquals("shop-1", restartedAttempt.branchId)
        restartedCoordinator.releaseAbandonedInFlight(
            expectedGeneration = restartedAttempt.sessionGeneration,
            saleId = "s-1",
            idempotencyKey = restartedAttempt.idempotencyKey,
            submissionToken = restartedAttempt.submissionToken,
        )

        // Equivalent canonical server URL edits (e.g. adding :443 or trailing slash or host casing) MUST still restore pending payment intent
        val equivalentUrlVault = InMemoryKeyValueVault().apply {
            vault.snapshot().forEach { (k, v) -> if (k != "session_v1") putString(k, v) }
        }
        val origUrl = sessionVault.getServerBaseUrl()
        val parsedOrig = okhttp3.HttpUrl.Companion.let {
            with(it) { origUrl.toHttpUrl() }
        }
        val equivalentUrl = "${parsedOrig.scheme}://${parsedOrig.host.uppercase()}:${parsedOrig.port}/"
        val equivalentSessionVault = SessionVault(equivalentUrlVault).apply {
            setServerBaseUrl(equivalentUrl)
            saveNewSession(
                StoredSession("tok-eq", "t1.req", "2026-12-16T12:00:00Z", "u-s", "Cashier", "t-1", true, listOf("shop-1"), listOf("pos:checkout"), true, "dev-s", "shop-1"),
                expectedServerUrl = equivalentUrl,
            )
        }
        val equivalentCoordinator = PendingPaymentCoordinator(equivalentSessionVault, clock, equivalentUrlVault)
        val eqDraft = equivalentCoordinator.observePendingDrafts().first()["s-1"]
        assertNotNull("Equivalent server URL spelling must restore pending draft", eqDraft)
        assertEquals("25.00", eqDraft?.amountText)

        // Different account OR different server URL (same user/tenant) must NOT restore pending payment intent
        val otherAccountVault = InMemoryKeyValueVault().apply {
            vault.snapshot().forEach { (k, v) -> if (k != "session_v1") putString(k, v) }
        }
        val otherSessionVault = SessionVault(otherAccountVault).apply {
            setServerBaseUrl(server.url("/").toString())
            saveNewSession(
                StoredSession("tok-u2", "t1.r2", "2026-12-16T12:00:00Z", "u-2", "Other", "t-1", true, listOf("shop-1"), listOf("pos:checkout"), false, "dev-2", "shop-1"),
            )
        }
        val otherUserCoordinator = PendingPaymentCoordinator(otherSessionVault, clock, otherAccountVault)
        assertEquals(emptyMap<String, PendingPaymentDraft>(), otherUserCoordinator.observePendingDrafts().first())

        val otherServerVault = InMemoryKeyValueVault().apply {
            vault.snapshot().forEach { (k, v) -> if (k != "session_v1") putString(k, v) }
        }
        val otherServerSessionVault = SessionVault(otherServerVault).apply {
            setServerBaseUrl("https://other-server.muhaasib.example")
            saveNewSession(
                StoredSession("tok-s", "t1.rs", "2026-12-16T12:00:00Z", "u-s", "Cashier", "t-1", true, listOf("shop-1"), listOf("pos:checkout"), true, "dev-s", "shop-1"),
                expectedServerUrl = "https://other-server.muhaasib.example",
            )
        }
        val otherServerCoordinator = PendingPaymentCoordinator(otherServerSessionVault, clock, otherServerVault)
        assertEquals(emptyMap<String, PendingPaymentDraft>(), otherServerCoordinator.observePendingDrafts().first())

        // Monotonic elapsed-time expiry across BOTH live and restarted coordinators: roll wall clock BACKWARDS 1 day while advancing monotonic elapsed clock 6+ days
        val baseWall = clock.currentEpochMs
        clock.currentElapsedMs = baseWall + PendingPaymentCoordinator.SAFE_IDEMPOTENCY_WINDOW_MS + 1_000L
        clock.currentEpochMs = baseWall - 86_400_000L
        paymentCoordinator.refreshExpiry()
        restartedCoordinator.refreshExpiry()
        assertTrue(restartedCoordinator.observePendingDrafts().first()["s-1"]?.isExpired == true)
        val expiredState = salesVm.uiState.awaitState { it.pendingPayments["s-1"]?.isExpired == true }
        assertTrue(expiredState.pendingPayments["s-1"]?.isExpired == true)
        val postsBeforeExpiredRetry = totalPaymentPosts.get()
        salesVm.recordPayment("s-1", "25", "Cash")
        val expiredErrState = salesVm.uiState.awaitState { it.paymentDialogError?.code == "payment_retry_expired" }
        assertEquals("payment_retry_expired", expiredErrState.paymentDialogError?.code)
        assertEquals(postsBeforeExpiredRetry, totalPaymentPosts.get())

        // Stale Verify revision cannot clear or mutate a current slot (draft remains intact afterward)
        val currentTarget = (restartedCoordinator.beginReconciliation(activeGen, "s-1") as com.muhaasib.app.data.repository.ReconciliationStartResult.Ready).target
        assertEquals(
            com.muhaasib.app.data.repository.ReconciliationOutcome.STALE,
            restartedCoordinator.applyReconciliationResult(
                expectedGeneration = currentTarget.sessionGeneration,
                saleId = "s-1",
                idempotencyKey = currentTarget.idempotencyKey,
                expectedToken = currentTarget.submissionToken,
                expectedRevision = currentTarget.submissionRevision - 1L,
                committedOnServer = false,
            ),
        )
        assertEquals(
            com.muhaasib.app.data.repository.ReconciliationStartResult.InFlightElsewhere,
            restartedCoordinator.beginReconciliation(activeGen, "s-1"),
        )
        restartedCoordinator.releaseAbandonedInFlight(
            expectedGeneration = currentTarget.sessionGeneration,
            saleId = "s-1",
            idempotencyKey = currentTarget.idempotencyKey,
            submissionToken = currentTarget.submissionToken,
        )
        val reacquiredTarget = (restartedCoordinator.beginReconciliation(activeGen, "s-1") as com.muhaasib.app.data.repository.ReconciliationStartResult.Ready).target
        assertEquals(opKey, reacquiredTarget.idempotencyKey)
        restartedCoordinator.releaseAbandonedInFlight(
            expectedGeneration = reacquiredTarget.sessionGeneration,
            saleId = "s-1",
            idempotencyKey = reacquiredTarget.idempotencyKey,
            submissionToken = reacquiredTarget.submissionToken,
        )
        assertTrue(restartedCoordinator.observePendingDrafts().first().containsKey("s-1"))

        // Authoritative Verify on Server (Committed) via restarted coordinator resolves & clears pending slot
        // with exact captured opKey in BOTH operationId and idempotencyKey, and zero extra POST /payments
        reconcileStatus = "Committed"
        salePaymentsJson = """[{"id":"p-rec","amount":25.00,"paymentMode":"Cash","paymentDate":"2026-12-16","operationId":"$opKey"}]"""
        val restartedSalesVm = track(SalesViewModel(authRepo, salesRepo, restartedCoordinator, networkMonitor, outboxRepo, syncScheduler))
        restartedSalesVm.uiState.awaitState { it.pendingPayments.containsKey("s-1") && !it.isSyncing }
        reconciledCaptures.clear()
        restartedSalesVm.reconcilePendingPayment("s-1")
        val reconciledState = restartedSalesVm.uiState.awaitState {
            it.lastPaymentSuccessSeq > 0L && !it.isSubmittingPayment && !it.pendingPayments.containsKey("s-1")
        }
        assertNull(reconciledState.paymentDialogError)
        assertEquals(postsBeforeExpiredRetry, totalPaymentPosts.get())
        assertEquals(listOf(opKey to opKey), reconciledCaptures.toList())
        paymentCoordinator.clearAll()

        // Launch-time session generation mismatch rejects acquireAttemptOffMain without persisting under replacement session
        val oldLaunchGen = sessionVault.currentGeneration()
        val replacementGen = sessionVault.saveNewSession(
            StoredSession("tok-rep", "t1.rrep", "2026-12-16T12:00:00Z", "u-s", "Cashier", "t-1", true, listOf("shop-1"), listOf("pos:checkout"), true, "dev-s", "shop-1"),
        )!!
        assertEquals(
            com.muhaasib.app.data.repository.AttemptAcquisition.SessionRetired,
            paymentCoordinator.acquireAttemptOffMain(oldLaunchGen, "s-retired", BigDecimal("15"), "Cash"),
        )
        assertFalse(paymentCoordinator.observePendingDrafts().first().containsKey("s-retired"))

        // If synchronous disk persistence fails (failWrites = true), payment submission is blocked with zero POST /payments
        val postsBeforePersistFail = totalPaymentPosts.get()
        vault.failWrites = true
        try {
            salesVm.recordPayment("s-1", "30", "Cash")
            val persistFailSales = salesVm.uiState.awaitState { it.paymentDialogError?.code == "payment_persistence_failed" }
            assertEquals("payment_persistence_failed", persistFailSales.paymentDialogError?.code)
            assertFalse(persistFailSales.pendingPayments.containsKey("s-1"))

            custVm.recordBillPayment("c1", "s-1", "30", "Cash")
            val persistFailCust = custVm.uiState.awaitState { it.paymentDialogError?.code == "payment_persistence_failed" }
            assertEquals("payment_persistence_failed", persistFailCust.paymentDialogError?.code)
            assertEquals(postsBeforePersistFail, totalPaymentPosts.get())
        } finally {
            vault.failWrites = false
        }

        // Settled slot whose pending_payments_v1 flush fails writes a settled tombstone so even a coordinator
        // recreated BEFORE retryPendingDiskFlush() does not resurrect it as an uncertain draft.
        val settledSlot = (paymentCoordinator.acquireAttempt(replacementGen, "s-settled", BigDecimal("10"), "Cash") as com.muhaasib.app.data.repository.AttemptAcquisition.Acquired).attempt
        vault.mutateMemoryBeforeFailedRemove = false
        vault.failRemoves = true
        vault.failKeyWrites = setOf("pending_payments_v1")
        try {
            paymentCoordinator.markSucceeded(
                expectedGeneration = settledSlot.sessionGeneration,
                saleId = "s-settled",
                idempotencyKey = settledSlot.idempotencyKey,
                submissionToken = settledSlot.submissionToken,
            )
            assertNotNull("Stale pending record must remain on disk while pending_payments_v1 flush failed", vault.snapshot()["pending_payments_v1"])
            assertFalse(paymentCoordinator.observePendingDrafts().first().containsKey("s-settled"))
            assertEquals(
                com.muhaasib.app.data.repository.AttemptAcquisition.PersistenceFailed,
                paymentCoordinator.acquireAttempt(replacementGen, "s-settled", BigDecimal("10"), "Cash"),
            )

            // Recreate coordinator before flush succeeds -> settled slot stays suppressed from drafts and blocked
            val restartedBeforeFlush = PendingPaymentCoordinator(sessionVault, clock, vault)
            assertFalse(
                "Recreated coordinator must not resurface settled-pending-flush slot as uncertain draft",
                restartedBeforeFlush.observePendingDrafts().first().containsKey("s-settled"),
            )
            assertEquals(
                com.muhaasib.app.data.repository.ReconciliationStartResult.NotFound,
                restartedBeforeFlush.beginReconciliation(replacementGen, "s-settled"),
            )
            assertEquals(
                com.muhaasib.app.data.repository.AttemptAcquisition.PersistenceFailed,
                restartedBeforeFlush.acquireAttempt(replacementGen, "s-settled", BigDecimal("10"), "Cash"),
            )

            vault.failRemoves = false
            vault.failKeyWrites = emptySet()
            assertTrue(restartedBeforeFlush.retryPendingDiskFlush())
            assertNull(vault.snapshot()["pending_payments_v1"])
            assertNull(vault.snapshot()["pending_settled_payment_tombstones_v1"])
            assertTrue(restartedBeforeFlush.acquireAttempt(replacementGen, "s-settled", BigDecimal("10"), "Cash") is com.muhaasib.app.data.repository.AttemptAcquisition.Acquired)
        } finally {
            vault.mutateMemoryBeforeFailedRemove = true
            vault.failRemoves = false
            vault.failKeyWrites = emptySet()
            vault.failWrites = false
        }

        // Storage-wide failure where BOTH pending_payments_v1 AND tombstone writes fail during settlement:
        // stays hidden in memory while process is alive, and cold restart from last durable record restores
        // the original idempotencyKey so Verify on Server idempotently confirms settlement with zero duplicate POST.
        val bothFailSlot = (paymentCoordinator.acquireAttempt(replacementGen, "s-1", BigDecimal("15.00"), "Cash") as com.muhaasib.app.data.repository.AttemptAcquisition.Acquired).attempt
        vault.mutateMemoryBeforeFailedRemove = false
        vault.failWrites = true
        vault.failRemoves = true
        try {
            paymentCoordinator.markSucceeded(
                expectedGeneration = bothFailSlot.sessionGeneration,
                saleId = "s-1",
                idempotencyKey = bothFailSlot.idempotencyKey,
                submissionToken = bothFailSlot.submissionToken,
            )
            assertFalse("In-memory draft stays hidden even when both flush and tombstone fail", paymentCoordinator.observePendingDrafts().first().containsKey("s-1"))
            assertEquals(
                com.muhaasib.app.data.repository.AttemptAcquisition.PersistenceFailed,
                paymentCoordinator.acquireAttempt(replacementGen, "s-1", BigDecimal("15.00"), "Cash"),
            )
            assertNotNull("Pre-settlement durable pending record remains on disk", vault.snapshot()["pending_payments_v1"])
            assertNull("Tombstone write failed so none exists on disk", vault.snapshot()["pending_settled_payment_tombstones_v1"])
        } finally {
            vault.mutateMemoryBeforeFailedRemove = true
            vault.failWrites = false
            vault.failRemoves = false
        }
        // Cold restart from last durable state after storage recovers -> restores uncertain draft with original key K -> Verify reconciles cleanly
        val postsBeforeRecoveredReconcile = totalPaymentPosts.get()
        val reconCountBeforeBothFail = reconciledCaptures.size
        val restartedBothFail = PendingPaymentCoordinator(sessionVault, clock, vault)
        val recoveredDraft = restartedBothFail.observePendingDrafts().first()["s-1"]!!
        assertEquals("15.00", recoveredDraft.amountText)
        assertFalse(recoveredDraft.isInFlight)
        val reconcileTargetBothFail = (restartedBothFail.beginReconciliation(replacementGen, "s-1") as com.muhaasib.app.data.repository.ReconciliationStartResult.Ready).target
        assertEquals(bothFailSlot.idempotencyKey, reconcileTargetBothFail.idempotencyKey)
        restartedBothFail.releaseAbandonedInFlight(
            expectedGeneration = reconcileTargetBothFail.sessionGeneration,
            saleId = "s-1",
            idempotencyKey = reconcileTargetBothFail.idempotencyKey,
            submissionToken = reconcileTargetBothFail.submissionToken,
        )
        reconcileStatus = "Committed"
        salePaymentsJson = """[{"id":"p-15","amount":15.00,"paymentMode":"Cash","paymentDate":"2026-12-16","operationId":"${bothFailSlot.idempotencyKey}"}]"""
        val bothFailVerifyVm = track(SalesViewModel(authRepo, salesRepo, restartedBothFail, networkMonitor, outboxRepo, syncScheduler))
        val bothFailMessages = mutableListOf<String>()
        val msgJob = launch { bothFailVerifyVm.messages.collect { bothFailMessages.add(it) } }
        try {
            bothFailVerifyVm.uiState.awaitState { !it.isSyncing }
            bothFailVerifyVm.reconcilePendingPayment("s-1")
            bothFailVerifyVm.uiState.awaitState { !it.isSubmittingPayment && !it.pendingPayments.containsKey("s-1") && it.lastPaymentSuccessSaleId == "s-1" }
            assertEquals(postsBeforeRecoveredReconcile, totalPaymentPosts.get())
            assertEquals(reconCountBeforeBothFail + 1, reconciledCaptures.size)
            assertEquals(bothFailSlot.idempotencyKey to bothFailSlot.idempotencyKey, reconciledCaptures.last())
            assertTrue(
                "Expected Committed confirmation message, got $bothFailMessages",
                bothFailMessages.any { it.startsWith("Confirmed: original payment") },
            )
            assertNull(vault.snapshot()["pending_payments_v1"])
        } finally {
            msgJob.cancel()
            salePaymentsJson = "[]"
            reconcileStatus = "AbortedNotRecorded"
            bothFailVerifyVm.viewModelScope.cancel()
        }
        paymentCoordinator.clearAll()
        assertOverlappingSyncAndCreateSafety(prevDispatcher)
        runSection5SessionExpiryAndPosBranchGuard(prevDispatcher)
        runSection6PosDiscountAndMoneyBounds(prevDispatcher)
    }

    private suspend fun assertOverlappingSyncAndCreateSafety(prevDispatcher: Dispatcher) = kotlinx.coroutines.coroutineScope {
        // Overlapping manual sync + payment follow-up clears isSyncing in BOTH CustomersViewModel and SalesViewModel,
        // and rejected createCustomer keeps createError distinct from overlapping create/list refreshes.
        val slowCustListEntered = CompletableDeferred<Unit>()
        val releaseSlowCustList = CompletableDeferred<Unit>()
        val followUpCustGetEntered = CompletableDeferred<Unit>()
        val releaseFollowUpCustGet = CompletableDeferred<Unit>()
        val slowSalesListEntered = CompletableDeferred<Unit>()
        val releaseSlowSalesList = CompletableDeferred<Unit>()
        val followUpSalesGetEntered = CompletableDeferred<Unit>()
        val releaseFollowUpSalesGet = CompletableDeferred<Unit>()
        var failNextCustomerCreate = false
        var failNextCustomerListGet = false
        var holdNextCustomerListSync = false
        var holdFollowUpCustomerListSync = false
        var holdNextSalesListSync = false
        var holdFollowUpSalesListSync = false
        val overlapDispatcher = prevDispatcher
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/customers" -> {
                    if (request.method == "POST") {
                        if (failNextCustomerCreate) {
                            MockResponse().setResponseCode(422).setBody("""{"code":"duplicate_phone","title":"Phone already used"}""")
                        } else {
                            MockResponse().setResponseCode(201).setBody("""{"id":"c-created-2"}""")
                        }
                    } else if (holdNextCustomerListSync) {
                        holdNextCustomerListSync = false
                        slowCustListEntered.complete(Unit)
                        runBlocking { releaseSlowCustList.await() }
                        MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"c-manual-sync","name":"Manual Synced","phone":"777","totalPurchases":0,"currentCreditBalance":0}],"totalCount":1,"page":1,"pageSize":100}""")
                    } else if (holdFollowUpCustomerListSync) {
                        holdFollowUpCustomerListSync = false
                        followUpCustGetEntered.complete(Unit)
                        runBlocking { releaseFollowUpCustGet.await() }
                        MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"c-manual-sync","name":"Manual Synced","phone":"777","totalPurchases":0,"currentCreditBalance":0}],"totalCount":1,"page":1,"pageSize":100}""")
                    } else if (failNextCustomerListGet) {
                        failNextCustomerListGet = false
                        MockResponse().setResponseCode(500).setBody("""{"code":"list_sync_failed","title":"List failed"}""")
                    } else {
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    }
                }
                "/api/sales" -> {
                    if (holdNextSalesListSync) {
                        holdNextSalesListSync = false
                        slowSalesListEntered.complete(Unit)
                        runBlocking { releaseSlowSalesList.await() }
                        MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"s-manual-sync","invoiceNumber":"INV-M1","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":100,"amountPaid":0,"balance":100,"status":"Active","invoiceType":"TaxInvoice","branchId":"shop-1"}],"totalCount":1,"page":1,"pageSize":100}""")
                    } else if (holdFollowUpSalesListSync) {
                        holdFollowUpSalesListSync = false
                        followUpSalesGetEntered.complete(Unit)
                        runBlocking { releaseFollowUpSalesGet.await() }
                        MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"s-manual-sync","invoiceNumber":"INV-M1","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":100,"amountPaid":0,"balance":100,"status":"Active","invoiceType":"TaxInvoice","branchId":"shop-1"}],"totalCount":1,"page":1,"pageSize":100}""")
                    } else {
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    }
                }
                else -> overlapDispatcher.dispatch(request)
            }
        }
        clock.currentEpochMs += 1_000L
        val startupSyncEpoch = clock.nowEpochMs()
        val overlapCustVm = track(CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, com.muhaasib.app.data.repository.CashRepository(apiProvider)))
        val overlapSalesVm = track(SalesViewModel(authRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler))
        overlapCustVm.uiState.awaitState { it.lastSyncedMs == startupSyncEpoch && !it.isSyncing }
        overlapSalesVm.uiState.awaitState { it.lastSyncedMs == startupSyncEpoch && !it.isSyncing && it.activeBranch?.id == "shop-1" }

        val custSuccessSeqBeforeOverlap = overlapCustVm.uiState.value.lastPaymentSuccessSeq
        try {
            holdNextCustomerListSync = true
            overlapCustVm.syncCustomers()
            withTimeout(5_000) { slowCustListEntered.await() }
            // Keep manual GET blocked until server observes payment follow-up GET, then release manual GET and wait for it at VM boundary!
            holdFollowUpCustomerListSync = true
            overlapCustVm.recordBillPayment("c1", "s-1", "10", "Cash")
            withTimeout(5_000) { followUpCustGetEntered.await() }
            assertTrue("Customers isSyncing must stay true while manual GET and follow-up GET overlap", overlapCustVm.uiState.value.isSyncing)
            releaseSlowCustList.complete(Unit)
            val afterManualCust = overlapCustVm.uiState.awaitState { it.customers.any { c -> c.id == "c-manual-sync" } }
            assertTrue("Customers isSyncing must remain true after manual GET finishes while follow-up GET is still open", afterManualCust.isSyncing)
            releaseFollowUpCustGet.complete(Unit)
            val overlapCustDone = overlapCustVm.uiState.awaitState { !it.isSubmittingPayment && !it.isSyncing }
            assertFalse("Customers isSyncing must clear after both refreshes complete", overlapCustDone.isSyncing)
            assertTrue("Overlapping Customers payment must confirm success", overlapCustDone.lastPaymentSuccessSeq > custSuccessSeqBeforeOverlap)
            assertEquals("s-1", overlapCustDone.lastPaymentSuccessSaleId)
        } finally {
            releaseSlowCustList.complete(Unit)
            releaseFollowUpCustGet.complete(Unit)
        }

        // Rejected customer create A preserves createError even when an overlapping list refresh fails AND overlapping create B succeeds!
        val slowCreateEntered = CompletableDeferred<Unit>()
        val releaseSlowCreate = CompletableDeferred<Unit>()
        val slowFailListEntered = CompletableDeferred<Unit>()
        val releaseSlowFailList = CompletableDeferred<Unit>()
        val createOverlapDispatcher = server.dispatcher
        var createCallIdx = 0
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse =
                if (request.path?.substringBefore('?') == "/api/customers" && request.method == "POST") {
                    createCallIdx += 1
                    if (createCallIdx == 1) {
                        slowCreateEntered.complete(Unit)
                        runBlocking { releaseSlowCreate.await() }
                        MockResponse().setResponseCode(422).setBody("""{"code":"duplicate_phone","title":"Phone already used"}""")
                    } else {
                        MockResponse().setResponseCode(201).setBody("""{"id":"c-create-b"}""")
                    }
                } else if (request.path?.substringBefore('?') == "/api/customers" && request.method == "GET") {
                    if (failNextCustomerListGet) {
                        failNextCustomerListGet = false
                        slowFailListEntered.complete(Unit)
                        runBlocking { releaseSlowFailList.await() }
                        MockResponse().setResponseCode(500).setBody("""{"code":"list_sync_failed","title":"List failed"}""")
                    } else {
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    }
                } else {
                    createOverlapDispatcher.dispatch(request)
                }
        }
        try {
            failNextCustomerCreate = true
            failNextCustomerListGet = true
            overlapCustVm.createCustomer("Dup Customer", "999", null)
            withTimeout(5_000) { slowCreateEntered.await() }
            overlapCustVm.syncCustomers()
            withTimeout(5_000) { slowFailListEntered.await() }
            releaseSlowCreate.complete(Unit)
            overlapCustVm.uiState.awaitState { it.createError?.code == "duplicate_phone" }
            releaseSlowFailList.complete(Unit)
            val rejectedCreateState = overlapCustVm.uiState.awaitState { !it.isSyncing && it.error?.code == "list_sync_failed" }
            assertEquals("duplicate_phone", rejectedCreateState.createError?.code)
            assertEquals("list_sync_failed", rejectedCreateState.error?.code)
            overlapCustVm.dismissCreateError()
            overlapCustVm.dismissError()
            overlapCustVm.uiState.awaitState { it.createError == null && it.error == null }

            // Overlapping create A (fails after B starts) + create B (succeeds) keeps A's createError visible
            val slowCreateAEntered = CompletableDeferred<Unit>()
            val releaseSlowCreateA = CompletableDeferred<Unit>()
            val fastCreateBEntered = CompletableDeferred<Unit>()
            val releaseFastCreateB = CompletableDeferred<Unit>()
            var postPhase = 0
            server.dispatcher = object : Dispatcher() {
                override fun dispatch(request: RecordedRequest): MockResponse =
                    if (request.path?.substringBefore('?') == "/api/customers" && request.method == "POST") {
                        postPhase += 1
                        if (postPhase == 1) {
                            slowCreateAEntered.complete(Unit)
                            runBlocking { releaseSlowCreateA.await() }
                            MockResponse().setResponseCode(422).setBody("""{"code":"duplicate_phone","title":"A failed"}""")
                        } else {
                            fastCreateBEntered.complete(Unit)
                            runBlocking { releaseFastCreateB.await() }
                            MockResponse().setResponseCode(201).setBody("""{"id":"c-b-ok"}""")
                        }
                    } else if (request.path?.substringBefore('?') == "/api/customers" && request.method == "GET") {
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    } else {
                        createOverlapDispatcher.dispatch(request)
                    }
            }
            try {
                overlapCustVm.createCustomer("Customer A", "111", null)
                withTimeout(5_000) { slowCreateAEntered.await() }
                overlapCustVm.createCustomer("Customer B", "222", null)
                withTimeout(5_000) { fastCreateBEntered.await() }
                releaseSlowCreateA.complete(Unit)
                overlapCustVm.uiState.awaitState { it.createError?.code == "duplicate_phone" }
                releaseFastCreateB.complete(Unit)
                val afterBSucceeds = overlapCustVm.uiState.awaitState { !it.isSyncing }
                assertEquals("duplicate_phone", afterBSucceeds.createError?.code)
                overlapCustVm.dismissCreateError()
            } finally {
                releaseSlowCreateA.complete(Unit)
                releaseFastCreateB.complete(Unit)
            }
        } finally {
            releaseSlowCreate.complete(Unit)
            releaseSlowFailList.complete(Unit)
        }

        server.dispatcher = overlapDispatcher.let { base ->
            object : Dispatcher() {
                override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                    "/api/sales" -> {
                        if (holdNextSalesListSync) {
                            holdNextSalesListSync = false
                            slowSalesListEntered.complete(Unit)
                            runBlocking { releaseSlowSalesList.await() }
                            MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"s-manual-sync","invoiceNumber":"INV-M1","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":100,"amountPaid":0,"balance":100,"status":"Active","invoiceType":"TaxInvoice","branchId":"shop-1"}],"totalCount":1,"page":1,"pageSize":100}""")
                        } else if (holdFollowUpSalesListSync) {
                            holdFollowUpSalesListSync = false
                            followUpSalesGetEntered.complete(Unit)
                            runBlocking { releaseFollowUpSalesGet.await() }
                            MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"s-manual-sync","invoiceNumber":"INV-M1","saleDate":"2026-12-16T09:00:00+00:00","grandTotal":100,"amountPaid":0,"balance":100,"status":"Active","invoiceType":"TaxInvoice","branchId":"shop-1"}],"totalCount":1,"page":1,"pageSize":100}""")
                        } else {
                            MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                        }
                    }
                    else -> base.dispatch(request)
                }
            }
        }
        val salesSuccessSeqBeforeOverlap = overlapSalesVm.uiState.value.lastPaymentSuccessSeq
        try {
            holdNextSalesListSync = true
            overlapSalesVm.syncSales()
            withTimeout(5_000) { slowSalesListEntered.await() }
            holdFollowUpSalesListSync = true
            overlapSalesVm.recordPayment("s-1", "10", "Cash")
            withTimeout(5_000) { followUpSalesGetEntered.await() }
            assertTrue("Sales isSyncing must stay true while manual GET and follow-up GET overlap", overlapSalesVm.uiState.value.isSyncing)
            releaseSlowSalesList.complete(Unit)
            val afterManualSales = overlapSalesVm.uiState.awaitState { it.sales.any { s -> s.id == "s-manual-sync" } }
            assertTrue("Sales isSyncing must remain true after manual GET finishes while follow-up GET is still open", afterManualSales.isSyncing)
            releaseFollowUpSalesGet.complete(Unit)
            val overlapSalesDone = overlapSalesVm.uiState.awaitState { !it.isSubmittingPayment && !it.isSyncing }
            assertFalse("Sales isSyncing must clear after both refreshes complete", overlapSalesDone.isSyncing)
            assertTrue("Overlapping Sales payment must confirm success", overlapSalesDone.lastPaymentSuccessSeq > salesSuccessSeqBeforeOverlap)
            assertEquals("s-1", overlapSalesDone.lastPaymentSuccessSaleId)
        } finally {
            releaseSlowSalesList.complete(Unit)
            releaseFollowUpSalesGet.complete(Unit)
        }
        server.dispatcher = prevDispatcher
    }

    private suspend fun runSection5SessionExpiryAndPosBranchGuard(prevDispatcher: Dispatcher) = kotlinx.coroutines.coroutineScope {
        // 5. SessionViewModel ignores stale retired-session expiry events after replacement user signs in,
        // and PosViewModel hides active branch & blocks checkout when branch reconciliation fails.
        sessionVault.clearSession()
        val staleGen = sessionVault.saveNewSession(
            StoredSession("a-old", "t1.rold", "2026-12-16T12:00:00Z", "u-old", "Old", "t-1", true, listOf("shop-1"), listOf("pos:checkout"), true, "dev", "shop-1"),
        )!!
        var currentMeUser = "u-old"
        var branchMode = "FAIL_BRANCH_FAIL"
        val section5Base = prevDispatcher
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/auth/me" -> MockResponse().setResponseCode(200).setBody(
                    """{"id":"$currentMeUser","userId":"$currentMeUser","displayName":"User","tenantId":"t-1","allBranches":true,"branchIds":["shop-1","shop-2"],"permissions":["pos:checkout"],"isOwner":true,"deviceId":"dev"}""",
                )
                "/api/branches" -> when (branchMode) {
                    "FAIL_BRANCH_FAIL" -> MockResponse().setResponseCode(500).setBody("""{"code":"branch_fail","title":"Branches down"}""")
                    "FAIL_NEW_BRANCH" -> MockResponse().setResponseCode(500).setBody("""{"code":"new_branch_fail","title":"Replacement branch err"}""")
                    "INACTIVE_SHOP1" -> MockResponse().setResponseCode(200).setBody(
                        """[{"id":"shop-1","code":"S01","name":"Shop 1","isActive":false,"locationType":"Shop","maintainsCashBalance":true,"holdsInventory":true},{"id":"shop-2","code":"S02","name":"Shop 2","isActive":true,"locationType":"Shop","maintainsCashBalance":true,"holdsInventory":true}]""",
                    )
                    else -> MockResponse().setResponseCode(200).setBody(
                        """[{"id":"shop-1","code":"S01","name":"Shop 1","isActive":true,"locationType":"Shop","maintainsCashBalance":true,"holdsInventory":true}]""",
                    )
                }
                "/api/products" -> MockResponse().setResponseCode(200).setBody(
                    """{"items":[{"id":"p-1","name":"Phone","category":"Phones","sellPrice":500.00,"purchasePrice":400.00,"gstRate":0.00,"isTaxable":false,"isActive":true}],"totalCount":1,"page":1,"pageSize":100}""",
                )
                else -> section5Base.dispatch(request)
            }
        }
        val sessionVm = track(SessionViewModel(authRepo, networkMonitor, sessionEventBus, LocalePreferences(vault)))
        val effectsList = mutableListOf<String>()
        val effectsJob = launch { sessionVm.snackbarMessages.collect { effectsList.add(it) } }
        try {
            sessionVm.state.awaitState { it.branchLoadError?.code == "branch_fail" }
            currentMeUser = "u-new"
            sessionVault.saveNewSession(
                StoredSession("a-new", "t1.rnew", "2026-12-16T12:00:00Z", "u-new", "New", "t-1", true, listOf("shop-1"), listOf("pos:checkout"), true, "dev", "shop-1"),
            )!!
            branchMode = "FAIL_NEW_BRANCH"
            sessionVm.refreshProfileAndBranches()
            sessionVm.state.awaitState { it.branchLoadError?.code == "new_branch_fail" }

            val staleEventHandled = CompletableDeferred<Unit>()
            sessionVm.onExpiredEventHandledForTest = {
                sessionVm.onExpiredEventHandledForTest = null
                staleEventHandled.complete(Unit)
            }
            sessionEventBus.notifyExpired("Please sign in again.", generation = staleGen)
            withTimeout(5_000) { staleEventHandled.await() }
            assertEquals("u-new", sessionVm.state.value.session?.userId)
            assertEquals("new_branch_fail", sessionVm.state.value.branchLoadError?.code)
            assertFalse("Stale expired event must not notify replacement session", effectsList.any { it == "Please sign in again." })

            // When active shop-1 becomes inactive and writing shop-2 into session_v1 fails, PosViewModel clears displayed branch & blocks checkout
            val posGuardVm = track(PosViewModel(authRepo, catalogueRepo, customerRepo, salesRepo, clock, networkMonitor, outboxRepo, syncScheduler, barcodeRepo))
            posGuardVm.uiState.awaitState { it.activeBranch?.id == "shop-1" && !it.isSyncing }
            branchMode = "INACTIVE_SHOP1"
            vault.failKeyWrites = setOf("session_v1")
            sessionVm.refreshProfileAndBranches()
            val blockedBranchErr = sessionVm.state.awaitState {
                it.branchLoadError?.code == "branch_reconciliation_failed" && it.branches.any { b -> b.id == "shop-2" }
            }
            vault.failKeyWrites = emptySet()
            assertNull("Displayed branch must not fall back to shop-2 while vault still sends shop-1", blockedBranchErr.activeBranch)
            val blockedPosState = posGuardVm.uiState.awaitState { it.activeBranch == null }
            assertNull(blockedPosState.activeBranch)
            posGuardVm.submitOnlineCheckout()
            assertEquals("branch_context_required", posGuardVm.uiState.awaitState { it.error?.code == "branch_context_required" }.error?.code)
            // Once storage recovers and sync retries, SessionViewModel and PosViewModel switch cleanly to shop-2 together
            sessionVm.refreshProfileAndBranches()
            val recoveredShell = sessionVm.state.awaitState { it.branchLoadError == null && it.activeBranch?.id == "shop-2" }
            assertEquals("shop-2", recoveredShell.activeBranch?.id)
            assertEquals("shop-2", posGuardVm.uiState.awaitState { it.activeBranch?.id == "shop-2" }.activeBranch?.id)
            posGuardVm.viewModelScope.cancel()
        } finally {
            vault.failKeyWrites = emptySet()
            effectsJob.cancel()
            sessionVm.viewModelScope.cancel()
        }
    }

    private suspend fun runSection6PosDiscountAndMoneyBounds(prevDispatcher: Dispatcher) {
        // Restore shop-1 session & inventory dispatcher for section 6 POS check
        sessionVault.saveNewSession(
            StoredSession("tok-shop1", "t1.r", "2026-12-16T12:00:00Z", "u-1", "Owner", "t-1", true, listOf("shop-1"), listOf("pos:checkout"), true, "dev", "shop-1"),
        )
        db.branchDao().replaceAllWithSync(
            listOf(BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs())),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )
        val section6Base = prevDispatcher
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/inventory" -> MockResponse().setResponseCode(200).setBody(
                    """{"items":[{"productId":"p-1","branchId":"shop-1","productName":"Phone","category":"Phones","stockQty":10,"costPrice":400.00,"effectiveSellPrice":500.00,"gstRate":0.00,"stockStatus":"InStock"}],"totalCount":1,"page":1,"pageSize":100}""",
                )
                "/api/products" -> MockResponse().setResponseCode(200).setBody(
                    """{"items":[{"id":"p-1","name":"Phone","category":"Phones","sellPrice":500.00,"purchasePrice":400.00,"gstRate":0.00,"isTaxable":false,"isActive":true}],"totalCount":1,"page":1,"pageSize":100}""",
                )
                else -> section6Base.dispatch(request)
            }
        }

        // 6. PosViewModel preview discount matches checkout rounding (0.005 -> 0.01) and bounded money rounding stays valid
        val posVm = track(PosViewModel(authRepo, catalogueRepo, customerRepo, salesRepo, clock, networkMonitor, outboxRepo, syncScheduler, barcodeRepo))
        val item = posVm.uiState.awaitState { it.cachedCatalogue.isNotEmpty() && !it.isSyncing }.cachedCatalogue.single()
        posVm.addCachedItemToCart(item)
        posVm.onDiscountChanged("0.005")
        val previewState = posVm.uiState.awaitState { it.invoiceDiscountText == "0.005" }
        assertEquals(BigDecimal("0.01"), previewState.discount)
        assertEquals(BigDecimal("499.99"), previewState.estimatedNetTotal)

        posVm.onDiscountChanged("0")
        posVm.onAmountPaidChanged("1e2147483647")
        posVm.submitOnlineCheckout()
        val boundsErr = posVm.uiState.awaitState { it.error?.code == "validation_error" }
        assertEquals("validation_error", boundsErr.error?.code)
        assertNull(parsePositivePaymentAmount("1e2147483647"))
        assertNull(parsePositivePaymentAmount(".004"))
        assertNull(parseBoundedNonNegativeMoney("999999999999.999999"))
        assertNull(parsePositivePaymentAmount("999999999999.999999"))
    }

    @Test
    fun inventoryViewModel_createEditProductAndStockIn_enforcesPermissionsAndIdempotency() = runBlocking {
        sessionVault.saveSession(
            StoredSession(
                accessToken = "tok",
                refreshToken = "ref",
                expiresAt = "2099-01-01T00:00:00Z",
                userId = "u1",
                displayName = "Manager",
                tenantId = "t1",
                allBranches = true,
                branchIds = listOf("shop-1", "godown-1"),
                permissions = listOf("inventory:manage", "purchases:manage"),
                isOwner = false,
                deviceId = "dev-1",
                activeBranchId = "shop-1",
                serverBaseUrl = server.url("/").toString(),
            ),
        )
        db.branchDao().replaceAllWithSync(
            listOf(
                BranchEntity("shop-1", "S01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs()),
                BranchEntity("godown-1", "G01", "Godown 1", null, null, "Godown", false, true, true, clock.nowEpochMs()),
            ),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )

        val productsJson = mutableListOf<String>()
        val inventoryByBranch = mutableMapOf<String, String>()
        val recordedStockInHeaders = mutableListOf<Pair<String?, String?>>()

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path?.substringBefore('?')
                return when {
                    request.method == "GET" && path == "/api/products" -> {
                        val items = productsJson.joinToString(",")
                        MockResponse().setResponseCode(200).setBody("""{"items":[$items],"totalCount":${productsJson.size},"page":1,"pageSize":100}""")
                    }
                    request.method == "GET" && path == "/api/inventory" -> {
                        val bId = request.requestUrl?.queryParameter("BranchIds") ?: "shop-1"
                        val items = inventoryByBranch[bId].orEmpty()
                        val count = if (items.isEmpty()) 0 else 1
                        MockResponse().setResponseCode(200).setBody("""{"items":[$items],"totalCount":$count,"page":1,"pageSize":100}""")
                    }
                    request.method == "POST" && path == "/api/products" -> {
                        productsJson.clear()
                        productsJson.add("""{"id":"p-new","name":"Basmati Rice 5kg","category":"Grocery","sellPrice":550.00,"purchasePrice":420.00,"gstRate":5.00,"isTaxable":true,"hsnCode":"1006","isActive":true}""")
                        MockResponse().setResponseCode(201).setBody("""{"id":"p-new"}""")
                    }
                    request.method == "PATCH" && path == "/api/products/p-new/branch-price" -> {
                        MockResponse().setResponseCode(204)
                    }
                    request.method == "PATCH" && path == "/api/products/p-new" -> {
                        productsJson.clear()
                        productsJson.add("""{"id":"p-new","name":"Basmati Rice 5kg Premium","category":"Grains","sellPrice":580.00,"purchasePrice":420.00,"gstRate":0.00,"isTaxable":false,"hsnCode":"100630","isActive":true}""")
                        MockResponse().setResponseCode(204)
                    }
                    request.method == "POST" && path == "/api/purchases" -> {
                        recordedStockInHeaders.add(request.getHeader("Idempotency-Key") to request.getHeader("X-Branch-Id"))
                        inventoryByBranch["godown-1"] = """{"productId":"p-new","branchId":"godown-1","productName":"Basmati Rice 5kg Premium","category":"Grains","stockQty":25,"costPrice":420.00,"effectiveSellPrice":580.00,"gstRate":0.00,"hsnCode":"100630","stockStatus":"InStock"}"""
                        MockResponse().setResponseCode(200).setBody("""{"purchaseId":"pur-1","newStockQty":25,"createdImeiIds":[]}""")
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val invVm = track(InventoryViewModel(authRepo, catalogueRepo, outboxRepo, networkMonitor, barcodeRepo, com.muhaasib.app.data.repository.CategoriesRepository(apiProvider)))
        val initial = invVm.uiState.awaitState { !it.isSyncing && it.activeBranch?.id == "shop-1" }
        assertTrue(initial.canManageInventory)
        assertTrue(initial.canManagePurchases)
        assertEquals(2, initial.branches.size)

        // 1. Create product
        invVm.saveProduct(
            editingProductId = null,
            name = "Basmati Rice 5kg",
            category = "Grocery",
            hsnCode = "1006",
            gstRateText = "5",
            isTaxable = true,
            purchasePriceText = "420",
            sellPriceText = "550",
            branchOverrideText = "540",
            description = null,
        )
        val afterCreate = invVm.uiState.awaitState { it.actionSuccessSeq == 1L && it.products.any { p -> p.id == "p-new" } }
        assertEquals("Basmati Rice 5kg", afterCreate.products.single().name)

        // 2. Edit product
        invVm.saveProduct(
            editingProductId = "p-new",
            name = "Basmati Rice 5kg Premium",
            category = "Grains",
            hsnCode = "100630",
            gstRateText = "0",
            isTaxable = false,
            purchasePriceText = "420",
            sellPriceText = "580",
            branchOverrideText = "",
            description = null,
        )
        val afterEdit = invVm.uiState.awaitState { it.actionSuccessSeq == 2L && it.products.single().name == "Basmati Rice 5kg Premium" }
        assertFalse(afterEdit.products.single().isTaxable)

        // 3. Stock-In into godown-1 with Idempotency-Key
        invVm.recordStockIn(
            branchId = "godown-1",
            productId = "p-new",
            qtyText = "25",
            unitCostText = "420",
            supplierName = "Metro Wholesale",
            supplierPhone = null,
            supplierInvoiceNo = "INV-100",
            idempotencyKey = "idem-stockin-1",
        )
        invVm.uiState.awaitState { it.actionSuccessSeq == 3L }
        assertEquals(listOf("idem-stockin-1" to "godown-1"), recordedStockInHeaders)

        // 4. Unauthorized worker cannot create/edit products or stock-in
        sessionVault.saveSession(
            StoredSession(
                accessToken = "tok-w",
                refreshToken = "ref-w",
                expiresAt = "2099-01-01T00:00:00Z",
                userId = "u2",
                displayName = "Cashier",
                tenantId = "t1",
                allBranches = false,
                branchIds = listOf("shop-1"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = "dev-2",
                activeBranchId = "shop-1",
                serverBaseUrl = server.url("/").toString(),
            ),
        )
        val workerState = invVm.uiState.awaitState { !it.canManageInventory && !it.canManagePurchases }
        assertFalse(workerState.canManageInventory)
        assertFalse(workerState.canManagePurchases)

        invVm.saveProduct(null, "Blocked", "Cat", null, "18", true, "10", "20", "", null)
        val forbiddenCreate = invVm.uiState.awaitState { it.actionError?.code == "forbidden" }
        assertEquals("forbidden", forbiddenCreate.actionError?.code)
        invVm.dismissActionError()

        invVm.recordStockIn("shop-1", "p-new", "5", "420", null, null, null, "idem-blocked")
        val forbiddenStockIn = invVm.uiState.awaitState { it.actionError?.code == "forbidden" }
        assertEquals("forbidden", forbiddenStockIn.actionError?.code)
    }

    @Test
    fun settingsViewModel_ownerUpdatesShopProfileAndManagesBranches_workerIsBlocked() = runBlocking {
        sessionVault.saveSession(
            StoredSession(
                accessToken = "tok-owner",
                refreshToken = "ref-owner",
                expiresAt = "2099-01-01T00:00:00Z",
                userId = "u-owner",
                displayName = "Owner",
                tenantId = "t1",
                allBranches = true,
                branchIds = listOf("shop-1"),
                permissions = emptyList(),
                isOwner = true,
                deviceId = "dev-owner",
                activeBranchId = "shop-1",
                serverBaseUrl = server.url("/").toString(),
            ),
        )
        db.branchDao().replaceAllWithSync(
            listOf(BranchEntity("shop-1", "S01", "Main Shop", null, null, "Shop", true, true, true, clock.nowEpochMs())),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )

        var shopProfileBody = """{"shopName":"Old Traders","gstin":"27AABCU9603R1ZM","address":"Old Road","phone":"9999900000"}"""
        val branchesList = mutableListOf(
            """{"id":"shop-1","code":"S01","name":"Main Shop","locationType":"Shop","maintainsCashBalance":true,"holdsInventory":true,"isActive":true}""",
        )

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path?.substringBefore('?')
                return when {
                    request.method == "GET" && path == "/api/devices" ->
                        MockResponse().setResponseCode(200).setBody("[]")
                    request.method == "GET" && path == "/api/settings/shop_profile" ->
                        MockResponse().setResponseCode(200).setBody(shopProfileBody)
                    request.method == "PATCH" && path == "/api/settings/shop_profile" -> {
                        shopProfileBody = request.body.readUtf8()
                        MockResponse().setResponseCode(204)
                    }
                    request.method == "GET" && path == "/api/branches" ->
                        MockResponse().setResponseCode(200).setBody("[${branchesList.joinToString(",")}]")
                    request.method == "POST" && path == "/api/branches" -> {
                        branchesList.add("""{"id":"godown-1","code":"G01","name":"Central Godown","address":"MIDC Plot 4","phone":"8888877777","locationType":"Godown","maintainsCashBalance":false,"holdsInventory":true,"isActive":true}""")
                        MockResponse().setResponseCode(201).setBody("""{"id":"godown-1"}""")
                    }
                    request.method == "PATCH" && path == "/api/branches/godown-1" -> {
                        branchesList[1] = """{"id":"godown-1","code":"G01","name":"Central Godown Updated","address":"MIDC Plot 5","phone":"8888877777","locationType":"Godown","maintainsCashBalance":false,"holdsInventory":true,"isActive":true}"""
                        MockResponse().setResponseCode(204)
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val businessRepo = BusinessSettingsRepository(apiProvider, authRepo)
        val vm = track(SettingsViewModel(authRepo, deviceRepo, businessRepo, databaseKeyManager, com.muhaasib.app.core.printing.PrinterPreferences(context), com.muhaasib.app.ocr.OcrPreferences(context)))
        val initial = vm.uiState.awaitState { it.shopProfile != null && it.managedBranches.isNotEmpty() }
        assertEquals("Old Traders", initial.shopProfile?.shopName)

        // 1. Update shop profile
        vm.saveShopProfile(
            shopName = "Muhaasib Mart",
            gstin = "27AABCU9603R1ZM",
            address = "MG Road",
            phone = "9876543210",
            email = "owner@mart.in",
            invoiceHeader = "Welcome",
            invoiceFooter = "Thank you",
        )
        val afterProfile = vm.uiState.awaitState { it.settingsActionSuccessSeq == 1L && it.shopProfile?.shopName == "Muhaasib Mart" }
        assertEquals("MG Road", afterProfile.shopProfile?.address)

        // 2. Create godown, sync Room branches, and switch to it immediately
        vm.createBranch(
            code = "G01",
            name = "Central Godown",
            address = "MIDC Plot 4",
            phone = "8888877777",
            email = null,
            gstin = null,
            locationType = "Godown",
            switchImmediately = true,
        )
        val afterCreate = vm.uiState.awaitState {
            it.settingsActionSuccessSeq == 2L &&
                it.branches.any { b -> b.id == "godown-1" } &&
                it.session?.activeBranchId == "godown-1"
        }
        assertEquals("Godown", afterCreate.branches.first { it.id == "godown-1" }.locationType)

        // 3. Edit branch and verify Room updates
        vm.updateBranch(
            id = "godown-1",
            name = "Central Godown Updated",
            address = "MIDC Plot 5",
            phone = "8888877777",
            email = null,
            gstin = null,
            isActive = true,
            locationType = "Godown",
        )
        val afterUpdate = vm.uiState.awaitState {
            it.settingsActionSuccessSeq == 3L &&
                it.branches.any { b -> b.id == "godown-1" && b.name == "Central Godown Updated" }
        }
        assertEquals("MIDC Plot 5", afterUpdate.branches.first { it.id == "godown-1" }.address)

        // 4. Non-owner worker is blocked from accessing or mutating shop profile / branches
        sessionVault.saveSession(
            StoredSession(
                accessToken = "tok-worker",
                refreshToken = "ref-worker",
                expiresAt = "2099-01-01T00:00:00Z",
                userId = "u-worker",
                displayName = "Cashier",
                tenantId = "t1",
                allBranches = false,
                branchIds = listOf("shop-1"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = "dev-worker",
                activeBranchId = "shop-1",
                serverBaseUrl = server.url("/").toString(),
            ),
        )
        vm.uiState.awaitState { it.session?.isOwner == false }

        vm.saveShopProfile("Hacked", null, null, null, null, null, null)
        val err1 = vm.uiState.awaitState { it.settingsActionError?.code == "forbidden" }
        assertEquals("forbidden", err1.settingsActionError?.code)
        vm.dismissSettingsActionError()

        vm.createBranch("S99", "Rogue Shop", null, null, null, null, "Shop")
        val err2 = vm.uiState.awaitState { it.settingsActionError?.code == "forbidden" }
        assertEquals("forbidden", err2.settingsActionError?.code)
    }

    @Test
    fun sessionViewModel_selectLocale_handlesPersistenceFailureRetryAndStaleSignInScope() = runBlocking {
        val localePrefs = LocalePreferences(vault)
        localePrefs.setLocale(AppLocale.HINDI, userId = "u-owner")
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-owner",
                refreshToken = "ref-owner",
                expiresAt = "2099-01-01T00:00:00Z",
                userId = "u-owner",
                displayName = "Owner",
                tenantId = "t1",
                allBranches = true,
                branchIds = listOf("shop-1"),
                permissions = emptyList(),
                isOwner = true,
                deviceId = "dev-owner",
                activeBranchId = "shop-1",
                serverBaseUrl = server.url("/").toString(),
            ),
        )
        val sessionVm = track(
            com.muhaasib.app.ui.session.SessionViewModel(
                authRepo,
                networkMonitor,
                sessionEventBus,
                localePrefs,
            ),
        )
        sessionVm.state.awaitState { it.activeLocale == AppLocale.HINDI }

        // Stale login-screen tap (expectedUserId = null) after sign-in must NOT overwrite u-owner's preference.
        val staleOutcome = sessionVm.selectLocale(AppLocale.URDU, expectedUserId = null)
        assertEquals(com.muhaasib.app.ui.session.LocaleSelectionOutcome.STALE_SESSION, staleOutcome)
        assertEquals(AppLocale.HINDI, localePrefs.storedLocaleForUser("u-owner"))
        assertEquals(AppLocale.HINDI, sessionVm.state.value.activeLocale)

        // Failed durable write updates live locale immediately while surfacing localeSaveError.
        vault.failWrites = true
        val failOutcome = sessionVm.selectLocale(AppLocale.URDU, expectedUserId = "u-owner")
        assertEquals(com.muhaasib.app.ui.session.LocaleSelectionOutcome.PERSISTENCE_FAILED, failOutcome)
        val failedState = sessionVm.state.awaitState { it.localeSaveError == AppLocale.URDU }
        assertEquals(AppLocale.URDU, failedState.activeLocale)
        assertEquals(AppLocale.HINDI, localePrefs.storedLocaleForUser("u-owner"))

        // Retry succeeds once vault accepts writes again and clears localeSaveError.
        vault.failWrites = false
        val retryOutcome = sessionVm.retrySaveLocale()
        assertEquals(com.muhaasib.app.ui.session.LocaleSelectionOutcome.SAVED, retryOutcome)
        val savedState = sessionVm.state.awaitState { it.localeSaveError == null }
        assertEquals(AppLocale.URDU, savedState.activeLocale)
        assertEquals(AppLocale.URDU, localePrefs.storedLocaleForUser("u-owner"))
    }

    @Test
    fun customersViewModel_openCustomerAccount_setsOpeningStateImmediatelyAndFetchesConcurrently() = runBlocking {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-owner",
                refreshToken = "ref-owner",
                expiresAt = "2099-01-01T00:00:00Z",
                userId = "u-owner",
                displayName = "Owner",
                tenantId = "t1",
                allBranches = true,
                branchIds = listOf("shop-1"),
                permissions = emptyList(),
                isOwner = true,
                deviceId = "dev-owner",
                activeBranchId = "shop-1",
                serverBaseUrl = server.url("/").toString(),
            ),
        )
        // Use 5 concurrent calls for the barrier to match OkHttp's default maxRequestsPerHost=5.
        val gate = java.util.concurrent.CountDownLatch(5)
        val startedPaths = java.util.Collections.synchronizedSet(mutableSetOf<String>())
        val concurrentBatchReached = CompletableDeferred<Unit>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                if (path.startsWith("/api/customers/c1")) {
                    startedPaths.add(path)
                    gate.countDown()
                    if (gate.count == 0L) concurrentBatchReached.complete(Unit)
                    gate.await(3, java.util.concurrent.TimeUnit.SECONDS)
                }
                return when (path) {
                    "/api/customers" -> MockResponse().setResponseCode(200).setBody(
                        """{"items":[{"id":"c1","name":"Ali","phone":"999","totalPurchases":500,"currentCreditBalance":300}],"totalCount":1,"page":1,"pageSize":100}""",
                    )
                    "/api/customers/c1" -> MockResponse().setResponseCode(200).setBody(
                        """{"id":"c1","name":"Ali","phone":"999","creditLimit":1000,"currentCreditBalance":300,"branchBalances":[]}""",
                    )
                    "/api/customers/c1/credit-balance" -> MockResponse().setResponseCode(200).setBody(
                        """{"customerId":"c1","consolidatedBalance":300,"branchBalances":[]}""",
                    )
                    "/api/customers/c1/balance-summary" -> MockResponse().setResponseCode(200).setBody(
                        """{"customerId":"c1","netOutstanding":300}""",
                    )
                    "/api/customers/c1/sales",
                    "/api/customers/c1/ledger",
                    "/api/customers/c1/payment-reminders",
                    "/api/customers/c1/udhaari" -> MockResponse().setResponseCode(200).setBody(
                        """{"items":[],"totalCount":0,"page":1,"pageSize":50}""",
                    )
                    "/api/customers/c1/payments" -> MockResponse().setResponseCode(200).setBody(
                        """{"customerId":"c1","totalUnallocated":0,"payments":{"items":[],"totalCount":0,"page":1,"pageSize":50}}""",
                    )
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val custVm = track(
            CustomersViewModel(
                authRepo,
                customerRepo,
                salesRepo,
                paymentCoordinator,
                networkMonitor,
                outboxRepo,
                syncScheduler,
                com.muhaasib.app.data.repository.CashRepository(apiProvider),
            ),
        )
        custVm.uiState.awaitState { !it.isSyncing && it.lastSyncedMs != null && it.customers.isNotEmpty() }

        custVm.openCustomerAccount("c1")
        val loadingState = custVm.uiState.awaitState { it.isLoadingAccount && it.openingCustomerId == "c1" }
        assertEquals("c1", loadingState.openingCustomerId)
        assertNull(loadingState.selectedAccount)

        withTimeout(5_000) { concurrentBatchReached.await() }
        val loaded = custVm.uiState.awaitState { !it.isLoadingAccount && it.selectedAccount?.detail?.id == "c1" }
        assertNull(loaded.openingCustomerId)
        assertNull(loaded.openingCustomer)
        assertEquals(8, startedPaths.size)
    }

    @Test
    fun settingsViewModel_deleteDevice_sendsDeleteWithRowVersionAndReloadsList() = runBlocking {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-owner",
                refreshToken = "ref-owner",
                expiresAt = "2099-01-01T00:00:00Z",
                userId = "u-owner",
                displayName = "Owner",
                tenantId = "t1",
                allBranches = true,
                branchIds = listOf("shop-1"),
                permissions = emptyList(),
                isOwner = true,
                deviceId = "dev-owner",
                activeBranchId = "shop-1",
                serverBaseUrl = server.url("/").toString(),
            ),
        )
        var deletedPath: String? = null
        var deletedMethod: String? = null
        var deletedRowVersion: String? = null
        var deviceDeleted = false
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val url = request.requestUrl!!
                val path = url.encodedPath
                return when {
                    path == "/api/devices" && request.method == "GET" -> {
                        val body = if (deviceDeleted) {
                            """[{"id":"d1","deviceId":"dev-owner","friendlyName":"Owner","platform":"Android","status":"Approved","rowVersion":1}]"""
                        } else {
                            """[
                                {"id":"d1","deviceId":"dev-owner","friendlyName":"Owner","platform":"Android","status":"Approved","rowVersion":1},
                                {"id":"d2","deviceId":"dev-old","friendlyName":"Old Phone","platform":"Android","status":"Revoked","rowVersion":7}
                            ]"""
                        }
                        MockResponse().setResponseCode(200).setBody(body)
                    }
                    path == "/api/devices/d2" && request.method == "DELETE" -> {
                        deletedMethod = request.method
                        deletedPath = path
                        deletedRowVersion = url.queryParameter("expectedRowVersion")
                        deviceDeleted = true
                        MockResponse().setResponseCode(204)
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val settingsVm = track(
            SettingsViewModel(
                authRepo,
                deviceRepo,
                BusinessSettingsRepository(apiProvider, authRepo),
                databaseKeyManager,
                com.muhaasib.app.core.printing.PrinterPreferences(context),
                com.muhaasib.app.ocr.OcrPreferences(context),
            ),
        )
        val initial = settingsVm.uiState.awaitState { !it.isLoadingDevices && it.devices.size == 2 }
        val target = initial.devices.first { it.id == "d2" }

        settingsVm.deleteDevice(target)
        val after = settingsVm.uiState.awaitState { !it.isLoadingDevices && it.devices.size == 1 }
        assertEquals("DELETE", deletedMethod)
        assertEquals("/api/devices/d2", deletedPath)
        assertEquals("7", deletedRowVersion)
        assertEquals(listOf("d1"), after.devices.map { it.id })
    }
}
