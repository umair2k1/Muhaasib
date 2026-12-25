package com.muhaasib.app

import android.content.Context
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.SessionExpiredEvent
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.DatabaseKeyManager
import com.muhaasib.app.core.security.KeyProtectionLevel
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchDao
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.CustomerDao
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.local.SyncMetadataDao
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CartItemInput
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.PaymentInput
import com.muhaasib.app.data.repository.PosAndSalesRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import net.zetetic.database.sqlcipher.SQLiteOpenHelper
import net.zetetic.database.sqlcipher.SupportHelper
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal
import java.util.concurrent.TimeUnit

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class NetworkAuthAndApiClientTests {

    private lateinit var server: MockWebServer
    private lateinit var vault: InMemoryKeyValueVault
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var sessionEventBus: SessionEventBus
    private lateinit var db: MuhaasibDatabase
    private lateinit var clock: FakeClockProvider
    private lateinit var cacheCoordinator: SessionCacheCoordinator

    @Before
    fun setUp() {
        server = MockWebServer()
        server.start()
        vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        sessionEventBus = SessionEventBus()
        cacheCoordinator = SessionCacheCoordinator()
        apiProvider = MuhaasibApiProvider(
            sessionVault = sessionVault,
            headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            tokenAuthenticator = TokenAuthenticator(sessionVault, deviceProvider, sessionEventBus),
        )
        val context = ApplicationProvider.getApplicationContext<Context>()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        clock = FakeClockProvider()
    }

    @After
    fun tearDown() {
        db.close()
        server.shutdown()
    }

    private fun takeRequestOrFail(targetServer: MockWebServer, label: String, timeoutSec: Long = 5L): RecordedRequest =
        targetServer.takeRequest(timeoutSec, TimeUnit.SECONDS)
            ?: throw AssertionError("Timed out after ${timeoutSec}s waiting for $label")

    @Test
    fun loginAndCheckout_sendExpectedAttributionHeaders_andParseOpenApiModels() = runTest {
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """
                {
                  "accessToken": "access-owner-1",
                  "refreshToken": "t1.refresh-owner-1",
                  "expiresAt": "2026-12-16T12:00:00+00:00",
                  "userId": "u-1",
                  "displayName": "Owner User",
                  "tenantId": "t-1",
                  "allBranches": true,
                  "branchIds": ["b-shop-1"],
                  "permissions": ["pos:checkout", "settings:manage"],
                  "isOwner": true,
                  "deviceId": "dev-android-1"
                }
                """.trimIndent(),
            ),
        )
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """
                [
                  {
                    "id": "b-shop-1",
                    "code": "S01",
                    "name": "Main Shop",
                    "isActive": true,
                    "locationType": "Shop",
                    "maintainsCashBalance": true,
                    "holdsInventory": true
                  }
                ]
                """.trimIndent(),
            ),
        )
        server.enqueue(
            MockResponse().setResponseCode(201).setBody(
                """
                {
                  "saleId": "sale-100",
                  "invoiceNumber": "S01/26-27/000001",
                  "grandTotal": 250.50,
                  "amountPaid": 250.50,
                  "balance": 0.00,
                  "saleDate": "2026-12-16T09:30:00+00:00"
                }
                """.trimIndent(),
            ),
        )

        val authRepo = AuthRepository(
            apiProvider,
            sessionVault,
            DeviceIdentityProvider(sessionVault),
            db.branchDao(),
            db.syncMetadataDao(),
            db,
            clock,
            cacheCoordinator,
        )
        val loginRes = authRepo.login("owner@apex.com", "Pass123!")
        assertTrue(loginRes is AppResult.Success)
        val loginReq = takeRequestOrFail(server, "loginReq")
        assertEquals("/api/auth/login", loginReq.path)
        assertEquals("android", loginReq.getHeader("X-Client-Platform"))
        assertNotNull(loginReq.getHeader("X-Device-Id"))

        val branchesReq = takeRequestOrFail(server, "branchesReq")
        assertEquals("/api/branches", branchesReq.path)
        assertEquals("Bearer access-owner-1", branchesReq.getHeader("Authorization"))

        val salesRepo = PosAndSalesRepository(apiProvider, db.saleDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        val checkoutRes = salesRepo.checkoutOnline(
            idempotencyKey = "op-checkout-1",
            lines = listOf(CartItemInput("prod-1", BigDecimal("1"))),
            customerId = null,
            walkInCustomerName = "Walk-in Customer",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(PaymentInput("Cash", BigDecimal("250.50"))),
            description = null,
        )
        assertTrue(checkoutRes is AppResult.Success)
        val checkoutValue = (checkoutRes as AppResult.Success).value
        assertEquals("S01/26-27/000001", checkoutValue.invoiceNumber)
        assertEquals(BigDecimal("250.50"), checkoutValue.grandTotal)

        val checkoutReq = takeRequestOrFail(server, "checkoutReq")
        assertEquals("/api/pos/checkout", checkoutReq.path)
        assertEquals("b-shop-1", checkoutReq.getHeader("X-Branch-Id"))
        assertEquals("op-checkout-1", checkoutReq.getHeader("Idempotency-Key"))
        assertEquals("op-checkout-1", checkoutReq.getHeader("X-Operation-Id"))
    }

    @Test
    fun tokenAuthenticator_rotatesOn401_andClearsSessionWhenRevoked() = runTest {
        sessionVault.saveSession(
            StoredSession(
                accessToken = "expired-access",
                refreshToken = "t1.refresh-old",
                expiresAt = "2026-12-16T08:00:00Z",
                userId = "u-1",
                displayName = "Worker",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("b-1"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = sessionVault.getOrCreateDeviceId(),
                activeBranchId = "b-1",
            ),
        )

        // 1st call returns 401 -> Authenticator refreshes -> retries 200
        server.enqueue(MockResponse().setResponseCode(401))
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """
                {
                  "accessToken": "fresh-access-2",
                  "refreshToken": "t1.refresh-new-2",
                  "expiresAt": "2026-12-16T12:00:00+00:00",
                  "userId": "u-1",
                  "displayName": "Worker",
                  "tenantId": "t-1",
                  "allBranches": true,
                  "branchIds": ["b-1"],
                  "permissions": ["pos:checkout"],
                  "isOwner": false,
                  "deviceId": "${sessionVault.getOrCreateDeviceId()}"
                }
                """.trimIndent(),
            ),
        )
        server.enqueue(
            MockResponse().setResponseCode(201).setBody("""{"id":"cust-created-1"}"""),
        )
        server.enqueue(
            MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""),
        )

        val customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        val createRes = customerRepo.createCustomer("Meera", "9999988888", null)
        assertTrue(createRes is AppResult.Success)
        assertEquals("cust-created-1", (createRes as AppResult.Success).value.created.id)
        assertNull(createRes.value.refreshError)
        assertEquals("fresh-access-2", sessionVault.getSession()?.accessToken)
        assertEquals("t1.refresh-new-2", sessionVault.getSession()?.refreshToken)

        takeRequestOrFail(server, "initial 401")
        val refreshReq = takeRequestOrFail(server, "refreshReq")
        assertEquals("/api/auth/refresh", refreshReq.path)
        assertTrue(refreshReq.body.readUtf8().contains("t1.refresh-old"))
        val retriedReq = takeRequestOrFail(server, "retriedReq")
        assertEquals("Bearer fresh-access-2", retriedReq.getHeader("Authorization"))
        takeRequestOrFail(server, "syncCustomers")

        // Now simulate revoked device on refresh -> clears session & emits sessionExpired
        val expiredDeferred = async(start = CoroutineStart.UNDISPATCHED) { sessionEventBus.sessionExpired.first() }
        server.enqueue(MockResponse().setResponseCode(401))
        server.enqueue(
            MockResponse().setResponseCode(401).setBody(
                """{"code":"device_revoked","title":"This device has been revoked."}""",
            ),
        )

        val failedRes = customerRepo.syncCustomers()
        assertTrue(failedRes is AppResult.Failure)
        assertNull(sessionVault.getSession())
        assertTrue(expiredDeferred.await().contains("revoked", ignoreCase = true))
    }

    @Test
    fun tokenAuthenticator_pinsRefreshRequestToStoredSessionServerBaseUrl() = runBlocking {
        val server2 = MockWebServer()
        server2.start()
        try {
            val server1Url = server.url("/").toString()
            val server2Url = server2.url("/").toString()
            val pinnedGen = sessionVault.saveNewSession(
                StoredSession(
                    accessToken = "expired-s1-access",
                    refreshToken = "t1.refresh-s1",
                    expiresAt = "2026-12-16T08:00:00Z",
                    userId = "u-1",
                    displayName = "Owner",
                    tenantId = "t-1",
                    allBranches = true,
                    branchIds = listOf("b-1"),
                    permissions = listOf("pos:checkout"),
                    isOwner = true,
                    deviceId = sessionVault.getOrCreateDeviceId(),
                    activeBranchId = "b-1",
                    serverBaseUrl = server1Url,
                ),
            )!!
            // Switch active global URL to server2 while server1 session is pinned:
            // 1. HeadersInterceptor must omit Authorization & X-Branch-Id on server2 (no token leak!)
            // 2. TokenAuthenticator must refuse cross-origin refresh against 401 from server2
            sessionVault.setServerBaseUrl(server2Url)
            server2.enqueue(MockResponse().setResponseCode(401))

            val customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoordinator)
            val syncRes = customerRepo.syncCustomers()
            assertTrue(syncRes is AppResult.Failure)
            assertEquals(1, server2.requestCount)
            val leakedReq = takeRequestOrFail(server2, "server2 leakedReq")
            assertEquals("/api/customers", leakedReq.path?.substringBefore('?'))
            assertNull(leakedReq.getHeader("Authorization"))
            assertNull(leakedReq.getHeader("X-Branch-Id"))
            assertEquals(0, server.requestCount)

            // 3. Even while global URL still points to server2, refreshAndRevokeOnLogout pins BOTH
            // /api/auth/refresh and /api/auth/logout to StoredSession.serverBaseUrl (server1), never server2!
            server.enqueue(
                MockResponse().setResponseCode(200).setBody(
                    """
                    {
                      "accessToken": "fresh-s1-access",
                      "refreshToken": "t1.refresh-s1-rotated",
                      "expiresAt": "2026-12-16T12:00:00+00:00",
                      "userId": "u-1",
                      "displayName": "Owner",
                      "tenantId": "t-1",
                      "allBranches": true,
                      "branchIds": ["b-1"],
                      "permissions": ["pos:checkout"],
                      "isOwner": true,
                      "deviceId": "${sessionVault.getOrCreateDeviceId()}"
                    }
                    """.trimIndent(),
                ),
            )
            server.enqueue(MockResponse().setResponseCode(204))
            val snapshot = sessionVault.getSession()!!
            val revoked = apiProvider.tokenAuthenticator.refreshAndRevokeOnLogout(pinnedGen, snapshot)
            assertTrue("refreshAndRevokeOnLogout must send rotated-token logout to pinned server1", revoked)

            assertEquals("server2 must still receive zero auth requests", 1, server2.requestCount)
            val s1Refresh = takeRequestOrFail(server, "s1Refresh")
            assertEquals("/api/auth/refresh", s1Refresh.path)
            assertTrue(s1Refresh.body.readUtf8().contains("t1.refresh-s1"))
            val s1Logout = takeRequestOrFail(server, "s1Logout")
            assertEquals("/api/auth/logout", s1Logout.path)
            assertEquals("Bearer fresh-s1-access", s1Logout.getHeader("Authorization"))
            assertTrue(s1Logout.body.readUtf8().contains("t1.refresh-s1-rotated"))
            assertEquals(2, server.requestCount)
        } finally {
            server2.shutdown()
        }
    }

    @Test
    fun logout_coordinatesPostRefreshRotation_andDelayedCustomerSyncCannotRepopulateAfterLogout() = runBlocking {
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val authRepo = AuthRepository(
            apiProvider,
            sessionVault,
            deviceProvider,
            db.branchDao(),
            db.syncMetadataDao(),
            db,
            clock,
            cacheCoordinator,
        )
        val customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoordinator)

        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "expired-access",
                refreshToken = "t1.r1",
                expiresAt = "2026-12-16T08:00:00Z",
                userId = "u-1",
                displayName = "Cashier",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("b-1"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = deviceProvider.deviceId(),
                activeBranchId = "b-1",
            ),
        )

        // First logout hits 401 -> controlled logout fallback refreshes r1->r2 under lock and revokes r2
        server.enqueue(MockResponse().setResponseCode(401))
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"accessToken":"fresh-a2","refreshToken":"t1.r2","expiresAt":"2026-12-16T12:00:00+00:00","userId":"u-1","displayName":"Cashier","tenantId":"t-1","allBranches":true,"branchIds":["b-1"],"permissions":["pos:checkout"],"isOwner":false,"deviceId":"dev"}""",
            ),
        )
        server.enqueue(MockResponse().setResponseCode(204))

        val logoutOutcome = authRepo.logout()
        assertTrue(logoutOutcome is AppResult.Success)
        assertNull(sessionVault.getSession())
        val reqs = (1..3).map { idx -> takeRequestOrFail(server, "logout sequence #$idx") }
        assertEquals("/api/auth/logout", reqs[0].path)
        assertNull(reqs[0].getHeader("Authorization"))
        assertEquals("/api/auth/refresh", reqs[1].path)
        assertEquals("/api/auth/logout", reqs[2].path)
        assertEquals("Bearer fresh-a2", reqs[2].getHeader("Authorization"))
        val followUpLogoutBody = reqs[2].body.readUtf8()
        assertTrue("Expected follow-up logout to revoke rotated r2, got $followUpLogoutBody", followUpLogoutBody.contains("t1.r2"))

        // Start session gen2 -> start syncCustomers -> await server entry -> clearLocalState mid-flight -> late response must not populate Room!
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "a-user-a",
                refreshToken = "t1.ra",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-a",
                displayName = "User A",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("b-1"),
                permissions = listOf(),
                isOwner = false,
                deviceId = deviceProvider.deviceId(),
                activeBranchId = "b-1",
            ),
        )
        val customerRequestEntered = CompletableDeferred<Unit>()
        val releaseCustomersResponse = CompletableDeferred<Unit>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.path?.startsWith("/api/customers") == true) {
                    customerRequestEntered.complete(Unit)
                    runBlocking { releaseCustomersResponse.await() }
                    return MockResponse().setResponseCode(200).setBody(
                        """{"items":[{"id":"c-secret","name":"Private A Customer","phone":"9999000001","totalPurchases":100,"currentCreditBalance":50}],"totalCount":1,"page":1,"pageSize":100}""",
                    )
                }
                return MockResponse().setResponseCode(404)
            }
        }
        val syncJob = launch { customerRepo.syncCustomers() }
        try {
            withTimeout(5_000) { customerRequestEntered.await() }
            authRepo.clearLocalState()
        } finally {
            releaseCustomersResponse.complete(Unit)
        }
        syncJob.join()

        val cachedAfterLogout = db.customerDao().observeCustomers("").first()
        assertTrue("Stale sync must not repopulate customer cache after logout", cachedAfterLogout.isEmpty())

        // Delayed 401 from prior generation A must not retry under new session B
        val authenticator = apiProvider.tokenAuthenticator
        val genA = sessionVault.saveNewSession(
            StoredSession("a-tok", "t1.ra", "2026-12-16T12:00:00Z", "u-a", "A", "t-1", true, listOf("b-1"), listOf(), false, deviceProvider.deviceId(), "b-1"),
        )!!
        val genB = sessionVault.saveNewSession(
            StoredSession("b-tok", "t1.rb", "2026-12-16T12:00:00Z", "u-b", "B", "t-1", true, listOf("b-1"), listOf(), false, deviceProvider.deviceId(), "b-1"),
        )!!
        assertTrue(genB > genA)
        val delayedReqFromA = okhttp3.Request.Builder()
            .url(server.url("/api/branches"))
            .header("Authorization", "Bearer a-tok")
            .tag(com.muhaasib.app.core.network.SessionGenerationTag::class.java, com.muhaasib.app.core.network.SessionGenerationTag(genA))
            .build()
        val fake401 = okhttp3.Response.Builder()
            .request(delayedReqFromA)
            .protocol(okhttp3.Protocol.HTTP_1_1)
            .code(401)
            .message("Unauthorized")
            .build()
        assertNull("Delayed 401 from retired generation must not retry under replacement session", authenticator.authenticate(null, fake401))
    }

    @Test
    fun syncPagination_collectsMultiPageSales_andRetriesShiftedPagesBeforeReplacement() = runTest {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "a-1",
                refreshToken = "t1.r1",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-1",
                displayName = "Owner",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("b-shop-1", "b-shop-2"),
                permissions = listOf("pos:checkout"),
                isOwner = true,
                deviceId = "dev-1",
                activeBranchId = "b-shop-1",
            ),
        )
        val salesRepo = PosAndSalesRepository(apiProvider, db.saleDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        val catRepo = CatalogueAndInventoryRepository(apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator)

        // Multi-page sales (101 sales) with explicit branchId filter and actual branchId preserved
        val page1Items = (1..100).joinToString(",") { i ->
            """{"id":"s-$i","invoiceNumber":"INV-$i","saleDate":"2026-12-16T09:00:00+00:00","customerName":"Cust $i","grandTotal":100.00,"amountPaid":100.00,"balance":0.00,"status":"Completed","invoiceType":"TaxInvoice","paymentMode":"Cash","branchId":"b-shop-1"}"""
        }
        val page2Item = """{"id":"s-101","invoiceNumber":"INV-101","saleDate":"2026-12-16T08:00:00+00:00","customerName":"Older Bill","grandTotal":250.00,"amountPaid":0.00,"balance":250.00,"status":"Completed","invoiceType":"TaxInvoice","paymentMode":"Credit","branchId":"b-shop-1"}"""
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[$page1Items],"totalCount":101,"page":1,"pageSize":100}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[$page2Item],"totalCount":101,"page":2,"pageSize":100}"""))

        val salesRes = salesRepo.syncSalesForBranch("b-shop-1")
        assertTrue(salesRes is AppResult.Success)
        assertEquals(101, (salesRes as AppResult.Success).value)
        val cachedSales = db.saleDao().observeSalesForBranch("b-shop-1", dueOnly = true, query = "Older").first()
        assertEquals(1, cachedSales.size)
        assertEquals("s-101", cachedSales.single().id)
        val firstSalesReq = takeRequestOrFail(server, "sales page 1")
        assertTrue(firstSalesReq.path!!.contains("BranchId=b-shop-1"))
        takeRequestOrFail(server, "sales page 2")

        // Shifted page overlap on products retries cleanly from page 1 and succeeds with complete disjoint set
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"p-1","name":"A","category":"Cat","sellPrice":10,"purchasePrice":5,"gstRate":0,"isTaxable":false,"isActive":true}],"totalCount":2,"page":1,"pageSize":100}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"p-1","name":"A-renamed","category":"Cat","sellPrice":10,"purchasePrice":5,"gstRate":0,"isTaxable":false,"isActive":true}],"totalCount":2,"page":2,"pageSize":100}"""))
        // Retry attempt 2: consistent pages 1 & 2
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"p-1","name":"A-renamed","category":"Cat","sellPrice":10,"purchasePrice":5,"gstRate":0,"isTaxable":false,"isActive":true}],"totalCount":2,"page":1,"pageSize":100}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"p-2","name":"B","category":"Cat","sellPrice":20,"purchasePrice":10,"gstRate":0,"isTaxable":false,"isActive":true}],"totalCount":2,"page":2,"pageSize":100}"""))

        val prodRes = catRepo.syncProducts()
        assertTrue(prodRes is AppResult.Success)
        assertEquals(2, db.productDao().observeProducts("").first().size)
        repeat(4) { idx -> takeRequestOrFail(server, "shifted products page #$idx") }

        // Checkout pinned branchId wins even if active session branch changes before dispatch
        server.enqueue(
            MockResponse().setResponseCode(201).setBody(
                """{"saleId":"sale-pinned","invoiceNumber":"S01/1","grandTotal":100.00,"amountPaid":100.00,"balance":0.00,"saleDate":"2026-12-16T09:30:00+00:00"}""",
            ),
        )
        sessionVault.updateActiveBranch("b-shop-2")
        val pinnedRes = salesRepo.checkoutOnline(
            idempotencyKey = "op-pinned",
            lines = listOf(CartItemInput("p-1", BigDecimal("1"))),
            customerId = null,
            walkInCustomerName = "Walk-in",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(PaymentInput("Cash", BigDecimal("100.00"))),
            description = null,
            branchId = "b-shop-1",
        )
        assertTrue(pinnedRes is AppResult.Success)
        val checkoutReq = takeRequestOrFail(server, "pinned checkout")
        assertEquals("b-shop-1", checkoutReq.getHeader("X-Branch-Id"))
    }

    @Test
    fun paginationTotalShift_preservesPriorCache_andScopeOrderingPreventsStaleOverwrite() = runBlocking {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "a-1",
                refreshToken = "t1.r1",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-1",
                displayName = "Owner",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("b-shop-1"),
                permissions = listOf("pos:checkout"),
                isOwner = true,
                deviceId = "dev-1",
                activeBranchId = "b-shop-1",
            ),
        )
        val catRepo = CatalogueAndInventoryRepository(apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        db.productDao().replaceAllWithSync(
            listOf(ProductCacheEntity("p-existing", "Existing", "Cat", BigDecimal("10"), BigDecimal("5"), BigDecimal.ZERO, false, null, null, true, 500L)),
            500L,
            db.syncMetadataDao(),
        )

        // Attempt 1 & Attempt 2 both see totalCount drop mid-pagination (102 -> 101) -> sync_pagination_conflict & prior cache intact!
        val page100 = (1..100).joinToString(",") { i ->
            """{"id":"p-$i","name":"P$i","category":"Cat","sellPrice":10,"purchasePrice":5,"gstRate":0,"isTaxable":false,"isActive":true}"""
        }
        repeat(2) {
            server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[$page100],"totalCount":102,"page":1,"pageSize":100}"""))
            server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"p-102","name":"P102","category":"Cat","sellPrice":10,"purchasePrice":5,"gstRate":0,"isTaxable":false,"isActive":true}],"totalCount":101,"page":2,"pageSize":100}"""))
        }
        val conflictRes = catRepo.syncProducts()
        assertTrue(conflictRes is AppResult.Failure)
        assertEquals("sync_pagination_conflict", (conflictRes as AppResult.Failure).error.code)
        assertEquals("p-existing", db.productDao().observeProducts("").first().single().id)
        assertEquals(500L, db.syncMetadataDao().getScope("products")?.lastSyncedAtEpochMs)
        repeat(4) { idx -> takeRequestOrFail(server, "conflict products page #$idx") }

        // Per-scope ordering: R1 starts (returns stock=5 slowly), R2 starts & commits stock=4 first, R1 must NOT overwrite stock=4!
        val r1Entered = CompletableDeferred<Unit>()
        val releaseR1 = CompletableDeferred<Unit>()
        var invCall = 0
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.path?.startsWith("/api/inventory") == true) {
                    val idx = ++invCall
                    return if (idx == 1) {
                        r1Entered.complete(Unit)
                        runBlocking { releaseR1.await() }
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"productId":"p-1","branchId":"b-shop-1","productName":"Pan","category":"Cat","stockQty":5,"costPrice":10,"effectiveSellPrice":20,"gstRate":0,"stockStatus":"InStock"}],"totalCount":1,"page":1,"pageSize":100}""",
                        )
                    } else {
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"productId":"p-1","branchId":"b-shop-1","productName":"Pan","category":"Cat","stockQty":4,"costPrice":10,"effectiveSellPrice":20,"gstRate":0,"stockStatus":"InStock"}],"totalCount":1,"page":1,"pageSize":100}""",
                        )
                    }
                }
                return MockResponse().setResponseCode(404)
            }
        }
        val job1 = launch { catRepo.syncBranchInventory("b-shop-1") }
        try {
            withTimeout(5_000) { r1Entered.await() }
            clock.currentEpochMs = 2_000L
            val r2Res = catRepo.syncBranchInventory("b-shop-1")
            assertTrue(r2Res is AppResult.Success)
        } finally {
            releaseR1.complete(Unit)
        }
        job1.join()
        val finalInv = db.inventoryDao().observeForBranch("b-shop-1", null, "").first().single()
        assertEquals(BigDecimal("4"), finalInv.stockQty)
        assertEquals(2_000L, db.syncMetadataDao().getScope("inventory:b-shop-1")?.lastSyncedAtEpochMs)
    }

    @Test
    fun authLogoutBlocksConcurrentRefresh_andCancellationStillClearsLocalSession() = runBlocking {
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val authRepo = AuthRepository(apiProvider, sessionVault, deviceProvider, db.branchDao(), db.syncMetadataDao(), db, clock, cacheCoordinator)
        val catRepo = CatalogueAndInventoryRepository(apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator)

        val gen1 = sessionVault.saveNewSession(
            StoredSession("expired-a", "t1.r-signout", "2026-12-16T12:00:00Z", "u-1", "Owner", "t-1", true, listOf("b-1"), listOf(), true, deviceProvider.deviceId(), "b-1"),
        )!!
        val logoutEntered = CompletableDeferred<Unit>()
        val releaseLogout = CompletableDeferred<Unit>()
        val refreshCount = java.util.concurrent.atomic.AtomicInteger(0)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/auth/logout" -> {
                    logoutEntered.complete(Unit)
                    runBlocking { releaseLogout.await() }
                    MockResponse().setResponseCode(204)
                }
                "/api/auth/refresh" -> {
                    refreshCount.incrementAndGet()
                    MockResponse().setResponseCode(401)
                }
                "/api/products" -> MockResponse().setResponseCode(401)
                else -> MockResponse().setResponseCode(404)
            }
        }

        val logoutJob = launch { authRepo.logout() }
        try {
            withTimeout(5_000) { logoutEntered.await() }
            // Concurrent read hits 401 while logout is revoking token -> must NOT call /api/auth/refresh!
            val concurrentRead = catRepo.syncProducts()
            assertTrue(concurrentRead is AppResult.Failure)
            assertEquals(0, refreshCount.get())
        } finally {
            releaseLogout.complete(Unit)
        }
        logoutJob.join()
        assertNull(sessionVault.getSession())

        // Cancelled logout coroutine still clears its own generation locally via NonCancellable finally, without touching replacement session
        val gen2 = sessionVault.saveNewSession(
            StoredSession("a2", "t1.r2", "2026-12-16T12:00:00Z", "u-2", "Worker", "t-1", true, listOf("b-1"), listOf(), false, deviceProvider.deviceId(), "b-1"),
        )!!
        assertTrue(gen2 > gen1)
        val cancelLogoutEntered = CompletableDeferred<Unit>()
        val neverFinish = CompletableDeferred<Unit>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.path == "/api/auth/logout") {
                    cancelLogoutEntered.complete(Unit)
                    runBlocking { neverFinish.await() }
                    return MockResponse().setResponseCode(204)
                }
                return MockResponse().setResponseCode(404)
            }
        }
        val cancelledJob = launch { authRepo.logout() }
        try {
            withTimeout(5_000) { cancelLogoutEntered.await() }
            cancelledJob.cancel()
            cancelledJob.join()
        } finally {
            neverFinish.complete(Unit)
        }
        assertNull("Cancelled logout must still clear local session in NonCancellable finally", sessionVault.getSession())
    }

    @Test
    fun branchSyncReplacesInactiveStoredBranch_andLoginFailsWhenBranchSyncRetiresSession() = runTest {
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val authRepo = AuthRepository(apiProvider, sessionVault, deviceProvider, db.branchDao(), db.syncMetadataDao(), db, clock, cacheCoordinator)

        sessionVault.saveNewSession(
            StoredSession("tok", "t1.r", "2026-12-16T12:00:00Z", "u-1", "Owner", "t-1", true, listOf("b-a", "b-b"), listOf(), true, deviceProvider.deviceId(), "b-a"),
        )
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """
                [
                  {"id":"b-a","code":"A","name":"Shop A","isActive":false,"locationType":"Shop","maintainsCashBalance":true,"holdsInventory":true},
                  {"id":"b-b","code":"B","name":"Shop B","isActive":true,"locationType":"Shop","maintainsCashBalance":true,"holdsInventory":true}
                ]
                """.trimIndent(),
            ),
        )
        val syncRes = authRepo.syncBranches()
        assertTrue(syncRes is AppResult.Success)
        assertEquals("b-b", sessionVault.getSession()?.activeBranchId)
        takeRequestOrFail(server, "syncBranches")

        // When persisting the newly resolved active branch fails during syncBranches, sync returns branch_reconciliation_failed
        // and resolveDisplayedActiveBranch does not fall back to an unrelated active branch while requests still send b-b.
        val inactiveBbBody =
            """
            [
              {"id":"b-b","code":"B","name":"Shop B","isActive":false,"locationType":"Shop","maintainsCashBalance":true,"holdsInventory":true},
              {"id":"b-c","code":"C","name":"Shop C","isActive":true,"locationType":"Shop","maintainsCashBalance":true,"holdsInventory":true}
            ]
            """.trimIndent()
        server.enqueue(MockResponse().setResponseCode(200).setBody(inactiveBbBody))
        vault.failKeyWrites = setOf("session_v1")
        val failedBranchSync = authRepo.syncBranches()
        vault.failKeyWrites = emptySet()
        assertTrue(failedBranchSync is AppResult.Failure)
        assertEquals("branch_reconciliation_failed", (failedBranchSync as AppResult.Failure).error.code)
        assertEquals("b-b", sessionVault.getSession()?.activeBranchId)
        val cachedAfterFail = db.branchDao().observeActiveBranches().first()
        assertTrue("b-c must be cached as active even when session branch save fails", cachedAfterFail.any { it.id == "b-c" && it.isActive })
        assertNull(
            "Displayed active branch must be null rather than falling back to b-c while session still pins inactive b-b",
            AuthRepository.resolveDisplayedActiveBranch(sessionVault.getSession(), cachedAfterFail),
        )
        takeRequestOrFail(server, "syncBranches with failed session write")

        // Retry succeeds once vault writes recover and switches displayed + request branch cleanly to b-c
        server.enqueue(MockResponse().setResponseCode(200).setBody(inactiveBbBody))
        val recoveredBranchSync = authRepo.syncBranches()
        assertTrue(recoveredBranchSync is AppResult.Success)
        assertEquals("b-c", sessionVault.getSession()?.activeBranchId)
        assertEquals(
            "b-c",
            AuthRepository.resolveDisplayedActiveBranch(sessionVault.getSession(), db.branchDao().observeActiveBranches().first())?.id,
        )
        takeRequestOrFail(server, "recovered syncBranches")

        // Subsequent request after recovery carries X-Branch-Id: b-c
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""))
        val postRecoverySync = CatalogueAndInventoryRepository(
            apiProvider,
            db.productDao(),
            db.inventoryDao(),
            db.syncMetadataDao(),
            clock,
            cacheCoordinator,
        ).syncProducts()
        assertTrue(postRecoverySync is AppResult.Success)
        assertEquals("b-c", takeRequestOrFail(server, "post-recovery request").getHeader("X-Branch-Id"))

        // Login succeeds, then initial /api/branches returns 401 and /api/auth/refresh returns 401 -> login returns Failure!
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"accessToken":"acc-retire","refreshToken":"t1.retire","expiresAt":"2026-12-16T12:00:00+00:00","userId":"u-1","displayName":"Owner","tenantId":"t-1","allBranches":true,"branchIds":["b-b"],"permissions":[],"isOwner":true,"deviceId":"dev"}""",
            ),
        )
        server.enqueue(MockResponse().setResponseCode(401))
        server.enqueue(MockResponse().setResponseCode(401).setBody("""{"code":"device_revoked","title":"Revoked"}"""))
        val loginRes = authRepo.login("owner@apex.com", "Pass123!")
        assertTrue(loginRes is AppResult.Failure)
        assertNull(sessionVault.getSession())
    }

    @Test
    fun customerCreateReportsRefreshConflict_networkMonitorReplacesDefault_andDatabaseFactoryRetainsDek() = runTest {
        sessionVault.saveNewSession(
            StoredSession("tok", "t1.r", "2026-12-16T12:00:00Z", "u-1", "Owner", "t-1", true, listOf("b-1"), listOf(), true, "dev", "b-1"),
        )
        val customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        val page100 = (1..100).joinToString(",") { i ->
            """{"id":"c-$i","name":"Cust $i","phone":"999","totalPurchases":0,"currentCreditBalance":0}"""
        }
        server.enqueue(MockResponse().setResponseCode(201).setBody("""{"id":"c-created"}"""))
        repeat(2) {
            server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[$page100],"totalCount":102,"page":1,"pageSize":100}"""))
            server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"c-102","name":"C102","phone":"999","totalPurchases":0,"currentCreditBalance":0}],"totalCount":101,"page":2,"pageSize":100}"""))
        }
        val createOutcome = customerRepo.createCustomer("New Cust", "9800000000", null)
        assertTrue(createOutcome is AppResult.Success)
        val createdValue = (createOutcome as AppResult.Success).value
        assertEquals("c-created", createdValue.created.id)
        assertEquals("sync_pagination_conflict", createdValue.refreshError?.code)
        repeat(5) { takeRequestOrFail(server, "createCustomer / syncCustomers") }

        // NetworkMonitor replaces previous default network without waiting for onLost(A)
        val context = ApplicationProvider.getApplicationContext<Context>()
        val monitor = NetworkMonitor(context)
        val netCls = android.net.Network::class.java.getDeclaredConstructor(Int::class.javaPrimitiveType).apply { isAccessible = true }
        val netA = netCls.newInstance(101)
        val netB = netCls.newInstance(102)
        monitor.networkCallback.onAvailable(netA)
        assertTrue(monitor.isOnline.value)
        monitor.networkCallback.onAvailable(netB)
        assertTrue(monitor.isOnline.value)
        monitor.networkCallback.onLost(netA)
        assertTrue("Losing replaced network A must keep B online", monitor.isOnline.value)
        monitor.networkCallback.onLost(netB)
        assertFalse("Losing active default network B must transition offline", monitor.isOnline.value)

        // When durable vault removal fails on logout, AuthRepository returns Failure, keeps session consistent,
        // still blocks refresh of the revoked token, and succeeds once vault removal recovers.
        val authRepoForLogoutFailure = AuthRepository(
            apiProvider,
            sessionVault,
            DeviceIdentityProvider(sessionVault),
            db.branchDao(),
            db.syncMetadataDao(),
            db,
            clock,
            cacheCoordinator,
        )

        // 1. Sign-out guard before local session clear across BOTH 500 and 204 logout outcomes:
        // Pause right before clearLocalStateInternal while sessionVault.getSession() is STILL live and non-null.
        // An authenticated 401 request during this pause triggers zero /api/auth/refresh calls!
        withContext(Dispatchers.Default) {
            for (logoutCode in listOf(500, 204)) {
                sessionVault.saveNewSession(
                    StoredSession("a-guard-$logoutCode", "t1.rguard$logoutCode", "2026-12-16T12:00:00Z", "u-1", "Owner", "t-1", true, listOf("b-1"), listOf(), true, "dev", "b-1"),
                )!!
                val beforeClearEntered = CompletableDeferred<Unit>()
                val releaseClear = CompletableDeferred<Unit>()
                authRepoForLogoutFailure.beforeLocalClearInSignOut = {
                    beforeClearEntered.complete(Unit)
                    runBlocking { releaseClear.await() }
                }
                server.enqueue(
                    if (logoutCode == 204) MockResponse().setResponseCode(204)
                    else MockResponse().setResponseCode(500).setBody("""{"code":"err","title":"Server error"}"""),
                )
                lateinit var logoutResult: AppResult<Unit>
                val logoutGuardJob = launch { logoutResult = authRepoForLogoutFailure.logout() }
                try {
                    withTimeout(5_000) { beforeClearEntered.await() }
                    assertNotNull("Live session must still be present before clearLocalStateInternal runs", sessionVault.getSession())
                    assertTrue(logoutGuardJob.isActive)
                    server.enqueue(MockResponse().setResponseCode(401))
                    val reqCountBefore = server.requestCount
                    val catRepoDuringGuard = CatalogueAndInventoryRepository(
                        apiProvider,
                        db.productDao(),
                        db.inventoryDao(),
                        db.syncMetadataDao(),
                        clock,
                        cacheCoordinator,
                    )
                    assertTrue(catRepoDuringGuard.syncProducts() is AppResult.Failure)
                    assertEquals(reqCountBefore + 1, server.requestCount)
                    val req1 = takeRequestOrFail(server, "guard logout $logoutCode")
                    val req2 = takeRequestOrFail(server, "guard interval 401 products ($logoutCode)")
                    assertEquals("/api/auth/logout", req1.path)
                    assertTrue(req2.path!!.startsWith("/api/products"))
                    assertEquals("Bearer a-guard-$logoutCode", req2.getHeader("Authorization"))
                } finally {
                    authRepoForLogoutFailure.beforeLocalClearInSignOut = null
                    releaseClear.complete(Unit)
                    withTimeout(5_000) { logoutGuardJob.join() }
                }
                assertTrue(logoutResult is AppResult.Success)
                assertNull(sessionVault.getSession())
            }
        }

        // 2. When 401/403 refresh expiry happens while vault.failRemoves=true, TokenAuthenticator still
        // emits SessionEventBus expiration immediately with exact session generation and keeps durable cleanup pending retry.
        val expEvents = MutableStateFlow<List<SessionExpiredEvent>>(emptyList())
        val expJob = launch { sessionEventBus.sessionExpiredEvents.collect { ev -> expEvents.value = expEvents.value + ev } }
        try {
            val expGen = sessionVault.saveNewSession(
                StoredSession("a-exp", "t1.rexp", "2026-12-16T12:00:00Z", "u-1", "Owner", "t-1", true, listOf("b-1"), listOf(), true, "dev", "b-1"),
            )!!
            db.productDao().replaceAllWithSync(
                listOf(
                    ProductCacheEntity(
                        id = "p-exp-cleanup",
                        name = "Expiry Cleanup Item",
                        category = "Cat",
                        sellPrice = BigDecimal("100.00"),
                        purchasePrice = BigDecimal("50.00"),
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
            vault.failRemoves = true
            server.enqueue(MockResponse().setResponseCode(401))
            server.enqueue(MockResponse().setResponseCode(401).setBody("""{"code":"device_revoked","title":"Device revoked"}"""))
            assertTrue(
                CatalogueAndInventoryRepository(apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator)
                    .syncProducts() is AppResult.Failure,
            )
            assertNull(sessionVault.getSession())
            val emitted = withTimeout(5_000) { expEvents.first { it.isNotEmpty() } }
            assertTrue(emitted.any { it.generation == expGen && it.reason.contains("Device revoked") && it.reason.contains("cleanup", ignoreCase = true) })
            assertTrue(takeRequestOrFail(server, "401 triggering refresh").path!!.startsWith("/api/products"))
            assertEquals("/api/auth/refresh", takeRequestOrFail(server, "401 refresh revoked").path)

            // Signed-out purgeCacheIfSignedOut reports local_credential_clear_failed while failRemoves=true
            // WITHOUT throwing or skipping Room purge, and clears once vault recovers.
            val credPending = authRepoForLogoutFailure.purgeCacheIfSignedOut()
            assertTrue(credPending is AppResult.Failure)
            assertEquals("local_credential_clear_failed", (credPending as AppResult.Failure).error.code)
            assertEquals("local_credential_clear_failed", authRepoForLogoutFailure.pendingCleanupError.value?.code)
            assertTrue("Room cache must still be purged even when credential removal fails", db.productDao().observeProducts("").first().isEmpty())

            vault.failRemoves = false
            assertTrue(authRepoForLogoutFailure.purgeCacheIfSignedOut() is AppResult.Success)
            assertNull(authRepoForLogoutFailure.pendingCleanupError.value)
        } finally {
            vault.failRemoves = false
            expJob.cancel()
        }

        // 3. When durable vault removal fails on logout, AuthRepository returns Failure, keeps session consistent,
        // still blocks refresh of the revoked token, and succeeds once vault removal recovers.
        val genFail = sessionVault.saveNewSession(
            StoredSession("a-fail", "t1.rfail", "2026-12-16T12:00:00Z", "u-1", "Owner", "t-1", true, listOf("b-1"), listOf(), true, "dev", "b-1"),
        )!!
        server.enqueue(MockResponse().setResponseCode(204))
        vault.failRemoves = true
        val failedLogout = authRepoForLogoutFailure.logout()
        assertTrue(failedLogout is AppResult.Failure)
        assertEquals("local_signout_failed", (failedLogout as AppResult.Failure).error.code)
        assertNotNull(sessionVault.getSession())
        // Even though local clear failed and finishSignOut ran, the revoked refresh token cannot be refreshed on 401
        val catRepoForRevokeCheck = CatalogueAndInventoryRepository(apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        server.enqueue(MockResponse().setResponseCode(401))
        val refreshAttemptCountBefore = server.requestCount
        assertTrue(catRepoForRevokeCheck.syncProducts() is AppResult.Failure)
        // Only the /api/products 401 request fired; no /api/auth/refresh request was sent
        assertEquals(refreshAttemptCountBefore + 1, server.requestCount)
        assertEquals("/api/auth/logout", takeRequestOrFail(server, "logout before failed remove").path)
        assertTrue(takeRequestOrFail(server, "401 products after revoked logout").path!!.startsWith("/api/products"))

        vault.failRemoves = false
        server.enqueue(MockResponse().setResponseCode(204))
        val recoveredLogout = authRepoForLogoutFailure.logout()
        assertTrue(recoveredLogout is AppResult.Success)
        assertNull(sessionVault.getSession())
        assertTrue(sessionVault.currentGeneration() > genFail)
        assertEquals("/api/auth/logout", takeRequestOrFail(server, "recovered logout").path)

        // 4. Cache-purge failure after successful credential removal returns local_cache_purge_failed without crashing
        // and leaves pending_cache_purge retryable via purgeCacheIfSignedOut().
        var failSimulatedClear = true
        val throwingClearDb = object : MuhaasibDatabase() {
            override fun branchDao(): BranchDao = db.branchDao()
            override fun productDao() = db.productDao()
            override fun inventoryDao() = db.inventoryDao()
            override fun customerDao(): CustomerDao = db.customerDao()
            override fun saleDao() = db.saleDao()
            override fun syncMetadataDao(): SyncMetadataDao = db.syncMetadataDao()
            override fun outboxDao() = db.outboxDao()
            override fun provisionalInventoryDao() = db.provisionalInventoryDao()
            override fun queueLimitCacheDao() = db.queueLimitCacheDao()
            override fun barcodeCacheDao() = db.barcodeCacheDao()
            override fun invoiceRangeDao() = db.invoiceRangeDao()
            override fun createOpenHelper(config: androidx.room.DatabaseConfiguration) = db.openHelper
            override fun createInvalidationTracker() = db.invalidationTracker
            override fun clearAllTables() = db.clearAllTables()
            override suspend fun clearAllCachedData() {
                if (failSimulatedClear) {
                    throw java.io.IOException("Simulated cache delete failure")
                }
                db.clearAllCachedData()
            }
        }
        val cacheBrokenAuthRepo = AuthRepository(
            apiProvider,
            sessionVault,
            DeviceIdentityProvider(sessionVault),
            db.branchDao(),
            db.syncMetadataDao(),
            throwingClearDb,
            clock,
            cacheCoordinator,
        )
        sessionVault.saveNewSession(
            StoredSession("a-cache", "t1.rcache", "2026-12-16T12:00:00Z", "u-1", "Owner", "t-1", true, listOf("b-1"), listOf(), true, "dev", "b-1"),
        )!!
        db.productDao().replaceAllWithSync(
            listOf(
                ProductCacheEntity(
                    id = "p-purge",
                    name = "Purge Test Item",
                    category = "Cat",
                    sellPrice = BigDecimal("100.00"),
                    purchasePrice = BigDecimal("50.00"),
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
        server.enqueue(MockResponse().setResponseCode(204))
        val cacheFailLogout = cacheBrokenAuthRepo.logout()
        assertTrue(cacheFailLogout is AppResult.Failure)
        assertEquals("local_cache_purge_failed", (cacheFailLogout as AppResult.Failure).error.code)
        assertEquals("local_cache_purge_failed", cacheBrokenAuthRepo.pendingCleanupError.value?.code)
        assertNull(sessionVault.getSession())
        assertTrue(sessionVault.hasPendingCachePurge())
        assertEquals("Seeded row must survive failed cache purge", 1, db.productDao().observeProducts("").first().size)
        takeRequestOrFail(server, "logout with cache purge error")
        failSimulatedClear = false
        assertTrue(cacheBrokenAuthRepo.purgeCacheIfSignedOut() is AppResult.Success)
        assertNull(cacheBrokenAuthRepo.pendingCleanupError.value)
        assertFalse(sessionVault.hasPendingCachePurge())
        assertTrue("Retried cache purge must delete seeded Room data", db.productDao().observeProducts("").first().isEmpty())

        // 5. Replacement session saved before logout reaches clearLocalStateInternal must NOT be wiped or trigger local_signout_failed
        withContext(Dispatchers.Default) {
        sessionVault.saveNewSession(
            StoredSession("a-old", "t1.rold", "2026-12-16T12:00:00Z", "u-old", "OldUser", "t-1", true, listOf("b-1"), listOf(), true, "dev", "b-1"),
        )!!
        val pauseLogoutEntered = CompletableDeferred<Unit>()
        val resumePausedLogout = CompletableDeferred<Unit>()
        authRepoForLogoutFailure.beforeLocalClearInSignOut = {
            pauseLogoutEntered.complete(Unit)
            runBlocking { resumePausedLogout.await() }
        }
        server.enqueue(MockResponse().setResponseCode(204))
        val replacementLogoutJob = async { authRepoForLogoutFailure.logout() }
        try {
            withTimeout(5_000) { pauseLogoutEntered.await() }
            sessionVault.saveNewSession(
                StoredSession("a-new", "t1.rnew", "2026-12-16T12:00:00Z", "u-new", "NewUser", "t-1", true, listOf("b-1"), listOf(), true, "dev", "b-1"),
            )!!
            db.productDao().replaceAllWithSync(
                listOf(
                    ProductCacheEntity(
                        id = "p-replacement",
                        name = "Replacement Session Item",
                        category = "Cat",
                        sellPrice = BigDecimal("100.00"),
                        purchasePrice = BigDecimal("50.00"),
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
        } finally {
            authRepoForLogoutFailure.beforeLocalClearInSignOut = null
            resumePausedLogout.complete(Unit)
        }
        val replacementLogoutRes = withTimeout(5_000) { replacementLogoutJob.await() }
        assertTrue(replacementLogoutRes is AppResult.Success)
        assertNull(authRepoForLogoutFailure.pendingCleanupError.value)
        assertEquals("u-new", sessionVault.getSession()?.userId)
        assertEquals(1, db.productDao().observeProducts("").first().size)
        takeRequestOrFail(server, "logout superseded by replacement session")
        sessionVault.clearSession()
        db.clearAllCachedData()

        // 6. Overlapping Retry Cleanup calls serialize status publication so an earlier failure cannot overwrite a newer success
        val firstClearEntered = CompletableDeferred<Unit>()
        val secondApproachingLock = CompletableDeferred<Unit>()
        val releaseFirstClear = CompletableDeferred<Unit>()
        var failNextClearAttempt = true
        var clearCalls = 0
        val serializedClearDb = object : MuhaasibDatabase() {
            override fun branchDao(): BranchDao = db.branchDao()
            override fun productDao() = db.productDao()
            override fun inventoryDao() = db.inventoryDao()
            override fun customerDao(): CustomerDao = db.customerDao()
            override fun saleDao() = db.saleDao()
            override fun syncMetadataDao(): SyncMetadataDao = db.syncMetadataDao()
            override fun outboxDao() = db.outboxDao()
            override fun provisionalInventoryDao() = db.provisionalInventoryDao()
            override fun queueLimitCacheDao() = db.queueLimitCacheDao()
            override fun barcodeCacheDao() = db.barcodeCacheDao()
            override fun invoiceRangeDao() = db.invoiceRangeDao()
            override fun createOpenHelper(config: androidx.room.DatabaseConfiguration) = db.openHelper
            override fun createInvalidationTracker() = db.invalidationTracker
            override fun clearAllTables() = db.clearAllTables()
            override suspend fun clearAllCachedData() {
                clearCalls += 1
                if (failNextClearAttempt) {
                    firstClearEntered.complete(Unit)
                    releaseFirstClear.await()
                    throw java.io.IOException("First retry failed")
                }
                db.clearAllCachedData()
            }
        }
        val overlapAuthRepo = AuthRepository(
            apiProvider,
            sessionVault,
            DeviceIdentityProvider(sessionVault),
            db.branchDao(),
            db.syncMetadataDao(),
            serializedClearDb,
            clock,
            cacheCoordinator,
        )
        val firstRetry = async { overlapAuthRepo.purgeCacheIfSignedOut() }
        withTimeout(5_000) { firstClearEntered.await() }
        failNextClearAttempt = false
        overlapAuthRepo.onBeforeCleanupLockInPurge = {
            overlapAuthRepo.onBeforeCleanupLockInPurge = null
            secondApproachingLock.complete(Unit)
        }
        val secondRetry = async { overlapAuthRepo.purgeCacheIfSignedOut() }
        withTimeout(5_000) { secondApproachingLock.await() }
        // Give the second retry time to attempt cacheCoordinator.withCacheLock while firstRetry still holds it
        withContext(Dispatchers.Default) { kotlinx.coroutines.delay(25) }
        assertEquals("Second cleanup call must wait behind cache lock before entering clearAllCachedData", 1, clearCalls)
        releaseFirstClear.complete(Unit)
        assertTrue(firstRetry.await() is AppResult.Failure)
        assertTrue(secondRetry.await() is AppResult.Success)
        assertEquals(2, clearCalls)
        assertNull("Newer succeeding cleanup must remain final pendingCleanupError", overlapAuthRepo.pendingCleanupError.value)

        // 7. Failed durable write on 401 token refresh fences & clears session instead of leaving rotated old token active
        val refreshFailEvents = MutableStateFlow<List<SessionExpiredEvent>>(emptyList())
        val refreshFailJob = launch { sessionEventBus.sessionExpiredEvents.collect { ev -> refreshFailEvents.value = refreshFailEvents.value + ev } }
        try {
            val genPersistFail = sessionVault.saveNewSession(
                StoredSession("a-rfail", "t1.r-rotated-old", "2026-12-16T12:00:00Z", "u-1", "Owner", "t-1", true, listOf("b-1"), listOf(), true, "dev", "b-1"),
            )!!
            server.enqueue(MockResponse().setResponseCode(401))
            server.enqueue(
                MockResponse().setResponseCode(200).setBody(
                    """{"accessToken":"a-new","refreshToken":"t1.r-new","expiresAt":"2026-12-16T13:00:00Z","userId":"u-1","displayName":"Owner","tenantId":"t-1","allBranches":true,"branchIds":["b-1"],"permissions":[],"isOwner":true,"deviceId":"dev"}""",
                ),
            )
            vault.failWrites = true
            val res = CatalogueAndInventoryRepository(apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator)
                .syncProducts()
            assertTrue(res is AppResult.Failure)
            assertNull("Session must clear immediately when refreshed credential cannot persist", sessionVault.getSession())
            val expired = withTimeout(5_000) { refreshFailEvents.first { it.any { ev -> ev.generation == genPersistFail } } }
            assertTrue(expired.any { it.generation == genPersistFail })
            assertTrue(takeRequestOrFail(server, "401 triggering unpersistable refresh").path!!.startsWith("/api/products"))
            assertEquals("/api/auth/refresh", takeRequestOrFail(server, "refresh rotation before persistence failure").path)
        } finally {
            vault.failWrites = false
            vault.failRemoves = false
            sessionVault.clearSession()
            refreshFailJob.cancel()
        }
        }

        // Generation-bound dispatch rejects stale expectedGeneration BEFORE attaching successor credentials
        val genUser1 = sessionVault.saveNewSession(
            StoredSession("tok-u1", "t1.ru1", "2026-12-16T12:00:00Z", "u-1", "User1", "t-1", true, listOf("b-1"), listOf("pos:checkout"), true, "dev", "b-1"),
        )!!
        val genUser2 = sessionVault.saveNewSession(
            StoredSession("tok-u2", "t1.ru2", "2026-12-16T12:00:00Z", "u-2", "User2", "t-1", true, listOf("b-1"), listOf("pos:checkout"), false, "dev", "b-1"),
        )!!
        assertTrue(genUser2 > genUser1)
        val genCheckSalesRepo = PosAndSalesRepository(apiProvider, db.saleDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        val reqCountBeforeStaleGen = server.requestCount
        val staleGenPayment = genCheckSalesRepo.recordBillPayment(
            saleId = "s-stale",
            amount = BigDecimal("50.00"),
            paymentMode = "Cash",
            idempotencyKey = "11111111-1111-1111-1111-111111111111",
            branchId = "b-1",
            expectedGeneration = genUser1,
        )
        assertTrue(staleGenPayment is AppResult.Failure)
        assertEquals("session_retired", (staleGenPayment as AppResult.Failure).error.code)
        val staleGenRecon = genCheckSalesRepo.reconcileBillPayment(
            saleId = "s-stale",
            operationId = "11111111-1111-1111-1111-111111111111",
            expectedGeneration = genUser1,
        )
        assertTrue(staleGenRecon is AppResult.Failure)
        assertEquals("session_retired", (staleGenRecon as AppResult.Failure).error.code)
        assertEquals("Stale-generation mutations must abort before dispatching HTTP", reqCountBeforeStaleGen, server.requestCount)

        // CustomerRepository.createCustomer catches non-cancellation DB errors during syncCustomers()
        val failingCustomerDao = object : CustomerDao by db.customerDao() {
            override suspend fun replaceAllWithSync(
                items: List<CustomerCacheEntity>,
                syncedAtEpochMs: Long,
                syncDao: SyncMetadataDao,
            ) {
                throw java.io.IOException("Simulated disk full during customer cache write")
            }
        }
        sessionVault.saveNewSession(
            StoredSession("a-io", "t1.rio", "2026-12-16T12:00:00Z", "u-1", "Owner", "t-1", true, listOf("b-1"), listOf(), true, "dev", "b-1"),
        )
        val ioBrokenCustomerRepo = CustomerRepository(apiProvider, failingCustomerDao, db.syncMetadataDao(), clock, cacheCoordinator)
        server.enqueue(MockResponse().setResponseCode(201).setBody("""{"id":"c-post-ok"}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"c-post-ok","name":"IO","phone":"1","totalPurchases":0,"currentCreditBalance":0}],"totalCount":1,"page":1,"pageSize":100}"""))
        val postRes = ioBrokenCustomerRepo.createCustomer("IO", "1", null)
        assertTrue(postRes is AppResult.Success)
        assertEquals("c-post-ok", (postRes as AppResult.Success).value.created.id)
        assertNotNull(postRes.value.refreshError)

        // MuhaasibDatabase.createEncrypted passes non-zero DEK copy into SupportOpenHelper/SQLiteOpenHelper after wiping local buffer
        val encVault = InMemoryKeyValueVault()
        val keyManager = DatabaseKeyManager(encVault, JceAesGcmWrappingCipher(KeyProtectionLevel.STRONGBOX))
        val expectedDek = keyManager.getOrCreateDatabaseDek()
        val encDb = MuhaasibDatabase.createEncrypted(context, keyManager, "disposable_unit_verify.db") {}
        try {
            val helper = encDb.openHelper as SupportHelper
            val openHelperField = SupportHelper::class.java.getDeclaredField("openHelper").apply { isAccessible = true }
            val sqliteHelper = openHelperField.get(helper) as SQLiteOpenHelper
            val pwdField = SQLiteOpenHelper::class.java.getDeclaredField("mPassword").apply { isAccessible = true }
            val actualPassword = pwdField.get(sqliteHelper) as ByteArray
            assertArrayEquals(expectedDek, actualPassword)
            assertFalse(actualPassword.all { it == 0.toByte() })
        } finally {
            encDb.close()
            context.deleteDatabase("disposable_unit_verify.db")
        }
    }
}
